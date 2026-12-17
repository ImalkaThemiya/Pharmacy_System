using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Business-logic contract for Supplier Management.
/// Implementations must enforce <c>Permission.ManageSuppliers</c> via <c>IAuthorizationService</c>
/// and validate all fields and uniqueness rules in the service layer.
/// </summary>
public interface ISupplierService
{
    Task<IReadOnlyList<SupplierListItem>> SearchAsync(
        SupplierSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<SupplierDetailsDto?> GetDetailsAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);

    Task<uint> CreateAsync(
        SupplierCreateRequest request,
        CancellationToken cancellationToken = default);

    Task UpdateAsync(
        SupplierUpdateRequest request,
        CancellationToken cancellationToken = default);

    Task ActivateAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);

    Task DeactivateAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);

    Task<SupplierPurchaseSummaryDto?> GetPurchaseSummaryAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);

    Task<SupplierSummaryStatisticsDto> GetSummaryStatisticsAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseListItem>> GetPurchaseHistoryAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);
}
