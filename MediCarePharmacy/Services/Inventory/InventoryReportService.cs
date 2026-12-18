using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Inventory.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Read-only reporting, inventory overview, and alert summary service backed by
/// <see cref="IInventoryReportRepository"/> and <see cref="IStockMovementRepository"/>.
/// Implements <see cref="IInventoryAlertSummaryService"/> for shared Dashboard integration
/// with service-level RBAC enforcement when wired with <see cref="IAuthorizationService"/>.
/// </summary>
public sealed class InventoryReportService : IInventoryReportService, IInventoryAlertSummaryService
{
    private readonly IInventoryReportRepository _reportRepository;
    private readonly IStockMovementRepository _stockMovementRepository;
    private readonly IAuthorizationService? _authorizationService;

    public InventoryReportService(
        IInventoryReportRepository reportRepository,
        IStockMovementRepository stockMovementRepository,
        IAuthorizationService? authorizationService = null)
    {
        _reportRepository = reportRepository ?? throw new ArgumentNullException(nameof(reportRepository));
        _stockMovementRepository = stockMovementRepository ?? throw new ArgumentNullException(nameof(stockMovementRepository));
        _authorizationService = authorizationService;
    }

    public async Task<InventoryOverviewMetrics> GetInventoryOverviewMetricsAsync(CancellationToken cancellationToken = default)
    {
        await RequireDashboardPermissionAsync(Permission.ViewInventory, cancellationToken).ConfigureAwait(false);
        try
        {
            return await _reportRepository.GetInventoryOverviewMetricsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "inventory overview metrics");
        }
    }

    public async Task<IReadOnlyList<InventoryOverviewItem>> GetInventoryOverviewAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        InventoryStockStatusFilter statusFilter = InventoryStockStatusFilter.All,
        CancellationToken cancellationToken = default)
    {
        await RequireDashboardPermissionAsync(Permission.ViewInventory, cancellationToken).ConfigureAwait(false);
        try
        {
            return await _reportRepository
                .GetInventoryOverviewAsync(searchTerm, categoryId, statusFilter, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "inventory overview");
        }
    }

    public async Task<IReadOnlyList<InventorySummaryItem>> GetInventorySummaryAsync(
        uint? categoryId = null,
        string? searchTerm = null,
        CancellationToken cancellationToken = default)
    {
        await RequireDashboardPermissionAsync(Permission.ViewInventoryReports, cancellationToken).ConfigureAwait(false);
        try
        {
            return await _reportRepository
                .GetInventorySummaryAsync(categoryId, searchTerm, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "inventory summary");
        }
    }

    public async Task<IReadOnlyList<LowStockAlertItem>> GetLowStockAlertsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _reportRepository.GetLowStockAlertsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "low-stock alerts");
        }
    }

    public async Task<IReadOnlyList<ExpiryAlertItem>> GetExpiryAlertsAsync(
        int withinDays = 30,
        bool includeExpired = true,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _reportRepository
                .GetExpiryAlertsAsync(withinDays, includeExpired, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "expiry alerts");
        }
    }

    public async Task<InventoryAlertSummary> GetAlertSummaryAsync(
        int expiringWithinDays = 30,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _reportRepository
                .GetAlertSummaryAsync(expiringWithinDays, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "inventory alert summary");
        }
    }

    public async Task<InventoryAlertSummary> GetDashboardAlertSummaryAsync(
        int expiringWithinDays = 30,
        CancellationToken cancellationToken = default)
    {
        await RequireDashboardPermissionAsync(Permission.ViewInventoryReports, cancellationToken).ConfigureAwait(false);
        return await GetAlertSummaryAsync(expiringWithinDays, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DashboardInventorySnapshot> GetDashboardInventorySnapshotAsync(
        int expiringWithinDays = 30,
        CancellationToken cancellationToken = default)
    {
        await RequireDashboardPermissionAsync(Permission.ViewInventoryReports, cancellationToken).ConfigureAwait(false);

        try
        {
            return await _reportRepository
                .GetDashboardInventorySnapshotAsync(expiringWithinDays, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "inventory dashboard snapshot");
        }
    }

    public async Task<IReadOnlyList<DashboardRecentBatchItem>> GetRecentlyReceivedBatchesAsync(
        int limit = 5,
        CancellationToken cancellationToken = default)
    {
        await RequireDashboardPermissionAsync(Permission.ViewInventory, cancellationToken).ConfigureAwait(false);
        await RequireDashboardPermissionAsync(Permission.ReceiveStock, cancellationToken).ConfigureAwait(false);

        try
        {
            return await _reportRepository
                .GetRecentlyReceivedBatchesAsync(limit, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "recently received batches");
        }
    }

    public async Task<IReadOnlyList<BatchExpiryAlertItem>> GetExpiredBatchesAsync(
        string? searchTerm = null,
        ExpiredBatchFilter disposalFilter = ExpiredBatchFilter.All,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _reportRepository
                .GetExpiredBatchesAsync(searchTerm, disposalFilter, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "expired batches");
        }
    }

    public async Task<IReadOnlyList<BatchExpiryAlertItem>> GetExpiringSoonBatchesAsync(
        int withinDays = 30,
        string? searchTerm = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _reportRepository
                .GetExpiringSoonBatchesAsync(withinDays, searchTerm, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "expiring-soon batches");
        }
    }

    public async Task<IReadOnlyList<StockLevelAlertItem>> GetLowStockMedicinesAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _reportRepository
                .GetLowStockMedicinesAsync(searchTerm, categoryId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "low-stock medicines");
        }
    }

    public async Task<IReadOnlyList<StockLevelAlertItem>> GetOutOfStockMedicinesAsync(
        string? searchTerm = null,
        uint? categoryId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _reportRepository
                .GetOutOfStockMedicinesAsync(searchTerm, categoryId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "out-of-stock medicines");
        }
    }

    public async Task<IReadOnlyList<BatchExpiryAlertItem>> GetPriorityExpiryAlertsAsync(
        int withinDays = 30,
        int limit = 10,
        CancellationToken cancellationToken = default)
    {
        await RequireDashboardPermissionAsync(Permission.ViewInventoryReports, cancellationToken).ConfigureAwait(false);

        int clampedLimit = Math.Clamp(limit, 1, 100);
        IReadOnlyList<BatchExpiryAlertItem> expired = await GetExpiredBatchesAsync(
            searchTerm: null,
            disposalFilter: ExpiredBatchFilter.WithRemainingStock,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        IReadOnlyList<BatchExpiryAlertItem> expiringSoon = await GetExpiringSoonBatchesAsync(
            withinDays: withinDays,
            searchTerm: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return expired
            .Concat(expiringSoon)
            .OrderBy(b => b.ExpiryDate)
            .ThenBy(b => b.BatchId)
            .Take(clampedLimit)
            .ToList();
    }

    public async Task<IReadOnlyList<StockLevelAlertItem>> GetPriorityStockLevelAlertsAsync(
        int limit = 10,
        CancellationToken cancellationToken = default)
    {
        await RequireDashboardPermissionAsync(Permission.ViewInventoryReports, cancellationToken).ConfigureAwait(false);

        int clampedLimit = Math.Clamp(limit, 1, 100);
        IReadOnlyList<StockLevelAlertItem> outOfStock = await GetOutOfStockMedicinesAsync(
            searchTerm: null,
            categoryId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        IReadOnlyList<StockLevelAlertItem> lowStock = await GetLowStockMedicinesAsync(
            searchTerm: null,
            categoryId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return outOfStock
            .Concat(lowStock)
            .Take(clampedLimit)
            .ToList();
    }

    public async Task<IReadOnlyList<StockMovementHistoryItem>> GetMovementHistoryAsync(
        uint? batchId = null,
        uint? medicineId = null,
        StockMovementType? movementType = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        await RequireDashboardPermissionAsync(Permission.ViewInventory, cancellationToken).ConfigureAwait(false);
        try
        {
            return await _stockMovementRepository
                .GetHistoryAsync(batchId, medicineId, movementType, fromDate, toDate, limit, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "stock movement history");
        }
    }

    public async Task<IReadOnlyList<StockReconciliationItem>> GetLedgerReconciliationAsync(CancellationToken cancellationToken = default)
    {
        await RequireDashboardPermissionAsync(Permission.ViewInventoryReports, cancellationToken).ConfigureAwait(false);
        try
        {
            return await _stockMovementRepository.GetReconciliationAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "stock ledger reconciliation");
        }
    }

    public async Task<IReadOnlyList<InventoryValuationItem>> GetInventoryValuationAsync(CancellationToken cancellationToken = default)
    {
        await RequireDashboardPermissionAsync(Permission.ViewInventoryReports, cancellationToken).ConfigureAwait(false);
        try
        {
            return await _reportRepository.GetInventoryValuationByCategoryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "inventory valuation");
        }
    }

    private Task RequireDashboardPermissionAsync(Permission permission, CancellationToken cancellationToken)
    {
        if (_authorizationService is null)
        {
            return Task.CompletedTask;
        }

        return _authorizationService.RequirePermissionAsync(permission, cancellationToken);
    }
}
