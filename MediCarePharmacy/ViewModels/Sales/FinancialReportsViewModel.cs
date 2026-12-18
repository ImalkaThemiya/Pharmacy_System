using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Sales;

namespace MediCarePharmacy.ViewModels.Sales;

public enum FinancialReportType
{
    DailySales = 0,
    WeeklySales = 1,
    MonthlySales = 2,
    CustomDateRangeSales = 3,
    MedicineSales = 4,
    BestSellingMedicines = 5,
    CashierSales = 6,
    PaymentMethods = 7,
    RevenueReport = 8,
    HistoricalCogsReport = 9,
    GrossProfitReport = 10,
    VoidedTransactions = 11
}

public sealed record FinancialReportTypeOption(FinancialReportType Type, string DisplayName, string Description);

public sealed record FinancialChartBarPoint(
    string Label,
    decimal AmountLkr,
    string AmountDisplay,
    string SecondaryMeta,
    double BarWidth);

public sealed record FinancialPeriodRow(
    string PeriodLabel,
    string DateRangeDisplay,
    int CompletedSaleCount,
    int TotalUnitsSold,
    string GrossSalesDisplay,
    string ItemDiscountsDisplay,
    string InvoiceDiscountsDisplay,
    string TotalDiscountsDisplay,
    string NetRevenueDisplay,
    string AverageSaleDisplay,
    string HistoricalCogsDisplay,
    string CogsPercentDisplay,
    string GrossProfitDisplay,
    string GrossMarginDisplay);

public sealed record MedicineSalesReportRow(
    string MedicineCode,
    string MedicineDisplayName,
    string UnitOfMeasure,
    string StatusLabel,
    string StatusBadgeState,
    int SaleCount,
    int TotalUnitsSold,
    string GrossSalesDisplay,
    string LineDiscountsDisplay,
    string NetLineSalesDisplay,
    string HistoricalCogsDisplay,
    string EstimatedLineGrossProfitDisplay,
    string LineMarginDisplay);

public sealed record CashierSalesReportRow(
    string CashierUsername,
    string CashierFullName,
    string StatusLabel,
    string StatusBadgeState,
    int CompletedSaleCount,
    int TotalUnitsSold,
    string TotalDiscountsDisplay,
    string NetRevenueDisplay,
    string AverageSaleDisplay,
    string LastSaleDateDisplay);

public sealed record PaymentMethodReportRow(
    string MethodDisplay,
    int PaidPaymentCount,
    string NetCollectedDisplay,
    string TotalTenderedDisplay,
    string TotalChangeGivenDisplay,
    int RefundedPaymentCount,
    string RefundedAmountDisplay);

public sealed record VoidedSaleReportRow(
    string InvoiceNumber,
    string SaleDateDisplay,
    string VoidedAtDisplay,
    string CustomerDisplayName,
    string CashierDisplayName,
    int TotalUnits,
    string OriginalTotalDisplay,
    int RefundedPaymentCount,
    string RefundedAmountDisplay,
    string NotesDisplay);

/// <summary>
/// ViewModel for Member 04 Sales &amp; Financial Reports mounted inside the Financial slot of
/// <see cref="MediCarePharmacy.Views.Reports.ReportsView"/>.
/// Enforces <see cref="Permission.ViewFinancialReports"/> before querying or exporting data,
/// supports all 12 required sales/financial reports, native WPF bar charts, date-range shortcuts,
/// and formula-safe UTF-8 CSV exports using the configured default export directory.
/// </summary>
public sealed class FinancialReportsViewModel : BaseViewModel
{
    private const double MaxChartBarWidth = 210.0;

    private readonly ISalesReportService _reportService;
    private readonly IAuthorizationService _authorizationService;
    private readonly ISessionService _sessionService;
    private readonly ICsvExportService _csvExportService;
    private readonly IReportExportDialogService _exportDialogService;
    private readonly ISettingsService _settingsService;

    private readonly AsyncRelayCommand _generateReportCommand;
    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;
    private readonly AsyncRelayCommand _exportCsvCommand;
    private readonly AsyncRelayCommand _applyDailyShortcutCommand;
    private readonly AsyncRelayCommand _applyWeeklyShortcutCommand;
    private readonly AsyncRelayCommand _applyMonthlyShortcutCommand;

    private CancellationTokenSource? _activeLoadCts;
    private long _loadSequence;
    private bool _isInitialized;

    private FinancialReportTypeOption _selectedReportType;
    private DateTime? _startDate;
    private DateTime? _endDate;

    private IReadOnlyList<SalesPeriodReportItem> _rawPeriodItems = Array.Empty<SalesPeriodReportItem>();
    private IReadOnlyList<MedicineSalesReportItem> _rawMedicineItems = Array.Empty<MedicineSalesReportItem>();
    private IReadOnlyList<CashierSalesReportItem> _rawCashierItems = Array.Empty<CashierSalesReportItem>();
    private IReadOnlyList<PaymentMethodSummaryItem> _rawPaymentItems = Array.Empty<PaymentMethodSummaryItem>();
    private IReadOnlyList<VoidedSaleReportItem> _rawVoidedItems = Array.Empty<VoidedSaleReportItem>();

    private int _completedSalesCount;
    private int _totalUnitsSold;
    private decimal _grossSalesLkr;
    private decimal _totalItemDiscountsLkr;
    private decimal _totalInvoiceDiscountsLkr;
    private decimal _completedRevenueLkr;
    private decimal _historicalCogsLkr;
    private decimal _grossProfitLkr;
    private decimal _grossMarginPercent;
    private decimal _averageSaleValueLkr;

    private int _voidedSalesCount;
    private decimal _voidedTotalAmountLkr;
    private int _refundedPaymentCount;
    private decimal _refundedAmountLkr;

    private string _loadingMessage = "Generating financial report...";
    private string _dateRangeError = string.Empty;
    private string _errorMessage = string.Empty;
    private string _statusMessage = string.Empty;

