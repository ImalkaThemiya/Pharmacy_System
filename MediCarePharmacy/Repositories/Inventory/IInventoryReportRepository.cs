using MediCarePharmacy.Models.Inventory;

namespace MediCarePharmacy.Repositories.Inventory;

/// <summary>
/// Read-only reporting queries owned by Member 02 (Inventory, Expiry, Low-Stock, and Valuation).
/// Aligned with <c>Database/03_test_queries.sql</c>.
/// </summary>
public interface IInventoryReportRepository
{
    Task<InventoryOverviewMetrics> GetInventoryOverviewMetricsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<InventoryOverviewItem>> GetInventoryOverviewAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        InventoryStockStatusFilter statusFilter = InventoryStockStatusFilter.All,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<InventorySummaryItem>> GetInventorySummaryAsync(
        uint? categoryId = null,
        string? searchTerm = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LowStockAlertItem>> GetLowStockAlertsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ExpiryAlertItem>> GetExpiryAlertsAsync(
        int withinDays = 30,
        bool includeExpired = true,
        CancellationToken cancellationToken = default);

    Task<InventoryAlertSummary> GetAlertSummaryAsync(
        int expiringWithinDays = 30,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BatchExpiryAlertItem>> GetExpiredBatchesAsync(
        string? searchTerm = null,
        ExpiredBatchFilter disposalFilter = ExpiredBatchFilter.All,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BatchExpiryAlertItem>> GetExpiringSoonBatchesAsync(
        int withinDays = 30,
        string? searchTerm = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StockLevelAlertItem>> GetLowStockMedicinesAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StockLevelAlertItem>> GetOutOfStockMedicinesAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<InventoryValuationItem>> GetInventoryValuationByCategoryAsync(CancellationToken cancellationToken = default);

    Task<DashboardInventorySnapshot> GetDashboardInventorySnapshotAsync(
        int expiringWithinDays = 30,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new DashboardInventorySnapshot(0, 0, 0, 0, 0, 0, 0, 0, 0));

    Task<IReadOnlyList<DashboardRecentBatchItem>> GetRecentlyReceivedBatchesAsync(
        int limit = 5,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DashboardRecentBatchItem>>(Array.Empty<DashboardRecentBatchItem>());
}
