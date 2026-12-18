using System.Globalization;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Sales;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Sales;

/// <summary>
/// Parameterized MySQL implementation of <see cref="ISalesReportRepository"/>.
/// Pre-aggregates <c>sale_items</c> and <c>payments</c> independently per <c>sale_id</c> before
/// joining to <c>sales</c>, guaranteeing zero header-total multiplication even when a sale spans
/// multiple FEFO batches and split payment records.
/// Completed-sales revenue sums <c>sales.total_amount</c> (incorporating both item-level and
/// invoice-level discounts), historical COGS sums <c>sale_items.quantity * sale_items.unit_purchase_price</c>,
/// and Gross Profit equals <c>Completed-Sales Revenue - Historical COGS</c>.
/// </summary>
public sealed class SalesReportRepository : ISalesReportRepository
{
    private readonly DatabaseConnection _databaseConnection;

    public SalesReportRepository(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<SalesFinancialSummary> GetFinancialSummaryAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        SalesReportFilter eff = filter ?? new SalesReportFilter();

        const string sql = """
            SELECT
                COUNT(s.sale_id) AS completed_sale_count,
                COALESCE(SUM(si_agg.total_units), 0) AS total_units_sold,
                ROUND(COALESCE(SUM(si_agg.gross_sales_lkr), 0.00), 2) AS gross_sales_lkr,
                ROUND(COALESCE(SUM(si_agg.item_discounts_lkr), 0.00), 2) AS total_item_discounts_lkr,
                ROUND(COALESCE(SUM(s.discount_amount), 0.00), 2) AS total_invoice_discounts_lkr,
                ROUND(COALESCE(SUM(s.total_amount), 0.00), 2) AS net_revenue_lkr,
                ROUND(COALESCE(SUM(si_agg.historical_cogs_lkr), 0.00), 2) AS historical_cogs_lkr
            FROM sales s
            LEFT JOIN (
                SELECT
                    si.sale_id,
                    COALESCE(SUM(si.quantity), 0) AS total_units,
                    ROUND(COALESCE(SUM(si.quantity * si.unit_selling_price), 0.00), 2) AS gross_sales_lkr,
                    ROUND(COALESCE(SUM(si.discount_amount), 0.00), 2) AS item_discounts_lkr,
                    ROUND(COALESCE(SUM(si.quantity * si.unit_purchase_price), 0.00), 2) AS historical_cogs_lkr
                FROM sale_items si
                GROUP BY si.sale_id
            ) si_agg ON si_agg.sale_id = s.sale_id
            WHERE s.status = 'COMPLETED'
              AND (@startDateTime IS NULL OR s.sale_date >= @startDateTime)
              AND (@endDateExclusive IS NULL OR s.sale_date < @endDateExclusive)
              AND (@cashierUserId IS NULL OR s.cashier_user_id = @cashierUserId)
              AND (@paymentMethod IS NULL OR EXISTS (
                    SELECT 1 FROM payments p_f
                    WHERE p_f.sale_id = s.sale_id
                      AND p_f.payment_status = 'PAID'
                      AND p_f.payment_method = @paymentMethod
                  ));
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddFilterParameters(command, eff);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new SalesFinancialSummary(0, 0, 0m, 0m, 0m, 0m, 0m, 0m);
        }

        decimal netRevenue = reader.GetDecimal("net_revenue_lkr");
        decimal historicalCogs = reader.GetDecimal("historical_cogs_lkr");
        decimal grossProfit = decimal.Round(netRevenue - historicalCogs, 2, MidpointRounding.AwayFromZero);

        return new SalesFinancialSummary(
            CompletedSaleCount: reader.GetInt32("completed_sale_count"),
            TotalUnitsSold: reader.GetInt32("total_units_sold"),
            GrossSalesLkr: reader.GetDecimal("gross_sales_lkr"),
            TotalItemDiscountsLkr: reader.GetDecimal("total_item_discounts_lkr"),
            TotalInvoiceDiscountsLkr: reader.GetDecimal("total_invoice_discounts_lkr"),
            NetRevenueLkr: netRevenue,
            HistoricalCogsLkr: historicalCogs,
            GrossProfitLkr: grossProfit);
    }

    public async Task<IReadOnlyList<SalesPeriodReportItem>> GetPeriodBreakdownAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        SalesReportFilter eff = filter ?? new SalesReportFilter();

        // Deterministic ONLY_FULL_GROUP_BY-compliant bucket keys:
        // Daily:   DATE(s.sale_date)                                       -> yyyy-MM-dd
        // Weekly:  DATE_SUB(DATE(s.sale_date), INTERVAL WEEKDAY(s.sale_date) DAY) -> Monday of week
        // Monthly: DATE_FORMAT(s.sale_date, '%Y-%m')                       -> yyyy-MM
        string periodKeyExpr = eff.Granularity switch
        {
            SalesReportGranularity.Weekly => "DATE_FORMAT(DATE_SUB(DATE(s.sale_date), INTERVAL WEEKDAY(s.sale_date) DAY), '%Y-%m-%d')",
            SalesReportGranularity.Monthly => "DATE_FORMAT(s.sale_date, '%Y-%m')",
            _ => "DATE_FORMAT(DATE(s.sale_date), '%Y-%m-%d')"
        };

        string sql = $"""
            SELECT
                {periodKeyExpr} AS period_key,
                COUNT(s.sale_id) AS completed_sale_count,
                COALESCE(SUM(si_agg.total_units), 0) AS total_units_sold,
                ROUND(COALESCE(SUM(si_agg.gross_sales_lkr), 0.00), 2) AS gross_sales_lkr,
                ROUND(COALESCE(SUM(si_agg.item_discounts_lkr), 0.00), 2) AS item_discounts_lkr,
                ROUND(COALESCE(SUM(s.discount_amount), 0.00), 2) AS invoice_discounts_lkr,
                ROUND(COALESCE(SUM(s.total_amount), 0.00), 2) AS net_revenue_lkr,
                ROUND(COALESCE(SUM(si_agg.historical_cogs_lkr), 0.00), 2) AS historical_cogs_lkr
            FROM sales s
            LEFT JOIN (
                SELECT
                    si.sale_id,
                    COALESCE(SUM(si.quantity), 0) AS total_units,
                    ROUND(COALESCE(SUM(si.quantity * si.unit_selling_price), 0.00), 2) AS gross_sales_lkr,
                    ROUND(COALESCE(SUM(si.discount_amount), 0.00), 2) AS item_discounts_lkr,
                    ROUND(COALESCE(SUM(si.quantity * si.unit_purchase_price), 0.00), 2) AS historical_cogs_lkr
                FROM sale_items si
                GROUP BY si.sale_id
            ) si_agg ON si_agg.sale_id = s.sale_id
            WHERE s.status = 'COMPLETED'
              AND (@startDateTime IS NULL OR s.sale_date >= @startDateTime)
              AND (@endDateExclusive IS NULL OR s.sale_date < @endDateExclusive)
              AND (@cashierUserId IS NULL OR s.cashier_user_id = @cashierUserId)
              AND (@paymentMethod IS NULL OR EXISTS (
                    SELECT 1 FROM payments p_f
                    WHERE p_f.sale_id = s.sale_id
                      AND p_f.payment_status = 'PAID'
                      AND p_f.payment_method = @paymentMethod
                  ))
            GROUP BY period_key
            ORDER BY period_key DESC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddFilterParameters(command, eff);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<SalesPeriodReportItem> rows = new();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            string key = reader.GetString("period_key");
            (string label, DateOnly start, DateOnly end) = ParsePeriodBounds(key, eff.Granularity);

            decimal itemDiscounts = reader.GetDecimal("item_discounts_lkr");
            decimal invoiceDiscounts = reader.GetDecimal("invoice_discounts_lkr");
            decimal totalDiscounts = decimal.Round(itemDiscounts + invoiceDiscounts, 2, MidpointRounding.AwayFromZero);
            decimal netRevenue = reader.GetDecimal("net_revenue_lkr");
            decimal historicalCogs = reader.GetDecimal("historical_cogs_lkr");
            decimal grossProfit = decimal.Round(netRevenue - historicalCogs, 2, MidpointRounding.AwayFromZero);

            rows.Add(new SalesPeriodReportItem(
                PeriodLabel: label,
                PeriodStart: start,
                PeriodEnd: end,
                CompletedSaleCount: reader.GetInt32("completed_sale_count"),
                TotalUnitsSold: reader.GetInt32("total_units_sold"),
                GrossSalesLkr: reader.GetDecimal("gross_sales_lkr"),
                TotalDiscountsLkr: totalDiscounts,
                NetRevenueLkr: netRevenue,
                HistoricalCogsLkr: historicalCogs,
                GrossProfitLkr: grossProfit,
                ItemDiscountsLkr: itemDiscounts,
                InvoiceDiscountsLkr: invoiceDiscounts));
        }

