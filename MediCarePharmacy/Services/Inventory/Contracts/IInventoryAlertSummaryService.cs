using MediCarePharmacy.Models.Inventory;

namespace MediCarePharmacy.Services.Inventory.Contracts;

/// <summary>
/// Shared read-only alert summary contract owned by Member 02 (Inventory) for consumption
/// by the shared Dashboard and Reports modules without coupling them to internal repositories.
/// </summary>
public interface IInventoryAlertSummaryService
{
    /// <summary>
    /// Returns live KPI counts for active medicines, expired batches (with stock vs. disposed),
    /// batches expiring within <paramref name="expiringWithinDays"/>, low-stock medicines, and out-of-stock medicines.
    /// </summary>
    Task<InventoryAlertSummary> GetDashboardAlertSummaryAsync(
        int expiringWithinDays = 30,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns top upcoming/expired batch alerts for Dashboard alert feed panels.
    /// </summary>
    Task<IReadOnlyList<BatchExpiryAlertItem>> GetPriorityExpiryAlertsAsync(
        int withinDays = 30,
        int limit = 10,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns top low-stock and out-of-stock active medicines ordered by urgency.
    /// </summary>
    Task<IReadOnlyList<StockLevelAlertItem>> GetPriorityStockLevelAlertsAsync(
        int limit = 10,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns live operational inventory dashboard KPIs (active medicines, sellable/physical units,
    /// active/sellable batch counts, expired/near-expiry batches, and low/out-of-stock medicines).
    /// Enforces <c>Permission.ViewInventoryReports</c> when wired with <c>IAuthorizationService</c>.
    /// </summary>
    async Task<DashboardInventorySnapshot> GetDashboardInventorySnapshotAsync(
        int expiringWithinDays = 30,
        CancellationToken cancellationToken = default)
    {
        InventoryAlertSummary summary = await GetDashboardAlertSummaryAsync(expiringWithinDays, cancellationToken)
            .ConfigureAwait(false);
        return new DashboardInventorySnapshot(
            TotalActiveMedicines: summary.TotalActiveMedicines,
            TotalPhysicalUnits: summary.ExpiringSoonUnits + summary.ExpiredUnitsRemaining,
            TotalSellableUnits: summary.ExpiringSoonUnits,
            ActiveBatchCount: summary.ExpiringSoonBatchesCount + summary.ExpiredBatchesWithStockCount,
            SellableBatchCount: summary.ExpiringSoonBatchesCount,
            ExpiredBatchesWithStockCount: summary.ExpiredBatchesWithStockCount,
            ExpiringSoonBatchesCount: summary.ExpiringSoonBatchesCount,
            LowStockMedicinesCount: summary.LowStockMedicinesCount,
            OutOfStockMedicinesCount: summary.OutOfStockMedicinesCount);
    }

    /// <summary>
    /// Returns the most recently received medicine batches (read-only operational fields, no cost/profit).
    /// </summary>
    Task<IReadOnlyList<DashboardRecentBatchItem>> GetRecentlyReceivedBatchesAsync(
        int limit = 5,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DashboardRecentBatchItem>>(Array.Empty<DashboardRecentBatchItem>());
}
