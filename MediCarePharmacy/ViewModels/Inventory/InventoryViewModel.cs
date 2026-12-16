using System.Windows.Input;
using MediCarePharmacy.Helpers;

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
    {
        PageTitle = "Inventory";
        PageSubtitle = "Batch stock quantities, FEFO ordering, expiry monitoring, stock movements, and reports";

        BatchStockViewModel = new BatchStockViewModel();
        ExpiryAlertsViewModel = new ExpiryAlertsViewModel();
        LowStockAlertsViewModel = new LowStockAlertsViewModel();
        StockMovementsViewModel = new StockMovementsViewModel();
        InventoryReportsViewModel = new InventoryReportsViewModel();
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
}
