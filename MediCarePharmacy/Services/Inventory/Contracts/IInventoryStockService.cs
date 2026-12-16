using MediCarePharmacy.Models.Inventory;
using MySqlConnector;

namespace MediCarePharmacy.Services.Inventory.Contracts;

/// <summary>
/// Shared inventory &amp; FEFO stock contract owned by Member 02 (Inventory) and consumed by:
/// <list type="bullet">
///   <item><description>Member 03 (Purchases): atomic batch intake + <c>PURCHASE_IN</c> movement recording.</description></item>
///   <item><description>Member 04 (Sales/POS): sellable stock check, FEFO batch planning, atomic FEFO deduction + <c>SALE_OUT</c>, and void/return <c>RETURN_IN</c>.</description></item>
///   <item><description>Member 02 (Inventory): manual stock adjustments and expired stock write-offs.</description></item>
/// </list>
/// All mutations keep <c>medicine_batches.available_quantity</c> synchronized with <c>stock_movements</c>
/// inside a single atomic <see cref="MySqlTransaction"/>.
/// </summary>
public interface IInventoryStockService
{
    /// <summary>
    /// Returns total sellable (active, non-expired) stock for a medicine.
    /// </summary>
    Task<int> GetSellableStockAsync(uint medicineId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns sellable batches for a medicine ordered by FEFO (<c>expiry_date ASC, batch_id ASC</c>).
    /// Expired batches (<c>expiry_date &lt;= CURDATE()</c>) are strictly excluded.
    /// </summary>
    Task<IReadOnlyList<BatchInventoryItem>> GetSellableBatchesFefoAsync(
        uint medicineId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Computes a non-mutating FEFO batch allocation preview for POS cart validation and pricing.
    /// Throws <see cref="InvalidOperationException"/> if sellable stock is insufficient.
    /// </summary>
    Task<IReadOnlyList<FefoBatchAllocation>> PlanFefoAllocationAsync(
        uint medicineId,
        int requestedQuantity,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Shared hook for Member 03 (Purchases). Must be called inside Member 03's active purchase
    /// <see cref="MySqlTransaction"/> after inserting <c>purchases</c> and <c>purchase_items</c>.
    /// Creates the <c>medicine_batches</c> row and appends the matching <c>PURCHASE_IN</c> movement.
    /// </summary>
    Task<uint> ReceivePurchaseBatchAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        BatchIntakeRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Shared hook for Member 04 (Sales/POS). Must be called inside Member 04's active sale
    /// <see cref="MySqlTransaction"/> after inserting the <c>sales</c> header.
    /// Locks eligible FEFO batches (<c>FOR UPDATE</c>), verifies non-expired stock, deducts
    /// <c>available_quantity</c>, appends <c>SALE_OUT</c> movement(s), and returns exact batch
    /// slices with historical LKR purchase &amp; selling prices for <c>sale_items</c>.
    /// </summary>
    Task<IReadOnlyList<FefoBatchAllocation>> DeductStockFefoAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint medicineId,
        int requestedQuantity,
        uint saleId,
        uint performedByUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Shared hook for Member 04 (Sales Void / Return). Must be called inside an active
    /// <see cref="MySqlTransaction"/> to restore <c>medicine_batches.available_quantity</c>
    /// and append a <c>RETURN_IN</c> movement linked to <paramref name="saleId"/>.
    /// </summary>
    Task RestoreStockForVoidedSaleAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint batchId,
        int quantity,
        uint saleId,
        uint performedByUserId,
        string reason,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Performs a standalone atomic manual stock adjustment (<c>ADJUSTMENT_IN</c> or <c>ADJUSTMENT_OUT</c>)
    /// with a mandatory audit reason and negative-stock protection.
    /// </summary>
    Task AdjustStockAsync(
        StockAdjustmentRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Performs an atomic expiry write-off (<c>EXPIRED_WRITE_OFF</c>) on an expired batch,
    /// zeroing remaining <c>available_quantity</c> and optionally deactivating the batch.
    /// </summary>
    Task WriteOffExpiredBatchAsync(
        uint batchId,
        uint? performedByUserId,
        string reason,
        bool deactivateBatch = true,
        CancellationToken cancellationToken = default);
}
