using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Business-service contract for Member 04 Sales, Payment, and Gross Profit Reports.
/// Clearly separates Administrator-only store-wide financial &amp; gross profit reports
/// (<see cref="MediCarePharmacy.Models.Permission.ViewFinancialReports"/>) from
/// Cashier-scoped own-shift operational summaries (<see cref="MediCarePharmacy.Models.Permission.ProcessSales"/>).
/// </summary>
public interface ISalesReportService
{
    /// <summary>Store-wide revenue, historical COGS, and Gross Profit summary (Administrator only).</summary>
    Task<SalesFinancialSummary> GetFinancialSummaryAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>Daily, weekly, or monthly store-wide sales &amp; gross profit breakdown (Administrator only).</summary>
    Task<IReadOnlyList<SalesPeriodReportItem>> GetPeriodBreakdownAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>Medicine-wise sales volume, net line revenue, COGS &amp; line gross profit (Administrator only).</summary>
    Task<IReadOnlyList<MedicineSalesReportItem>> GetMedicineSalesReportAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>Top best-selling medicines ordered by units sold and net line revenue (Administrator only).</summary>
    Task<IReadOnlyList<MedicineSalesReportItem>> GetBestSellingMedicinesAsync(
        SalesReportFilter filter,
        int topLimit = 20,
        CancellationToken cancellationToken = default);

    /// <summary>Cashier-wise sales volume and collected revenue comparison (Administrator only).</summary>
    Task<IReadOnlyList<CashierSalesReportItem>> GetCashierSalesReportAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>Payment method collection breakdown distinguishing paid receipts from refunded payments (Administrator only).</summary>
    Task<IReadOnlyList<PaymentMethodSummaryItem>> GetPaymentMethodSummaryAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>Voided transaction summary and itemized audit listing excluded from completed sales revenue (Administrator only).</summary>
    Task<VoidedTransactionsReportDto> GetVoidedTransactionsReportAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Own-shift sales summary for the currently authenticated cashier/operator
    /// (<see cref="MediCarePharmacy.Models.Permission.ProcessSales"/>). Excludes COGS,
    /// gross profit, and other cashiers' transactions.
    /// </summary>
    Task<CashierShiftSummaryDto> GetOwnShiftSummaryAsync(
        DateOnly? shiftDate = null,
        CancellationToken cancellationToken = default);
}
