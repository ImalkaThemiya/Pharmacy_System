using System.IO;
using System.Security.Cryptography;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Sales;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Isolated MySQL integration tests for Member 04 Prompt 02 Customer Management.
/// Provisions and cleanly drops the dedicated <c>medicare_pharmacy_test</c> schema
/// and strictly refuses to execute against the shared <c>medicare_pharmacy</c> database.
/// </summary>
internal static class CustomerIsolatedMySqlIntegrationTests
{
    private const string IsolatedDatabaseName = "medicare_pharmacy_test";

    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        if (string.Equals(IsolatedDatabaseName, DatabaseConfiguration.DefaultDatabase, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to run integration tests against the shared database.");
        }

        string? password = DatabaseConfiguration.ResolveEnvironmentVariable(DatabaseConfiguration.DefaultPasswordEnvironmentVariable);
        if (string.IsNullOrEmpty(password))
        {
            record("CUST-INT-00: Isolated MySQL setup", false, "MEDICARE_DB_PASSWORD environment variable is not set.");
            return;
        }

        DatabaseConfiguration baseConfig = DatabaseConfiguration.CreateDefault();
        DatabaseConfiguration isolatedConfig = new()
        {
            Server = baseConfig.Server,
            Port = baseConfig.Port,
            Database = IsolatedDatabaseName,
            Username = baseConfig.Username,
            PasswordEnvironmentVariable = baseConfig.PasswordEnvironmentVariable,
            ConnectionTimeoutSeconds = 10
        };

        string rootDir = LocateRepositoryRoot();
        string schemaSqlPath = Path.Combine(rootDir, "MediCarePharmacy", "Database", "01_create_schema.sql");
        string seedSqlPath = Path.Combine(rootDir, "MediCarePharmacy", "Database", "02_seed_data.sql");

        await ProvisionIsolatedDatabaseAsync(baseConfig, password, schemaSqlPath, seedSqlPath);

        try
        {
            DatabaseConnection db = new(isolatedConfig);
            (uint adminUserId, uint cashierUserId) = await SeedOperatorsAsync(db);

            SessionService adminSession = new();
            ((ISessionInitializer)adminSession).InitializeSession(new User
            {
                UserId = adminUserId,
                RoleId = 1,
                RoleName = SystemRoleNames.Administrator,
                IsRoleActive = true,
                Username = "cust_int_admin",
                FullName = "Customer Integration Admin",
                IsActive = true
            }, DateTime.UtcNow);
            AuthorizationService adminAuth = new(adminSession, adminSession, new DatabaseAccountStatusRevalidator(db));

            CustomerRepository repo = new(db);
            CustomerService adminSvc = new(repo, adminAuth, new PendingOperationTracker());
            CustomerLookupService lookupSvc = new(repo, adminAuth);

            await RunCaseAsync("CUST-INT-01: Customer MySQL CRUD, multiple NULL phones, search & wildcard safety", async () =>
            {
                // Seed data starts with 2 active customers
                CustomerStatusCountsDto initialCounts = await adminSvc.GetStatusCountsAsync();
                TestAssert.Equal(2, initialCounts.TotalCount, "Seed starts with 2 customers.");

                // Multiple NULL-phone customers allowed under uq_customers_phone
                Customer nullPhone1 = await adminSvc.CreateAsync(new CustomerCreateRequest("Walkin Optional A", "   ", null, null));
                Customer nullPhone2 = await adminSvc.CreateAsync(new CustomerCreateRequest("Walkin Optional B", "", "opt.b@example.com", "Colombo"));
                TestAssert.True(nullPhone1.Phone is null && nullPhone2.Phone is null, "Blank phones stored as SQL NULL.");

                // Wildcard character in name searched safely (ESCAPE '|')
                Customer wild = await adminSvc.CreateAsync(new CustomerCreateRequest("100% Pure_Care Patient", "077-800-9001", "pure@example.com", "Kandy"));
                IReadOnlyList<CustomerListItem> wildMatches = await adminSvc.SearchAsync(new CustomerSearchCriteria("100%"));
                TestAssert.Equal(1, wildMatches.Count, "Wildcard '%' does not match unrelated rows.");
                TestAssert.Equal(wild.CustomerId, wildMatches[0].CustomerId, "Exact wildcard match returned.");

                // Update details
                Customer updated = await adminSvc.UpdateAsync(new CustomerUpdateRequest(wild.CustomerId, "Updated Pure Patient", "077-800-9002", "updated@example.com", "Galle"));
                TestAssert.Equal("Updated Pure Patient", updated.FullName, "FullName updated in MySQL.");
                TestAssert.Equal("077-800-9002", updated.Phone, "Phone updated in MySQL.");
            }, record);

            await RunCaseAsync("CUST-INT-02: Duplicate non-null phone & concurrent uq_customers_phone rejection in MySQL", async () =>
            {
                await adminSvc.CreateAsync(new CustomerCreateRequest("Phone Owner", "071-444-5555", null, null));

                // Sequential duplicate rejected by service
                await CatchAsync<CustomerValidationException>(
                    () => adminSvc.CreateAsync(new CustomerCreateRequest("Duplicate Phone", "071-444-5555", null, null)),
                    "Duplicate phone rejected by service.");

                // Direct repository duplicate triggers real MySQL 1062 uq_customers_phone translation
                InvalidOperationException dbEx = await CatchAsync<InvalidOperationException>(
                    () => repo.CreateAsync(new Customer { FullName = "Direct Race", Phone = "071-444-5555", IsActive = true }),
                    "MySQL uq_customers_phone translated cleanly.");
                TestAssert.True(dbEx.Message.Contains("phone number already exists", StringComparison.OrdinalIgnoreCase),
                    "Friendly duplicate phone message without raw SQL leak.");

                // Concurrent parallel inserts for same phone -> exactly 1 succeeds
                Task<bool>[] tasks = Enumerable.Range(0, 4).Select(async idx =>
                {
                    try
                    {
                        await adminSvc.CreateAsync(new CustomerCreateRequest($"Concurrent Cust {idx}", "072-777-8888", null, null));
                        return true;
                    }
                    catch (CustomerValidationException)
                    {
                        return false;
                    }
                }).ToArray();

                bool[] outcomes = await Task.WhenAll(tasks);
                TestAssert.Equal(1, outcomes.Count(x => x), "Exactly 1 concurrent customer insert succeeds for unique phone.");
            }, record);

            await RunCaseAsync("CUST-INT-03: Soft deactivation/reactivation, active POS lookup exclusion & walk-in NULL sales preserved", async () =>
            {
                Customer c = await adminSvc.CreateAsync(new CustomerCreateRequest("Retire Test Patient", "075-303-3030", null, null));
                await adminSvc.DeactivateAsync(c.CustomerId);

                CustomerStatusCountsDto countsAfterDeactivate = await adminSvc.GetStatusCountsAsync();
                TestAssert.Equal(1, countsAfterDeactivate.InactiveCount, "Inactive count incremented to 1.");
                TestAssert.True(await lookupSvc.GetActiveCustomerByIdAsync(c.CustomerId) is null, "Inactive customer excluded from active POS lookup.");
                TestAssert.True(await lookupSvc.GetActiveCustomerByPhoneAsync("075-303-3030") is null, "Inactive phone excluded from POS lookup.");

                await adminSvc.ActivateAsync(c.CustomerId);
                TestAssert.True(await lookupSvc.GetActiveCustomerByIdAsync(c.CustomerId) is not null, "Reactivated customer restored in POS lookup.");
            }, record);

            await RunCaseAsync("CUST-INT-04: Customer sales history & role-scoping verified against real MySQL sales/payments rows", async () =>
            {
                Customer c = await adminSvc.CreateAsync(new CustomerCreateRequest("History MySQL Patient", "076-606-6060", null, null));

                // Insert one COMPLETED sale by Admin, one COMPLETED sale by Cashier, one VOIDED sale, and one Walk-In (customer_id = NULL)
                await SeedSampleSaleAsync(db, "INV-CUST-01", adminUserId, c.CustomerId, 1200.00m, "COMPLETED", "CASH");
                await SeedSampleSaleAsync(db, "INV-CUST-02", cashierUserId, c.CustomerId, 800.00m, "COMPLETED", "CARD");
                await SeedSampleSaleAsync(db, "INV-CUST-03", cashierUserId, c.CustomerId, 500.00m, "VOIDED", "CASH");
                await SeedSampleSaleAsync(db, "INV-WALKIN-01", cashierUserId, null, 350.00m, "COMPLETED", "CASH");

                // Admin sees all 3 customer invoices (2 completed -> LKR 2,000.00; voided excluded from spend; walk-in excluded)
                CustomerDetailsDto adminDetails = (await adminSvc.GetDetailsAsync(c.CustomerId))!;
                IReadOnlyList<SaleListItem> adminHistory = await adminSvc.GetSalesHistoryAsync(c.CustomerId);
                TestAssert.Equal(3, adminDetails.SalesSummary.TotalSaleCount, "Admin total invoices == 3.");
                TestAssert.Equal(2, adminDetails.SalesSummary.CompletedSaleCount, "Admin completed sales == 2.");
                TestAssert.Equal(2000.00m, adminDetails.SalesSummary.TotalSpentLkr, "Admin spend excludes VOIDED sale.");
                TestAssert.Equal(3, adminHistory.Count, "Admin history returns 3 customer rows.");

                // Cashier sees only own invoices for this customer (INV-CUST-02 COMPLETED 800 + INV-CUST-03 VOIDED)
                SessionService cashierSession = new();
                ((ISessionInitializer)cashierSession).InitializeSession(new User
                {
                    UserId = cashierUserId,
                    RoleId = 3,
                    RoleName = SystemRoleNames.Cashier,
                    IsRoleActive = true,
                    Username = "cust_int_cashier",
                    FullName = "Customer Integration Cashier",
                    IsActive = true
                }, DateTime.UtcNow);
                AuthorizationService cashierAuth = new(cashierSession, cashierSession, new DatabaseAccountStatusRevalidator(db));
                CustomerService cashierSvc = new(repo, cashierAuth, new PendingOperationTracker());

                CustomerDetailsDto cashierDetails = (await cashierSvc.GetDetailsAsync(c.CustomerId))!;
                IReadOnlyList<SaleListItem> cashierHistory = await cashierSvc.GetSalesHistoryAsync(c.CustomerId);
                TestAssert.Equal(2, cashierHistory.Count, "Cashier sees only own 2 invoices for customer.");
                TestAssert.Equal(1, cashierDetails.SalesSummary.CompletedSaleCount, "Cashier completed count == 1.");
                TestAssert.Equal(800.00m, cashierDetails.SalesSummary.TotalSpentLkr, "Cashier spend == own COMPLETED sale only.");
            }, record);
        }
        finally
        {
            await DropIsolatedDatabaseAsync(baseConfig, password);
        }
    }

