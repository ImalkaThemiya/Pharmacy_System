using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Purchasing;

namespace MediCarePharmacy.ViewModels.Purchasing;

public enum PurchaseReportType
{
    ExpenditureDaily = 0,
    ExpenditureMonthly = 1,
    SupplierSummary = 2,
    MedicineSummary = 3
}

public enum SupplierReportSortBy
{
    ExpenditureDescending = 0,
    PurchaseCountDescending = 1
}

public sealed record PurchaseReportTypeOption(PurchaseReportType Type, string DisplayName);

public sealed record SupplierSortOption(SupplierReportSortBy SortBy, string DisplayName);

/// <summary>
/// Proportional bar-chart data point rendered with native WPF controls (zero extra chart NuGet dependencies).
/// </summary>
public sealed record PurchaseChartBarPoint(
    string Label,
    decimal AmountLkr,
    string AmountDisplay,
    string SecondaryMeta,
    double BarWidth);

public sealed record PurchasePeriodRow(
    string PeriodLabel,
    string DateRangeDisplay,
    int PurchaseCount,
    int TotalUnitsPurchased,
    decimal GrossLineExpenditureLkr,
    decimal TotalDiscountsLkr,
    decimal NetPurchaseExpenditureLkr,
    string GrossDisplay,
    string DiscountDisplay,
    string NetExpenditureDisplay);

public sealed record SupplierPurchaseReportRow(
    uint SupplierId,
    string SupplierCode,
    string SupplierName,
    bool IsActive,
    string StatusLabel,
    string StatusBadgeState,
    int PurchaseCount,
    int TotalUnitsPurchased,
    decimal GrossLineExpenditureLkr,
    decimal TotalDiscountsLkr,
    decimal NetPurchaseExpenditureLkr,
    string NetExpenditureDisplay,
    DateTime? LastPurchaseDate,
    string LastPurchaseDateDisplay);

public sealed record MedicinePurchaseReportRow(
    uint MedicineId,
    string MedicineCode,
    string MedicineNameDisplay,
    string UnitOfMeasure,
    bool IsActive,
    string StatusLabel,
    string StatusBadgeState,
    int PurchaseCount,
    int BatchCount,
    int TotalUnitsPurchased,
    decimal AverageUnitCostLkr,
    string AverageUnitCostDisplay,
    decimal GrossLineExpenditureLkr,
    string GrossCostDisplay);

/// <summary>
/// ViewModel for Member 03 Supplier &amp; Purchase Reports mounted inside the reserved
/// Purchasing slot of <c>ReportsView</c>. Enforces <see cref="Permission.ViewPurchaseReports"/>,
/// computes live RECEIVED-only LKR summaries, period/supplier/medicine breakdowns,
/// monthly and supplier comparison bar charts, and formula-safe CSV exports.
/// </summary>
public sealed class PurchaseReportsViewModel : BaseViewModel
{
    private const double MaxChartBarWidth = 210.0;

    private static readonly PurchaseSupplierFilterItem AllSuppliersOption =
        new(null, string.Empty, "All Suppliers", true);

    private static readonly PurchaseMedicineFilterItem AllMedicinesOption =
        new(null, string.Empty, "All Medicines", string.Empty, true);

    private readonly IPurchaseReportService _reportService;
    private readonly IAuthorizationService _authorizationService;
    private readonly ICsvExportService _csvExportService;
    private readonly IReportExportDialogService _exportDialogService;
    private readonly ISettingsService _settingsService;

    private readonly AsyncRelayCommand _generateReportCommand;
    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;
    private readonly AsyncRelayCommand _exportCsvCommand;

    private CancellationTokenSource? _activeLoadCts;
    private long _loadSequence;
    private bool _isInitialized;

    private PurchaseReportTypeOption _selectedReportType;
    private SupplierSortOption _selectedSupplierSort;
    private PurchaseSupplierFilterItem _selectedSupplierFilter = AllSuppliersOption;
    private PurchaseMedicineFilterItem _selectedMedicineFilter = AllMedicinesOption;
    private DateTime? _fromDate;
    private DateTime? _toDate;

    private IReadOnlyList<PurchasePeriodReportItem> _rawPeriodItems = Array.Empty<PurchasePeriodReportItem>();
    private IReadOnlyList<SupplierPurchaseReportItem> _rawSupplierItems = Array.Empty<SupplierPurchaseReportItem>();
    private IReadOnlyList<MedicinePurchaseReportItem> _rawMedicineItems = Array.Empty<MedicinePurchaseReportItem>();

