using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Inventory;

namespace MediCarePharmacy.ViewModels.Inventory;

public enum InventoryReportKind
{
    CurrentStock,
    LowAndOutOfStock,
    ExpiredAndNearExpiry,
    Valuation,
    StockMovements,
    Reconciliation
}

public sealed record InventoryReportDefinition(
    InventoryReportKind Kind,
    string Title,
    string Subtitle,
    string FileSlug,
    string SnapshotNote);

/// <summary>
/// Full MVVM ViewModel providing live previews and CSV exports for all 6 Member 02 Inventory Reports:
/// 1) Current Stock, 2) Low-Stock &amp; Out-of-Stock, 3) Expired &amp; Near-Expiry Batches,
/// 4) Inventory Valuation (LKR physical vs. sellable), 5) Stock Movement History (date-range filtered),
/// and 6) Stock Reconciliation.
/// </summary>
public sealed class InventoryReportsViewModel : BaseViewModel
{
    private readonly IInventoryReportService _reportService;
    private readonly IMedicineCategoryService _categoryService;
    private readonly IMedicineService _medicineService;
    private readonly ICsvExportService _csvExportService;
    private readonly IReportExportDialogService _exportDialogService;

    private readonly AsyncRelayCommand _generateReportCommand;
    private readonly AsyncRelayCommand _exportCsvCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;

    private bool _isInitialized;
    private bool _suppressAutoReload;
    private int _loadGeneration;
    private CancellationTokenSource? _activeLoadCts;
    private InventoryReportDefinition _selectedReport;
    private string _searchText = string.Empty;
    private CategoryFilterOption _selectedCategoryFilter;
    private MedicineFilterOption _selectedMedicineFilter;
    private MovementTypeFilterOption _selectedMovementTypeFilter;
    private ExpiryWindowOption _selectedExpiryWindow;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private DateTime? _generatedAt;

    private string _summaryCard1Label = "—";
    private string _summaryCard1Value = "—";
    private string _summaryCard1Caption = string.Empty;
    private string _summaryCard2Label = "—";
    private string _summaryCard2Value = "—";
    private string _summaryCard2Caption = string.Empty;
    private string _summaryCard3Label = "—";
    private string _summaryCard3Value = "—";
    private string _summaryCard3Caption = string.Empty;
    private string _summaryCard4Label = "—";
    private string _summaryCard4Value = "—";
    private string _summaryCard4Caption = string.Empty;

    private string _loadingMessage = "Generating inventory report...";
    private string _errorMessage = string.Empty;
    private string _successMessage = string.Empty;

