using System.Collections.ObjectModel;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.ViewModels.Dashboard;

public sealed record DashboardInventoryAlertRow(
    string Title,
    string Detail,
    string StatusLabel,
    string StatusBadgeState);

/// <summary>
/// ViewModel for the main application Dashboard with role-based section visibility.
/// Restricted financial summaries are never exposed to roles lacking <c>ViewFinancialReports</c>.
/// </summary>
public sealed class DashboardViewModel : BaseViewModel
{
    private readonly IAuthorizationService _authorizationService;
    private readonly IInventoryAlertSummaryService _inventoryAlertService;

    private bool _inventoryLoaded;
    private int _totalActiveMedicines;
    private int _lowStockCount;
    private int _outOfStockCount;
    private int _expiringSoonCount;
    private int _expiredWithStockCount;

    public DashboardViewModel()
        : this(AuthorizationService.Shared)
    {
    }

    public DashboardViewModel(
        IAuthorizationService authorizationService,
        PurchaseDashboardWidgetViewModel? purchaseDashboard = null,
        SalesDashboardWidgetViewModel? salesDashboard = null,
        IInventoryAlertSummaryService? inventoryAlertService = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        PurchaseDashboard = purchaseDashboard ?? new PurchaseDashboardWidgetViewModel(_authorizationService);
        SalesDashboard = salesDashboard ?? new SalesDashboardWidgetViewModel(_authorizationService);

        if (inventoryAlertService is not null)
        {
            _inventoryAlertService = inventoryAlertService;
        }
        else
        {
            DatabaseConnection db = new();
            _inventoryAlertService = new InventoryReportService(new InventoryReportRepository(db), new StockMovementRepository(db));
        }

        InventoryAlerts = new ObservableCollection<DashboardInventoryAlertRow>();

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

    public ObservableCollection<DashboardInventoryAlertRow> InventoryAlerts { get; }

    public bool HasInventoryAlerts => InventoryAlerts.Count > 0;

    public bool IsInventoryAlertsEmpty => !HasInventoryAlerts;

    public bool CanViewPurchasingDashboard => PurchaseDashboard.HasAnyPurchasingAccess;

    public bool CanViewSalesDashboard => SalesDashboard.HasAnySalesAccess;

    public Task InitializeAsync() => Task.WhenAll(
        PurchaseDashboard.LoadAsync(),
        SalesDashboard.LoadAsync(),
        LoadInventorySummaryAsync());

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
        !CanViewMedicineCatalogSummary ? "Restricted" : (_inventoryLoaded ? _totalActiveMedicines.ToString() : "—");

    public string TotalMedicinesSubtitle =>
        !CanViewMedicineCatalogSummary ? "Restricted" : "Active catalog medicines";

    public string LowStockItemsDisplay =>
        !CanViewInventoryAlertsSummary ? "Restricted" : (_inventoryLoaded ? (_lowStockCount + _outOfStockCount).ToString() : "—");

    public string LowStockItemsSubtitle =>
        !CanViewInventoryAlertsSummary
            ? "Restricted"
            : (_inventoryLoaded
                ? $"{_lowStockCount} low stock · {_outOfStockCount} out of stock"
                : "Below reorder level (sellable stock)");

    public string ExpiringMedicinesDisplay =>
        !CanViewInventoryAlertsSummary ? "Restricted" : (_inventoryLoaded ? (_expiringSoonCount + _expiredWithStockCount).ToString() : "—");

    public string ExpiringMedicinesSubtitle =>
        !CanViewInventoryAlertsSummary
            ? "Restricted"
            : (_inventoryLoaded
                ? $"{_expiringSoonCount} expiring (30d) · {_expiredWithStockCount} expired"
                : "Batches expiring within 30 days or expired");

    public string DashboardScopeMessage =>
        CanViewFinancialSummary
            ? "Administrator overview: live pharmacy KPIs, inventory alerts, purchasing overview, and store-wide LKR sales summaries."
            : CanViewInventoryAlertsSummary && CanViewPurchasingDashboard && !CanViewSalesDashboard
                ? "Inventory Manager overview: live inventory stock, low-stock and expiry alerts, supplier purchasing metrics, and inventory/purchase reports. Sales, customer, user, and financial profit data are restricted."
                : CanViewInventoryAlertsSummary && CanViewSalesDashboard
                    ? "Pharmacist overview: medicine catalog, inventory/expiry monitoring, and POS counter summaries are active. Stock adjustments, purchasing, and store-wide financial totals are restricted."
                    : CanViewSalesCounterSummary
                        ? "Cashier overview: POS billing, customer lookup, and personal sales summaries are enabled. Inventory, purchasing, and store-wide financial data are restricted."
                        : "Sign in with an authorized role to view operational summaries.";

    public async Task LoadInventorySummaryAsync()
    {
        if (!CanViewMedicineCatalogSummary && !CanViewInventoryAlertsSummary)
        {
            return;
        }

        try
        {
            InventoryAlertSummary summary = await _inventoryAlertService.GetDashboardAlertSummaryAsync(expiringWithinDays: 30);
            _inventoryLoaded = true;
            _totalActiveMedicines = summary.TotalActiveMedicines;
            _lowStockCount = summary.LowStockMedicinesCount;
            _outOfStockCount = summary.OutOfStockMedicinesCount;
            _expiringSoonCount = summary.ExpiringSoonBatchesCount;
            _expiredWithStockCount = summary.ExpiredBatchesWithStockCount;

            OnPropertyChanged(nameof(TotalMedicinesDisplay));
            OnPropertyChanged(nameof(TotalMedicinesSubtitle));
            OnPropertyChanged(nameof(LowStockItemsDisplay));
            OnPropertyChanged(nameof(LowStockItemsSubtitle));
            OnPropertyChanged(nameof(ExpiringMedicinesDisplay));
            OnPropertyChanged(nameof(ExpiringMedicinesSubtitle));

            if (CanViewInventoryAlertsSummary)
            {
                IReadOnlyList<BatchExpiryAlertItem> expiryAlerts = await _inventoryAlertService.GetPriorityExpiryAlertsAsync(withinDays: 30, limit: 5);
                IReadOnlyList<StockLevelAlertItem> stockAlerts = await _inventoryAlertService.GetPriorityStockLevelAlertsAsync(limit: 5);

                InventoryAlerts.Clear();

                foreach (BatchExpiryAlertItem b in expiryAlerts)
                {
                    string statusLabel = b.IsExpired ? "Expired" : $"{b.DaysRemaining}d left";
                    string badgeState = b.IsExpired ? "Error" : "Warning";
                    InventoryAlerts.Add(new DashboardInventoryAlertRow(
                        Title: $"{b.BrandName} ({b.BatchNumber})",
                        Detail: $"Exp {b.ExpiryDateDisplay} · {b.AvailableQuantity} unit(s) on hand",
                        StatusLabel: statusLabel,
                        StatusBadgeState: badgeState));
                }

                foreach (StockLevelAlertItem s in stockAlerts)
                {
                    InventoryAlerts.Add(new DashboardInventoryAlertRow(
                        Title: s.MedicineDisplayName,
                        Detail: $"Sellable: {s.SellableQuantity} {s.UnitOfMeasure} (Reorder: {s.ReorderLevel})",
                        StatusLabel: s.StatusLabel,
                        StatusBadgeState: s.StatusBadgeState));
                }

                OnPropertyChanged(nameof(HasInventoryAlerts));
                OnPropertyChanged(nameof(IsInventoryAlertsEmpty));
            }
        }
        catch
        {
            // Keep safe fallback display on transient connectivity errors without crashing the shell.
        }
    }
}
