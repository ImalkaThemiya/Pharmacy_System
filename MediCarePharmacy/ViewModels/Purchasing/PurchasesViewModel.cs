using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Auth;
using MediCarePharmacy.Services.Purchasing.Contracts;

namespace MediCarePharmacy.ViewModels.Purchasing;

public sealed record PurchaseStatusFilterOption(PurchaseStatus? Status, string DisplayName);

/// <summary>
/// Read-only presentation row displayed in the Purchase History DataGrid.
/// </summary>
public sealed record PurchaseHistoryRow(
    uint PurchaseId,
    string PurchaseNumber,
    uint SupplierId,
    string SupplierCode,
    string SupplierName,
    string SupplierInvoiceNumberDisplay,
    DateTime PurchaseDate,
    string PurchaseDateDisplay,
    int LineCount,
    int TotalUnits,
    string TotalItemsDisplay,
    decimal SubtotalAmountLkr,
    decimal DiscountAmountLkr,
    decimal TotalAmountLkr,
    string GrandTotalDisplay,
    PurchaseStatus Status,
    string StatusLabel,
    string StatusBadgeState,
    string RecordedByUsername);

/// <summary>
/// Root ViewModel for Member 03 — Purchase Management (NavigationKey.Purchases).
/// Coordinates Purchase History (live MySQL search, supplier/status/date filters, header-level
/// summary cards, and Purchase Details inspection) and the multi-item Purchase Creation Form
/// (<see cref="PurchaseEntryViewModel"/>), enforcing <see cref="Permission.ManagePurchases"/>
/// and propagating <see cref="IUnsavedChangesAware"/> to shell navigation and logout protection.
/// </summary>
public sealed class PurchasesViewModel : BaseViewModel, IUnsavedChangesAware
{
    private static readonly PurchaseSupplierFilterItem AllSuppliersOption =
        new(SupplierId: null, SupplierCode: string.Empty, SupplierName: "All Suppliers", IsActive: true);

    private readonly IAuthorizationService _authorizationService;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService _settingsService;
    private readonly IPurchaseService? _purchaseService;
    private readonly IPurchaseDialogService _purchaseDialogService;
    private readonly TimeSpan _searchDebounceDelay;

    private readonly AsyncRelayCommand _openNewPurchaseCommand;
    private readonly RelayCommand _backToOverviewCommand;
    private readonly AsyncRelayCommand _loadHistoryCommand;
    private readonly AsyncRelayCommand _searchCommand;
    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;
    private readonly AsyncRelayCommand _viewDetailsCommand;

    private CancellationTokenSource? _searchDebounceCts;
    private CancellationTokenSource? _activeLoadCts;
    private long _loadSequence;
    private bool _isInitialized;
    private bool _suppressAutoSearch;

    private bool _isCreatingPurchase;
    private string _accessDeniedMessage = string.Empty;

    private string _searchText = string.Empty;
    private PurchaseSupplierFilterItem _selectedSupplierFilter = AllSuppliersOption;
    private PurchaseStatusFilterOption _selectedStatusFilter;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private PurchaseHistoryRow? _selectedPurchase;

    private int _totalPurchasesCount;
    private int _receivedPurchasesCount;
    private decimal _totalReceivedExpenditureLkr;

    private string _loadingMessage = "Loading purchase history...";
    private string _dateRangeError = string.Empty;
    private string _errorMessage = string.Empty;

    public PurchasesViewModel()
        : this(CreateDefaultDependencies())
    {
    }

    private PurchasesViewModel(
        (ISupplierLookupService SupplierLookup,
         IMedicineLookupService MedicineLookup,
         IAuthorizationService Authorization,
         IDialogService Dialog,
         ISettingsService Settings,
         IPurchaseService PurchaseService,
         IPurchaseDialogService PurchaseDialogService) deps)
        : this(
            deps.SupplierLookup,
            deps.MedicineLookup,
            deps.Authorization,
            deps.Dialog,
            deps.Settings,
            purchaseService: deps.PurchaseService,
            purchaseDialogService: deps.PurchaseDialogService)
    {
    }

