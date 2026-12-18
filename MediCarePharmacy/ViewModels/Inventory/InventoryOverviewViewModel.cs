using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.ViewModels.Inventory;

public sealed record InventoryStatusFilterOption(InventoryStockStatusFilter Filter, string DisplayName);

/// <summary>
/// Full MVVM ViewModel for the Inventory Management Overview screen.
/// Displays dynamic KPI summary cards, medicine-level aggregate inventory (distinguishing physical vs. sellable stock),
/// batch-level detail drill-down, and authorized atomic stock adjustments.
/// </summary>
public sealed class InventoryOverviewViewModel : BaseViewModel
{
    private readonly IInventoryReportService _reportService;
    private readonly IMedicineCategoryService _categoryService;
    private readonly IMedicineBatchService _batchService;
    private readonly IInventoryStockService _stockService;
    private readonly IStockAdjustmentDialogService _adjustmentDialogService;
    private readonly IDialogService _dialogService;
    private readonly IInventoryAuthorizationProvider _authorizationProvider;

    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _searchCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;
    private readonly RelayCommand _adjustBatchStockCommand;

    private bool _isInitialized;
    private bool _suppressAutoFilter;
    private InventoryOverviewMetrics _metrics = new(0, 0, 0, 0, 0, 0, 0);
    private string _searchText = string.Empty;
    private CategoryFilterOption _selectedCategoryFilter;
    private InventoryStatusFilterOption _selectedStatusFilter;
    private InventoryOverviewItem? _selectedMedicine;
    private bool _isLoadingDrillDown;
    private string _loadingMessage = "Loading inventory overview...";
    private string _errorMessage = string.Empty;
    private string _successMessage = string.Empty;
    private string _recordsSummary = "0 medicines";

