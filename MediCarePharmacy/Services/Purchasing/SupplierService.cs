using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Business-logic service for Supplier Management enforcing <see cref="Permission.ManageSuppliers"/>,
/// live account revalidation, input validation, duplicate code/name checks, optimistic update checks,
/// soft activation/deactivation, and safe exception translation.
/// </summary>
public sealed class SupplierService : ISupplierService
{
    private readonly ISupplierRepository _supplierRepository;
    private readonly IAuthorizationService _authorizationService;
    private readonly IPendingOperationTracker _operationTracker;

    public SupplierService(
        ISupplierRepository supplierRepository,
        IAuthorizationService? authorizationService = null,
        IPendingOperationTracker? operationTracker = null)
    {
        _supplierRepository = supplierRepository ?? throw new ArgumentNullException(nameof(supplierRepository));
        _authorizationService = authorizationService ?? AuthorizationService.Shared;
        _operationTracker = operationTracker ?? PendingOperationTracker.Shared;
    }

    public async Task<IReadOnlyList<SupplierListItem>> SearchAsync(
        SupplierSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManageSuppliers, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _supplierRepository
                .SearchAsync(criteria, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier");
        }
    }

    public async Task<SupplierDetailsDto?> GetDetailsAsync(
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManageSuppliers, cancellationToken)
            .ConfigureAwait(false);

        if (supplierId == 0)
        {
            return null;
        }