    public PurchasesViewModel(
        ISupplierLookupService supplierLookupService,
        IMedicineLookupService medicineLookupService,
        IAuthorizationService authorizationService,
        IDialogService dialogService,
        ISettingsService? settingsService = null,
        PurchaseCalculationService? calculationService = null,
        PurchaseValidationService? validationService = null,
        Func<DateOnly>? todayProvider = null,
        TimeSpan? searchDebounceDelay = null,
        IPurchaseService? purchaseService = null,
        IPurchaseDialogService? purchaseDialogService = null,
        IPendingOperationTracker? pendingOperationTracker = null)
    {
        ArgumentNullException.ThrowIfNull(supplierLookupService);
        ArgumentNullException.ThrowIfNull(medicineLookupService);

        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _settingsService = settingsService ?? SettingsService.Shared;
        _purchaseService = purchaseService;
        _purchaseDialogService = purchaseDialogService ?? new PurchaseDialogService();
        _searchDebounceDelay = searchDebounceDelay ?? TimeSpan.FromMilliseconds(300);

        PageTitle = "Purchase Management";
        PageSubtitle = "Manage supplier purchases and incoming medicine stock.";

        Purchases = new ObservableCollection<PurchaseHistoryRow>();
        SupplierFilters = new ObservableCollection<PurchaseSupplierFilterItem> { AllSuppliersOption };
        StatusFilters =
        [
            new PurchaseStatusFilterOption(null, "All Statuses"),
            new PurchaseStatusFilterOption(PurchaseStatus.Received, "Received"),
            new PurchaseStatusFilterOption(PurchaseStatus.Pending, "Pending"),
            new PurchaseStatusFilterOption(PurchaseStatus.Cancelled, "Cancelled")
        ];
        _selectedStatusFilter = StatusFilters[0];

        PurchaseEntry = new PurchaseEntryViewModel(
            supplierLookupService: supplierLookupService,
            medicineLookupService: medicineLookupService,
            authorizationService: _authorizationService,
            dialogService: _dialogService,
            settingsService: _settingsService,
            calculationService: calculationService,
            validationService: validationService,
            todayProvider: todayProvider,
            searchDebounceDelay: searchDebounceDelay,
            purchaseService: _purchaseService,
            purchaseDialogService: _purchaseDialogService,
            pendingOperationTracker: pendingOperationTracker);

        PurchaseEntry.CloseRequested += OnPurchaseEntryCloseRequested;
        PurchaseEntry.PurchaseRecorded += OnPurchaseRecorded;

        _openNewPurchaseCommand = new AsyncRelayCommand(
            OpenNewPurchaseAsync,
            () => CanManagePurchases && !IsCreatingPurchase);
        _backToOverviewCommand = new RelayCommand(
            _ => ReturnToOverview(),
            _ => IsCreatingPurchase && !PurchaseEntry.IsSubmitting);
        _loadHistoryCommand = new AsyncRelayCommand(
            () => LoadHistoryCoreAsync(refreshSuppliers: true),
            () => CanManagePurchases && !IsBusy);
        _searchCommand = new AsyncRelayCommand(
            ExecuteImmediateSearchAsync,
            () => CanManagePurchases && !IsBusy);
        _refreshCommand = new AsyncRelayCommand(
            () => LoadHistoryCoreAsync(refreshSuppliers: true),
            () => CanManagePurchases && !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(
            ClearFiltersAsync,
            () => CanManagePurchases && !IsBusy);
        _viewDetailsCommand = new AsyncRelayCommand(
            param => ViewPurchaseDetailsAsync(ResolveTargetPurchase(param)),
            param => CanManagePurchases && _purchaseService is not null && !IsBusy && ResolveTargetPurchase(param) is not null);

        if (!CanManagePurchases)
        {
            _accessDeniedMessage = AuthorizationDeniedException.DefaultMessage;
        }
    }

    public PurchaseEntryViewModel PurchaseEntry { get; }

    public ObservableCollection<PurchaseHistoryRow> Purchases { get; }

    public ObservableCollection<PurchaseSupplierFilterItem> SupplierFilters { get; }

    public IReadOnlyList<PurchaseStatusFilterOption> StatusFilters { get; }

    public bool CanManagePurchases =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManagePurchases);

