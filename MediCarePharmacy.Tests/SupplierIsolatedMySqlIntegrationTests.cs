using System.IO;
using System.Security.Cryptography;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// MySQL integration tests for Member 03 Supplier Management executed strictly against
/// the isolated test database <c>medicare_pharmacy_test</c>. Never writes to <c>medicare_pharmacy</c>.
/// </summary>
internal static class SupplierIsolatedMySqlIntegrationTests
{
    private const string IsolatedDatabaseName = "medicare_pharmacy_test";

    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        if (string.Equals(IsolatedDatabaseName, DatabaseConfiguration.DefaultDatabase, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to execute integration tests against the shared database.");
        }

        string? password = DatabaseConfiguration.ResolveEnvironmentVariable(DatabaseConfiguration.DefaultPasswordEnvironmentVariable);
        if (string.IsNullOrEmpty(password))
        {
            record("SUP-INT-00: Isolated MySQL integration setup", false, "MEDICARE_DB_PASSWORD environment variable is not set.");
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
            uint operatorUserId = await SeedIsolatedOperatorAsync(db);

            SessionService session = new();
            ((ISessionInitializer)session).InitializeSession(new User
            {
                UserId = operatorUserId,
                RoleId = 4,
                RoleName = SystemRoleNames.InventoryManager,
                IsRoleActive = true,
                Username = "sup_test_invmgr",
                FullName = "Supplier Integration Inventory Manager",
                IsActive = true
            }, DateTime.UtcNow);

            AuthorizationService auth = new(
                session,
                session,
                new DatabaseAccountStatusRevalidator(db));

            SupplierRepository repo = new(db);
            SupplierService service = new(repo, auth, new PendingOperationTracker());
            ISupplierLookupService lookupService = new SupplierLookupService(repo, auth);

            await RunCaseAsync("SUP-INT-01: Supplier insert, get, update, search, wildcard safety, and summary counts", async () =>
            {
                SupplierSummaryStatisticsDto initialStats = await service.GetSummaryStatisticsAsync();
                TestAssert.True(initialStats.TotalSuppliers >= 3, "Seed suppliers should be present.");

                uint id = await service.CreateAsync(new SupplierCreateRequest(
                    SupplierCode: "SUP-INT-101",
                    SupplierName: "Colombo 100% Meds_Co (ලංකා)",
                    ContactPerson: "Ruwan Silva",
                    Phone: "+94 11 234 5678",
                    Email: "ruwan@colombo100.example",
                    Address: "123 Union Place,\nColombo 02"));

                TestAssert.True(id > 0, "Inserted supplier ID must be > 0.");

                SupplierDetailsDto? details = await service.GetDetailsAsync(id);
                TestAssert.True(details is not null, "Inserted supplier must be retrieved.");
                TestAssert.Equal("Colombo 100% Meds_Co (ලංකා)", details!.Supplier.SupplierName, "Unicode and special characters must persist intact.");

                // Wildcard '%' in search must be escaped rather than matching everything
                IReadOnlyList<SupplierListItem> wildcardMatch = await service.SearchAsync(new SupplierSearchCriteria("100%", SupplierStatusFilter.All));
                TestAssert.Equal(1, wildcardMatch.Count, "Literal '%' search must match only the supplier containing '100%'.");

                IReadOnlyList<SupplierListItem> contactMatch = await service.SearchAsync(new SupplierSearchCriteria("Ruwan", SupplierStatusFilter.ActiveOnly));
                TestAssert.Equal(1, contactMatch.Count, "Search by contact person must succeed.");

                // Update without changing unique fields
                await service.UpdateAsync(new SupplierUpdateRequest(
                    SupplierId: id,
                    SupplierCode: "SUP-INT-101",
                    SupplierName: "Colombo 100% Meds_Co (ලංකා)",
                    ContactPerson: "Ruwan Silva Updated",
                    Phone: "011-234-5679",
                    Email: null,
                    Address: null,
                    ExpectedUpdatedAt: details.Supplier.UpdatedAt));

                SupplierDetailsDto updated = (await service.GetDetailsAsync(id))!;
                TestAssert.Equal("Ruwan Silva Updated", updated.Supplier.ContactPerson, "Contact person must update.");
                TestAssert.True(updated.Supplier.Email is null && updated.Supplier.Address is null, "Cleared optional fields must persist as NULL.");
            }, record);

            await RunCaseAsync("SUP-INT-02: Repository duplicate-key exception translation (uq_suppliers_code & uq_suppliers_name)", async () =>
            {
                InvalidOperationException dupCode = await CatchAsync<InvalidOperationException>(() => repo.CreateAsync(new Supplier
                {
                    SupplierCode = "SUP-001",
                    SupplierName = "Distinct Name For Duplicate Code Test",
                    Phone = "011-222-3333"
                }), "Duplicate supplier code must throw translated InvalidOperationException.");
                TestAssert.True(dupCode.Message.Contains("code", StringComparison.OrdinalIgnoreCase), "Translated message must mention code.");

                InvalidOperationException dupName = await CatchAsync<InvalidOperationException>(() => repo.CreateAsync(new Supplier
                {
                    SupplierCode = "SUP-INT-999",
                    SupplierName = "Lanka MedTech Distributors (Sample)",
                    Phone = "011-222-3333"
                }), "Duplicate supplier name must throw translated InvalidOperationException.");
                TestAssert.True(dupName.Message.Contains("name", StringComparison.OrdinalIgnoreCase), "Translated message must mention name.");
            }, record);

            await RunCaseAsync("SUP-INT-03: Deactivation, reactivation, active lookup exclusion & purchase history preservation", async () =>
            {
                uint supId = await service.CreateAsync(new SupplierCreateRequest(
                    "SUP-INT-HIST",
                    "Historical Test Distributor",
                    "Nimali",
                    "077-888-9900",
                    "hist@example.com",
                    "Galle"));

                // Insert sample RECEIVED, PENDING, and CANCELLED purchases directly in isolated DB
                await using (MySqlConnection conn = await db.OpenConnectionAsync())
                {
                    const string insertPurchaseSql = """
                        INSERT INTO purchases (
                            purchase_number, supplier_id, recorded_by_user_id, supplier_invoice_number,
                            purchase_date, subtotal_amount, discount_amount, total_amount, status
                        ) VALUES
                        ('PO-INT-001', @supId, @userId, 'SINV-01', '2026-10-01 10:00:00', 10000.00, 500.00, 9500.00, 'RECEIVED'),
                        ('PO-INT-002', @supId, @userId, 'SINV-02', '2026-10-02 11:00:00', 4000.00, 0.00, 4000.00, 'PENDING'),
                        ('PO-INT-003', @supId, @userId, NULL,       '2026-10-03 12:00:00', 2500.00, 0.00, 2500.00, 'CANCELLED');
                        """;
                    await using MySqlCommand cmd = new(insertPurchaseSql, conn);
                    cmd.Parameters.AddWithValue("@supId", supId);
                    cmd.Parameters.AddWithValue("@userId", operatorUserId);
                    await cmd.ExecuteNonQueryAsync();
                }

                // Deactivate supplier with existing purchases (must succeed and preserve purchases)
                await service.DeactivateAsync(supId);

                IReadOnlyList<SupplierListItem> inactiveMatches = await service.SearchAsync(new SupplierSearchCriteria("SUP-INT-HIST", SupplierStatusFilter.InactiveOnly));
                TestAssert.Equal(1, inactiveMatches.Count, "Deactivated supplier must appear in Inactive filter.");

                IReadOnlyList<SupplierLookupItem> activeLookup = await lookupService.SearchActiveSuppliersAsync("SUP-INT-HIST");
                TestAssert.Equal(0, activeLookup.Count, "Deactivated supplier must be excluded from active lookup.");
                TestAssert.True((await lookupService.GetActiveSupplierByIdAsync(supId)) is null, "GetActiveSupplierByIdAsync must exclude inactive supplier.");

                SupplierLookupItem? historicalRef = await lookupService.GetSupplierReferenceByIdAsync(supId);
                TestAssert.True(historicalRef is not null && historicalRef.SupplierCode == "SUP-INT-HIST",
                    "Historical supplier reference lookup must preserve inactive supplier.");

                SupplierPurchaseSummaryDto? summary = await service.GetPurchaseSummaryAsync(supId);
                TestAssert.True(summary is not null, "Purchase summary must be returned.");
                TestAssert.Equal(3, summary!.TotalPurchaseCount, "Total purchase record count should be 3.");
                TestAssert.Equal(1, summary.ReceivedPurchaseCount, "Received purchase count must exclude PENDING and CANCELLED.");
                TestAssert.Equal(9500.00m, summary.TotalExpenditureLkr, "Received expenditure must total LKR 9,500.00.");

                IReadOnlyList<PurchaseListItem> history = await service.GetPurchaseHistoryAsync(supId);
                TestAssert.Equal(3, history.Count, "All 3 historical purchase rows must be preserved and returned.");

                // Reactivate supplier
                await service.ActivateAsync(supId);
                TestAssert.True((await lookupService.GetActiveSupplierByIdAsync(supId)) is not null, "Reactivated supplier must appear in active lookup.");
            }, record);

            session.ClearSession(SessionEndReason.UserLogout);
        }
        finally
        {
            await DropIsolatedDatabaseAsync(baseConfig, password);
        }
    }

