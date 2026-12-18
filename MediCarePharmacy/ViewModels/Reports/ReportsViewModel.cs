using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.ViewModels.Reports;

/// <summary>
/// Shared cross-module Reports host coordinating Member 2 (Inventory Reports),
/// Member 3 (Supplier &amp; Purchase Reports), and Member 4 (Sales &amp; Financial Reports).
/// Enforces per-section permissions so restricted report tabs (such as Financial Reports for
/// Pharmacists and Inventory Managers) are hidden and blocked at the ViewModel level as well as
/// in their backing business services.
/// </summary>
public sealed class ReportsViewModel : BaseViewModel
{
    private readonly IAuthorizationService _authorizationService;
    private string _activeReportSection = "Inventory";

    public ReportsViewModel()
        : this(
            InventoryViewModel.CreateDefaultReportsViewModel(),
            new PurchaseReportsViewModel(),
            new FinancialReportsViewModel(),
            AuthorizationService.Shared)
    {
    }

    public ReportsViewModel(
        InventoryReportsViewModel inventoryReportsViewModel,
        PurchaseReportsViewModel? purchaseReportsViewModel = null,
        FinancialReportsViewModel? financialReportsViewModel = null,
        IAuthorizationService? authorizationService = null)
    {
        PageTitle = "Reports";
        PageSubtitle = "Inventory valuation, expiry alerts, purchase summaries, and LKR financial reports";

        _authorizationService = authorizationService ?? AuthorizationService.Shared;
        InventoryReportsViewModel = inventoryReportsViewModel ?? throw new ArgumentNullException(nameof(inventoryReportsViewModel));
        PurchaseReportsViewModel = purchaseReportsViewModel ?? new PurchaseReportsViewModel();
        FinancialReportsViewModel = financialReportsViewModel ?? new FinancialReportsViewModel();
        SelectReportSectionCommand = new RelayCommand(SelectReportSection, CanSelectReportSection);

        _activeReportSection = ResolveDefaultAuthorizedSection();
    }

    public InventoryReportsViewModel InventoryReportsViewModel { get; }

    public PurchaseReportsViewModel PurchaseReportsViewModel { get; }

    public FinancialReportsViewModel FinancialReportsViewModel { get; }

    public ICommand SelectReportSectionCommand { get; }

    public bool CanViewInventoryReports =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewInventoryReports);

    public bool CanViewPurchaseReports =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewPurchaseReports);

    public bool CanViewFinancialReports =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewFinancialReports);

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

    public bool IsInventorySection => ActiveReportSection == "Inventory" && CanViewInventoryReports;
    public bool IsPurchaseSection => ActiveReportSection == "Purchasing" && CanViewPurchaseReports;
    public bool IsFinancialSection => ActiveReportSection == "Financial" && CanViewFinancialReports;

    private bool CanSelectReportSection(object? parameter) => parameter is string key && key switch
    {
        "Inventory" => CanViewInventoryReports,
        "Purchasing" => CanViewPurchaseReports,
        "Financial" => CanViewFinancialReports,
        _ => false
    };

    private void SelectReportSection(object? parameter)
    {
        if (parameter is string key && CanSelectReportSection(key))
        {
            ActiveReportSection = key;
        }
    }

    private string ResolveDefaultAuthorizedSection()
    {
        if (CanViewInventoryReports) return "Inventory";
        if (CanViewPurchaseReports) return "Purchasing";
        if (CanViewFinancialReports) return "Financial";
        return "Inventory";
    }
}
