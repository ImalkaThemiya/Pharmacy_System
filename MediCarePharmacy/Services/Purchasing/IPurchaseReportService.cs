using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Business-logic contract for Member 03 Supplier and Purchase Expenditure reports (LKR).
/// Implementations must enforce <c>Permission.ViewPurchaseReports</c> via <c>IAuthorizationService</c>.
/// </summary>
public interface IPurchaseReportService
{
    Task<PurchaseExpenditureSummary> GetExpenditureSummaryAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchasePeriodReportItem>> GetPeriodBreakdownAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SupplierPurchaseReportItem>> GetSupplierPurchaseReportAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MedicinePurchaseReportItem>> GetMedicinePurchaseReportAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetReportFilterSuppliersAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseMedicineFilterItem>> GetReportFilterMedicinesAsync(
        CancellationToken cancellationToken = default);
}
