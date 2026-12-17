using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MySqlConnector;

namespace MediCarePharmacy.Services.Inventory;

/// <summary>
/// Read-only reporting &amp; inventory overview service backed by <see cref="IInventoryReportRepository"/>
/// and <see cref="IStockMovementRepository"/>.
/// </summary>
public sealed class InventoryReportService : IInventoryReportService
{
    private readonly IInventoryReportRepository _reportRepository;
    private readonly IStockMovementRepository _stockMovementRepository;

    public InventoryReportService(
        IInventoryReportRepository reportRepository,
        IStockMovementRepository stockMovementRepository)
    {
        _reportRepository = reportRepository ?? throw new ArgumentNullException(nameof(reportRepository));
        _stockMovementRepository = stockMovementRepository ?? throw new ArgumentNullException(nameof(stockMovementRepository));
    }

    public async Task<InventoryOverviewMetrics> GetInventoryOverviewMetricsAsync(CancellationToken cancellationToken = default)
    {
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

    public async Task<IReadOnlyList<StockMovementHistoryItem>> GetMovementHistoryAsync(
        uint? batchId = null,
        uint? medicineId = null,
        StockMovementType? movementType = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _stockMovementRepository
                .GetHistoryAsync(batchId, medicineId, movementType, fromDate, toDate, 200, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "stock movement history");
        }
    }

    public async Task<IReadOnlyList<StockReconciliationItem>> GetLedgerReconciliationAsync(CancellationToken cancellationToken = default)
    {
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
        try
        {
            return await _reportRepository.GetInventoryValuationByCategoryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException ex)
        {
            throw InventoryExceptionHelper.TranslateMySqlException(ex, "inventory valuation");
        }
    }
}
