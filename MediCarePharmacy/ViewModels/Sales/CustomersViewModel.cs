using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;

namespace MediCarePharmacy.ViewModels.Sales;

public sealed record CustomerStatusFilterOption(CustomerStatusFilter Filter, string DisplayName);

/// <summary>
/// ViewModel for Member 04 — Customer Management (<see cref="MediCarePharmacy.Services.Navigation.NavigationKey.Customers"/>).
/// Supports debounced search (name, phone, email), active/inactive filtering, status summary KPIs,
/// Add/Edit/View modal dialogs, confirmed soft activation/deactivation, and service-level RBAC.
/// </summary>
public sealed class CustomersViewModel : BaseViewModel
{
    private readonly ICustomerService _customerService;
    private readonly IAuthorizationService _authorizationService;
    private readonly IDialogService _dialogService;
    private readonly ICustomerDialogService _customerDialogService;
    private readonly ISettingsService _settingsService;
    private readonly TimeSpan _searchDebounceDelay;

    private readonly AsyncRelayCommand _loadCommand;
    private readonly AsyncRelayCommand _searchCommand;
    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;
    private readonly AsyncRelayCommand _addCustomerCommand;
    private readonly AsyncRelayCommand _viewCustomerCommand;
    private readonly AsyncRelayCommand _editCustomerCommand;
    private readonly AsyncRelayCommand _deactivateCustomerCommand;
    private readonly AsyncRelayCommand _activateCustomerCommand;
    private readonly AsyncRelayCommand _emptyStateActionCommand;

    private CancellationTokenSource? _debounceCts;
    private CancellationTokenSource? _activeLoadCts;
    private long _loadSequence;
    private bool _isInitialized;
    private bool _suppressAutoSearch;

    private string _searchText = string.Empty;
    private CustomerStatusFilterOption _selectedStatusFilter;
    private CustomerListItem? _selectedCustomer;

    private int _totalCustomerCount;
    private int _activeCustomerCount;
    private int _inactiveCustomerCount;

    private string _loadingMessage = "Loading customers...";
    private string _errorMessage = string.Empty;
    private string _successMessage = string.Empty;
    private string _accessDeniedMessage = string.Empty;

    public CustomersViewModel()
        : this(CreateDefaultDependencies())
    {
    }

    private CustomersViewModel(
        (ICustomerService CustomerService,
         IAuthorizationService Authorization,
         IDialogService Dialog,
         ICustomerDialogService CustomerDialog,
         ISettingsService Settings) deps)
        : this(deps.CustomerService, deps.Authorization, deps.Dialog, deps.CustomerDialog, deps.Settings)
    {
    }

