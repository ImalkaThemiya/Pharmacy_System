using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Workspace host ViewModel for Member 02 — Inventory navigation destination.
/// Coordinates Inventory Overview, Batches &amp; Stock, Expiry &amp; Stock Alerts, Stock Movements, and Inventory Reports.
/// </summary>
public sealed class InventoryViewModel : BaseViewModel
{
    private BaseViewModel _activeSubViewModel;
    private string _activeSectionKey = "Overview";

    public InventoryViewModel()
        : this(CreateDefaultSubViewModels(new DefaultDenyInventoryAuthorizationProvider()))
    {
    }

    public InventoryViewModel(
        IInventoryAuthorizationProvider authorizationProvider,
        IAuthorizationService? authorizationService = null)
        : this(CreateDefaultSubViewModels(
            authorizationProvider ?? throw new ArgumentNullException(nameof(authorizationProvider)),
            authorizationService))
    {
    }

    public InventoryViewModel(
        InventoryOverviewViewModel overviewViewModel,
        BatchStockViewModel batchStockViewModel,
        InventoryAlertsViewModel alertsViewModel,
        StockMovementsViewModel stockMovementsViewModel,
        InventoryReportsViewModel inventoryReportsViewModel)
    {
        PageTitle = "Inventory";
        PageSubtitle = "Aggregate medicine stock, batch levels, authorized stock adjustments, alerts, audit movements, and reports";

        OverviewViewModel = overviewViewModel ?? throw new ArgumentNullException(nameof(overviewViewModel));
        BatchStockViewModel = batchStockViewModel ?? throw new ArgumentNullException(nameof(batchStockViewModel));
        AlertsViewModel = alertsViewModel ?? throw new ArgumentNullException(nameof(alertsViewModel));
        StockMovementsViewModel = stockMovementsViewModel ?? throw new ArgumentNullException(nameof(stockMovementsViewModel));
        InventoryReportsViewModel = inventoryReportsViewModel ?? throw new ArgumentNullException(nameof(inventoryReportsViewModel));

        OverviewViewModel.StockAdjusted += OnStockMutated;
        BatchStockViewModel.StockChanged += OnStockMutated;
        AlertsViewModel.StockDisposed += OnStockMutated;

        _activeSubViewModel = OverviewViewModel;
        SelectSectionCommand = new RelayCommand(SelectSection);
    }

    private InventoryViewModel(
        (InventoryOverviewViewModel Overview,
         BatchStockViewModel Batches,
         InventoryAlertsViewModel Alerts,
         StockMovementsViewModel Movements,
         InventoryReportsViewModel Reports) group)
        : this(group.Overview, group.Batches, group.Alerts, group.Movements, group.Reports)
    {
    }

    public InventoryOverviewViewModel OverviewViewModel { get; }

    public BatchStockViewModel BatchStockViewModel { get; }

    public InventoryAlertsViewModel AlertsViewModel { get; }

    public StockMovementsViewModel StockMovementsViewModel { get; }

    public InventoryReportsViewModel InventoryReportsViewModel { get; }

    public ICommand SelectSectionCommand { get; }

    public BaseViewModel ActiveSubViewModel
    {
        get => _activeSubViewModel;
        private set => SetProperty(ref _activeSubViewModel, value);
    }

    public string ActiveSectionKey
    {
        get => _activeSectionKey;
        private set => SetProperty(ref _activeSectionKey, value);
    }

    private void SelectSection(object? parameter)
    {
        if (parameter is not string key)
        {
            return;
        }

        ActiveSectionKey = key;
        ActiveSubViewModel = key switch
        {
            "Batches" => BatchStockViewModel,
            "Alerts" => AlertsViewModel,
            "Movements" => StockMovementsViewModel,
            "Reports" => InventoryReportsViewModel,
            _ => OverviewViewModel
        };
    }

    private async void OnStockMutated(object? sender, EventArgs e)
    {
        try
        {
            if (!ReferenceEquals(sender, OverviewViewModel))
            {
                await OverviewViewModel.LoadOverviewAsync();
            }

            if (!ReferenceEquals(sender, BatchStockViewModel))
            {
                await BatchStockViewModel.LoadBatchesAsync();
            }

            if (!ReferenceEquals(sender, AlertsViewModel))
            {
                await AlertsViewModel.LoadActiveAlertsAsync();
            }

            await StockMovementsViewModel.LoadMovementsAsync();
            await InventoryReportsViewModel.GenerateSelectedReportAsync();
        }
        catch
        {
            // Individual sub-ViewModels surface errors safely via their ErrorMessage banners.
        }
    }

