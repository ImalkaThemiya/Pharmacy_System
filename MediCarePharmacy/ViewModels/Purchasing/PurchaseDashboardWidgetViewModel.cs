using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Navigation;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Contracts;
using MediCarePharmacy.ViewModels.Reports;

namespace MediCarePharmacy.ViewModels.Purchasing;

/// <summary>
/// Permission-scoped Dashboard widget ViewModel owned by Member 03 (Suppliers &amp; Purchases).
/// Displays live RECEIVED-only purchasing KPIs, recently received purchases, monthly expenditure
/// trend, and permission-controlled quick actions reusing existing navigation destinations and dialogs.
/// </summary>
public sealed class PurchaseDashboardWidgetViewModel : BaseViewModel
{
    private const double MaxTrendBarWidth = 190.0;

    private readonly IPurchaseSummaryService _summaryService;
    private readonly IAuthorizationService _authorizationService;
    private readonly INavigationService? _navigationService;
    private readonly ISupplierService? _supplierService;
    private readonly ISupplierDialogService? _supplierDialogService;
    private readonly IPurchaseService? _purchaseService;
    private readonly IPurchaseDialogService _purchaseDialogService;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService _settingsService;

    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _addSupplierCommand;
    private readonly AsyncRelayCommand _newPurchaseCommand;
    private readonly RelayCommand _viewPurchaseHistoryCommand;
    private readonly RelayCommand _viewPurchaseReportsCommand;
    private readonly AsyncRelayCommand _viewRecentPurchaseDetailsCommand;

    private CancellationTokenSource? _activeLoadCts;
    private long _loadSequence;

    private int _activeSuppliersCount;
    private int _totalReceivedPurchasesCount;
    private int _todayPurchaseCount;
    private decimal _todayExpenditureLkr;
    private int _monthPurchaseCount;
    private decimal _monthExpenditureLkr;
    private string _errorMessage = string.Empty;

    public PurchaseDashboardWidgetViewModel(
        IAuthorizationService authorizationService,
        IPurchaseSummaryService? summaryService = null,
        INavigationService? navigationService = null,
        ISupplierService? supplierService = null,
        ISupplierDialogService? supplierDialogService = null,
        IPurchaseService? purchaseService = null,
        IPurchaseDialogService? purchaseDialogService = null,
        IDialogService? dialogService = null,
        ISettingsService? settingsService = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _summaryService = summaryService ?? new PurchaseSummaryService(
            new PurchaseReportRepository(new DatabaseConnection()),
            _authorizationService);
        _navigationService = navigationService;
        _supplierService = supplierService;
        _supplierDialogService = supplierDialogService;
        _purchaseService = purchaseService;
        _purchaseDialogService = purchaseDialogService ?? new PurchaseDialogService();
        _dialogService = dialogService ?? new DialogService();
        _settingsService = settingsService ?? SettingsService.Shared;

        RecentReceivedPurchases = new ObservableCollection<PurchaseHistoryRow>();
        MonthlyTrendPoints = new ObservableCollection<PurchaseChartBarPoint>();

        _refreshCommand = new AsyncRelayCommand(LoadAsync, () => CanViewPurchasingMetrics && !IsBusy);
        _addSupplierCommand = new AsyncRelayCommand(ExecuteAddSupplierAsync, () => CanAddSupplier && !IsBusy);
        _newPurchaseCommand = new AsyncRelayCommand(ExecuteNewPurchaseAsync, () => CanCreateNewPurchase && !IsBusy);
        _viewPurchaseHistoryCommand = new RelayCommand(_ => ExecuteViewPurchaseHistory(), _ => CanViewPurchaseHistory && !IsBusy);
        _viewPurchaseReportsCommand = new RelayCommand(_ => ExecuteViewPurchaseReports(), _ => CanViewPurchaseReports && !IsBusy);
        _viewRecentPurchaseDetailsCommand = new AsyncRelayCommand(
            param => ExecuteViewRecentDetailsAsync(param as PurchaseHistoryRow),
            param => CanViewPurchaseHistory && _purchaseService is not null && !IsBusy && param is PurchaseHistoryRow);
    }

