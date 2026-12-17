using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Workspace host ViewModel for Member 02 — Inventory navigation destination.
/// Coordinates Batch Stock, Expiry Alerts, Low-Stock Alerts, Stock Movements, and Inventory Reports sub-views.
/// </summary>
public sealed class InventoryViewModel : BaseViewModel
{
    private BaseViewModel _activeSubViewModel;
    private string _activeSectionKey = "Batches";

    public InventoryViewModel()
        : this(
            CreateDefaultBatchStockViewModel(),
            new ExpiryAlertsViewModel(),
            new LowStockAlertsViewModel(),
            new StockMovementsViewModel(),
            new InventoryReportsViewModel())
    {
    }

    public InventoryViewModel(
        BatchStockViewModel batchStockViewModel,
        ExpiryAlertsViewModel expiryAlertsViewModel,
        LowStockAlertsViewModel lowStockAlertsViewModel,
        StockMovementsViewModel stockMovementsViewModel,
        InventoryReportsViewModel inventoryReportsViewModel)
    {
        PageTitle = "Inventory";
        PageSubtitle = "Batch stock quantities, FEFO ordering, expiry monitoring, stock movements, and reports";

        BatchStockViewModel = batchStockViewModel ?? throw new ArgumentNullException(nameof(batchStockViewModel));
        ExpiryAlertsViewModel = expiryAlertsViewModel ?? throw new ArgumentNullException(nameof(expiryAlertsViewModel));
        LowStockAlertsViewModel = lowStockAlertsViewModel ?? throw new ArgumentNullException(nameof(lowStockAlertsViewModel));
        StockMovementsViewModel = stockMovementsViewModel ?? throw new ArgumentNullException(nameof(stockMovementsViewModel));
        InventoryReportsViewModel = inventoryReportsViewModel ?? throw new ArgumentNullException(nameof(inventoryReportsViewModel));
        _activeSubViewModel = BatchStockViewModel;

        SelectSectionCommand = new RelayCommand(SelectSection);
    }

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
            "Expiry" => ExpiryAlertsViewModel,
            "LowStock" => LowStockAlertsViewModel,
            "Movements" => StockMovementsViewModel,
            "Reports" => InventoryReportsViewModel,
            _ => BatchStockViewModel
        };
    }

    private static BatchStockViewModel CreateDefaultBatchStockViewModel()
    {
        DatabaseConnection databaseConnection = new();
        IInventoryAuthorizationProvider authorizationProvider = new DefaultDenyInventoryAuthorizationProvider();
        IMedicineCategoryRepository categoryRepository = new MedicineCategoryRepository(databaseConnection);
        IMedicineRepository medicineRepository = new MedicineRepository(databaseConnection);
        IMedicineBatchRepository batchRepository = new MedicineBatchRepository(databaseConnection);
        IMedicineService medicineService = new MedicineService(medicineRepository, categoryRepository, authorizationProvider);
        IMedicineBatchService batchService = new MedicineBatchService(batchRepository, authorizationProvider);
        IBatchDialogService batchDialogService = new BatchDialogService();

        return new BatchStockViewModel(
            batchService,
            medicineService,
            batchDialogService,
            authorizationProvider);
    }
}