    public InventoryReportsViewModel(
        IInventoryReportService reportService,
        IMedicineCategoryService categoryService,
        IMedicineService medicineService,
        ICsvExportService csvExportService,
        IReportExportDialogService exportDialogService)
    {
        _reportService = reportService ?? throw new ArgumentNullException(nameof(reportService));
        _categoryService = categoryService ?? throw new ArgumentNullException(nameof(categoryService));
        _medicineService = medicineService ?? throw new ArgumentNullException(nameof(medicineService));
        _csvExportService = csvExportService ?? throw new ArgumentNullException(nameof(csvExportService));
        _exportDialogService = exportDialogService ?? throw new ArgumentNullException(nameof(exportDialogService));

        PageTitle = "Inventory Reports";
        PageSubtitle = "Live MySQL inventory previews and CSV exports in LKR.";

        ReportDefinitions = new ObservableCollection<InventoryReportDefinition>
        {
            new(InventoryReportKind.CurrentStock,
                "1. Current Stock Report",
                "Medicine-level physical, sellable, expired, and inactive batch stock snapshot.",
                "CurrentStock",
                "Point-in-time current stock snapshot derived from medicine_batches.available_quantity."),
            new(InventoryReportKind.LowAndOutOfStock,
                "2. Low-Stock & Out-of-Stock Report",
                "Active medicines at or below reorder_level based strictly on non-expired sellable stock.",
                "LowAndOutOfStock",
                "Point-in-time reorder report excluding expired and inactive batches from sellable totals."),
            new(InventoryReportKind.ExpiredAndNearExpiry,
                "3. Expired & Near-Expiry Batch Report",
                "Expired batches (remaining vs. disposed) and active batches expiring within 7, 30, 60, or 90 days.",
                "ExpiredAndNearExpiry",
                "Applies BusinessRules.md: expiry_date <= today is Expired; expiry_date > today within window is Near-Expiry."),
            new(InventoryReportKind.Valuation,
                "4. Inventory Valuation Report (LKR)",
                "Category acquisition cost (physical vs. sellable) and sellable retail/margin valuation in LKR.",
                "InventoryValuation",
                "Current point-in-time valuation snapshot. Date-range filters are intentionally excluded; retail value and margin exclude expired and inactive stock."),
            new(InventoryReportKind.StockMovements,
                "5. Stock Movement History Report",
                "Read-only movement ledger filtered by date range, medicine, and movement type.",
                "StockMovements",
                "Supports historical date-range filtering across append-only stock_movements audit records."),
            new(InventoryReportKind.Reconciliation,
                "6. Stock Reconciliation Report",
                "Verifies medicine_batches.available_quantity equals SUM(stock_movements.quantity_change) per batch.",
                "StockReconciliation",
                "Point-in-time integrity audit. Every reconciled batch must show a variance of 0.")
        };

        _selectedReport = ReportDefinitions[0];

        CurrentStockRows = new ObservableCollection<InventoryOverviewItem>();
        LowAndOutOfStockRows = new ObservableCollection<StockLevelAlertItem>();
        ExpiredAndNearExpiryRows = new ObservableCollection<BatchExpiryAlertItem>();
        ValuationRows = new ObservableCollection<InventoryValuationItem>();
        MovementHistoryRows = new ObservableCollection<StockMovementHistoryItem>();
        ReconciliationRows = new ObservableCollection<StockReconciliationItem>();

        CategoryFilters = new ObservableCollection<CategoryFilterOption> { new(null, "All Categories") };
        MedicineFilters = new ObservableCollection<MedicineFilterOption> { new(null, "All Medicines") };
        MovementTypeFilters = new ObservableCollection<MovementTypeFilterOption>
        {
            new(null, "All Movement Types"),
            new(StockMovementType.OpeningStock, "Opening Stock"),
            new(StockMovementType.PurchaseIn, "Purchase In"),
            new(StockMovementType.SaleOut, "Sale Out"),
            new(StockMovementType.ReturnIn, "Return In"),
            new(StockMovementType.AdjustmentIn, "Adjustment In"),
            new(StockMovementType.AdjustmentOut, "Adjustment Out"),
            new(StockMovementType.ExpiredWriteOff, "Expired Write-Off")
        };
        ExpiryWindowOptions = new ObservableCollection<ExpiryWindowOption>
        {
            new(7, "Next 7 Days", "7d"),
            new(30, "Next 30 Days", "30d"),
            new(60, "Next 60 Days", "60d"),
            new(90, "Next 90 Days", "90d")
        };

        _selectedCategoryFilter = CategoryFilters[0];
        _selectedMedicineFilter = MedicineFilters[0];
        _selectedMovementTypeFilter = MovementTypeFilters[0];
        _selectedExpiryWindow = ExpiryWindowOptions[1];

        _generateReportCommand = new AsyncRelayCommand(GenerateSelectedReportAsync, () => !IsBusy);
        _exportCsvCommand = new AsyncRelayCommand(ExportInteractiveAsync, () => !IsBusy && CurrentRowCount > 0);
        _clearFiltersCommand = new AsyncRelayCommand(ClearFiltersAsync, () => !IsBusy);
    }

    public ObservableCollection<InventoryReportDefinition> ReportDefinitions { get; }
    public ObservableCollection<InventoryOverviewItem> CurrentStockRows { get; }
    public ObservableCollection<StockLevelAlertItem> LowAndOutOfStockRows { get; }
    public ObservableCollection<BatchExpiryAlertItem> ExpiredAndNearExpiryRows { get; }
    public ObservableCollection<InventoryValuationItem> ValuationRows { get; }
    public ObservableCollection<StockMovementHistoryItem> MovementHistoryRows { get; }
    public ObservableCollection<StockReconciliationItem> ReconciliationRows { get; }

    public ObservableCollection<CategoryFilterOption> CategoryFilters { get; }
    public ObservableCollection<MedicineFilterOption> MedicineFilters { get; }
    public ObservableCollection<MovementTypeFilterOption> MovementTypeFilters { get; }
    public ObservableCollection<ExpiryWindowOption> ExpiryWindowOptions { get; }

    public InventoryReportDefinition SelectedReport
    {
        get => _selectedReport;
        set
        {
            if (value is not null && SetProperty(ref _selectedReport, value))
            {
                NotifyReportSelectionChanged();
                if (_isInitialized && !_suppressAutoReload)
                {
                    _ = GenerateSelectedReportAsync();
                }
            }
        }
    }

