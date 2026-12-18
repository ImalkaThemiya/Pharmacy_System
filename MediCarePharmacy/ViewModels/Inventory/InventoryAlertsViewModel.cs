using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.ViewModels.Inventory;

public sealed record ExpiryWindowOption(int Days, string DisplayName, string ShortBadge);

public sealed record ExpiredDisposalFilterOption(ExpiredBatchFilter Filter, string DisplayName);

/// <summary>
/// Full MVVM ViewModel for Expiry Management &amp; Low-Stock Alerts with 4 dedicated alert views:
/// Expired Batches, Batches Expiring Soon (7/30/60/90d), Low-Stock Medicines, and Out-of-Stock Medicines.
/// Never auto-deletes or auto-disposes expired stock; disposal uses the authorized StockAdjustmentDialog workflow.
/// </summary>
public sealed class InventoryAlertsViewModel : BaseViewModel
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
    private readonly RelayCommand _selectTabCommand;
    private readonly RelayCommand _disposeExpiredBatchCommand;

    private bool _isInitialized;
    private bool _suppressAutoFilter;
    private string _activeAlertTab = "Expired";
    private InventoryAlertSummary _summary = new(0, 0, 0, 0m, 0, 30, 0, 0, 0m, 0, 0);

    private string _searchText = string.Empty;
    private ExpiryWindowOption _selectedExpiryWindow;
    private ExpiredDisposalFilterOption _selectedDisposalFilter;
    private CategoryFilterOption _selectedCategoryFilter;

    private string _loadingMessage = "Loading inventory alerts...";
    private string _errorMessage = string.Empty;
    private string _successMessage = string.Empty;

    public InventoryAlertsViewModel(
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

        PageTitle = "Expiry & Stock Alerts";
        PageSubtitle = "Monitor expired batches, upcoming expiry windows (7/30/60/90 days), low-stock medicines, and out-of-stock items.";

        ExpiredBatches = new ObservableCollection<BatchExpiryAlertItem>();
        ExpiringSoonBatches = new ObservableCollection<BatchExpiryAlertItem>();
        LowStockMedicines = new ObservableCollection<StockLevelAlertItem>();
        OutOfStockMedicines = new ObservableCollection<StockLevelAlertItem>();

        ExpiryWindowOptions = new ObservableCollection<ExpiryWindowOption>
        {
            new(7, "Next 7 Days", "7d"),
            new(30, "Next 30 Days", "30d"),
            new(60, "Next 60 Days", "60d"),
            new(90, "Next 90 Days", "90d")
        };
        _selectedExpiryWindow = ExpiryWindowOptions[1]; // Default 30 days

        DisposalFilterOptions = new ObservableCollection<ExpiredDisposalFilterOption>
        {
            new(ExpiredBatchFilter.All, "All Expired Batches"),
            new(ExpiredBatchFilter.WithRemainingStock, "With Remaining Stock"),
            new(ExpiredBatchFilter.DisposedOnly, "Already Disposed (0 Qty)")
        };
        _selectedDisposalFilter = DisposalFilterOptions[0];

        CategoryFilters = new ObservableCollection<CategoryFilterOption>
        {
            new(null, "All Categories")
        };
        _selectedCategoryFilter = CategoryFilters[0];

        _refreshCommand = new AsyncRelayCommand(RefreshAllAsync, () => !IsBusy);
        _searchCommand = new AsyncRelayCommand(LoadActiveAlertsAsync, () => !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(ClearFiltersAsync, () => !IsBusy);
        _selectTabCommand = new RelayCommand(SelectTab);
        _disposeExpiredBatchCommand = new RelayCommand(
            param => _ = DisposeExpiredBatchAsync(param as BatchExpiryAlertItem),
            param => !IsBusy && CanDisposeStock && param is BatchExpiryAlertItem item && item.CanDispose);
    }

    public event EventHandler? StockDisposed;

    public ObservableCollection<BatchExpiryAlertItem> ExpiredBatches { get; }
    public ObservableCollection<BatchExpiryAlertItem> ExpiringSoonBatches { get; }
    public ObservableCollection<StockLevelAlertItem> LowStockMedicines { get; }
    public ObservableCollection<StockLevelAlertItem> OutOfStockMedicines { get; }

    public ObservableCollection<ExpiryWindowOption> ExpiryWindowOptions { get; }
    public ObservableCollection<ExpiredDisposalFilterOption> DisposalFilterOptions { get; }
    public ObservableCollection<CategoryFilterOption> CategoryFilters { get; }

    public bool CanDisposeStock =>
        _authorizationProvider.IsAuthenticated
        && _authorizationProvider.CanManageExpiry
        && _authorizationProvider.CanAdjustStock
        && _authorizationProvider.CurrentUserId is > 0;

    public bool IsReadOnlyMode => !CanDisposeStock;

    public string AuthorizationNotice => _authorizationProvider.IsAuthenticated && !CanDisposeStock
        ? $"Role '{_authorizationProvider.CurrentRoleName ?? "Unknown"}' can monitor expiry and low-stock alerts in read-only mode, but expired-stock disposal requires stock adjustment permission."
        : _authorizationProvider.AccessDeniedMessage;

    // Active Inner Tab State
    public string ActiveAlertTab
    {
        get => _activeAlertTab;
        private set
        {
            if (SetProperty(ref _activeAlertTab, value))
            {
                NotifyTabVisibilityChanged();
            }
        }
    }

    public bool IsExpiredTab => ActiveAlertTab == "Expired";
    public bool IsExpiringSoonTab => ActiveAlertTab == "ExpiringSoon";
    public bool IsLowStockTab => ActiveAlertTab == "LowStock";
    public bool IsOutOfStockTab => ActiveAlertTab == "OutOfStock";
    public bool ShowCategoryFilter => IsLowStockTab || IsOutOfStockTab;

    // KPI Summary Card Bindings
    public int ExpiredWithStockCount => _summary.ExpiredBatchesWithStockCount;
    public string ExpiredCardBadgeText => _summary.ExpiredBatchesWithStockCount > 0 ? "Action Needed" : "Clear";
    public string ExpiredCardBadgeState => _summary.ExpiredBatchesWithStockCount > 0 ? "Error" : "Success";
    public string ExpiredCardCaption =>
        $"{_summary.ExpiredUnitsRemaining:N0} units left · {_summary.ExpiredBatchesDisposedCount} disposed · LKR {_summary.ExpiredCostAtRiskLkr:N2}";

    public int ExpiringSoonCount => _summary.ExpiringSoonBatchesCount;
    public string ExpiringSoonBadgeText => SelectedExpiryWindow.ShortBadge;
    public string ExpiringSoonBadgeState => _summary.ExpiringSoonBatchesCount > 0 ? "Warning" : "Success";
    public string ExpiringSoonCardCaption =>
        $"{_summary.ExpiringSoonUnits:N0} units · LKR {_summary.ExpiringSoonCostAtRiskLkr:N2} cost at risk";

    public int LowStockCount => _summary.LowStockMedicinesCount;
    public string LowStockBadgeState => _summary.LowStockMedicinesCount > 0 ? "Warning" : "Success";

    public int OutOfStockCount => _summary.OutOfStockMedicinesCount;
    public string OutOfStockBadgeState => _summary.OutOfStockMedicinesCount > 0 ? "Error" : "Success";

    // Tab Header Labels with live counts
    public string ExpiredTabLabel => $"Expired Batches ({_summary.TotalExpiredBatchesCount})";
    public string ExpiringSoonTabLabel => $"Expiring Soon ({_summary.ExpiringSoonBatchesCount})";
    public string LowStockTabLabel => $"Low-Stock Medicines ({_summary.LowStockMedicinesCount})";
    public string OutOfStockTabLabel => $"Out-of-Stock Medicines ({_summary.OutOfStockMedicinesCount})";

    // Filters
    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public ExpiryWindowOption SelectedExpiryWindow
    {
        get => _selectedExpiryWindow;
        set
        {
            if (value is not null && SetProperty(ref _selectedExpiryWindow, value) && _isInitialized && !_suppressAutoFilter)
            {
                OnPropertyChanged(nameof(ExpiringSoonBadgeText));
                _ = LoadActiveAlertsAsync();
            }
        }
    }

    public ExpiredDisposalFilterOption SelectedDisposalFilter
    {
        get => _selectedDisposalFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedDisposalFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadActiveAlertsAsync();
            }
        }
    }

    public CategoryFilterOption SelectedCategoryFilter
    {
        get => _selectedCategoryFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedCategoryFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadActiveAlertsAsync();
            }
        }
    }

    // List Visibility States
    public bool HasExpiredItems => ExpiredBatches.Count > 0;
    public bool IsExpiredEmpty => !IsBusy && ExpiredBatches.Count == 0;
    public bool HasExpiringSoonItems => ExpiringSoonBatches.Count > 0;
    public bool IsExpiringSoonEmpty => !IsBusy && ExpiringSoonBatches.Count == 0;
    public bool HasLowStockItems => LowStockMedicines.Count > 0;
    public bool IsLowStockEmpty => !IsBusy && LowStockMedicines.Count == 0;
    public bool HasOutOfStockItems => OutOfStockMedicines.Count > 0;
    public bool IsOutOfStockEmpty => !IsBusy && OutOfStockMedicines.Count == 0;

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

    public ICommand RefreshCommand => _refreshCommand;
    public ICommand SearchCommand => _searchCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;
    public ICommand SelectTabCommand => _selectTabCommand;
    public ICommand DisposeExpiredBatchCommand => _disposeExpiredBatchCommand;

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
        SetBusy(true, "Loading expiry and low-stock alerts...");

        try
        {
            await LoadCategoriesCoreAsync();
            await LoadAllAlertsCoreAsync();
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

    public async Task LoadActiveAlertsAsync()
    {
        ClearMessages();
        SetBusy(true, "Refreshing alerts...");

        try
        {
            await LoadAllAlertsCoreAsync();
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

    private void SelectTab(object? parameter)
    {
        if (parameter is string tabKey && tabKey is "Expired" or "ExpiringSoon" or "LowStock" or "OutOfStock")
        {
            ActiveAlertTab = tabKey;
        }
    }

    private async Task ClearFiltersAsync()
    {
        _suppressAutoFilter = true;
        try
        {
            SearchText = string.Empty;
            SelectedExpiryWindow = ExpiryWindowOptions[1]; // 30 days
            SelectedDisposalFilter = DisposalFilterOptions[0];
            SelectedCategoryFilter = CategoryFilters[0];
        }
        finally
        {
            _suppressAutoFilter = false;
        }

        OnPropertyChanged(nameof(ExpiringSoonBadgeText));
        await LoadActiveAlertsAsync();
    }

    private async Task DisposeExpiredBatchAsync(BatchExpiryAlertItem? alertItem)
    {
        if (alertItem is null || !alertItem.CanDispose)
        {
            return;
        }

        ClearMessages();

        if (!CanDisposeStock)
        {
            ErrorMessage = AuthorizationNotice;
            return;
        }

        try
        {
            SetBusy(true, "Loading batch details for disposal...");
            BatchDetailItem? detail = await _batchService.GetBatchDetailAsync(alertItem.BatchId);
            SetBusy(false);

            if (detail is null)
            {
                ErrorMessage = $"Batch '{alertItem.BatchNumber}' was not found. Refreshing alerts.";
                await LoadActiveAlertsAsync();
                return;
            }

            // Reuse the authorized transactional stock adjustment dialog (auto-defaults to EXPIRED_WRITE_OFF for expired batches).
            bool disposed = _adjustmentDialogService.ShowStockAdjustmentDialog(
                _stockService,
                _dialogService,
                _authorizationProvider,
                detail.Batch);

            if (disposed)
            {
                await LoadActiveAlertsAsync();
                SuccessMessage = $"Expired stock disposal recorded for batch '{alertItem.BatchNumber}' in stock_movements.";
                StockDisposed?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            SetBusy(false);
            ErrorMessage = ex.Message;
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

    private async Task LoadAllAlertsCoreAsync()
    {
        _summary = await _reportService.GetAlertSummaryAsync(SelectedExpiryWindow.Days);
        NotifySummaryChanged();

        IReadOnlyList<BatchExpiryAlertItem> expired = await _reportService.GetExpiredBatchesAsync(
            searchTerm: SearchText,
            disposalFilter: SelectedDisposalFilter.Filter);

        IReadOnlyList<BatchExpiryAlertItem> expiringSoon = await _reportService.GetExpiringSoonBatchesAsync(
            withinDays: SelectedExpiryWindow.Days,
            searchTerm: SearchText);

        IReadOnlyList<StockLevelAlertItem> lowStock = await _reportService.GetLowStockMedicinesAsync(
            searchTerm: SearchText,
            categoryId: SelectedCategoryFilter.CategoryId);

        IReadOnlyList<StockLevelAlertItem> outOfStock = await _reportService.GetOutOfStockMedicinesAsync(
            searchTerm: SearchText,
            categoryId: SelectedCategoryFilter.CategoryId);

        ReplaceCollection(ExpiredBatches, expired);
        ReplaceCollection(ExpiringSoonBatches, expiringSoon);
        ReplaceCollection(LowStockMedicines, lowStock);
        ReplaceCollection(OutOfStockMedicines, outOfStock);

        NotifyListStatesChanged();
    }

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> source)
    {
        target.Clear();
        foreach (T item in source)
        {
            target.Add(item);
        }
    }

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(ExpiredWithStockCount));
        OnPropertyChanged(nameof(ExpiredCardBadgeText));
        OnPropertyChanged(nameof(ExpiredCardBadgeState));
        OnPropertyChanged(nameof(ExpiredCardCaption));
        OnPropertyChanged(nameof(ExpiringSoonCount));
        OnPropertyChanged(nameof(ExpiringSoonBadgeText));
        OnPropertyChanged(nameof(ExpiringSoonBadgeState));
        OnPropertyChanged(nameof(ExpiringSoonCardCaption));
        OnPropertyChanged(nameof(LowStockCount));
        OnPropertyChanged(nameof(LowStockBadgeState));
        OnPropertyChanged(nameof(OutOfStockCount));
        OnPropertyChanged(nameof(OutOfStockBadgeState));
        OnPropertyChanged(nameof(ExpiredTabLabel));
        OnPropertyChanged(nameof(ExpiringSoonTabLabel));
        OnPropertyChanged(nameof(LowStockTabLabel));
        OnPropertyChanged(nameof(OutOfStockTabLabel));
    }

    private void NotifyTabVisibilityChanged()
    {
        OnPropertyChanged(nameof(IsExpiredTab));
        OnPropertyChanged(nameof(IsExpiringSoonTab));
        OnPropertyChanged(nameof(IsLowStockTab));
        OnPropertyChanged(nameof(IsOutOfStockTab));
        OnPropertyChanged(nameof(ShowCategoryFilter));
    }

    private void NotifyListStatesChanged()
    {
        OnPropertyChanged(nameof(HasExpiredItems));
        OnPropertyChanged(nameof(IsExpiredEmpty));
        OnPropertyChanged(nameof(HasExpiringSoonItems));
        OnPropertyChanged(nameof(IsExpiringSoonEmpty));
        OnPropertyChanged(nameof(HasLowStockItems));
        OnPropertyChanged(nameof(IsLowStockEmpty));
        OnPropertyChanged(nameof(HasOutOfStockItems));
        OnPropertyChanged(nameof(IsOutOfStockEmpty));
    }

    private void SetBusy(bool busy, string? message = null)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            LoadingMessage = message;
        }

        IsBusy = busy;
        NotifyListStatesChanged();
        _refreshCommand.RaiseCanExecuteChanged();
        _searchCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
        _disposeExpiredBatchCommand.RaiseCanExecuteChanged();
    }

    private void ClearMessages()
    {
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;
    }
}
