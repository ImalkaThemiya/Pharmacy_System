using MediCarePharmacy.Models.Inventory;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Inventory;

/// <summary>
/// Append-only data-access contract for the <c>stock_movements</c> inventory audit ledger.
/// </summary>
public interface IStockMovementRepository
{
    /// <summary>
    /// Appends a stock movement record inside an active database transaction.
    /// Must be invoked in the same transaction that mutates <c>medicine_batches.available_quantity</c>.
    /// </summary>
    Task<ulong> InsertAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        StockMovement movement,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StockMovementHistoryItem>> GetHistoryAsync(
        uint? batchId = null,
        uint? medicineId = null,
        StockMovementType? movementType = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        int limit = 200,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Compares <c>medicine_batches.available_quantity</c> against <c>SUM(stock_movements.quantity_change)</c>
    /// per batch to verify single-source-of-truth integrity.
    /// </summary>
    Task<IReadOnlyList<StockReconciliationItem>> GetReconciliationAsync(CancellationToken cancellationToken = default);
}