    public ObservableCollection<PurchaseHistoryRow> RecentReceivedPurchases { get; }

    public ObservableCollection<PurchaseChartBarPoint> MonthlyTrendPoints { get; }

    public bool CanViewPurchasingMetrics =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewPurchaseReports);

    public bool CanAddSupplier =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManageSuppliers)
        && _supplierService is not null
        && _supplierDialogService is not null;

    public bool CanCreateNewPurchase =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManagePurchases)
        && _authorizationService.HasPermission(Permission.ReceiveStock)
        && _navigationService?.CanNavigateTo(NavigationKey.Purchases) == true;

    public bool CanViewPurchaseHistory =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManagePurchases)
        && _navigationService?.CanNavigateTo(NavigationKey.Purchases) == true;

    public bool CanViewPurchaseReports =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewPurchaseReports)
        && _navigationService?.CanNavigateTo(NavigationKey.Reports) == true;

    public bool HasAnyQuickAction =>
        CanAddSupplier || CanCreateNewPurchase || CanViewPurchaseHistory || CanViewPurchaseReports;

    public bool HasAnyPurchasingAccess =>
        CanViewPurchasingMetrics || HasAnyQuickAction;

    public int ActiveSuppliersCount
    {
        get => _activeSuppliersCount;
        private set => SetProperty(ref _activeSuppliersCount, value);
    }

    public int TotalReceivedPurchasesCount
    {
        get => _totalReceivedPurchasesCount;
        private set => SetProperty(ref _totalReceivedPurchasesCount, value);
    }

    public int TodayPurchaseCount
    {
        get => _todayPurchaseCount;
        private set
        {
            if (SetProperty(ref _todayPurchaseCount, value))
            {
                OnPropertyChanged(nameof(TodayPurchaseCountLabel));
            }
        }
    }

    public decimal TodayExpenditureLkr
    {
        get => _todayExpenditureLkr;
        private set
        {
            if (SetProperty(ref _todayExpenditureLkr, value))
            {
                OnPropertyChanged(nameof(TodayExpenditureDisplay));
            }
        }
    }

    public int MonthPurchaseCount
    {
        get => _monthPurchaseCount;
        private set
        {
            if (SetProperty(ref _monthPurchaseCount, value))
            {
                OnPropertyChanged(nameof(MonthPurchaseCountLabel));
            }
        }
    }

    public decimal MonthExpenditureLkr
    {
        get => _monthExpenditureLkr;
        private set
        {
            if (SetProperty(ref _monthExpenditureLkr, value))
            {
                OnPropertyChanged(nameof(MonthExpenditureDisplay));
            }
        }
    }

    public string TodayExpenditureDisplay => PurchaseCalculationService.FormatCurrency(TodayExpenditureLkr);

    public string MonthExpenditureDisplay => PurchaseCalculationService.FormatCurrency(MonthExpenditureLkr);

    public string TodayPurchaseCountLabel => TodayPurchaseCount == 1
        ? "1 received purchase today"
        : $"{TodayPurchaseCount} received purchases today";

    public string MonthPurchaseCountLabel => MonthPurchaseCount == 1
        ? "1 received purchase this month"
        : $"{MonthPurchaseCount} received purchases this month";

    public bool HasRecentPurchases => RecentReceivedPurchases.Count > 0;

    public bool IsRecentPurchasesEmpty => !IsBusy && !HasError && RecentReceivedPurchases.Count == 0;

    public bool HasTrendData => MonthlyTrendPoints.Count > 0;

    public bool CanOpenRecentDetails => CanViewPurchaseHistory && _purchaseService is not null;

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
                OnPropertyChanged(nameof(IsRecentPurchasesEmpty));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public ICommand RefreshCommand => _refreshCommand;
    public ICommand AddSupplierCommand => _addSupplierCommand;
    public ICommand NewPurchaseCommand => _newPurchaseCommand;
    public ICommand ViewPurchaseHistoryCommand => _viewPurchaseHistoryCommand;
    public ICommand ViewPurchaseReportsCommand => _viewPurchaseReportsCommand;
    public ICommand ViewRecentPurchaseDetailsCommand => _viewRecentPurchaseDetailsCommand;

    public async Task LoadAsync()
    {
        if (!CanViewPurchasingMetrics)
        {
            ClearMetrics();
            ErrorMessage = string.Empty;
            NotifyCollectionState();
            return;
        }

        CancellationTokenSource cts = new();
        CancellationTokenSource? previous = Interlocked.Exchange(ref _activeLoadCts, cts);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }

        long seq = Interlocked.Increment(ref _loadSequence);

        try
        {
            SetBusyState(true);
            ErrorMessage = string.Empty;

            PurchaseDashboardSummary summary = await _summaryService.GetDashboardSummaryAsync(cts.Token);

            if (cts.IsCancellationRequested || seq != Volatile.Read(ref _loadSequence))
            {
                return;
            }

            ActiveSuppliersCount = summary.ActiveSuppliersCount;
            TotalReceivedPurchasesCount = summary.TotalReceivedPurchasesCount;
            TodayPurchaseCount = summary.TodayPurchaseCount;
            TodayExpenditureLkr = summary.TodayNetExpenditureLkr;
            MonthPurchaseCount = summary.MonthPurchaseCount;
            MonthExpenditureLkr = summary.MonthNetExpenditureLkr;

            string activeDateFormat = SupportedDateFormats.IsSupported(_settingsService.CurrentSettings.DateFormat)
                ? _settingsService.CurrentSettings.DateFormat.Trim()
                : SupportedDateFormats.IsoDate;

            RecentReceivedPurchases.Clear();
            if (summary.RecentReceivedPurchases is not null)
            {
                foreach (PurchaseListItem item in summary.RecentReceivedPurchases)
                {
                    RecentReceivedPurchases.Add(new PurchaseHistoryRow(
                        PurchaseId: item.PurchaseId,
                        PurchaseNumber: item.PurchaseNumber,
                        SupplierId: item.SupplierId,
                        SupplierCode: item.SupplierCode,
                        SupplierName: item.SupplierName,
                        SupplierInvoiceNumberDisplay: string.IsNullOrWhiteSpace(item.SupplierInvoiceNumber) ? "—" : item.SupplierInvoiceNumber,
                        PurchaseDate: item.PurchaseDate,
                        PurchaseDateDisplay: item.PurchaseDate.ToString(activeDateFormat, CultureInfo.InvariantCulture),
                        LineCount: item.LineCount,
                        TotalUnits: item.TotalUnits,
                        TotalItemsDisplay: $"{item.LineCount} ({item.TotalUnits}u)",
                        SubtotalAmountLkr: item.SubtotalAmountLkr,
                        DiscountAmountLkr: item.DiscountAmountLkr,
                        TotalAmountLkr: item.TotalAmountLkr,
                        GrandTotalDisplay: PurchaseCalculationService.FormatCurrency(item.TotalAmountLkr),
                        Status: item.Status,
                        StatusLabel: item.Status.ToDisplayLabel(),
                        StatusBadgeState: "Success",
                        RecordedByUsername: item.RecordedByUsername));
                }
            }

            MonthlyTrendPoints.Clear();
            IReadOnlyList<PurchasePeriodReportItem> trend = summary.MonthlyExpenditureTrend ?? Array.Empty<PurchasePeriodReportItem>();
            if (trend.Count > 0)
            {
                decimal maxVal = trend.Max(t => t.NetPurchaseExpenditureLkr);
                foreach (PurchasePeriodReportItem period in trend)
                {
                    double width = maxVal > 0m
                        ? Math.Max(6.0, (double)(period.NetPurchaseExpenditureLkr / maxVal) * MaxTrendBarWidth)
                        : 6.0;

                    MonthlyTrendPoints.Add(new PurchaseChartBarPoint(
                        Label: period.PeriodLabel,
                        AmountLkr: period.NetPurchaseExpenditureLkr,
                        AmountDisplay: PurchaseCalculationService.FormatCurrency(period.NetPurchaseExpenditureLkr),
                        SecondaryMeta: $"{period.PurchaseCount} PO(s)",
                        BarWidth: width));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer dashboard refresh.
        }
        catch (AuthorizationDeniedException ex)
        {
            if (seq == Volatile.Read(ref _loadSequence))
            {
                ClearMetrics();
                ErrorMessage = ex.Message;
            }
        }
        catch (Exception ex)
        {
            if (seq == Volatile.Read(ref _loadSequence))
            {
                ClearMetrics();
                ErrorMessage = ex.Message;
            }
        }
        finally
        {
            if (seq == Volatile.Read(ref _loadSequence))
            {
                SetBusyState(false);
                NotifyCollectionState();
            }
        }
    }

    public async Task ExecuteAddSupplierAsync()
    {
        if (!CanAddSupplier || _supplierService is null || _supplierDialogService is null)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        bool saved = _supplierDialogService.ShowAddSupplierDialog(_supplierService);
        if (saved && CanViewPurchasingMetrics)
        {
            await LoadAsync();
        }
    }

    public async Task ExecuteNewPurchaseAsync()
    {
        if (!CanCreateNewPurchase || _navigationService is null)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        try
        {
            _navigationService.NavigateTo(NavigationKey.Purchases);
            if (_navigationService.CurrentViewModel is PurchasesViewModel purchasesVm)
            {
                await purchasesVm.OpenNewPurchaseAsync();
            }
        }
        catch (AuthorizationDeniedException ex)
        {
            _dialogService.ShowAccessDenied(ex.Message);
        }
    }

    public void ExecuteViewPurchaseHistory()
    {
        if (!CanViewPurchaseHistory || _navigationService is null)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        try
        {
            _navigationService.NavigateTo(NavigationKey.Purchases);
        }
        catch (AuthorizationDeniedException ex)
        {
            _dialogService.ShowAccessDenied(ex.Message);
        }
    }

    public void ExecuteViewPurchaseReports()
    {
        if (!CanViewPurchaseReports || _navigationService is null)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        try
        {
            _navigationService.NavigateTo(NavigationKey.Reports);
            if (_navigationService.CurrentViewModel is ReportsViewModel reportsVm)
            {
                reportsVm.SelectReportSectionCommand.Execute("Purchasing");
            }
        }
        catch (AuthorizationDeniedException ex)
        {
            _dialogService.ShowAccessDenied(ex.Message);
        }
    }

    private async Task ExecuteViewRecentDetailsAsync(PurchaseHistoryRow? row)
    {
        if (row is null || _purchaseService is null || !CanViewPurchaseHistory)
        {
            return;
        }

        try
        {
            PurchaseDetailsDto? details = await _purchaseService.GetPurchaseDetailsAsync(row.PurchaseId);
            if (details is not null)
            {
                _purchaseDialogService.ShowPurchaseDetailsDialog(details, _settingsService.CurrentSettings.DateFormat);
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
    }

    public void ClearSensitiveData()
    {
        ErrorMessage = string.Empty;
        ClearMetrics();
        NotifyCollectionState();
        RaiseCommandStates();
    }

    private void ClearMetrics()
    {
        ActiveSuppliersCount = 0;
        TotalReceivedPurchasesCount = 0;
        TodayPurchaseCount = 0;
        TodayExpenditureLkr = 0m;
        MonthPurchaseCount = 0;
        MonthExpenditureLkr = 0m;
        RecentReceivedPurchases.Clear();
        MonthlyTrendPoints.Clear();
    }

    private void SetBusyState(bool busy)
    {
        IsBusy = busy;
        RaiseCommandStates();
        OnPropertyChanged(nameof(IsRecentPurchasesEmpty));
    }

    private void NotifyCollectionState()
    {
        OnPropertyChanged(nameof(HasRecentPurchases));
        OnPropertyChanged(nameof(IsRecentPurchasesEmpty));
        OnPropertyChanged(nameof(HasTrendData));
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        _refreshCommand.RaiseCanExecuteChanged();
        _addSupplierCommand.RaiseCanExecuteChanged();
        _newPurchaseCommand.RaiseCanExecuteChanged();
        _viewPurchaseHistoryCommand.RaiseCanExecuteChanged();
        _viewPurchaseReportsCommand.RaiseCanExecuteChanged();
        _viewRecentPurchaseDetailsCommand.RaiseCanExecuteChanged();
    }
}