    public InventoryOverviewViewModel(
        IInventoryReportService reportService,
        IMedicineCategoryService categoryService,
        IMedicineBatchService batchService,
        IInventoryStockService stockService,
        IStockAdjustmentDialogService adjustmentDialogService,
        IDialogService dialogService,
        IInventoryAuthorizationProvider authorizationProvider)
    {
        _reportService = reportService ?? throw new ArgumentNullException(nameof(reportService));
        _categoryService = categoryService ?? throw new ArgumentNullException(nameof(categoryService));
        _batchService = batchService ?? throw new ArgumentNullException(nameof(batchService));
        _stockService = stockService ?? throw new ArgumentNullException(nameof(stockService));
        _adjustmentDialogService = adjustmentDialogService ?? throw new ArgumentNullException(nameof(adjustmentDialogService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _authorizationProvider = authorizationProvider ?? throw new ArgumentNullException(nameof(authorizationProvider));

        PageTitle = "Inventory Overview";
        PageSubtitle = "Aggregate medicine stock derived live from medicine_batches, distinguishing physical stock from sellable stock.";

        InventoryItems = new ObservableCollection<InventoryOverviewItem>();
        SelectedMedicineBatches = new ObservableCollection<BatchInventoryItem>();
        CategoryFilters = new ObservableCollection<CategoryFilterOption>
        {
            new(null, "All Categories")
        };
        StatusFilters = new ObservableCollection<InventoryStatusFilterOption>
        {
            new(InventoryStockStatusFilter.All, "All Stock Statuses"),
            new(InventoryStockStatusFilter.InStock, "In Stock"),
            new(InventoryStockStatusFilter.LowStock, "Low Stock"),
            new(InventoryStockStatusFilter.OutOfStock, "Out of Stock")
        };

        _selectedCategoryFilter = CategoryFilters[0];
        _selectedStatusFilter = StatusFilters[0];

        _refreshCommand = new AsyncRelayCommand(RefreshAllAsync, () => !IsBusy);
        _searchCommand = new AsyncRelayCommand(LoadOverviewAsync, () => !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(ClearFiltersAsync, () => !IsBusy);
        _adjustBatchStockCommand = new RelayCommand(
            param => _ = AdjustBatchStockAsync(param as BatchInventoryItem),
            param => !IsBusy && CanAdjustStock && param is BatchInventoryItem);
    }

    public event EventHandler? StockAdjusted;

    public ObservableCollection<InventoryOverviewItem> InventoryItems { get; }

    public ObservableCollection<BatchInventoryItem> SelectedMedicineBatches { get; }

    public ObservableCollection<CategoryFilterOption> CategoryFilters { get; }

    public ObservableCollection<InventoryStatusFilterOption> StatusFilters { get; }

    public bool CanAdjustStock =>
        _authorizationProvider.IsAuthenticated
        && _authorizationProvider.CanAdjustStock
        && _authorizationProvider.CurrentUserId is > 0;

    public bool IsReadOnlyMode => !CanAdjustStock;

    public string AuthorizationNotice => _authorizationProvider.IsAuthenticated && !CanAdjustStock
        ? $"Role '{_authorizationProvider.CurrentRoleName ?? "Unknown"}' can monitor stock levels in read-only mode, but stock adjustments require stock adjustment permission."
        : _authorizationProvider.AccessDeniedMessage;

    // KPI Cards
    public int TotalActiveMedicines => _metrics.TotalActiveMedicines;
    public int TotalSellableUnits => _metrics.TotalSellableUnits;
    public string PhysicalVsNonSellableCaption =>
        $"{_metrics.TotalPhysicalUnits:N0} physical · {_metrics.TotalExpiredUnits:N0} expired · {_metrics.TotalInactiveBatchUnits:N0} inactive";
    public int LowStockMedicineCount => _metrics.LowStockMedicineCount;
    public int OutOfStockMedicineCount => _metrics.OutOfStockMedicineCount;

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public CategoryFilterOption SelectedCategoryFilter
    {
        get => _selectedCategoryFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedCategoryFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadOverviewAsync();
            }
        }
    }

    public InventoryStatusFilterOption SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedStatusFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadOverviewAsync();
            }
        }
    }

    public InventoryOverviewItem? SelectedMedicine
    {
        get => _selectedMedicine;
        set
        {
            if (SetProperty(ref _selectedMedicine, value))
            {
                NotifyDrillDownHeaders();
                _ = LoadSelectedMedicineBatchesAsync(value);
            }
        }
    }

    public bool HasSelectedMedicine => SelectedMedicine is not null;

    public string DrillDownHeader => SelectedMedicine is null
        ? "Batch-Level Detail Drill-Down"
        : $"Batch Breakdown — {SelectedMedicine.MedicineCode} · {SelectedMedicine.MedicineDisplayName}";

    public string DrillDownSummary => SelectedMedicine is null
        ? "Select any medicine row above to inspect its individual batches, expiry dates, and adjust stock."
        : $"Physical: {SelectedMedicine.TotalPhysicalQuantity:N0}  ·  Sellable: {SelectedMedicine.SellableQuantity:N0}  ·  Expired: {SelectedMedicine.ExpiredQuantity:N0}  ·  Inactive Batches: {SelectedMedicine.InactiveBatchQuantity:N0}";

    public bool HasDrillDownBatches => SelectedMedicineBatches.Count > 0;

    public bool ShowDrillDownEmpty => !_isLoadingDrillDown && SelectedMedicineBatches.Count == 0;

    public string DrillDownEmptyTitle => SelectedMedicine is null
        ? "No Medicine Selected"
        : "No Batches Found for This Medicine";

    public string DrillDownEmptyDescription => SelectedMedicine is null
        ? "Click a medicine in the table above to inspect its batch-level stock breakdown."
        : "This medicine currently has no physical batches in medicine_batches.";

    public string LoadingMessage
    {
        get => _loadingMessage;
        private set => SetProperty(ref _loadingMessage, value);
    }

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

    public bool IsEmpty => !IsBusy && InventoryItems.Count == 0;

    public bool HasItems => InventoryItems.Count > 0;

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) ||
        SelectedCategoryFilter.CategoryId.HasValue ||
        SelectedStatusFilter.Filter != InventoryStockStatusFilter.All;

    public string EmptyStateTitle => HasActiveFilters
        ? "No Matching Inventory Records"
        : "No Active Medicines in Inventory";

    public string EmptyStateDescription => HasActiveFilters
        ? "No medicines matched your current search or filter criteria. Clear filters to view inventory."
        : "Active medicines will appear here alongside their batch-derived physical and sellable stock.";

    public string EmptyStateActionText => HasActiveFilters ? "Clear Filters" : string.Empty;

    public string RecordsSummary
    {
        get => _recordsSummary;
        private set => SetProperty(ref _recordsSummary, value);
    }

    public ICommand RefreshCommand => _refreshCommand;
    public ICommand SearchCommand => _searchCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;
    public ICommand AdjustBatchStockCommand => _adjustBatchStockCommand;

    public async Task InitializeAsync()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        await RefreshAllAsync();
    }

    public async Task RefreshAllAsync()
    {
        ClearMessages();
        SetBusy(true, "Loading inventory overview...");

        try
        {
            await LoadCategoriesCoreAsync();
            await LoadOverviewCoreAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task LoadOverviewAsync()
    {
        ClearMessages();
        SetBusy(true, "Updating inventory overview...");

        try
        {
            await LoadOverviewCoreAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ClearFiltersAsync()
    {
        _suppressAutoFilter = true;
        try
        {
            SearchText = string.Empty;
            SelectedCategoryFilter = CategoryFilters[0];
            SelectedStatusFilter = StatusFilters[0];
        }
        finally
        {
            _suppressAutoFilter = false;
        }

        await LoadOverviewAsync();
    }

    private async Task AdjustBatchStockAsync(BatchInventoryItem? batch)
    {
        if (batch is null)
        {
            return;
        }

        ClearMessages();

        if (!CanAdjustStock)
        {
            ErrorMessage = AuthorizationNotice;
            return;
        }

        bool applied = _adjustmentDialogService.ShowStockAdjustmentDialog(
            _stockService,
            _dialogService,
            _authorizationProvider,
            batch);

        if (applied)
        {
            await LoadOverviewAsync();
            SuccessMessage = $"Stock adjustment recorded for batch '{batch.BatchNumber}' and reconciled in stock_movements.";
            StockAdjusted?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task LoadCategoriesCoreAsync()
    {
        uint? previousCategoryId = SelectedCategoryFilter.CategoryId;
        IReadOnlyList<MedicineCategory> categories = await _categoryService.GetAllAsync(includeInactive: false);

        _suppressAutoFilter = true;
        try
        {
            CategoryFilters.Clear();
            CategoryFilters.Add(new CategoryFilterOption(null, "All Categories"));
            foreach (MedicineCategory category in categories)
            {
                CategoryFilters.Add(new CategoryFilterOption(category.CategoryId, category.CategoryName));
            }

            SelectedCategoryFilter = CategoryFilters.FirstOrDefault(c => c.CategoryId == previousCategoryId)
                ?? CategoryFilters[0];
        }
        finally
        {
            _suppressAutoFilter = false;
        }
    }

    private async Task LoadOverviewCoreAsync()
    {
        uint? previousSelectedMedicineId = SelectedMedicine?.MedicineId;

        _metrics = await _reportService.GetInventoryOverviewMetricsAsync();
        NotifyMetricsChanged();

        IReadOnlyList<InventoryOverviewItem> items = await _reportService.GetInventoryOverviewAsync(
            searchTerm: SearchText,
            categoryId: SelectedCategoryFilter.CategoryId,
            statusFilter: SelectedStatusFilter.Filter);

        InventoryItems.Clear();
        foreach (InventoryOverviewItem item in items)
        {
            InventoryItems.Add(item);
        }

        RecordsSummary = items.Count == 1
            ? "1 medicine"
            : $"{items.Count} medicines";

        InventoryOverviewItem? toSelect = previousSelectedMedicineId.HasValue
            ? InventoryItems.FirstOrDefault(i => i.MedicineId == previousSelectedMedicineId.Value)
            : InventoryItems.FirstOrDefault();

        _selectedMedicine = toSelect;
        OnPropertyChanged(nameof(SelectedMedicine));
        NotifyDrillDownHeaders();
        await LoadSelectedMedicineBatchesAsync(toSelect);
        NotifyListStateChanged();
    }

    private async Task LoadSelectedMedicineBatchesAsync(InventoryOverviewItem? medicine)
    {
        _isLoadingDrillDown = true;
        SelectedMedicineBatches.Clear();
        NotifyDrillDownHeaders();

        try
        {
            if (medicine is null)
            {
                return;
            }

            IReadOnlyList<BatchInventoryItem> batches = await _batchService.SearchBatchesAsync(
                medicineId: medicine.MedicineId,
                statusFilter: BatchStatusFilter.All);

            foreach (BatchInventoryItem batch in batches)
            {
                SelectedMedicineBatches.Add(batch);
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            _isLoadingDrillDown = false;
            NotifyDrillDownHeaders();
        }
    }

    private void NotifyMetricsChanged()
    {
        OnPropertyChanged(nameof(TotalActiveMedicines));
        OnPropertyChanged(nameof(TotalSellableUnits));
        OnPropertyChanged(nameof(PhysicalVsNonSellableCaption));
        OnPropertyChanged(nameof(LowStockMedicineCount));
        OnPropertyChanged(nameof(OutOfStockMedicineCount));
    }

    private void NotifyDrillDownHeaders()
    {
        OnPropertyChanged(nameof(HasSelectedMedicine));
        OnPropertyChanged(nameof(DrillDownHeader));
        OnPropertyChanged(nameof(DrillDownSummary));
        OnPropertyChanged(nameof(HasDrillDownBatches));
        OnPropertyChanged(nameof(ShowDrillDownEmpty));
        OnPropertyChanged(nameof(DrillDownEmptyTitle));
        OnPropertyChanged(nameof(DrillDownEmptyDescription));
    }

    private void SetBusy(bool busy, string? message = null)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            LoadingMessage = message;
        }

        IsBusy = busy;
        NotifyListStateChanged();
        RaiseAllCommandsCanExecuteChanged();
    }

    private void ClearMessages()
    {
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;
    }

    private void NotifyListStateChanged()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
        OnPropertyChanged(nameof(EmptyStateActionText));
    }

    private void RaiseAllCommandsCanExecuteChanged()
    {
        _refreshCommand.RaiseCanExecuteChanged();
        _searchCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
        _adjustBatchStockCommand.RaiseCanExecuteChanged();
    }
}
