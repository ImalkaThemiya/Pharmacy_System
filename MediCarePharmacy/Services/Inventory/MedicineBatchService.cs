using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Business-logic service for Medicine Batch Management and FEFO sellable stock queries.
/// Enforces fail-closed RBAC, protects acquisition cost / stock quantities / transaction-linked dates,
/// and strictly excludes expired, inactive, and zero-quantity batches from sellable FEFO results.
/// </summary>
public sealed class MedicineBatchService : IMedicineBatchService
{
    public const decimal MaxSellingPriceLkr = 99_999_999.99m;

    private readonly IMedicineBatchRepository _batchRepository;
    private readonly IInventoryAuthorizationProvider _authorizationProvider;

    public MedicineBatchService(
        IMedicineBatchRepository batchRepository,
        IInventoryAuthorizationProvider? authorizationProvider = null)
    {
        _batchRepository = batchRepository ?? throw new ArgumentNullException(nameof(batchRepository));
        _authorizationProvider = authorizationProvider ?? new DefaultDenyInventoryAuthorizationProvider();
    }

    public async Task<IReadOnlyList<BatchInventoryItem>> SearchBatchesAsync(
        string? searchTerm = null,
        uint? medicineId = null,
        uint? supplierId = null,
        BatchStatusFilter statusFilter = BatchStatusFilter.All,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _batchRepository
                .SearchBatchesAsync(searchTerm, medicineId, supplierId, statusFilter, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine batches");
        }
    }

    public async Task<BatchDetailItem?> GetBatchDetailAsync(uint batchId, CancellationToken cancellationToken = default)
    {
        if (batchId == 0)
        {
            return null;
        }

        try
        {
            return await _batchRepository
                .GetBatchDetailByIdAsync(batchId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine batch");
        }
    }

    public async Task<BatchSummaryMetrics> GetSummaryMetricsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _batchRepository
                .GetSummaryMetricsAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "batch summary");
        }
    }

    public async Task<IReadOnlyList<SupplierReferenceItem>> GetActiveSupplierReferencesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _batchRepository
                .GetActiveSupplierReferencesAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "suppliers");
        }
    }

    public async Task<int> GetSellableStockAsync(uint medicineId, CancellationToken cancellationToken = default)
    {
        if (medicineId == 0)
        {
            return 0;
        }

        try
        {
            return await _batchRepository
                .GetSellableQuantityAsync(medicineId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "sellable stock");
        }
    }

    public async Task<IReadOnlyList<BatchInventoryItem>> GetSellableBatchesFefoAsync(
        uint medicineId,
        CancellationToken cancellationToken = default)
    {
        if (medicineId == 0)
        {
            return Array.Empty<BatchInventoryItem>();
        }

        try
        {
            IReadOnlyList<BatchInventoryItem> batches = await _batchRepository
                .GetSellableBatchesFefoAsync(medicineId, cancellationToken)
                .ConfigureAwait(false);

            // Defensive double-guard ensuring expired, inactive, or zero-stock rows are never returned as sellable.
            return batches.Where(b => b.IsSellable).ToList();
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "FEFO sellable batches");
        }
    }

    public async Task<IReadOnlyList<FefoBatchAllocation>> PlanFefoAllocationAsync(
        uint medicineId,
        int requestedQuantity,
        CancellationToken cancellationToken = default)
    {
        if (medicineId == 0)
        {
            throw new InvalidOperationException("A valid Medicine ID is required for FEFO allocation.");
        }

        if (requestedQuantity <= 0)
        {
            throw new InvalidOperationException("Requested quantity must be greater than zero.");
        }

        IReadOnlyList<BatchInventoryItem> eligibleBatches = await GetSellableBatchesFefoAsync(medicineId, cancellationToken)
            .ConfigureAwait(false);

        int remaining = requestedQuantity;
        List<FefoBatchAllocation> allocations = new();

        foreach (BatchInventoryItem batch in eligibleBatches)
        {
            if (remaining <= 0)
            {
                break;
            }

            int take = Math.Min(batch.AvailableQuantity, remaining);
            allocations.Add(new FefoBatchAllocation(
                BatchId: batch.BatchId,
                MedicineId: batch.MedicineId,
                BatchNumber: batch.BatchNumber,
                ExpiryDate: batch.ExpiryDate,
                AllocatedQuantity: take,
                AvailableBeforeAllocation: batch.AvailableQuantity,
                UnitPurchasePrice: batch.PurchasePrice,
                UnitSellingPrice: batch.SellingPrice));

            remaining -= take;
        }

        if (remaining > 0)
        {
            int availableTotal = requestedQuantity - remaining;
            throw new InvalidOperationException(
                $"Insufficient sellable (non-expired) stock. Requested {requestedQuantity}, available {availableTotal}.");
        }

        return allocations;
    }

    public async Task UpdateBatchAsync(BatchEditRequest request, CancellationToken cancellationToken = default)
    {
        EnsureAuthorized();
        ArgumentNullException.ThrowIfNull(request);

        if (request.BatchId == 0)
        {
            throw new InvalidOperationException("A valid Batch ID is required.");
        }

        decimal roundedSellingPrice = decimal.Round(request.SellingPriceLkr, 2, MidpointRounding.AwayFromZero);
        if (roundedSellingPrice < 0.00m || roundedSellingPrice > MaxSellingPriceLkr)
        {
            throw new InvalidOperationException($"Selling Price must be between LKR 0.00 and LKR {MaxSellingPriceLkr:N2}.");
        }

        try
        {
            BatchDetailItem? detail = await _batchRepository
                .GetBatchDetailByIdAsync(request.BatchId, cancellationToken)
                .ConfigureAwait(false);

            if (detail is null)
            {
                throw new InvalidOperationException($"Medicine batch (ID {request.BatchId}) was not found.");
            }

            bool applyDateChanges = request.UpdateDates;
            if (applyDateChanges)
            {
                if (!detail.CanEditDates)
                {
                    throw new InvalidOperationException(
                        "Manufacture and expiry dates cannot be edited for batches linked to purchase records or historical sales.");
                }

                if (request.ManufactureDate.HasValue && request.ExpiryDate <= request.ManufactureDate.Value)
                {
                    throw new InvalidOperationException("Expiry Date must be strictly later than Manufacture Date.");
                }
            }

            await _batchRepository.UpdatePermissibleFieldsAsync(
                batchId: request.BatchId,
                sellingPriceLkr: roundedSellingPrice,
                isActive: request.IsActive,
                manufactureDate: applyDateChanges ? request.ManufactureDate : detail.Batch.ManufactureDate,
                expiryDate: applyDateChanges ? request.ExpiryDate : detail.Batch.ExpiryDate,
                updateDates: applyDateChanges,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "medicine batch");
        }
    }

    private void EnsureAuthorized()
    {
        if (!_authorizationProvider.CanManageMedicines)
        {
            throw new UnauthorizedAccessException(_authorizationProvider.AccessDeniedMessage);
        }
    }
}
