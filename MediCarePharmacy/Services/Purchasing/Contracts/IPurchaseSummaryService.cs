using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing.Contracts;

/// <summary>
/// Shared read-only purchase summary contract owned by Member 03 (Purchasing)
/// for authorized consumption by the shared Dashboard (<c>Permission.ViewPurchaseReports</c>).
/// </summary>
public interface IPurchaseSummaryService
{
    Task<PurchaseDashboardSummary> GetDashboardSummaryAsync(CancellationToken cancellationToken = default);
}