    private decimal _totalExpenditureLkr;
    private int _totalReceivedPurchases;
    private decimal _totalDiscountsLkr;
    private int _totalPurchasedQuantity;
    private decimal _averagePurchaseValueLkr;

    private string _loadingMessage = "Generating purchase report...";
    private string _dateRangeError = string.Empty;
    private string _errorMessage = string.Empty;
    private string _statusMessage = string.Empty;

    public PurchaseReportsViewModel()
        : this(CreateDefaultDependencies())
    {
    }

    private PurchaseReportsViewModel(
        (IPurchaseReportService ReportService,
         IAuthorizationService AuthService,
         ICsvExportService CsvService,
         IReportExportDialogService ExportDialog,
         ISettingsService Settings) deps)
        : this(deps.ReportService, deps.AuthService, deps.CsvService, deps.ExportDialog, deps.Settings)
    {
    }

    public PurchaseReportsViewModel(
        IPurchaseReportService reportService,
        IAuthorizationService authorizationService,
        ICsvExportService csvExportService,
        IReportExportDialogService exportDialogService,
        ISettingsService? settingsService = null)
    {
        _reportService = reportService ?? throw new ArgumentNullException(nameof(reportService));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _csvExportService = csvExportService ?? throw new ArgumentNullException(nameof(csvExportService));
        _exportDialogService = exportDialogService ?? throw new ArgumentNullException(nameof(exportDialogService));
        _settingsService = settingsService ?? SettingsService.Shared;

        PageTitle = "Supplier & Purchase Reports";
        PageSubtitle = "Analyze RECEIVED supplier purchases, expenditure trends, and weighted medicine acquisition costs in LKR.";

        ReportTypes =
        [
            new PurchaseReportTypeOption(PurchaseReportType.ExpenditureDaily, "Purchase Expenditure (Daily)"),
            new PurchaseReportTypeOption(PurchaseReportType.ExpenditureMonthly, "Purchase Expenditure (Monthly)"),
            new PurchaseReportTypeOption(PurchaseReportType.SupplierSummary, "Supplier Purchase Report"),
            new PurchaseReportTypeOption(PurchaseReportType.MedicineSummary, "Medicine Purchasing Report")
        ];
        _selectedReportType = ReportTypes[0];

        SupplierSortOptions =
        [
            new SupplierSortOption(SupplierReportSortBy.ExpenditureDescending, "Sort by Expenditure (High to Low)"),
            new SupplierSortOption(SupplierReportSortBy.PurchaseCountDescending, "Sort by Purchase Count (High to Low)")
        ];
        _selectedSupplierSort = SupplierSortOptions[0];

        SupplierFilters = new ObservableCollection<PurchaseSupplierFilterItem> { AllSuppliersOption };
        MedicineFilters = new ObservableCollection<PurchaseMedicineFilterItem> { AllMedicinesOption };

        PeriodRows = new ObservableCollection<PurchasePeriodRow>();
        SupplierRows = new ObservableCollection<SupplierPurchaseReportRow>();
        MedicineRows = new ObservableCollection<MedicinePurchaseReportRow>();
        MonthlyChartPoints = new ObservableCollection<PurchaseChartBarPoint>();
        SupplierChartPoints = new ObservableCollection<PurchaseChartBarPoint>();

        _generateReportCommand = new AsyncRelayCommand(
            () => GenerateReportCoreAsync(refreshFilterLists: false),
            () => CanViewPurchaseReports && !IsBusy);
        _refreshCommand = new AsyncRelayCommand(
            () => GenerateReportCoreAsync(refreshFilterLists: true),
            () => CanViewPurchaseReports && !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(
            ClearFiltersAsync,
            () => CanViewPurchaseReports && !IsBusy);
        _exportCsvCommand = new AsyncRelayCommand(
            ExportCurrentReportToCsvAsync,
            () => CanViewPurchaseReports && !IsBusy && HasCurrentReportRows);
    }

    public IReadOnlyList<PurchaseReportTypeOption> ReportTypes { get; }

    public IReadOnlyList<SupplierSortOption> SupplierSortOptions { get; }

    public ObservableCollection<PurchaseSupplierFilterItem> SupplierFilters { get; }

    public ObservableCollection<PurchaseMedicineFilterItem> MedicineFilters { get; }

    public ObservableCollection<PurchasePeriodRow> PeriodRows { get; }

    public ObservableCollection<SupplierPurchaseReportRow> SupplierRows { get; }

    public ObservableCollection<MedicinePurchaseReportRow> MedicineRows { get; }

    public ObservableCollection<PurchaseChartBarPoint> MonthlyChartPoints { get; }

    public ObservableCollection<PurchaseChartBarPoint> SupplierChartPoints { get; }

    public bool CanViewPurchaseReports =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewPurchaseReports);