        try
        {
            Supplier? supplier = await _supplierRepository
                .GetByIdAsync(supplierId, cancellationToken)
                .ConfigureAwait(false);
            if (supplier is null)
            {
                return null;
            }

            SupplierPurchaseSummaryDto summary = await _supplierRepository
                .GetPurchaseSummaryAsync(supplierId, cancellationToken)
                .ConfigureAwait(false)
                ?? new SupplierPurchaseSummaryDto(
                    SupplierId: supplier.SupplierId,
                    SupplierCode: supplier.SupplierCode,
                    SupplierName: supplier.SupplierName,
                    IsActive: supplier.IsActive,
                    ReceivedPurchaseCount: 0,
                    TotalExpenditureLkr: 0m,
                    LastPurchaseDate: null,
                    TotalPurchaseCount: 0);

            return new SupplierDetailsDto(supplier, summary);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier");
        }
    }

    public async Task<uint> CreateAsync(
        SupplierCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ManageSuppliers, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyDictionary<string, string> fieldErrors = SupplierInputValidator.ValidateAndNormalize(
            request.SupplierCode,
            request.SupplierName,
            request.ContactPerson,
            request.Phone,
            request.Email,
            request.Address,
            out NormalizedSupplierInput normalized);

        if (fieldErrors.Count > 0)
        {
            throw new SupplierValidationException(
                fieldErrors.Values.First(),
                fieldErrors);
        }

        using IDisposable pendingOperation = _operationTracker.BeginOperation("Create Supplier");
        try
        {
            await EnsureUniqueSupplierAsync(
                normalized.SupplierCode,
                normalized.SupplierName,
                excludeSupplierId: null,
                cancellationToken).ConfigureAwait(false);

            Supplier supplier = new()
            {
                SupplierCode = normalized.SupplierCode,
                SupplierName = normalized.SupplierName,
                ContactPerson = normalized.ContactPerson,
                Phone = normalized.Phone,
                Email = normalized.Email,
                Address = normalized.Address,
                IsActive = true
            };

            return await _supplierRepository
                .CreateAsync(supplier, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier");
        }
    }

    public async Task UpdateAsync(
        SupplierUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ManageSuppliers, cancellationToken)
            .ConfigureAwait(false);

        if (request.SupplierId == 0)
        {
            throw new InvalidOperationException("A valid supplier ID is required for updates.");
        }

        IReadOnlyDictionary<string, string> fieldErrors = SupplierInputValidator.ValidateAndNormalize(
            request.SupplierCode,
            request.SupplierName,
            request.ContactPerson,
            request.Phone,
            request.Email,
            request.Address,
            out NormalizedSupplierInput normalized);

        if (fieldErrors.Count > 0)
        {
            throw new SupplierValidationException(
                fieldErrors.Values.First(),
                fieldErrors);
        }

        using IDisposable pendingOperation = _operationTracker.BeginOperation("Update Supplier");
        try
        {
            Supplier? existing = await _supplierRepository
                .GetByIdAsync(request.SupplierId, cancellationToken)
                .ConfigureAwait(false);
            if (existing is null)
            {
                throw new InvalidOperationException(
                    $"Supplier (ID {request.SupplierId}) was not found. It may have been removed.");
            }

            if (request.ExpectedUpdatedAt.HasValue && existing.UpdatedAt != request.ExpectedUpdatedAt.Value)
            {
                throw new InvalidOperationException(
                    "This supplier was modified externally after the edit form was opened. Close and refresh the supplier list before saving.");
            }

            await EnsureUniqueSupplierAsync(
                normalized.SupplierCode,
                normalized.SupplierName,
                excludeSupplierId: request.SupplierId,
                cancellationToken).ConfigureAwait(false);

            Supplier updated = new()
            {
                SupplierId = existing.SupplierId,
                SupplierCode = normalized.SupplierCode,
                SupplierName = normalized.SupplierName,
                ContactPerson = normalized.ContactPerson,
                Phone = normalized.Phone,
                Email = normalized.Email,
                Address = normalized.Address,
                IsActive = existing.IsActive,
                CreatedAt = existing.CreatedAt,
                UpdatedAt = existing.UpdatedAt
            };

            await _supplierRepository
                .UpdateAsync(updated, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier");
        }
    }

    public Task ActivateAsync(
        uint supplierId,
        CancellationToken cancellationToken = default) =>
        SetActiveStatusAsync(supplierId, isActive: true, operationName: "Activate Supplier", cancellationToken);

    public Task DeactivateAsync(
        uint supplierId,
        CancellationToken cancellationToken = default) =>
        SetActiveStatusAsync(supplierId, isActive: false, operationName: "Deactivate Supplier", cancellationToken);

    public async Task<SupplierPurchaseSummaryDto?> GetPurchaseSummaryAsync(
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManageSuppliers, cancellationToken)
            .ConfigureAwait(false);

        if (supplierId == 0)
        {
            return null;
        }

        try
        {
            return await _supplierRepository
                .GetPurchaseSummaryAsync(supplierId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier");
        }
    }

    public async Task<SupplierSummaryStatisticsDto> GetSummaryStatisticsAsync(
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManageSuppliers, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _supplierRepository
                .GetSummaryStatisticsAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier");
        }
    }

    public async Task<IReadOnlyList<PurchaseListItem>> GetPurchaseHistoryAsync(
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManageSuppliers, cancellationToken)
            .ConfigureAwait(false);
        await _authorizationService
            .RequirePermissionAsync(Permission.ManagePurchases, cancellationToken)
            .ConfigureAwait(false);

        if (supplierId == 0)
        {
            return Array.Empty<PurchaseListItem>();
        }

        try
        {
            return await _supplierRepository
                .GetPurchaseHistoryAsync(supplierId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier purchase history");
        }
    }

    private async Task SetActiveStatusAsync(
        uint supplierId,
        bool isActive,
        string operationName,
        CancellationToken cancellationToken)
    {
        await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ManageSuppliers, cancellationToken)
            .ConfigureAwait(false);

        if (supplierId == 0)
        {
            throw new InvalidOperationException("A valid supplier ID is required.");
        }

        using IDisposable pendingOperation = _operationTracker.BeginOperation(operationName);
        try
        {
            Supplier? existing = await _supplierRepository
                .GetByIdAsync(supplierId, cancellationToken)
                .ConfigureAwait(false);
            if (existing is null)
            {
                throw new InvalidOperationException($"Supplier (ID {supplierId}) was not found.");
            }

            if (existing.IsActive == isActive)
            {
                return;
            }

            await _supplierRepository
                .SetActiveStatusAsync(supplierId, isActive, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier");
        }
    }

    private async Task EnsureUniqueSupplierAsync(
        string supplierCode,
        string supplierName,
        uint? excludeSupplierId,
        CancellationToken cancellationToken)
    {
        Dictionary<string, string> duplicateErrors = new(StringComparer.Ordinal);

        if (await _supplierRepository
                .ExistsByCodeAsync(supplierCode, excludeSupplierId, cancellationToken)
                .ConfigureAwait(false))
        {
            duplicateErrors[nameof(Supplier.SupplierCode)] = "A supplier with this code already exists.";
        }

        if (await _supplierRepository
                .ExistsByNameAsync(supplierName, excludeSupplierId, cancellationToken)
                .ConfigureAwait(false))
        {
            duplicateErrors[nameof(Supplier.SupplierName)] = "A supplier with this name already exists.";
        }

        if (duplicateErrors.Count > 0)
        {
            throw new SupplierValidationException(duplicateErrors.Values.First(), duplicateErrors);
        }
    }
}
