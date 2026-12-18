using System.Globalization;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Purchasing;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Purchasing;

/// <summary>
/// Read-only MySQL implementation of <see cref="IPurchaseReportRepository"/>.
/// Aggregates purchase headers and item quantities via pre-aggregated subqueries so header
/// totals and discounts are never double-counted when joining <c>purchase_items</c>.
/// All financial calculations strictly include <c>status = 'RECEIVED'</c> purchases only.
/// </summary>
public sealed class PurchaseReportRepository : IPurchaseReportRepository
{
    private readonly DatabaseConnection _databaseConnection;

    public PurchaseReportRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<PurchaseExpenditureSummary> GetExpenditureSummaryAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // Header-level aggregation with pre-aggregated purchase_items prevents double-counting.
        const string sql = """
            SELECT
                COUNT(p.purchase_id) AS purchase_count,
                COALESCE(SUM(COALESCE(pi_agg.line_count, 0)), 0) AS total_line_items,
                COALESCE(SUM(COALESCE(pi_agg.total_units, 0)), 0) AS total_units_purchased,
                COALESCE(SUM(p.subtotal_amount), 0.00) AS gross_line_expenditure,
                COALESCE(SUM(p.discount_amount), 0.00) AS total_discounts,
                COALESCE(SUM(p.total_amount), 0.00) AS net_purchase_expenditure
            FROM purchases p
            LEFT JOIN (
                SELECT
                    purchase_id,
                    COUNT(*) AS line_count,
                    COALESCE(SUM(quantity), 0) AS total_units
                FROM purchase_items
                GROUP BY purchase_id
            ) pi_agg ON pi_agg.purchase_id = p.purchase_id
            WHERE p.status = 'RECEIVED'
              AND (@startDate IS NULL OR p.purchase_date >= @startDate)
              AND (@endDateExclusive IS NULL OR p.purchase_date < @endDateExclusive)
              AND (@supplierId IS NULL OR p.supplier_id = @supplierId);
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddCommonFilterParameters(command, filter);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new PurchaseExpenditureSummary(0, 0, 0, 0.00m, 0.00m, 0.00m);
        }

        return new PurchaseExpenditureSummary(
            PurchaseCount: reader.GetInt32("purchase_count"),
            TotalLineItems: reader.GetInt32("total_line_items"),
            TotalUnitsPurchased: reader.GetInt32("total_units_purchased"),
            GrossLineExpenditureLkr: reader.GetDecimal("gross_line_expenditure"),
            TotalDiscountsLkr: reader.GetDecimal("total_discounts"),
            NetPurchaseExpenditureLkr: reader.GetDecimal("net_purchase_expenditure"));
    }

    public async Task<IReadOnlyList<PurchasePeriodReportItem>> GetPeriodBreakdownAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        string sql = filter.Granularity switch
        {
            PurchaseReportGranularity.Monthly => """
                SELECT
                    DATE_FORMAT(p.purchase_date, '%Y-%m') AS period_label,
                    MIN(DATE(p.purchase_date)) AS period_start,
                    MAX(DATE(p.purchase_date)) AS period_end,
                    COUNT(p.purchase_id) AS purchase_count,
                    COALESCE(SUM(COALESCE(pi_agg.total_units, 0)), 0) AS total_units_purchased,
                    COALESCE(SUM(p.subtotal_amount), 0.00) AS gross_line_expenditure,
                    COALESCE(SUM(p.discount_amount), 0.00) AS total_discounts,
                    COALESCE(SUM(p.total_amount), 0.00) AS net_purchase_expenditure
                FROM purchases p
                LEFT JOIN (
                    SELECT purchase_id, COALESCE(SUM(quantity), 0) AS total_units
                    FROM purchase_items
                    GROUP BY purchase_id
                ) pi_agg ON pi_agg.purchase_id = p.purchase_id
                WHERE p.status = 'RECEIVED'
                  AND (@startDate IS NULL OR p.purchase_date >= @startDate)
                  AND (@endDateExclusive IS NULL OR p.purchase_date < @endDateExclusive)
                  AND (@supplierId IS NULL OR p.supplier_id = @supplierId)
                GROUP BY DATE_FORMAT(p.purchase_date, '%Y-%m')
                ORDER BY period_label DESC;
                """,
            PurchaseReportGranularity.Weekly => """
                SELECT
                    CONCAT(YEAR(p.purchase_date), '-W', LPAD(WEEK(p.purchase_date, 3), 2, '0')) AS period_label,
                    MIN(DATE(p.purchase_date)) AS period_start,
                    MAX(DATE(p.purchase_date)) AS period_end,
                    COUNT(p.purchase_id) AS purchase_count,
                    COALESCE(SUM(COALESCE(pi_agg.total_units, 0)), 0) AS total_units_purchased,
                    COALESCE(SUM(p.subtotal_amount), 0.00) AS gross_line_expenditure,
                    COALESCE(SUM(p.discount_amount), 0.00) AS total_discounts,
                    COALESCE(SUM(p.total_amount), 0.00) AS net_purchase_expenditure
                FROM purchases p
                LEFT JOIN (
                    SELECT purchase_id, COALESCE(SUM(quantity), 0) AS total_units
                    FROM purchase_items
                    GROUP BY purchase_id
                ) pi_agg ON pi_agg.purchase_id = p.purchase_id
                WHERE p.status = 'RECEIVED'
                  AND (@startDate IS NULL OR p.purchase_date >= @startDate)
                  AND (@endDateExclusive IS NULL OR p.purchase_date < @endDateExclusive)
                  AND (@supplierId IS NULL OR p.supplier_id = @supplierId)
                GROUP BY YEARWEEK(p.purchase_date, 3), CONCAT(YEAR(p.purchase_date), '-W', LPAD(WEEK(p.purchase_date, 3), 2, '0'))
                ORDER BY period_start DESC;
                """,
            _ => """
                SELECT
                    DATE_FORMAT(MIN(p.purchase_date), '%Y-%m-%d') AS period_label,
                    DATE(p.purchase_date) AS period_start,
                    DATE(p.purchase_date) AS period_end,
                    COUNT(p.purchase_id) AS purchase_count,
                    COALESCE(SUM(COALESCE(pi_agg.total_units, 0)), 0) AS total_units_purchased,
                    COALESCE(SUM(p.subtotal_amount), 0.00) AS gross_line_expenditure,
                    COALESCE(SUM(p.discount_amount), 0.00) AS total_discounts,
                    COALESCE(SUM(p.total_amount), 0.00) AS net_purchase_expenditure
                FROM purchases p
                LEFT JOIN (
                    SELECT purchase_id, COALESCE(SUM(quantity), 0) AS total_units
                    FROM purchase_items
                    GROUP BY purchase_id
                ) pi_agg ON pi_agg.purchase_id = p.purchase_id
                WHERE p.status = 'RECEIVED'
                  AND (@startDate IS NULL OR p.purchase_date >= @startDate)
                  AND (@endDateExclusive IS NULL OR p.purchase_date < @endDateExclusive)
                  AND (@supplierId IS NULL OR p.supplier_id = @supplierId)
                GROUP BY DATE(p.purchase_date)
                ORDER BY period_start DESC;
                """
        };

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddCommonFilterParameters(command, filter);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PurchasePeriodReportItem> items = new();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new PurchasePeriodReportItem(
                PeriodLabel: reader.GetString("period_label"),
                PeriodStartDate: DateOnly.FromDateTime(reader.GetDateTime("period_start")),
                PeriodEndDate: DateOnly.FromDateTime(reader.GetDateTime("period_end")),
                PurchaseCount: reader.GetInt32("purchase_count"),
                TotalUnitsPurchased: reader.GetInt32("total_units_purchased"),
                GrossLineExpenditureLkr: reader.GetDecimal("gross_line_expenditure"),
                TotalDiscountsLkr: reader.GetDecimal("total_discounts"),
                NetPurchaseExpenditureLkr: reader.GetDecimal("net_purchase_expenditure")));
        }

        return items;
    }

    public async Task<IReadOnlyList<SupplierPurchaseReportItem>> GetSupplierSummaryReportAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // Includes historical inactive suppliers; aggregates header totals without item-join duplication.
        const string sql = """
            SELECT
                s.supplier_id,
                s.supplier_code,
                s.supplier_name,
                s.is_active,
                COUNT(p.purchase_id) AS purchase_count,
                COALESCE(SUM(COALESCE(pi_agg.line_count, 0)), 0) AS total_line_items,
                COALESCE(SUM(COALESCE(pi_agg.total_units, 0)), 0) AS total_units_purchased,
                COALESCE(SUM(p.subtotal_amount), 0.00) AS gross_line_expenditure,
                COALESCE(SUM(p.discount_amount), 0.00) AS total_discounts,
                COALESCE(SUM(p.total_amount), 0.00) AS net_purchase_expenditure,
                MAX(p.purchase_date) AS last_purchase_date
            FROM purchases p
            INNER JOIN suppliers s ON s.supplier_id = p.supplier_id
            LEFT JOIN (
                SELECT
                    purchase_id,
                    COUNT(*) AS line_count,
                    COALESCE(SUM(quantity), 0) AS total_units
                FROM purchase_items
                GROUP BY purchase_id
            ) pi_agg ON pi_agg.purchase_id = p.purchase_id
            WHERE p.status = 'RECEIVED'
              AND (@startDate IS NULL OR p.purchase_date >= @startDate)
              AND (@endDateExclusive IS NULL OR p.purchase_date < @endDateExclusive)
              AND (@supplierId IS NULL OR p.supplier_id = @supplierId)
            GROUP BY s.supplier_id, s.supplier_code, s.supplier_name, s.is_active
            ORDER BY net_purchase_expenditure DESC, purchase_count DESC, s.supplier_name ASC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddCommonFilterParameters(command, filter);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<SupplierPurchaseReportItem> items = new();
        int lastDateOrdinal = reader.GetOrdinal("last_purchase_date");

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new SupplierPurchaseReportItem(
                SupplierId: reader.GetUInt32("supplier_id"),
                SupplierCode: reader.GetString("supplier_code"),
                SupplierName: reader.GetString("supplier_name"),
                PurchaseCount: reader.GetInt32("purchase_count"),
                TotalLineItems: reader.GetInt32("total_line_items"),
                TotalUnitsPurchased: reader.GetInt32("total_units_purchased"),
                GrossLineExpenditureLkr: reader.GetDecimal("gross_line_expenditure"),
                TotalDiscountsLkr: reader.GetDecimal("total_discounts"),
                NetPurchaseExpenditureLkr: reader.GetDecimal("net_purchase_expenditure"),
                LastPurchaseDate: reader.IsDBNull(lastDateOrdinal) ? null : reader.GetDateTime(lastDateOrdinal),
                IsActive: reader.GetBoolean("is_active")));
        }

        return items;
    }

    public async Task<IReadOnlyList<MedicinePurchaseReportItem>> GetMedicineSummaryReportAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // Gross line cost before header-level discounts; average cost weighted strictly by quantity.
        const string sql = """
            SELECT
                m.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.dosage_strength,
                m.unit_of_measure,
                m.is_active,
                COUNT(DISTINCT p.purchase_id) AS purchase_count,
                COUNT(DISTINCT mb.batch_id) AS batch_count,
                COALESCE(SUM(pi.quantity), 0) AS total_units_purchased,
                COALESCE(SUM(pi.line_total), 0.00) AS gross_line_expenditure
            FROM purchase_items pi
            INNER JOIN purchases p ON p.purchase_id = pi.purchase_id
            INNER JOIN medicines m ON m.medicine_id = pi.medicine_id
            LEFT JOIN medicine_batches mb ON mb.purchase_item_id = pi.purchase_item_id
            WHERE p.status = 'RECEIVED'
              AND (@startDate IS NULL OR p.purchase_date >= @startDate)
              AND (@endDateExclusive IS NULL OR p.purchase_date < @endDateExclusive)
              AND (@supplierId IS NULL OR p.supplier_id = @supplierId)
              AND (@medicineId IS NULL OR pi.medicine_id = @medicineId)
            GROUP BY
                m.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.dosage_strength,
                m.unit_of_measure,
                m.is_active
            ORDER BY gross_line_expenditure DESC, total_units_purchased DESC, m.brand_name ASC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddCommonFilterParameters(command, filter);
        command.Parameters.AddWithValue("@medicineId", filter.MedicineId.HasValue ? filter.MedicineId.Value : DBNull.Value);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<MedicinePurchaseReportItem> items = new();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            int totalUnits = reader.GetInt32("total_units_purchased");
            decimal grossCost = reader.GetDecimal("gross_line_expenditure");
            decimal weightedAvgUnitCost = totalUnits > 0
                ? decimal.Round(grossCost / totalUnits, 2, MidpointRounding.AwayFromZero)
                : 0.00m;

            items.Add(new MedicinePurchaseReportItem(
                MedicineId: reader.GetUInt32("medicine_id"),
                MedicineCode: reader.GetString("medicine_code"),
                GenericName: reader.GetString("generic_name"),
                BrandName: reader.GetString("brand_name"),
                DosageStrength: reader.GetString("dosage_strength"),
                UnitOfMeasure: reader.GetString("unit_of_measure"),
                PurchaseCount: reader.GetInt32("purchase_count"),
                BatchCount: reader.GetInt32("batch_count"),
                TotalUnitsPurchased: totalUnits,
                GrossLineExpenditureLkr: grossCost,
                AverageUnitCostLkr: weightedAvgUnitCost,
                IsActive: reader.GetBoolean("is_active")));
        }

        return items;
    }

    public async Task<PurchaseDashboardSummary> GetDashboardSummaryAsync(
        DateOnly today,
        CancellationToken cancellationToken = default)
    {
        DateTime todayStart = today.ToDateTime(TimeOnly.MinValue);
        DateTime tomorrowStart = today.AddDays(1).ToDateTime(TimeOnly.MinValue);
        DateTime monthStart = new DateOnly(today.Year, today.Month, 1).ToDateTime(TimeOnly.MinValue);
        DateTime nextMonthStart = new DateOnly(today.Year, today.Month, 1).AddMonths(1).ToDateTime(TimeOnly.MinValue);
        DateTime trendStart = new DateOnly(today.Year, today.Month, 1).AddMonths(-5).ToDateTime(TimeOnly.MinValue);

        const string kpiSql = """
            SELECT
                (SELECT COUNT(*) FROM purchases WHERE status = 'RECEIVED') AS total_received_count,
                (SELECT COUNT(*) FROM purchases WHERE status = 'RECEIVED' AND purchase_date >= @todayStart AND purchase_date < @tomorrowStart) AS today_count,
                (SELECT COALESCE(SUM(total_amount), 0.00) FROM purchases WHERE status = 'RECEIVED' AND purchase_date >= @todayStart AND purchase_date < @tomorrowStart) AS today_net,
                (SELECT COUNT(*) FROM purchases WHERE status = 'RECEIVED' AND purchase_date >= @monthStart AND purchase_date < @nextMonthStart) AS month_count,
                (SELECT COALESCE(SUM(total_amount), 0.00) FROM purchases WHERE status = 'RECEIVED' AND purchase_date >= @monthStart AND purchase_date < @nextMonthStart) AS month_net,
                (SELECT COUNT(*) FROM suppliers WHERE is_active = 1) AS active_suppliers;
            """;

        const string recentSql = """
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
                SELECT purchase_id, COUNT(*) AS line_count, COALESCE(SUM(quantity), 0) AS total_units
                FROM purchase_items
                GROUP BY purchase_id
            ) pi_agg ON pi_agg.purchase_id = p.purchase_id
            WHERE p.status = 'RECEIVED'
            ORDER BY p.purchase_date DESC, p.purchase_id DESC
            LIMIT 5;
            """;

        const string trendSql = """
            SELECT
                DATE_FORMAT(p.purchase_date, '%Y-%m') AS period_label,
                MIN(DATE(p.purchase_date)) AS period_start,
                MAX(DATE(p.purchase_date)) AS period_end,
                COUNT(p.purchase_id) AS purchase_count,
                COALESCE(SUM(COALESCE(pi_agg.total_units, 0)), 0) AS total_units_purchased,
                COALESCE(SUM(p.subtotal_amount), 0.00) AS gross_line_expenditure,
                COALESCE(SUM(p.discount_amount), 0.00) AS total_discounts,
                COALESCE(SUM(p.total_amount), 0.00) AS net_purchase_expenditure
            FROM purchases p
            LEFT JOIN (
                SELECT purchase_id, COALESCE(SUM(quantity), 0) AS total_units
                FROM purchase_items
                GROUP BY purchase_id
            ) pi_agg ON pi_agg.purchase_id = p.purchase_id
            WHERE p.status = 'RECEIVED'
              AND p.purchase_date >= @trendStart
              AND p.purchase_date < @nextMonthStart
            GROUP BY DATE_FORMAT(p.purchase_date, '%Y-%m')
            ORDER BY period_label ASC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        int totalReceivedCount = 0;
        int todayCount = 0;
        decimal todayNet = 0.00m;
        int monthCount = 0;
        decimal monthNet = 0.00m;
        int activeSuppliers = 0;

        await using (MySqlCommand kpiCmd = new(kpiSql, connection))
        {
            kpiCmd.Parameters.AddWithValue("@todayStart", todayStart);
            kpiCmd.Parameters.AddWithValue("@tomorrowStart", tomorrowStart);
            kpiCmd.Parameters.AddWithValue("@monthStart", monthStart);
            kpiCmd.Parameters.AddWithValue("@nextMonthStart", nextMonthStart);

            await using MySqlDataReader reader = await kpiCmd
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                totalReceivedCount = reader.GetInt32("total_received_count");
                todayCount = reader.GetInt32("today_count");
                todayNet = reader.GetDecimal("today_net");
                monthCount = reader.GetInt32("month_count");
                monthNet = reader.GetDecimal("month_net");
                activeSuppliers = reader.GetInt32("active_suppliers");
            }
        }

        List<PurchaseListItem> recentPurchases = new();
        await using (MySqlCommand recentCmd = new(recentSql, connection))
        {
            await using MySqlDataReader reader = await recentCmd
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            int invoiceOrdinal = reader.GetOrdinal("supplier_invoice_number");
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                recentPurchases.Add(new PurchaseListItem(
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
        }

        List<PurchasePeriodReportItem> monthlyTrend = new();
        await using (MySqlCommand trendCmd = new(trendSql, connection))
        {
            trendCmd.Parameters.AddWithValue("@trendStart", trendStart);
            trendCmd.Parameters.AddWithValue("@nextMonthStart", nextMonthStart);

            await using MySqlDataReader reader = await trendCmd
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                monthlyTrend.Add(new PurchasePeriodReportItem(
                    PeriodLabel: reader.GetString("period_label"),
                    PeriodStartDate: DateOnly.FromDateTime(reader.GetDateTime("period_start")),
                    PeriodEndDate: DateOnly.FromDateTime(reader.GetDateTime("period_end")),
                    PurchaseCount: reader.GetInt32("purchase_count"),
                    TotalUnitsPurchased: reader.GetInt32("total_units_purchased"),
                    GrossLineExpenditureLkr: reader.GetDecimal("gross_line_expenditure"),
                    TotalDiscountsLkr: reader.GetDecimal("total_discounts"),
                    NetPurchaseExpenditureLkr: reader.GetDecimal("net_purchase_expenditure")));
            }
        }

        return new PurchaseDashboardSummary(
            TodayPurchaseCount: todayCount,
            TodayNetExpenditureLkr: todayNet,
            MonthPurchaseCount: monthCount,
            MonthNetExpenditureLkr: monthNet,
            ActiveSuppliersCount: activeSuppliers,
            TotalReceivedPurchasesCount: totalReceivedCount,
            RecentReceivedPurchases: recentPurchases,
            MonthlyExpenditureTrend: monthlyTrend);
    }

    public async Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetReportFilterSuppliersAsync(
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT supplier_id, supplier_code, supplier_name, is_active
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

        List<PurchaseSupplierFilterItem> list = new();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new PurchaseSupplierFilterItem(
                SupplierId: reader.GetUInt32("supplier_id"),
                SupplierCode: reader.GetString("supplier_code"),
                SupplierName: reader.GetString("supplier_name"),
                IsActive: reader.GetBoolean("is_active")));
        }

        return list;
    }

    public async Task<IReadOnlyList<PurchaseMedicineFilterItem>> GetReportFilterMedicinesAsync(
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT medicine_id, medicine_code, brand_name, generic_name, is_active
            FROM medicines
            ORDER BY is_active DESC, brand_name ASC, medicine_id ASC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PurchaseMedicineFilterItem> list = new();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new PurchaseMedicineFilterItem(
                MedicineId: reader.GetUInt32("medicine_id"),
                MedicineCode: reader.GetString("medicine_code"),
                BrandName: reader.GetString("brand_name"),
                GenericName: reader.GetString("generic_name"),
                IsActive: reader.GetBoolean("is_active")));
        }

        return list;
    }

    private static void AddCommonFilterParameters(MySqlCommand command, PurchaseReportFilter filter)
    {
        command.Parameters.AddWithValue(
            "@startDate",
            filter.StartDate.HasValue
                ? filter.StartDate.Value.ToDateTime(TimeOnly.MinValue)
                : DBNull.Value);
        command.Parameters.AddWithValue(
            "@endDateExclusive",
            filter.EndDate.HasValue
                ? filter.EndDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue)
                : DBNull.Value);
        command.Parameters.AddWithValue(
            "@supplierId",
            filter.SupplierId.HasValue ? filter.SupplierId.Value : DBNull.Value);
    }
}
