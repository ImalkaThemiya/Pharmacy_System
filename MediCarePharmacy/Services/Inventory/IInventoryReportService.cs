using MediCarePharmacy.Models.Inventory;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Business-logic contract for Member 02 inventory summaries, alerts, audit history, and valuation reports.
/// </summary>
public interface IInventoryReportService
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

    Task<IReadOnlyList<StockMovementHistoryItem>> GetMovementHistoryAsync(
        uint? batchId = null,
        uint? medicineId = null,
        StockMovementType? movementType = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        int limit = 500,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StockReconciliationItem>> GetLedgerReconciliationAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<InventoryValuationItem>> GetInventoryValuationAsync(CancellationToken cancellationToken = default);
}
