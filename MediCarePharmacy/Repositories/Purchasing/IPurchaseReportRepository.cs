using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Repositories.Purchasing;

/// <summary>
/// Read-only data-access contract for supplier and purchase expenditure reports
/// and dashboard summaries (LKR).
/// </summary>
public interface IPurchaseReportRepository
{
    Task<PurchaseExpenditureSummary> GetExpenditureSummaryAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchasePeriodReportItem>> GetPeriodBreakdownAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SupplierPurchaseReportItem>> GetSupplierSummaryReportAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MedicinePurchaseReportItem>> GetMedicineSummaryReportAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default);

    Task<PurchaseDashboardSummary> GetDashboardSummaryAsync(
        DateOnly today,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetReportFilterSuppliersAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseMedicineFilterItem>> GetReportFilterMedicinesAsync(
        CancellationToken cancellationToken = default);
}
