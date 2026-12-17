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
}