    public bool IsAccessDenied => !CanViewPurchaseReports;

    public string AccessDeniedMessage => AuthorizationDeniedException.DefaultMessage;

    public PurchaseReportTypeOption SelectedReportType
    {
        get => _selectedReportType;
        set
        {
            if (value is not null && SetProperty(ref _selectedReportType, value))
            {
                NotifyReportTypeProperties();
                if (_isInitialized && CanViewPurchaseReports)
                {
                    _ = GenerateReportCoreAsync(refreshFilterLists: false);
                }
            }
        }
    }

    public SupplierSortOption SelectedSupplierSort
    {
        get => _selectedSupplierSort;
        set
        {
            if (value is not null && SetProperty(ref _selectedSupplierSort, value))
            {
                RebuildSortedSupplierRows();
            }
        }
    }

    public PurchaseSupplierFilterItem SelectedSupplierFilter
    {
        get => _selectedSupplierFilter;
        set => SetProperty(ref _selectedSupplierFilter, value ?? AllSuppliersOption);
    }

    public PurchaseMedicineFilterItem SelectedMedicineFilter
    {
        get => _selectedMedicineFilter;
        set => SetProperty(ref _selectedMedicineFilter, value ?? AllMedicinesOption);
    }

    public DateTime? FromDate
    {
        get => _fromDate;
        set
        {
            if (SetProperty(ref _fromDate, value))
            {
                ValidateDateRange();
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
            }
        }
    }

    public bool IsPeriodReportSelected =>
        SelectedReportType.Type is PurchaseReportType.ExpenditureDaily or PurchaseReportType.ExpenditureMonthly;

    public bool IsSupplierReportSelected =>
        SelectedReportType.Type == PurchaseReportType.SupplierSummary;

    public bool IsMedicineReportSelected =>
        SelectedReportType.Type == PurchaseReportType.MedicineSummary;

    public string ActiveReportHeading => SelectedReportType.DisplayName;

    public string ActiveReportNote => SelectedReportType.Type switch
    {
        PurchaseReportType.MedicineSummary =>
            "Shows weighted average unit purchase cost and total gross cost BEFORE purchase-level discounts (header discounts are not allocated to individual medicines). RECEIVED purchases only.",
        PurchaseReportType.SupplierSummary =>
            "Includes both active and historical inactive suppliers. Totals reflect RECEIVED purchases only without line-join double counting.",
        _ =>
            "Financial totals aggregate RECEIVED purchase headers only. PENDING and CANCELLED purchases are excluded."
    };

    public decimal TotalExpenditureLkr
    {
        get => _totalExpenditureLkr;
        private set
        {
            if (SetProperty(ref _totalExpenditureLkr, value))
            {
                OnPropertyChanged(nameof(TotalExpenditureDisplay));
            }
        }
    }

    public int TotalReceivedPurchases
    {
        get => _totalReceivedPurchases;
        private set => SetProperty(ref _totalReceivedPurchases, value);
    }

    public decimal TotalDiscountsLkr
    {
        get => _totalDiscountsLkr;
        private set
        {
            if (SetProperty(ref _totalDiscountsLkr, value))
            {
                OnPropertyChanged(nameof(TotalDiscountsDisplay));
            }
        }
    }

    public int TotalPurchasedQuantity
    {
        get => _totalPurchasedQuantity;
        private set => SetProperty(ref _totalPurchasedQuantity, value);
    }

    public decimal AveragePurchaseValueLkr
    {
        get => _averagePurchaseValueLkr;
        private set
        {
            if (SetProperty(ref _averagePurchaseValueLkr, value))
            {
                OnPropertyChanged(nameof(AveragePurchaseValueDisplay));
            }
        }
    }

