using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.ViewModels.Inventory;

public sealed record MedicineFilterOption(uint? MedicineId, string DisplayName);

public sealed record SupplierFilterOption(uint? SupplierId, string DisplayName);

public sealed record BatchStatusFilterOption(BatchStatusFilter Filter, string DisplayName);

/// <summary>
/// Full MVVM ViewModel for Medicine Batch Management (search, medicine/supplier/expiry filters,
/// summary cards, batch details inspection, and authorized permissible metadata/price editing).
/// </summary>
public sealed class BatchStockViewModel : BaseViewModel
{
    private readonly IMedicineBatchService _batchService;
    private readonly IMedicineService _medicineService;
    private readonly IInventoryStockService _stockService;
    private readonly IBatchDialogService _batchDialogService;
    private readonly IStockAdjustmentDialogService _adjustmentDialogService;
    private readonly IDialogService _dialogService;
    private readonly IInventoryAuthorizationProvider _authorizationProvider;

    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _searchCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;
    private readonly RelayCommand _viewBatchCommand;
    private readonly RelayCommand _editBatchCommand;
    private readonly RelayCommand _adjustStockCommand;

    private bool _isInitialized;
    private bool _suppressAutoFilter;
    private string _searchText = string.Empty;
    private MedicineFilterOption _selectedMedicineFilter;
    private SupplierFilterOption _selectedSupplierFilter;
    private BatchStatusFilterOption _selectedStatusFilter;
    private BatchInventoryItem? _selectedBatch;
    private BatchSummaryMetrics _summary = new(0, 0, 0, 0, 0, 0, 0);

    private string _loadingMessage = "Loading medicine batches...";
    private string _errorMessage = string.Empty;
    private string _successMessage = string.Empty;
    private string _recordsSummary = "0 batches";

