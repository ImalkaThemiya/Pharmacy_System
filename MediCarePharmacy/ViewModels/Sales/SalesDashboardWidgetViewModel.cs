using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Navigation;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;
using MediCarePharmacy.ViewModels.Reports;

namespace MediCarePharmacy.ViewModels.Sales;

public sealed record DashboardRecentSaleRow(
    string InvoiceNumber,
    string SaleDateDisplay,
    string CustomerDisplayName,
    string PaymentMethodsSummary,
    string TotalDisplay);

/// <summary>
/// Role-scoped Sales &amp; Financial Dashboard widget hosted inside <see cref="MediCarePharmacy.Views.Dashboard.DashboardView"/>.
/// Displays store-wide revenue, gross profit, 7-day trend, and recent completed invoices for Administrators
/// (<see cref="Permission.ViewFinancialReports"/>), or strictly own-shift counter totals (no COGS/gross profit)
/// for Cashiers and Pharmacists (<see cref="Permission.ProcessSales"/>).
/// </summary>
public sealed class SalesDashboardWidgetViewModel : BaseViewModel
{
    private const double MaxTrendBarWidth = 185.0;

    private readonly IAuthorizationService _authorizationService;
    private readonly ISalesDashboardService _dashboardService;
    private readonly INavigationService? _navigationService;
    private readonly ISettingsService _settingsService;
    private readonly ICustomerService? _customerService;
    private readonly ICustomerDialogService? _customerDialogService;

    private readonly AsyncRelayCommand _refreshCommand;
    private readonly RelayCommand _openPosCommand;
    private readonly RelayCommand _addCustomerCommand;
    private readonly RelayCommand _openCustomersCommand;
    private readonly RelayCommand _openFinancialReportsCommand;

    private bool _hasLoaded;
    private int _todayCompletedCount;
    private decimal _todayRevenueLkr;
    private decimal _todayGrossProfitLkr;
    private int _monthCompletedCount;
    private decimal _monthRevenueLkr;
    private decimal _monthGrossProfitLkr;

    private int _ownShiftSaleCount;
    private int _ownShiftUnitsSold;
    private decimal _ownShiftCollectedLkr;
    private string _ownShiftPaymentSummary = "No sales recorded today.";

    private string _errorMessage = string.Empty;

    public SalesDashboardWidgetViewModel(
        IAuthorizationService authorizationService,
        ISalesDashboardService? dashboardService = null,
        INavigationService? navigationService = null,
        ISettingsService? settingsService = null,
        ICustomerService? customerService = null,
        ICustomerDialogService? customerDialogService = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _dashboardService = dashboardService ?? new SalesDashboardService(
            new SalesReportRepository(new DatabaseConnection()),
            _authorizationService,
            SessionService.Shared);
        _navigationService = navigationService;
        _settingsService = settingsService ?? SettingsService.Shared;
        _customerService = customerService;
        _customerDialogService = customerDialogService;

        RecentSales = new ObservableCollection<DashboardRecentSaleRow>();
        RecentDailyTrend = new ObservableCollection<FinancialChartBarPoint>();

        _refreshCommand = new AsyncRelayCommand(LoadAsync, () => HasAnySalesAccess && !IsBusy);
        _openPosCommand = new RelayCommand(
            _ => _navigationService?.NavigateTo(NavigationKey.SalesPos),
            _ => _navigationService is not null && CanOpenPos);
        _addCustomerCommand = new RelayCommand(
            _ => ExecuteAddCustomer(),
            _ => CanOpenCustomers && ((_customerService is not null && _customerDialogService is not null) || _navigationService is not null));
        _openCustomersCommand = new RelayCommand(
            _ => _navigationService?.NavigateTo(NavigationKey.Customers),
            _ => _navigationService is not null && CanOpenCustomers);
        _openFinancialReportsCommand = new RelayCommand(
            _ => OpenFinancialReports(),
            _ => _navigationService is not null && CanViewStoreWideSales);
    }

    public ObservableCollection<DashboardRecentSaleRow> RecentSales { get; }
    public ObservableCollection<FinancialChartBarPoint> RecentDailyTrend { get; }

