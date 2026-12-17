using MediCarePharmacy.Models.Inventory;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Inventory;

/// <summary>
/// Data-access contract for <c>medicine_batches</c>.
/// Supports batch management queries, FEFO sellable queries for Member 04 (Sales/POS),
/// and atomic transaction-bound operations shared with Purchases (Member 03) and Sales/POS (Member 04).
/// </summary>
public interface IMedicineBatchRepository
{
    Task<IReadOnlyList<BatchInventoryItem>> SearchBatchesAsync(
        string? searchTerm = null,
        uint? medicineId = null,
        uint? supplierId = null,
        BatchStatusFilter statusFilter = BatchStatusFilter.All,
        CancellationToken cancellationToken = default);

    Task<BatchDetailItem?> GetBatchDetailByIdAsync(uint batchId, CancellationToken cancellationToken = default);

    Task<BatchSummaryMetrics> GetSummaryMetricsAsync(CancellationToken cancellationToken = default);

    Task<MedicineBatch?> GetByIdAsync(uint batchId, CancellationToken cancellationToken = default);

    Task<MedicineBatch?> GetByIdForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint batchId,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsByMedicineAndBatchNumberAsync(
        uint medicineId,
        string batchNumber,
        uint? excludeBatchId = null,
        CancellationToken cancellationToken = default);

    Task<bool> HasSaleReferencesAsync(uint batchId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns total sellable quantity for an active medicine across active, unexpired batches (<c>expiry_date &gt; CURDATE()</c>).
    /// </summary>
    Task<int> GetSellableQuantityAsync(uint medicineId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns sellable batches ordered by FEFO (<c>expiry_date ASC, batch_id ASC</c>), strictly excluding
    /// expired, inactive, zero-quantity, and inactive-medicine batches.
    /// </summary>
    Task<IReadOnlyList<BatchInventoryItem>> GetSellableBatchesFefoAsync(
        uint medicineId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks and returns eligible FEFO batches using <c>SELECT ... FOR UPDATE</c> inside an active transaction.
    /// </summary>
    Task<IReadOnlyList<MedicineBatch>> GetSellableBatchesFefoForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint medicineId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts a new batch inside an active transaction (used by Member 03 purchase receiving).
    /// </summary>
    Task<uint> CreateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        MedicineBatch batch,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates <c>available_quantity</c> inside an active transaction (used by sales deduction,
    /// returns, stock adjustments, and expiry write-offs — never by basic batch editing).
    /// </summary>
    Task<int> UpdateAvailableQuantityAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint batchId,
        int newAvailableQuantity,
        bool requireUnexpired = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates permissible batch fields (<c>selling_price</c>, <c>is_active</c>, and optionally dates
    /// for unlinked batches). Never modifies <c>received_quantity</c>, <c>available_quantity</c>,
    /// <c>purchase_price</c>, or foreign keys.
    /// </summary>
    Task UpdatePermissibleFieldsAsync(
        uint batchId,
        decimal sellingPriceLkr,
        bool isActive,
        DateOnly? manufactureDate,
        DateOnly expiryDate,
        bool updateDates,
        CancellationToken cancellationToken = default);

    Task SetActiveStatusAsync(uint batchId, bool isActive, CancellationToken cancellationToken = default);

    Task SetActiveStatusAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint batchId,
        bool isActive,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Minimal read-only list of active suppliers for batch filters until Member 03 exposes a shared lookup service.
    /// </summary>
    Task<IReadOnlyList<SupplierReferenceItem>> GetActiveSupplierReferencesAsync(CancellationToken cancellationToken = default);
}
