using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Purchasing;

namespace MediCarePharmacy.ViewModels.Purchasing;

public sealed record SupplierStatusFilterOption(SupplierStatusFilter Filter, string DisplayName);

/// <summary>
/// ViewModel for Supplier Management (listing, debounced search, active/inactive filtering,
/// directory summary counts, add/edit/view dialogs, and soft activation/deactivation).
/// </summary>
public sealed class SuppliersViewModel : BaseViewModel
{
    private readonly ISupplierService _supplierService;
    private readonly IAuthorizationService _authorizationService;
    private readonly IDialogService _dialogService;
    private readonly ISupplierDialogService _supplierDialogService;
    private readonly ISettingsService _settingsService;
    private readonly IPurchaseService? _purchaseService;
    private readonly IPurchaseDialogService? _purchaseDialogService;
    private readonly TimeSpan _searchDebounceDelay;

    private readonly AsyncRelayCommand _loadSuppliersCommand;
    private readonly AsyncRelayCommand _searchCommand;
    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;
    private readonly AsyncRelayCommand _addSupplierCommand;
    private readonly AsyncRelayCommand _viewSupplierCommand;
    private readonly AsyncRelayCommand _editSupplierCommand;
    private readonly AsyncRelayCommand _activateSupplierCommand;
    private readonly AsyncRelayCommand _deactivateSupplierCommand;

    private CancellationTokenSource? _searchDebounceCts;
    private CancellationTokenSource? _activeLoadCts;
    private long _loadSequence;
    private bool _isInitialized;
    private bool _suppressAutoSearch;

    private string _searchText = string.Empty;
    private SupplierStatusFilterOption _selectedStatusFilter;
    private SupplierListItem? _selectedSupplier;

    private int _totalSupplierCount;
    private int _activeSupplierCount;
    private int _inactiveSupplierCount;
    private int _filteredRecordCount;

    private string _loadingMessage = "Loading suppliers...";
    private string _errorMessage = string.Empty;
    private string _successMessage = string.Empty;

    public SuppliersViewModel()
        : this(
            new SupplierService(new SupplierRepository(new DatabaseConnection()), AuthorizationService.Shared, PendingOperationTracker.Shared),
            AuthorizationService.Shared,
            new DialogService(),
            new SupplierDialogService(),
            SettingsService.Shared)
    {
    }

