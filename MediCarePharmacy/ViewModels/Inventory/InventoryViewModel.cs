using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Workspace host ViewModel for Member 02 — Inventory navigation destination.
/// Coordinates Inventory Overview, Batches &amp; Stock, Expiry Alerts, Low-Stock Alerts, Stock Movements, and Reports.
/// </summary>
public sealed class InventoryViewModel : BaseViewModel
{
    private BaseViewModel _activeSubViewModel;
    private string _activeSectionKey = "Overview";

    public InventoryViewModel()
        : this(CreateDefaultSubViewModels())
    {
    }

    public InventoryViewModel(
        InventoryOverviewViewModel overviewViewModel,
        BatchStockViewModel batchStockViewModel,
        ExpiryAlertsViewModel expiryAlertsViewModel,
        LowStockAlertsViewModel lowStockAlertsViewModel,
        StockMovementsViewModel stockMovementsViewModel,
        InventoryReportsViewModel inventoryReportsViewModel)
    {
        PageTitle = "Inventory";
        PageSubtitle = "Aggregate medicine stock, batch levels, authorized stock adjustments, alerts, and audit movements";

        OverviewViewModel = overviewViewModel ?? throw new ArgumentNullException(nameof(overviewViewModel));
        BatchStockViewModel = batchStockViewModel ?? throw new ArgumentNullException(nameof(batchStockViewModel));
        ExpiryAlertsViewModel = expiryAlertsViewModel ?? throw new ArgumentNullException(nameof(expiryAlertsViewModel));
        LowStockAlertsViewModel = lowStockAlertsViewModel ?? throw new ArgumentNullException(nameof(lowStockAlertsViewModel));
        StockMovementsViewModel = stockMovementsViewModel ?? throw new ArgumentNullException(nameof(stockMovementsViewModel));
        InventoryReportsViewModel = inventoryReportsViewModel ?? throw new ArgumentNullException(nameof(inventoryReportsViewModel));

        OverviewViewModel.StockAdjusted += OnOverviewStockAdjusted;
        BatchStockViewModel.StockChanged += OnBatchStockChanged;

        _activeSubViewModel = OverviewViewModel;
        SelectSectionCommand = new RelayCommand(SelectSection);
    }

    private InventoryViewModel((InventoryOverviewViewModel Overview, BatchStockViewModel Batches) pair)
        : this(
            pair.Overview,
            pair.Batches,
            new ExpiryAlertsViewModel(),
            new LowStockAlertsViewModel(),
            new StockMovementsViewModel(),
            new InventoryReportsViewModel())
    {
    }

    public InventoryOverviewViewModel OverviewViewModel { get; }

    public BatchStockViewModel BatchStockViewModel { get; }

    public ExpiryAlertsViewModel ExpiryAlertsViewModel { get; }

    public LowStockAlertsViewModel LowStockAlertsViewModel { get; }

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
            "Expiry" => ExpiryAlertsViewModel,
            "LowStock" => LowStockAlertsViewModel,
            "Movements" => StockMovementsViewModel,
            "Reports" => InventoryReportsViewModel,
            _ => OverviewViewModel
        };
    }

    private async void OnOverviewStockAdjusted(object? sender, EventArgs e)
    {
        await BatchStockViewModel.LoadBatchesAsync();
    }

    private async void OnBatchStockChanged(object? sender, EventArgs e)
    {
        await OverviewViewModel.LoadOverviewAsync();
    }

    private static (InventoryOverviewViewModel Overview, BatchStockViewModel Batches) CreateDefaultSubViewModels()
    {
        DatabaseConnection databaseConnection = new();
        IInventoryAuthorizationProvider authorizationProvider = new DefaultDenyInventoryAuthorizationProvider();
        IMedicineCategoryRepository categoryRepository = new MedicineCategoryRepository(databaseConnection);
        IMedicineRepository medicineRepository = new MedicineRepository(databaseConnection);
        IMedicineBatchRepository batchRepository = new MedicineBatchRepository(databaseConnection);
        IStockMovementRepository stockMovementRepository = new StockMovementRepository(databaseConnection);
        IInventoryReportRepository reportRepository = new InventoryReportRepository(databaseConnection);

        IMedicineCategoryService categoryService = new MedicineCategoryService(categoryRepository, authorizationProvider);
        IMedicineService medicineService = new MedicineService(medicineRepository, categoryRepository, authorizationProvider);
        IMedicineBatchService batchService = new MedicineBatchService(batchRepository, authorizationProvider);
        IInventoryStockService stockService = new InventoryStockService(databaseConnection, batchRepository, stockMovementRepository, authorizationProvider);
        IInventoryReportService reportService = new InventoryReportService(reportRepository, stockMovementRepository);

        IBatchDialogService batchDialogService = new BatchDialogService();
        IStockAdjustmentDialogService adjustmentDialogService = new StockAdjustmentDialogService();
        IDialogService dialogService = new DialogService();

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

        return (overviewViewModel, batchStockViewModel);
    }
}