    private static async Task ProvisionIsolatedDatabaseAsync(
        DatabaseConfiguration baseConfig,
        string password,
        string schemaSqlPath,
        string seedSqlPath)
    {
        MySqlConnectionStringBuilder builder = new()
        {
            Server = baseConfig.Server,
            Port = baseConfig.Port,
            UserID = baseConfig.Username,
            Password = password
        };

        await using MySqlConnection conn = new(builder.ConnectionString);
        await conn.OpenAsync();
        await ExecuteScriptAsync(conn, $"DROP DATABASE IF EXISTS `{IsolatedDatabaseName}`; CREATE DATABASE `{IsolatedDatabaseName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;");

        string schemaSql = (await File.ReadAllTextAsync(schemaSqlPath)).Replace("medicare_pharmacy", IsolatedDatabaseName, StringComparison.OrdinalIgnoreCase);
        string seedSql = (await File.ReadAllTextAsync(seedSqlPath)).Replace("medicare_pharmacy", IsolatedDatabaseName, StringComparison.OrdinalIgnoreCase);

        await ExecuteScriptAsync(conn, schemaSql);
        await ExecuteScriptAsync(conn, seedSql);
    }

    private static async Task DropIsolatedDatabaseAsync(DatabaseConfiguration baseConfig, string password)
    {
        MySqlConnectionStringBuilder builder = new()
        {
            Server = baseConfig.Server,
            Port = baseConfig.Port,
            UserID = baseConfig.Username,
            Password = password
        };

        await using MySqlConnection conn = new(builder.ConnectionString);
        await conn.OpenAsync();
        await ExecuteScriptAsync(conn, $"DROP DATABASE IF EXISTS `{IsolatedDatabaseName}`;");
    }

