using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Inventory;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Inventory;

/// <summary>
/// MySQL implementation of <see cref="IMedicineBatchRepository"/> using parameterized <see cref="MySqlConnector"/> queries.
/// Enforces BusinessRules.md sellability rules and FEFO ordering (<c>expiry_date ASC, batch_id ASC</c>).
/// </summary>
public sealed class MedicineBatchRepository : IMedicineBatchRepository
{
    private const string BatchProjectionSelectSql = """
        SELECT
            b.batch_id,
            b.medicine_id,
            m.medicine_code,
            m.generic_name,
            m.brand_name,
            m.dosage_strength,
            m.unit_of_measure,
            m.is_active AS medicine_is_active,
            b.supplier_id,
            s.supplier_name,
            b.purchase_item_id,
            p.purchase_number,
            b.batch_number,
            b.manufacture_date,
            b.expiry_date,
            DATEDIFF(b.expiry_date, CURDATE()) AS days_until_expiry,
            b.purchase_price,
            b.selling_price,
            b.received_quantity,
            b.available_quantity,
            b.is_active
        FROM medicine_batches b
        INNER JOIN medicines m ON m.medicine_id = b.medicine_id
        INNER JOIN suppliers s ON s.supplier_id = b.supplier_id
        LEFT JOIN purchase_items pi ON pi.purchase_item_id = b.purchase_item_id
        LEFT JOIN purchases p ON p.purchase_id = pi.purchase_id
        """;

    private readonly DatabaseConnection _databaseConnection;

    public MedicineBatchRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<IReadOnlyList<BatchInventoryItem>> SearchBatchesAsync(
        string? searchTerm = null,
        uint? medicineId = null,
        uint? supplierId = null,
        BatchStatusFilter statusFilter = BatchStatusFilter.All,
        CancellationToken cancellationToken = default)
    {
        string statusClause = statusFilter switch
        {
            BatchStatusFilter.SellableOnly =>
                "AND m.is_active = 1 AND b.is_active = 1 AND b.available_quantity > 0 AND b.expiry_date > CURDATE()",
            BatchStatusFilter.ExpiringSoon30Days =>
                "AND m.is_active = 1 AND b.is_active = 1 AND b.available_quantity > 0 AND b.expiry_date > CURDATE() AND b.expiry_date <= DATE_ADD(CURDATE(), INTERVAL 30 DAY)",
            BatchStatusFilter.Expired =>
                "AND b.expiry_date <= CURDATE()",
            BatchStatusFilter.OutOfStock =>
                "AND b.available_quantity = 0",
            BatchStatusFilter.Inactive =>
                "AND b.is_active = 0",
            _ => string.Empty
        };

        string sql = $"""
            {BatchProjectionSelectSql}
            WHERE (@medicineId IS NULL OR b.medicine_id = @medicineId)
              AND (@supplierId IS NULL OR b.supplier_id = @supplierId)
              AND (
                  @searchPattern IS NULL
                  OR b.batch_number LIKE @searchPattern
                  OR m.medicine_code LIKE @searchPattern
                  OR m.generic_name LIKE @searchPattern
                  OR m.brand_name LIKE @searchPattern
                  OR s.supplier_name LIKE @searchPattern
                  OR COALESCE(p.purchase_number, '') LIKE @searchPattern
              )
              {statusClause}
            ORDER BY b.expiry_date ASC, m.medicine_code ASC, b.batch_id ASC;
            """;

        string? searchPattern = string.IsNullOrWhiteSpace(searchTerm) ? null : $"%{searchTerm.Trim()}%";
        List<BatchInventoryItem> items = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@medicineId", medicineId.HasValue ? medicineId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@supplierId", supplierId.HasValue ? supplierId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(MapBatchInventoryItem(reader));
        }