    // Active report visibility helpers
    public bool IsCurrentStockReport => SelectedReport.Kind == InventoryReportKind.CurrentStock;
    public bool IsLowAndOutOfStockReport => SelectedReport.Kind == InventoryReportKind.LowAndOutOfStock;
    public bool IsExpiredAndNearExpiryReport => SelectedReport.Kind == InventoryReportKind.ExpiredAndNearExpiry;
    public bool IsValuationReport => SelectedReport.Kind == InventoryReportKind.Valuation;
    public bool IsStockMovementsReport => SelectedReport.Kind == InventoryReportKind.StockMovements;
    public bool IsReconciliationReport => SelectedReport.Kind == InventoryReportKind.Reconciliation;

    // Contextual filter bar visibility
    public bool ShowSearchFilter => IsCurrentStockReport || IsLowAndOutOfStockReport || IsExpiredAndNearExpiryReport;
    public bool ShowCategoryFilter => IsCurrentStockReport || IsLowAndOutOfStockReport;
    public bool ShowExpiryWindowFilter => IsExpiredAndNearExpiryReport;
    public bool ShowMovementFilters => IsStockMovementsReport;
    public bool ShowFilterToolbar => ShowSearchFilter || ShowCategoryFilter || ShowExpiryWindowFilter || ShowMovementFilters;

    public string GeneratedTimestampDisplay => _generatedAt.HasValue
        ? $"Generated: {_generatedAt.Value:yyyy-MM-dd HH:mm:ss}  ·  {CurrentRowCount} row(s)"
        : "Not generated yet";

    public int CurrentRowCount => SelectedReport.Kind switch
    {
        InventoryReportKind.CurrentStock => CurrentStockRows.Count,
        InventoryReportKind.LowAndOutOfStock => LowAndOutOfStockRows.Count,
        InventoryReportKind.ExpiredAndNearExpiry => ExpiredAndNearExpiryRows.Count,
        InventoryReportKind.Valuation => ValuationRows.Count,
        InventoryReportKind.StockMovements => MovementHistoryRows.Count,
        InventoryReportKind.Reconciliation => ReconciliationRows.Count,
        _ => 0
    };

    public bool HasRows => CurrentRowCount > 0;
    public bool IsCurrentReportEmpty => !IsBusy && CurrentRowCount == 0;

    // Filter Properties
    public string SearchText { get => _searchText; set => SetProperty(ref _searchText, value); }

