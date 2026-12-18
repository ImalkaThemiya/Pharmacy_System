using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Services.Purchasing;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Purchasing;

/// <summary>
/// MySQL implementation of <see cref="ISupplierRepository"/> using <see cref="MySqlConnector"/>
/// and parameterized queries against the <c>suppliers</c> and <c>purchases</c> tables.
/// </summary>
public sealed class SupplierRepository : ISupplierRepository
{
    private const string SupplierColumnsSql = """
        supplier_id,
        supplier_code,
        supplier_name,
        contact_person,
        phone,
        email,
        address,
        is_active,
        created_at,
        updated_at
        """;

    private readonly DatabaseConnection _databaseConnection;

    public SupplierRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<IReadOnlyList<SupplierListItem>> SearchAsync(
        SupplierSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        SupplierSearchCriteria effectiveCriteria = criteria ?? new SupplierSearchCriteria();
        string? searchPattern = BuildLikePattern(effectiveCriteria.SearchText);
        int? activeFlag = effectiveCriteria.StatusFilter switch
        {
            SupplierStatusFilter.ActiveOnly => 1,
            SupplierStatusFilter.InactiveOnly => 0,
            _ => null
        };

        const string sql = """
            SELECT
                supplier_id,
                supplier_code,
                supplier_name,
                contact_person,
                phone,
                email,
                is_active,
                updated_at
            FROM suppliers
            WHERE (@isActive IS NULL OR is_active = @isActive)
              AND (
                  @searchPattern IS NULL
                  OR supplier_code LIKE @searchPattern ESCAPE '|'
                  OR supplier_name LIKE @searchPattern ESCAPE '|'
                  OR COALESCE(contact_person, '') LIKE @searchPattern ESCAPE '|'
                  OR phone LIKE @searchPattern ESCAPE '|'
                  OR COALESCE(email, '') LIKE @searchPattern ESCAPE '|'
              )
            ORDER BY supplier_name ASC, supplier_id ASC;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@isActive", activeFlag.HasValue ? activeFlag.Value : DBNull.Value);
            command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            List<SupplierListItem> items = new();
            int contactOrdinal = reader.GetOrdinal("contact_person");
            int emailOrdinal = reader.GetOrdinal("email");

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                items.Add(new SupplierListItem(
                    SupplierId: reader.GetUInt32("supplier_id"),
                    SupplierCode: reader.GetString("supplier_code"),
                    SupplierName: reader.GetString("supplier_name"),
                    ContactPerson: reader.IsDBNull(contactOrdinal) ? null : reader.GetString(contactOrdinal),
                    Phone: reader.GetString("phone"),
                    Email: reader.IsDBNull(emailOrdinal) ? null : reader.GetString(emailOrdinal),
                    IsActive: reader.GetBoolean("is_active"),
                    UpdatedAt: reader.GetDateTime("updated_at")));
            }

            return (IReadOnlyList<SupplierListItem>)items;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Supplier?> GetByIdAsync(uint supplierId, CancellationToken cancellationToken = default)
    {
        if (supplierId == 0)
        {
            return null;
        }

        string sql = $"""
            SELECT {SupplierColumnsSql}
            FROM suppliers
            WHERE supplier_id = @supplierId
            LIMIT 1;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@supplierId", supplierId);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? MapSupplier(reader)
                : null;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Supplier?> GetByIdForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (supplierId == 0)
        {
            return null;
        }

        string sql = $"""
            SELECT {SupplierColumnsSql}
            FROM suppliers
            WHERE supplier_id = @supplierId
            LIMIT 1
            FOR UPDATE;
            """;

        return await ExecuteOnConnectionAsync(async () =>
        {
            await using MySqlCommand command = new(sql, connection, transaction);
            command.Parameters.AddWithValue("@supplierId", supplierId);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? MapSupplier(reader)
                : null;
        }).ConfigureAwait(false);
    }

    public async Task<bool> ExistsByCodeAsync(
        string supplierCode,
        uint? excludeSupplierId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(supplierCode))
        {
            return false;
        }