    public CustomersViewModel(
        ICustomerService customerService,
        IAuthorizationService authorizationService,
        IDialogService dialogService,
        ICustomerDialogService customerDialogService,
        ISettingsService? settingsService = null,
        TimeSpan? searchDebounceDelay = null)
    {
        _customerService = customerService ?? throw new ArgumentNullException(nameof(customerService));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _customerDialogService = customerDialogService ?? throw new ArgumentNullException(nameof(customerDialogService));
        _settingsService = settingsService ?? SettingsService.Shared;
        _searchDebounceDelay = searchDebounceDelay ?? TimeSpan.FromMilliseconds(300);

        PageTitle = "Customer Management";
        PageSubtitle = "Manage registered customer profiles, contact lookup, and purchase history (walk-in sales require no customer account).";

        Customers = new ObservableCollection<CustomerListItem>();
        StatusFilters =
        [
            new CustomerStatusFilterOption(CustomerStatusFilter.All, "All Statuses"),
            new CustomerStatusFilterOption(CustomerStatusFilter.ActiveOnly, "Active Only"),
            new CustomerStatusFilterOption(CustomerStatusFilter.InactiveOnly, "Inactive Only")
        ];
        _selectedStatusFilter = StatusFilters[0];

        _loadCommand = new AsyncRelayCommand(() => LoadCustomersCoreAsync(clearSuccess: false), () => CanManageCustomers && !IsBusy);
        _searchCommand = new AsyncRelayCommand(ExecuteImmediateSearchAsync, () => CanManageCustomers && !IsBusy);
        _refreshCommand = new AsyncRelayCommand(() => LoadCustomersCoreAsync(clearSuccess: true), () => CanManageCustomers && !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(ClearFiltersAsync, () => CanManageCustomers && !IsBusy);
        _addCustomerCommand = new AsyncRelayCommand(AddCustomerAsync, () => CanManageCustomers && !IsBusy);
        _viewCustomerCommand = new AsyncRelayCommand(
            param => ViewCustomerAsync(ResolveTargetCustomer(param)),
            param => CanManageCustomers && !IsBusy && ResolveTargetCustomer(param) is not null);
        _editCustomerCommand = new AsyncRelayCommand(
            param => EditCustomerAsync(ResolveTargetCustomer(param)),
            param => CanManageCustomers && !IsBusy && ResolveTargetCustomer(param) is not null);
        _deactivateCustomerCommand = new AsyncRelayCommand(
            param => DeactivateCustomerAsync(ResolveTargetCustomer(param)),
            param => CanManageCustomers && !IsBusy && ResolveTargetCustomer(param) is { IsActive: true });
        _activateCustomerCommand = new AsyncRelayCommand(
            param => ActivateCustomerAsync(ResolveTargetCustomer(param)),
            param => CanManageCustomers && !IsBusy && ResolveTargetCustomer(param) is { IsActive: false });
        _emptyStateActionCommand = new AsyncRelayCommand(ExecuteEmptyStateActionAsync, () => CanManageCustomers && !IsBusy);

        if (!CanManageCustomers)
        {
            _accessDeniedMessage = AuthorizationDeniedException.DefaultMessage;
        }
    }

    public ObservableCollection<CustomerListItem> Customers { get; }

    public IReadOnlyList<CustomerStatusFilterOption> StatusFilters { get; }

    public bool CanManageCustomers =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManageCustomers);

    public bool IsAccessDenied => !CanManageCustomers;