    public string TotalExpenditureDisplay => PurchaseCalculationService.FormatCurrency(TotalExpenditureLkr);
    public string TotalDiscountsDisplay => PurchaseCalculationService.FormatCurrency(TotalDiscountsLkr);
    public string AveragePurchaseValueDisplay => PurchaseCalculationService.FormatCurrency(AveragePurchaseValueLkr);

    public bool HasMonthlyChartData => MonthlyChartPoints.Count > 0;
    public bool HasSupplierChartData => SupplierChartPoints.Count > 0;

    public bool HasCurrentReportRows => SelectedReportType.Type switch
    {
        PurchaseReportType.SupplierSummary => SupplierRows.Count > 0,
        PurchaseReportType.MedicineSummary => MedicineRows.Count > 0,
        _ => PeriodRows.Count > 0
    };

    public bool IsCurrentReportEmpty => !IsBusy && !HasError && !HasDateRangeError && !HasCurrentReportRows;

    public bool ShowPeriodGrid => IsPeriodReportSelected && PeriodRows.Count > 0;
    public bool ShowSupplierGrid => IsSupplierReportSelected && SupplierRows.Count > 0;
    public bool ShowMedicineGrid => IsMedicineReportSelected && MedicineRows.Count > 0;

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

    public ICommand GenerateReportCommand => _generateReportCommand;
    public ICommand RefreshCommand => _refreshCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;
    public ICommand ExportCsvCommand => _exportCsvCommand;

