using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;

namespace MediCarePharmacy.ViewModels.Sales;

public sealed record SaleStatusFilterOption(SaleStatus? Status, string DisplayName);

public sealed record SalePaymentMethodFilterOption(PaymentMethod? Method, string DisplayName);

/// <summary>
/// Presentation row wrapper for <see cref="SaleListItem"/> inside the Sales History DataGrid.
/// </summary>
public sealed class SaleHistoryRowViewModel
{
    public SaleHistoryRowViewModel(SaleListItem item, bool canVoidSales, string dateFormat)
    {
        Item = item ?? throw new ArgumentNullException(nameof(item));
        SaleDateDisplay = FormatDateTime(item.SaleDate, dateFormat);
        GrandTotalDisplay = SalesCalculationService.FormatCurrency(item.TotalAmountLkr);
        ItemsSummaryDisplay = $"{item.LineCount} line(s) · {item.TotalUnits} unit(s)";
        CanVoidThisSale = canVoidSales && item.Status == SaleStatus.Completed;
    }

    public SaleListItem Item { get; }
    public uint SaleId => Item.SaleId;
    public string InvoiceNumber => Item.InvoiceNumber;
    public string SaleDateDisplay { get; }
    public string CustomerDisplayName => Item.CustomerDisplayName;
    public string CashierDisplayName => string.IsNullOrWhiteSpace(Item.CashierFullName)
        ? Item.CashierUsername
        : Item.CashierFullName;
    public string ItemsSummaryDisplay { get; }
    public string GrandTotalDisplay { get; }
    public string PaymentMethodsSummary => Item.PaymentMethodsSummary;
    public SaleStatus Status => Item.Status;
    public string StatusLabel => Item.StatusLabel;
    public string StatusBadgeState => Item.StatusBadgeState;
    public bool CanVoidThisSale { get; }