    public FinancialReportsViewModel()
        : this(CreateDefaultDependencies())
    {
    }

    private FinancialReportsViewModel(
        (ISalesReportService ReportService,
         IAuthorizationService AuthService,
         ISessionService SessionService,
         ICsvExportService CsvService,
         IReportExportDialogService ExportDialog,
         ISettingsService Settings) deps)
        : this(deps.ReportService, deps.AuthService, deps.SessionService, deps.CsvService, deps.ExportDialog, deps.Settings)
    {
    }

    public FinancialReportsViewModel(
        ISalesReportService reportService,
        IAuthorizationService authorizationService,
        ISessionService sessionService,
        ICsvExportService csvExportService,
        IReportExportDialogService exportDialogService,
        ISettingsService? settingsService = null)
    {
        _reportService = reportService ?? throw new ArgumentNullException(nameof(reportService));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _csvExportService = csvExportService ?? throw new ArgumentNullException(nameof(csvExportService));
        _exportDialogService = exportDialogService ?? throw new ArgumentNullException(nameof(exportDialogService));
        _settingsService = settingsService ?? SettingsService.Shared;

        PageTitle = "Sales & Financial Reports";
        PageSubtitle = "Completed-sales revenue, historical COGS, LKR gross profit, payment reconciliation, and voided audit summaries.";

        ReportTypes =
        [
            new(FinancialReportType.DailySales, "Daily Sales Report", "Completed sales grouped by calendar day (LKR). Voided sales excluded."),
            new(FinancialReportType.WeeklySales, "Weekly Sales Report", "Completed sales grouped by Monday–Sunday calendar week (LKR)."),
            new(FinancialReportType.MonthlySales, "Monthly Sales Report", "Completed sales grouped by calendar month (LKR)."),
            new(FinancialReportType.CustomDateRangeSales, "Custom Date-Range Sales Report", "Daily completed sales breakdown across the selected start and end date range."),
            new(FinancialReportType.MedicineSales, "Medicine-Wise Sales Report", "Per-medicine sales volume, net line sales before invoice discounts, and historical COGS."),
            new(FinancialReportType.BestSellingMedicines, "Best-Selling Medicines Report", "Top 20 medicines ranked by completed units sold and net line sales (LKR)."),
            new(FinancialReportType.CashierSales, "Cashier-Wise Sales Report", "Completed invoice volume, discounts, and collected revenue grouped by cashier."),
            new(FinancialReportType.PaymentMethods, "Payment Method Report", "Cash, Card, Bank Transfer & Mobile Payment totals distinguishing PAID receipts (excluding cash change) from REFUNDED payments."),
            new(FinancialReportType.RevenueReport, "Revenue Report", "Distinguishes gross sales before discounts, item-level discounts, invoice-level discounts, and final completed-sales net revenue (LKR)."),
            new(FinancialReportType.HistoricalCogsReport, "Historical Cost of Goods Sold (COGS) Report", "Acquisition cost computed from persisted sale_items.quantity × unit_purchase_price."),
            new(FinancialReportType.GrossProfitReport, "Gross Profit Report", "Completed-sales revenue minus historical COGS (Gross Profit only; Net Profit is not calculated without operating expenses)."),
            new(FinancialReportType.VoidedTransactions, "Voided Transaction Summary", "Audit summary of VOIDED sales and REFUNDED payments, strictly excluded from completed-sales revenue and gross profit.")
        ];
        _selectedReportType = ReportTypes[0];

        PeriodRows = new ObservableCollection<FinancialPeriodRow>();
        MedicineRows = new ObservableCollection<MedicineSalesReportRow>();
        CashierRows = new ObservableCollection<CashierSalesReportRow>();
        PaymentMethodRows = new ObservableCollection<PaymentMethodReportRow>();
        VoidedRows = new ObservableCollection<VoidedSaleReportRow>();

        SalesTrendChartPoints = new ObservableCollection<FinancialChartBarPoint>();
        PaymentMethodChartPoints = new ObservableCollection<FinancialChartBarPoint>();

        _sessionService.SessionChanged += OnSessionChanged;

        _generateReportCommand = new AsyncRelayCommand(GenerateReportAsync, () => CanViewFinancialReports && !IsBusy);
        _refreshCommand = new AsyncRelayCommand(GenerateReportAsync, () => CanViewFinancialReports && !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(ClearFiltersAsync, () => CanViewFinancialReports && !IsBusy);
        _exportCsvCommand = new AsyncRelayCommand(ExportCurrentReportToCsvAsync, () => CanViewFinancialReports && !IsBusy && HasCurrentReportRows);
        _applyDailyShortcutCommand = new AsyncRelayCommand(ApplyDailyShortcutAsync, () => CanViewFinancialReports && !IsBusy);
        _applyWeeklyShortcutCommand = new AsyncRelayCommand(ApplyWeeklyShortcutAsync, () => CanViewFinancialReports && !IsBusy);
        _applyMonthlyShortcutCommand = new AsyncRelayCommand(ApplyMonthlyShortcutAsync, () => CanViewFinancialReports && !IsBusy);
    }

    public IReadOnlyList<FinancialReportTypeOption> ReportTypes { get; }

    public ObservableCollection<FinancialPeriodRow> PeriodRows { get; }
    public ObservableCollection<MedicineSalesReportRow> MedicineRows { get; }
    public ObservableCollection<CashierSalesReportRow> CashierRows { get; }
    public ObservableCollection<PaymentMethodReportRow> PaymentMethodRows { get; }
    public ObservableCollection<VoidedSaleReportRow> VoidedRows { get; }

    public ObservableCollection<FinancialChartBarPoint> SalesTrendChartPoints { get; }
    public ObservableCollection<FinancialChartBarPoint> PaymentMethodChartPoints { get; }

    public bool CanViewFinancialReports =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewFinancialReports);