        return items;
    }

    public async Task<BatchDetailItem?> GetBatchDetailByIdAsync(uint batchId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                b.batch_id,
                b.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.dosage_strength,
                m.unit_of_measure,
                m.is_active AS medicine_is_active,
                b.supplier_id,
                s.supplier_name,
                b.purchase_item_id,
                p.purchase_number,
                p.purchase_date,
                b.batch_number,
                b.manufacture_date,
                b.expiry_date,
                DATEDIFF(b.expiry_date, CURDATE()) AS days_until_expiry,
                b.purchase_price,
                b.selling_price,
                b.received_quantity,
                b.available_quantity,
                b.is_active,
                b.created_at,
                b.updated_at,
                EXISTS (SELECT 1 FROM sale_items si WHERE si.batch_id = b.batch_id) AS has_sale_references,
                (SELECT COUNT(*) FROM stock_movements sm WHERE sm.batch_id = b.batch_id) AS stock_movement_count
            FROM medicine_batches b
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id
            INNER JOIN suppliers s ON s.supplier_id = b.supplier_id
            LEFT JOIN purchase_items pi ON pi.purchase_item_id = b.purchase_item_id
            LEFT JOIN purchases p ON p.purchase_id = pi.purchase_id
            WHERE b.batch_id = @batchId
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@batchId", batchId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        BatchInventoryItem batchItem = MapBatchInventoryItem(reader);
        int purchaseDateOrdinal = reader.GetOrdinal("purchase_date");
        DateTime? purchaseDate = reader.IsDBNull(purchaseDateOrdinal) ? null : reader.GetDateTime(purchaseDateOrdinal);
        bool hasSaleReferences = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("has_sale_references"))) == 1;
        int movementCount = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("stock_movement_count")));

        return new BatchDetailItem(
            Batch: batchItem,
            PurchaseDate: purchaseDate,
            HasSaleReferences: hasSaleReferences,
            StockMovementCount: movementCount,
            CreatedAt: reader.GetDateTime("created_at"),
            UpdatedAt: reader.GetDateTime("updated_at"));
    }

    public async Task<BatchSummaryMetrics> GetSummaryMetricsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                COUNT(*) AS total_batches,
                COALESCE(SUM(b.available_quantity), 0) AS total_units_on_hand,
                COALESCE(SUM(CASE
                    WHEN m.is_active = 1 AND b.is_active = 1 AND b.available_quantity > 0 AND b.expiry_date > CURDATE()
                    THEN 1 ELSE 0 END), 0) AS sellable_batches,
                COALESCE(SUM(CASE
                    WHEN m.is_active = 1 AND b.is_active = 1 AND b.available_quantity > 0 AND b.expiry_date > CURDATE()
                    THEN b.available_quantity ELSE 0 END), 0) AS sellable_units,
                COALESCE(SUM(CASE
                    WHEN m.is_active = 1 AND b.is_active = 1 AND b.available_quantity > 0
                         AND b.expiry_date > CURDATE()
                         AND b.expiry_date <= DATE_ADD(CURDATE(), INTERVAL 30 DAY)
                    THEN 1 ELSE 0 END), 0) AS expiring_soon_batches,
                COALESCE(SUM(CASE
                    WHEN b.expiry_date <= CURDATE()
                    THEN 1 ELSE 0 END), 0) AS expired_batches,
                COALESCE(SUM(CASE
                    WHEN b.expiry_date <= CURDATE()
                    THEN b.available_quantity ELSE 0 END), 0) AS expired_units_remaining
            FROM medicine_batches b
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new BatchSummaryMetrics(0, 0, 0, 0, 0, 0, 0);
        }

        return new BatchSummaryMetrics(
            TotalBatches: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_batches"))),
            TotalUnitsOnHand: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_units_on_hand"))),
            SellableBatches: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("sellable_batches"))),
            SellableUnits: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("sellable_units"))),
            ExpiringSoonBatches: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("expiring_soon_batches"))),
            ExpiredBatches: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("expired_batches"))),
            ExpiredUnitsRemaining: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("expired_units_remaining"))));
    }

    public async Task<MedicineBatch?> GetByIdAsync(uint batchId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                batch_id, medicine_id, supplier_id, purchase_item_id, batch_number,
                manufacture_date, expiry_date, purchase_price, selling_price,
                received_quantity, available_quantity, is_active, created_at, updated_at
            FROM medicine_batches
            WHERE batch_id = @batchId
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@batchId", batchId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? MapMedicineBatch(reader)
            : null;
    }

    public async Task<MedicineBatch?> GetByIdForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint batchId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        const string sql = """
            SELECT
                batch_id, medicine_id, supplier_id, purchase_item_id, batch_number,
                manufacture_date, expiry_date, purchase_price, selling_price,
                received_quantity, available_quantity, is_active, created_at, updated_at
            FROM medicine_batches
            WHERE batch_id = @batchId
            LIMIT 1
            FOR UPDATE;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@batchId", batchId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? MapMedicineBatch(reader)
            : null;
    }

    public async Task<bool> ExistsByMedicineAndBatchNumberAsync(
        uint medicineId,
        string batchNumber,
        uint? excludeBatchId = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT 1
            FROM medicine_batches
            WHERE medicine_id = @medicineId
              AND LOWER(batch_number) = LOWER(@batchNumber)
              AND (@excludeBatchId IS NULL OR batch_id <> @excludeBatchId)
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@medicineId", medicineId);
        command.Parameters.AddWithValue("@batchNumber", batchNumber.Trim());
        command.Parameters.AddWithValue("@excludeBatchId", excludeBatchId.HasValue ? excludeBatchId.Value : DBNull.Value);

        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null;
    }

    public async Task<bool> HasSaleReferencesAsync(uint batchId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT 1
            FROM sale_items
            WHERE batch_id = @batchId
            LIMIT 1;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@batchId", batchId);

        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null;
    }

    public async Task<int> GetSellableQuantityAsync(uint medicineId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT COALESCE(SUM(b.available_quantity), 0)
            FROM medicine_batches b
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id
            WHERE b.medicine_id = @medicineId
              AND m.is_active = 1
              AND b.is_active = 1
              AND b.available_quantity > 0
              AND b.expiry_date > CURDATE();
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@medicineId", medicineId);

        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result);
    }

    public async Task<IReadOnlyList<BatchInventoryItem>> GetSellableBatchesFefoAsync(
        uint medicineId,
        CancellationToken cancellationToken = default)
    {
        string sql = $"""
            {BatchProjectionSelectSql}
            WHERE b.medicine_id = @medicineId
              AND m.is_active = 1
              AND b.is_active = 1
              AND b.available_quantity > 0
              AND b.expiry_date > CURDATE()
            ORDER BY b.expiry_date ASC, b.batch_id ASC;
            """;

        List<BatchInventoryItem> batches = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@medicineId", medicineId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            batches.Add(MapBatchInventoryItem(reader));
        }

        return batches;
    }

    public async Task<IReadOnlyList<MedicineBatch>> GetSellableBatchesFefoForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint medicineId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        const string sql = """
            SELECT
                b.batch_id, b.medicine_id, b.supplier_id, b.purchase_item_id, b.batch_number,
                b.manufacture_date, b.expiry_date, b.purchase_price, b.selling_price,
                b.received_quantity, b.available_quantity, b.is_active, b.created_at, b.updated_at
            FROM medicine_batches b
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id
            WHERE b.medicine_id = @medicineId
              AND m.is_active = 1
              AND b.is_active = 1
              AND b.available_quantity > 0
              AND b.expiry_date > CURDATE()
            ORDER BY b.expiry_date ASC, b.batch_id ASC
            FOR UPDATE;
            """;

        List<MedicineBatch> batches = new();

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@medicineId", medicineId);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            batches.Add(MapMedicineBatch(reader));
        }

        return batches;
    }

    public async Task<uint> CreateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        MedicineBatch batch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(batch);

        const string sql = """
            INSERT INTO medicine_batches (
                medicine_id,
                supplier_id,
                purchase_item_id,
                batch_number,
                manufacture_date,
                expiry_date,
                purchase_price,
                selling_price,
                received_quantity,
                available_quantity,
                is_active
            )
            VALUES (
                @medicineId,
                @supplierId,
                @purchaseItemId,
                @batchNumber,
                @manufactureDate,
                @expiryDate,
                @purchasePrice,
                @sellingPrice,
                @receivedQuantity,
                @availableQuantity,
                @isActive
            );
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@medicineId", batch.MedicineId);
        command.Parameters.AddWithValue("@supplierId", batch.SupplierId);
        command.Parameters.AddWithValue("@purchaseItemId", batch.PurchaseItemId.HasValue ? batch.PurchaseItemId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@batchNumber", batch.BatchNumber.Trim());
        command.Parameters.AddWithValue("@manufactureDate", batch.ManufactureDate.HasValue ? batch.ManufactureDate.Value.ToDateTime(TimeOnly.MinValue) : DBNull.Value);
        command.Parameters.AddWithValue("@expiryDate", batch.ExpiryDate.ToDateTime(TimeOnly.MinValue));
        command.Parameters.AddWithValue("@purchasePrice", batch.PurchasePrice);
        command.Parameters.AddWithValue("@sellingPrice", batch.SellingPrice);
        command.Parameters.AddWithValue("@receivedQuantity", batch.ReceivedQuantity);
        command.Parameters.AddWithValue("@availableQuantity", batch.AvailableQuantity);
        command.Parameters.AddWithValue("@isActive", batch.IsActive ? 1 : 0);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return checked((uint)command.LastInsertedId);
    }

    public async Task<int> UpdateAvailableQuantityAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint batchId,
        int newAvailableQuantity,
        bool requireUnexpired = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        string expiryGuard = requireUnexpired ? "AND expiry_date > CURDATE() AND is_active = 1" : string.Empty;
        string sql = $"""
            UPDATE medicine_batches
            SET available_quantity = @newAvailableQuantity
            WHERE batch_id = @batchId
              AND @newAvailableQuantity >= 0
              {expiryGuard};
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@batchId", batchId);
        command.Parameters.AddWithValue("@newAvailableQuantity", newAvailableQuantity);

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdatePermissibleFieldsAsync(
        uint batchId,
        decimal sellingPriceLkr,
        bool isActive,
        DateOnly? manufactureDate,
        DateOnly expiryDate,
        bool updateDates,
        CancellationToken cancellationToken = default)
    {
        string sql = updateDates
            ? """
              UPDATE medicine_batches
              SET selling_price = @sellingPrice,
                  is_active = @isActive,
                  manufacture_date = @manufactureDate,
                  expiry_date = @expiryDate
              WHERE batch_id = @batchId;
              """
            : """
              UPDATE medicine_batches
              SET selling_price = @sellingPrice,
                  is_active = @isActive
              WHERE batch_id = @batchId;
              """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@batchId", batchId);
        command.Parameters.AddWithValue("@sellingPrice", sellingPriceLkr);
        command.Parameters.AddWithValue("@isActive", isActive ? 1 : 0);

        if (updateDates)
        {
            command.Parameters.AddWithValue("@manufactureDate", manufactureDate.HasValue ? manufactureDate.Value.ToDateTime(TimeOnly.MinValue) : DBNull.Value);
            command.Parameters.AddWithValue("@expiryDate", expiryDate.ToDateTime(TimeOnly.MinValue));
        }

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affectedRows == 0)
        {
            throw new InvalidOperationException($"Medicine batch (ID {batchId}) was not found.");
        }
    }

    public async Task SetActiveStatusAsync(uint batchId, bool isActive, CancellationToken cancellationToken = default)
    {
        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlTransaction transaction = await connection
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        await SetActiveStatusAsync(connection, transaction, batchId, isActive, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetActiveStatusAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint batchId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        const string sql = """
            UPDATE medicine_batches
            SET is_active = @isActive
            WHERE batch_id = @batchId;
            """;

        await using MySqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddWithValue("@batchId", batchId);
        command.Parameters.AddWithValue("@isActive", isActive ? 1 : 0);

        int affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affectedRows == 0)
        {
            throw new InvalidOperationException($"Medicine batch (ID {batchId}) was not found.");
        }
    }

    public async Task<IReadOnlyList<SupplierReferenceItem>> GetActiveSupplierReferencesAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT supplier_id, supplier_code, supplier_name
            FROM suppliers
            WHERE is_active = 1
            ORDER BY supplier_name ASC;
            """;

        List<SupplierReferenceItem> suppliers = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            suppliers.Add(new SupplierReferenceItem(
                SupplierId: reader.GetUInt32("supplier_id"),
                SupplierCode: reader.GetString("supplier_code"),
                SupplierName: reader.GetString("supplier_name")));
        }

        return suppliers;
    }

    private static BatchInventoryItem MapBatchInventoryItem(MySqlDataReader reader)
    {
        int purchaseItemOrdinal = reader.GetOrdinal("purchase_item_id");
        int purchaseNumberOrdinal = reader.GetOrdinal("purchase_number");
        int manufactureDateOrdinal = reader.GetOrdinal("manufacture_date");

        return new BatchInventoryItem(
            BatchId: reader.GetUInt32("batch_id"),
            MedicineId: reader.GetUInt32("medicine_id"),
            MedicineCode: reader.GetString("medicine_code"),
            GenericName: reader.GetString("generic_name"),
            BrandName: reader.GetString("brand_name"),
            DosageStrength: reader.GetString("dosage_strength"),
            UnitOfMeasure: reader.GetString("unit_of_measure"),
            MedicineIsActive: reader.GetBoolean("medicine_is_active"),
            SupplierId: reader.GetUInt32("supplier_id"),
            SupplierName: reader.GetString("supplier_name"),
            PurchaseItemId: reader.IsDBNull(purchaseItemOrdinal) ? null : reader.GetUInt32(purchaseItemOrdinal),
            PurchaseNumber: reader.IsDBNull(purchaseNumberOrdinal) ? null : reader.GetString(purchaseNumberOrdinal),
            BatchNumber: reader.GetString("batch_number"),
            ManufactureDate: reader.IsDBNull(manufactureDateOrdinal) ? null : DateOnly.FromDateTime(reader.GetDateTime(manufactureDateOrdinal)),
            ExpiryDate: DateOnly.FromDateTime(reader.GetDateTime("expiry_date")),
            DaysUntilExpiry: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("days_until_expiry"))),
            PurchasePrice: reader.GetDecimal("purchase_price"),
            SellingPrice: reader.GetDecimal("selling_price"),
            ReceivedQuantity: reader.GetInt32("received_quantity"),
            AvailableQuantity: reader.GetInt32("available_quantity"),
            IsActive: reader.GetBoolean("is_active"));
    }

    private static MedicineBatch MapMedicineBatch(MySqlDataReader reader)
    {
        int purchaseItemOrdinal = reader.GetOrdinal("purchase_item_id");
        int manufactureDateOrdinal = reader.GetOrdinal("manufacture_date");

        return new MedicineBatch
        {
            BatchId = reader.GetUInt32("batch_id"),
            MedicineId = reader.GetUInt32("medicine_id"),
            SupplierId = reader.GetUInt32("supplier_id"),
            PurchaseItemId = reader.IsDBNull(purchaseItemOrdinal) ? null : reader.GetUInt32(purchaseItemOrdinal),
            BatchNumber = reader.GetString("batch_number"),
            ManufactureDate = reader.IsDBNull(manufactureDateOrdinal) ? null : DateOnly.FromDateTime(reader.GetDateTime(manufactureDateOrdinal)),
            ExpiryDate = DateOnly.FromDateTime(reader.GetDateTime("expiry_date")),
            PurchasePrice = reader.GetDecimal("purchase_price"),
            SellingPrice = reader.GetDecimal("selling_price"),
            ReceivedQuantity = reader.GetInt32("received_quantity"),
            AvailableQuantity = reader.GetInt32("available_quantity"),
            IsActive = reader.GetBoolean("is_active"),
            CreatedAt = reader.GetDateTime("created_at"),
            UpdatedAt = reader.GetDateTime("updated_at")
        };
    }
}
