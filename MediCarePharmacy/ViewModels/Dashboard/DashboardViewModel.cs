using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.ViewModels.Dashboard;

/// <summary>
/// ViewModel for the main application Dashboard with role-based section visibility.
/// Restricted financial summaries are never exposed to roles lacking <c>ViewFinancialReports</c>.
/// </summary>
public sealed class DashboardViewModel : BaseViewModel
{
    private readonly IAuthorizationService _authorizationService;

    public DashboardViewModel()
        : this(AuthorizationService.Shared)
    {
    }

    public DashboardViewModel(
        IAuthorizationService authorizationService,
        PurchaseDashboardWidgetViewModel? purchaseDashboard = null,
        SalesDashboardWidgetViewModel? salesDashboard = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        PurchaseDashboard = purchaseDashboard ?? new PurchaseDashboardWidgetViewModel(_authorizationService);
        SalesDashboard = salesDashboard ?? new SalesDashboardWidgetViewModel(_authorizationService);
        SalesDashboard.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SalesDashboardWidgetViewModel.TodaysSalesDisplay)
                or nameof(SalesDashboardWidgetViewModel.TodaysSalesSubtitle))
            {
                OnPropertyChanged(nameof(TodaysSalesDisplay));
                OnPropertyChanged(nameof(TodaysSalesSubtitle));
            }
        };

        PageTitle = "Dashboard";
        PageSubtitle = "Role-scoped operational overview and pharmacy indicators";
    }

    public PurchaseDashboardWidgetViewModel PurchaseDashboard { get; }

    public SalesDashboardWidgetViewModel SalesDashboard { get; }

    public bool CanViewPurchasingDashboard => PurchaseDashboard.HasAnyPurchasingAccess;

    public bool CanViewSalesDashboard => SalesDashboard.HasAnySalesAccess;

    public Task InitializeAsync() => Task.WhenAll(PurchaseDashboard.LoadAsync(), SalesDashboard.LoadAsync());

    public bool CanViewFinancialSummary =>
        _authorizationService.HasPermission(Permission.ViewFinancialReports);

    public bool CanViewMedicineCatalogSummary =>
        _authorizationService.HasPermission(Permission.ViewMedicines);

    public bool CanViewInventoryAlertsSummary =>
        _authorizationService.HasPermission(Permission.ViewInventoryReports);

    public bool CanViewSalesCounterSummary =>
        _authorizationService.HasPermission(Permission.ProcessSales)
        && !CanViewFinancialSummary;

    public string TodaysSalesDisplay =>
        CanViewFinancialSummary ? SalesDashboard.TodaysSalesDisplay : "Restricted";

    public string TodaysSalesSubtitle =>
        CanViewFinancialSummary ? SalesDashboard.TodaysSalesSubtitle : "Restricted";

    public string TotalMedicinesDisplay =>
        CanViewMedicineCatalogSummary ? "—" : "Restricted";

    public string LowStockItemsDisplay =>
        CanViewInventoryAlertsSummary ? "—" : "Restricted";

    public string ExpiringMedicinesDisplay =>
        CanViewInventoryAlertsSummary ? "—" : "Restricted";

    public string DashboardScopeMessage =>
        CanViewFinancialSummary
            ? "Administrator overview: full pharmacy KPIs, inventory alerts, and store-wide LKR sales summaries will populate as modules connect."
            : CanViewInventoryAlertsSummary
                ? "Pharmacist overview: medicine catalog, low-stock, and expiry alerts are active. Store-wide financial revenue totals are hidden for your role."
                : CanViewSalesCounterSummary
                    ? "Cashier overview: POS billing, customer lookup, and sellable catalog visibility are enabled. Financial profit/valuation and inventory adjustment alerts are restricted."
                    : "Sign in with an authorized role to view operational summaries.";
}