    public BatchStockViewModel(
        IMedicineBatchService batchService,
        IMedicineService medicineService,
        IInventoryStockService stockService,
        IBatchDialogService batchDialogService,
        IStockAdjustmentDialogService adjustmentDialogService,
        IDialogService dialogService,
        IInventoryAuthorizationProvider authorizationProvider)
    {
        _batchService = batchService ?? throw new ArgumentNullException(nameof(batchService));
        _medicineService = medicineService ?? throw new ArgumentNullException(nameof(medicineService));
        _stockService = stockService ?? throw new ArgumentNullException(nameof(stockService));
        _batchDialogService = batchDialogService ?? throw new ArgumentNullException(nameof(batchDialogService));
        _adjustmentDialogService = adjustmentDialogService ?? throw new ArgumentNullException(nameof(adjustmentDialogService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _authorizationProvider = authorizationProvider ?? throw new ArgumentNullException(nameof(authorizationProvider));

        PageTitle = "Batches & Stock Levels";
        PageSubtitle = "Inspect batch availability, FEFO priority, selling prices (LKR), and expiry status.";

        Batches = new ObservableCollection<BatchInventoryItem>();
        MedicineFilters = new ObservableCollection<MedicineFilterOption>
        {
            new(null, "All Medicines")
        };
        SupplierFilters = new ObservableCollection<SupplierFilterOption>
        {
            new(null, "All Suppliers")
        };
        StatusFilters = new ObservableCollection<BatchStatusFilterOption>
        {
            new(BatchStatusFilter.All, "All Expiry Statuses"),
            new(BatchStatusFilter.SellableOnly, "Sellable Only"),
            new(BatchStatusFilter.ExpiringSoon30Days, "Expiring Soon (≤ 30d)"),
            new(BatchStatusFilter.Expired, "Expired"),
            new(BatchStatusFilter.OutOfStock, "Out of Stock"),
            new(BatchStatusFilter.Inactive, "Inactive")
        };

        _selectedMedicineFilter = MedicineFilters[0];
        _selectedSupplierFilter = SupplierFilters[0];
        _selectedStatusFilter = StatusFilters[0];

        _refreshCommand = new AsyncRelayCommand(RefreshAllAsync, () => !IsBusy);
        _searchCommand = new AsyncRelayCommand(LoadBatchesAsync, () => !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(ClearFiltersAsync, () => !IsBusy);
        _viewBatchCommand = new RelayCommand(
            param => _ = OpenBatchDialogAsync(param as BatchInventoryItem, BatchDialogMode.View),
            param => !IsBusy && param is BatchInventoryItem);
        _editBatchCommand = new RelayCommand(
            param => _ = OpenBatchDialogAsync(param as BatchInventoryItem, BatchDialogMode.Edit),
            param => !IsBusy && CanManageBatches && param is BatchInventoryItem);
        _adjustStockCommand = new RelayCommand(
            param => _ = AdjustStockAsync(param as BatchInventoryItem),
            param => !IsBusy && CanAdjustStock && param is BatchInventoryItem);
    }

    public event EventHandler? StockChanged;

    public ObservableCollection<BatchInventoryItem> Batches { get; }

    public ObservableCollection<MedicineFilterOption> MedicineFilters { get; }

    public ObservableCollection<SupplierFilterOption> SupplierFilters { get; }

    public ObservableCollection<BatchStatusFilterOption> StatusFilters { get; }

    public bool CanManageBatches => _authorizationProvider.CanManageMedicines;

    public bool CanAdjustStock =>
        _authorizationProvider.IsAuthenticated
        && _authorizationProvider.CanManageMedicines
        && _authorizationProvider.CurrentUserId is > 0;

    public bool IsReadOnlyMode => !CanManageBatches;

    public string AuthorizationNotice => _authorizationProvider.AccessDeniedMessage;

    // Summary Card Bindings
    public int TotalBatchesCount => _summary.TotalBatches;
    public string TotalUnitsCaption => $"{_summary.TotalUnitsOnHand:N0} total units on hand";
    public int SellableBatchesCount => _summary.SellableBatches;
    public string SellableUnitsCaption => $"{_summary.SellableUnits:N0} unexpired sellable units";
    public int ExpiringSoonBatchesCount => _summary.ExpiringSoonBatches;
    public int ExpiredBatchesCount => _summary.ExpiredBatches;
    public string ExpiredUnitsCaption => $"{_summary.ExpiredUnitsRemaining:N0} expired units remaining";

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public MedicineFilterOption SelectedMedicineFilter
    {
        get => _selectedMedicineFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedMedicineFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadBatchesAsync();
            }
        }
    }

    public SupplierFilterOption SelectedSupplierFilter
    {
        get => _selectedSupplierFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedSupplierFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadBatchesAsync();
            }
        }
    }

    public BatchStatusFilterOption SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedStatusFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadBatchesAsync();
            }
        }
    }

    public BatchInventoryItem? SelectedBatch
    {
        get => _selectedBatch;
        set => SetProperty(ref _selectedBatch, value);
    }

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

    public bool IsEmpty => !IsBusy && Batches.Count == 0;

    public bool HasItems => Batches.Count > 0;

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) ||
        SelectedMedicineFilter.MedicineId.HasValue ||
        SelectedSupplierFilter.SupplierId.HasValue ||
        SelectedStatusFilter.Filter != BatchStatusFilter.All;

    public string EmptyStateTitle => HasActiveFilters
        ? "No Matching Batches"
        : "No Medicine Batches Available";

    public string EmptyStateDescription => HasActiveFilters
        ? "No batches matched your current search or filter selection. Clear filters to view all batches."
        : "No medicine batches have been received yet. New batches are created via Purchases (Member 03).";

    public string EmptyStateActionText => HasActiveFilters ? "Clear Filters" : string.Empty;

    public string RecordsSummary
    {
        get => _recordsSummary;
        private set => SetProperty(ref _recordsSummary, value);
    }

    public ICommand RefreshCommand => _refreshCommand;
    public ICommand SearchCommand => _searchCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;
    public ICommand ViewBatchCommand => _viewBatchCommand;
    public ICommand EditBatchCommand => _editBatchCommand;
    public ICommand AdjustStockCommand => _adjustStockCommand;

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
        SetBusy(true, "Loading medicine batches...");

        try
        {
            await LoadFilterLookupsCoreAsync();
            await LoadSummaryAndBatchesCoreAsync();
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

    public async Task LoadBatchesAsync()
    {
        ClearMessages();
        SetBusy(true, "Filtering medicine batches...");

        try
        {
            await LoadSummaryAndBatchesCoreAsync();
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
            SelectedMedicineFilter = MedicineFilters[0];
            SelectedSupplierFilter = SupplierFilters[0];
            SelectedStatusFilter = StatusFilters[0];
        }
        finally
        {
            _suppressAutoFilter = false;
        }

        await LoadBatchesAsync();
    }

    private async Task OpenBatchDialogAsync(BatchInventoryItem? item, BatchDialogMode mode)
    {
        if (item is null)
        {
            return;
        }

        ClearMessages();

        if (mode == BatchDialogMode.Edit && !CanManageBatches)
        {
            ErrorMessage = AuthorizationNotice;
            return;
        }

        try
        {
            SetBusy(true, "Loading batch details...");
            BatchDetailItem? detail = await _batchService.GetBatchDetailAsync(item.BatchId);
            SetBusy(false);

            if (detail is null)
            {
                ErrorMessage = $"Batch '{item.BatchNumber}' could not be found. Refreshing list.";
                await LoadBatchesAsync();
                return;
            }

            bool saved = _batchDialogService.ShowBatchDialog(_batchService, detail, mode);
            if (saved && mode == BatchDialogMode.Edit)
            {
                await LoadBatchesAsync();
                SuccessMessage = $"Batch '{item.BatchNumber}' updated successfully.";
                StockChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            SetBusy(false);
            ErrorMessage = ex.Message;
        }
    }

    private async Task AdjustStockAsync(BatchInventoryItem? item)
    {
        if (item is null)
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
            item);

        if (applied)
        {
            await LoadBatchesAsync();
            SuccessMessage = $"Stock adjustment applied to batch '{item.BatchNumber}'.";
            StockChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task LoadFilterLookupsCoreAsync()
    {
        uint? previousMedId = SelectedMedicineFilter.MedicineId;
        uint? previousSupId = SelectedSupplierFilter.SupplierId;

        IReadOnlyList<MedicineLookupItem> medicines = await _medicineService.SearchAsync(isActiveFilter: null);
        IReadOnlyList<SupplierReferenceItem> suppliers = await _batchService.GetActiveSupplierReferencesAsync();

        _suppressAutoFilter = true;
        try
        {
            MedicineFilters.Clear();
            MedicineFilters.Add(new MedicineFilterOption(null, "All Medicines"));
            foreach (MedicineLookupItem med in medicines)
            {
                MedicineFilters.Add(new MedicineFilterOption(med.MedicineId, $"{med.MedicineCode} · {med.BrandName}"));
            }

            SupplierFilters.Clear();
            SupplierFilters.Add(new SupplierFilterOption(null, "All Suppliers"));
            foreach (SupplierReferenceItem sup in suppliers)
            {
                SupplierFilters.Add(new SupplierFilterOption(sup.SupplierId, sup.SupplierName));
            }

            SelectedMedicineFilter = MedicineFilters.FirstOrDefault(m => m.MedicineId == previousMedId) ?? MedicineFilters[0];
            SelectedSupplierFilter = SupplierFilters.FirstOrDefault(s => s.SupplierId == previousSupId) ?? SupplierFilters[0];
        }
        finally
        {
            _suppressAutoFilter = false;
        }
    }

    private async Task LoadSummaryAndBatchesCoreAsync()
    {
        _summary = await _batchService.GetSummaryMetricsAsync();
        NotifySummaryChanged();

        IReadOnlyList<BatchInventoryItem> results = await _batchService.SearchBatchesAsync(
            searchTerm: SearchText,
            medicineId: SelectedMedicineFilter.MedicineId,
            supplierId: SelectedSupplierFilter.SupplierId,
            statusFilter: SelectedStatusFilter.Filter);

        Batches.Clear();
        foreach (BatchInventoryItem batch in results)
        {
            Batches.Add(batch);
        }

        RecordsSummary = results.Count == 1
            ? "1 batch"
            : $"{results.Count} batches";

        NotifyListStateChanged();
    }

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(TotalBatchesCount));
        OnPropertyChanged(nameof(TotalUnitsCaption));
        OnPropertyChanged(nameof(SellableBatchesCount));
        OnPropertyChanged(nameof(SellableUnitsCaption));
        OnPropertyChanged(nameof(ExpiringSoonBatchesCount));
        OnPropertyChanged(nameof(ExpiredBatchesCount));
        OnPropertyChanged(nameof(ExpiredUnitsCaption));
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
        _viewBatchCommand.RaiseCanExecuteChanged();
        _editBatchCommand.RaiseCanExecuteChanged();
        _adjustStockCommand.RaiseCanExecuteChanged();
    }
}