    public bool CanReceiveStock =>
        CanManagePurchases
        && _authorizationService.HasPermission(Permission.ReceiveStock);

    public bool IsAccessDenied => !CanManagePurchases;

    public string AccessDeniedMessage
    {
        get => _accessDeniedMessage;
        private set => SetProperty(ref _accessDeniedMessage, value);
    }

    public bool IsCreatingPurchase
    {
        get => _isCreatingPurchase;
        private set
        {
            if (SetProperty(ref _isCreatingPurchase, value))
            {
                OnPropertyChanged(nameof(IsOverviewVisible));
                RaiseCommandStates();
            }
        }
    }

    public bool IsOverviewVisible => CanManagePurchases && !IsCreatingPurchase;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                RefreshEmptyStateMetadata();

                if (_isInitialized && !_suppressAutoSearch && CanManagePurchases)
                {
                    ScheduleDebouncedSearch();
                }
            }
        }
    }

    public PurchaseSupplierFilterItem SelectedSupplierFilter
    {
        get => _selectedSupplierFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedSupplierFilter, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                RefreshEmptyStateMetadata();

                if (_isInitialized && !_suppressAutoSearch && CanManagePurchases)
                {
                    CancelPendingDebounce();
                    _ = LoadHistoryCoreAsync(refreshSuppliers: false);
                }
            }
        }
    }

    public PurchaseStatusFilterOption SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedStatusFilter, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                RefreshEmptyStateMetadata();

                if (_isInitialized && !_suppressAutoSearch && CanManagePurchases)
                {
                    CancelPendingDebounce();
                    _ = LoadHistoryCoreAsync(refreshSuppliers: false);
                }
            }
        }
    }

    public DateTime? FromDate
    {
        get => _fromDate;
        set
        {
            if (SetProperty(ref _fromDate, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                RefreshEmptyStateMetadata();

                if (ValidateDateRange() && _isInitialized && !_suppressAutoSearch && CanManagePurchases)
                {
                    CancelPendingDebounce();
                    _ = LoadHistoryCoreAsync(refreshSuppliers: false);
                }
            }
        }
    }

    public DateTime? ToDate
    {
        get => _toDate;
        set
        {
            if (SetProperty(ref _toDate, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                RefreshEmptyStateMetadata();

                if (ValidateDateRange() && _isInitialized && !_suppressAutoSearch && CanManagePurchases)
                {
                    CancelPendingDebounce();
                    _ = LoadHistoryCoreAsync(refreshSuppliers: false);
                }
            }
        }
    }

    public PurchaseHistoryRow? SelectedPurchase
    {
        get => _selectedPurchase;
        set
        {
            if (SetProperty(ref _selectedPurchase, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public int TotalPurchasesCount
    {
        get => _totalPurchasesCount;
        private set => SetProperty(ref _totalPurchasesCount, value);
    }

    public int ReceivedPurchasesCount
    {
        get => _receivedPurchasesCount;
        private set => SetProperty(ref _receivedPurchasesCount, value);
    }

    public decimal TotalReceivedExpenditureLkr
    {
        get => _totalReceivedExpenditureLkr;
        private set
        {
            if (SetProperty(ref _totalReceivedExpenditureLkr, value))
            {
                OnPropertyChanged(nameof(TotalReceivedExpenditureDisplay));
            }
        }
    }

    public string TotalReceivedExpenditureDisplay =>
        PurchaseCalculationService.FormatCurrency(TotalReceivedExpenditureLkr);

    public string LoadingMessage
    {
        get => _loadingMessage;
        private set => SetProperty(ref _loadingMessage, value);
    }

    public string DateRangeError
    {
        get => _dateRangeError;
        private set
        {
            if (SetProperty(ref _dateRangeError, value))
            {
                OnPropertyChanged(nameof(HasDateRangeError));
            }
        }
    }

    public bool HasDateRangeError => !string.IsNullOrWhiteSpace(DateRangeError);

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

    public bool HasPurchases => Purchases.Count > 0;

    public bool IsEmptyStateVisible => !IsBusy && !HasError && !HasDateRangeError && Purchases.Count == 0;

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText)
        || SelectedSupplierFilter.SupplierId.HasValue
        || SelectedStatusFilter.Status.HasValue
        || FromDate.HasValue
        || ToDate.HasValue;

    public string EmptyStateTitle =>
        HasActiveFilters
            ? "No purchases match your filters."
            : "No purchase records found.";

    public string EmptyStateDescription =>
        HasActiveFilters
            ? "Adjust your search criteria, supplier, status, or date range, or click Clear to view all purchases."
            : "Click + New Purchase to record a supplier invoice and receive medicine batches into inventory.";

    public string RecordsSummary => Purchases.Count == 1
        ? "Showing 1 purchase record (newest first)"
        : $"Showing {Purchases.Count} purchase records (newest first)";

    public bool HasUnsavedChanges => IsCreatingPurchase && PurchaseEntry.HasUnsavedChanges;

    public string? UnsavedChangesDescription =>
        HasUnsavedChanges ? PurchaseEntry.UnsavedChangesDescription : null;

    public ICommand OpenNewPurchaseCommand => _openNewPurchaseCommand;
    public ICommand BackToOverviewCommand => _backToOverviewCommand;
    public ICommand LoadHistoryCommand => _loadHistoryCommand;
    public ICommand SearchCommand => _searchCommand;
    public ICommand RefreshCommand => _refreshCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;
    public ICommand ViewDetailsCommand => _viewDetailsCommand;

    public async Task InitializeAsync()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        await LoadHistoryCoreAsync(refreshSuppliers: true);
    }

    public async Task LoadHistoryAsync()
    {
        _isInitialized = true;
        await LoadHistoryCoreAsync(refreshSuppliers: true);
    }

    public async Task OpenNewPurchaseAsync()
    {
        if (!CanManagePurchases)
        {
            AccessDeniedMessage = AuthorizationDeniedException.DefaultMessage;
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        IsCreatingPurchase = true;
        await PurchaseEntry.InitializeAsync();
    }

    public bool ReturnToOverview()
    {
        if (!IsCreatingPurchase)
        {
            return true;
        }

        if (PurchaseEntry.IsSubmitting)
        {
            return false;
        }

        if (!PurchaseEntry.ConfirmDiscardIfDirty())
        {
            return false;
        }

        PurchaseEntry.DiscardUnsavedChanges();
        IsCreatingPurchase = false;
        return true;
    }

    public void DiscardUnsavedChanges()
    {
        PurchaseEntry.DiscardUnsavedChanges();
        IsCreatingPurchase = false;
    }

    public async Task ClearFiltersAsync()
    {
        CancelPendingDebounce();
        _suppressAutoSearch = true;
        try
        {
            SearchText = string.Empty;
            SelectedSupplierFilter = AllSuppliersOption;
            SelectedStatusFilter = StatusFilters[0];
            FromDate = null;
            ToDate = null;
            DateRangeError = string.Empty;
        }
        finally
        {
            _suppressAutoSearch = false;
        }

        await LoadHistoryCoreAsync(refreshSuppliers: true);
    }

    public async Task ViewPurchaseDetailsAsync(PurchaseHistoryRow? target)
    {
        if (target is null || _purchaseService is null)
        {
            return;
        }

        if (!CanManagePurchases)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        try
        {
            LoadingMessage = $"Loading details for {target.PurchaseNumber}...";
            SetBusyState(true);
            ErrorMessage = string.Empty;

            PurchaseDetailsDto? details = await _purchaseService.GetPurchaseDetailsAsync(target.PurchaseId);
            SetBusyState(false);

            if (details is null)
            {
                ErrorMessage = $"Purchase '{target.PurchaseNumber}' could not be found. Refreshing purchase history.";
                await LoadHistoryCoreAsync(refreshSuppliers: false);
                return;
            }

            string dateFormat = _settingsService.CurrentSettings.DateFormat;
            _purchaseDialogService.ShowPurchaseDetailsDialog(details, dateFormat);
        }
        catch (AuthorizationDeniedException ex)
        {
            _dialogService.ShowAccessDenied(ex.Message);
            ErrorMessage = ex.Message;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            SetBusyState(false);
        }
    }

    private async Task ExecuteImmediateSearchAsync()
    {
        CancelPendingDebounce();
        await LoadHistoryCoreAsync(refreshSuppliers: false);
    }

    private bool ValidateDateRange()
    {
        if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
        {
            DateRangeError = "From Date cannot be later than To Date.";
            RefreshCollectionState();
            return false;
        }

        DateRangeError = string.Empty;
        return true;
    }

    private async Task LoadHistoryCoreAsync(bool refreshSuppliers)
    {
        if (!CanManagePurchases)
        {
            Purchases.Clear();
            TotalPurchasesCount = 0;
            ReceivedPurchasesCount = 0;
            TotalReceivedExpenditureLkr = 0m;
            ErrorMessage = AuthorizationDeniedException.DefaultMessage;
            RefreshCollectionState();
            return;
        }

        if (_purchaseService is null)
        {
            Purchases.Clear();
            TotalPurchasesCount = 0;
            ReceivedPurchasesCount = 0;
            TotalReceivedExpenditureLkr = 0m;
            RefreshCollectionState();
            return;
        }

        if (!ValidateDateRange())
        {
            return;
        }

        CancellationTokenSource loadCts = new();
        CancellationTokenSource? previousCts = Interlocked.Exchange(ref _activeLoadCts, loadCts);
        if (previousCts is not null)
        {
            previousCts.Cancel();
            previousCts.Dispose();
        }

        long currentSequence = Interlocked.Increment(ref _loadSequence);
        uint? previousPurchaseId = SelectedPurchase?.PurchaseId;
        uint? previousSupplierFilterId = SelectedSupplierFilter.SupplierId;

        try
        {
            LoadingMessage = "Loading purchase history...";
            SetBusyState(true);
            ErrorMessage = string.Empty;

            PurchaseSearchCriteria criteria = BuildCurrentCriteria();

            Task<IReadOnlyList<PurchaseListItem>> listTask = _purchaseService.SearchPurchasesAsync(criteria, loadCts.Token);
            Task<PurchaseHistorySummaryDto> summaryTask = _purchaseService.GetPurchaseHistorySummaryAsync(criteria, loadCts.Token);
            Task<IReadOnlyList<PurchaseSupplierFilterItem>>? suppliersTask = refreshSuppliers
                ? _purchaseService.GetFilterSuppliersAsync(loadCts.Token)
                : null;

            IReadOnlyList<PurchaseListItem> items = await listTask;
            PurchaseHistorySummaryDto summary = await summaryTask;
            IReadOnlyList<PurchaseSupplierFilterItem>? suppliers = suppliersTask is not null
                ? await suppliersTask
                : null;

            if (loadCts.IsCancellationRequested || currentSequence != Volatile.Read(ref _loadSequence))
            {
                return;
            }

            if (suppliers is not null)
            {
                _suppressAutoSearch = true;
                try
                {
                    SupplierFilters.Clear();
                    SupplierFilters.Add(AllSuppliersOption);
                    foreach (PurchaseSupplierFilterItem supplier in suppliers)
                    {
                        SupplierFilters.Add(supplier);
                    }

                    SelectedSupplierFilter = previousSupplierFilterId.HasValue
                        ? SupplierFilters.FirstOrDefault(s => s.SupplierId == previousSupplierFilterId.Value) ?? AllSuppliersOption
                        : AllSuppliersOption;
                }
                finally
                {
                    _suppressAutoSearch = false;
                }
            }

            string dateFormat = _settingsService.CurrentSettings.DateFormat;
            string activeFormat = SupportedDateFormats.IsSupported(dateFormat)
                ? dateFormat.Trim()
                : SupportedDateFormats.IsoDate;

            Purchases.Clear();
            foreach (PurchaseListItem item in items)
            {
                Purchases.Add(MapToHistoryRow(item, activeFormat));
            }

            TotalPurchasesCount = summary.TotalPurchases;
            ReceivedPurchasesCount = summary.ReceivedPurchases;
            TotalReceivedExpenditureLkr = summary.TotalReceivedExpenditureLkr;

            SelectedPurchase = previousPurchaseId.HasValue
                ? Purchases.FirstOrDefault(p => p.PurchaseId == previousPurchaseId.Value)
                : null;
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer search/filter request.
        }
        catch (AuthorizationDeniedException ex)
        {
            if (currentSequence == Volatile.Read(ref _loadSequence))
            {
                Purchases.Clear();
                TotalPurchasesCount = 0;
                ReceivedPurchasesCount = 0;
                TotalReceivedExpenditureLkr = 0m;
                ErrorMessage = ex.Message;
            }
        }
        catch (Exception ex)
        {
            if (currentSequence == Volatile.Read(ref _loadSequence))
            {
                Purchases.Clear();
                TotalPurchasesCount = 0;
                ReceivedPurchasesCount = 0;
                TotalReceivedExpenditureLkr = 0m;
                ErrorMessage = ex.Message;
            }
        }
        finally
        {
            if (currentSequence == Volatile.Read(ref _loadSequence))
            {
                SetBusyState(false);
                RefreshCollectionState();
            }
        }
    }

    private PurchaseSearchCriteria BuildCurrentCriteria() => new(
        SearchText: string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
        SupplierId: SelectedSupplierFilter.SupplierId,
        StartDate: FromDate.HasValue ? DateOnly.FromDateTime(FromDate.Value) : null,
        EndDate: ToDate.HasValue ? DateOnly.FromDateTime(ToDate.Value) : null,
        Status: SelectedStatusFilter.Status);

    private static PurchaseHistoryRow MapToHistoryRow(PurchaseListItem item, string dateFormat) => new(
        PurchaseId: item.PurchaseId,
        PurchaseNumber: item.PurchaseNumber,
        SupplierId: item.SupplierId,
        SupplierCode: item.SupplierCode,
        SupplierName: item.SupplierName,
        SupplierInvoiceNumberDisplay: string.IsNullOrWhiteSpace(item.SupplierInvoiceNumber) ? "—" : item.SupplierInvoiceNumber,
        PurchaseDate: item.PurchaseDate,
        PurchaseDateDisplay: item.PurchaseDate.ToString(dateFormat, CultureInfo.InvariantCulture),
        LineCount: item.LineCount,
        TotalUnits: item.TotalUnits,
        TotalItemsDisplay: $"{item.LineCount} ({item.TotalUnits} units)",
        SubtotalAmountLkr: item.SubtotalAmountLkr,
        DiscountAmountLkr: item.DiscountAmountLkr,
        TotalAmountLkr: item.TotalAmountLkr,
        GrandTotalDisplay: PurchaseCalculationService.FormatCurrency(item.TotalAmountLkr),
        Status: item.Status,
        StatusLabel: item.Status.ToDisplayLabel(),
        StatusBadgeState: item.Status switch
        {
            PurchaseStatus.Received => "Success",
            PurchaseStatus.Pending => "Warning",
            PurchaseStatus.Cancelled => "Error",
            _ => "Neutral"
        },
        RecordedByUsername: item.RecordedByUsername);

    private void ScheduleDebouncedSearch()
    {
        CancelPendingDebounce();

        if (_searchDebounceDelay <= TimeSpan.Zero)
        {
            _ = LoadHistoryCoreAsync(refreshSuppliers: false);
            return;
        }

        CancellationTokenSource cts = new();
        _searchDebounceCts = cts;
        _ = RunDebouncedSearchAsync(cts);
    }

    private async Task RunDebouncedSearchAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(_searchDebounceDelay, cts.Token);
            if (!cts.IsCancellationRequested)
            {
                await LoadHistoryCoreAsync(refreshSuppliers: false);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke or explicit search.
        }
    }

    private void CancelPendingDebounce()
    {
        if (_searchDebounceCts is not null)
        {
            _searchDebounceCts.Cancel();
            _searchDebounceCts.Dispose();
            _searchDebounceCts = null;
        }
    }

    private void OnPurchaseEntryCloseRequested(object? sender, EventArgs e)
    {
        IsCreatingPurchase = false;
    }

    private async void OnPurchaseRecorded(object? sender, PurchaseReceiptResult e)
    {
        try
        {
            await LoadHistoryCoreAsync(refreshSuppliers: true);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private PurchaseHistoryRow? ResolveTargetPurchase(object? parameter) =>
        parameter as PurchaseHistoryRow ?? SelectedPurchase;

    private void SetBusyState(bool busy)
    {
        IsBusy = busy;
        RaiseCommandStates();
        OnPropertyChanged(nameof(IsEmptyStateVisible));
    }

    private void RefreshCollectionState()
    {
        OnPropertyChanged(nameof(HasPurchases));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
        OnPropertyChanged(nameof(RecordsSummary));
        RefreshEmptyStateMetadata();
        RaiseCommandStates();
    }

    private void RefreshEmptyStateMetadata()
    {
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
    }

    private void RaiseCommandStates()
    {
        _openNewPurchaseCommand.RaiseCanExecuteChanged();
        _backToOverviewCommand.RaiseCanExecuteChanged();
        _loadHistoryCommand.RaiseCanExecuteChanged();
        _searchCommand.RaiseCanExecuteChanged();
        _refreshCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
        _viewDetailsCommand.RaiseCanExecuteChanged();
    }

    private static (
        ISupplierLookupService SupplierLookup,
        IMedicineLookupService MedicineLookup,
        IAuthorizationService Authorization,
        IDialogService Dialog,
        ISettingsService Settings,
        IPurchaseService PurchaseService,
        IPurchaseDialogService PurchaseDialogService) CreateDefaultDependencies()
    {
        DatabaseConnection db = new();
        IAuthorizationService auth = AuthorizationService.Shared;
        ISessionService session = SessionService.Shared;
        ISupplierLookupService supplierLookup = new SupplierLookupService(new SupplierRepository(db), auth);
        PurchasingSessionAuthorizationAdapter inventoryAuth = new(auth, session);
        IMedicineLookupService medicineLookup = new MedicineService(
            new MedicineRepository(db),
            new MedicineCategoryRepository(db),
            inventoryAuth);
        InventoryStockService inventoryStockService = new(
            db,
            new MedicineBatchRepository(db),
            new StockMovementRepository(db),
            inventoryAuth);
        PurchaseRepository purchaseRepository = new(db);
        IPurchaseService purchaseService = new PurchaseService(
            db,
            purchaseRepository,
            inventoryStockService,
            auth,
            session,
            PendingOperationTracker.Shared);

        return (supplierLookup, medicineLookup, auth, new DialogService(), SettingsService.Shared, purchaseService, new PurchaseDialogService());
    }
}