    public bool IsAccessDenied => !CanViewFinancialReports;

    public string AccessDeniedMessage =>
        "Store-wide financial, COGS, and gross profit reports are restricted to authorized Administrators (Permission.ViewFinancialReports).";

    public FinancialReportTypeOption SelectedReportType
    {
        get => _selectedReportType;
        set
        {
            if (value is not null && SetProperty(ref _selectedReportType, value))
            {
                NotifyReportTypeChanged();
                if (_isInitialized && CanViewFinancialReports)
                {
                    _ = GenerateReportAsync();
                }
            }
        }
    }

    public DateTime? StartDate
    {
        get => _startDate;
        set
        {
            if (SetProperty(ref _startDate, value))
            {
                ValidateDateRange();
            }
        }
    }

    public DateTime? EndDate
    {
        get => _endDate;
        set
        {
            if (SetProperty(ref _endDate, value))
            {
                ValidateDateRange();
            }
        }
    }

    public int CompletedSalesCount { get => _completedSalesCount; private set => SetProperty(ref _completedSalesCount, value); }
    public int TotalUnitsSold { get => _totalUnitsSold; private set => SetProperty(ref _totalUnitsSold, value); }
    public decimal GrossSalesLkr { get => _grossSalesLkr; private set { if (SetProperty(ref _grossSalesLkr, value)) OnPropertyChanged(nameof(GrossSalesBeforeDiscountsDisplay)); } }
    public decimal TotalItemDiscountsLkr { get => _totalItemDiscountsLkr; private set { if (SetProperty(ref _totalItemDiscountsLkr, value)) NotifyDiscountDisplays(); } }
    public decimal TotalInvoiceDiscountsLkr { get => _totalInvoiceDiscountsLkr; private set { if (SetProperty(ref _totalInvoiceDiscountsLkr, value)) NotifyDiscountDisplays(); } }
    public decimal CompletedRevenueLkr { get => _completedRevenueLkr; private set { if (SetProperty(ref _completedRevenueLkr, value)) OnPropertyChanged(nameof(CompletedRevenueDisplay)); } }
    public decimal HistoricalCogsLkr { get => _historicalCogsLkr; private set { if (SetProperty(ref _historicalCogsLkr, value)) OnPropertyChanged(nameof(HistoricalCogsDisplay)); } }
    public decimal GrossProfitLkr { get => _grossProfitLkr; private set { if (SetProperty(ref _grossProfitLkr, value)) OnPropertyChanged(nameof(GrossProfitDisplay)); } }
    public decimal GrossMarginPercent { get => _grossMarginPercent; private set { if (SetProperty(ref _grossMarginPercent, value)) OnPropertyChanged(nameof(GrossMarginPercentDisplay)); } }
    public decimal AverageSaleValueLkr { get => _averageSaleValueLkr; private set { if (SetProperty(ref _averageSaleValueLkr, value)) OnPropertyChanged(nameof(AverageSaleValueDisplay)); } }

    public int VoidedSalesCount { get => _voidedSalesCount; private set => SetProperty(ref _voidedSalesCount, value); }
    public decimal VoidedTotalAmountLkr { get => _voidedTotalAmountLkr; private set { if (SetProperty(ref _voidedTotalAmountLkr, value)) OnPropertyChanged(nameof(VoidedTotalAmountDisplay)); } }
    public int RefundedPaymentCount { get => _refundedPaymentCount; private set => SetProperty(ref _refundedPaymentCount, value); }
    public decimal RefundedAmountLkr { get => _refundedAmountLkr; private set { if (SetProperty(ref _refundedAmountLkr, value)) OnPropertyChanged(nameof(RefundedAmountDisplay)); } }

    public string GrossSalesBeforeDiscountsDisplay => SalesCalculationService.FormatCurrency(GrossSalesLkr);
    public string TotalDiscountsDisplay => SalesCalculationService.FormatCurrency(TotalItemDiscountsLkr + TotalInvoiceDiscountsLkr);
    public string DiscountsBreakdownHint => $"Item: {SalesCalculationService.FormatCurrency(TotalItemDiscountsLkr)} · Invoice: {SalesCalculationService.FormatCurrency(TotalInvoiceDiscountsLkr)}";
    public string CompletedRevenueDisplay => SalesCalculationService.FormatCurrency(CompletedRevenueLkr);
    public string HistoricalCogsDisplay => SalesCalculationService.FormatCurrency(HistoricalCogsLkr);
    public string GrossProfitDisplay => SalesCalculationService.FormatCurrency(GrossProfitLkr);
    public string GrossMarginPercentDisplay => $"{GrossMarginPercent:0.00}%";
    public string AverageSaleValueDisplay => SalesCalculationService.FormatCurrency(AverageSaleValueLkr);
    public string VoidedTotalAmountDisplay => SalesCalculationService.FormatCurrency(VoidedTotalAmountLkr);
    public string RefundedAmountDisplay => SalesCalculationService.FormatCurrency(RefundedAmountLkr);

    public string ActiveReportHeading => SelectedReportType.DisplayName;
    public string ActiveReportNote => SelectedReportType.Description;

    public bool IsPeriodFamilySelected => SelectedReportType.Type is
        FinancialReportType.DailySales
        or FinancialReportType.WeeklySales
        or FinancialReportType.MonthlySales
        or FinancialReportType.CustomDateRangeSales
        or FinancialReportType.RevenueReport
        or FinancialReportType.HistoricalCogsReport
        or FinancialReportType.GrossProfitReport;

    public bool IsMedicineFamilySelected => SelectedReportType.Type is
        FinancialReportType.MedicineSales
        or FinancialReportType.BestSellingMedicines;

