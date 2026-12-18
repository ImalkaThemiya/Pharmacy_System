using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Inventory;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Inventory;

/// <summary>
/// MySQL implementation of <see cref="IInventoryReportRepository"/> deriving all stock totals
/// dynamically from <c>medicine_batches.available_quantity</c> without duplicated stock tables.
/// </summary>
public sealed class InventoryReportRepository : IInventoryReportRepository
{
    private readonly DatabaseConnection _databaseConnection;

    public InventoryReportRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<InventoryOverviewMetrics> GetInventoryOverviewMetricsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                COUNT(*) AS total_active_medicines,
                COALESCE(SUM(agg.total_physical_qty), 0) AS total_physical_units,
                COALESCE(SUM(agg.sellable_qty), 0) AS total_sellable_units,
                COALESCE(SUM(agg.expired_qty), 0) AS total_expired_units,
                COALESCE(SUM(agg.inactive_batch_qty), 0) AS total_inactive_batch_units,
                COALESCE(SUM(CASE WHEN agg.sellable_qty > 0 AND agg.sellable_qty <= agg.reorder_level THEN 1 ELSE 0 END), 0) AS low_stock_medicine_count,
                COALESCE(SUM(CASE WHEN agg.sellable_qty <= 0 THEN 1 ELSE 0 END), 0) AS out_of_stock_medicine_count
            FROM (
                SELECT
                    m.medicine_id,
                    m.reorder_level,
                    COALESCE(SUM(b.available_quantity), 0) AS total_physical_qty,
                    COALESCE(SUM(CASE
                        WHEN b.is_active = 1 AND b.expiry_date > CURDATE() THEN b.available_quantity
                        ELSE 0
                    END), 0) AS sellable_qty,
                    COALESCE(SUM(CASE
                        WHEN b.is_active = 1 AND b.expiry_date <= CURDATE() THEN b.available_quantity
                        ELSE 0
                    END), 0) AS expired_qty,
                    COALESCE(SUM(CASE
                        WHEN b.is_active = 0 THEN b.available_quantity
                        ELSE 0
                    END), 0) AS inactive_batch_qty
                FROM medicines m
                LEFT JOIN medicine_batches b ON b.medicine_id = m.medicine_id
                WHERE m.is_active = 1
                GROUP BY m.medicine_id, m.reorder_level
            ) agg;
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
            return new InventoryOverviewMetrics(0, 0, 0, 0, 0, 0, 0);
        }

        return new InventoryOverviewMetrics(
            TotalActiveMedicines: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_active_medicines"))),
            TotalPhysicalUnits: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_physical_units"))),
            TotalSellableUnits: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_sellable_units"))),
            TotalExpiredUnits: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_expired_units"))),
            TotalInactiveBatchUnits: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_inactive_batch_units"))),
            LowStockMedicineCount: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("low_stock_medicine_count"))),
            OutOfStockMedicineCount: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("out_of_stock_medicine_count"))));
    }

    public async Task<IReadOnlyList<InventoryOverviewItem>> GetInventoryOverviewAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        InventoryStockStatusFilter statusFilter = InventoryStockStatusFilter.All,
        CancellationToken cancellationToken = default)
    {
        string havingClause = statusFilter switch
        {
            InventoryStockStatusFilter.OutOfStock => "HAVING sellable_quantity <= 0",
            InventoryStockStatusFilter.LowStock => "HAVING sellable_quantity > 0 AND sellable_quantity <= m.reorder_level",
            InventoryStockStatusFilter.InStock => "HAVING sellable_quantity > m.reorder_level",
            _ => string.Empty
        };

        string sql = $"""
            SELECT
                m.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.category_id,
                c.category_name,
                m.dosage_strength,
                m.dosage_form,
                m.unit_of_measure,
                m.reorder_level,
                m.requires_prescription,
                COUNT(b.batch_id) AS total_batch_count,
                COALESCE(SUM(CASE
                    WHEN b.is_active = 1 AND b.available_quantity > 0 AND b.expiry_date > CURDATE() THEN 1
                    ELSE 0
                END), 0) AS sellable_batch_count,
                COALESCE(SUM(b.available_quantity), 0) AS total_physical_quantity,
                COALESCE(SUM(CASE
                    WHEN b.is_active = 1 AND b.expiry_date > CURDATE() THEN b.available_quantity
                    ELSE 0
                END), 0) AS sellable_quantity,
                COALESCE(SUM(CASE
                    WHEN b.is_active = 1 AND b.expiry_date <= CURDATE() THEN b.available_quantity
                    ELSE 0
                END), 0) AS expired_quantity,
                COALESCE(SUM(CASE
                    WHEN b.is_active = 0 THEN b.available_quantity
                    ELSE 0
                END), 0) AS inactive_batch_quantity
            FROM medicines m
            INNER JOIN medicine_categories c ON c.category_id = m.category_id
            LEFT JOIN medicine_batches b ON b.medicine_id = m.medicine_id
            WHERE m.is_active = 1
              AND (@categoryId IS NULL OR m.category_id = @categoryId)
              AND (
                  @searchPattern IS NULL
                  OR m.medicine_code LIKE @searchPattern
                  OR m.generic_name LIKE @searchPattern
                  OR m.brand_name LIKE @searchPattern
                  OR m.barcode LIKE @searchPattern
                  OR c.category_name LIKE @searchPattern
              )
            GROUP BY
                m.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.category_id,
                c.category_name,
                m.dosage_strength,
                m.dosage_form,
                m.unit_of_measure,
                m.reorder_level,
                m.requires_prescription
            {havingClause}
            ORDER BY m.medicine_code ASC;
            """;

        string? searchPattern = string.IsNullOrWhiteSpace(searchTerm) ? null : $"%{searchTerm.Trim()}%";
        List<InventoryOverviewItem> items = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@categoryId", categoryId.HasValue ? categoryId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new InventoryOverviewItem(
                MedicineId: reader.GetUInt32("medicine_id"),
                MedicineCode: reader.GetString("medicine_code"),
                GenericName: reader.GetString("generic_name"),
                BrandName: reader.GetString("brand_name"),
                CategoryId: reader.GetUInt32("category_id"),
                CategoryName: reader.GetString("category_name"),
                DosageStrength: reader.GetString("dosage_strength"),
                DosageForm: reader.GetString("dosage_form"),
                UnitOfMeasure: reader.GetString("unit_of_measure"),
                ReorderLevel: reader.GetUInt32("reorder_level"),
                RequiresPrescription: reader.GetBoolean("requires_prescription"),
                TotalBatchCount: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_batch_count"))),
                SellableBatchCount: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("sellable_batch_count"))),
                TotalPhysicalQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_physical_quantity"))),
                SellableQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("sellable_quantity"))),
                ExpiredQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("expired_quantity"))),
                InactiveBatchQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("inactive_batch_quantity")))));
        }

        return items;
    }

    public async Task<IReadOnlyList<InventorySummaryItem>> GetInventorySummaryAsync(
        uint? categoryId = null,
        string? searchTerm = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<InventoryOverviewItem> overview = await GetInventoryOverviewAsync(
            searchTerm,
            categoryId,
            InventoryStockStatusFilter.All,
            cancellationToken).ConfigureAwait(false);

        return overview.Select(item => new InventorySummaryItem(
            item.MedicineId,
            item.MedicineCode,
            item.GenericName,
            item.BrandName,
            item.CategoryName,
            item.DosageStrength,
            item.DosageForm,
            item.UnitOfMeasure,
            item.RequiresPrescription,
            item.ReorderLevel,
            item.SellableQuantity,
            item.ExpiredQuantity)).ToList();
    }

    public async Task<IReadOnlyList<LowStockAlertItem>> GetLowStockAlertsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                m.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.dosage_strength,
                m.reorder_level,
                COALESCE(SUM(CASE
                    WHEN b.is_active = 1 AND b.expiry_date > CURDATE() THEN b.available_quantity
                    ELSE 0
                END), 0) AS sellable_quantity,
                (m.reorder_level - COALESCE(SUM(CASE
                    WHEN b.is_active = 1 AND b.expiry_date > CURDATE() THEN b.available_quantity
                    ELSE 0
                END), 0)) AS shortage_below_reorder
            FROM medicines m
            LEFT JOIN medicine_batches b ON b.medicine_id = m.medicine_id
            WHERE m.is_active = 1
            GROUP BY
                m.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.dosage_strength,
                m.reorder_level
            HAVING sellable_quantity <= m.reorder_level
            ORDER BY shortage_below_reorder DESC, m.medicine_code ASC;
            """;

        List<LowStockAlertItem> alerts = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            alerts.Add(new LowStockAlertItem(
                MedicineId: reader.GetUInt32("medicine_id"),
                MedicineCode: reader.GetString("medicine_code"),
                GenericName: reader.GetString("generic_name"),
                BrandName: reader.GetString("brand_name"),
                DosageStrength: reader.GetString("dosage_strength"),
                ReorderLevel: reader.GetUInt32("reorder_level"),
                SellableQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("sellable_quantity"))),
                ShortageBelowReorder: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("shortage_below_reorder")))));
        }

        return alerts;
    }

    public async Task<IReadOnlyList<ExpiryAlertItem>> GetExpiryAlertsAsync(
        int withinDays = 30,
        bool includeExpired = true,
        CancellationToken cancellationToken = default)
    {
        int clampedDays = Math.Clamp(withinDays, 1, 365);

        const string sql = """
            SELECT
                b.batch_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                s.supplier_name,
                b.batch_number,
                b.expiry_date,
                DATEDIFF(b.expiry_date, CURDATE()) AS days_remaining,
                b.available_quantity,
                b.purchase_price AS unit_cost_lkr,
                ROUND(b.available_quantity * b.purchase_price, 2) AS stock_cost_at_risk_lkr,
                CASE
                    WHEN b.expiry_date <= CURDATE() THEN 'EXPIRED - DO NOT SELL'
                    ELSE CONCAT('EXPIRING WITHIN ', @withinDays, ' DAYS')
                END AS expiry_status
            FROM medicine_batches b
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id
            INNER JOIN suppliers s ON s.supplier_id = b.supplier_id
            WHERE b.is_active = 1
              AND b.available_quantity > 0
              AND b.expiry_date <= DATE_ADD(CURDATE(), INTERVAL @withinDays DAY)
              AND (@includeExpired = 1 OR b.expiry_date > CURDATE())
            ORDER BY b.expiry_date ASC, m.medicine_code ASC;
            """;

        List<ExpiryAlertItem> alerts = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@withinDays", clampedDays);
        command.Parameters.AddWithValue("@includeExpired", includeExpired ? 1 : 0);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            alerts.Add(new ExpiryAlertItem(
                BatchId: reader.GetUInt32("batch_id"),
                MedicineCode: reader.GetString("medicine_code"),
                GenericName: reader.GetString("generic_name"),
                BrandName: reader.GetString("brand_name"),
                SupplierName: reader.GetString("supplier_name"),
                BatchNumber: reader.GetString("batch_number"),
                ExpiryDate: DateOnly.FromDateTime(reader.GetDateTime("expiry_date")),
                DaysRemaining: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("days_remaining"))),
                AvailableQuantity: reader.GetInt32("available_quantity"),
                UnitCostLkr: reader.GetDecimal("unit_cost_lkr"),
                StockCostAtRiskLkr: reader.GetDecimal("stock_cost_at_risk_lkr"),
                ExpiryStatus: reader.GetString("expiry_status")));
        }

        return alerts;
    }

    public async Task<InventoryAlertSummary> GetAlertSummaryAsync(
        int expiringWithinDays = 30,
        CancellationToken cancellationToken = default)
    {
        int clampedDays = Math.Clamp(expiringWithinDays, 1, 365);

        const string batchMetricsSql = """
            SELECT
                COALESCE(SUM(CASE WHEN b.expiry_date <= CURDATE() AND b.available_quantity > 0 THEN 1 ELSE 0 END), 0) AS expired_with_stock_count,
                COALESCE(SUM(CASE WHEN b.expiry_date <= CURDATE() AND b.available_quantity > 0 THEN b.available_quantity ELSE 0 END), 0) AS expired_units_remaining,
                ROUND(COALESCE(SUM(CASE WHEN b.expiry_date <= CURDATE() AND b.available_quantity > 0 THEN b.available_quantity * b.purchase_price ELSE 0.00 END), 0.00), 2) AS expired_cost_at_risk_lkr,
                COALESCE(SUM(CASE WHEN b.expiry_date <= CURDATE() AND b.available_quantity = 0 THEN 1 ELSE 0 END), 0) AS expired_disposed_count,
                COALESCE(SUM(CASE
                    WHEN m.is_active = 1 AND b.is_active = 1 AND b.available_quantity > 0
                         AND b.expiry_date > CURDATE()
                         AND b.expiry_date <= DATE_ADD(CURDATE(), INTERVAL @withinDays DAY)
                    THEN 1 ELSE 0 END), 0) AS expiring_soon_count,
                COALESCE(SUM(CASE
                    WHEN m.is_active = 1 AND b.is_active = 1 AND b.available_quantity > 0
                         AND b.expiry_date > CURDATE()
                         AND b.expiry_date <= DATE_ADD(CURDATE(), INTERVAL @withinDays DAY)
                    THEN b.available_quantity ELSE 0 END), 0) AS expiring_soon_units,
                ROUND(COALESCE(SUM(CASE
                    WHEN m.is_active = 1 AND b.is_active = 1 AND b.available_quantity > 0
                         AND b.expiry_date > CURDATE()
                         AND b.expiry_date <= DATE_ADD(CURDATE(), INTERVAL @withinDays DAY)
                    THEN b.available_quantity * b.purchase_price ELSE 0.00 END), 0.00), 2) AS expiring_soon_cost_lkr
            FROM medicine_batches b
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id;
            """;

        const string medicineMetricsSql = """
            SELECT
                COUNT(*) AS total_active_medicines,
                COALESCE(SUM(CASE WHEN agg.sellable_qty > 0 AND agg.sellable_qty <= agg.reorder_level THEN 1 ELSE 0 END), 0) AS low_stock_count,
                COALESCE(SUM(CASE WHEN agg.sellable_qty <= 0 THEN 1 ELSE 0 END), 0) AS out_of_stock_count
            FROM (
                SELECT
                    m.medicine_id,
                    m.reorder_level,
                    COALESCE(SUM(CASE
                        WHEN b.is_active = 1 AND b.expiry_date > CURDATE() THEN b.available_quantity
                        ELSE 0
                    END), 0) AS sellable_qty
                FROM medicines m
                LEFT JOIN medicine_batches b ON b.medicine_id = m.medicine_id
                WHERE m.is_active = 1
                GROUP BY m.medicine_id, m.reorder_level
            ) agg;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        int expiredWithStock = 0, expiredUnits = 0, expiredDisposed = 0, expiringSoonCount = 0, expiringSoonUnits = 0;
        decimal expiredCost = 0m, expiringSoonCost = 0m;

        await using (MySqlCommand batchCmd = new(batchMetricsSql, connection))
        {
            batchCmd.Parameters.AddWithValue("@withinDays", clampedDays);
            await using MySqlDataReader reader = await batchCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                expiredWithStock = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("expired_with_stock_count")));
                expiredUnits = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("expired_units_remaining")));
                expiredCost = reader.GetDecimal("expired_cost_at_risk_lkr");
                expiredDisposed = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("expired_disposed_count")));
                expiringSoonCount = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("expiring_soon_count")));
                expiringSoonUnits = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("expiring_soon_units")));
                expiringSoonCost = reader.GetDecimal("expiring_soon_cost_lkr");
            }
        }

        int totalActiveMeds = 0, lowStockCount = 0, outOfStockCount = 0;
        await using (MySqlCommand medCmd = new(medicineMetricsSql, connection))
        {
            await using MySqlDataReader reader = await medCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                totalActiveMeds = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_active_medicines")));
                lowStockCount = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("low_stock_count")));
                outOfStockCount = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("out_of_stock_count")));
            }
        }

        return new InventoryAlertSummary(
            TotalActiveMedicines: totalActiveMeds,
            ExpiredBatchesWithStockCount: expiredWithStock,
            ExpiredUnitsRemaining: expiredUnits,
            ExpiredCostAtRiskLkr: expiredCost,
            ExpiredBatchesDisposedCount: expiredDisposed,
            ExpiringWithinDays: clampedDays,
            ExpiringSoonBatchesCount: expiringSoonCount,
            ExpiringSoonUnits: expiringSoonUnits,
            ExpiringSoonCostAtRiskLkr: expiringSoonCost,
            LowStockMedicinesCount: lowStockCount,
            OutOfStockMedicinesCount: outOfStockCount);
    }

    public async Task<IReadOnlyList<BatchExpiryAlertItem>> GetExpiredBatchesAsync(
        string? searchTerm = null,
        ExpiredBatchFilter disposalFilter = ExpiredBatchFilter.All,
        CancellationToken cancellationToken = default)
    {
        string disposalClause = disposalFilter switch
        {
            ExpiredBatchFilter.WithRemainingStock => "AND b.available_quantity > 0",
            ExpiredBatchFilter.DisposedOnly => "AND b.available_quantity = 0",
            _ => string.Empty
        };

        string sql = $"""
            SELECT
                b.batch_id,
                b.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.dosage_strength,
                s.supplier_name,
                b.batch_number,
                b.expiry_date,
                DATEDIFF(b.expiry_date, CURDATE()) AS days_remaining,
                b.received_quantity,
                b.available_quantity,
                b.purchase_price AS unit_cost_lkr,
                ROUND(b.available_quantity * b.purchase_price, 2) AS stock_cost_at_risk_lkr,
                b.is_active
            FROM medicine_batches b
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id
            INNER JOIN suppliers s ON s.supplier_id = b.supplier_id
            WHERE b.expiry_date <= CURDATE()
              {disposalClause}
              AND (
                  @searchPattern IS NULL
                  OR b.batch_number LIKE @searchPattern
                  OR m.medicine_code LIKE @searchPattern
                  OR m.generic_name LIKE @searchPattern
                  OR m.brand_name LIKE @searchPattern
                  OR s.supplier_name LIKE @searchPattern
              )
            ORDER BY (b.available_quantity > 0) DESC, b.expiry_date ASC, m.medicine_code ASC;
            """;

        return await ExecuteBatchExpiryAlertQueryAsync(sql, searchTerm, null, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BatchExpiryAlertItem>> GetExpiringSoonBatchesAsync(
        int withinDays = 30,
        string? searchTerm = null,
        CancellationToken cancellationToken = default)
    {
        int clampedDays = Math.Clamp(withinDays, 1, 365);

        const string sql = """
            SELECT
                b.batch_id,
                b.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.dosage_strength,
                s.supplier_name,
                b.batch_number,
                b.expiry_date,
                DATEDIFF(b.expiry_date, CURDATE()) AS days_remaining,
                b.received_quantity,
                b.available_quantity,
                b.purchase_price AS unit_cost_lkr,
                ROUND(b.available_quantity * b.purchase_price, 2) AS stock_cost_at_risk_lkr,
                b.is_active
            FROM medicine_batches b
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id
            INNER JOIN suppliers s ON s.supplier_id = b.supplier_id
            WHERE m.is_active = 1
              AND b.is_active = 1
              AND b.available_quantity > 0
              AND b.expiry_date > CURDATE()
              AND b.expiry_date <= DATE_ADD(CURDATE(), INTERVAL @withinDays DAY)
              AND (
                  @searchPattern IS NULL
                  OR b.batch_number LIKE @searchPattern
                  OR m.medicine_code LIKE @searchPattern
                  OR m.generic_name LIKE @searchPattern
                  OR m.brand_name LIKE @searchPattern
                  OR s.supplier_name LIKE @searchPattern
              )
            ORDER BY b.expiry_date ASC, b.batch_id ASC;
            """;

        return await ExecuteBatchExpiryAlertQueryAsync(sql, searchTerm, clampedDays, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<StockLevelAlertItem>> GetLowStockMedicinesAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        CancellationToken cancellationToken = default)
    {
        return QueryStockLevelAlertsAsync(
            havingClause: "HAVING sellable_quantity > 0 AND sellable_quantity <= m.reorder_level",
            orderByClause: "ORDER BY shortage_below_reorder DESC, m.medicine_code ASC",
            searchTerm: searchTerm,
            categoryId: categoryId,
            cancellationToken: cancellationToken);
    }

    public Task<IReadOnlyList<StockLevelAlertItem>> GetOutOfStockMedicinesAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        CancellationToken cancellationToken = default)
    {
        return QueryStockLevelAlertsAsync(
            havingClause: "HAVING sellable_quantity <= 0",
            orderByClause: "ORDER BY m.reorder_level DESC, m.medicine_code ASC",
            searchTerm: searchTerm,
            categoryId: categoryId,
            cancellationToken: cancellationToken);
    }

    private async Task<IReadOnlyList<BatchExpiryAlertItem>> ExecuteBatchExpiryAlertQueryAsync(
        string sql,
        string? searchTerm,
        int? withinDays,
        CancellationToken cancellationToken)
    {
        string? searchPattern = string.IsNullOrWhiteSpace(searchTerm) ? null : $"%{searchTerm.Trim()}%";
        List<BatchExpiryAlertItem> items = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);
        if (withinDays.HasValue)
        {
            command.Parameters.AddWithValue("@withinDays", withinDays.Value);
        }

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new BatchExpiryAlertItem(
                BatchId: reader.GetUInt32("batch_id"),
                MedicineId: reader.GetUInt32("medicine_id"),
                MedicineCode: reader.GetString("medicine_code"),
                GenericName: reader.GetString("generic_name"),
                BrandName: reader.GetString("brand_name"),
                DosageStrength: reader.GetString("dosage_strength"),
                SupplierName: reader.GetString("supplier_name"),
                BatchNumber: reader.GetString("batch_number"),
                ExpiryDate: DateOnly.FromDateTime(reader.GetDateTime("expiry_date")),
                DaysRemaining: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("days_remaining"))),
                ReceivedQuantity: reader.GetInt32("received_quantity"),
                AvailableQuantity: reader.GetInt32("available_quantity"),
                UnitCostLkr: reader.GetDecimal("unit_cost_lkr"),
                StockCostAtRiskLkr: reader.GetDecimal("stock_cost_at_risk_lkr"),
                IsActive: reader.GetBoolean("is_active")));
        }

        return items;
    }

    private async Task<IReadOnlyList<StockLevelAlertItem>> QueryStockLevelAlertsAsync(
        string havingClause,
        string orderByClause,
        string? searchTerm,
        uint? categoryId,
        CancellationToken cancellationToken)
    {
        string sql = $"""
            SELECT
                m.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.category_id,
                c.category_name,
                m.dosage_strength,
                m.unit_of_measure,
                m.reorder_level,
                COALESCE(SUM(CASE
                    WHEN b.is_active = 1 AND b.expiry_date > CURDATE() THEN b.available_quantity
                    ELSE 0
                END), 0) AS sellable_quantity,
                COALESCE(SUM(b.available_quantity), 0) AS total_physical_quantity,
                COALESCE(SUM(CASE
                    WHEN b.is_active = 1 AND b.expiry_date <= CURDATE() THEN b.available_quantity
                    ELSE 0
                END), 0) AS expired_quantity,
                COALESCE(SUM(CASE
                    WHEN b.is_active = 0 THEN b.available_quantity
                    ELSE 0
                END), 0) AS inactive_batch_quantity,
                GREATEST(0, CAST(m.reorder_level AS SIGNED) - COALESCE(SUM(CASE
                    WHEN b.is_active = 1 AND b.expiry_date > CURDATE() THEN b.available_quantity
                    ELSE 0
                END), 0)) AS shortage_below_reorder
            FROM medicines m
            INNER JOIN medicine_categories c ON c.category_id = m.category_id
            LEFT JOIN medicine_batches b ON b.medicine_id = m.medicine_id
            WHERE m.is_active = 1
              AND (@categoryId IS NULL OR m.category_id = @categoryId)
              AND (
                  @searchPattern IS NULL
                  OR m.medicine_code LIKE @searchPattern
                  OR m.generic_name LIKE @searchPattern
                  OR m.brand_name LIKE @searchPattern
                  OR c.category_name LIKE @searchPattern
              )
            GROUP BY
                m.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.category_id,
                c.category_name,
                m.dosage_strength,
                m.unit_of_measure,
                m.reorder_level
            {havingClause}
            {orderByClause};
            """;

        string? searchPattern = string.IsNullOrWhiteSpace(searchTerm) ? null : $"%{searchTerm.Trim()}%";
        List<StockLevelAlertItem> items = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.AddWithValue("@categoryId", categoryId.HasValue ? categoryId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@searchPattern", searchPattern is null ? DBNull.Value : searchPattern);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new StockLevelAlertItem(
                MedicineId: reader.GetUInt32("medicine_id"),
                MedicineCode: reader.GetString("medicine_code"),
                GenericName: reader.GetString("generic_name"),
                BrandName: reader.GetString("brand_name"),
                CategoryId: reader.GetUInt32("category_id"),
                CategoryName: reader.GetString("category_name"),
                DosageStrength: reader.GetString("dosage_strength"),
                UnitOfMeasure: reader.GetString("unit_of_measure"),
                ReorderLevel: reader.GetUInt32("reorder_level"),
                SellableQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("sellable_quantity"))),
                TotalPhysicalQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("total_physical_quantity"))),
                ExpiredQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("expired_quantity"))),
                InactiveBatchQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("inactive_batch_quantity"))),
                ShortageBelowReorder: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("shortage_below_reorder")))));
        }

        return items;
    }

    public async Task<IReadOnlyList<InventoryValuationItem>> GetInventoryValuationByCategoryAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                c.category_id,
                c.category_name,
                COUNT(DISTINCT CASE WHEN m.is_active = 1 THEN m.medicine_id END) AS active_medicines,
                COUNT(DISTINCT CASE
                    WHEN m.is_active = 1 AND b.is_active = 1 AND b.available_quantity > 0 AND b.expiry_date > CURDATE()
                    THEN b.batch_id
                END) AS sellable_batches,
                COALESCE(SUM(b.available_quantity), 0) AS physical_units,
                ROUND(COALESCE(SUM(b.available_quantity * b.purchase_price), 0.00), 2) AS physical_acquisition_cost_lkr,
                COALESCE(SUM(CASE
                    WHEN m.is_active = 1 AND b.is_active = 1 AND b.expiry_date > CURDATE()
                    THEN b.available_quantity ELSE 0
                END), 0) AS sellable_units,
                ROUND(COALESCE(SUM(CASE
                    WHEN m.is_active = 1 AND b.is_active = 1 AND b.expiry_date > CURDATE()
                    THEN b.available_quantity * b.purchase_price ELSE 0.00
                END), 0.00), 2) AS sellable_acquisition_cost_lkr,
                COALESCE(SUM(CASE
                    WHEN b.batch_id IS NOT NULL AND NOT (m.is_active = 1 AND b.is_active = 1 AND b.expiry_date > CURDATE())
                    THEN b.available_quantity ELSE 0
                END), 0) AS non_sellable_units,
                ROUND(COALESCE(SUM(CASE
                    WHEN b.batch_id IS NOT NULL AND NOT (m.is_active = 1 AND b.is_active = 1 AND b.expiry_date > CURDATE())
                    THEN b.available_quantity * b.purchase_price ELSE 0.00
                END), 0.00), 2) AS non_sellable_acquisition_cost_lkr,
                ROUND(COALESCE(SUM(CASE
                    WHEN m.is_active = 1 AND b.is_active = 1 AND b.expiry_date > CURDATE()
                    THEN b.available_quantity * b.selling_price ELSE 0.00
                END), 0.00), 2) AS sellable_retail_value_lkr,
                ROUND(COALESCE(SUM(CASE
                    WHEN m.is_active = 1 AND b.is_active = 1 AND b.expiry_date > CURDATE()
                    THEN b.available_quantity * (b.selling_price - b.purchase_price) ELSE 0.00
                END), 0.00), 2) AS potential_sellable_margin_lkr
            FROM medicine_categories c
            LEFT JOIN medicines m ON m.category_id = c.category_id
            LEFT JOIN medicine_batches b ON b.medicine_id = m.medicine_id
            WHERE c.is_active = 1
               OR b.available_quantity > 0
            GROUP BY c.category_id, c.category_name
            ORDER BY physical_acquisition_cost_lkr DESC, c.category_name ASC;
            """;

        List<InventoryValuationItem> items = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new InventoryValuationItem(
                CategoryId: reader.GetUInt32("category_id"),
                CategoryName: reader.GetString("category_name"),
                ActiveMedicines: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("active_medicines"))),
                SellableBatches: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("sellable_batches"))),
                PhysicalUnits: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("physical_units"))),
                PhysicalAcquisitionCostLkr: reader.GetDecimal("physical_acquisition_cost_lkr"),
                SellableUnits: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("sellable_units"))),
                SellableAcquisitionCostLkr: reader.GetDecimal("sellable_acquisition_cost_lkr"),
                NonSellableUnits: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("non_sellable_units"))),
                NonSellableAcquisitionCostLkr: reader.GetDecimal("non_sellable_acquisition_cost_lkr"),
                SellableRetailValueLkr: reader.GetDecimal("sellable_retail_value_lkr"),
                PotentialSellableMarginLkr: reader.GetDecimal("potential_sellable_margin_lkr")));
        }

        return items;
    }

    public async Task<DashboardInventorySnapshot> GetDashboardInventorySnapshotAsync(
        int expiringWithinDays = 30,
        CancellationToken cancellationToken = default)
    {
        int clampedDays = Math.Clamp(expiringWithinDays, 1, 365);

        InventoryOverviewMetrics overview = await GetInventoryOverviewMetricsAsync(cancellationToken)
            .ConfigureAwait(false);
        InventoryAlertSummary alerts = await GetAlertSummaryAsync(clampedDays, cancellationToken)
            .ConfigureAwait(false);

        const string batchCountSql = """
            SELECT
                COUNT(CASE WHEN b.is_active = 1 AND m.is_active = 1 THEN 1 END) AS active_batch_count,
                COUNT(CASE
                    WHEN b.is_active = 1 AND m.is_active = 1 AND b.available_quantity > 0 AND b.expiry_date > CURDATE()
                    THEN 1
                END) AS sellable_batch_count
            FROM medicine_batches b
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id;
            """;

        int activeBatchCount = 0;
        int sellableBatchCount = 0;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(batchCountSql, connection);
        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            activeBatchCount = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("active_batch_count")));
            sellableBatchCount = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("sellable_batch_count")));
        }

        return new DashboardInventorySnapshot(
            TotalActiveMedicines: overview.TotalActiveMedicines,
            TotalPhysicalUnits: overview.TotalPhysicalUnits,
            TotalSellableUnits: overview.TotalSellableUnits,
            ActiveBatchCount: activeBatchCount,
            SellableBatchCount: sellableBatchCount,
            ExpiredBatchesWithStockCount: alerts.ExpiredBatchesWithStockCount,
            ExpiringSoonBatchesCount: alerts.ExpiringSoonBatchesCount,
            LowStockMedicinesCount: overview.LowStockMedicineCount,
            OutOfStockMedicinesCount: overview.OutOfStockMedicineCount);
    }

    public async Task<IReadOnlyList<DashboardRecentBatchItem>> GetRecentlyReceivedBatchesAsync(
        int limit = 5,
        CancellationToken cancellationToken = default)
    {
        int clampedLimit = Math.Clamp(limit, 1, 25);

        const string sql = """
            SELECT
                b.batch_id,
                b.batch_number,
                m.medicine_code,
                m.brand_name,
                m.generic_name,
                m.dosage_strength,
                COALESCE(s.supplier_name, 'Unassigned Supplier') AS supplier_name,
                b.received_quantity,
                b.available_quantity,
                b.expiry_date,
                b.created_at,
                b.is_active
            FROM medicine_batches b
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id
            LEFT JOIN suppliers s ON s.supplier_id = b.supplier_id
            ORDER BY b.created_at DESC, b.batch_id DESC
            LIMIT @limit;
            """;

        List<DashboardRecentBatchItem> items = new();

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        command.Parameters.Add("@limit", MySqlDbType.Int32).Value = clampedLimit;

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new DashboardRecentBatchItem(
                BatchId: reader.GetUInt32("batch_id"),
                BatchNumber: reader.GetString("batch_number"),
                MedicineCode: reader.GetString("medicine_code"),
                BrandName: reader.GetString("brand_name"),
                GenericName: reader.GetString("generic_name"),
                DosageStrength: reader.GetString("dosage_strength"),
                SupplierName: reader.GetString("supplier_name"),
                ReceivedQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("received_quantity"))),
                AvailableQuantity: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("available_quantity"))),
                ExpiryDate: DateOnly.FromDateTime(reader.GetDateTime("expiry_date")),
                CreatedAt: reader.GetDateTime("created_at"),
                IsActive: reader.GetBoolean("is_active")));
        }

        return items;
    }
}