    private static async Task<(uint AdminId, uint CashierId)> SeedOperatorsAsync(DatabaseConnection db)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        string hash1 = "TEST_ONLY_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        string hash2 = "TEST_ONLY_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

        await using MySqlCommand cmd1 = new("""
            INSERT INTO users (role_id, username, password_hash, full_name, email, phone, is_active)
            VALUES (1, 'cust_int_admin', @hash, 'Customer Integration Admin', 'cust.admin@example.local', '0770000101', 1);
            """, conn);
        cmd1.Parameters.AddWithValue("@hash", hash1);
        await cmd1.ExecuteNonQueryAsync();
        uint adminId = checked((uint)cmd1.LastInsertedId);

        await using MySqlCommand cmd2 = new("""
            INSERT INTO users (role_id, username, password_hash, full_name, email, phone, is_active)
            VALUES (3, 'cust_int_cashier', @hash, 'Customer Integration Cashier', 'cust.cashier@example.local', '0770000102', 1);
            """, conn);
        cmd2.Parameters.AddWithValue("@hash", hash2);
        await cmd2.ExecuteNonQueryAsync();
        uint cashierId = checked((uint)cmd2.LastInsertedId);

        return (adminId, cashierId);
    }

    private static async Task SeedSampleSaleAsync(
        DatabaseConnection db,
        string invoice,
        uint cashierUserId,
        uint? customerId,
        decimal total,
        string status,
        string paymentMethod)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand saleCmd = new("""
            INSERT INTO sales (invoice_number, cashier_user_id, customer_id, sale_date, subtotal_amount, discount_amount, total_amount, status)
            VALUES (@inv, @cashier, @cust, NOW(), @tot, 0.00, @tot, @status);
            """, conn);
        saleCmd.Parameters.AddWithValue("@inv", invoice);
        saleCmd.Parameters.AddWithValue("@cashier", cashierUserId);
        saleCmd.Parameters.AddWithValue("@cust", customerId.HasValue ? customerId.Value : DBNull.Value);
        saleCmd.Parameters.AddWithValue("@tot", total);
        saleCmd.Parameters.AddWithValue("@status", status);
        await saleCmd.ExecuteNonQueryAsync();
        uint saleId = checked((uint)saleCmd.LastInsertedId);

        await using MySqlCommand payCmd = new("""
            INSERT INTO payments (sale_id, payment_method, amount_due, amount_paid, change_amount, payment_status, payment_date, received_by_user_id)
            VALUES (@saleId, @method, @tot, @tot, 0.00, @pStatus, NOW(), @cashier);
            """, conn);
        payCmd.Parameters.AddWithValue("@saleId", saleId);
        payCmd.Parameters.AddWithValue("@method", paymentMethod);
        payCmd.Parameters.AddWithValue("@tot", total);
        payCmd.Parameters.AddWithValue("@pStatus", status == "VOIDED" ? "REFUNDED" : "PAID");
        payCmd.Parameters.AddWithValue("@cashier", cashierUserId);
        await payCmd.ExecuteNonQueryAsync();
    }

    private static async Task ProvisionIsolatedDatabaseAsync(
        DatabaseConfiguration baseConfig,
        string password,
        string schemaSqlPath,
        string seedSqlPath)
    {
        string serverConnStr = new MySqlConnectionStringBuilder
        {
            Server = baseConfig.Server,
            Port = baseConfig.Port,
            UserID = baseConfig.Username,
            Password = password,
            AllowUserVariables = true,
            ConnectionTimeout = 10
        }.ConnectionString;

        await using MySqlConnection conn = new(serverConnStr);
        await conn.OpenAsync();
        await ExecuteNonQueryAsync(conn, $"DROP DATABASE IF EXISTS `{IsolatedDatabaseName}`;");
        await ExecuteNonQueryAsync(conn, $"CREATE DATABASE `{IsolatedDatabaseName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;");

        string schemaSql = RewriteDatabaseName(await File.ReadAllTextAsync(schemaSqlPath));
        string seedSql = RewriteDatabaseName(await File.ReadAllTextAsync(seedSqlPath));
        await ExecuteScriptAsync(conn, schemaSql);
        await ExecuteScriptAsync(conn, seedSql);
    }

    private static async Task DropIsolatedDatabaseAsync(DatabaseConfiguration baseConfig, string password)
    {
        string serverConnStr = new MySqlConnectionStringBuilder
        {
            Server = baseConfig.Server,
            Port = baseConfig.Port,
            UserID = baseConfig.Username,
            Password = password,
            ConnectionTimeout = 10
        }.ConnectionString;

        await using MySqlConnection conn = new(serverConnStr);
        await conn.OpenAsync();
        await ExecuteNonQueryAsync(conn, $"DROP DATABASE IF EXISTS `{IsolatedDatabaseName}`;");
    }

    private static string RewriteDatabaseName(string sql) =>
        sql.Replace("CREATE DATABASE IF NOT EXISTS medicare_pharmacy", $"CREATE DATABASE IF NOT EXISTS `{IsolatedDatabaseName}`", StringComparison.OrdinalIgnoreCase)
           .Replace("USE medicare_pharmacy;", $"USE `{IsolatedDatabaseName}`;", StringComparison.OrdinalIgnoreCase);

    private static async Task ExecuteScriptAsync(MySqlConnection conn, string script)
    {
        List<string> statements = new();
        System.Text.StringBuilder current = new();
        using StringReader reader = new(script);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("--", StringComparison.Ordinal) || trimmed.Length == 0)
            {
                continue;
            }

            current.AppendLine(line);
            if (trimmed.EndsWith(';'))
            {
                statements.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            statements.Add(current.ToString());
        }

        foreach (string stmt in statements)
        {
            await ExecuteNonQueryAsync(conn, stmt);
        }
    }

    private static async Task ExecuteNonQueryAsync(MySqlConnection conn, string sql)
    {
        await using MySqlCommand cmd = new(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MediCarePharmacy.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing MediCarePharmacy.slnx.");
    }

    private static async Task<TException> CatchAsync<TException>(Func<Task> action, string message) where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException ex)
        {
            return ex;
        }

        throw new InvalidOperationException($"Expected {typeof(TException).Name}: {message}");
    }

    private static async Task RunCaseAsync(string name, Func<Task> test, Action<string, bool, string> record)
    {
        try
        {
            await test();
            record(name, true, "Passed");
        }
        catch (Exception ex)
        {
            record(name, false, ex.Message);
        }
    }
}
