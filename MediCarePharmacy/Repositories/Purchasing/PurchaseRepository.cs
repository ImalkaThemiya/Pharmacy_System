using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Purchasing;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Purchasing;

/// <summary>
/// MySQL implementation of <see cref="IPurchaseRepository"/> using <see cref="MySqlConnector"/>.
/// All transactional write and locking methods accept an external <see cref="MySqlConnection"/>
/// and <see cref="MySqlTransaction"/> and never open, commit, or roll back transactions independently.
/// </summary>
public sealed class PurchaseRepository : IPurchaseRepository
{
    private readonly DatabaseConnection _databaseConnection;

    public PurchaseRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<uint> CreatePurchaseHeaderAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        Purchase purchase,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(purchase);

        const string sql = """
            INSERT INTO purchases (
                purchase_number,
                supplier_id,
                recorded_by_user_id,
                supplier_invoice_number,
                purchase_date,
                subtotal_amount,
                discount_amount,
                total_amount,
                status,
                notes
            )
            VALUES (
                @purchaseNumber,
                @supplierId,
                @recordedByUserId,
                @supplierInvoiceNumber,
                @purchaseDate,
                @subtotalAmount,
                @discountAmount,
                @totalAmount,
                @status,
                @notes
            );
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@purchaseNumber", purchase.PurchaseNumber.Trim());
        command.Parameters.AddWithValue("@supplierId", purchase.SupplierId);
        command.Parameters.AddWithValue("@recordedByUserId", purchase.RecordedByUserId);
        command.Parameters.AddWithValue(
            "@supplierInvoiceNumber",
            string.IsNullOrWhiteSpace(purchase.SupplierInvoiceNumber)
                ? DBNull.Value
                : purchase.SupplierInvoiceNumber.Trim());
        command.Parameters.AddWithValue("@purchaseDate", purchase.PurchaseDate);
        command.Parameters.AddWithValue("@subtotalAmount", purchase.SubtotalAmount);
        command.Parameters.AddWithValue("@discountAmount", purchase.DiscountAmount);
        command.Parameters.AddWithValue("@totalAmount", purchase.TotalAmount);
        command.Parameters.AddWithValue("@status", purchase.Status.ToDbValue());
        command.Parameters.AddWithValue(
            "@notes",
            string.IsNullOrWhiteSpace(purchase.Notes) ? DBNull.Value : purchase.Notes.Trim());

        int rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (rowsAffected != 1 || command.LastInsertedId <= 0)
        {
            throw new InvalidOperationException("Failed to insert purchase header record.");
        }

        return checked((uint)command.LastInsertedId);
    }

    public async Task<uint> CreatePurchaseItemAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        PurchaseItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(item);

        const string sql = """
            INSERT INTO purchase_items (
                purchase_id,
                medicine_id,
                batch_number,
                manufacture_date,
                expiry_date,
                quantity,
                unit_purchase_price,
                unit_selling_price,
                line_total
            )
            VALUES (
                @purchaseId,
                @medicineId,
                @batchNumber,
                @manufactureDate,
                @expiryDate,
                @quantity,
                @unitPurchasePrice,
                @unitSellingPrice,
                @lineTotal
            );
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@purchaseId", item.PurchaseId);
        command.Parameters.AddWithValue("@medicineId", item.MedicineId);
        command.Parameters.AddWithValue("@batchNumber", item.BatchNumber.Trim());
        command.Parameters.AddWithValue(
            "@manufactureDate",
            item.ManufactureDate.HasValue
                ? item.ManufactureDate.Value.ToDateTime(TimeOnly.MinValue)
                : DBNull.Value);
        command.Parameters.AddWithValue("@expiryDate", item.ExpiryDate.ToDateTime(TimeOnly.MinValue));
        command.Parameters.AddWithValue("@quantity", item.Quantity);
        command.Parameters.AddWithValue("@unitPurchasePrice", item.UnitPurchasePrice);
        command.Parameters.AddWithValue("@unitSellingPrice", item.UnitSellingPrice);
        command.Parameters.AddWithValue("@lineTotal", item.LineTotal);

