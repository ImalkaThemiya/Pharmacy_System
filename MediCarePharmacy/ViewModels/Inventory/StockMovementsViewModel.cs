using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Inventory;

namespace MediCarePharmacy.ViewModels.Inventory;

public sealed record BatchFilterOption(uint? BatchId, uint? MedicineId, string DisplayName);

public sealed record MovementTypeFilterOption(StockMovementType? MovementType, string DisplayName);

/// <summary>
/// Strictly read-only MVVM ViewModel for browsing the immutable <c>stock_movements</c> audit ledger.
/// Supports filtering by medicine, batch, movement type, and date range.
/// </summary>
public sealed class StockMovementsViewModel : BaseViewModel
{
    private readonly IInventoryReportService _reportService;
    private readonly IMedicineService _medicineService;
    private readonly IMedicineBatchService _batchService;

    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _applyFiltersCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;

    private readonly List<BatchFilterOption> _allBatches = new();

    private bool _isInitialized;
    private bool _suppressAutoFilter;
    private MedicineFilterOption _selectedMedicineFilter;
    private BatchFilterOption _selectedBatchFilter;
    private MovementTypeFilterOption _selectedMovementTypeFilter;
    private DateTime? _fromDate;
    private DateTime? _toDate;

    private int _totalUnitsIn;
    private int _totalUnitsOut;
    private int _netUnitsChange;
    private string _recordsSummary = "0 movements";
    private string _loadingMessage = "Loading stock movement history...";
    private string _errorMessage = string.Empty;