    public bool CanViewStoreWideSales =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewFinancialReports);

    public bool CanViewOwnShiftSummary =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ProcessSales)
        && !CanViewStoreWideSales;

    public bool HasAnySalesAccess => CanViewStoreWideSales || CanViewOwnShiftSummary;

    public bool CanOpenPos =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ProcessSales);

    public bool CanOpenCustomers =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManageCustomers);

    public bool HasAnyQuickAction =>
        _navigationService is not null && (CanOpenPos || CanOpenCustomers || CanViewStoreWideSales);

    public string TodaysSalesDisplay => !CanViewStoreWideSales
        ? "Restricted"
        : (_hasLoaded ? SalesCalculationService.FormatCurrency(_todayRevenueLkr) : "LKR —");

    public string TodaysSalesSubtitle => !CanViewStoreWideSales
        ? "Restricted"
        : (_hasLoaded
            ? $"{_todayCompletedCount} completed sale(s) · GP {SalesCalculationService.FormatCurrency(_todayGrossProfitLkr)}"
            : "Completed POS sales today (LKR)");

    public string MonthRevenueDisplay => SalesCalculationService.FormatCurrency(_monthRevenueLkr);
    public string MonthGrossProfitDisplay => SalesCalculationService.FormatCurrency(_monthGrossProfitLkr);
    public int MonthCompletedCount { get => _monthCompletedCount; private set => SetProperty(ref _monthCompletedCount, value); }
    public int TodayCompletedCount { get => _todayCompletedCount; private set => SetProperty(ref _todayCompletedCount, value); }
    public string TodayGrossProfitDisplay => SalesCalculationService.FormatCurrency(_todayGrossProfitLkr);

    // Strictly Cashier/Pharmacist own-shift operational fields (zero COGS/profit)
    public int OwnShiftSaleCount { get => _ownShiftSaleCount; private set => SetProperty(ref _ownShiftSaleCount, value); }
    public int OwnShiftUnitsSold { get => _ownShiftUnitsSold; private set => SetProperty(ref _ownShiftUnitsSold, value); }
    public string OwnShiftCollectedDisplay => SalesCalculationService.FormatCurrency(_ownShiftCollectedLkr);
    public string OwnShiftPaymentSummary { get => _ownShiftPaymentSummary; private set => SetProperty(ref _ownShiftPaymentSummary, value); }

    public bool HasRecentSales => RecentSales.Count > 0;
    public bool IsRecentSalesEmpty => !IsBusy && !HasError && !HasRecentSales;
    public bool HasDailyTrend => RecentDailyTrend.Count > 0;

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
                OnPropertyChanged(nameof(IsRecentSalesEmpty));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public ICommand RefreshCommand => _refreshCommand;
    public ICommand OpenPosCommand => _openPosCommand;
    public ICommand AddCustomerCommand => _addCustomerCommand;
    public ICommand OpenCustomersCommand => _openCustomersCommand;
    public ICommand OpenFinancialReportsCommand => _openFinancialReportsCommand;

    public void ClearSensitiveData()
    {
        ErrorMessage = string.Empty;
        OwnShiftPaymentSummary = "No sales recorded today.";
        ClearData();
        OnPropertyChanged(nameof(HasRecentSales));
        OnPropertyChanged(nameof(IsRecentSalesEmpty));
        OnPropertyChanged(nameof(HasDailyTrend));
        RaiseCommands();
    }

    public async Task LoadAsync()
    {
        if (!HasAnySalesAccess)
        {
            ClearData();
            return;
        }

        try
        {
            IsBusy = true;
            ErrorMessage = string.Empty;
            RaiseCommands();

            string fmt = SupportedDateFormats.IsSupported(_settingsService.CurrentSettings.DateFormat)
                ? _settingsService.CurrentSettings.DateFormat.Trim()
                : SupportedDateFormats.IsoDate;

            if (CanViewStoreWideSales)
            {
                SalesDashboardSummary adminSummary = await _dashboardService.GetAdminDashboardSummaryAsync();
                _hasLoaded = true;
                TodayCompletedCount = adminSummary.TodayCompletedSaleCount;
                _todayRevenueLkr = adminSummary.TodayNetRevenueLkr;
                _todayGrossProfitLkr = adminSummary.TodayGrossProfitLkr;
                MonthCompletedCount = adminSummary.MonthCompletedSaleCount;
                _monthRevenueLkr = adminSummary.MonthNetRevenueLkr;
                _monthGrossProfitLkr = adminSummary.MonthGrossProfitLkr;

                PopulateRecentSales(adminSummary.RecentCompletedSales, fmt);
                BuildDailyTrendChart(adminSummary.RecentDailyTrend);
                NotifyAdminDisplays();
            }
            else if (CanViewOwnShiftSummary)
            {
                CashierShiftSummaryDto shift = await _dashboardService.GetOwnShiftSummaryAsync();
                _hasLoaded = true;
                OwnShiftSaleCount = shift.OwnCompletedSaleCount;
                OwnShiftUnitsSold = shift.OwnTotalUnitsSold;
                _ownShiftCollectedLkr = shift.OwnNetSalesCollectedLkr;
                OwnShiftPaymentSummary = shift.OwnPaymentBreakdown.Count == 0
                    ? "No completed sales recorded in your shift today."
                    : string.Join(" · ", shift.OwnPaymentBreakdown.Select(p =>
                        $"{p.PaymentMethod.ToDisplayLabel()}: {SalesCalculationService.FormatCurrency(p.NetCollectedLkr)}"));

                PopulateRecentSales(shift.OwnRecentSales, fmt);
                RecentDailyTrend.Clear();
                OnPropertyChanged(nameof(OwnShiftCollectedDisplay));
                OnPropertyChanged(nameof(HasDailyTrend));
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasRecentSales));
            OnPropertyChanged(nameof(IsRecentSalesEmpty));
            OnPropertyChanged(nameof(HasDailyTrend));
            RaiseCommands();
        }
    }

    private void PopulateRecentSales(IReadOnlyList<SaleListItem> sales, string dateFormat)
    {
        RecentSales.Clear();
        foreach (SaleListItem s in sales)
        {
            RecentSales.Add(new DashboardRecentSaleRow(
                InvoiceNumber: s.InvoiceNumber,
                SaleDateDisplay: s.SaleDate.ToString($"{dateFormat} HH:mm", CultureInfo.InvariantCulture),
                CustomerDisplayName: s.CustomerDisplayName,
                PaymentMethodsSummary: s.PaymentMethodsSummary,
                TotalDisplay: SalesCalculationService.FormatCurrency(s.TotalAmountLkr)));
        }
    }

    private void BuildDailyTrendChart(IReadOnlyList<SalesPeriodReportItem> trend)
    {
        RecentDailyTrend.Clear();
        SalesPeriodReportItem[] ordered = trend.OrderBy(p => p.PeriodStart).ToArray();
        if (ordered.Length == 0)
        {
            return;
        }

        decimal maxRev = ordered.Max(p => p.NetRevenueLkr);
        foreach (SalesPeriodReportItem day in ordered)
        {
            double width = maxRev > 0m
                ? Math.Max(6.0, (double)(day.NetRevenueLkr / maxRev) * MaxTrendBarWidth)
                : 6.0;

            RecentDailyTrend.Add(new FinancialChartBarPoint(
                Label: day.PeriodLabel,
                AmountLkr: day.NetRevenueLkr,
                AmountDisplay: SalesCalculationService.FormatCurrency(day.NetRevenueLkr),
                SecondaryMeta: $"{day.CompletedSaleCount} sale(s)",
                BarWidth: width));
        }
    }

    private void ExecuteAddCustomer()
    {
        if (!CanOpenCustomers)
        {
            return;
        }

        if (_customerService is not null && _customerDialogService is not null)
        {
            _customerDialogService.ShowAddCustomerDialog(_customerService);
            return;
        }

        _navigationService?.NavigateTo(NavigationKey.Customers);
    }

    private void OpenFinancialReports()
    {
        if (_navigationService is null || !CanViewStoreWideSales)
        {
            return;
        }

        _navigationService.NavigateTo(NavigationKey.Reports);
        if (_navigationService.CurrentViewModel is ReportsViewModel reportsVm)
        {
            reportsVm.SelectReportSectionCommand.Execute("Financial");
        }
    }

    private void ClearData()
    {
        _hasLoaded = false;
        _todayRevenueLkr = 0m;
        _todayGrossProfitLkr = 0m;
        _monthRevenueLkr = 0m;
        _monthGrossProfitLkr = 0m;
        _ownShiftCollectedLkr = 0m;
        TodayCompletedCount = 0;
        MonthCompletedCount = 0;
        OwnShiftSaleCount = 0;
        OwnShiftUnitsSold = 0;
        RecentSales.Clear();
        RecentDailyTrend.Clear();
        NotifyAdminDisplays();
        OnPropertyChanged(nameof(OwnShiftCollectedDisplay));
    }

    private void NotifyAdminDisplays()
    {
        OnPropertyChanged(nameof(TodaysSalesDisplay));
        OnPropertyChanged(nameof(TodaysSalesSubtitle));
        OnPropertyChanged(nameof(TodayGrossProfitDisplay));
        OnPropertyChanged(nameof(MonthRevenueDisplay));
        OnPropertyChanged(nameof(MonthGrossProfitDisplay));
    }

    private void RaiseCommands()
    {
        _refreshCommand.RaiseCanExecuteChanged();
        _openPosCommand.RaiseCanExecuteChanged();
        _addCustomerCommand.RaiseCanExecuteChanged();
        _openCustomersCommand.RaiseCanExecuteChanged();
        _openFinancialReportsCommand.RaiseCanExecuteChanged();
    }
}
