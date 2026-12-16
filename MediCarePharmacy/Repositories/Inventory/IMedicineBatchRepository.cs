using MediCarePharmacy.Models.Inventory;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Inventory;

/// <summary>
/// Data-access contract for <c>medicine_batches</c>.
/// Supports both standalone queries and atomic transaction-bound operations shared with
/// Purchases (Member 3) and Sales/POS (Member 4).
/// </summary>
public interface IMedicineBatchRepository
{
    Task<IReadOnlyList<BatchInventoryItem>> GetBatchesAsync(
        uint? medicineId = null,
        bool includeInactive = false,
        bool includeZeroStock = false,
        CancellationToken cancellationToken = default);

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

    /// <summary>
    /// Returns total sellable quantity for an active medicine across active, unexpired batches (<c>expiry_date &gt; CURDATE()</c>).
    /// </summary>
    Task<int> GetSellableQuantityAsync(uint medicineId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns sellable batches ordered by FEFO (<c>expiry_date ASC, batch_id ASC</c>), strictly excluding expired batches.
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
    /// Inserts a new batch inside an active transaction (used for supplier purchases and opening stock).
    /// </summary>
    Task<uint> CreateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        MedicineBatch batch,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates <c>available_quantity</c> inside an active transaction.
    /// When deducting for sale, enforces <c>available_quantity &gt;= deduction</c> and <c>expiry_date &gt; CURDATE()</c>.
    /// Returns affected row count (must be 1 on success).
    /// </summary>
    Task<int> UpdateAvailableQuantityAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint batchId,
        int newAvailableQuantity,
        bool requireUnexpired = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates batch retail selling price (affects future sales only; historical <c>sale_items</c> remain unchanged).
    /// </summary>
    Task UpdateSellingPriceAsync(uint batchId, decimal newSellingPriceLkr, CancellationToken cancellationToken = default);

    Task SetActiveStatusAsync(uint batchId, bool isActive, CancellationToken cancellationToken = default);

    /// <summary>
    /// Minimal read-only list of active suppliers for batch intake dropdowns until Member 3 exposes a shared lookup service.
    /// </summary>
    Task<IReadOnlyList<SupplierReferenceItem>> GetActiveSupplierReferencesAsync(CancellationToken cancellationToken = default);
}