    public StockMovementsViewModel(
        IInventoryReportService reportService,
        IMedicineService medicineService,
        IMedicineBatchService batchService)
    {
        _reportService = reportService ?? throw new ArgumentNullException(nameof(reportService));
        _medicineService = medicineService ?? throw new ArgumentNullException(nameof(medicineService));
        _batchService = batchService ?? throw new ArgumentNullException(nameof(batchService));

        PageTitle = "Stock Movements";
        PageSubtitle = "Immutable audit trail of every stock increase, sale deduction, adjustment, and expiry write-off.";

        Movements = new ObservableCollection<StockMovementHistoryItem>();
        MedicineFilters = new ObservableCollection<MedicineFilterOption>
        {
            new(null, "All Medicines")
        };
        BatchFilters = new ObservableCollection<BatchFilterOption>
        {
            new(null, null, "All Batches")
        };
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

        _selectedMedicineFilter = MedicineFilters[0];
        _selectedBatchFilter = BatchFilters[0];
        _selectedMovementTypeFilter = MovementTypeFilters[0];

        _refreshCommand = new AsyncRelayCommand(RefreshAllAsync, () => !IsBusy);
        _applyFiltersCommand = new AsyncRelayCommand(LoadMovementsAsync, () => !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(ClearFiltersAsync, () => !IsBusy);
    }

    public ObservableCollection<StockMovementHistoryItem> Movements { get; }
    public ObservableCollection<MedicineFilterOption> MedicineFilters { get; }
    public ObservableCollection<BatchFilterOption> BatchFilters { get; }
    public ObservableCollection<MovementTypeFilterOption> MovementTypeFilters { get; }

    public MedicineFilterOption SelectedMedicineFilter
    {
        get => _selectedMedicineFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedMedicineFilter, value))
            {
                RebuildBatchDropdownForMedicine(value.MedicineId);
                if (_isInitialized && !_suppressAutoFilter)
                {
                    _ = LoadMovementsAsync();
                }
            }
        }
    }

    public BatchFilterOption SelectedBatchFilter
    {
        get => _selectedBatchFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedBatchFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadMovementsAsync();
            }
        }
    }

    public MovementTypeFilterOption SelectedMovementTypeFilter
    {
        get => _selectedMovementTypeFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedMovementTypeFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadMovementsAsync();
            }
        }
    }

    public DateTime? FromDate
    {
        get => _fromDate;
        set => SetProperty(ref _fromDate, value);
    }

    public DateTime? ToDate
    {
        get => _toDate;
        set => SetProperty(ref _toDate, value);
    }

    public int TotalUnitsIn
    {
        get => _totalUnitsIn;
        private set => SetProperty(ref _totalUnitsIn, value);
    }

    public int TotalUnitsOut
    {
        get => _totalUnitsOut;
        private set => SetProperty(ref _totalUnitsOut, value);
    }

    public string NetUnitsChangeDisplay => _netUnitsChange > 0
        ? $"+{_netUnitsChange:N0}"
        : _netUnitsChange.ToString("N0");

    public string RecordsSummary
    {
        get => _recordsSummary;
        private set => SetProperty(ref _recordsSummary, value);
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

    public bool HasItems => Movements.Count > 0;

    public bool IsEmpty => !IsBusy && Movements.Count == 0;

    public bool HasActiveFilters =>
        SelectedMedicineFilter.MedicineId.HasValue ||
        SelectedBatchFilter.BatchId.HasValue ||
        SelectedMovementTypeFilter.MovementType.HasValue ||
        FromDate.HasValue ||
        ToDate.HasValue;

    public string EmptyStateTitle => HasActiveFilters
        ? "No Matching Stock Movements"
        : "No Stock Movements Recorded";

    public string EmptyStateDescription => HasActiveFilters
        ? "No stock movement audit entries matched the selected medicine, batch, type, or date range."
        : "Stock movement audit records will appear here automatically as opening balances, purchases, sales, and adjustments occur.";

    public string EmptyStateActionText => HasActiveFilters ? "Clear Filters" : string.Empty;

    public ICommand RefreshCommand => _refreshCommand;
    public ICommand ApplyFiltersCommand => _applyFiltersCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;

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
        ErrorMessage = string.Empty;
        SetBusy(true, "Loading stock movement audit ledger...");

        try
        {
            await LoadFilterLookupsCoreAsync();
            await LoadMovementsCoreAsync();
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

    public async Task LoadMovementsAsync()
    {
        ErrorMessage = string.Empty;

        if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
        {
            ErrorMessage = "From Date cannot be later than To Date.";
            return;
        }

        SetBusy(true, "Filtering stock movements...");

        try
        {
            await LoadMovementsCoreAsync();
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
            SelectedMedicineFilter = MedicineFilters[0];
            RebuildBatchDropdownForMedicine(null);
            SelectedBatchFilter = BatchFilters[0];
            SelectedMovementTypeFilter = MovementTypeFilters[0];
            FromDate = null;
            ToDate = null;
        }
        finally
        {
            _suppressAutoFilter = false;
        }

        await LoadMovementsAsync();
    }

    private async Task LoadFilterLookupsCoreAsync()
    {
        uint? prevMedId = SelectedMedicineFilter.MedicineId;
        uint? prevBatchId = SelectedBatchFilter.BatchId;

        IReadOnlyList<MedicineLookupItem> medicines = await _medicineService.SearchAsync(isActiveFilter: null);
        IReadOnlyList<BatchInventoryItem> batches = await _batchService.SearchBatchesAsync(statusFilter: BatchStatusFilter.All);

        _suppressAutoFilter = true;
        try
        {
            MedicineFilters.Clear();
            MedicineFilters.Add(new MedicineFilterOption(null, "All Medicines"));
            foreach (MedicineLookupItem med in medicines)
            {
                MedicineFilters.Add(new MedicineFilterOption(med.MedicineId, $"{med.MedicineCode} · {med.BrandName}"));
            }

            _allBatches.Clear();
            foreach (BatchInventoryItem batch in batches)
            {
                _allBatches.Add(new BatchFilterOption(batch.BatchId, batch.MedicineId, $"{batch.BatchNumber} ({batch.MedicineCode})"));
            }

            SelectedMedicineFilter = MedicineFilters.FirstOrDefault(m => m.MedicineId == prevMedId) ?? MedicineFilters[0];
            RebuildBatchDropdownForMedicine(SelectedMedicineFilter.MedicineId);
            SelectedBatchFilter = BatchFilters.FirstOrDefault(b => b.BatchId == prevBatchId) ?? BatchFilters[0];
        }
        finally
        {
            _suppressAutoFilter = false;
        }
    }

    private void RebuildBatchDropdownForMedicine(uint? medicineId)
    {
        uint? currentBatchId = SelectedBatchFilter?.BatchId;
        bool prevSuppress = _suppressAutoFilter;
        _suppressAutoFilter = true;

        try
        {
            BatchFilters.Clear();
            BatchFilters.Add(new BatchFilterOption(null, null, "All Batches"));

            IEnumerable<BatchFilterOption> filtered = medicineId.HasValue
                ? _allBatches.Where(b => b.MedicineId == medicineId.Value)
                : _allBatches;

            foreach (BatchFilterOption option in filtered)
            {
                BatchFilters.Add(option);
            }

            _selectedBatchFilter = BatchFilters.FirstOrDefault(b => b.BatchId == currentBatchId) ?? BatchFilters[0];
            OnPropertyChanged(nameof(SelectedBatchFilter));
        }
        finally
        {
            _suppressAutoFilter = prevSuppress;
        }
    }

    private async Task LoadMovementsCoreAsync()
    {
        IReadOnlyList<StockMovementHistoryItem> rows = await _reportService.GetMovementHistoryAsync(
            batchId: SelectedBatchFilter.BatchId,
            medicineId: SelectedMedicineFilter.MedicineId,
            movementType: SelectedMovementTypeFilter.MovementType,
            fromDate: FromDate,
            toDate: ToDate,
            limit: 500);

        Movements.Clear();
        int unitsIn = 0;
        int unitsOut = 0;

        foreach (StockMovementHistoryItem row in rows)
        {
            Movements.Add(row);
            if (row.QuantityChange > 0)
            {
                unitsIn += row.QuantityChange;
            }
            else
            {
                unitsOut += Math.Abs(row.QuantityChange);
            }
        }

        TotalUnitsIn = unitsIn;
        TotalUnitsOut = unitsOut;
        _netUnitsChange = unitsIn - unitsOut;
        OnPropertyChanged(nameof(NetUnitsChangeDisplay));

        RecordsSummary = rows.Count == 1
            ? "1 movement"
            : $"{rows.Count} movements";

        NotifyListStateChanged();
    }

    private void SetBusy(bool busy, string? message = null)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            LoadingMessage = message;
        }

        IsBusy = busy;
        NotifyListStateChanged();
        _refreshCommand.RaiseCanExecuteChanged();
        _applyFiltersCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
    }

    private void NotifyListStateChanged()
    {
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
        OnPropertyChanged(nameof(EmptyStateActionText));
    }
}
