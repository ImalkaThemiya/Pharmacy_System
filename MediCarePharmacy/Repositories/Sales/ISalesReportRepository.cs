using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Repositories.Sales;

/// <summary>
/// Read-only reporting and dashboard query contract for Member 04 sales, payment collections,
/// historical COGS, and LKR gross profit. Financial aggregations strictly filter on
/// <c>sales.status = 'COMPLETED'</c> (and <c>payments.payment_status = 'PAID'</c> for payment totals)
/// and pre-aggregate header totals separately from <c>sale_items</c> to avoid double-counting.
/// </summary>
public interface ISalesReportRepository
{
    Task<SalesFinancialSummary> GetFinancialSummaryAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SalesPeriodReportItem>> GetPeriodBreakdownAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MedicineSalesReportItem>> GetMedicineSalesReportAsync(
        SalesReportFilter filter,
        int? topLimit = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CashierSalesReportItem>> GetCashierSalesReportAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PaymentMethodSummaryItem>> GetPaymentMethodSummaryAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<VoidedTransactionsReportDto> GetVoidedTransactionsReportAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<SalesDashboardSummary> GetAdminDashboardSummaryAsync(
        DateOnly today,
        CancellationToken cancellationToken = default);

    Task<CashierShiftSummaryDto> GetCashierShiftSummaryAsync(
        uint cashierUserId,
        string cashierDisplayName,
        DateOnly shiftDate,
        CancellationToken cancellationToken = default);
}