    public string AccessDeniedMessage
    {
        get => _accessDeniedMessage;
        private set => SetProperty(ref _accessDeniedMessage, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                RefreshEmptyStateMetadata();

                if (_isInitialized && !_suppressAutoSearch && CanManageCustomers)
                {
                    ScheduleDebouncedSearch();
                }
            }
        }
    }

    public CustomerStatusFilterOption SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedStatusFilter, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                RefreshEmptyStateMetadata();

                if (_isInitialized && !_suppressAutoSearch && CanManageCustomers)
                {
                    CancelPendingDebounce();
                    _ = LoadCustomersCoreAsync(clearSuccess: true);
                }
            }
        }
    }

    public CustomerListItem? SelectedCustomer
    {
        get => _selectedCustomer;
        set
        {
            if (SetProperty(ref _selectedCustomer, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public int TotalCustomerCount
    {
        get => _totalCustomerCount;
        private set => SetProperty(ref _totalCustomerCount, value);
    }

    public int ActiveCustomerCount
    {
        get => _activeCustomerCount;
        private set => SetProperty(ref _activeCustomerCount, value);
    }

    public int InactiveCustomerCount
    {
        get => _inactiveCustomerCount;
        private set => SetProperty(ref _inactiveCustomerCount, value);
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

    public bool HasCustomers => Customers.Count > 0;

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText)
        || SelectedStatusFilter.Filter != CustomerStatusFilter.All;

    public bool IsEmptyStateVisible => CanManageCustomers && !IsBusy && !HasCustomers && !HasError;

    public string EmptyStateTitle => HasActiveFilters
        ? "No matching customers found."
        : "No customers registered yet.";

    public string EmptyStateDescription => HasActiveFilters
        ? "Adjust your search term or status filter, or clear filters to view all customers."
        : "Register repeat customers for quick POS lookup and purchase history, or continue processing walk-in sales without a customer profile.";

    public string EmptyStateActionText => HasActiveFilters ? "Clear Filters" : "+ Add Customer";

    public string RecordsSummary => Customers.Count == 1
        ? "Showing 1 customer"
        : $"Showing {Customers.Count} customers";

    public ICommand LoadCommand => _loadCommand;
    public ICommand SearchCommand => _searchCommand;
    public ICommand RefreshCommand => _refreshCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;
    public ICommand AddCustomerCommand => _addCustomerCommand;
    public ICommand ViewCustomerCommand => _viewCustomerCommand;
    public ICommand EditCustomerCommand => _editCustomerCommand;
    public ICommand DeactivateCustomerCommand => _deactivateCustomerCommand;
    public ICommand ActivateCustomerCommand => _activateCustomerCommand;
    public ICommand EmptyStateActionCommand => _emptyStateActionCommand;

    public async Task InitializeAsync()
    {
        if (!CanManageCustomers)
        {
            AccessDeniedMessage = AuthorizationDeniedException.DefaultMessage;
            OnPropertyChanged(nameof(CanManageCustomers));
            OnPropertyChanged(nameof(IsAccessDenied));
            OnPropertyChanged(nameof(IsEmptyStateVisible));
            RaiseCommandStates();
            return;
        }

        _isInitialized = true;
        await LoadCustomersCoreAsync(clearSuccess: false);
    }

    public async Task LoadCustomersAsync() =>
        await LoadCustomersCoreAsync(clearSuccess: false);

    private async Task ExecuteImmediateSearchAsync()
    {
        CancelPendingDebounce();
        await LoadCustomersCoreAsync(clearSuccess: true);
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

        await LoadCustomersCoreAsync(clearSuccess: true);
    }

    private async Task LoadCustomersCoreAsync(bool clearSuccess)
    {
        if (!CanManageCustomers)
        {
            AccessDeniedMessage = AuthorizationDeniedException.DefaultMessage;
            Customers.Clear();
            RefreshCollectionState();
            return;
        }

        CancellationTokenSource cts = new();
        CancellationTokenSource? previous = Interlocked.Exchange(ref _activeLoadCts, cts);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }

        long sequence = Interlocked.Increment(ref _loadSequence);

        try
        {
            if (clearSuccess)
            {
                SuccessMessage = string.Empty;
            }

            ErrorMessage = string.Empty;
            LoadingMessage = "Loading customers...";
            SetBusyState(true);

            CustomerSearchCriteria criteria = new(
                SearchTerm: string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
                StatusFilter: SelectedStatusFilter.Filter);

            Task<IReadOnlyList<CustomerListItem>> listTask = _customerService.SearchAsync(criteria, cts.Token);
            Task<CustomerStatusCountsDto> countsTask = _customerService.GetStatusCountsAsync(cts.Token);

            await Task.WhenAll(listTask, countsTask);

            if (cts.IsCancellationRequested || sequence != Volatile.Read(ref _loadSequence))
            {
                return;
            }

            uint? selectedId = SelectedCustomer?.CustomerId;
            Customers.Clear();
            foreach (CustomerListItem item in await listTask)
            {
                Customers.Add(item);
            }

            CustomerStatusCountsDto counts = await countsTask;
            TotalCustomerCount = counts.TotalCount;
            ActiveCustomerCount = counts.ActiveCount;
            InactiveCustomerCount = counts.InactiveCount;

            if (selectedId.HasValue)
            {
                SelectedCustomer = Customers.FirstOrDefault(c => c.CustomerId == selectedId.Value);
            }

            RefreshCollectionState();
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer search/refresh request.
        }
        catch (AuthorizationDeniedException ex)
        {
            if (sequence == Volatile.Read(ref _loadSequence))
            {
                AccessDeniedMessage = ex.Message;
                ErrorMessage = ex.Message;
                Customers.Clear();
                RefreshCollectionState();
            }
        }
        catch (Exception ex)
        {
            if (sequence == Volatile.Read(ref _loadSequence))
            {
                ErrorMessage = ex.Message;
                RefreshCollectionState();
            }
        }
        finally
        {
            if (sequence == Volatile.Read(ref _loadSequence))
            {
                SetBusyState(false);
            }
        }
    }

    public async Task AddCustomerAsync()
    {
        if (!EnsureAuthorized())
        {
            return;
        }

        bool saved = _customerDialogService.ShowAddCustomerDialog(_customerService);
        if (saved)
        {
            SuccessMessage = "Customer registered successfully.";
            await LoadCustomersCoreAsync(clearSuccess: false);
        }
    }

    public async Task ViewCustomerAsync(CustomerListItem? target)
    {
        if (target is null || !EnsureAuthorized())
        {
            return;
        }

        try
        {
            ErrorMessage = string.Empty;
            LoadingMessage = "Loading customer details...";
            SetBusyState(true);

            CustomerDetailsDto? details = await _customerService.GetDetailsAsync(target.CustomerId);
            if (details is null)
            {
                ErrorMessage = "This customer record was not found. Refreshing list...";
                SetBusyState(false);
                await LoadCustomersCoreAsync(clearSuccess: false);
                return;
            }

            IReadOnlyList<SaleListItem> history = await _customerService.GetSalesHistoryAsync(target.CustomerId);
            bool isStoreWideVisible = _authorizationService.HasPermission(Permission.ViewFinancialReports);

            SetBusyState(false);

            _customerDialogService.ShowCustomerDetailsDialog(
                details,
                history,
                _settingsService.CurrentSettings.DateFormat,
                isStoreWideVisible);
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
            if (IsBusy)
            {
                SetBusyState(false);
            }
        }
    }

    public async Task EditCustomerAsync(CustomerListItem? target)
    {
        if (target is null || !EnsureAuthorized())
        {
            return;
        }

        try
        {
            ErrorMessage = string.Empty;
            LoadingMessage = "Loading customer profile...";
            SetBusyState(true);

            CustomerDetailsDto? details = await _customerService.GetDetailsAsync(target.CustomerId);
            SetBusyState(false);

            if (details is null)
            {
                ErrorMessage = "This customer record no longer exists. Refreshing list...";
                await LoadCustomersCoreAsync(clearSuccess: false);
                return;
            }

            bool saved = _customerDialogService.ShowEditCustomerDialog(_customerService, details.Customer);
            if (saved)
            {
                SuccessMessage = $"Customer '{details.Customer.FullName}' updated successfully.";
                await LoadCustomersCoreAsync(clearSuccess: false);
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
            if (IsBusy)
            {
                SetBusyState(false);
            }
        }
    }

    public async Task DeactivateCustomerAsync(CustomerListItem? target)
    {
        if (target is null || !target.IsActive || !EnsureAuthorized())
        {
            return;
        }

        bool confirmed = _dialogService.Confirm(
            title: "Deactivate Customer?",
            message: $"Deactivate customer '{target.FullName}'?\n\n" +
                     "Inactive customers are excluded from new POS checkout selection, while all historical sales records remain preserved.",
            confirmText: "Deactivate",
            cancelText: "Cancel",
            isDestructive: true);

        if (!confirmed)
        {
            return;
        }

        try
        {
            ErrorMessage = string.Empty;
            SuccessMessage = string.Empty;
            LoadingMessage = "Deactivating customer...";
            SetBusyState(true);

            await _customerService.DeactivateAsync(target.CustomerId);

            SuccessMessage = $"Customer '{target.FullName}' deactivated. Historical records remain intact.";
            SetBusyState(false);
            await LoadCustomersCoreAsync(clearSuccess: false);
        }
        catch (AuthorizationDeniedException ex)
        {
            _dialogService.ShowAccessDenied(ex.Message);
            ErrorMessage = ex.Message;
            SetBusyState(false);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            SetBusyState(false);
        }
    }

    public async Task ActivateCustomerAsync(CustomerListItem? target)
    {
        if (target is null || target.IsActive || !EnsureAuthorized())
        {
            return;
        }

        bool confirmed = _dialogService.Confirm(
            title: "Reactivate Customer?",
            message: $"Reactivate customer '{target.FullName}' so they can be selected during POS checkout again?",
            confirmText: "Reactivate",
            cancelText: "Cancel",
            isDestructive: false);

        if (!confirmed)
        {
            return;
        }

        try
        {
            ErrorMessage = string.Empty;
            SuccessMessage = string.Empty;
            LoadingMessage = "Reactivating customer...";
            SetBusyState(true);

            await _customerService.ActivateAsync(target.CustomerId);

            SuccessMessage = $"Customer '{target.FullName}' reactivated successfully.";
            SetBusyState(false);
            await LoadCustomersCoreAsync(clearSuccess: false);
        }
        catch (AuthorizationDeniedException ex)
        {
            _dialogService.ShowAccessDenied(ex.Message);
            ErrorMessage = ex.Message;
            SetBusyState(false);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            SetBusyState(false);
        }
    }

    private Task ExecuteEmptyStateActionAsync() =>
        HasActiveFilters ? ClearFiltersAsync() : AddCustomerAsync();

    private bool EnsureAuthorized()
    {
        if (CanManageCustomers)
        {
            return true;
        }

        _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
        ErrorMessage = AuthorizationDeniedException.DefaultMessage;
        return false;
    }

    private void ScheduleDebouncedSearch()
    {
        CancelPendingDebounce();

        if (_searchDebounceDelay <= TimeSpan.Zero)
        {
            _ = LoadCustomersCoreAsync(clearSuccess: true);
            return;
        }

        CancellationTokenSource cts = new();
        _debounceCts = cts;
        _ = RunDebouncedSearchAsync(cts);
    }

    private async Task RunDebouncedSearchAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(_searchDebounceDelay, cts.Token);
            if (!cts.IsCancellationRequested)
            {
                await LoadCustomersCoreAsync(clearSuccess: true);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke.
        }
    }

    private void CancelPendingDebounce()
    {
        if (_debounceCts is not null)
        {
            _debounceCts.Cancel();
            _debounceCts.Dispose();
            _debounceCts = null;
        }
    }

    private CustomerListItem? ResolveTargetCustomer(object? parameter) =>
        parameter as CustomerListItem ?? SelectedCustomer;

    private void SetBusyState(bool busy)
    {
        IsBusy = busy;
        RaiseCommandStates();
        OnPropertyChanged(nameof(IsEmptyStateVisible));
    }

    private void RefreshCollectionState()
    {
        OnPropertyChanged(nameof(HasCustomers));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
        OnPropertyChanged(nameof(RecordsSummary));
        RefreshEmptyStateMetadata();
        RaiseCommandStates();
    }

    private void RefreshEmptyStateMetadata()
    {
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
        OnPropertyChanged(nameof(EmptyStateActionText));
    }

    private void RaiseCommandStates()
    {
        _loadCommand.RaiseCanExecuteChanged();
        _searchCommand.RaiseCanExecuteChanged();
        _refreshCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
        _addCustomerCommand.RaiseCanExecuteChanged();
        _viewCustomerCommand.RaiseCanExecuteChanged();
        _editCustomerCommand.RaiseCanExecuteChanged();
        _deactivateCustomerCommand.RaiseCanExecuteChanged();
        _activateCustomerCommand.RaiseCanExecuteChanged();
        _emptyStateActionCommand.RaiseCanExecuteChanged();
    }

    private static (
        ICustomerService CustomerService,
        IAuthorizationService Authorization,
        IDialogService Dialog,
        ICustomerDialogService CustomerDialog,
        ISettingsService Settings) CreateDefaultDependencies()
    {
        DatabaseConnection db = new();
        IAuthorizationService auth = AuthorizationService.Shared;
        IDialogService dialog = new DialogService();
        ICustomerService customerService = new CustomerService(
            new CustomerRepository(db),
            auth,
            PendingOperationTracker.Shared);
        ICustomerDialogService customerDialog = new CustomerDialogService(dialog);

        return (customerService, auth, dialog, customerDialog, SettingsService.Shared);
    }
}