    public CategoryFilterOption SelectedCategoryFilter
    {
        get => _selectedCategoryFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedCategoryFilter, value) && _isInitialized && !_suppressAutoReload)
            {
                _ = GenerateSelectedReportAsync();
            }
        }
    }

    public MedicineFilterOption SelectedMedicineFilter
    {
        get => _selectedMedicineFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedMedicineFilter, value) && _isInitialized && !_suppressAutoReload)
            {
                _ = GenerateSelectedReportAsync();
            }
        }
    }

    public MovementTypeFilterOption SelectedMovementTypeFilter
    {
        get => _selectedMovementTypeFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedMovementTypeFilter, value) && _isInitialized && !_suppressAutoReload)
            {
                _ = GenerateSelectedReportAsync();
            }
        }
    }

    public ExpiryWindowOption SelectedExpiryWindow
    {
        get => _selectedExpiryWindow;
        set
        {
            if (value is not null && SetProperty(ref _selectedExpiryWindow, value) && _isInitialized && !_suppressAutoReload)
            {
                _ = GenerateSelectedReportAsync();
            }
        }
    }

    public DateTime? FromDate { get => _fromDate; set => SetProperty(ref _fromDate, value); }
    public DateTime? ToDate { get => _toDate; set => SetProperty(ref _toDate, value); }

    // Dynamic 4-Card Summary Strip
    public string SummaryCard1Label { get => _summaryCard1Label; private set => SetProperty(ref _summaryCard1Label, value); }
    public string SummaryCard1Value { get => _summaryCard1Value; private set => SetProperty(ref _summaryCard1Value, value); }
    public string SummaryCard1Caption { get => _summaryCard1Caption; private set => SetProperty(ref _summaryCard1Caption, value); }

    public string SummaryCard2Label { get => _summaryCard2Label; private set => SetProperty(ref _summaryCard2Label, value); }
    public string SummaryCard2Value { get => _summaryCard2Value; private set => SetProperty(ref _summaryCard2Value, value); }
    public string SummaryCard2Caption { get => _summaryCard2Caption; private set => SetProperty(ref _summaryCard2Caption, value); }

    public string SummaryCard3Label { get => _summaryCard3Label; private set => SetProperty(ref _summaryCard3Label, value); }
    public string SummaryCard3Value { get => _summaryCard3Value; private set => SetProperty(ref _summaryCard3Value, value); }
    public string SummaryCard3Caption { get => _summaryCard3Caption; private set => SetProperty(ref _summaryCard3Caption, value); }

    public string SummaryCard4Label { get => _summaryCard4Label; private set => SetProperty(ref _summaryCard4Label, value); }
    public string SummaryCard4Value { get => _summaryCard4Value; private set => SetProperty(ref _summaryCard4Value, value); }
    public string SummaryCard4Caption { get => _summaryCard4Caption; private set => SetProperty(ref _summaryCard4Caption, value); }

    public string LoadingMessage { get => _loadingMessage; private set => SetProperty(ref _loadingMessage, value); }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string SuccessMessage
    {
        get => _successMessage;
        private set
        {
            if (SetProperty(ref _successMessage, value))
            {
                OnPropertyChanged(nameof(HasSuccess));
            }
        }
    }

    public bool HasSuccess => !string.IsNullOrWhiteSpace(SuccessMessage);

    public ICommand GenerateReportCommand => _generateReportCommand;
    public ICommand ExportCsvCommand => _exportCsvCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;

    public async Task InitializeAsync()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        await LoadLookupsAndGenerateAsync();
    }

    public async Task LoadLookupsAndGenerateAsync()
    {
        ClearMessages();
        int requestVersion = ++_loadGeneration;
        SetBusy(true, "Loading report filters...");

        try
        {
            await LoadFilterLookupsCoreAsync();
            await GenerateSelectedReportCoreAsync(requestVersion, CancellationToken.None);
        }
        catch (Exception ex)
        {
            if (requestVersion == _loadGeneration)
            {
                ErrorMessage = ex.Message;
            }
        }
        finally
        {
            if (requestVersion == _loadGeneration)
            {
                SetBusy(false);
            }
        }
    }

    public async Task GenerateSelectedReportAsync()
    {
        ClearMessages();

        if (IsStockMovementsReport && FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
        {
            ErrorMessage = "From Date cannot be later than To Date.";
            return;
        }

        _activeLoadCts?.Cancel();
        _activeLoadCts?.Dispose();
        CancellationTokenSource cts = new();
        _activeLoadCts = cts;
        int requestVersion = ++_loadGeneration;

        SetBusy(true, $"Generating {SelectedReport.Title}...");

        try
        {
            await GenerateSelectedReportCoreAsync(requestVersion, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer report selection or filter request.
        }
        catch (Exception ex)
        {
            if (requestVersion == _loadGeneration)
            {
                ErrorMessage = ex.Message;
            }
        }
        finally
        {
            if (requestVersion == _loadGeneration)
            {
                SetBusy(false);
            }
        }
    }

    /// <summary>
    /// Exports the currently previewed report to a CSV file at <paramref name="filePath"/>.
    /// </summary>
    public async Task ExportCurrentReportToCsvAsync(string filePath, CancellationToken cancellationToken = default)
    {
        (IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string?>> rows) = BuildCsvPayload();
        await _csvExportService.ExportAsync(filePath, headers, rows, cancellationToken).ConfigureAwait(false);
    }

    private async Task ExportInteractiveAsync()
    {
        ClearMessages();

        if (CurrentRowCount == 0)
        {
            ErrorMessage = "There are no rows in the current report preview to export.";
            return;
        }

        string defaultName = $"MediCarePharmacy_{SelectedReport.FileSlug}_{DateTime.Now:yyyyMMdd_HHmm}.csv";
        string? filePath = _exportDialogService.ShowSaveCsvDialog(defaultName);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        SetBusy(true, "Exporting report to CSV...");
        try
        {
            await ExportCurrentReportToCsvAsync(filePath);
            SuccessMessage = $"Exported {CurrentRowCount} row(s) to '{filePath}'.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to export CSV: {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ClearFiltersAsync()
    {
        _suppressAutoReload = true;
        try
        {
            SearchText = string.Empty;
            SelectedCategoryFilter = CategoryFilters[0];
            SelectedMedicineFilter = MedicineFilters[0];
            SelectedMovementTypeFilter = MovementTypeFilters[0];
            SelectedExpiryWindow = ExpiryWindowOptions[1];
            FromDate = null;
            ToDate = null;
        }
        finally
        {
            _suppressAutoReload = false;
        }

        await GenerateSelectedReportAsync();
    }

    private async Task LoadFilterLookupsCoreAsync()
    {
        IReadOnlyList<MedicineCategory> categories = await _categoryService.GetAllAsync(includeInactive: false);
        IReadOnlyList<MedicineLookupItem> medicines = await _medicineService.SearchAsync(isActiveFilter: null);

        _suppressAutoReload = true;
        try
        {
            CategoryFilters.Clear();
            CategoryFilters.Add(new CategoryFilterOption(null, "All Categories"));
            foreach (MedicineCategory cat in categories)
            {
                CategoryFilters.Add(new CategoryFilterOption(cat.CategoryId, cat.CategoryName));
            }
            SelectedCategoryFilter = CategoryFilters[0];

            MedicineFilters.Clear();
            MedicineFilters.Add(new MedicineFilterOption(null, "All Medicines"));
            foreach (MedicineLookupItem med in medicines)
            {
                MedicineFilters.Add(new MedicineFilterOption(med.MedicineId, $"{med.MedicineCode} · {med.BrandName}"));
            }
            SelectedMedicineFilter = MedicineFilters[0];
        }
        finally
        {
            _suppressAutoReload = false;
        }
    }

    private async Task GenerateSelectedReportCoreAsync(int requestVersion, CancellationToken cancellationToken)
    {
        switch (SelectedReport.Kind)
        {
            case InventoryReportKind.CurrentStock:
                await LoadCurrentStockReportAsync(requestVersion, cancellationToken);
                break;
            case InventoryReportKind.LowAndOutOfStock:
                await LoadLowAndOutOfStockReportAsync(requestVersion, cancellationToken);
                break;
            case InventoryReportKind.ExpiredAndNearExpiry:
                await LoadExpiredAndNearExpiryReportAsync(requestVersion, cancellationToken);
                break;
            case InventoryReportKind.Valuation:
                await LoadValuationReportAsync(requestVersion, cancellationToken);
                break;
            case InventoryReportKind.StockMovements:
                await LoadStockMovementReportAsync(requestVersion, cancellationToken);
                break;
            case InventoryReportKind.Reconciliation:
                await LoadReconciliationReportAsync(requestVersion, cancellationToken);
                break;
        }

        if (requestVersion != _loadGeneration || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        _generatedAt = DateTime.Now;
        NotifyRowsChanged();
    }

    private async Task LoadCurrentStockReportAsync(int requestVersion, CancellationToken cancellationToken)
    {
        IReadOnlyList<InventoryOverviewItem> rows = await _reportService.GetInventoryOverviewAsync(
            searchTerm: SearchText,
            categoryId: SelectedCategoryFilter.CategoryId,
            statusFilter: InventoryStockStatusFilter.All,
            cancellationToken: cancellationToken);

        if (requestVersion != _loadGeneration || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        ReplaceCollection(CurrentStockRows, rows);

        int totalPhysical = rows.Sum(r => r.TotalPhysicalQuantity);
        int totalSellable = rows.Sum(r => r.SellableQuantity);
        int totalNonSellable = rows.Sum(r => r.NonSellableQuantity);

        SetSummaryCards(
            "Active Medicines", rows.Count.ToString("N0"), "Matching filter criteria",
            "Total Physical Units", totalPhysical.ToString("N0"), "All batches on hand",
            "Total Sellable Units", totalSellable.ToString("N0"), "Unexpired & active only",
            "Non-Sellable Units", totalNonSellable.ToString("N0"), "Expired + inactive batches");
    }

    private async Task LoadLowAndOutOfStockReportAsync(int requestVersion, CancellationToken cancellationToken)
    {
        IReadOnlyList<StockLevelAlertItem> outOfStock = await _reportService.GetOutOfStockMedicinesAsync(
            searchTerm: SearchText,
            categoryId: SelectedCategoryFilter.CategoryId,
            cancellationToken: cancellationToken);

        IReadOnlyList<StockLevelAlertItem> lowStock = await _reportService.GetLowStockMedicinesAsync(
            searchTerm: SearchText,
            categoryId: SelectedCategoryFilter.CategoryId,
            cancellationToken: cancellationToken);

        if (requestVersion != _loadGeneration || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        List<StockLevelAlertItem> combined = outOfStock.Concat(lowStock).ToList();
        ReplaceCollection(LowAndOutOfStockRows, combined);

        int totalShortage = combined.Sum(r => r.ShortageBelowReorder);

        SetSummaryCards(
            "Total Reorder Alerts", combined.Count.ToString("N0"), "Out-of-stock + low-stock",
            "Out-of-Stock", outOfStock.Count.ToString("N0"), "0 sellable units",
            "Low-Stock", lowStock.Count.ToString("N0"), "At or below reorder level",
            "Total Units Short", totalShortage.ToString("N0"), "Units needed to reach reorder");
    }

    private async Task LoadExpiredAndNearExpiryReportAsync(int requestVersion, CancellationToken cancellationToken)
    {
        IReadOnlyList<BatchExpiryAlertItem> expired = await _reportService.GetExpiredBatchesAsync(
            searchTerm: SearchText,
            disposalFilter: ExpiredBatchFilter.All,
            cancellationToken: cancellationToken);

        IReadOnlyList<BatchExpiryAlertItem> expiringSoon = await _reportService.GetExpiringSoonBatchesAsync(
            withinDays: SelectedExpiryWindow.Days,
            searchTerm: SearchText,
            cancellationToken: cancellationToken);

        if (requestVersion != _loadGeneration || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        List<BatchExpiryAlertItem> combined = expired.Concat(expiringSoon).ToList();
        ReplaceCollection(ExpiredAndNearExpiryRows, combined);

        int expiredWithStock = expired.Count(b => b.CanDispose);
        decimal expiredRiskLkr = expired.Where(b => b.CanDispose).Sum(b => b.StockCostAtRiskLkr);
        decimal soonRiskLkr = expiringSoon.Sum(b => b.StockCostAtRiskLkr);

        SetSummaryCards(
            "Expired (Stock Left)", expiredWithStock.ToString("N0"), $"{expired.Count(b => b.IsDisposed)} already disposed",
            $"Expiring ≤ {SelectedExpiryWindow.Days}d", expiringSoon.Count.ToString("N0"), $"{expiringSoon.Sum(b => b.AvailableQuantity):N0} units",
            "Expired Cost Risk", $"LKR {expiredRiskLkr:N2}", "Acquisition cost of expired stock",
            "Near-Expiry Cost Risk", $"LKR {soonRiskLkr:N2}", $"Within next {SelectedExpiryWindow.Days} days");
    }

    private async Task LoadValuationReportAsync(int requestVersion, CancellationToken cancellationToken)
    {
        IReadOnlyList<InventoryValuationItem> rows = await _reportService.GetInventoryValuationAsync(cancellationToken);

        if (requestVersion != _loadGeneration || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        ReplaceCollection(ValuationRows, rows);

        decimal physicalCost = rows.Sum(r => r.PhysicalAcquisitionCostLkr);
        decimal sellableCost = rows.Sum(r => r.SellableAcquisitionCostLkr);
        decimal nonSellableCost = rows.Sum(r => r.NonSellableAcquisitionCostLkr);
        decimal sellableRetail = rows.Sum(r => r.SellableRetailValueLkr);
        decimal sellableMargin = rows.Sum(r => r.PotentialSellableMarginLkr);

        SetSummaryCards(
            "Physical Acq. Value", $"LKR {physicalCost:N2}", $"{rows.Sum(r => r.PhysicalUnits):N0} total physical units",
            "Sellable Acq. Value", $"LKR {sellableCost:N2}", $"{rows.Sum(r => r.SellableUnits):N0} unexpired active units",
            "Non-Sellable Cost", $"LKR {nonSellableCost:N2}", $"{rows.Sum(r => r.NonSellableUnits):N0} expired/inactive units",
            "Sellable Retail Value", $"LKR {sellableRetail:N2}", $"Potential margin: LKR {sellableMargin:N2}");
    }

    private async Task LoadStockMovementReportAsync(int requestVersion, CancellationToken cancellationToken)
    {
        IReadOnlyList<StockMovementHistoryItem> rows = await _reportService.GetMovementHistoryAsync(
            batchId: null,
            medicineId: SelectedMedicineFilter.MedicineId,
            movementType: SelectedMovementTypeFilter.MovementType,
            fromDate: FromDate,
            toDate: ToDate,
            limit: 1000,
            cancellationToken: cancellationToken);

        if (requestVersion != _loadGeneration || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        ReplaceCollection(MovementHistoryRows, rows);

        int unitsIn = rows.Where(r => r.QuantityChange > 0).Sum(r => r.QuantityChange);
        int unitsOut = rows.Where(r => r.QuantityChange < 0).Sum(r => Math.Abs(r.QuantityChange));
        int net = unitsIn - unitsOut;

        SetSummaryCards(
            "Movements Logged", rows.Count.ToString("N0"), "Read-only audit rows",
            "Units In (+)", $"+{unitsIn:N0}", "Opening, purchase, return, adj-in",
            "Units Out (-)", $"-{unitsOut:N0}", "Sales, adj-out, expiry disposal",
            "Net Change", net > 0 ? $"+{net:N0}" : net.ToString("N0"), "Across selected period");
    }

    private async Task LoadReconciliationReportAsync(int requestVersion, CancellationToken cancellationToken)
    {
        IReadOnlyList<StockReconciliationItem> rows = await _reportService.GetLedgerReconciliationAsync(cancellationToken);

        if (requestVersion != _loadGeneration || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        ReplaceCollection(ReconciliationRows, rows);

        int reconciled = rows.Count(r => r.IsReconciled);
        int discrepancies = rows.Count - reconciled;
        int totalBatchQty = rows.Sum(r => r.BatchAvailableQuantity);
        int totalLedgerQty = rows.Sum(r => r.LedgerNetQuantity);

        SetSummaryCards(
            "Batches Audited", rows.Count.ToString("N0"), "All medicine_batches rows",
            "Reconciled (0 Var)", reconciled.ToString("N0"), "Exact ledger match",
            "Discrepancies", discrepancies.ToString("N0"), discrepancies == 0 ? "Integrity verified" : "Action required",
            "Batch vs. Ledger Qty", $"{totalBatchQty:N0} / {totalLedgerQty:N0}", $"Net variance: {totalBatchQty - totalLedgerQty}");
    }

    private (IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows) BuildCsvPayload()
    {
        CultureInfo inv = CultureInfo.InvariantCulture;

        return SelectedReport.Kind switch
        {
            InventoryReportKind.CurrentStock => (
                new[] { "Medicine Code", "Medicine", "Category", "Unit", "Reorder Level", "Physical Stock", "Sellable Stock", "Expired Stock", "Inactive Batch Stock", "Batches", "Status" },
                CurrentStockRows.Select(r => (IReadOnlyList<string?>)new[]
                {
                    r.MedicineCode, r.MedicineDisplayName, r.CategoryName, r.UnitOfMeasure,
                    r.ReorderLevel.ToString(inv), r.TotalPhysicalQuantity.ToString(inv), r.SellableQuantity.ToString(inv),
                    r.ExpiredQuantity.ToString(inv), r.InactiveBatchQuantity.ToString(inv),
                    r.TotalBatchCount.ToString(inv), r.StockStatusLabel
                }).ToList()),

            InventoryReportKind.LowAndOutOfStock => (
                new[] { "Medicine Code", "Medicine", "Category", "Reorder Level", "Sellable Stock", "Physical Stock", "Non-Sellable Stock", "Shortage Below Reorder", "Status" },
                LowAndOutOfStockRows.Select(r => (IReadOnlyList<string?>)new[]
                {
                    r.MedicineCode, r.MedicineDisplayName, r.CategoryName,
                    r.ReorderLevel.ToString(inv), r.SellableQuantity.ToString(inv),
                    r.TotalPhysicalQuantity.ToString(inv), r.NonSellableQuantity.ToString(inv),
                    r.ShortageBelowReorder.ToString(inv), r.StatusLabel
                }).ToList()),

            InventoryReportKind.ExpiredAndNearExpiry => (
                new[] { "Medicine Code", "Medicine", "Batch Number", "Supplier", "Expiry Date", "Days Remaining", "Available Qty", "Unit Cost (LKR)", "Cost at Risk (LKR)", "Status" },
                ExpiredAndNearExpiryRows.Select(r => (IReadOnlyList<string?>)new[]
                {
                    r.MedicineCode, r.MedicineDisplayName, r.BatchNumber, r.SupplierName,
                    r.ExpiryDateDisplay, r.DaysRemaining.ToString(inv), r.AvailableQuantity.ToString(inv),
                    r.UnitCostLkr.ToString("F2", inv), r.StockCostAtRiskLkr.ToString("F2", inv), r.StatusLabel
                }).ToList()),

            InventoryReportKind.Valuation => (
                new[] { "Category", "Active Medicines", "Sellable Batches", "Physical Units", "Physical Acquisition Cost (LKR)", "Sellable Units", "Sellable Acquisition Cost (LKR)", "Non-Sellable Units", "Non-Sellable Acquisition Cost (LKR)", "Sellable Retail Value (LKR)", "Potential Sellable Margin (LKR)" },
                ValuationRows.Select(r => (IReadOnlyList<string?>)new[]
                {
                    r.CategoryName, r.ActiveMedicines.ToString(inv), r.SellableBatches.ToString(inv),
                    r.PhysicalUnits.ToString(inv), r.PhysicalAcquisitionCostLkr.ToString("F2", inv),
                    r.SellableUnits.ToString(inv), r.SellableAcquisitionCostLkr.ToString("F2", inv),
                    r.NonSellableUnits.ToString(inv), r.NonSellableAcquisitionCostLkr.ToString("F2", inv),
                    r.SellableRetailValueLkr.ToString("F2", inv), r.PotentialSellableMarginLkr.ToString("F2", inv)
                }).ToList()),

            InventoryReportKind.StockMovements => (
                new[] { "Movement ID", "Date & Time", "Medicine Code", "Medicine", "Batch Number", "Movement Type", "Qty Before", "Qty Change", "Qty After", "Reference / Reason", "Responsible User" },
                MovementHistoryRows.Select(r => (IReadOnlyList<string?>)new[]
                {
                    r.MovementId.ToString(inv), r.MovementDateDisplay, r.MedicineCode, r.MedicineName,
                    r.BatchNumber, r.MovementType.ToDbValue(), r.QuantityBefore.ToString(inv),
                    r.QuantityChange.ToString(inv), r.QuantityAfter.ToString(inv),
                    r.ReferenceAndReasonDisplay, r.ResponsibleUserDisplay
                }).ToList()),

            _ => (
                new[] { "Batch ID", "Medicine Code", "Batch Number", "Batch Available Qty", "Ledger Net Qty", "Variance", "Status" },
                ReconciliationRows.Select(r => (IReadOnlyList<string?>)new[]
                {
                    r.BatchId.ToString(inv), r.MedicineCode, r.BatchNumber,
                    r.BatchAvailableQuantity.ToString(inv), r.LedgerNetQuantity.ToString(inv),
                    r.Variance.ToString(inv), r.StatusLabel
                }).ToList())
        };
    }

    private void SetSummaryCards(
        string l1, string v1, string c1,
        string l2, string v2, string c2,
        string l3, string v3, string c3,
        string l4, string v4, string c4)
    {
        SummaryCard1Label = l1; SummaryCard1Value = v1; SummaryCard1Caption = c1;
        SummaryCard2Label = l2; SummaryCard2Value = v2; SummaryCard2Caption = c2;
        SummaryCard3Label = l3; SummaryCard3Value = v3; SummaryCard3Caption = c3;
        SummaryCard4Label = l4; SummaryCard4Value = v4; SummaryCard4Caption = c4;
    }

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> source)
    {
        target.Clear();
        foreach (T item in source)
        {
            target.Add(item);
        }
    }

    private void NotifyReportSelectionChanged()
    {
        OnPropertyChanged(nameof(IsCurrentStockReport));
        OnPropertyChanged(nameof(IsLowAndOutOfStockReport));
        OnPropertyChanged(nameof(IsExpiredAndNearExpiryReport));
        OnPropertyChanged(nameof(IsValuationReport));
        OnPropertyChanged(nameof(IsStockMovementsReport));
        OnPropertyChanged(nameof(IsReconciliationReport));
        OnPropertyChanged(nameof(ShowSearchFilter));
        OnPropertyChanged(nameof(ShowCategoryFilter));
        OnPropertyChanged(nameof(ShowExpiryWindowFilter));
        OnPropertyChanged(nameof(ShowMovementFilters));
        OnPropertyChanged(nameof(ShowFilterToolbar));
        NotifyRowsChanged();
    }

    private void NotifyRowsChanged()
    {
        OnPropertyChanged(nameof(CurrentRowCount));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(IsCurrentReportEmpty));
        OnPropertyChanged(nameof(GeneratedTimestampDisplay));
        _exportCsvCommand.RaiseCanExecuteChanged();
    }

    private void SetBusy(bool busy, string? message = null)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            LoadingMessage = message;
        }

        IsBusy = busy;
        NotifyRowsChanged();
        _generateReportCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
    }

    private void ClearMessages()
    {
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;
    }
}
