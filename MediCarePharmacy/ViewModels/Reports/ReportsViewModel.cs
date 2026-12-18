using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.ViewModels.Reports;

/// <summary>
/// Shared cross-module Reports host coordinating Member 2 (Inventory Reports),
/// Member 3 (Supplier &amp; Purchase Reports), and Member 4 (Sales &amp; Financial Reports).
/// </summary>
public sealed class ReportsViewModel : BaseViewModel
{
    private string _activeReportSection = "Inventory";

    public ReportsViewModel()
        : this(
            InventoryViewModel.CreateDefaultReportsViewModel(),
            new PurchaseReportsViewModel(),
            new FinancialReportsViewModel())
    {
    }

    public ReportsViewModel(
        InventoryReportsViewModel inventoryReportsViewModel,
        PurchaseReportsViewModel? purchaseReportsViewModel = null,
        FinancialReportsViewModel? financialReportsViewModel = null)
    {
        PageTitle = "Reports";
        PageSubtitle = "Inventory valuation, expiry alerts, purchase summaries, and LKR financial reports";

        InventoryReportsViewModel = inventoryReportsViewModel ?? throw new ArgumentNullException(nameof(inventoryReportsViewModel));
        PurchaseReportsViewModel = purchaseReportsViewModel ?? new PurchaseReportsViewModel();
        FinancialReportsViewModel = financialReportsViewModel ?? new FinancialReportsViewModel();
        SelectReportSectionCommand = new RelayCommand(SelectReportSection);
    }

    public InventoryReportsViewModel InventoryReportsViewModel { get; }

    public PurchaseReportsViewModel PurchaseReportsViewModel { get; }

    public FinancialReportsViewModel FinancialReportsViewModel { get; }

    public ICommand SelectReportSectionCommand { get; }

    public string ActiveReportSection
    {
        get => _activeReportSection;
        private set
        {
            if (SetProperty(ref _activeReportSection, value))
            {
                OnPropertyChanged(nameof(IsInventorySection));
                OnPropertyChanged(nameof(IsPurchaseSection));
                OnPropertyChanged(nameof(IsFinancialSection));
            }
        }
    }

    public bool IsInventorySection => ActiveReportSection == "Inventory";
    public bool IsPurchaseSection => ActiveReportSection == "Purchasing";
    public bool IsFinancialSection => ActiveReportSection == "Financial";

    private void SelectReportSection(object? parameter)
    {
        if (parameter is string key && key is "Inventory" or "Purchasing" or "Financial")
        {
            ActiveReportSection = key;
        }
    }
}
