using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Sales;

/// <summary>
/// MySQL implementation of <see cref="ICustomerRepository"/> using <see cref="MySqlConnector"/>
/// and parameterized SQL queries against <c>customers</c> (and read-only <c>sales</c> history joins).
/// Never issues physical <c>DELETE</c> statements against <c>customers</c>.
/// </summary>
public sealed class CustomerRepository : ICustomerRepository
{
    private const string CustomerColumnsSql = """
        customer_id,
        full_name,
        phone,
        email,
        address,
        is_active,
        created_at,
        updated_at
        """;

    private readonly DatabaseConnection _databaseConnection;

    public CustomerRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<IReadOnlyList<CustomerListItem>> SearchAsync(
        CustomerSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        CustomerSearchCriteria effective = criteria ?? new CustomerSearchCriteria();
        string? searchPattern = BuildLikePattern(effective.SearchTerm);
        int? activeFlag = effective.StatusFilter switch
        {
            CustomerStatusFilter.ActiveOnly => 1,
            CustomerStatusFilter.InactiveOnly => 0,
            _ => null
        };

        const string sql = """
            SELECT
                customer_id,
                full_name,
                phone,
                email,
                address,
                is_active,
                created_at,
                updated_at
            FROM customers
            WHERE (@isActive IS NULL OR is_active = @isActive)
              AND (
                  @searchPattern IS NULL
                  OR full_name LIKE @searchPattern ESCAPE '|'
                  OR COALESCE(phone, '') LIKE @searchPattern ESCAPE '|'
                  OR COALESCE(email, '') LIKE @searchPattern ESCAPE '|'
              )
            ORDER BY full_name ASC, customer_id ASC;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@isActive", activeFlag.HasValue ? activeFlag.Value : DBNull.Value);
            command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            List<CustomerListItem> items = new();
            int phoneOrdinal = reader.GetOrdinal("phone");
            int emailOrdinal = reader.GetOrdinal("email");
            int addressOrdinal = reader.GetOrdinal("address");

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                items.Add(new CustomerListItem(
                    CustomerId: reader.GetUInt32("customer_id"),
                    FullName: reader.GetString("full_name"),
                    Phone: reader.IsDBNull(phoneOrdinal) ? null : reader.GetString(phoneOrdinal),
                    Email: reader.IsDBNull(emailOrdinal) ? null : reader.GetString(emailOrdinal),
                    Address: reader.IsDBNull(addressOrdinal) ? null : reader.GetString(addressOrdinal),
                    IsActive: reader.GetBoolean("is_active"),
                    CreatedAt: reader.GetDateTime("created_at"),
                    UpdatedAt: reader.GetDateTime("updated_at")));
            }

            return (IReadOnlyList<CustomerListItem>)items;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<CustomerStatusCountsDto> GetStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                COUNT(*) AS total_count,
                COALESCE(SUM(CASE WHEN is_active = 1 THEN 1 ELSE 0 END), 0) AS active_count,
                COALESCE(SUM(CASE WHEN is_active = 0 THEN 1 ELSE 0 END), 0) AS inactive_count
            FROM customers;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new CustomerStatusCountsDto(0, 0, 0);
            }

            return new CustomerStatusCountsDto(
                TotalCount: reader.GetInt32("total_count"),
                ActiveCount: reader.GetInt32("active_count"),
                InactiveCount: reader.GetInt32("inactive_count"));
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Customer?> GetByIdAsync(uint customerId, CancellationToken cancellationToken = default)
    {
        if (customerId == 0)
        {
            return null;
        }

        string sql = $"""
            SELECT {CustomerColumnsSql}
            FROM customers
            WHERE customer_id = @customerId
            LIMIT 1;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@customerId", customerId);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return MapCustomer(reader);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Customer?> GetByIdForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint customerId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (customerId == 0)
        {
            return null;
        }

        string sql = $"""
            SELECT {CustomerColumnsSql}
            FROM customers
            WHERE customer_id = @customerId
            LIMIT 1
            FOR UPDATE;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@customerId", customerId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return MapCustomer(reader);
    }

    public async Task<bool> ExistsByPhoneAsync(
        string phone,
        uint? excludeCustomerId = null,
        CancellationToken cancellationToken = default)
    {
        string? normalizedPhone = Customer.NormalizeOptionalText(phone);
        if (normalizedPhone is null)
        {
            return false;
        }

        const string sql = """
            SELECT 1
            FROM customers
            WHERE phone = @phone
              AND (@excludeId IS NULL OR customer_id <> @excludeId)
            LIMIT 1;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@phone", normalizedPhone);
            command.Parameters.AddWithValue("@excludeId", excludeCustomerId.HasValue ? excludeCustomerId.Value : DBNull.Value);

            object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return scalar is not null && scalar != DBNull.Value;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<uint> CreateAsync(Customer customer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customer);

        const string sql = """
            INSERT INTO customers (full_name, phone, email, address, is_active)
            VALUES (@fullName, @phone, @email, @address, @isActive);
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@fullName", customer.FullName.Trim());
            command.Parameters.AddWithValue("@phone", ToDbNullable(Customer.NormalizeOptionalText(customer.Phone)));
            command.Parameters.AddWithValue("@email", ToDbNullable(Customer.NormalizeOptionalText(customer.Email)));
            command.Parameters.AddWithValue("@address", ToDbNullable(Customer.NormalizeOptionalText(customer.Address)));
            command.Parameters.AddWithValue("@isActive", customer.IsActive ? 1 : 0);

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return checked((uint)command.LastInsertedId);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> UpdateAsync(Customer customer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customer);

        const string sql = """
            UPDATE customers
            SET full_name = @fullName,
                phone = @phone,
                email = @email,
                address = @address
            WHERE customer_id = @customerId;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@fullName", customer.FullName.Trim());
            command.Parameters.AddWithValue("@phone", ToDbNullable(Customer.NormalizeOptionalText(customer.Phone)));
            command.Parameters.AddWithValue("@email", ToDbNullable(Customer.NormalizeOptionalText(customer.Email)));
            command.Parameters.AddWithValue("@address", ToDbNullable(Customer.NormalizeOptionalText(customer.Address)));
            command.Parameters.AddWithValue("@customerId", customer.CustomerId);

            int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return affected > 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> SetActiveStatusAsync(
        uint customerId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        if (customerId == 0)
        {
            return false;
        }

        const string sql = """
            UPDATE customers
            SET is_active = @isActive
            WHERE customer_id = @customerId;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@isActive", isActive ? 1 : 0);
            command.Parameters.AddWithValue("@customerId", customerId);

            int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return affected > 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CustomerLookupItem>> GetActiveLookupItemsAsync(
        string? searchTerm = null,
        CancellationToken cancellationToken = default)
    {
        string? searchPattern = BuildLikePattern(searchTerm);

        const string sql = """
            SELECT customer_id, full_name, phone
            FROM customers
            WHERE is_active = 1
              AND (
                  @searchPattern IS NULL
                  OR full_name LIKE @searchPattern ESCAPE '|'
                  OR COALESCE(phone, '') LIKE @searchPattern ESCAPE '|'
              )
            ORDER BY full_name ASC, customer_id ASC
            LIMIT 100;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            List<CustomerLookupItem> items = new();
            int phoneOrdinal = reader.GetOrdinal("phone");

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                items.Add(new CustomerLookupItem(
                    CustomerId: reader.GetUInt32("customer_id"),
                    FullName: reader.GetString("full_name"),
                    Phone: reader.IsDBNull(phoneOrdinal) ? null : reader.GetString(phoneOrdinal)));
            }

            return (IReadOnlyList<CustomerLookupItem>)items;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<CustomerLookupItem?> GetActiveLookupByIdAsync(
        uint customerId,
        CancellationToken cancellationToken = default)
    {
        if (customerId == 0)
        {
            return null;
        }

        const string sql = """
            SELECT customer_id, full_name, phone
            FROM customers
            WHERE customer_id = @customerId
              AND is_active = 1
            LIMIT 1;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@customerId", customerId);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            int phoneOrdinal = reader.GetOrdinal("phone");
            return new CustomerLookupItem(
                CustomerId: reader.GetUInt32("customer_id"),
                FullName: reader.GetString("full_name"),
                Phone: reader.IsDBNull(phoneOrdinal) ? null : reader.GetString(phoneOrdinal));
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<CustomerLookupItem?> GetActiveLookupByPhoneAsync(
        string phone,
        CancellationToken cancellationToken = default)
    {
        string? normalizedPhone = Customer.NormalizeOptionalText(phone);
        if (normalizedPhone is null)
        {
            return null;
        }

        const string sql = """
            SELECT customer_id, full_name, phone
            FROM customers
            WHERE phone = @phone
              AND is_active = 1
            LIMIT 1;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@phone", normalizedPhone);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            int phoneOrdinal = reader.GetOrdinal("phone");
            return new CustomerLookupItem(
                CustomerId: reader.GetUInt32("customer_id"),
                FullName: reader.GetString("full_name"),
                Phone: reader.IsDBNull(phoneOrdinal) ? null : reader.GetString(phoneOrdinal));
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<CustomerSalesSummaryDto?> GetSalesSummaryAsync(
        uint customerId,
        uint? restrictToCashierUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (customerId == 0)
        {
            return null;
        }

        // Header-level aggregation avoids double-counting when sales have multiple items/payments.
        const string sql = """
            SELECT
                c.customer_id,
                c.full_name,
                c.is_active,
                COUNT(s.sale_id) AS total_sale_count,
                COALESCE(SUM(CASE WHEN s.status = 'COMPLETED' THEN 1 ELSE 0 END), 0) AS completed_sale_count,
                COALESCE(SUM(CASE WHEN s.status = 'COMPLETED' THEN s.total_amount ELSE 0.00 END), 0.00) AS total_spent_lkr,
                MAX(CASE WHEN s.status = 'COMPLETED' THEN s.sale_date ELSE NULL END) AS last_sale_date
            FROM customers c
            LEFT JOIN sales s
                ON s.customer_id = c.customer_id
               AND (@cashierUserId IS NULL OR s.cashier_user_id = @cashierUserId)
            WHERE c.customer_id = @customerId
            GROUP BY c.customer_id, c.full_name, c.is_active;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@customerId", customerId);
            command.Parameters.AddWithValue("@cashierUserId", restrictToCashierUserId.HasValue ? restrictToCashierUserId.Value : DBNull.Value);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            int lastDateOrdinal = reader.GetOrdinal("last_sale_date");
            return new CustomerSalesSummaryDto(
                CustomerId: reader.GetUInt32("customer_id"),
                FullName: reader.GetString("full_name"),
                IsActive: reader.GetBoolean("is_active"),
                CompletedSaleCount: reader.GetInt32("completed_sale_count"),
                TotalSpentLkr: reader.GetDecimal("total_spent_lkr"),
                LastSaleDate: reader.IsDBNull(lastDateOrdinal) ? null : reader.GetDateTime(lastDateOrdinal),
                TotalSaleCount: reader.GetInt32("total_sale_count"));
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SaleListItem>> GetSalesHistoryAsync(
        uint customerId,
        uint? restrictToCashierUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (customerId == 0)
        {
            return Array.Empty<SaleListItem>();
        }

        const string sql = """
            SELECT
                s.sale_id,
                s.invoice_number,
                s.cashier_user_id,
                u.username AS cashier_username,
                u.full_name AS cashier_full_name,
                s.customer_id,
                c.full_name AS customer_name,
                s.sale_date,
                COALESCE(si_agg.line_count, 0) AS line_count,
                COALESCE(si_agg.total_units, 0) AS total_units,
                s.subtotal_amount,
                s.discount_amount,
                s.total_amount,
                s.status,
                COALESCE(pay_agg.methods_summary, '—') AS payment_methods_summary
            FROM sales s
            INNER JOIN users u ON u.user_id = s.cashier_user_id
            LEFT JOIN customers c ON c.customer_id = s.customer_id
            LEFT JOIN (
                SELECT sale_id, COUNT(*) AS line_count, COALESCE(SUM(quantity), 0) AS total_units
                FROM sale_items
                GROUP BY sale_id
            ) si_agg ON si_agg.sale_id = s.sale_id
            LEFT JOIN (
                SELECT sale_id, GROUP_CONCAT(DISTINCT payment_method ORDER BY payment_method SEPARATOR ', ') AS methods_summary
                FROM payments
                GROUP BY sale_id
            ) pay_agg ON pay_agg.sale_id = s.sale_id
            WHERE s.customer_id = @customerId
              AND (@cashierUserId IS NULL OR s.cashier_user_id = @cashierUserId)
            ORDER BY s.sale_date DESC, s.sale_id DESC
            LIMIT 100;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@customerId", customerId);
            command.Parameters.AddWithValue("@cashierUserId", restrictToCashierUserId.HasValue ? restrictToCashierUserId.Value : DBNull.Value);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            List<SaleListItem> rows = new();
            int customerIdOrdinal = reader.GetOrdinal("customer_id");
            int customerNameOrdinal = reader.GetOrdinal("customer_name");

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add(new SaleListItem(
                    SaleId: reader.GetUInt32("sale_id"),
                    InvoiceNumber: reader.GetString("invoice_number"),
                    CashierUserId: reader.GetUInt32("cashier_user_id"),
                    CashierUsername: reader.GetString("cashier_username"),
                    CashierFullName: reader.GetString("cashier_full_name"),
                    CustomerId: reader.IsDBNull(customerIdOrdinal) ? null : reader.GetUInt32(customerIdOrdinal),
                    CustomerName: reader.IsDBNull(customerNameOrdinal) ? null : reader.GetString(customerNameOrdinal),
                    SaleDate: reader.GetDateTime("sale_date"),
                    LineCount: reader.GetInt32("line_count"),
                    TotalUnits: reader.GetInt32("total_units"),
                    SubtotalAmountLkr: reader.GetDecimal("subtotal_amount"),
                    DiscountAmountLkr: reader.GetDecimal("discount_amount"),
                    TotalAmountLkr: reader.GetDecimal("total_amount"),
                    Status: SalesEnumMapper.ParseSaleStatus(reader.GetString("status")),
                    PaymentMethodsSummary: FormatPaymentMethodsSummary(reader.GetString("payment_methods_summary"))));
            }

            return (IReadOnlyList<SaleListItem>)rows;
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> ExecuteAsync<T>(
        Func<MySqlConnection, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            await using MySqlConnection connection = await _databaseConnection
                .OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);

            return await operation(connection).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "customer");
        }
    }

    private static Customer MapCustomer(MySqlDataReader reader)
    {
        int phoneOrdinal = reader.GetOrdinal("phone");
        int emailOrdinal = reader.GetOrdinal("email");
        int addressOrdinal = reader.GetOrdinal("address");

        return new Customer
        {
            CustomerId = reader.GetUInt32("customer_id"),
            FullName = reader.GetString("full_name"),
            Phone = reader.IsDBNull(phoneOrdinal) ? null : reader.GetString(phoneOrdinal),
            Email = reader.IsDBNull(emailOrdinal) ? null : reader.GetString(emailOrdinal),
            Address = reader.IsDBNull(addressOrdinal) ? null : reader.GetString(addressOrdinal),
            IsActive = reader.GetBoolean("is_active"),
            CreatedAt = reader.GetDateTime("created_at"),
            UpdatedAt = reader.GetDateTime("updated_at")
        };
    }

    private static object ToDbNullable(string? value) =>
        value is null ? DBNull.Value : value;

    private static string? BuildLikePattern(string? searchTerm)
    {
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return null;
        }

        string escaped = searchTerm.Trim()
            .Replace("|", "||", StringComparison.Ordinal)
            .Replace("%", "|%", StringComparison.Ordinal)
            .Replace("_", "|_", StringComparison.Ordinal);

        return $"%{escaped}%";
    }

    private static string FormatPaymentMethodsSummary(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "—")
        {
            return "—";
        }

        string[] parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        List<string> labels = new(parts.Length);
        foreach (string part in parts)
        {
            labels.Add(SalesEnumMapper.TryParsePaymentMethod(part, out PaymentMethod method)
                ? method.ToDisplayLabel()
                : part);
        }

        return string.Join(", ", labels);
    }
}