    public SuppliersViewModel(
        ISupplierService supplierService,
        IAuthorizationService authorizationService,
        IDialogService dialogService,
        ISupplierDialogService supplierDialogService,
        ISettingsService? settingsService = null,
        TimeSpan? searchDebounceDelay = null,
        IPurchaseService? purchaseService = null,
        IPurchaseDialogService? purchaseDialogService = null)
    {
        _supplierService = supplierService ?? throw new ArgumentNullException(nameof(supplierService));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _supplierDialogService = supplierDialogService ?? throw new ArgumentNullException(nameof(supplierDialogService));
        _settingsService = settingsService ?? SettingsService.Shared;
        _purchaseService = purchaseService;
        _purchaseDialogService = purchaseDialogService;
        _searchDebounceDelay = searchDebounceDelay ?? TimeSpan.FromMilliseconds(300);

        PageTitle = "Supplier Management";
        PageSubtitle = "Manage pharmacy suppliers and contact information.";

        Suppliers = new ObservableCollection<SupplierListItem>();
        StatusFilters =
        [
            new SupplierStatusFilterOption(SupplierStatusFilter.All, "All Suppliers"),
            new SupplierStatusFilterOption(SupplierStatusFilter.ActiveOnly, "Active Suppliers"),
            new SupplierStatusFilterOption(SupplierStatusFilter.InactiveOnly, "Inactive Suppliers")
        ];
        _selectedStatusFilter = StatusFilters[0];

        _loadSuppliersCommand = new AsyncRelayCommand(
            () => LoadSuppliersCoreAsync(refreshSummary: true),
            () => CanManageSuppliers && !IsBusy);
        _searchCommand = new AsyncRelayCommand(
            ExecuteImmediateSearchAsync,
            () => CanManageSuppliers && !IsBusy);
        _refreshCommand = new AsyncRelayCommand(
            () => LoadSuppliersCoreAsync(refreshSummary: true),
            () => CanManageSuppliers && !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(
            ClearFiltersAsync,
            () => CanManageSuppliers && !IsBusy);
        _addSupplierCommand = new AsyncRelayCommand(
            AddSupplierAsync,
            () => CanManageSuppliers && !IsBusy);
        _viewSupplierCommand = new AsyncRelayCommand(
            param => ViewSupplierAsync(ResolveTargetSupplier(param)),
            param => CanManageSuppliers && !IsBusy && ResolveTargetSupplier(param) is not null);
        _editSupplierCommand = new AsyncRelayCommand(
            param => EditSupplierAsync(ResolveTargetSupplier(param)),
            param => CanManageSuppliers && !IsBusy && ResolveTargetSupplier(param) is not null);
        _activateSupplierCommand = new AsyncRelayCommand(
            param => ActivateSupplierAsync(ResolveTargetSupplier(param)),
            param => CanActivateSupplier(ResolveTargetSupplier(param)));
        _deactivateSupplierCommand = new AsyncRelayCommand(
            param => DeactivateSupplierAsync(ResolveTargetSupplier(param)),
            param => CanDeactivateSupplier(ResolveTargetSupplier(param)));
    }

    public ObservableCollection<SupplierListItem> Suppliers { get; }

    public IReadOnlyList<SupplierStatusFilterOption> StatusFilters { get; }

    public bool CanManageSuppliers => _authorizationService.HasPermission(Permission.ManageSuppliers);

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                RefreshEmptyStateMetadata();

                if (_isInitialized && !_suppressAutoSearch && CanManageSuppliers)
                {
                    ScheduleDebouncedSearch();
                }
            }
        }
    }

    public SupplierStatusFilterOption SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedStatusFilter, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                RefreshEmptyStateMetadata();

                if (_isInitialized && !_suppressAutoSearch && CanManageSuppliers)
                {
                    CancelPendingDebounce();
                    _ = LoadSuppliersCoreAsync(refreshSummary: false);
                }
            }
        }
    }

    public SupplierListItem? SelectedSupplier
    {
        get => _selectedSupplier;
        set
        {
            if (SetProperty(ref _selectedSupplier, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public int TotalSupplierCount
    {
        get => _totalSupplierCount;
        private set
        {
            if (SetProperty(ref _totalSupplierCount, value))
            {
                RefreshEmptyStateMetadata();
            }
        }
    }

    public int ActiveSupplierCount
    {
        get => _activeSupplierCount;
        private set => SetProperty(ref _activeSupplierCount, value);
    }

    public int InactiveSupplierCount
    {
        get => _inactiveSupplierCount;
        private set => SetProperty(ref _inactiveSupplierCount, value);
    }

    public int FilteredRecordCount
    {
        get => _filteredRecordCount;
        private set
        {
            if (SetProperty(ref _filteredRecordCount, value))
            {
                OnPropertyChanged(nameof(RecordsSummary));
            }
        }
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

    public bool HasSuppliers => Suppliers.Count > 0;

    public bool IsEmptyStateVisible => !IsBusy && !HasError && Suppliers.Count == 0;

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) ||
        SelectedStatusFilter.Filter != SupplierStatusFilter.All;

    public string EmptyStateTitle =>
        HasActiveFilters || TotalSupplierCount > 0
            ? "No suppliers match your search."
            : "No suppliers found.";

    public string EmptyStateDescription =>
        HasActiveFilters || TotalSupplierCount > 0
            ? "Adjust your search criteria or status filter, or clear filters to view all suppliers."
            : "Add a supplier to get started.";

    public string EmptyStateActionText =>
        HasActiveFilters || TotalSupplierCount > 0
            ? "Clear Filters"
            : "Add Supplier";

    public ICommand EmptyStateActionCommand =>
        HasActiveFilters || TotalSupplierCount > 0
            ? _clearFiltersCommand
            : _addSupplierCommand;

    public string RecordsSummary => FilteredRecordCount == 1
        ? "Showing 1 matching supplier record"
        : $"Showing {FilteredRecordCount} matching supplier records";

    public ICommand LoadSuppliersCommand => _loadSuppliersCommand;
    public ICommand SearchCommand => _searchCommand;
    public ICommand RefreshCommand => _refreshCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;
    public ICommand AddSupplierCommand => _addSupplierCommand;
    public ICommand ViewSupplierCommand => _viewSupplierCommand;
    public ICommand EditSupplierCommand => _editSupplierCommand;
    public ICommand ActivateSupplierCommand => _activateSupplierCommand;
    public ICommand DeactivateSupplierCommand => _deactivateSupplierCommand;

    public async Task InitializeAsync()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        await LoadSuppliersCoreAsync(refreshSummary: true);
    }

    public async Task LoadSuppliersAsync()
    {
        _isInitialized = true;
        await LoadSuppliersCoreAsync(refreshSummary: true);
    }

    private async Task ExecuteImmediateSearchAsync()
    {
        CancelPendingDebounce();
        await LoadSuppliersCoreAsync(refreshSummary: false);
    }

    private async Task ClearFiltersAsync()
    {
        CancelPendingDebounce();
        _suppressAutoSearch = true;
        try
        {
            SearchText = string.Empty;
            SelectedStatusFilter = StatusFilters[0];
        }
        finally
        {
            _suppressAutoSearch = false;
        }

        await LoadSuppliersCoreAsync(refreshSummary: true);
    }

    private void ScheduleDebouncedSearch()
    {
        CancelPendingDebounce();

        if (_searchDebounceDelay <= TimeSpan.Zero)
        {
            _ = LoadSuppliersCoreAsync(refreshSummary: false);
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
                await LoadSuppliersCoreAsync(refreshSummary: false);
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

    private async Task LoadSuppliersCoreAsync(bool refreshSummary)
    {
        if (!CanManageSuppliers)
        {
            Suppliers.Clear();
            FilteredRecordCount = 0;
            TotalSupplierCount = 0;
            ActiveSupplierCount = 0;
            InactiveSupplierCount = 0;
            ErrorMessage = AuthorizationDeniedException.DefaultMessage;
            RefreshCollectionState();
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
        uint? previouslySelectedId = SelectedSupplier?.SupplierId;

        try
        {
            LoadingMessage = "Loading suppliers...";
            SetBusyState(true);
            ErrorMessage = string.Empty;

            SupplierSearchCriteria criteria = new(
                SearchText: string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
                StatusFilter: SelectedStatusFilter.Filter);

            Task<IReadOnlyList<SupplierListItem>> searchTask = _supplierService.SearchAsync(criteria, loadCts.Token);
            Task<SupplierSummaryStatisticsDto>? summaryTask = refreshSummary
                ? _supplierService.GetSummaryStatisticsAsync(loadCts.Token)
                : null;

            IReadOnlyList<SupplierListItem> items = await searchTask;
            SupplierSummaryStatisticsDto? summary = summaryTask is not null ? await summaryTask : null;

            if (loadCts.IsCancellationRequested || currentSequence != Volatile.Read(ref _loadSequence))
            {
                return;
            }

            Suppliers.Clear();
            foreach (SupplierListItem item in items)
            {
                Suppliers.Add(item);
            }

            FilteredRecordCount = Suppliers.Count;

            if (summary is not null)
            {
                TotalSupplierCount = summary.TotalSuppliers;
                ActiveSupplierCount = summary.ActiveSuppliers;
                InactiveSupplierCount = summary.InactiveSuppliers;
            }

            if (previouslySelectedId.HasValue)
            {
                SelectedSupplier = Suppliers.FirstOrDefault(s => s.SupplierId == previouslySelectedId.Value);
            }
            else
            {
                SelectedSupplier = null;
            }
        }
        catch (OperationCanceledException)
        {
            // Newer load superseded this request.
        }
        catch (AuthorizationDeniedException ex)
        {
            if (currentSequence == Volatile.Read(ref _loadSequence))
            {
                Suppliers.Clear();
                FilteredRecordCount = 0;
                ErrorMessage = ex.Message;
            }
        }
        catch (Exception ex)
        {
            if (currentSequence == Volatile.Read(ref _loadSequence))
            {
                Suppliers.Clear();
                FilteredRecordCount = 0;
                ErrorMessage = ex.Message;
                SuccessMessage = string.Empty;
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

    private async Task AddSupplierAsync()
    {
        if (!EnsureCanManageSuppliers())
        {
            return;
        }

        SuccessMessage = string.Empty;
        ErrorMessage = string.Empty;

        bool saved = _supplierDialogService.ShowAddSupplierDialog(_supplierService);
        if (saved)
        {
            SuccessMessage = "Supplier created successfully.";
            await LoadSuppliersCoreAsync(refreshSummary: true);
        }
    }

    private async Task ViewSupplierAsync(SupplierListItem? target)
    {
        if (target is null || !EnsureCanManageSuppliers())
        {
            return;
        }

        try
        {
            LoadingMessage = "Loading supplier details...";
            SetBusyState(true);
            ErrorMessage = string.Empty;

            SupplierDetailsDto? details = await _supplierService.GetDetailsAsync(target.SupplierId);
            if (details is null)
            {
                ErrorMessage = "The selected supplier could not be found. Refreshing list.";
                await LoadSuppliersCoreAsync(refreshSummary: true);
                return;
            }

            IReadOnlyList<PurchaseListItem> history = await _supplierService.GetPurchaseHistoryAsync(target.SupplierId);
            string dateFormat = _settingsService.CurrentSettings.DateFormat;

            Func<uint, Task>? viewPurchaseDetailsHandler =
                _purchaseService is not null
                && _purchaseDialogService is not null
                && _authorizationService.HasPermission(Permission.ManagePurchases)
                    ? purchaseId => OpenPurchaseDetailsFromSupplierAsync(purchaseId, dateFormat)
                    : null;

            SetBusyState(false);
            _supplierDialogService.ShowSupplierDetailsDialog(details, history, dateFormat, viewPurchaseDetailsHandler);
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

    private async Task EditSupplierAsync(SupplierListItem? target)
    {
        if (target is null || !EnsureCanManageSuppliers())
        {
            return;
        }

        SuccessMessage = string.Empty;
        ErrorMessage = string.Empty;

        try
        {
            LoadingMessage = "Loading supplier record...";
            SetBusyState(true);

            SupplierDetailsDto? details = await _supplierService.GetDetailsAsync(target.SupplierId);
            SetBusyState(false);

            if (details is null)
            {
                ErrorMessage = "The selected supplier could not be found. It may have been removed.";
                await LoadSuppliersCoreAsync(refreshSummary: true);
                return;
            }

            bool saved = _supplierDialogService.ShowEditSupplierDialog(_supplierService, details.Supplier);
            if (saved)
            {
                SuccessMessage = $"Supplier '{details.Supplier.SupplierName}' updated successfully.";
                await LoadSuppliersCoreAsync(refreshSummary: true);
            }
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

    private async Task ActivateSupplierAsync(SupplierListItem? target)
    {
        if (target is null || target.IsActive || !EnsureCanManageSuppliers())
        {
            return;
        }

        SuccessMessage = string.Empty;
        ErrorMessage = string.Empty;

        try
        {
            LoadingMessage = "Reactivating supplier...";
            SetBusyState(true);

            await _supplierService.ActivateAsync(target.SupplierId);
            SuccessMessage = $"Supplier '{target.SupplierName}' has been reactivated and is available for purchases.";
            SetBusyState(false);

            await LoadSuppliersCoreAsync(refreshSummary: true);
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

    private async Task DeactivateSupplierAsync(SupplierListItem? target)
    {
        if (target is null || !target.IsActive || !EnsureCanManageSuppliers())
        {
            return;
        }

        bool confirmed = _dialogService.Confirm(
            title: "Deactivate Supplier?",
            message: $"This supplier ({target.SupplierCode} — {target.SupplierName}) will no longer be available for new purchases. Existing purchase records will be preserved.",
            confirmText: "Deactivate",
            cancelText: "Cancel",
            isDestructive: true);

        if (!confirmed)
        {
            return;
        }

        SuccessMessage = string.Empty;
        ErrorMessage = string.Empty;

        try
        {
            LoadingMessage = "Deactivating supplier...";
            SetBusyState(true);

            await _supplierService.DeactivateAsync(target.SupplierId);
            SuccessMessage = $"Supplier '{target.SupplierName}' has been deactivated. Existing purchase records remain intact.";
            SetBusyState(false);

            await LoadSuppliersCoreAsync(refreshSummary: true);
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

    private async Task OpenPurchaseDetailsFromSupplierAsync(uint purchaseId, string dateFormat)
    {
        if (_purchaseService is null || _purchaseDialogService is null || purchaseId == 0)
        {
            return;
        }

        try
        {
            PurchaseDetailsDto? purchaseDetails = await _purchaseService.GetPurchaseDetailsAsync(purchaseId);
            if (purchaseDetails is null)
            {
                ErrorMessage = "The selected purchase record could not be found.";
                return;
            }

            _purchaseDialogService.ShowPurchaseDetailsDialog(purchaseDetails, dateFormat);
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
    }

    private SupplierListItem? ResolveTargetSupplier(object? parameter) =>
        parameter as SupplierListItem ?? SelectedSupplier;

    private bool CanActivateSupplier(SupplierListItem? target) =>
        CanManageSuppliers && !IsBusy && target is not null && !target.IsActive;

    private bool CanDeactivateSupplier(SupplierListItem? target) =>
        CanManageSuppliers && !IsBusy && target is not null && target.IsActive;

    private bool EnsureCanManageSuppliers()
    {
        if (CanManageSuppliers)
        {
            return true;
        }

        _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
        return false;
    }

    private void SetBusyState(bool busy)
    {
        IsBusy = busy;
        RaiseCommandStates();
        OnPropertyChanged(nameof(IsEmptyStateVisible));
    }

    private void RefreshCollectionState()
    {
        OnPropertyChanged(nameof(HasSuppliers));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
        RefreshEmptyStateMetadata();
        RaiseCommandStates();
    }

    private void RefreshEmptyStateMetadata()
    {
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
        OnPropertyChanged(nameof(EmptyStateActionText));
        OnPropertyChanged(nameof(EmptyStateActionCommand));
    }

    private void RaiseCommandStates()
    {
        _loadSuppliersCommand.RaiseCanExecuteChanged();
        _searchCommand.RaiseCanExecuteChanged();
        _refreshCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
        _addSupplierCommand.RaiseCanExecuteChanged();
        _viewSupplierCommand.RaiseCanExecuteChanged();
        _editSupplierCommand.RaiseCanExecuteChanged();
        _activateSupplierCommand.RaiseCanExecuteChanged();
        _deactivateSupplierCommand.RaiseCanExecuteChanged();
    }
}