    private static async Task ExecuteScriptAsync(MySqlConnection connection, string sqlScript)
    {
        IEnumerable<string> cleanedLines = sqlScript
            .Replace("\r\n", "\n")
            .Split('\n')
            .Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal));

        string cleaned = string.Join("\n", cleanedLines);
        foreach (string rawStatement in cleaned.Split(';'))
        {
            string statement = rawStatement.Trim();
            if (statement.Length == 0)
            {
                continue;
            }

            await using MySqlCommand cmd = new(statement, connection);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    private static async Task<uint> SeedIsolatedOperatorAsync(DatabaseConnection db)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand roleCmd = new("SELECT role_id FROM roles WHERE role_name = 'Inventory Manager' LIMIT 1;", conn);
        uint roleId = Convert.ToUInt32(await roleCmd.ExecuteScalarAsync());

        string hash = $"TESTHASH${Convert.ToHexString(RandomNumberGenerator.GetBytes(32))}";
        await using MySqlCommand userCmd = new("""
            INSERT INTO users (role_id, username, password_hash, full_name, is_active)
            VALUES (@roleId, 'sup_test_invmgr', @hash, 'Supplier Integration Inventory Manager', 1);
            """, conn);
        userCmd.Parameters.AddWithValue("@roleId", roleId);
        userCmd.Parameters.AddWithValue("@hash", hash);
        await userCmd.ExecuteNonQueryAsync();
        return checked((uint)userCmd.LastInsertedId);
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

        throw new DirectoryNotFoundException("Could not locate MediCarePharmacy.slnx repository root.");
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
