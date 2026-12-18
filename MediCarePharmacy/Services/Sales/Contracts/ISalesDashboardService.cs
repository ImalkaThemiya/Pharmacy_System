using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales.Contracts;

/// <summary>
/// Shared dashboard metrics contract owned by Member 04 (Sales &amp; Finance).
/// Explicitly separates Administrator-only store-wide revenue/gross-profit metrics
/// (<see cref="MediCarePharmacy.Models.Permission.ViewFinancialReports"/>) from
/// Cashier-safe own-shift summaries (<see cref="MediCarePharmacy.Models.Permission.ProcessSales"/>).
/// </summary>
public interface ISalesDashboardService
{
    /// <summary>
    /// Returns store-wide today/month revenue, gross profit, recent completed sales, and daily trend.
    /// Enforces <see cref="MediCarePharmacy.Models.Permission.ViewFinancialReports"/> (Administrator only).
    /// </summary>
    Task<SalesDashboardSummary> GetAdminDashboardSummaryAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns own-shift completed sales totals and payment breakdown strictly scoped to the
    /// authenticated user's <c>UserId</c> (no COGS, no gross profit, no other cashiers' data).
    /// Enforces <see cref="MediCarePharmacy.Models.Permission.ProcessSales"/>.
    /// </summary>
    Task<CashierShiftSummaryDto> GetOwnShiftSummaryAsync(
        DateOnly? shiftDate = null,
        CancellationToken cancellationToken = default);
}