        int rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (rowsAffected != 1 || command.LastInsertedId <= 0)
        {
            throw new InvalidOperationException("Failed to insert purchase item record.");
        }

        return checked((uint)command.LastInsertedId);
    }

    public async Task<bool> ExistsByPurchaseNumberAsync(
        string purchaseNumber,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(purchaseNumber))
        {
            return false;
        }

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await ExistsByPurchaseNumberCoreAsync(connection, transaction: null, purchaseNumber.Trim(), cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<bool> ExistsByPurchaseNumberAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string purchaseNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (string.IsNullOrWhiteSpace(purchaseNumber))
        {
            return Task.FromResult(false);
        }

        return ExistsByPurchaseNumberCoreAsync(connection, transaction, purchaseNumber.Trim(), cancellationToken);
    }

    public async Task<bool> ExistsBySupplierInvoiceNumberAsync(
        uint supplierId,
        string supplierInvoiceNumber,
        CancellationToken cancellationToken = default)
    {
        if (supplierId == 0 || string.IsNullOrWhiteSpace(supplierInvoiceNumber))
        {
            return false;
        }

        const string sql = """
            SELECT 1
            FROM purchases
            WHERE supplier_id = @supplierId
              AND supplier_invoice_number = @supplierInvoiceNumber
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@supplierId", supplierId);
        command.Parameters.AddWithValue("@supplierInvoiceNumber", supplierInvoiceNumber.Trim());

        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null && result != DBNull.Value;
    }

    public async Task<bool> IsSupplierActiveForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        PurchaseSupplierLockInfo? info = await LockSupplierForUpdateAsync(
            connection,
            transaction,
            supplierId,
            cancellationToken).ConfigureAwait(false);

        return info is not null && info.IsActive;
    }

    public async Task<PurchaseSupplierLockInfo?> LockSupplierForUpdateAsync(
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

        const string sql = """
            SELECT
                supplier_id,
                supplier_code,
                supplier_name,
                is_active
            FROM suppliers
            WHERE supplier_id = @supplierId
            FOR UPDATE;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@supplierId", supplierId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new PurchaseSupplierLockInfo(
            SupplierId: reader.GetUInt32("supplier_id"),
            SupplierCode: reader.GetString("supplier_code"),
            SupplierName: reader.GetString("supplier_name"),
            IsActive: reader.GetBoolean("is_active"));
    }

    public async Task<bool> IsMedicineActiveForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint medicineId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (medicineId == 0)
        {
            return false;
        }

        IReadOnlyDictionary<uint, PurchaseMedicineLockInfo> locked = await LockMedicinesForUpdateAsync(
            connection,
            transaction,
            [medicineId],
            cancellationToken).ConfigureAwait(false);

        return locked.TryGetValue(medicineId, out PurchaseMedicineLockInfo? info) && info.IsActive;
    }

    public async Task<IReadOnlyDictionary<uint, PurchaseMedicineLockInfo>> LockMedicinesForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        IReadOnlyList<uint> medicineIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(medicineIds);

        uint[] distinctSorted = medicineIds
            .Where(id => id > 0)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

        Dictionary<uint, PurchaseMedicineLockInfo> results = new();
        if (distinctSorted.Length == 0)
        {
            return results;
        }

        string[] paramNames = new string[distinctSorted.Length];
        for (int i = 0; i < distinctSorted.Length; i++)
        {
            paramNames[i] = $"@medId{i}";
        }

        string sql = $"""
            SELECT
                medicine_id,
                medicine_code,
                brand_name,
                generic_name,
                is_active
            FROM medicines
            WHERE medicine_id IN ({string.Join(", ", paramNames)})
            ORDER BY medicine_id ASC
            FOR UPDATE;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        for (int i = 0; i < distinctSorted.Length; i++)
        {
            command.Parameters.AddWithValue(paramNames[i], distinctSorted[i]);
        }

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            uint id = reader.GetUInt32("medicine_id");
            results[id] = new PurchaseMedicineLockInfo(
                MedicineId: id,
                MedicineCode: reader.GetString("medicine_code"),
                BrandName: reader.GetString("brand_name"),
                GenericName: reader.GetString("generic_name"),
                IsActive: reader.GetBoolean("is_active"));
        }

        return results;
    }

    public async Task<bool> ExistsMedicineBatchAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint medicineId,
        string batchNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (medicineId == 0 || string.IsNullOrWhiteSpace(batchNumber))
        {
            return false;
        }

        const string sql = """
            SELECT 1
            FROM medicine_batches
            WHERE medicine_id = @medicineId
              AND batch_number = @batchNumber
            LIMIT 1
            FOR UPDATE;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@medicineId", medicineId);
        command.Parameters.AddWithValue("@batchNumber", batchNumber.Trim());

        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null && result != DBNull.Value;
    }

    public async Task<IReadOnlyList<PurchaseListItem>> SearchPurchasesAsync(
        PurchaseSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        PurchaseSearchCriteria filter = criteria ?? new PurchaseSearchCriteria();
        string? searchPattern = BuildLikePattern(filter.SearchText);
        string? purchaseNumPattern = BuildLikePattern(filter.PurchaseNumber);
        string? invoicePattern = BuildLikePattern(filter.SupplierInvoiceNumber);
        string? supplierNamePattern = BuildLikePattern(filter.SupplierName);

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
            WHERE (@supplierId IS NULL OR p.supplier_id = @supplierId)
              AND (@status IS NULL OR p.status = @status)
              AND (@startDate IS NULL OR p.purchase_date >= @startDate)
              AND (@endDateExclusive IS NULL OR p.purchase_date < @endDateExclusive)
              AND (@purchaseNumPattern IS NULL OR p.purchase_number LIKE @purchaseNumPattern ESCAPE '|')
              AND (@invoicePattern IS NULL OR COALESCE(p.supplier_invoice_number, '') LIKE @invoicePattern ESCAPE '|')
              AND (@supplierNamePattern IS NULL OR s.supplier_name LIKE @supplierNamePattern ESCAPE '|')
              AND (
                  @searchPattern IS NULL
                  OR p.purchase_number LIKE @searchPattern ESCAPE '|'
                  OR COALESCE(p.supplier_invoice_number, '') LIKE @searchPattern ESCAPE '|'
                  OR s.supplier_code LIKE @searchPattern ESCAPE '|'
                  OR s.supplier_name LIKE @searchPattern ESCAPE '|'
              )
            ORDER BY p.purchase_date DESC, p.purchase_id DESC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@supplierId", filter.SupplierId.HasValue ? filter.SupplierId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@status", filter.Status.HasValue ? filter.Status.Value.ToDbValue() : DBNull.Value);
        command.Parameters.AddWithValue(
            "@startDate",
            filter.StartDate.HasValue ? filter.StartDate.Value.ToDateTime(TimeOnly.MinValue) : DBNull.Value);
        command.Parameters.AddWithValue(
            "@endDateExclusive",
            filter.EndDate.HasValue ? filter.EndDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue) : DBNull.Value);
        command.Parameters.AddWithValue("@purchaseNumPattern", purchaseNumPattern is null ? DBNull.Value : purchaseNumPattern);
        command.Parameters.AddWithValue("@invoicePattern", invoicePattern is null ? DBNull.Value : invoicePattern);
        command.Parameters.AddWithValue("@supplierNamePattern", supplierNamePattern is null ? DBNull.Value : supplierNamePattern);
        command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PurchaseListItem> results = new();
        int invoiceOrdinal = reader.GetOrdinal("supplier_invoice_number");

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new PurchaseListItem(
                PurchaseId: reader.GetUInt32("purchase_id"),
                PurchaseNumber: reader.GetString("purchase_number"),
                SupplierId: reader.GetUInt32("supplier_id"),
                SupplierCode: reader.GetString("supplier_code"),
                SupplierName: reader.GetString("supplier_name"),
                SupplierInvoiceNumber: reader.IsDBNull(invoiceOrdinal) ? null : reader.GetString(invoiceOrdinal),
                PurchaseDate: reader.GetDateTime("purchase_date"),
                LineCount: reader.GetInt32("line_count"),
                TotalUnits: reader.GetInt32("total_units"),
                SubtotalAmountLkr: reader.GetDecimal("subtotal_amount"),
                DiscountAmountLkr: reader.GetDecimal("discount_amount"),
                TotalAmountLkr: reader.GetDecimal("total_amount"),
                Status: PurchaseStatusMapper.Parse(reader.GetString("status")),
                RecordedByUsername: reader.GetString("recorded_by_username")));
        }

        return results;
    }

    public async Task<PurchaseHistorySummaryDto> GetPurchaseHistorySummaryAsync(
        PurchaseSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        PurchaseSearchCriteria filter = criteria ?? new PurchaseSearchCriteria();
        string? searchPattern = BuildLikePattern(filter.SearchText);
        string? purchaseNumPattern = BuildLikePattern(filter.PurchaseNumber);
        string? invoicePattern = BuildLikePattern(filter.SupplierInvoiceNumber);
        string? supplierNamePattern = BuildLikePattern(filter.SupplierName);

        // Aggregates strictly on purchases + suppliers (no purchase_items join -> zero double-counting).
        const string sql = """
            SELECT
                COUNT(*) AS total_purchases,
                COALESCE(SUM(CASE WHEN p.status = 'RECEIVED' THEN 1 ELSE 0 END), 0) AS received_purchases,
                COALESCE(SUM(CASE WHEN p.status = 'RECEIVED' THEN p.total_amount ELSE 0.00 END), 0.00) AS total_received_expenditure
            FROM purchases p
            INNER JOIN suppliers s ON s.supplier_id = p.supplier_id
            WHERE (@supplierId IS NULL OR p.supplier_id = @supplierId)
              AND (@status IS NULL OR p.status = @status)
              AND (@startDate IS NULL OR p.purchase_date >= @startDate)
              AND (@endDateExclusive IS NULL OR p.purchase_date < @endDateExclusive)
              AND (@purchaseNumPattern IS NULL OR p.purchase_number LIKE @purchaseNumPattern ESCAPE '|')
              AND (@invoicePattern IS NULL OR COALESCE(p.supplier_invoice_number, '') LIKE @invoicePattern ESCAPE '|')
              AND (@supplierNamePattern IS NULL OR s.supplier_name LIKE @supplierNamePattern ESCAPE '|')
              AND (
                  @searchPattern IS NULL
                  OR p.purchase_number LIKE @searchPattern ESCAPE '|'
                  OR COALESCE(p.supplier_invoice_number, '') LIKE @searchPattern ESCAPE '|'
                  OR s.supplier_code LIKE @searchPattern ESCAPE '|'
                  OR s.supplier_name LIKE @searchPattern ESCAPE '|'
              );
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@supplierId", filter.SupplierId.HasValue ? filter.SupplierId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@status", filter.Status.HasValue ? filter.Status.Value.ToDbValue() : DBNull.Value);
        command.Parameters.AddWithValue(
            "@startDate",
            filter.StartDate.HasValue ? filter.StartDate.Value.ToDateTime(TimeOnly.MinValue) : DBNull.Value);
        command.Parameters.AddWithValue(
            "@endDateExclusive",
            filter.EndDate.HasValue ? filter.EndDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue) : DBNull.Value);
        command.Parameters.AddWithValue("@purchaseNumPattern", purchaseNumPattern is null ? DBNull.Value : purchaseNumPattern);
        command.Parameters.AddWithValue("@invoicePattern", invoicePattern is null ? DBNull.Value : invoicePattern);
        command.Parameters.AddWithValue("@supplierNamePattern", supplierNamePattern is null ? DBNull.Value : supplierNamePattern);
        command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new PurchaseHistorySummaryDto(0, 0, 0.00m);
        }

        return new PurchaseHistorySummaryDto(
            TotalPurchases: reader.GetInt32("total_purchases"),
            ReceivedPurchases: reader.GetInt32("received_purchases"),
            TotalReceivedExpenditureLkr: reader.GetDecimal("total_received_expenditure"));
    }

    public async Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetFilterSuppliersAsync(
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                supplier_id,
                supplier_code,
                supplier_name,
                is_active
            FROM suppliers
            ORDER BY is_active DESC, supplier_name ASC, supplier_id ASC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PurchaseSupplierFilterItem> suppliers = new();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            suppliers.Add(new PurchaseSupplierFilterItem(
                SupplierId: reader.GetUInt32("supplier_id"),
                SupplierCode: reader.GetString("supplier_code"),
                SupplierName: reader.GetString("supplier_name"),
                IsActive: reader.GetBoolean("is_active")));
        }

        return suppliers;
    }

    public async Task<PurchaseDetailsDto?> GetPurchaseDetailsByIdAsync(
        uint purchaseId,
        CancellationToken cancellationToken = default)
    {
        if (purchaseId == 0)
        {
            return null;
        }

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await GetPurchaseDetailsCoreAsync(connection, purchaseId: purchaseId, purchaseNumber: null, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<PurchaseDetailsDto?> GetPurchaseDetailsByNumberAsync(
        string purchaseNumber,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(purchaseNumber))
        {
            return null;
        }

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await GetPurchaseDetailsCoreAsync(connection, purchaseId: null, purchaseNumber: purchaseNumber.Trim(), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PurchaseLineDetailsDto>> GetPurchaseItemsByPurchaseIdAsync(
        uint purchaseId,
        CancellationToken cancellationToken = default)
    {
        if (purchaseId == 0)
        {
            return Array.Empty<PurchaseLineDetailsDto>();
        }

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await ReadPurchaseLinesAsync(connection, purchaseId, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<PurchaseListItem>> GetPurchasesBySupplierAsync(
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        if (supplierId == 0)
        {
            return Task.FromResult<IReadOnlyList<PurchaseListItem>>(Array.Empty<PurchaseListItem>());
        }

        return SearchPurchasesAsync(new PurchaseSearchCriteria(SupplierId: supplierId), cancellationToken);
    }

    private static async Task<bool> ExistsByPurchaseNumberCoreAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string purchaseNumber,
        CancellationToken cancellationToken)
    {
        string sql = transaction is null
            ? "SELECT 1 FROM purchases WHERE purchase_number = @purchaseNumber LIMIT 1;"
            : "SELECT 1 FROM purchases WHERE purchase_number = @purchaseNumber LIMIT 1 FOR UPDATE;";

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@purchaseNumber", purchaseNumber);

        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null && result != DBNull.Value;
    }

    private static async Task<PurchaseDetailsDto?> GetPurchaseDetailsCoreAsync(
        MySqlConnection connection,
        uint? purchaseId,
        string? purchaseNumber,
        CancellationToken cancellationToken)
    {
        string whereClause = purchaseId.HasValue
            ? "p.purchase_id = @purchaseId"
            : "p.purchase_number = @purchaseNumber";

        string sql = $"""
            SELECT
                p.purchase_id,
                p.purchase_number,
                p.supplier_id,
                s.supplier_code,
                s.supplier_name,
                s.is_active AS supplier_is_active,
                s.contact_person AS supplier_contact_person,
                s.phone AS supplier_phone,
                p.recorded_by_user_id,
                u.username AS recorded_by_username,
                u.full_name AS recorded_by_full_name,
                p.supplier_invoice_number,
                p.purchase_date,
                p.subtotal_amount,
                p.discount_amount,
                p.total_amount,
                p.status,
                p.notes,
                p.created_at,
                p.updated_at
            FROM purchases p
            INNER JOIN suppliers s ON s.supplier_id = p.supplier_id
            INNER JOIN users u ON u.user_id = p.recorded_by_user_id
            WHERE {whereClause}
            LIMIT 1;
            """;

        uint resolvedId;
        string resolvedNumber;
        uint supplierId;
        string supplierCode;
        string supplierName;
        bool supplierIsActive;
        string? supplierContactPerson;
        string? supplierPhone;
        uint recordedByUserId;
        string recordedByUsername;
        string recordedByFullName;
        string? supplierInvoiceNumber;
        DateTime purchaseDate;
        decimal subtotalAmount;
        decimal discountAmount;
        decimal totalAmount;
        PurchaseStatus status;
        string? notes;
        DateTime createdAt;
        DateTime updatedAt;

        await using (MySqlCommand command = new(sql, connection))
        {
            if (purchaseId.HasValue)
            {
                command.Parameters.AddWithValue("@purchaseId", purchaseId.Value);
            }
            else
            {
                command.Parameters.AddWithValue("@purchaseNumber", purchaseNumber!);
            }

            await using MySqlDataReader reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            int invoiceOrdinal = reader.GetOrdinal("supplier_invoice_number");
            int notesOrdinal = reader.GetOrdinal("notes");
            int contactOrdinal = reader.GetOrdinal("supplier_contact_person");
            int phoneOrdinal = reader.GetOrdinal("supplier_phone");

            resolvedId = reader.GetUInt32("purchase_id");
            resolvedNumber = reader.GetString("purchase_number");
            supplierId = reader.GetUInt32("supplier_id");
            supplierCode = reader.GetString("supplier_code");
            supplierName = reader.GetString("supplier_name");
            supplierIsActive = reader.GetBoolean("supplier_is_active");
            supplierContactPerson = reader.IsDBNull(contactOrdinal) ? null : reader.GetString(contactOrdinal);
            supplierPhone = reader.IsDBNull(phoneOrdinal) ? null : reader.GetString(phoneOrdinal);
            recordedByUserId = reader.GetUInt32("recorded_by_user_id");
            recordedByUsername = reader.GetString("recorded_by_username");
            recordedByFullName = reader.GetString("recorded_by_full_name");
            supplierInvoiceNumber = reader.IsDBNull(invoiceOrdinal) ? null : reader.GetString(invoiceOrdinal);
            purchaseDate = reader.GetDateTime("purchase_date");
            subtotalAmount = reader.GetDecimal("subtotal_amount");
            discountAmount = reader.GetDecimal("discount_amount");
            totalAmount = reader.GetDecimal("total_amount");
            status = PurchaseStatusMapper.Parse(reader.GetString("status"));
            notes = reader.IsDBNull(notesOrdinal) ? null : reader.GetString(notesOrdinal);
            createdAt = reader.GetDateTime("created_at");
            updatedAt = reader.GetDateTime("updated_at");
        }

        IReadOnlyList<PurchaseLineDetailsDto> items = await ReadPurchaseLinesAsync(
            connection,
            resolvedId,
            cancellationToken).ConfigureAwait(false);

        return new PurchaseDetailsDto(
            PurchaseId: resolvedId,
            PurchaseNumber: resolvedNumber,
            SupplierId: supplierId,
            SupplierCode: supplierCode,
            SupplierName: supplierName,
            RecordedByUserId: recordedByUserId,
            RecordedByUsername: recordedByUsername,
            RecordedByFullName: recordedByFullName,
            SupplierInvoiceNumber: supplierInvoiceNumber,
            PurchaseDate: purchaseDate,
            SubtotalAmountLkr: subtotalAmount,
            DiscountAmountLkr: discountAmount,
            TotalAmountLkr: totalAmount,
            Status: status,
            Notes: notes,
            CreatedAt: createdAt,
            UpdatedAt: updatedAt,
            Items: items,
            SupplierIsActive: supplierIsActive,
            SupplierContactPerson: supplierContactPerson,
            SupplierPhone: supplierPhone);
    }

    private static async Task<IReadOnlyList<PurchaseLineDetailsDto>> ReadPurchaseLinesAsync(
        MySqlConnection connection,
        uint purchaseId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                pi.purchase_item_id,
                pi.purchase_id,
                pi.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.dosage_strength,
                m.unit_of_measure,
                m.is_active AS medicine_is_active,
                pi.batch_number,
                pi.manufacture_date,
                pi.expiry_date,
                pi.quantity,
                pi.unit_purchase_price,
                pi.unit_selling_price,
                pi.line_total,
                mb.batch_id,
                mb.available_quantity,
                mb.is_active AS batch_is_active
            FROM purchase_items pi
            INNER JOIN medicines m ON m.medicine_id = pi.medicine_id
            LEFT JOIN medicine_batches mb ON mb.purchase_item_id = pi.purchase_item_id
            WHERE pi.purchase_id = @purchaseId
            ORDER BY pi.purchase_item_id ASC;
            """;

        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@purchaseId", purchaseId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PurchaseLineDetailsDto> lines = new();
        int mfgOrdinal = reader.GetOrdinal("manufacture_date");
        int batchIdOrdinal = reader.GetOrdinal("batch_id");
        int availOrdinal = reader.GetOrdinal("available_quantity");
        int batchActiveOrdinal = reader.GetOrdinal("batch_is_active");

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            DateOnly? manufactureDate = reader.IsDBNull(mfgOrdinal)
                ? null
                : DateOnly.FromDateTime(reader.GetDateTime(mfgOrdinal));
            DateOnly expiryDate = DateOnly.FromDateTime(reader.GetDateTime("expiry_date"));

            lines.Add(new PurchaseLineDetailsDto(
                PurchaseItemId: reader.GetUInt32("purchase_item_id"),
                PurchaseId: reader.GetUInt32("purchase_id"),
                MedicineId: reader.GetUInt32("medicine_id"),
                MedicineCode: reader.GetString("medicine_code"),
                GenericName: reader.GetString("generic_name"),
                BrandName: reader.GetString("brand_name"),
                DosageStrength: reader.GetString("dosage_strength"),
                UnitOfMeasure: reader.GetString("unit_of_measure"),
                BatchNumber: reader.GetString("batch_number"),
                ManufactureDate: manufactureDate,
                ExpiryDate: expiryDate,
                Quantity: reader.GetInt32("quantity"),
                UnitPurchasePriceLkr: reader.GetDecimal("unit_purchase_price"),
                UnitSellingPriceLkr: reader.GetDecimal("unit_selling_price"),
                LineTotalLkr: reader.GetDecimal("line_total"),
                BatchId: reader.IsDBNull(batchIdOrdinal) ? null : reader.GetUInt32(batchIdOrdinal),
                BatchAvailableQuantity: reader.IsDBNull(availOrdinal) ? null : reader.GetInt32(availOrdinal),
                BatchIsActive: reader.IsDBNull(batchActiveOrdinal) ? null : reader.GetBoolean(batchActiveOrdinal),
                MedicineIsActive: reader.GetBoolean("medicine_is_active")));
        }

        return lines;
    }

    private static string? BuildLikePattern(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string escaped = raw.Trim()
            .Replace("|", "||", StringComparison.Ordinal)
            .Replace("%", "|%", StringComparison.Ordinal)
            .Replace("_", "|_", StringComparison.Ordinal);

        return $"%{escaped}%";
    }
}
