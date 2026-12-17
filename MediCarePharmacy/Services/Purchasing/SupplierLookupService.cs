using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Purchasing.Contracts;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Shared read-only supplier lookup service backed by <see cref="ISupplierRepository"/>.
/// Enforces Purchasing (<see cref="Permission.ManageSuppliers"/>, <see cref="Permission.ManagePurchases"/>)
/// or Inventory (<see cref="Permission.ViewInventory"/>, <see cref="Permission.ManageInventory"/>)
/// authorization with live account revalidation.
/// </summary>
public sealed class SupplierLookupService : ISupplierLookupService
{
    private static readonly Permission[] AllowedLookupPermissions =
    [
        Permission.ManageSuppliers,
        Permission.ManagePurchases,
        Permission.ViewInventory,
        Permission.ManageInventory
    ];

    private readonly ISupplierRepository _supplierRepository;
    private readonly IAuthorizationService _authorizationService;

    public SupplierLookupService(
        ISupplierRepository supplierRepository,
        IAuthorizationService? authorizationService = null)
    {
        _supplierRepository = supplierRepository ?? throw new ArgumentNullException(nameof(supplierRepository));
        _authorizationService = authorizationService ?? AuthorizationService.Shared;
    }

    public async Task<IReadOnlyList<SupplierLookupItem>> SearchActiveSuppliersAsync(
        string? searchTerm = null,
        CancellationToken cancellationToken = default)
    {
        await RequireLookupAuthorizationAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await _supplierRepository
                .GetActiveLookupItemsAsync(searchTerm, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier lookup");
        }
    }

    public async Task<SupplierLookupItem?> GetActiveSupplierByIdAsync(
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        await RequireLookupAuthorizationAsync(cancellationToken).ConfigureAwait(false);

        if (supplierId == 0)
        {
            return null;
        }

        try
        {
            Supplier? supplier = await _supplierRepository
                .GetByIdAsync(supplierId, cancellationToken)
                .ConfigureAwait(false);
            if (supplier is null || !supplier.IsActive)
            {
                return null;
            }

            return new SupplierLookupItem(
                SupplierId: supplier.SupplierId,
                SupplierCode: supplier.SupplierCode,
                SupplierName: supplier.SupplierName);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier lookup");
        }
    }

    public async Task<IReadOnlyList<SupplierLookupItem>> GetActiveSuppliersAsync(
        CancellationToken cancellationToken = default)
    {
        await RequireLookupAuthorizationAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await _supplierRepository
                .GetActiveLookupItemsAsync(searchTerm: null, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier lookup");
        }
    }

    public async Task<SupplierLookupItem?> GetSupplierReferenceByIdAsync(
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        await RequireLookupAuthorizationAsync(cancellationToken).ConfigureAwait(false);

        if (supplierId == 0)
        {
            return null;
        }

        try
        {
            return await _supplierRepository
                .GetLookupByIdAsync(supplierId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier lookup");
        }
    }

    private Task RequireLookupAuthorizationAsync(CancellationToken cancellationToken)
    {
        foreach (Permission permission in AllowedLookupPermissions)
        {
            if (_authorizationService.HasPermission(permission))
            {
                return _authorizationService.RequirePermissionAsync(permission, cancellationToken);
            }
        }

        return _authorizationService.RequirePermissionAsync(Permission.ManageSuppliers, cancellationToken);
    }
}