    private static string FormatDateTime(DateTime dt, string dateFormat)
    {
        string fmt = string.IsNullOrWhiteSpace(dateFormat) ? "yyyy-MM-dd" : dateFormat;
        try
        {
            return dt.ToString($"{fmt} HH:mm", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
    }
}

/// <summary>
/// ViewModel for the Sales History tab hosted inside <see cref="SalesPosViewModel"/>.
/// Enforces role-scoped history (Cashiers/Pharmacists see only their own transactions;
/// Administrators see store-wide history, Cashier filter, historical COGS/Gross Profit in details,
/// and the Administrator-only full-sale void workflow).
/// </summary>
public sealed class SalesHistoryViewModel : BaseViewModel
{
    private static readonly SaleCustomerFilterItem AllCustomersOption = new(null, "All Customers");
    private static readonly SaleCashierFilterItem AllCashiersOption = new(null, "All Cashiers");

    private static readonly SaleStatusFilterOption AllStatusesOption = new(null, "All Statuses");
    private static readonly SalePaymentMethodFilterOption AllPaymentMethodsOption = new(null, "All Payments");

    private readonly ISaleService _saleService;
    private readonly IAuthorizationService _authorizationService;
    private readonly ISessionService _sessionService;
    private readonly IDialogService _dialogService;
    private readonly IPosDialogService _posDialogService;
    private readonly ISettingsService _settingsService;
    private readonly ISaleVoidReturnPolicy _voidReturnPolicy;

    private readonly AsyncRelayCommand _searchCommand;
    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;
    private readonly AsyncRelayCommand _viewDetailsCommand;
    private readonly AsyncRelayCommand _reprintInvoiceCommand;
    private readonly AsyncRelayCommand _voidSaleCommand;

    private CancellationTokenSource? _loadCts;
    private long _loadSequence;
    private bool _suppressAutoReload;
    private bool _isInitialized;

    private string _searchText = string.Empty;
    private SaleCustomerFilterItem _selectedCustomerFilter = AllCustomersOption;
    private SaleCashierFilterItem _selectedCashierFilter = AllCashiersOption;
    private SaleStatusFilterOption _selectedStatusFilter = AllStatusesOption;
    private SalePaymentMethodFilterOption _selectedPaymentMethodFilter = AllPaymentMethodsOption;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private SaleHistoryRowViewModel? _selectedSale;

    private int _totalSalesCount;
    private int _completedSalesCount;
    private int _voidedSalesCount;
    private decimal _completedRevenueLkr;

    private string _dateRangeError = string.Empty;
    private string _errorMessage = string.Empty;
    private string _statusMessage = string.Empty;
    private string _loadingMessage = "Loading sales history...";

    public SalesHistoryViewModel(
        ISaleService saleService,
        IAuthorizationService authorizationService,
        ISessionService sessionService,
        IDialogService dialogService,
        IPosDialogService posDialogService,
        ISettingsService? settingsService = null,
        ISaleVoidReturnPolicy? voidReturnPolicy = null)
    {
        _saleService = saleService ?? throw new ArgumentNullException(nameof(saleService));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _posDialogService = posDialogService ?? throw new ArgumentNullException(nameof(posDialogService));
        _settingsService = settingsService ?? SettingsService.Shared;
        _voidReturnPolicy = voidReturnPolicy ?? new DefaultSupervisedSaleVoidReturnPolicy();

        PageTitle = "Sales History";
        PageSubtitle = "Search completed and voided invoices, inspect persisted details, and reprint historical receipts.";

        Sales = new ObservableCollection<SaleHistoryRowViewModel>();
        CustomerFilters = new ObservableCollection<SaleCustomerFilterItem> { AllCustomersOption };
        CashierFilters = new ObservableCollection<SaleCashierFilterItem> { AllCashiersOption };

        StatusFilters = new ObservableCollection<SaleStatusFilterOption>
        {
            AllStatusesOption,
            new(SaleStatus.Completed, "Completed"),
            new(SaleStatus.Voided, "Voided")
        };

        PaymentMethodFilters = new ObservableCollection<SalePaymentMethodFilterOption>
        {
            AllPaymentMethodsOption,
            new(PaymentMethod.Cash, "Cash"),
            new(PaymentMethod.Card, "Card"),
            new(PaymentMethod.BankTransfer, "Bank Transfer"),
            new(PaymentMethod.MobilePayment, "Mobile Payment")
        };

        _searchCommand = new AsyncRelayCommand(LoadSalesAsync, () => CanProcessSales && !IsBusy);
        _refreshCommand = new AsyncRelayCommand(RefreshAllAsync, () => CanProcessSales && !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(ClearFiltersAsync, () => CanProcessSales && !IsBusy && HasActiveFilters);
        _viewDetailsCommand = new AsyncRelayCommand(
            param => OpenSaleDetailsAsync(param as SaleHistoryRowViewModel ?? SelectedSale),
            param => CanProcessSales && !IsBusy && (param is SaleHistoryRowViewModel || SelectedSale is not null));
        _reprintInvoiceCommand = new AsyncRelayCommand(
            param => ReprintInvoiceAsync(param as SaleHistoryRowViewModel ?? SelectedSale),
            param => CanProcessSales && !IsBusy && (param is SaleHistoryRowViewModel || SelectedSale is not null));
        _voidSaleCommand = new AsyncRelayCommand(
            param => OpenVoidSaleDialogAsync(param as SaleHistoryRowViewModel ?? SelectedSale),
            param => CanVoidSales && !IsBusy && ResolveVoidTarget(param) is not null);
    }

    /// <summary>
    /// Raised after an Administrator commits a full-sale void so parent POS views can refresh catalog stock.
    /// </summary>
    public event EventHandler<uint>? SaleVoided;

    public ObservableCollection<SaleHistoryRowViewModel> Sales { get; }
    public ObservableCollection<SaleCustomerFilterItem> CustomerFilters { get; }
    public ObservableCollection<SaleCashierFilterItem> CashierFilters { get; }
    public ObservableCollection<SaleStatusFilterOption> StatusFilters { get; }
    public ObservableCollection<SalePaymentMethodFilterOption> PaymentMethodFilters { get; }

    public bool CanProcessSales =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ProcessSales);

    public bool CanViewAllSalesHistory =>
        CanProcessSales
        && _authorizationService.HasPermission(Permission.ViewFinancialReports);

    public bool CanViewFinancialMargins => CanViewAllSalesHistory;

    public bool CanVoidSales =>
        CanProcessSales
        && _authorizationService.IsInRole(SystemRole.Administrator)
        && _authorizationService.HasPermission(Permission.ViewFinancialReports);

    public string ScopeBannerText => CanViewAllSalesHistory
        ? "Store-wide sales history (Administrator scope). Voided invoices remain visible for audit and are excluded from completed revenue."
        : "Showing only transactions processed under your own account (row-level cashier scope).";

    public string RevenueCardTitle => CanViewAllSalesHistory
        ? "Completed Revenue (Store-Wide)"
        : "Completed Revenue (Your Sales)";

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                NotifyFilterStateChanged();
            }
        }
    }

    public SaleCustomerFilterItem SelectedCustomerFilter
    {
        get => _selectedCustomerFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedCustomerFilter, value))
            {
                NotifyFilterStateChanged();
                TriggerAutoReloadIfReady();
            }
        }
    }

    public SaleCashierFilterItem SelectedCashierFilter
    {
        get => _selectedCashierFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedCashierFilter, value))
            {
                NotifyFilterStateChanged();
                TriggerAutoReloadIfReady();
            }
        }
    }

    public SaleStatusFilterOption SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedStatusFilter, value))
            {
                NotifyFilterStateChanged();
                TriggerAutoReloadIfReady();
            }
        }
    }

    public SalePaymentMethodFilterOption SelectedPaymentMethodFilter
    {
        get => _selectedPaymentMethodFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedPaymentMethodFilter, value))
            {
                NotifyFilterStateChanged();
                TriggerAutoReloadIfReady();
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
                ValidateDateRange();
                NotifyFilterStateChanged();
                if (!HasDateRangeError)
                {
                    TriggerAutoReloadIfReady();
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
                ValidateDateRange();
                NotifyFilterStateChanged();
                if (!HasDateRangeError)
                {
                    TriggerAutoReloadIfReady();
                }
            }
        }
    }

    public SaleHistoryRowViewModel? SelectedSale
    {
        get => _selectedSale;
        set
        {
            if (SetProperty(ref _selectedSale, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public int TotalSalesCount
    {
        get => _totalSalesCount;
        private set => SetProperty(ref _totalSalesCount, value);
    }

    public int CompletedSalesCount
    {
        get => _completedSalesCount;
        private set => SetProperty(ref _completedSalesCount, value);
    }

    public int VoidedSalesCount
    {
        get => _voidedSalesCount;
        private set => SetProperty(ref _voidedSalesCount, value);
    }

    public decimal CompletedRevenueLkr
    {
        get => _completedRevenueLkr;
        private set
        {
            if (SetProperty(ref _completedRevenueLkr, value))
            {
                OnPropertyChanged(nameof(CompletedRevenueDisplay));
            }
        }
    }

    public string CompletedRevenueDisplay => SalesCalculationService.FormatCurrency(CompletedRevenueLkr);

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

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public string LoadingMessage
    {
        get => _loadingMessage;
        private set => SetProperty(ref _loadingMessage, value);
    }

    public bool HasSales => Sales.Count > 0;
    public bool IsEmptyStateVisible => CanProcessSales && !IsBusy && !HasSales && !HasError && !HasDateRangeError;

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText)
        || SelectedCustomerFilter.CustomerId.HasValue
        || (CanViewAllSalesHistory && SelectedCashierFilter.CashierUserId.HasValue)
        || SelectedStatusFilter.Status.HasValue
        || SelectedPaymentMethodFilter.Method.HasValue
        || FromDate.HasValue
        || ToDate.HasValue;

    public string EmptyStateTitle => HasActiveFilters
        ? "No matching sales transactions found."
        : "No sales transactions recorded yet.";

    public string EmptyStateDescription => HasActiveFilters
        ? "Try adjusting or clearing your invoice search, date range, payment method, or status filters."
        : "Completed POS transactions will appear here automatically for inspection and invoice reprinting.";

    public string RecordsSummary => Sales.Count == 0
        ? "Showing 0 sales records."
        : $"Showing {Sales.Count} of {TotalSalesCount} matching sale(s) (newest first).";

    public ICommand SearchCommand => _searchCommand;
    public ICommand RefreshCommand => _refreshCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;
    public ICommand ViewDetailsCommand => _viewDetailsCommand;
    public ICommand ReprintInvoiceCommand => _reprintInvoiceCommand;
    public ICommand VoidSaleCommand => _voidSaleCommand;

    public async Task InitializeAsync()
    {
        if (!CanProcessSales)
        {
            ClearStateOnSessionChange();
            return;
        }

        _isInitialized = true;
        await RefreshAllAsync();
    }

    public async Task RefreshAllAsync()
    {
        if (!CanProcessSales)
        {
            ClearStateOnSessionChange();
            return;
        }

        await LoadFilterLookupsAsync();
        await LoadSalesAsync();
    }

    public async Task LoadFilterLookupsAsync()
    {
        if (!CanProcessSales)
        {
            return;
        }

        try
        {
            IReadOnlyList<SaleCustomerFilterItem> customers = await _saleService.GetHistoryFilterCustomersAsync();
            IReadOnlyList<SaleCashierFilterItem> cashiers = CanViewAllSalesHistory
                ? await _saleService.GetHistoryFilterCashiersAsync()
                : Array.Empty<SaleCashierFilterItem>();

            uint? prevCustomerId = SelectedCustomerFilter?.CustomerId;
            uint? prevCashierId = SelectedCashierFilter?.CashierUserId;

            _suppressAutoReload = true;
            try
            {
                CustomerFilters.Clear();
                CustomerFilters.Add(AllCustomersOption);
                foreach (SaleCustomerFilterItem c in customers)
                {
                    CustomerFilters.Add(c);
                }

                SelectedCustomerFilter = prevCustomerId.HasValue
                    ? CustomerFilters.FirstOrDefault(c => c.CustomerId == prevCustomerId.Value) ?? AllCustomersOption
                    : AllCustomersOption;

                CashierFilters.Clear();
                CashierFilters.Add(AllCashiersOption);
                foreach (SaleCashierFilterItem u in cashiers)
                {
                    CashierFilters.Add(u);
                }

                SelectedCashierFilter = prevCashierId.HasValue
                    ? CashierFilters.FirstOrDefault(u => u.CashierUserId == prevCashierId.Value) ?? AllCashiersOption
                    : AllCashiersOption;
            }
            finally
            {
                _suppressAutoReload = false;
            }
        }
        catch
        {
            // Keep default All options; LoadSalesAsync surfaces connectivity or RBAC errors cleanly.
        }
    }

    public async Task LoadSalesAsync()
    {
        if (!CanProcessSales)
        {
            ClearStateOnSessionChange();
            return;
        }

        if (!ValidateDateRange())
        {
            return;
        }

        CancellationTokenSource cts = new();
        CancellationTokenSource? previous = Interlocked.Exchange(ref _loadCts, cts);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }

        long seq = Interlocked.Increment(ref _loadSequence);

        try
        {
            IsBusy = true;
            LoadingMessage = "Loading sales history...";
            ErrorMessage = string.Empty;
            RaiseCommandStates();

            SaleSearchCriteria criteria = BuildSearchCriteria();
            IReadOnlyList<SaleListItem> list = await _saleService.SearchSalesAsync(criteria, cts.Token);
            SaleHistorySummaryDto summary = await _saleService.GetSalesHistorySummaryAsync(criteria, cts.Token);

            if (cts.IsCancellationRequested || seq != Volatile.Read(ref _loadSequence))
            {
                return;
            }

            string dateFormat = _settingsService.CurrentSettings.DateFormat;
            bool canVoid = CanVoidSales;
            uint? previousSelectedId = SelectedSale?.SaleId;

            Sales.Clear();
            foreach (SaleListItem item in list)
            {
                Sales.Add(new SaleHistoryRowViewModel(item, canVoid, dateFormat));
            }

            SelectedSale = previousSelectedId.HasValue
                ? Sales.FirstOrDefault(r => r.SaleId == previousSelectedId.Value)
                : null;

            TotalSalesCount = summary.TotalSaleCount;
            CompletedSalesCount = summary.CompletedSaleCount;
            VoidedSalesCount = summary.VoidedSaleCount;
            CompletedRevenueLkr = summary.TotalCompletedRevenueLkr;

            NotifyResultsChanged();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer filter/search request.
        }
        catch (Exception ex)
        {
            if (seq == Volatile.Read(ref _loadSequence))
            {
                ErrorMessage = ex.Message;
                Sales.Clear();
                TotalSalesCount = 0;
                CompletedSalesCount = 0;
                VoidedSalesCount = 0;
                CompletedRevenueLkr = 0m;
                NotifyResultsChanged();
            }
        }
        finally
        {
            if (seq == Volatile.Read(ref _loadSequence))
            {
                IsBusy = false;
                NotifyResultsChanged();
                RaiseCommandStates();
            }
        }
    }

    public async Task ClearFiltersAsync()
    {
        _suppressAutoReload = true;
        try
        {
            SearchText = string.Empty;
            SelectedCustomerFilter = AllCustomersOption;
            SelectedCashierFilter = AllCashiersOption;
            SelectedStatusFilter = AllStatusesOption;
            SelectedPaymentMethodFilter = AllPaymentMethodsOption;
            FromDate = null;
            ToDate = null;
            DateRangeError = string.Empty;
            StatusMessage = string.Empty;
        }
        finally
        {
            _suppressAutoReload = false;
        }

        NotifyFilterStateChanged();
        await LoadSalesAsync();
    }

    public async Task OpenSaleDetailsAsync(SaleHistoryRowViewModel? row)
    {
        if (row is null || !CanProcessSales)
        {
            return;
        }

        try
        {
            IsBusy = true;
            LoadingMessage = $"Loading details for {row.InvoiceNumber}...";
            ErrorMessage = string.Empty;
            RaiseCommandStates();

            SaleDetailsDto? details = await _saleService.GetSaleDetailsAsync(row.SaleId);
            if (details is null)
            {
                ErrorMessage = $"Invoice {row.InvoiceNumber} could not be found.";
                return;
            }

            SaleDetailsViewModel detailsVm = new(
                sale: details,
                canViewFinancialMargins: CanViewFinancialMargins,
                dateFormat: _settingsService.CurrentSettings.DateFormat,
                onReprintInvoice: ReprintInvoiceBySaleIdAsync);

            _posDialogService.ShowSaleDetailsDialog(detailsVm);
        }
        catch (AuthorizationDeniedException ex)
        {
            _dialogService.ShowAccessDenied(ex.Message);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    public async Task ReprintInvoiceAsync(SaleHistoryRowViewModel? row)
    {
        if (row is null || !CanProcessSales)
        {
            return;
        }

        try
        {
            IsBusy = true;
            LoadingMessage = $"Preparing invoice {row.InvoiceNumber}...";
            ErrorMessage = string.Empty;
            RaiseCommandStates();

            await ReprintInvoiceBySaleIdAsync(row.SaleId);
        }
        catch (AuthorizationDeniedException ex)
        {
            _dialogService.ShowAccessDenied(ex.Message);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    public async Task OpenVoidSaleDialogAsync(SaleHistoryRowViewModel? row)
    {
        SaleHistoryRowViewModel? target = ResolveVoidTarget(row);
        if (target is null)
        {
            return;
        }

        if (!CanVoidSales)
        {
            _dialogService.ShowAccessDenied("Only authorized Administrators can void completed sales.");
            return;
        }

        try
        {
            IsBusy = true;
            LoadingMessage = $"Loading sale {target.InvoiceNumber} for void review...";
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            RaiseCommandStates();

            SaleDetailsDto? details = await _saleService.GetSaleDetailsAsync(target.SaleId);
            if (details is null)
            {
                ErrorMessage = $"Invoice {target.InvoiceNumber} could not be found.";
                return;
            }

            if (details.Status == SaleStatus.Voided)
            {
                StatusMessage = $"Invoice {details.InvoiceNumber} has already been voided.";
                await LoadSalesAsync();
                return;
            }

            VoidSaleViewModel voidVm = new(
                sale: details,
                saleService: _saleService,
                voidReturnPolicy: _voidReturnPolicy,
                dateFormat: _settingsService.CurrentSettings.DateFormat);

            bool voided = _posDialogService.ShowVoidSaleDialog(voidVm);
            if (voided || voidVm.VoidCompleted)
            {
                StatusMessage = $"Invoice {details.InvoiceNumber} was voided and associated payments marked as REFUNDED.";
                await LoadSalesAsync();
                SaleVoided?.Invoke(this, details.SaleId);
            }
        }
        catch (AuthorizationDeniedException ex)
        {
            _dialogService.ShowAccessDenied(ex.Message);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    public void ClearStateOnSessionChange()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;

        Sales.Clear();
        CustomerFilters.Clear();
        CustomerFilters.Add(AllCustomersOption);
        CashierFilters.Clear();
        CashierFilters.Add(AllCashiersOption);

        _suppressAutoReload = true;
        try
        {
            _searchText = string.Empty;
            _selectedCustomerFilter = AllCustomersOption;
            _selectedCashierFilter = AllCashiersOption;
            _selectedStatusFilter = AllStatusesOption;
            _selectedPaymentMethodFilter = AllPaymentMethodsOption;
            _fromDate = null;
            _toDate = null;
            _selectedSale = null;
        }
        finally
        {
            _suppressAutoReload = false;
        }

        TotalSalesCount = 0;
        CompletedSalesCount = 0;
        VoidedSalesCount = 0;
        CompletedRevenueLkr = 0m;
        DateRangeError = string.Empty;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        _isInitialized = false;

        OnPropertyChanged(nameof(CanProcessSales));
        OnPropertyChanged(nameof(CanViewAllSalesHistory));
        OnPropertyChanged(nameof(CanViewFinancialMargins));
        OnPropertyChanged(nameof(CanVoidSales));
        OnPropertyChanged(nameof(ScopeBannerText));
        OnPropertyChanged(nameof(RevenueCardTitle));
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(SelectedCustomerFilter));
        OnPropertyChanged(nameof(SelectedCashierFilter));
        OnPropertyChanged(nameof(SelectedStatusFilter));
        OnPropertyChanged(nameof(SelectedPaymentMethodFilter));
        OnPropertyChanged(nameof(FromDate));
        OnPropertyChanged(nameof(ToDate));
        OnPropertyChanged(nameof(SelectedSale));
        NotifyFilterStateChanged();
        NotifyResultsChanged();
        RaiseCommandStates();
    }

    public void Detach()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
    }

    private async Task ReprintInvoiceBySaleIdAsync(uint saleId)
    {
        SaleInvoiceDto? invoice = await _saleService.GetSaleInvoiceAsync(saleId);
        if (invoice is null)
        {
            throw new InvalidOperationException("Invoice record could not be loaded from the database.");
        }

        _posDialogService.ShowInvoiceReceiptDialog(invoice, _settingsService.CurrentSettings.DateFormat);
    }

    private SaleSearchCriteria BuildSearchCriteria()
    {
        return new SaleSearchCriteria(
            SearchTerm: string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
            CustomerId: SelectedCustomerFilter?.CustomerId,
            CashierUserId: CanViewAllSalesHistory ? SelectedCashierFilter?.CashierUserId : null,
            Status: SelectedStatusFilter?.Status,
            PaymentMethod: SelectedPaymentMethodFilter?.Method,
            FromDate: FromDate?.Date,
            ToDate: ToDate?.Date);
    }

    private bool ValidateDateRange()
    {
        if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
        {
            DateRangeError = "From Date cannot be later than To Date.";
            return false;
        }

        DateRangeError = string.Empty;
        return true;
    }

    private SaleHistoryRowViewModel? ResolveVoidTarget(object? param)
    {
        SaleHistoryRowViewModel? candidate = param as SaleHistoryRowViewModel ?? SelectedSale;
        if (candidate is null || candidate.Status != SaleStatus.Completed)
        {
            return null;
        }

        return candidate;
    }

    private void TriggerAutoReloadIfReady()
    {
        if (_isInitialized && !_suppressAutoReload && CanProcessSales)
        {
            _ = LoadSalesAsync();
        }
    }

    private void NotifyFilterStateChanged()
    {
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
        _clearFiltersCommand.RaiseCanExecuteChanged();
    }

    private void NotifyResultsChanged()
    {
        OnPropertyChanged(nameof(HasSales));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
        OnPropertyChanged(nameof(RecordsSummary));
    }

    private void RaiseCommandStates()
    {
        _searchCommand.RaiseCanExecuteChanged();
        _refreshCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
        _viewDetailsCommand.RaiseCanExecuteChanged();
        _reprintInvoiceCommand.RaiseCanExecuteChanged();
        _voidSaleCommand.RaiseCanExecuteChanged();
    }
}
