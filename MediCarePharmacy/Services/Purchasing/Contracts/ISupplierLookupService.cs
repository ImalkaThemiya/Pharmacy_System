using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing.Contracts;

/// <summary>
/// Shared read-only active supplier lookup contract owned by Member 03 (Purchasing)
/// for selection controls and approved future consumption by Member 02 (Inventory).
/// Exposes only minimal supplier reference fields (<see cref="SupplierLookupItem"/>)
/// and never permits unrestricted CRUD or contact-detail harvesting.
/// </summary>
/// <remarks>
/// Authorization: Purchasing consumers enforce <c>Permission.ManageSuppliers</c> or
/// <c>Permission.ManagePurchases</c>; Inventory consumers enforce <c>Permission.ViewInventory</c>
/// or <c>Permission.ManageInventory</c> via <c>IAuthorizationService</c>.
/// Member 02's existing <c>IMedicineBatchRepository.GetActiveSupplierReferencesAsync</c> remains
/// intact until coordinated migration.
/// </remarks>
public interface ISupplierLookupService
{
    Task<IReadOnlyList<SupplierLookupItem>> SearchActiveSuppliersAsync(
        string? searchTerm = null,
        CancellationToken cancellationToken = default);

    Task<SupplierLookupItem?> GetActiveSupplierByIdAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SupplierLookupItem>> GetActiveSuppliersAsync(
        CancellationToken cancellationToken = default);

    Task<SupplierLookupItem?> GetSupplierReferenceByIdAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);
}