        const string sql = """
            SELECT 1
            FROM suppliers
            WHERE supplier_code = @supplierCode
              AND (@excludeSupplierId IS NULL OR supplier_id <> @excludeSupplierId)
            LIMIT 1;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@supplierCode", supplierCode.Trim());
            command.Parameters.AddWithValue("@excludeSupplierId", excludeSupplierId.HasValue ? excludeSupplierId.Value : DBNull.Value);

            object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return result is not null;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ExistsByNameAsync(
        string supplierName,
        uint? excludeSupplierId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(supplierName))
        {
            return false;
        }

        const string sql = """
            SELECT 1
            FROM suppliers
            WHERE supplier_name = @supplierName
              AND (@excludeSupplierId IS NULL OR supplier_id <> @excludeSupplierId)
            LIMIT 1;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@supplierName", supplierName.Trim());
            command.Parameters.AddWithValue("@excludeSupplierId", excludeSupplierId.HasValue ? excludeSupplierId.Value : DBNull.Value);

            object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return result is not null;
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task<uint> CreateAsync(Supplier supplier, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(supplier);

        return ExecuteAsync(
            connection => CreateCoreAsync(connection, transaction: null, supplier, cancellationToken),
            cancellationToken);
    }

    public Task<uint> CreateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        Supplier supplier,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(supplier);

