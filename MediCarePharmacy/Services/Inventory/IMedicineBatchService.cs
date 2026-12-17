using MediCarePharmacy.Models.Inventory;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Business-logic contract for Medicine Batch Management and reusable FEFO sellable batch queries
/// (consumed by Member 02 UI and Member 04 Sales/POS).
/// </summary>
public interface IMedicineBatchService
{
    Task<IReadOnlyList<BatchInventoryItem>> SearchBatchesAsync(
        string? searchTerm = null,
        uint? medicineId = null,
        uint? supplierId = null,
        BatchStatusFilter statusFilter = BatchStatusFilter.All,
        CancellationToken cancellationToken = default);

    Task<BatchDetailItem?> GetBatchDetailAsync(uint batchId, CancellationToken cancellationToken = default);

    Task<BatchSummaryMetrics> GetSummaryMetricsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SupplierReferenceItem>> GetActiveSupplierReferencesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Reusable FEFO query for Member 04 (Sales/POS): returns total sellable stock across active, unexpired batches.
    /// </summary>
    Task<int> GetSellableStockAsync(uint medicineId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reusable FEFO query for Member 04 (Sales/POS): returns strictly sellable batches ordered by
    /// <c>expiry_date ASC, batch_id ASC</c> (never returns expired, inactive, or zero-quantity batches).
    /// </summary>
    Task<IReadOnlyList<BatchInventoryItem>> GetSellableBatchesFefoAsync(
        uint medicineId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reusable non-mutating FEFO allocation planner for Member 04 (Sales/POS) cart validation and pricing.
    /// </summary>
    Task<IReadOnlyList<FefoBatchAllocation>> PlanFefoAllocationAsync(
        uint medicineId,
        int requestedQuantity,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Authorized edit of permissible batch fields (current selling price, active status, and
    /// unlinked manufacture/expiry dates). Never edits received/available quantities or purchase price.
    /// </summary>
    Task UpdateBatchAsync(BatchEditRequest request, CancellationToken cancellationToken = default);
}