    public async Task InitializeAsync()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        await GenerateReportCoreAsync(refreshFilterLists: true);
    }

    public async Task GenerateReportAsync()
    {
        _isInitialized = true;
        await GenerateReportCoreAsync(refreshFilterLists: false);
    }

    public async Task ClearFiltersAsync()
    {
        FromDate = null;
        ToDate = null;
        DateRangeError = string.Empty;
        SelectedSupplierFilter = AllSuppliersOption;
        SelectedMedicineFilter = AllMedicinesOption;
        SelectedSupplierSort = SupplierSortOptions[0];
        StatusMessage = string.Empty;

        await GenerateReportCoreAsync(refreshFilterLists: true);
    }

    public async Task<bool> ExportCurrentReportToCsvAsync()
    {
        if (!CanViewPurchaseReports || !HasCurrentReportRows)
        {
            return false;
        }

        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;

        string filePrefix = SelectedReportType.Type switch
        {
            PurchaseReportType.ExpenditureDaily => "Purchase_Expenditure_Daily",
            PurchaseReportType.ExpenditureMonthly => "Purchase_Expenditure_Monthly",
            PurchaseReportType.SupplierSummary => "Supplier_Purchase_Report",
            PurchaseReportType.MedicineSummary => "Medicine_Purchasing_Report",
            _ => "Purchase_Report"
        };

        string defaultFileName = $"{filePrefix}_{DateTime.Now:yyyyMMdd_HHmm}.csv";
        string? filePath = _exportDialogService.ShowSaveCsvDialog(defaultFileName);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            StatusMessage = "CSV export cancelled.";
            return false;
        }

        try
        {
            LoadingMessage = "Exporting CSV report...";
            SetBusyState(true);

            (IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string?>> rows) = BuildCurrentCsvPayload();
            await _csvExportService.ExportAsync(filePath, headers, rows);

            StatusMessage = $"Report exported successfully to {Path.GetFileName(filePath)} ({rows.Count} row(s)).";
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

    private (IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows) BuildCurrentCsvPayload()
    {
        string dateFormat = _settingsService.CurrentSettings.DateFormat;

        return SelectedReportType.Type switch
        {
            PurchaseReportType.ExpenditureDaily =>
                PurchaseReportCsvFormatter.BuildPeriodReport(_rawPeriodItems, PurchaseReportGranularity.Daily),
            PurchaseReportType.ExpenditureMonthly =>
                PurchaseReportCsvFormatter.BuildPeriodReport(_rawPeriodItems, PurchaseReportGranularity.Monthly),
            PurchaseReportType.SupplierSummary =>
                PurchaseReportCsvFormatter.BuildSupplierReport(GetSortedRawSuppliers(), dateFormat),
            PurchaseReportType.MedicineSummary =>
                PurchaseReportCsvFormatter.BuildMedicineReport(_rawMedicineItems),
            _ => (Array.Empty<string>(), Array.Empty<IReadOnlyList<string?>>())
        };
    }

    private bool ValidateDateRange()
    {
        if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
        {
            DateRangeError = "From Date cannot be later than To Date.";
            NotifyCollectionProperties();
            return false;
        }

        DateRangeError = string.Empty;
        return true;
    }

    private async Task GenerateReportCoreAsync(bool refreshFilterLists)
    {
        if (!CanViewPurchaseReports)
        {
            ClearReportData();
            ErrorMessage = AuthorizationDeniedException.DefaultMessage;
            NotifyCollectionProperties();
            return;
        }

        if (!ValidateDateRange())
        {
            return;
        }

        CancellationTokenSource loadCts = new();
        CancellationTokenSource? previous = Interlocked.Exchange(ref _activeLoadCts, loadCts);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }

        long seq = Interlocked.Increment(ref _loadSequence);
        uint? previousSupplierId = SelectedSupplierFilter.SupplierId;
        uint? previousMedicineId = SelectedMedicineFilter.MedicineId;

        try
        {
            LoadingMessage = "Generating purchase report...";
            SetBusyState(true);
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;

            DateOnly? start = FromDate.HasValue ? DateOnly.FromDateTime(FromDate.Value) : null;
            DateOnly? end = ToDate.HasValue ? DateOnly.FromDateTime(ToDate.Value) : null;
            uint? supplierId = SelectedSupplierFilter.SupplierId;
            uint? medicineId = SelectedMedicineFilter.MedicineId;

            PurchaseReportFilter baseFilter = new(
                StartDate: start,
                EndDate: end,
                SupplierId: supplierId,
                MedicineId: medicineId,
                Granularity: SelectedReportType.Type == PurchaseReportType.ExpenditureMonthly
                    ? PurchaseReportGranularity.Monthly
                    : PurchaseReportGranularity.Daily,
                StatusFilter: PurchaseStatus.Received);

            PurchaseReportFilter monthlyFilter = baseFilter with { Granularity = PurchaseReportGranularity.Monthly };

            Task<PurchaseExpenditureSummary> summaryTask = _reportService.GetExpenditureSummaryAsync(baseFilter, loadCts.Token);
            Task<IReadOnlyList<PurchasePeriodReportItem>> monthlyChartTask = _reportService.GetPeriodBreakdownAsync(monthlyFilter, loadCts.Token);
            Task<IReadOnlyList<SupplierPurchaseReportItem>> supplierReportTask = _reportService.GetSupplierPurchaseReportAsync(baseFilter, loadCts.Token);
            Task<IReadOnlyList<PurchasePeriodReportItem>>? dailyTask = SelectedReportType.Type == PurchaseReportType.ExpenditureDaily
                ? _reportService.GetPeriodBreakdownAsync(baseFilter, loadCts.Token)
                : null;
            Task<IReadOnlyList<MedicinePurchaseReportItem>>? medicineTask = SelectedReportType.Type == PurchaseReportType.MedicineSummary
                ? _reportService.GetMedicinePurchaseReportAsync(baseFilter, loadCts.Token)
                : null;

            Task<IReadOnlyList<PurchaseSupplierFilterItem>>? suppliersListTask = refreshFilterLists
                ? _reportService.GetReportFilterSuppliersAsync(loadCts.Token)
                : null;
            Task<IReadOnlyList<PurchaseMedicineFilterItem>>? medicinesListTask = refreshFilterLists
                ? _reportService.GetReportFilterMedicinesAsync(loadCts.Token)
                : null;

            PurchaseExpenditureSummary summary = await summaryTask;
            IReadOnlyList<PurchasePeriodReportItem> monthlyItems = await monthlyChartTask;
            IReadOnlyList<SupplierPurchaseReportItem> supplierItems = await supplierReportTask;
            IReadOnlyList<PurchasePeriodReportItem> activePeriodItems = dailyTask is not null
                ? await dailyTask
                : monthlyItems;
            IReadOnlyList<MedicinePurchaseReportItem> medicineItems = medicineTask is not null
                ? await medicineTask
                : Array.Empty<MedicinePurchaseReportItem>();

            IReadOnlyList<PurchaseSupplierFilterItem>? filterSuppliers = suppliersListTask is not null ? await suppliersListTask : null;
            IReadOnlyList<PurchaseMedicineFilterItem>? filterMedicines = medicinesListTask is not null ? await medicinesListTask : null;

            if (loadCts.IsCancellationRequested || seq != Volatile.Read(ref _loadSequence))
            {
                return;
            }

            if (filterSuppliers is not null)
            {
                SupplierFilters.Clear();
                SupplierFilters.Add(AllSuppliersOption);
                foreach (PurchaseSupplierFilterItem sup in filterSuppliers)
                {
                    SupplierFilters.Add(sup);
                }

                SelectedSupplierFilter = previousSupplierId.HasValue
                    ? SupplierFilters.FirstOrDefault(s => s.SupplierId == previousSupplierId.Value) ?? AllSuppliersOption
                    : AllSuppliersOption;
            }

            if (filterMedicines is not null)
            {
                MedicineFilters.Clear();
                MedicineFilters.Add(AllMedicinesOption);
                foreach (PurchaseMedicineFilterItem med in filterMedicines)
                {
                    MedicineFilters.Add(med);
                }

                SelectedMedicineFilter = previousMedicineId.HasValue
                    ? MedicineFilters.FirstOrDefault(m => m.MedicineId == previousMedicineId.Value) ?? AllMedicinesOption
                    : AllMedicinesOption;
            }

            // Summary KPI cards
            TotalExpenditureLkr = summary.NetPurchaseExpenditureLkr;
            TotalReceivedPurchases = summary.PurchaseCount;
            TotalDiscountsLkr = summary.TotalDiscountsLkr;
            TotalPurchasedQuantity = summary.TotalUnitsPurchased;
            AveragePurchaseValueLkr = summary.AverageReceivedPurchaseValueLkr;

            // Raw caches for sorting & CSV export
            _rawPeriodItems = activePeriodItems;
            _rawSupplierItems = supplierItems;
            _rawMedicineItems = medicineItems;

            string activeDateFormat = SupportedDateFormats.IsSupported(_settingsService.CurrentSettings.DateFormat)
                ? _settingsService.CurrentSettings.DateFormat.Trim()
                : SupportedDateFormats.IsoDate;

            // Populate Period DataGrid rows
            PeriodRows.Clear();
            foreach (PurchasePeriodReportItem item in activePeriodItems)
            {
                string rangeDisplay = item.PeriodStartDate == item.PeriodEndDate
                    ? item.PeriodStartDate.ToString(activeDateFormat, CultureInfo.InvariantCulture)
                    : $"{item.PeriodStartDate.ToString(activeDateFormat, CultureInfo.InvariantCulture)} – {item.PeriodEndDate.ToString(activeDateFormat, CultureInfo.InvariantCulture)}";

                PeriodRows.Add(new PurchasePeriodRow(
                    PeriodLabel: item.PeriodLabel,
                    DateRangeDisplay: rangeDisplay,
                    PurchaseCount: item.PurchaseCount,
                    TotalUnitsPurchased: item.TotalUnitsPurchased,
                    GrossLineExpenditureLkr: item.GrossLineExpenditureLkr,
                    TotalDiscountsLkr: item.TotalDiscountsLkr,
                    NetPurchaseExpenditureLkr: item.NetPurchaseExpenditureLkr,
                    GrossDisplay: PurchaseCalculationService.FormatCurrency(item.GrossLineExpenditureLkr),
                    DiscountDisplay: PurchaseCalculationService.FormatCurrency(item.TotalDiscountsLkr),
                    NetExpenditureDisplay: PurchaseCalculationService.FormatCurrency(item.NetPurchaseExpenditureLkr)));
            }

            // Populate Supplier DataGrid rows (respecting sort mode)
            RebuildSortedSupplierRows();

            // Populate Medicine DataGrid rows
            MedicineRows.Clear();
            foreach (MedicinePurchaseReportItem med in medicineItems)
            {
                string baseName = string.IsNullOrWhiteSpace(med.DosageStrength)
                    ? $"{med.BrandName} ({med.GenericName})"
                    : $"{med.BrandName} ({med.GenericName} {med.DosageStrength})";

                MedicineRows.Add(new MedicinePurchaseReportRow(
                    MedicineId: med.MedicineId,
                    MedicineCode: med.MedicineCode,
                    MedicineNameDisplay: baseName,
                    UnitOfMeasure: med.UnitOfMeasure,
                    IsActive: med.IsActive,
                    StatusLabel: med.IsActive ? "Active" : "Inactive",
                    StatusBadgeState: med.IsActive ? "Success" : "Neutral",
                    PurchaseCount: med.PurchaseCount,
                    BatchCount: med.BatchCount,
                    TotalUnitsPurchased: med.TotalUnitsPurchased,
                    AverageUnitCostLkr: med.AverageUnitCostLkr,
                    AverageUnitCostDisplay: PurchaseCalculationService.FormatCurrency(med.AverageUnitCostLkr),
                    GrossLineExpenditureLkr: med.GrossLineExpenditureLkr,
                    GrossCostDisplay: PurchaseCalculationService.FormatCurrency(med.GrossLineExpenditureLkr)));
            }

            // Build Monthly Purchase Expenditure Chart (chronological, up to 12 most recent months)
            BuildMonthlyChart(monthlyItems);

            // Build Supplier Expenditure Comparison Chart (top 8 suppliers by net expenditure)
            BuildSupplierChart(supplierItems);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer report generation call.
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

    private IReadOnlyList<SupplierPurchaseReportItem> GetSortedRawSuppliers()
    {
        return SelectedSupplierSort.SortBy switch
        {
            SupplierReportSortBy.PurchaseCountDescending => _rawSupplierItems
                .OrderByDescending(s => s.PurchaseCount)
                .ThenByDescending(s => s.NetPurchaseExpenditureLkr)
                .ThenBy(s => s.SupplierName, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            _ => _rawSupplierItems
                .OrderByDescending(s => s.NetPurchaseExpenditureLkr)
                .ThenByDescending(s => s.PurchaseCount)
                .ThenBy(s => s.SupplierName, StringComparer.OrdinalIgnoreCase)
                .ToArray()
        };
    }

    private void RebuildSortedSupplierRows()
    {
        string activeDateFormat = SupportedDateFormats.IsSupported(_settingsService.CurrentSettings.DateFormat)
            ? _settingsService.CurrentSettings.DateFormat.Trim()
            : SupportedDateFormats.IsoDate;

        SupplierRows.Clear();
        foreach (SupplierPurchaseReportItem sup in GetSortedRawSuppliers())
        {
            SupplierRows.Add(new SupplierPurchaseReportRow(
                SupplierId: sup.SupplierId,
                SupplierCode: sup.SupplierCode,
                SupplierName: sup.SupplierName,
                IsActive: sup.IsActive,
                StatusLabel: sup.IsActive ? "Active" : "Inactive",
                StatusBadgeState: sup.IsActive ? "Success" : "Neutral",
                PurchaseCount: sup.PurchaseCount,
                TotalUnitsPurchased: sup.TotalUnitsPurchased,
                GrossLineExpenditureLkr: sup.GrossLineExpenditureLkr,
                TotalDiscountsLkr: sup.TotalDiscountsLkr,
                NetPurchaseExpenditureLkr: sup.NetPurchaseExpenditureLkr,
                NetExpenditureDisplay: PurchaseCalculationService.FormatCurrency(sup.NetPurchaseExpenditureLkr),
                LastPurchaseDate: sup.LastPurchaseDate,
                LastPurchaseDateDisplay: sup.LastPurchaseDate.HasValue
                    ? sup.LastPurchaseDate.Value.ToString(activeDateFormat, CultureInfo.InvariantCulture)
                    : "—"));
        }

        NotifyCollectionProperties();
    }

    private void BuildMonthlyChart(IReadOnlyList<PurchasePeriodReportItem> monthlyItems)
    {
        MonthlyChartPoints.Clear();
        PurchasePeriodReportItem[] recent = monthlyItems
            .Take(12)
            .OrderBy(p => p.PeriodLabel, StringComparer.Ordinal)
            .ToArray();

        if (recent.Length == 0)
        {
            return;
        }

        decimal maxAmount = recent.Max(p => p.NetPurchaseExpenditureLkr);
        foreach (PurchasePeriodReportItem item in recent)
        {
            double width = maxAmount > 0m
                ? Math.Max(6.0, (double)(item.NetPurchaseExpenditureLkr / maxAmount) * MaxChartBarWidth)
                : 6.0;

            MonthlyChartPoints.Add(new PurchaseChartBarPoint(
                Label: item.PeriodLabel,
                AmountLkr: item.NetPurchaseExpenditureLkr,
                AmountDisplay: PurchaseCalculationService.FormatCurrency(item.NetPurchaseExpenditureLkr),
                SecondaryMeta: $"{item.PurchaseCount} PO(s)",
                BarWidth: width));
        }
    }

    private void BuildSupplierChart(IReadOnlyList<SupplierPurchaseReportItem> supplierItems)
    {
        SupplierChartPoints.Clear();
        SupplierPurchaseReportItem[] topSuppliers = supplierItems
            .OrderByDescending(s => s.NetPurchaseExpenditureLkr)
            .Take(8)
            .ToArray();

        if (topSuppliers.Length == 0)
        {
            return;
        }

        decimal maxAmount = topSuppliers.Max(s => s.NetPurchaseExpenditureLkr);
        foreach (SupplierPurchaseReportItem sup in topSuppliers)
        {
            double width = maxAmount > 0m
                ? Math.Max(6.0, (double)(sup.NetPurchaseExpenditureLkr / maxAmount) * MaxChartBarWidth)
                : 6.0;

            string label = sup.IsActive
                ? $"{sup.SupplierCode} · {sup.SupplierName}"
                : $"{sup.SupplierCode} · {sup.SupplierName} (Inactive)";

            SupplierChartPoints.Add(new PurchaseChartBarPoint(
                Label: label,
                AmountLkr: sup.NetPurchaseExpenditureLkr,
                AmountDisplay: PurchaseCalculationService.FormatCurrency(sup.NetPurchaseExpenditureLkr),
                SecondaryMeta: $"{sup.PurchaseCount} PO(s)",
                BarWidth: width));
        }
    }

    private void ClearReportData()
    {
        _rawPeriodItems = Array.Empty<PurchasePeriodReportItem>();
        _rawSupplierItems = Array.Empty<SupplierPurchaseReportItem>();
        _rawMedicineItems = Array.Empty<MedicinePurchaseReportItem>();

        PeriodRows.Clear();
        SupplierRows.Clear();
        MedicineRows.Clear();
        MonthlyChartPoints.Clear();
        SupplierChartPoints.Clear();

        TotalExpenditureLkr = 0m;
        TotalReceivedPurchases = 0;
        TotalDiscountsLkr = 0m;
        TotalPurchasedQuantity = 0;
        AveragePurchaseValueLkr = 0m;
    }

    private void SetBusyState(bool busy)
    {
        IsBusy = busy;
        RaiseCommandStates();
        OnPropertyChanged(nameof(IsCurrentReportEmpty));
    }

    private void NotifyReportTypeProperties()
    {
        OnPropertyChanged(nameof(IsPeriodReportSelected));
        OnPropertyChanged(nameof(IsSupplierReportSelected));
        OnPropertyChanged(nameof(IsMedicineReportSelected));
        OnPropertyChanged(nameof(ActiveReportHeading));
        OnPropertyChanged(nameof(ActiveReportNote));
        NotifyCollectionProperties();
    }

    private void NotifyCollectionProperties()
    {
        OnPropertyChanged(nameof(HasMonthlyChartData));
        OnPropertyChanged(nameof(HasSupplierChartData));
        OnPropertyChanged(nameof(HasCurrentReportRows));
        OnPropertyChanged(nameof(IsCurrentReportEmpty));
        OnPropertyChanged(nameof(ShowPeriodGrid));
        OnPropertyChanged(nameof(ShowSupplierGrid));
        OnPropertyChanged(nameof(ShowMedicineGrid));
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        _generateReportCommand.RaiseCanExecuteChanged();
        _refreshCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
        _exportCsvCommand.RaiseCanExecuteChanged();
    }

    private static (
        IPurchaseReportService ReportService,
        IAuthorizationService AuthService,
        ICsvExportService CsvService,
        IReportExportDialogService ExportDialog,
        ISettingsService Settings) CreateDefaultDependencies()
    {
        DatabaseConnection db = new();
        IAuthorizationService auth = AuthorizationService.Shared;
        IPurchaseReportService reportService = new PurchaseReportService(new PurchaseReportRepository(db), auth);
        return (reportService, auth, new CsvExportService(), new ReportExportDialogService(), SettingsService.Shared);
    }
}