    public bool IsCashierReportSelected => SelectedReportType.Type == FinancialReportType.CashierSales;
    public bool IsPaymentMethodReportSelected => SelectedReportType.Type == FinancialReportType.PaymentMethods;
    public bool IsVoidedReportSelected => SelectedReportType.Type == FinancialReportType.VoidedTransactions;

    public bool ShowPeriodGrid => IsPeriodFamilySelected && PeriodRows.Count > 0;
    public bool ShowMedicineGrid => IsMedicineFamilySelected && MedicineRows.Count > 0;
    public bool ShowCashierGrid => IsCashierReportSelected && CashierRows.Count > 0;
    public bool ShowPaymentMethodGrid => IsPaymentMethodReportSelected && PaymentMethodRows.Count > 0;
    public bool ShowVoidedGrid => IsVoidedReportSelected && VoidedRows.Count > 0;

    public bool HasSalesTrendChartData => SalesTrendChartPoints.Count > 0;
    public bool HasPaymentChartData => PaymentMethodChartPoints.Count > 0;

    public bool HasCurrentReportRows =>
        (IsPeriodFamilySelected && PeriodRows.Count > 0)
        || (IsMedicineFamilySelected && MedicineRows.Count > 0)
        || (IsCashierReportSelected && CashierRows.Count > 0)
        || (IsPaymentMethodReportSelected && PaymentMethodRows.Count > 0)
        || (IsVoidedReportSelected && VoidedRows.Count > 0);

    public bool IsCurrentReportEmpty =>
        CanViewFinancialReports && !IsBusy && !HasError && !HasDateRangeError && !HasCurrentReportRows;