    public static InventoryReportsViewModel CreateDefaultReportsViewModel(IAuthorizationService? authorizationService = null)
    {
        DatabaseConnection databaseConnection = new();
        IInventoryAuthorizationProvider authorizationProvider = new DefaultDenyInventoryAuthorizationProvider();
        IMedicineCategoryRepository categoryRepository = new MedicineCategoryRepository(databaseConnection);
        IMedicineRepository medicineRepository = new MedicineRepository(databaseConnection);
        IStockMovementRepository stockMovementRepository = new StockMovementRepository(databaseConnection);
        IInventoryReportRepository reportRepository = new InventoryReportRepository(databaseConnection);

        IMedicineCategoryService categoryService = new MedicineCategoryService(categoryRepository, authorizationProvider);
        IMedicineService medicineService = new MedicineService(medicineRepository, categoryRepository, authorizationProvider);
        IInventoryReportService reportService = new InventoryReportService(reportRepository, stockMovementRepository, authorizationService);
        ICsvExportService csvExportService = new CsvExportService();
        IReportExportDialogService exportDialogService = new ReportExportDialogService();

        return new InventoryReportsViewModel(
            reportService,
            categoryService,
            medicineService,
            csvExportService,
            exportDialogService);
    }

    private static (InventoryOverviewViewModel Overview, BatchStockViewModel Batches, InventoryAlertsViewModel Alerts, StockMovementsViewModel Movements, InventoryReportsViewModel Reports)
        CreateDefaultSubViewModels(IInventoryAuthorizationProvider authorizationProvider, IAuthorizationService? authorizationService = null)
    {
        DatabaseConnection databaseConnection = new();
        IMedicineCategoryRepository categoryRepository = new MedicineCategoryRepository(databaseConnection);
        IMedicineRepository medicineRepository = new MedicineRepository(databaseConnection);
        IMedicineBatchRepository batchRepository = new MedicineBatchRepository(databaseConnection);
        IStockMovementRepository stockMovementRepository = new StockMovementRepository(databaseConnection);
        IInventoryReportRepository reportRepository = new InventoryReportRepository(databaseConnection);

        IMedicineCategoryService categoryService = new MedicineCategoryService(categoryRepository, authorizationProvider);
        IMedicineService medicineService = new MedicineService(medicineRepository, categoryRepository, authorizationProvider);
        IMedicineBatchService batchService = new MedicineBatchService(batchRepository, authorizationProvider);
        IInventoryStockService stockService = new InventoryStockService(databaseConnection, batchRepository, stockMovementRepository, authorizationProvider);
        IInventoryReportService reportService = new InventoryReportService(reportRepository, stockMovementRepository, authorizationService);

        IBatchDialogService batchDialogService = new BatchDialogService();
        IStockAdjustmentDialogService adjustmentDialogService = new StockAdjustmentDialogService();
        IDialogService dialogService = new DialogService();
        ICsvExportService csvExportService = new CsvExportService();
        IReportExportDialogService exportDialogService = new ReportExportDialogService();

        InventoryOverviewViewModel overviewViewModel = new(
            reportService,
            categoryService,
            batchService,
            stockService,
            adjustmentDialogService,
            dialogService,
            authorizationProvider);

        BatchStockViewModel batchStockViewModel = new(
            batchService,
            medicineService,
            stockService,
            batchDialogService,
            adjustmentDialogService,
            dialogService,
            authorizationProvider);

        InventoryAlertsViewModel alertsViewModel = new(
            reportService,
            categoryService,
            batchService,
            stockService,
            adjustmentDialogService,
            dialogService,
            authorizationProvider);

        StockMovementsViewModel stockMovementsViewModel = new(
            reportService,
            medicineService,
            batchService);

        InventoryReportsViewModel inventoryReportsViewModel = new(
            reportService,
            categoryService,
            medicineService,
            csvExportService,
            exportDialogService);

        return (overviewViewModel, batchStockViewModel, alertsViewModel, stockMovementsViewModel, inventoryReportsViewModel);
    }
}