        return rows;
    }

    public async Task<IReadOnlyList<MedicineSalesReportItem>> GetMedicineSalesReportAsync(
        SalesReportFilter filter,
        int? topLimit = null,
        CancellationToken cancellationToken = default)
    {
        SalesReportFilter eff = filter ?? new SalesReportFilter();

        string limitClause = topLimit.HasValue && topLimit.Value > 0
            ? "LIMIT @topLimit"
            : string.Empty;

        string sql = $"""
            SELECT
                m.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.dosage_strength,
                m.unit_of_measure,
                m.is_active,
                COUNT(DISTINCT si.sale_id) AS sale_count,
                COALESCE(SUM(si.quantity), 0) AS total_units_sold,
                ROUND(COALESCE(SUM(si.quantity * si.unit_selling_price), 0.00), 2) AS gross_sales_lkr,
                ROUND(COALESCE(SUM(si.discount_amount), 0.00), 2) AS line_discounts_lkr,
                ROUND(COALESCE(SUM(si.line_total), 0.00), 2) AS net_line_sales_lkr,
                ROUND(COALESCE(SUM(si.quantity * si.unit_purchase_price), 0.00), 2) AS historical_cogs_lkr
            FROM sale_items si
            INNER JOIN sales s ON s.sale_id = si.sale_id
            INNER JOIN medicine_batches b ON b.batch_id = si.batch_id
            INNER JOIN medicines m ON m.medicine_id = b.medicine_id
            WHERE s.status = 'COMPLETED'
              AND (@startDateTime IS NULL OR s.sale_date >= @startDateTime)
              AND (@endDateExclusive IS NULL OR s.sale_date < @endDateExclusive)
              AND (@cashierUserId IS NULL OR s.cashier_user_id = @cashierUserId)
              AND (@medicineId IS NULL OR m.medicine_id = @medicineId)
              AND (@paymentMethod IS NULL OR EXISTS (
                    SELECT 1 FROM payments p_f
                    WHERE p_f.sale_id = s.sale_id
                      AND p_f.payment_status = 'PAID'
                      AND p_f.payment_method = @paymentMethod
                  ))
            GROUP BY
                m.medicine_id,
                m.medicine_code,
                m.generic_name,
                m.brand_name,
                m.dosage_strength,
                m.unit_of_measure,
                m.is_active
            ORDER BY total_units_sold DESC, net_line_sales_lkr DESC, m.medicine_code ASC
            {limitClause};
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddFilterParameters(command, eff);
        if (topLimit.HasValue && topLimit.Value > 0)
        {
            command.Parameters.AddWithValue("@topLimit", topLimit.Value);
        }

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<MedicineSalesReportItem> rows = new();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            decimal netLineSales = reader.GetDecimal("net_line_sales_lkr");
            decimal historicalCogs = reader.GetDecimal("historical_cogs_lkr");
            decimal lineGrossProfit = decimal.Round(netLineSales - historicalCogs, 2, MidpointRounding.AwayFromZero);

            rows.Add(new MedicineSalesReportItem(
                MedicineId: reader.GetUInt32("medicine_id"),
                MedicineCode: reader.GetString("medicine_code"),
                GenericName: reader.GetString("generic_name"),
                BrandName: reader.GetString("brand_name"),
                DosageStrength: reader.GetString("dosage_strength"),
                UnitOfMeasure: reader.GetString("unit_of_measure"),
                IsActive: reader.GetBoolean("is_active"),
                SaleCount: reader.GetInt32("sale_count"),
                TotalUnitsSold: reader.GetInt32("total_units_sold"),
                GrossSalesLkr: reader.GetDecimal("gross_sales_lkr"),
                LineDiscountsLkr: reader.GetDecimal("line_discounts_lkr"),
                NetLineSalesLkr: netLineSales,
                HistoricalCogsLkr: historicalCogs,
                EstimatedLineGrossProfitLkr: lineGrossProfit));
        }

        return rows;
    }

    public async Task<IReadOnlyList<CashierSalesReportItem>> GetCashierSalesReportAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        SalesReportFilter eff = filter ?? new SalesReportFilter();

        const string sql = """
            SELECT
                u.user_id,
                u.username,
                u.full_name,
                u.is_active,
                COUNT(s.sale_id) AS completed_sale_count,
                COALESCE(SUM(si_agg.total_units), 0) AS total_units_sold,
                ROUND(COALESCE(SUM(s.total_amount), 0.00), 2) AS net_revenue_lkr,
                ROUND(COALESCE(SUM(COALESCE(si_agg.item_discounts_lkr, 0.00) + s.discount_amount), 0.00), 2) AS total_discounts_lkr,
                MAX(s.sale_date) AS last_sale_date
            FROM sales s
            INNER JOIN users u ON u.user_id = s.cashier_user_id
            LEFT JOIN (
                SELECT
                    si.sale_id,
                    COALESCE(SUM(si.quantity), 0) AS total_units,
                    ROUND(COALESCE(SUM(si.discount_amount), 0.00), 2) AS item_discounts_lkr
                FROM sale_items si
                GROUP BY si.sale_id
            ) si_agg ON si_agg.sale_id = s.sale_id
            WHERE s.status = 'COMPLETED'
              AND (@startDateTime IS NULL OR s.sale_date >= @startDateTime)
              AND (@endDateExclusive IS NULL OR s.sale_date < @endDateExclusive)
              AND (@cashierUserId IS NULL OR s.cashier_user_id = @cashierUserId)
              AND (@paymentMethod IS NULL OR EXISTS (
                    SELECT 1 FROM payments p_f
                    WHERE p_f.sale_id = s.sale_id
                      AND p_f.payment_status = 'PAID'
                      AND p_f.payment_method = @paymentMethod
                  ))
            GROUP BY u.user_id, u.username, u.full_name, u.is_active
            ORDER BY net_revenue_lkr DESC, completed_sale_count DESC, u.full_name ASC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddFilterParameters(command, eff);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        int lastSaleOrd = reader.GetOrdinal("last_sale_date");
        List<CashierSalesReportItem> rows = new();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new CashierSalesReportItem(
                CashierUserId: reader.GetUInt32("user_id"),
                CashierUsername: reader.GetString("username"),
                CashierFullName: reader.GetString("full_name"),
                IsActive: reader.GetBoolean("is_active"),
                CompletedSaleCount: reader.GetInt32("completed_sale_count"),
                TotalUnitsSold: reader.GetInt32("total_units_sold"),
                NetRevenueLkr: reader.GetDecimal("net_revenue_lkr"),
                TotalDiscountsLkr: reader.GetDecimal("total_discounts_lkr"),
                LastSaleDate: reader.IsDBNull(lastSaleOrd) ? null : reader.GetDateTime(lastSaleOrd)));
        }

        return rows;
    }

    public async Task<IReadOnlyList<PaymentMethodSummaryItem>> GetPaymentMethodSummaryAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        SalesReportFilter eff = filter ?? new SalesReportFilter();

        // Aggregates payments directly (never joined to sale_items) so split payments and
        // multi-item invoices never multiply payment amounts.
        // Net collected uses amount_due (NEVER counting change_amount as revenue).
        // Paid vs Refunded records are distinguished explicitly via payment_status & sale status.
        const string sql = """
            SELECT
                p.payment_method,
                COALESCE(SUM(CASE WHEN s.status = 'COMPLETED' AND p.payment_status = 'PAID' THEN 1 ELSE 0 END), 0) AS paid_count,
                ROUND(COALESCE(SUM(CASE WHEN s.status = 'COMPLETED' AND p.payment_status = 'PAID' THEN p.amount_due ELSE 0.00 END), 0.00), 2) AS net_collected_lkr,
                ROUND(COALESCE(SUM(CASE WHEN s.status = 'COMPLETED' AND p.payment_status = 'PAID' THEN p.amount_paid ELSE 0.00 END), 0.00), 2) AS total_tendered_lkr,
                ROUND(COALESCE(SUM(CASE WHEN s.status = 'COMPLETED' AND p.payment_status = 'PAID' THEN p.change_amount ELSE 0.00 END), 0.00), 2) AS total_change_given_lkr,
                COALESCE(SUM(CASE WHEN p.payment_status = 'REFUNDED' THEN 1 ELSE 0 END), 0) AS refunded_count,
                ROUND(COALESCE(SUM(CASE WHEN p.payment_status = 'REFUNDED' THEN p.amount_due ELSE 0.00 END), 0.00), 2) AS refunded_amount_lkr
            FROM payments p
            INNER JOIN sales s ON s.sale_id = p.sale_id
            WHERE (@startDateTime IS NULL OR s.sale_date >= @startDateTime)
              AND (@endDateExclusive IS NULL OR s.sale_date < @endDateExclusive)
              AND (@cashierUserId IS NULL OR s.cashier_user_id = @cashierUserId)
              AND (@paymentMethod IS NULL OR p.payment_method = @paymentMethod)
            GROUP BY p.payment_method
            ORDER BY net_collected_lkr DESC, refunded_amount_lkr DESC, p.payment_method ASC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddFilterParameters(command, eff);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        List<PaymentMethodSummaryItem> rows = new();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new PaymentMethodSummaryItem(
                PaymentMethod: SalesEnumMapper.ParsePaymentMethod(reader.GetString("payment_method")),
                PaymentCount: reader.GetInt32("paid_count"),
                NetCollectedLkr: reader.GetDecimal("net_collected_lkr"),
                TotalTenderedLkr: reader.GetDecimal("total_tendered_lkr"),
                TotalChangeGivenLkr: reader.GetDecimal("total_change_given_lkr"),
                RefundedPaymentCount: reader.GetInt32("refunded_count"),
                RefundedAmountLkr: reader.GetDecimal("refunded_amount_lkr")));
        }

        return rows;
    }

    public async Task<VoidedTransactionsReportDto> GetVoidedTransactionsReportAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        SalesReportFilter eff = filter ?? new SalesReportFilter();

        const string sql = """
            SELECT
                s.sale_id,
                s.invoice_number,
                s.sale_date,
                s.updated_at,
                COALESCE(c.full_name, 'Walk-In Customer') AS customer_display_name,
                CASE WHEN u.full_name IS NOT NULL AND TRIM(u.full_name) <> '' THEN u.full_name ELSE u.username END AS cashier_display_name,
                COALESCE(si_agg.total_units, 0) AS total_units,
                s.subtotal_amount,
                s.discount_amount,
                s.total_amount,
                COALESCE(pay_agg.refunded_count, 0) AS refunded_payment_count,
                ROUND(COALESCE(pay_agg.refunded_amount_lkr, 0.00), 2) AS refunded_amount_lkr,
                s.notes
            FROM sales s
            INNER JOIN users u ON u.user_id = s.cashier_user_id
            LEFT JOIN customers c ON c.customer_id = s.customer_id
            LEFT JOIN (
                SELECT sale_id, COALESCE(SUM(quantity), 0) AS total_units
                FROM sale_items
                GROUP BY sale_id
            ) si_agg ON si_agg.sale_id = s.sale_id
            LEFT JOIN (
                SELECT
                    sale_id,
                    SUM(CASE WHEN payment_status = 'REFUNDED' THEN 1 ELSE 0 END) AS refunded_count,
                    ROUND(SUM(CASE WHEN payment_status = 'REFUNDED' THEN amount_due ELSE 0.00 END), 2) AS refunded_amount_lkr
                FROM payments
                GROUP BY sale_id
            ) pay_agg ON pay_agg.sale_id = s.sale_id
            WHERE s.status = 'VOIDED'
              AND (@startDateTime IS NULL OR s.sale_date >= @startDateTime)
              AND (@endDateExclusive IS NULL OR s.sale_date < @endDateExclusive)
              AND (@cashierUserId IS NULL OR s.cashier_user_id = @cashierUserId)
              AND (@paymentMethod IS NULL OR EXISTS (
                    SELECT 1 FROM payments p_f
                    WHERE p_f.sale_id = s.sale_id
                      AND p_f.payment_method = @paymentMethod
                  ))
            ORDER BY s.sale_date DESC, s.sale_id DESC;
            """;

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using MySqlCommand command = new(sql, connection);
        AddFilterParameters(command, eff);

        await using MySqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        int notesOrd = reader.GetOrdinal("notes");
        List<VoidedSaleReportItem> items = new();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new VoidedSaleReportItem(
                SaleId: reader.GetUInt32("sale_id"),
                InvoiceNumber: reader.GetString("invoice_number"),
                SaleDate: reader.GetDateTime("sale_date"),
                VoidedUpdatedAt: reader.GetDateTime("updated_at"),
                CustomerDisplayName: reader.GetString("customer_display_name"),
                CashierDisplayName: reader.GetString("cashier_display_name"),
                TotalUnits: reader.GetInt32("total_units"),
                SubtotalAmountLkr: reader.GetDecimal("subtotal_amount"),
                DiscountAmountLkr: reader.GetDecimal("discount_amount"),
                VoidedTotalAmountLkr: reader.GetDecimal("total_amount"),
                RefundedPaymentCount: reader.GetInt32("refunded_payment_count"),
                RefundedAmountLkr: reader.GetDecimal("refunded_amount_lkr"),
                Notes: reader.IsDBNull(notesOrd) ? null : reader.GetString(notesOrd)));
        }

        VoidedTransactionsSummaryDto summary = new(
            VoidedSaleCount: items.Count,
            TotalVoidedUnits: items.Sum(i => i.TotalUnits),
            TotalVoidedSubtotalLkr: decimal.Round(items.Sum(i => i.SubtotalAmountLkr), 2, MidpointRounding.AwayFromZero),
            TotalVoidedDiscountsLkr: decimal.Round(items.Sum(i => i.DiscountAmountLkr), 2, MidpointRounding.AwayFromZero),
            TotalVoidedAmountLkr: decimal.Round(items.Sum(i => i.VoidedTotalAmountLkr), 2, MidpointRounding.AwayFromZero),
            RefundedPaymentCount: items.Sum(i => i.RefundedPaymentCount),
            TotalRefundedAmountLkr: decimal.Round(items.Sum(i => i.RefundedAmountLkr), 2, MidpointRounding.AwayFromZero));

        return new VoidedTransactionsReportDto(summary, items);
    }

    public async Task<SalesDashboardSummary> GetAdminDashboardSummaryAsync(
        DateOnly today,
        CancellationToken cancellationToken = default)
    {
        DateOnly monthStart = new(today.Year, today.Month, 1);
        DateOnly trendStart = today.AddDays(-6);

        SalesFinancialSummary todaySummary = await GetFinancialSummaryAsync(
            new SalesReportFilter(StartDate: today, EndDate: today),
            cancellationToken).ConfigureAwait(false);

        SalesFinancialSummary monthSummary = await GetFinancialSummaryAsync(
            new SalesReportFilter(StartDate: monthStart, EndDate: today),
            cancellationToken).ConfigureAwait(false);

        IReadOnlyList<SalesPeriodReportItem> recentDailyTrend = await GetPeriodBreakdownAsync(
            new SalesReportFilter(StartDate: trendStart, EndDate: today, Granularity: SalesReportGranularity.Daily),
            cancellationToken).ConfigureAwait(false);

        SaleRepository saleRepo = new(_databaseConnection);
        IReadOnlyList<SaleListItem> allRecent = await saleRepo.SearchSalesAsync(
            new SaleSearchCriteria(Status: SaleStatus.Completed),
            cancellationToken).ConfigureAwait(false);

        return new SalesDashboardSummary(
            TodayCompletedSaleCount: todaySummary.CompletedSaleCount,
            TodayNetRevenueLkr: todaySummary.NetRevenueLkr,
            TodayGrossProfitLkr: todaySummary.GrossProfitLkr,
            MonthCompletedSaleCount: monthSummary.CompletedSaleCount,
            MonthNetRevenueLkr: monthSummary.NetRevenueLkr,
            MonthGrossProfitLkr: monthSummary.GrossProfitLkr,
            RecentCompletedSales: allRecent.Take(8).ToArray(),
            RecentDailyTrend: recentDailyTrend);
    }

    public async Task<CashierShiftSummaryDto> GetCashierShiftSummaryAsync(
        uint cashierUserId,
        string cashierDisplayName,
        DateOnly shiftDate,
        CancellationToken cancellationToken = default)
    {
        SalesReportFilter ownFilter = new(
            StartDate: shiftDate,
            EndDate: shiftDate,
            CashierUserId: cashierUserId);

        SalesFinancialSummary ownSummary = await GetFinancialSummaryAsync(ownFilter, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<PaymentMethodSummaryItem> ownPayments = await GetPaymentMethodSummaryAsync(ownFilter, cancellationToken).ConfigureAwait(false);

        SaleRepository saleRepo = new(_databaseConnection);
        IReadOnlyList<SaleListItem> ownRecent = await saleRepo.SearchSalesAsync(
            new SaleSearchCriteria(
                CashierUserId: cashierUserId,
                Status: SaleStatus.Completed,
                FromDate: shiftDate.ToDateTime(TimeOnly.MinValue),
                ToDate: shiftDate.ToDateTime(TimeOnly.MinValue)),
            cancellationToken).ConfigureAwait(false);

        return new CashierShiftSummaryDto(
            CashierUserId: cashierUserId,
            CashierDisplayName: cashierDisplayName,
            ShiftDate: shiftDate,
            OwnCompletedSaleCount: ownSummary.CompletedSaleCount,
            OwnTotalUnitsSold: ownSummary.TotalUnitsSold,
            OwnNetSalesCollectedLkr: ownSummary.NetRevenueLkr,
            OwnPaymentBreakdown: ownPayments,
            OwnRecentSales: ownRecent.Take(10).ToArray());
    }

    private static void AddFilterParameters(MySqlCommand command, SalesReportFilter filter)
    {
        DateTime? startDt = filter.StartDate?.ToDateTime(TimeOnly.MinValue);
        DateTime? endDtExclusive = filter.EndDate?.AddDays(1).ToDateTime(TimeOnly.MinValue);

        command.Parameters.AddWithValue("@startDateTime", startDt.HasValue ? startDt.Value : DBNull.Value);
        command.Parameters.AddWithValue("@endDateExclusive", endDtExclusive.HasValue ? endDtExclusive.Value : DBNull.Value);
        command.Parameters.AddWithValue("@cashierUserId", filter.CashierUserId.HasValue ? filter.CashierUserId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@medicineId", filter.MedicineId.HasValue ? filter.MedicineId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@paymentMethod", filter.PaymentMethod.HasValue ? filter.PaymentMethod.Value.ToDbValue() : DBNull.Value);
    }

    private static (string Label, DateOnly Start, DateOnly End) ParsePeriodBounds(string key, SalesReportGranularity granularity)
    {
        if (granularity == SalesReportGranularity.Monthly)
        {
            if (DateOnly.TryParseExact(key + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly monthStart))
            {
                DateOnly monthEnd = new(monthStart.Year, monthStart.Month, DateTime.DaysInMonth(monthStart.Year, monthStart.Month));
                return (key, monthStart, monthEnd);
            }
        }
        else if (granularity == SalesReportGranularity.Weekly)
        {
            if (DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly monday))
            {
                DateOnly sunday = monday.AddDays(6);
                return ($"Week of {monday:yyyy-MM-dd}", monday, sunday);
            }
        }
        else if (DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day))
        {
            return (key, day, day);
        }

        DateOnly fallback = DateOnly.FromDateTime(DateTime.Today);
        return (key, fallback, fallback);
    }
}
