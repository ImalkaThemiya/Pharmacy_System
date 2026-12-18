using System.Data;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Shared transactional inventory service implementing <see cref="IInventoryStockService"/>.
/// Keeps <c>medicine_batches.available_quantity</c> (single source of truth) and <c>stock_movements</c>
/// strictly synchronized inside atomic <see cref="MySqlTransaction"/> operations with <c>SELECT ... FOR UPDATE</c>.
/// </summary>
public sealed class InventoryStockService : IInventoryStockService
{
    public const int MaxReasonLength = 255;

    private readonly DatabaseConnection _databaseConnection;
    private readonly IMedicineBatchRepository _batchRepository;
    private readonly IStockMovementRepository _stockMovementRepository;
    private readonly IInventoryAuthorizationProvider _authorizationProvider;

    public InventoryStockService(
        DatabaseConnection databaseConnection,
        IMedicineBatchRepository batchRepository,
        IStockMovementRepository stockMovementRepository,
        IInventoryAuthorizationProvider? authorizationProvider = null)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
        _batchRepository = batchRepository ?? throw new ArgumentNullException(nameof(batchRepository));
        _stockMovementRepository = stockMovementRepository ?? throw new ArgumentNullException(nameof(stockMovementRepository));
        _authorizationProvider = authorizationProvider ?? new DefaultDenyInventoryAuthorizationProvider();
    }

    public async Task<int> GetSellableStockAsync(uint medicineId, CancellationToken cancellationToken = default)
    {
        if (medicineId == 0)
        {
            return 0;
        }

        try
        {
            return await _batchRepository.GetSellableQuantityAsync(medicineId, cancellationToken).ConfigureAwait(false);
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
            throw new InvalidOperationException("A valid Medicine ID is required.");
        }

        if (requestedQuantity <= 0)
        {
            throw new InvalidOperationException("Requested quantity must be greater than zero.");
        }

        IReadOnlyList<BatchInventoryItem> eligible = await GetSellableBatchesFefoAsync(medicineId, cancellationToken)
            .ConfigureAwait(false);

        int remaining = requestedQuantity;
        List<FefoBatchAllocation> allocations = new();

        foreach (BatchInventoryItem batch in eligible)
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
            throw new InvalidOperationException(
                $"Insufficient sellable (non-expired) stock. Requested {requestedQuantity}, available {requestedQuantity - remaining}.");
        }

        return allocations;
    }

    /// <summary>
    /// Member 03 (Purchases) transactional intake hook: creates a new batch and matching <c>PURCHASE_IN</c> movement.
    /// </summary>
    public async Task<uint> ReceivePurchaseBatchAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        BatchIntakeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(request);

        uint operatorUserId = EnsureAuthenticatedStockOperator(requireReceiveStock: true);

        if (request.MedicineId == 0 || request.SupplierId == 0)
        {
            throw new InvalidOperationException("Valid Medicine and Supplier references are required for batch intake.");
        }

        string batchNumber = request.BatchNumber?.Trim() ?? string.Empty;
        if (batchNumber.Length == 0 || batchNumber.Length > 60)
        {
            throw new InvalidOperationException("Batch Number is required and must be 60 characters or fewer.");
        }

        if (request.Quantity <= 0)
        {
            throw new InvalidOperationException("Received quantity must be greater than zero.");
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        if (request.ExpiryDate <= today)
        {
            throw new InvalidOperationException("Cannot receive an already-expired medicine batch.");
        }

        if (request.ManufactureDate.HasValue && request.ExpiryDate <= request.ManufactureDate.Value)
        {
            throw new InvalidOperationException("Expiry Date must be strictly later than Manufacture Date.");
        }

        if (request.PurchasePrice < 0m || request.SellingPrice < 0m)
        {
            throw new InvalidOperationException("Purchase Price and Selling Price cannot be negative.");
        }

        try
        {
            MedicineBatch batch = new()
            {
                MedicineId = request.MedicineId,
                SupplierId = request.SupplierId,
                PurchaseItemId = request.PurchaseItemId,
                BatchNumber = batchNumber,
                ManufactureDate = request.ManufactureDate,
                ExpiryDate = request.ExpiryDate,
                PurchasePrice = decimal.Round(request.PurchasePrice, 2, MidpointRounding.AwayFromZero),
                SellingPrice = decimal.Round(request.SellingPrice, 2, MidpointRounding.AwayFromZero),
                ReceivedQuantity = request.Quantity,
                AvailableQuantity = request.Quantity,
                IsActive = true
            };

            uint batchId = await _batchRepository
                .CreateAsync(connection, transaction, batch, cancellationToken)
                .ConfigureAwait(false);

            StockMovement movement = new()
            {
                BatchId = batchId,
                MovementType = StockMovementType.PurchaseIn,
                QuantityChange = request.Quantity,
                QuantityBefore = 0,
                QuantityAfter = request.Quantity,
                ReferenceType = StockMovementReferenceType.Purchase,
                ReferenceId = request.PurchaseId,
                PerformedByUserId = operatorUserId,
                Reason = string.IsNullOrWhiteSpace(request.Reason) ? "Supplier purchase receipt" : request.Reason.Trim()
            };

            await _stockMovementRepository
                .InsertAsync(connection, transaction, movement, cancellationToken)
                .ConfigureAwait(false);

            return batchId;
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "purchase batch intake");
        }
    }

    /// <summary>
    /// Member 04 (Sales/POS) transactional FEFO stock deduction hook.
    /// Locks eligible batches with <c>SELECT ... FOR UPDATE</c>, deducts FEFO-first, and appends <c>SALE_OUT</c> rows.
    /// </summary>
    public async Task<IReadOnlyList<FefoBatchAllocation>> DeductStockFefoAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint medicineId,
        int requestedQuantity,
        uint saleId,
        uint performedByUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (medicineId == 0 || saleId == 0 || performedByUserId == 0)
        {
            throw new InvalidOperationException("Valid Medicine ID, Sale ID, and Operator User ID are required.");
        }

        if (requestedQuantity <= 0)
        {
            throw new InvalidOperationException("Sale quantity must be greater than zero.");
        }

        try
        {
            IReadOnlyList<MedicineBatch> lockedBatches = await _batchRepository
                .GetSellableBatchesFefoForUpdateAsync(connection, transaction, medicineId, cancellationToken)
                .ConfigureAwait(false);

            int totalAvailable = lockedBatches.Sum(b => b.AvailableQuantity);
            if (totalAvailable < requestedQuantity)
            {
                throw new InvalidOperationException(
                    $"Insufficient sellable (non-expired) stock. Requested {requestedQuantity}, available {totalAvailable}.");
            }

            int remaining = requestedQuantity;
            List<FefoBatchAllocation> allocations = new();

            foreach (MedicineBatch batch in lockedBatches)
            {
                if (remaining <= 0)
                {
                    break;
                }

                int take = Math.Min(batch.AvailableQuantity, remaining);
                int before = batch.AvailableQuantity;
                int after = before - take;

                int updatedRows = await _batchRepository
                    .UpdateAvailableQuantityAsync(connection, transaction, batch.BatchId, after, requireUnexpired: true, cancellationToken)
                    .ConfigureAwait(false);

                if (updatedRows != 1)
                {
                    throw new InvalidOperationException(
                        $"Batch '{batch.BatchNumber}' could not be deducted because stock changed or expired concurrently.");
                }

                StockMovement movement = new()
                {
                    BatchId = batch.BatchId,
                    MovementType = StockMovementType.SaleOut,
                    QuantityChange = -take,
                    QuantityBefore = before,
                    QuantityAfter = after,
                    ReferenceType = StockMovementReferenceType.Sale,
                    ReferenceId = saleId,
                    PerformedByUserId = performedByUserId,
                    Reason = $"POS sale deduction (Sale ID {saleId})"
                };

                await _stockMovementRepository
                    .InsertAsync(connection, transaction, movement, cancellationToken)
                    .ConfigureAwait(false);

                allocations.Add(new FefoBatchAllocation(
                    BatchId: batch.BatchId,
                    MedicineId: batch.MedicineId,
                    BatchNumber: batch.BatchNumber,
                    ExpiryDate: batch.ExpiryDate,
                    AllocatedQuantity: take,
                    AvailableBeforeAllocation: before,
                    UnitPurchasePrice: batch.PurchasePrice,
                    UnitSellingPrice: batch.SellingPrice));

                remaining -= take;
            }

            return allocations;
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "FEFO sale stock deduction");
        }
    }

    /// <summary>
    /// Member 04 (Sales Void / Return) transactional stock restoration hook.
    /// </summary>
    public async Task RestoreStockForVoidedSaleAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint batchId,
        int quantity,
        uint saleId,
        uint performedByUserId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (batchId == 0 || saleId == 0 || performedByUserId == 0)
        {
            throw new InvalidOperationException("Valid Batch ID, Sale ID, and Operator User ID are required.");
        }

        if (quantity <= 0)
        {
            throw new InvalidOperationException("Returned quantity must be greater than zero.");
        }

        string trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0 || trimmedReason.Length > MaxReasonLength)
        {
            throw new InvalidOperationException($"A return reason (1–{MaxReasonLength} characters) is required.");
        }

        try
        {
            MedicineBatch? batch = await _batchRepository
                .GetByIdForUpdateAsync(connection, transaction, batchId, cancellationToken)
                .ConfigureAwait(false);

            if (batch is null)
            {
                throw new InvalidOperationException($"Medicine batch (ID {batchId}) was not found.");
            }

            int before = batch.AvailableQuantity;
            int after = checked(before + quantity);

            int updatedRows = await _batchRepository
                .UpdateAvailableQuantityAsync(connection, transaction, batchId, after, requireUnexpired: false, cancellationToken)
                .ConfigureAwait(false);

            if (updatedRows != 1)
            {
                throw new InvalidOperationException($"Failed to restore stock for batch '{batch.BatchNumber}'.");
            }

            StockMovement movement = new()
            {
                BatchId = batchId,
                MovementType = StockMovementType.ReturnIn,
                QuantityChange = quantity,
                QuantityBefore = before,
                QuantityAfter = after,
                ReferenceType = StockMovementReferenceType.Sale,
                ReferenceId = saleId,
                PerformedByUserId = performedByUserId,
                Reason = trimmedReason
            };

            await _stockMovementRepository
                .InsertAsync(connection, transaction, movement, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "voided sale stock restoration");
        }
    }

    /// <summary>
    /// Member 02 authorized atomic stock adjustment (<c>ADJUSTMENT_IN</c>, <c>ADJUSTMENT_OUT</c>, or <c>EXPIRED_WRITE_OFF</c>).
    /// Executes strictly inside a <see cref="MySqlTransaction"/> with <c>SELECT ... FOR UPDATE</c>.
    /// </summary>
    public async Task AdjustStockAsync(
        StockAdjustmentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Strict fail-closed authorization with authenticated operator identity (no admin bypass).
        uint operatorUserId = EnsureAuthenticatedStockOperator(requireAdjustStock: true);

        if (request.BatchId == 0)
        {
            throw new InvalidOperationException("A valid Batch reference is required.");
        }

        if (request.MovementType is not (StockMovementType.AdjustmentIn or StockMovementType.AdjustmentOut or StockMovementType.ExpiredWriteOff))
        {
            throw new InvalidOperationException(
                "Only ADJUSTMENT_IN, ADJUSTMENT_OUT, and EXPIRED_WRITE_OFF are permitted via Stock Adjustments. " +
                "Purchase receipts belong to Purchases (Member 03) and sales deductions belong to Sales/POS (Member 04).");
        }

        if (request.Quantity <= 0)
        {
            throw new InvalidOperationException("Adjustment quantity must be a positive whole number greater than zero.");
        }

        string trimmedReason = request.Reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0)
        {
            throw new InvalidOperationException("An adjustment reason is required for audit compliance.");
        }

        if (trimmedReason.Length > MaxReasonLength)
        {
            throw new InvalidOperationException($"Adjustment reason cannot exceed {MaxReasonLength} characters.");
        }

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        await using MySqlTransaction transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            // 1. Read and lock the target batch row exclusively.
            MedicineBatch? lockedBatch = await _batchRepository
                .GetByIdForUpdateAsync(connection, transaction, request.BatchId, cancellationToken)
                .ConfigureAwait(false);

            if (lockedBatch is null)
            {
                throw new InvalidOperationException($"Medicine batch (ID {request.BatchId}) was not found.");
            }

            // 2. Validate business rules against the locked batch state.
            DateOnly today = DateOnly.FromDateTime(DateTime.Today);
            if (request.MovementType == StockMovementType.ExpiredWriteOff && lockedBatch.ExpiryDate > today)
            {
                throw new InvalidOperationException(
                    $"Batch '{lockedBatch.BatchNumber}' expires on {lockedBatch.ExpiryDate:yyyy-MM-dd} and is not yet expired. " +
                    "Use ADJUSTMENT_OUT for damaged, missing, or stock-count deductions.");
            }

            int signedChange = request.MovementType == StockMovementType.AdjustmentIn
                ? request.Quantity
                : -request.Quantity;

            int quantityBefore = lockedBatch.AvailableQuantity;
            int quantityAfter = checked(quantityBefore + signedChange);

            // 3. Reject operations that would produce negative inventory.
            if (quantityAfter < 0)
            {
                throw new InvalidOperationException(
                    $"Insufficient batch stock for deduction. Batch '{lockedBatch.BatchNumber}' currently has " +
                    $"{quantityBefore} unit(s) available; cannot deduct {request.Quantity} unit(s).");
            }

            // 4. Update medicine_batches.available_quantity inside the same transaction.
            int updatedRows = await _batchRepository
                .UpdateAvailableQuantityAsync(connection, transaction, lockedBatch.BatchId, quantityAfter, requireUnexpired: false, cancellationToken)
                .ConfigureAwait(false);

            if (updatedRows != 1)
            {
                throw new InvalidOperationException($"Failed to update available quantity for batch '{lockedBatch.BatchNumber}'.");
            }

            // 5. Append the matching stock_movements audit record inside the same transaction.
            StockMovementReferenceType referenceType = request.MovementType == StockMovementType.ExpiredWriteOff
                ? StockMovementReferenceType.Expiry
                : StockMovementReferenceType.Adjustment;

            StockMovement movement = new()
            {
                BatchId = lockedBatch.BatchId,
                MovementType = request.MovementType,
                QuantityChange = signedChange,
                QuantityBefore = quantityBefore,
                QuantityAfter = quantityAfter,
                ReferenceType = referenceType,
                ReferenceId = null,
                PerformedByUserId = operatorUserId,
                Reason = trimmedReason
            };

            await _stockMovementRepository
                .InsertAsync(connection, transaction, movement, cancellationToken)
                .ConfigureAwait(false);

            // 6. Commit only if both the batch update and movement insert succeeded.
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            await SafeRollbackAsync(transaction).ConfigureAwait(false);
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "stock adjustment");
        }
        catch
        {
            await SafeRollbackAsync(transaction).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Atomically writes off all remaining available stock on an expired batch (<c>EXPIRED_WRITE_OFF</c>)
    /// and optionally deactivates the batch in the same transaction.
    /// </summary>
    public async Task WriteOffExpiredBatchAsync(
        uint batchId,
        uint? performedByUserId,
        string reason,
        bool deactivateBatch = true,
        CancellationToken cancellationToken = default)
    {
        uint operatorUserId = EnsureAuthenticatedStockOperator(requireManageExpiry: true);

        if (batchId == 0)
        {
            throw new InvalidOperationException("A valid Batch ID is required.");
        }

        string trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0 || trimmedReason.Length > MaxReasonLength)
        {
            throw new InvalidOperationException($"An expiry disposal reason (1–{MaxReasonLength} characters) is required.");
        }

        await using MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        await using MySqlTransaction transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            MedicineBatch? lockedBatch = await _batchRepository
                .GetByIdForUpdateAsync(connection, transaction, batchId, cancellationToken)
                .ConfigureAwait(false);

            if (lockedBatch is null)
            {
                throw new InvalidOperationException($"Medicine batch (ID {batchId}) was not found.");
            }

            DateOnly today = DateOnly.FromDateTime(DateTime.Today);
            if (lockedBatch.ExpiryDate > today)
            {
                throw new InvalidOperationException(
                    $"Batch '{lockedBatch.BatchNumber}' is not expired (expires {lockedBatch.ExpiryDate:yyyy-MM-dd}).");
            }

            if (lockedBatch.AvailableQuantity <= 0)
            {
                throw new InvalidOperationException(
                    $"Expired batch '{lockedBatch.BatchNumber}' already has 0 available units to write off.");
            }

            int quantityBefore = lockedBatch.AvailableQuantity;
            int updatedRows = await _batchRepository
                .UpdateAvailableQuantityAsync(connection, transaction, lockedBatch.BatchId, 0, requireUnexpired: false, cancellationToken)
                .ConfigureAwait(false);

            if (updatedRows != 1)
            {
                throw new InvalidOperationException($"Failed to zero stock for expired batch '{lockedBatch.BatchNumber}'.");
            }

            if (deactivateBatch)
            {
                await _batchRepository
                    .SetActiveStatusAsync(connection, transaction, lockedBatch.BatchId, isActive: false, cancellationToken)
                    .ConfigureAwait(false);
            }

            StockMovement movement = new()
            {
                BatchId = lockedBatch.BatchId,
                MovementType = StockMovementType.ExpiredWriteOff,
                QuantityChange = -quantityBefore,
                QuantityBefore = quantityBefore,
                QuantityAfter = 0,
                ReferenceType = StockMovementReferenceType.Expiry,
                ReferenceId = null,
                PerformedByUserId = operatorUserId,
                Reason = trimmedReason
            };

            await _stockMovementRepository
                .InsertAsync(connection, transaction, movement, cancellationToken)
                .ConfigureAwait(false);

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            await SafeRollbackAsync(transaction).ConfigureAwait(false);
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "expired stock disposal");
        }
        catch
        {
            await SafeRollbackAsync(transaction).ConfigureAwait(false);
            throw;
        }
    }

    private uint EnsureAuthenticatedStockOperator(
        bool requireReceiveStock = false,
        bool requireAdjustStock = false,
        bool requireManageExpiry = false)
    {
        bool hasRequiredPermission = requireReceiveStock
            ? _authorizationProvider.CanReceiveStock
            : requireAdjustStock
                ? _authorizationProvider.CanAdjustStock
                : requireManageExpiry
                    ? (_authorizationProvider.CanManageExpiry && _authorizationProvider.CanAdjustStock)
                    : _authorizationProvider.CanManageInventory;

        if (!_authorizationProvider.IsAuthenticated
            || !hasRequiredPermission
            || !_authorizationProvider.CurrentUserId.HasValue
            || _authorizationProvider.CurrentUserId.Value == 0)
        {
            throw new UnauthorizedAccessException(_authorizationProvider.AccessDeniedMessage);
        }

        return _authorizationProvider.CurrentUserId.Value;
    }

    private static async Task SafeRollbackAsync(MySqlTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Preserve the original failure exception if the connection already closed.
        }
    }
}