        return ExecuteOnConnectionAsync(
            () => CreateCoreAsync(connection, transaction, supplier, cancellationToken));
    }

    public Task UpdateAsync(Supplier supplier, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(supplier);

        return ExecuteAsync(
            connection => UpdateCoreAsync(connection, transaction: null, supplier, cancellationToken),
            cancellationToken);
    }

    public Task UpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        Supplier supplier,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(supplier);

        return ExecuteOnConnectionAsync(
            () => UpdateCoreAsync(connection, transaction, supplier, cancellationToken));
    }

    public Task SetActiveStatusAsync(uint supplierId, bool isActive, CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(
            connection => SetActiveStatusCoreAsync(connection, transaction: null, supplierId, isActive, cancellationToken),
            cancellationToken);
    }

    public Task SetActiveStatusAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint supplierId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        return ExecuteOnConnectionAsync(
            () => SetActiveStatusCoreAsync(connection, transaction, supplierId, isActive, cancellationToken));
    }

    public async Task<IReadOnlyList<SupplierLookupItem>> GetActiveLookupItemsAsync(
        string? searchTerm = null,
        CancellationToken cancellationToken = default)
    {
        string? searchPattern = BuildLikePattern(searchTerm);

        const string sql = """
            SELECT
                supplier_id,
                supplier_code,
                supplier_name
            FROM suppliers
            WHERE is_active = 1
              AND (
                  @searchPattern IS NULL
                  OR supplier_code LIKE @searchPattern ESCAPE '|'
                  OR supplier_name LIKE @searchPattern ESCAPE '|'
              )
            ORDER BY supplier_name ASC, supplier_id ASC;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            List<SupplierLookupItem> items = new();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                items.Add(MapLookupItem(reader));
            }

            return (IReadOnlyList<SupplierLookupItem>)items;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SupplierLookupItem?> GetLookupByIdAsync(
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        if (supplierId == 0)
        {
            return null;
        }

        const string sql = """
            SELECT
                supplier_id,
                supplier_code,
                supplier_name
            FROM suppliers
            WHERE supplier_id = @supplierId
            LIMIT 1;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@supplierId", supplierId);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? MapLookupItem(reader)
                : null;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SupplierPurchaseSummaryDto?> GetPurchaseSummaryAsync(
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        if (supplierId == 0)
        {
            return null;
        }

        const string sql = """
            SELECT
                s.supplier_id,
                s.supplier_code,
                s.supplier_name,
                s.is_active,
                COUNT(p.purchase_id) AS total_purchase_count,
                COALESCE(SUM(CASE WHEN p.status = 'RECEIVED' THEN 1 ELSE 0 END), 0) AS received_purchase_count,
                COALESCE(SUM(CASE WHEN p.status = 'RECEIVED' THEN p.total_amount ELSE 0.00 END), 0.00) AS total_expenditure_lkr,
                MAX(CASE WHEN p.status = 'RECEIVED' THEN p.purchase_date ELSE NULL END) AS last_purchase_date
            FROM suppliers s
            LEFT JOIN purchases p ON p.supplier_id = s.supplier_id
            WHERE s.supplier_id = @supplierId
            GROUP BY s.supplier_id, s.supplier_code, s.supplier_name, s.is_active
            LIMIT 1;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@supplierId", supplierId);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            int lastDateOrdinal = reader.GetOrdinal("last_purchase_date");
            return new SupplierPurchaseSummaryDto(
                SupplierId: reader.GetUInt32("supplier_id"),
                SupplierCode: reader.GetString("supplier_code"),
                SupplierName: reader.GetString("supplier_name"),
                IsActive: reader.GetBoolean("is_active"),
                ReceivedPurchaseCount: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("received_purchase_count"))),
                TotalExpenditureLkr: reader.GetDecimal("total_expenditure_lkr"),
                LastPurchaseDate: reader.IsDBNull(lastDateOrdinal) ? null : reader.GetDateTime(lastDateOrdinal),
                TotalPurchaseCount: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_purchase_count"))));
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SupplierSummaryStatisticsDto> GetSummaryStatisticsAsync(
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                COUNT(*) AS total_suppliers,
                COALESCE(SUM(CASE WHEN is_active = 1 THEN 1 ELSE 0 END), 0) AS active_suppliers,
                COALESCE(SUM(CASE WHEN is_active = 0 THEN 1 ELSE 0 END), 0) AS inactive_suppliers
            FROM suppliers;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new SupplierSummaryStatisticsDto(0, 0, 0);
            }

            return new SupplierSummaryStatisticsDto(
                TotalSuppliers: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_suppliers"))),
                ActiveSuppliers: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("active_suppliers"))),
                InactiveSuppliers: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("inactive_suppliers"))));
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PurchaseListItem>> GetPurchaseHistoryAsync(
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        if (supplierId == 0)
        {
            return Array.Empty<PurchaseListItem>();
        }

        const string sql = """
            SELECT
                p.purchase_id,
                p.purchase_number,
                p.supplier_id,
                s.supplier_code,
                s.supplier_name,
                p.supplier_invoice_number,
                p.purchase_date,
                COALESCE(pi_agg.line_count, 0) AS line_count,
                COALESCE(pi_agg.total_units, 0) AS total_units,
                p.subtotal_amount,
                p.discount_amount,
                p.total_amount,
                p.status,
                u.username AS recorded_by_username
            FROM purchases p
            INNER JOIN suppliers s ON s.supplier_id = p.supplier_id
            INNER JOIN users u ON u.user_id = p.recorded_by_user_id
            LEFT JOIN (
                SELECT
                    purchase_id,
                    COUNT(*) AS line_count,
                    COALESCE(SUM(quantity), 0) AS total_units
                FROM purchase_items
                GROUP BY purchase_id
            ) pi_agg ON pi_agg.purchase_id = p.purchase_id
            WHERE p.supplier_id = @supplierId
            ORDER BY p.purchase_date DESC, p.purchase_id DESC;
            """;

        return await ExecuteAsync(async connection =>
        {
            await using MySqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@supplierId", supplierId);

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            List<PurchaseListItem> items = new();
            int invoiceOrdinal = reader.GetOrdinal("supplier_invoice_number");

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                items.Add(new PurchaseListItem(
                    PurchaseId: reader.GetUInt32("purchase_id"),
                    PurchaseNumber: reader.GetString("purchase_number"),
                    SupplierId: reader.GetUInt32("supplier_id"),
                    SupplierCode: reader.GetString("supplier_code"),
                    SupplierName: reader.GetString("supplier_name"),
                    SupplierInvoiceNumber: reader.IsDBNull(invoiceOrdinal) ? null : reader.GetString(invoiceOrdinal),
                    PurchaseDate: reader.GetDateTime("purchase_date"),
                    LineCount: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("line_count"))),
                    TotalUnits: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_units"))),
                    SubtotalAmountLkr: reader.GetDecimal("subtotal_amount"),
                    DiscountAmountLkr: reader.GetDecimal("discount_amount"),
                    TotalAmountLkr: reader.GetDecimal("total_amount"),
                    Status: PurchaseStatusMapper.Parse(reader.GetString("status")),
                    RecordedByUsername: reader.GetString("recorded_by_username")));
            }

            return (IReadOnlyList<PurchaseListItem>)items;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<uint> CreateCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        Supplier supplier,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO suppliers (
                supplier_code,
                supplier_name,
                contact_person,
                phone,
                email,
                address,
                is_active
            )
            VALUES (
                @supplierCode,
                @supplierName,
                @contactPerson,
                @phone,
                @email,
                @address,
                @isActive
            );
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        BindSupplierParameters(command, supplier);
        command.Parameters.AddWithValue("@isActive", supplier.IsActive ? 1 : 0);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return checked((uint)command.LastInsertedId);
    }

    private static async Task UpdateCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        Supplier supplier,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE suppliers
            SET supplier_code = @supplierCode,
                supplier_name = @supplierName,
                contact_person = @contactPerson,
                phone = @phone,
                email = @email,
                address = @address
            WHERE supplier_id = @supplierId;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@supplierId", supplier.SupplierId);
        BindSupplierParameters(command, supplier);

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affectedRows == 0 && !await SupplierExistsCoreAsync(connection, transaction, supplier.SupplierId, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Supplier (ID {supplier.SupplierId}) was not found. It may have been removed.");
        }
    }

    private static async Task SetActiveStatusCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint supplierId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE suppliers
            SET is_active = @isActive
            WHERE supplier_id = @supplierId;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@supplierId", supplierId);
        command.Parameters.AddWithValue("@isActive", isActive ? 1 : 0);

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affectedRows == 0 && !await SupplierExistsCoreAsync(connection, transaction, supplierId, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Supplier (ID {supplierId}) was not found.");
        }
    }

    private static async Task<bool> SupplierExistsCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        uint supplierId,
        CancellationToken cancellationToken)
    {
        const string sql = "SELECT 1 FROM suppliers WHERE supplier_id = @supplierId LIMIT 1;";
        await using MySqlCommand existsCmd = new(sql, connection, transaction);
        existsCmd.Parameters.AddWithValue("@supplierId", supplierId);
        object? result = await existsCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null;
    }

    private static void BindSupplierParameters(MySqlCommand command, Supplier supplier)
    {
        command.Parameters.AddWithValue("@supplierCode", supplier.SupplierCode.Trim());
        command.Parameters.AddWithValue("@supplierName", supplier.SupplierName.Trim());
        command.Parameters.AddWithValue("@contactPerson", NormalizeOptionalText(supplier.ContactPerson));
        command.Parameters.AddWithValue("@phone", supplier.Phone.Trim());
        command.Parameters.AddWithValue("@email", NormalizeOptionalText(supplier.Email));
        command.Parameters.AddWithValue("@address", NormalizeOptionalText(supplier.Address));
    }

    private static object NormalizeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();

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

    private static Supplier MapSupplier(MySqlDataReader reader)
    {
        int contactOrdinal = reader.GetOrdinal("contact_person");
        int emailOrdinal = reader.GetOrdinal("email");
        int addressOrdinal = reader.GetOrdinal("address");

        return new Supplier
        {
            SupplierId = reader.GetUInt32("supplier_id"),
            SupplierCode = reader.GetString("supplier_code"),
            SupplierName = reader.GetString("supplier_name"),
            ContactPerson = reader.IsDBNull(contactOrdinal) ? null : reader.GetString(contactOrdinal),
            Phone = reader.GetString("phone"),
            Email = reader.IsDBNull(emailOrdinal) ? null : reader.GetString(emailOrdinal),
            Address = reader.IsDBNull(addressOrdinal) ? null : reader.GetString(addressOrdinal),
            IsActive = reader.GetBoolean("is_active"),
            CreatedAt = reader.GetDateTime("created_at"),
            UpdatedAt = reader.GetDateTime("updated_at")
        };
    }

    private static SupplierLookupItem MapLookupItem(MySqlDataReader reader) =>
        new(
            SupplierId: reader.GetUInt32("supplier_id"),
            SupplierCode: reader.GetString("supplier_code"),
            SupplierName: reader.GetString("supplier_name"));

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
        catch (Exception ex) when (ex is MySqlException or TimeoutException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier");
        }
    }

    private async Task ExecuteAsync(
        Func<MySqlConnection, Task> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            await using MySqlConnection connection = await _databaseConnection
                .OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);
            await operation(connection).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MySqlException or TimeoutException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier");
        }
    }

    private static async Task<T> ExecuteOnConnectionAsync<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MySqlException or TimeoutException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier");
        }
    }

    private static async Task ExecuteOnConnectionAsync(Func<Task> operation)
    {
        try
        {
            await operation().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MySqlException or TimeoutException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier");
        }
    }
}