    public string LoadingMessage { get => _loadingMessage; private set => SetProperty(ref _loadingMessage, value); }
    public string DateRangeError { get => _dateRangeError; private set { if (SetProperty(ref _dateRangeError, value)) OnPropertyChanged(nameof(HasDateRangeError)); } }
    public bool HasDateRangeError => !string.IsNullOrWhiteSpace(DateRangeError);
    public string ErrorMessage { get => _errorMessage; private set { if (SetProperty(ref _errorMessage, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public string StatusMessage { get => _statusMessage; private set { if (SetProperty(ref _statusMessage, value)) OnPropertyChanged(nameof(HasStatusMessage)); } }
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public ICommand GenerateReportCommand => _generateReportCommand;
    public ICommand RefreshCommand => _refreshCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;
    public ICommand ExportCsvCommand => _exportCsvCommand;
    public ICommand ApplyDailyShortcutCommand => _applyDailyShortcutCommand;
    public ICommand ApplyWeeklyShortcutCommand => _applyWeeklyShortcutCommand;
    public ICommand ApplyMonthlyShortcutCommand => _applyMonthlyShortcutCommand;

    public async Task InitializeAsync()
    {
        if (!CanViewFinancialReports)
        {
            ClearReportData();
            NotifyAuthStateChanged();
            return;
        }

        _isInitialized = true;
        await GenerateReportAsync();
    }

    public async Task ApplyDailyShortcutAsync()
    {
        DateTime today = DateTime.Today;
        _startDate = today;
        _endDate = today;
        OnPropertyChanged(nameof(StartDate));
        OnPropertyChanged(nameof(EndDate));
        DateRangeError = string.Empty;
        _selectedReportType = ReportTypes.First(r => r.Type == FinancialReportType.DailySales);
        OnPropertyChanged(nameof(SelectedReportType));
        NotifyReportTypeChanged();
        await GenerateReportAsync();
    }

    public async Task ApplyWeeklyShortcutAsync()
    {
        DateTime today = DateTime.Today;
        _startDate = today.AddDays(-6);
        _endDate = today;
        OnPropertyChanged(nameof(StartDate));
        OnPropertyChanged(nameof(EndDate));
        DateRangeError = string.Empty;
        _selectedReportType = ReportTypes.First(r => r.Type == FinancialReportType.WeeklySales);
        OnPropertyChanged(nameof(SelectedReportType));
        NotifyReportTypeChanged();
        await GenerateReportAsync();
    }

    public async Task ApplyMonthlyShortcutAsync()
    {
        DateTime today = DateTime.Today;
        _startDate = new DateTime(today.Year, today.Month, 1);
        _endDate = today;
        OnPropertyChanged(nameof(StartDate));
        OnPropertyChanged(nameof(EndDate));
        DateRangeError = string.Empty;
        _selectedReportType = ReportTypes.First(r => r.Type == FinancialReportType.MonthlySales);
        OnPropertyChanged(nameof(SelectedReportType));
        NotifyReportTypeChanged();
        await GenerateReportAsync();
    }

    public async Task ClearFiltersAsync()
    {
        _startDate = null;
        _endDate = null;
        OnPropertyChanged(nameof(StartDate));
        OnPropertyChanged(nameof(EndDate));
        DateRangeError = string.Empty;
        StatusMessage = string.Empty;
        await GenerateReportAsync();
    }

    public async Task GenerateReportAsync()
    {
        if (!CanViewFinancialReports)
        {
            ClearReportData();
            NotifyAuthStateChanged();
            return;
        }

        if (!ValidateDateRange())
        {
            return;
        }

        _isInitialized = true;

        CancellationTokenSource cts = new();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _activeLoadCts, cts);
        if (prev is not null)
        {
            prev.Cancel();
            prev.Dispose();
        }

        long seq = Interlocked.Increment(ref _loadSequence);

        try
        {
            LoadingMessage = $"Generating {SelectedReportType.DisplayName}...";
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            SetBusyState(true);

            SalesReportGranularity activeGranularity = SelectedReportType.Type switch
            {
                FinancialReportType.WeeklySales => SalesReportGranularity.Weekly,
                FinancialReportType.MonthlySales => SalesReportGranularity.Monthly,
                _ => SalesReportGranularity.Daily
            };

            DateOnly? start = StartDate.HasValue ? DateOnly.FromDateTime(StartDate.Value) : null;
            DateOnly? end = EndDate.HasValue ? DateOnly.FromDateTime(EndDate.Value) : null;
            SalesReportFilter baseFilter = new(StartDate: start, EndDate: end, Granularity: activeGranularity);

            SalesFinancialSummary summary = await _reportService.GetFinancialSummaryAsync(baseFilter, cts.Token);
            VoidedTransactionsReportDto voidedReport = await _reportService.GetVoidedTransactionsReportAsync(baseFilter, cts.Token);
            IReadOnlyList<PaymentMethodSummaryItem> paymentItems = await _reportService.GetPaymentMethodSummaryAsync(baseFilter, cts.Token);
            IReadOnlyList<SalesPeriodReportItem> periodItems = await _reportService.GetPeriodBreakdownAsync(baseFilter, cts.Token);

            IReadOnlyList<MedicineSalesReportItem> medicineItems = Array.Empty<MedicineSalesReportItem>();
            if (SelectedReportType.Type == FinancialReportType.BestSellingMedicines)
            {
                medicineItems = await _reportService.GetBestSellingMedicinesAsync(baseFilter, topLimit: 20, cts.Token);
            }
            else if (SelectedReportType.Type == FinancialReportType.MedicineSales)
            {
                medicineItems = await _reportService.GetMedicineSalesReportAsync(baseFilter, cts.Token);
            }

            IReadOnlyList<CashierSalesReportItem> cashierItems = SelectedReportType.Type == FinancialReportType.CashierSales
                ? await _reportService.GetCashierSalesReportAsync(baseFilter, cts.Token)
                : Array.Empty<CashierSalesReportItem>();

            if (cts.IsCancellationRequested || seq != Volatile.Read(ref _loadSequence))
            {
                return;
            }

            ApplyReportData(summary, voidedReport, periodItems, medicineItems, cashierItems, paymentItems);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer report request.
        }
        catch (AuthorizationDeniedException ex)
        {
            if (seq == Volatile.Read(ref _loadSequence))
            {
                ClearReportData();
                ErrorMessage = ex.Message;
            }
        }
        catch (Exception ex)
        {
            if (seq == Volatile.Read(ref _loadSequence))
            {
                ClearReportData();
                ErrorMessage = ex.Message;
            }
        }
        finally
        {
            if (seq == Volatile.Read(ref _loadSequence))
            {
                SetBusyState(false);
                NotifyCollectionProperties();
            }
        }
    }

    public async Task<bool> ExportCurrentReportToCsvAsync()
    {
        if (!CanViewFinancialReports || !HasCurrentReportRows)
        {
            return false;
        }

        // Re-verify live authorization before exporting restricted financial records
        try
        {
            await _authorizationService.RequireAuthenticatedUserIdAsync(Permission.ViewFinancialReports);
        }
        catch (AuthorizationDeniedException ex)
        {
            ClearReportData();
            ErrorMessage = ex.Message;
            NotifyAuthStateChanged();
            return false;
        }

        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;

        string fileName = $"{GetExportFilePrefix()}_{DateTime.Now:yyyyMMdd_HHmm}.csv";
        string suggestedPath = ResolveDefaultExportPath(fileName);
        string? selectedPath = _exportDialogService.ShowSaveCsvDialog(suggestedPath);
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            StatusMessage = "CSV export cancelled.";
            return false;
        }

        try
        {
            LoadingMessage = "Exporting CSV report...";
            SetBusyState(true);

            (IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string?>> rows) = BuildCurrentCsvPayload();
            await _csvExportService.ExportAsync(selectedPath, headers, rows);

            StatusMessage = $"Report exported successfully to {Path.GetFileName(selectedPath)} ({rows.Count} row(s)).";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorMessage = $"Unable to export CSV file: {ex.Message}";
            return false;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"CSV export failed: {ex.Message}";
            return false;
        }
        finally
        {
            SetBusyState(false);
        }
    }

    public void Detach()
    {
        _sessionService.SessionChanged -= OnSessionChanged;
        _activeLoadCts?.Cancel();
        _activeLoadCts?.Dispose();
        _activeLoadCts = null;
    }

    private void ApplyReportData(
        SalesFinancialSummary summary,
        VoidedTransactionsReportDto voidedReport,
        IReadOnlyList<SalesPeriodReportItem> periodItems,
        IReadOnlyList<MedicineSalesReportItem> medicineItems,
        IReadOnlyList<CashierSalesReportItem> cashierItems,
        IReadOnlyList<PaymentMethodSummaryItem> paymentItems)
    {
        CompletedSalesCount = summary.CompletedSaleCount;
        TotalUnitsSold = summary.TotalUnitsSold;
        GrossSalesLkr = summary.GrossSalesLkr;
        TotalItemDiscountsLkr = summary.TotalItemDiscountsLkr;
        TotalInvoiceDiscountsLkr = summary.TotalInvoiceDiscountsLkr;
        CompletedRevenueLkr = summary.NetRevenueLkr;
        HistoricalCogsLkr = summary.HistoricalCogsLkr;
        GrossProfitLkr = summary.GrossProfitLkr;
        GrossMarginPercent = summary.GrossMarginPercent;
        AverageSaleValueLkr = summary.AverageSaleValueLkr;

        VoidedSalesCount = voidedReport.Summary.VoidedSaleCount;
        VoidedTotalAmountLkr = voidedReport.Summary.TotalVoidedAmountLkr;
        RefundedPaymentCount = voidedReport.Summary.RefundedPaymentCount;
        RefundedAmountLkr = voidedReport.Summary.TotalRefundedAmountLkr;

        _rawPeriodItems = periodItems;
        _rawMedicineItems = medicineItems;
        _rawCashierItems = cashierItems;
        _rawPaymentItems = paymentItems;
        _rawVoidedItems = voidedReport.Items;

        string fmt = SupportedDateFormats.IsSupported(_settingsService.CurrentSettings.DateFormat)
            ? _settingsService.CurrentSettings.DateFormat.Trim()
            : SupportedDateFormats.IsoDate;

        PeriodRows.Clear();
        foreach (SalesPeriodReportItem p in periodItems)
        {
            string rangeText = p.PeriodStart == p.PeriodEnd
                ? p.PeriodStart.ToString(fmt, CultureInfo.InvariantCulture)
                : $"{p.PeriodStart.ToString(fmt, CultureInfo.InvariantCulture)} – {p.PeriodEnd.ToString(fmt, CultureInfo.InvariantCulture)}";

            PeriodRows.Add(new FinancialPeriodRow(
                PeriodLabel: p.PeriodLabel,
                DateRangeDisplay: rangeText,
                CompletedSaleCount: p.CompletedSaleCount,
                TotalUnitsSold: p.TotalUnitsSold,
                GrossSalesDisplay: SalesCalculationService.FormatCurrency(p.GrossSalesLkr),
                ItemDiscountsDisplay: SalesCalculationService.FormatCurrency(p.ItemDiscountsLkr),
                InvoiceDiscountsDisplay: SalesCalculationService.FormatCurrency(p.InvoiceDiscountsLkr),
                TotalDiscountsDisplay: SalesCalculationService.FormatCurrency(p.TotalDiscountsLkr),
                NetRevenueDisplay: SalesCalculationService.FormatCurrency(p.NetRevenueLkr),
                AverageSaleDisplay: SalesCalculationService.FormatCurrency(p.AverageSaleValueLkr),
                HistoricalCogsDisplay: SalesCalculationService.FormatCurrency(p.HistoricalCogsLkr),
                CogsPercentDisplay: $"{p.CogsPercentOfRevenue:0.00}%",
                GrossProfitDisplay: SalesCalculationService.FormatCurrency(p.GrossProfitLkr),
                GrossMarginDisplay: $"{p.GrossMarginPercent:0.00}%"));
        }

        MedicineRows.Clear();
        foreach (MedicineSalesReportItem m in medicineItems)
        {
            string displayName = string.IsNullOrWhiteSpace(m.DosageStrength)
                ? $"{m.BrandName} ({m.GenericName})"
                : $"{m.BrandName} ({m.GenericName} {m.DosageStrength})";

            MedicineRows.Add(new MedicineSalesReportRow(
                MedicineCode: m.MedicineCode,
                MedicineDisplayName: displayName,
                UnitOfMeasure: m.UnitOfMeasure,
                StatusLabel: m.IsActive ? "Active" : "Inactive",
                StatusBadgeState: m.IsActive ? "Success" : "Neutral",
                SaleCount: m.SaleCount,
                TotalUnitsSold: m.TotalUnitsSold,
                GrossSalesDisplay: SalesCalculationService.FormatCurrency(m.GrossSalesLkr),
                LineDiscountsDisplay: SalesCalculationService.FormatCurrency(m.LineDiscountsLkr),
                NetLineSalesDisplay: SalesCalculationService.FormatCurrency(m.NetLineSalesLkr),
                HistoricalCogsDisplay: SalesCalculationService.FormatCurrency(m.HistoricalCogsLkr),
                EstimatedLineGrossProfitDisplay: SalesCalculationService.FormatCurrency(m.EstimatedLineGrossProfitLkr),
                LineMarginDisplay: $"{m.EstimatedLineMarginPercent:0.00}%"));
        }

        CashierRows.Clear();
        foreach (CashierSalesReportItem c in cashierItems)
        {
            CashierRows.Add(new CashierSalesReportRow(
                CashierUsername: c.CashierUsername,
                CashierFullName: c.CashierFullName,
                StatusLabel: c.IsActive ? "Active" : "Inactive",
                StatusBadgeState: c.IsActive ? "Success" : "Neutral",
                CompletedSaleCount: c.CompletedSaleCount,
                TotalUnitsSold: c.TotalUnitsSold,
                TotalDiscountsDisplay: SalesCalculationService.FormatCurrency(c.TotalDiscountsLkr),
                NetRevenueDisplay: SalesCalculationService.FormatCurrency(c.NetRevenueLkr),
                AverageSaleDisplay: SalesCalculationService.FormatCurrency(c.AverageSaleValueLkr),
                LastSaleDateDisplay: c.LastSaleDate.HasValue
                    ? c.LastSaleDate.Value.ToString($"{fmt} HH:mm", CultureInfo.InvariantCulture)
                    : "—"));
        }

        PaymentMethodRows.Clear();
        foreach (PaymentMethodSummaryItem pay in paymentItems)
        {
            PaymentMethodRows.Add(new PaymentMethodReportRow(
                MethodDisplay: pay.PaymentMethod.ToDisplayLabel(),
                PaidPaymentCount: pay.PaymentCount,
                NetCollectedDisplay: SalesCalculationService.FormatCurrency(pay.NetCollectedLkr),
                TotalTenderedDisplay: SalesCalculationService.FormatCurrency(pay.TotalTenderedLkr),
                TotalChangeGivenDisplay: SalesCalculationService.FormatCurrency(pay.TotalChangeGivenLkr),
                RefundedPaymentCount: pay.RefundedPaymentCount,
                RefundedAmountDisplay: SalesCalculationService.FormatCurrency(pay.RefundedAmountLkr)));
        }

        VoidedRows.Clear();
        foreach (VoidedSaleReportItem v in voidedReport.Items)
        {
            VoidedRows.Add(new VoidedSaleReportRow(
                InvoiceNumber: v.InvoiceNumber,
                SaleDateDisplay: v.SaleDate.ToString($"{fmt} HH:mm", CultureInfo.InvariantCulture),
                VoidedAtDisplay: v.VoidedUpdatedAt.ToString($"{fmt} HH:mm", CultureInfo.InvariantCulture),
                CustomerDisplayName: v.CustomerDisplayName,
                CashierDisplayName: v.CashierDisplayName,
                TotalUnits: v.TotalUnits,
                OriginalTotalDisplay: SalesCalculationService.FormatCurrency(v.VoidedTotalAmountLkr),
                RefundedPaymentCount: v.RefundedPaymentCount,
                RefundedAmountDisplay: SalesCalculationService.FormatCurrency(v.RefundedAmountLkr),
                NotesDisplay: string.IsNullOrWhiteSpace(v.Notes) ? "—" : v.Notes));
        }

        BuildCharts(periodItems, paymentItems);
    }

    private void BuildCharts(
        IReadOnlyList<SalesPeriodReportItem> periodItems,
        IReadOnlyList<PaymentMethodSummaryItem> paymentItems)
    {
        SalesTrendChartPoints.Clear();
        SalesPeriodReportItem[] recentPeriods = periodItems
            .Take(12)
            .OrderBy(p => p.PeriodStart)
            .ToArray();

        if (recentPeriods.Length > 0)
        {
            decimal maxRev = recentPeriods.Max(p => p.NetRevenueLkr);
            foreach (SalesPeriodReportItem p in recentPeriods)
            {
                double barWidth = maxRev > 0m
                    ? Math.Max(6.0, (double)(p.NetRevenueLkr / maxRev) * MaxChartBarWidth)
                    : 6.0;

                SalesTrendChartPoints.Add(new FinancialChartBarPoint(
                    Label: p.PeriodLabel,
                    AmountLkr: p.NetRevenueLkr,
                    AmountDisplay: SalesCalculationService.FormatCurrency(p.NetRevenueLkr),
                    SecondaryMeta: $"{p.CompletedSaleCount} sale(s) · GP {SalesCalculationService.FormatCurrency(p.GrossProfitLkr)}",
                    BarWidth: barWidth));
            }
        }

        PaymentMethodChartPoints.Clear();
        PaymentMethodSummaryItem[] paidMethods = paymentItems
            .Where(p => p.NetCollectedLkr > 0m || p.PaymentCount > 0 || p.RefundedPaymentCount > 0)
            .OrderByDescending(p => p.NetCollectedLkr)
            .ToArray();

        if (paidMethods.Length > 0)
        {
            decimal maxCollected = paidMethods.Max(p => p.NetCollectedLkr);
            foreach (PaymentMethodSummaryItem pay in paidMethods)
            {
                double barWidth = maxCollected > 0m
                    ? Math.Max(6.0, (double)(pay.NetCollectedLkr / maxCollected) * MaxChartBarWidth)
                    : 6.0;

                string meta = pay.RefundedPaymentCount > 0
                    ? $"{pay.PaymentCount} paid · {pay.RefundedPaymentCount} refunded ({SalesCalculationService.FormatCurrency(pay.RefundedAmountLkr)})"
                    : $"{pay.PaymentCount} paid";

                PaymentMethodChartPoints.Add(new FinancialChartBarPoint(
                    Label: pay.PaymentMethod.ToDisplayLabel(),
                    AmountLkr: pay.NetCollectedLkr,
                    AmountDisplay: SalesCalculationService.FormatCurrency(pay.NetCollectedLkr),
                    SecondaryMeta: meta,
                    BarWidth: barWidth));
            }
        }
    }

    private (IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows) BuildCurrentCsvPayload()
    {
        string dateFormat = _settingsService.CurrentSettings.DateFormat;
        string rangeLabel = FormatFilterPeriodLabel(dateFormat);

        if (IsPeriodFamilySelected)
        {
            return SalesReportCsvFormatter.BuildPeriodSalesCsv(SelectedReportType.DisplayName, rangeLabel, _rawPeriodItems, dateFormat);
        }

        if (IsMedicineFamilySelected)
        {
            return SalesReportCsvFormatter.BuildMedicineSalesCsv(SelectedReportType.DisplayName, rangeLabel, _rawMedicineItems);
        }

        if (IsCashierReportSelected)
        {
            return SalesReportCsvFormatter.BuildCashierSalesCsv(SelectedReportType.DisplayName, rangeLabel, _rawCashierItems, dateFormat);
        }

        if (IsPaymentMethodReportSelected)
        {
            return SalesReportCsvFormatter.BuildPaymentMethodCsv(SelectedReportType.DisplayName, rangeLabel, _rawPaymentItems);
        }

        return SalesReportCsvFormatter.BuildVoidedTransactionsCsv(SelectedReportType.DisplayName, rangeLabel, _rawVoidedItems, dateFormat);
    }

    private string FormatFilterPeriodLabel(string? dateFormat)
    {
        string fmt = SupportedDateFormats.IsSupported(dateFormat) ? dateFormat!.Trim() : SupportedDateFormats.IsoDate;
        if (StartDate.HasValue && EndDate.HasValue)
        {
            return $"{StartDate.Value.ToString(fmt, CultureInfo.InvariantCulture)} to {EndDate.Value.ToString(fmt, CultureInfo.InvariantCulture)}";
        }

        if (StartDate.HasValue)
        {
            return $"From {StartDate.Value.ToString(fmt, CultureInfo.InvariantCulture)}";
        }

        if (EndDate.HasValue)
        {
            return $"Up to {EndDate.Value.ToString(fmt, CultureInfo.InvariantCulture)}";
        }

        return "All Dates";
    }

    private string ResolveDefaultExportPath(string fileName)
    {
        string? exportDir = _settingsService.CurrentSettings.DefaultExportDirectory;
        if (string.IsNullOrWhiteSpace(exportDir))
        {
            return fileName;
        }

        try
        {
            Directory.CreateDirectory(exportDir);
            return Path.Combine(exportDir, fileName);
        }
        catch
        {
            return fileName;
        }
    }

    private string GetExportFilePrefix() => SelectedReportType.Type switch
    {
        FinancialReportType.DailySales => "Sales_Daily_Report",
        FinancialReportType.WeeklySales => "Sales_Weekly_Report",
        FinancialReportType.MonthlySales => "Sales_Monthly_Report",
        FinancialReportType.CustomDateRangeSales => "Sales_Custom_Range_Report",
        FinancialReportType.MedicineSales => "Sales_Medicine_Wise_Report",
        FinancialReportType.BestSellingMedicines => "Sales_Best_Selling_Medicines",
        FinancialReportType.CashierSales => "Sales_Cashier_Wise_Report",
        FinancialReportType.PaymentMethods => "Sales_Payment_Methods_Report",
        FinancialReportType.RevenueReport => "Financial_Revenue_Report",
        FinancialReportType.HistoricalCogsReport => "Financial_Historical_COGS_Report",
        FinancialReportType.GrossProfitReport => "Financial_Gross_Profit_Report",
        FinancialReportType.VoidedTransactions => "Financial_Voided_Transactions",
        _ => "Financial_Report"
    };

    private bool ValidateDateRange()
    {
        if (StartDate.HasValue && EndDate.HasValue && StartDate.Value.Date > EndDate.Value.Date)
        {
            DateRangeError = "Start Date cannot be later than End Date.";
            NotifyCollectionProperties();
            return false;
        }

        DateRangeError = string.Empty;
        return true;
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        System.Windows.Threading.Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(HandleSessionChangedOnUiThread);
            return;
        }

        HandleSessionChangedOnUiThread();
    }

    private void HandleSessionChangedOnUiThread()
    {
        if (!CanViewFinancialReports)
        {
            ClearReportData();
            _isInitialized = false;
        }

        NotifyAuthStateChanged();
    }

    private void ClearReportData()
    {
        _rawPeriodItems = Array.Empty<SalesPeriodReportItem>();
        _rawMedicineItems = Array.Empty<MedicineSalesReportItem>();
        _rawCashierItems = Array.Empty<CashierSalesReportItem>();
        _rawPaymentItems = Array.Empty<PaymentMethodSummaryItem>();
        _rawVoidedItems = Array.Empty<VoidedSaleReportItem>();

        PeriodRows.Clear();
        MedicineRows.Clear();
        CashierRows.Clear();
        PaymentMethodRows.Clear();
        VoidedRows.Clear();
        SalesTrendChartPoints.Clear();
        PaymentMethodChartPoints.Clear();

        CompletedSalesCount = 0;
        TotalUnitsSold = 0;
        GrossSalesLkr = 0m;
        TotalItemDiscountsLkr = 0m;
        TotalInvoiceDiscountsLkr = 0m;
        CompletedRevenueLkr = 0m;
        HistoricalCogsLkr = 0m;
        GrossProfitLkr = 0m;
        GrossMarginPercent = 0m;
        AverageSaleValueLkr = 0m;
        VoidedSalesCount = 0;
        VoidedTotalAmountLkr = 0m;
        RefundedPaymentCount = 0;
        RefundedAmountLkr = 0m;
    }

    private void NotifyDiscountDisplays()
    {
        OnPropertyChanged(nameof(TotalDiscountsDisplay));
        OnPropertyChanged(nameof(DiscountsBreakdownHint));
    }

    private void NotifyAuthStateChanged()
    {
        OnPropertyChanged(nameof(CanViewFinancialReports));
        OnPropertyChanged(nameof(IsAccessDenied));
        NotifyCollectionProperties();
    }

    private void SetBusyState(bool busy)
    {
        IsBusy = busy;
        RaiseCommandStates();
        OnPropertyChanged(nameof(IsCurrentReportEmpty));
    }

    private void NotifyReportTypeChanged()
    {
        OnPropertyChanged(nameof(ActiveReportHeading));
        OnPropertyChanged(nameof(ActiveReportNote));
        OnPropertyChanged(nameof(IsPeriodFamilySelected));
        OnPropertyChanged(nameof(IsMedicineFamilySelected));
        OnPropertyChanged(nameof(IsCashierReportSelected));
        OnPropertyChanged(nameof(IsPaymentMethodReportSelected));
        OnPropertyChanged(nameof(IsVoidedReportSelected));
        NotifyCollectionProperties();
    }

    private void NotifyCollectionProperties()
    {
        OnPropertyChanged(nameof(HasSalesTrendChartData));
        OnPropertyChanged(nameof(HasPaymentChartData));
        OnPropertyChanged(nameof(HasCurrentReportRows));
        OnPropertyChanged(nameof(IsCurrentReportEmpty));
        OnPropertyChanged(nameof(ShowPeriodGrid));
        OnPropertyChanged(nameof(ShowMedicineGrid));
        OnPropertyChanged(nameof(ShowCashierGrid));
        OnPropertyChanged(nameof(ShowPaymentMethodGrid));
        OnPropertyChanged(nameof(ShowVoidedGrid));
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        _generateReportCommand.RaiseCanExecuteChanged();
        _refreshCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
        _exportCsvCommand.RaiseCanExecuteChanged();
        _applyDailyShortcutCommand.RaiseCanExecuteChanged();
        _applyWeeklyShortcutCommand.RaiseCanExecuteChanged();
        _applyMonthlyShortcutCommand.RaiseCanExecuteChanged();
    }

    private static (
        ISalesReportService ReportService,
        IAuthorizationService AuthService,
        ISessionService SessionService,
        ICsvExportService CsvService,
        IReportExportDialogService ExportDialog,
        ISettingsService Settings) CreateDefaultDependencies()
    {
        DatabaseConnection db = new();
        IAuthorizationService auth = AuthorizationService.Shared;
        ISessionService session = SessionService.Shared;
        ISalesReportService reportService = new SalesReportService(new SalesReportRepository(db), auth, session);
        return (reportService, auth, session, new CsvExportService(), new ReportExportDialogService(), SettingsService.Shared);
    }
}
