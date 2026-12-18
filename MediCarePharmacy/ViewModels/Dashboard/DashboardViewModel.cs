using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Navigation;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.ViewModels.Reports;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.ViewModels.Dashboard;

public sealed record DashboardInventoryAlertRow(
    string Title,
    string Detail,
    string StatusLabel,
    string StatusBadgeState);

public sealed record DashboardRecentBatchRow(
    string BatchNumber,
    string MedicineDisplayName,
    string SupplierName,
    string ExpiryDateDisplay,
    string QuantityDisplay,
    string StatusLabel,
    string StatusBadgeState);

/// <summary>
/// Role-scoped Dashboard ViewModel shared across Administrator, Pharmacist, Inventory Manager, and Cashier.
/// Enforces permissions before executing any database queries so restricted financial, purchasing,
/// user, or inventory data is never retrieved for unauthorized roles, and clears all cached state on logout/session change.
/// </summary>
public sealed class DashboardViewModel : BaseViewModel
{
    private readonly IAuthorizationService _authorizationService;
    private readonly IInventoryAlertSummaryService _inventoryAlertService;
    private readonly INavigationService? _navigationService;
    private readonly ISessionService? _sessionService;
    private readonly IUserManagementService? _userManagementService;

    private readonly AsyncRelayCommand _refreshAllCommand;
    private readonly RelayCommand _openMedicinesCommand;
    private readonly RelayCommand _openCategoriesCommand;
    private readonly RelayCommand _openInventoryCommand;
    private readonly RelayCommand _openSuppliersCommand;
    private readonly RelayCommand _openInventoryReportsCommand;
    private readonly RelayCommand _openPurchaseReportsCommand;
    private readonly RelayCommand _openUsersCommand;

    private bool _inventoryLoaded;
    private int _totalActiveMedicines;
    private int _totalSellableUnits;
    private int _totalPhysicalUnits;
    private int _activeBatchCount;
    private int _sellableBatchCount;
    private int _lowStockCount;
    private int _outOfStockCount;
    private int _expiringSoonCount;
    private int _expiredWithStockCount;

    private bool _usersLoaded;
    private int _totalUsersCount;
    private int _activeUsersCount;
    private int _inactiveUsersCount;

    private bool _detached;

    public DashboardViewModel()
        : this(AuthorizationService.Shared)
    {
    }

    public DashboardViewModel(
        IAuthorizationService authorizationService,
        PurchaseDashboardWidgetViewModel? purchaseDashboard = null,
        SalesDashboardWidgetViewModel? salesDashboard = null,
        IInventoryAlertSummaryService? inventoryAlertService = null,
        INavigationService? navigationService = null,
        ISessionService? sessionService = null,
        IUserManagementService? userManagementService = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _navigationService = navigationService;
        _sessionService = sessionService;
        _userManagementService = userManagementService;

        PurchaseDashboard = purchaseDashboard ?? new PurchaseDashboardWidgetViewModel(_authorizationService);
        SalesDashboard = salesDashboard ?? new SalesDashboardWidgetViewModel(_authorizationService);

        if (inventoryAlertService is not null)
        {
            _inventoryAlertService = inventoryAlertService;
        }
        else
        {
            DatabaseConnection db = new();
            _inventoryAlertService = new InventoryReportService(
                new InventoryReportRepository(db),
                new StockMovementRepository(db),
                _authorizationService);
        }

        InventoryAlerts = new ObservableCollection<DashboardInventoryAlertRow>();
        RecentlyReceivedBatches = new ObservableCollection<DashboardRecentBatchRow>();

        SalesDashboard.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SalesDashboardWidgetViewModel.TodaysSalesDisplay)
                or nameof(SalesDashboardWidgetViewModel.TodaysSalesSubtitle))
            {
                OnPropertyChanged(nameof(TodaysSalesDisplay));
                OnPropertyChanged(nameof(TodaysSalesSubtitle));
            }
        };

        PurchaseDashboard.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PurchaseDashboardWidgetViewModel.ActiveSuppliersCount))
            {
                OnPropertyChanged(nameof(ActiveSuppliersDisplay));
            }
        };

        if (_sessionService is not null)
        {
            _sessionService.SessionChanged += OnSessionChanged;
        }

        _refreshAllCommand = new AsyncRelayCommand(InitializeAsync, () => !IsBusy && _authorizationService.IsAuthenticated());
        _openMedicinesCommand = new RelayCommand(
            _ => NavigateIfAuthorized(NavigationKey.Medicines),
            _ => _navigationService is not null && CanManageMedicines);
        _openCategoriesCommand = new RelayCommand(
            _ => OpenCategories(),
            _ => _navigationService is not null && CanManageCategories);
        _openInventoryCommand = new RelayCommand(
            _ => NavigateIfAuthorized(NavigationKey.Inventory),
            _ => _navigationService is not null && CanViewInventoryWorkspace);
        _openSuppliersCommand = new RelayCommand(
            _ => NavigateIfAuthorized(NavigationKey.Suppliers),
            _ => _navigationService is not null && CanManageSuppliers);
        _openInventoryReportsCommand = new RelayCommand(
            _ => OpenReportsSection("Inventory"),
            _ => _navigationService is not null && CanViewInventoryAlertsSummary);
        _openPurchaseReportsCommand = new RelayCommand(
            _ => OpenReportsSection("Purchasing"),
            _ => _navigationService is not null && CanViewPurchaseReports);
        _openUsersCommand = new RelayCommand(
            _ => NavigateIfAuthorized(NavigationKey.Users),
            _ => _navigationService is not null && CanViewUserSummary);

        PageTitle = "Dashboard";
        PageSubtitle = "Role-scoped operational overview and pharmacy indicators";
    }

    public PurchaseDashboardWidgetViewModel PurchaseDashboard { get; }

    public SalesDashboardWidgetViewModel SalesDashboard { get; }

    public ObservableCollection<DashboardInventoryAlertRow> InventoryAlerts { get; }

    public ObservableCollection<DashboardRecentBatchRow> RecentlyReceivedBatches { get; }

    public bool HasInventoryAlerts => InventoryAlerts.Count > 0;

    public bool IsInventoryAlertsEmpty => !HasInventoryAlerts;

    public bool HasRecentBatches => RecentlyReceivedBatches.Count > 0;

    public bool IsRecentBatchesEmpty => !HasRecentBatches;

    // Permission-driven role visibility flags
    public bool CanViewFinancialSummary =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewFinancialReports);

    public bool CanViewUserSummary =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManageUsers);

    public bool CanManageMedicines =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManageMedicines);

    public bool CanManageCategories =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManageCategories);

    public bool CanViewInventoryWorkspace =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewInventory);

    public bool CanManageSuppliers =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManageSuppliers);

    public bool CanViewPurchaseReports =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewPurchaseReports);

    public bool CanViewMedicineCatalogSummary =>
        _authorizationService.IsAuthenticated()
        && (_authorizationService.HasPermission(Permission.ViewInventoryReports)
            || _authorizationService.HasPermission(Permission.ManageMedicines));

    public bool CanViewInventoryAlertsSummary =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewInventoryReports);

    public bool CanViewRecentlyReceivedBatches =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ViewInventory)
        && _authorizationService.HasPermission(Permission.ReceiveStock);

    public bool CanViewPurchasingDashboard => PurchaseDashboard.HasAnyPurchasingAccess;

    public bool CanViewSalesDashboard => SalesDashboard.HasAnySalesAccess;

    public bool CanViewSalesCounterSummary =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ProcessSales)
        && !CanViewFinancialSummary;

    // Role-specific dashboard layout modes (derived strictly from permissions, never hardcoded role IDs)
    public bool IsAdminDashboard => CanViewFinancialSummary;

    public bool IsPharmacistDashboard =>
        !CanViewFinancialSummary
        && CanManageMedicines
        && CanViewInventoryAlertsSummary
        && !CanViewPurchasingDashboard;

    public bool IsInventoryManagerDashboard =>
        !CanViewFinancialSummary
        && CanViewInventoryAlertsSummary
        && CanViewPurchasingDashboard
        && !CanViewSalesDashboard;

    public bool IsCashierDashboard =>
        !CanViewFinancialSummary
        && CanViewSalesCounterSummary
        && !CanViewInventoryAlertsSummary
        && !CanViewPurchasingDashboard;

    public bool ShowRightInventoryAlertsColumn => CanViewInventoryAlertsSummary;

    // Quick Action Commands
    public ICommand RefreshAllCommand => _refreshAllCommand;
    public ICommand OpenMedicinesCommand => _openMedicinesCommand;
    public ICommand OpenCategoriesCommand => _openCategoriesCommand;
    public ICommand OpenInventoryCommand => _openInventoryCommand;
    public ICommand OpenSuppliersCommand => _openSuppliersCommand;
    public ICommand OpenInventoryReportsCommand => _openInventoryReportsCommand;
    public ICommand OpenPurchaseReportsCommand => _openPurchaseReportsCommand;
    public ICommand OpenUsersCommand => _openUsersCommand;

    // Administrator KPIs
    public string TodaysSalesDisplay =>
        CanViewFinancialSummary ? SalesDashboard.TodaysSalesDisplay : "Restricted";

    public string TodaysSalesSubtitle =>
        CanViewFinancialSummary ? SalesDashboard.TodaysSalesSubtitle : "Restricted";

    public string TotalUsersDisplay =>
        !CanViewUserSummary ? "Restricted" : (_usersLoaded ? _totalUsersCount.ToString("N0") : "—");

    public string TotalUsersSubtitle =>
        !CanViewUserSummary
            ? "Restricted"
            : (_usersLoaded ? $"{_activeUsersCount} active · {_inactiveUsersCount} inactive" : "System staff accounts");

    // Shared Inventory / Pharmacist / Inventory Manager KPIs
    public string TotalMedicinesDisplay =>
        !CanViewMedicineCatalogSummary ? "Restricted" : (_inventoryLoaded ? _totalActiveMedicines.ToString("N0") : "—");

    public string TotalMedicinesSubtitle =>
        !CanViewMedicineCatalogSummary ? "Restricted" : "Active catalog medicines";

    public string SellableStockDisplay =>
        !CanViewInventoryAlertsSummary ? "Restricted" : (_inventoryLoaded ? _totalSellableUnits.ToString("N0") : "—");

    public string SellableStockSubtitle =>
        !CanViewInventoryAlertsSummary
            ? "Restricted"
            : (_inventoryLoaded ? $"{_totalPhysicalUnits:N0} total physical units" : "Unexpired available units");

    public string ActiveBatchesDisplay =>
        !CanViewInventoryAlertsSummary ? "Restricted" : (_inventoryLoaded ? _activeBatchCount.ToString("N0") : "—");

    public string ActiveBatchesSubtitle =>
        !CanViewInventoryAlertsSummary
            ? "Restricted"
            : (_inventoryLoaded ? $"{_sellableBatchCount:N0} sellable FEFO batches" : "Active medicine batches");

    public string ExpiredBatchesDisplay =>
        !CanViewInventoryAlertsSummary ? "Restricted" : (_inventoryLoaded ? _expiredWithStockCount.ToString("N0") : "—");

    public string NearExpiryBatchesDisplay =>
        !CanViewInventoryAlertsSummary ? "Restricted" : (_inventoryLoaded ? _expiringSoonCount.ToString("N0") : "—");

    public string LowStockOnlyDisplay =>
        !CanViewInventoryAlertsSummary ? "Restricted" : (_inventoryLoaded ? _lowStockCount.ToString("N0") : "—");

    public string OutOfStockDisplay =>
        !CanViewInventoryAlertsSummary ? "Restricted" : (_inventoryLoaded ? _outOfStockCount.ToString("N0") : "—");

    public string LowStockItemsDisplay =>
        !CanViewInventoryAlertsSummary ? "Restricted" : (_inventoryLoaded ? (_lowStockCount + _outOfStockCount).ToString("N0") : "—");

    public string LowStockItemsSubtitle =>
        !CanViewInventoryAlertsSummary
            ? "Restricted"
            : (_inventoryLoaded
                ? $"{_lowStockCount} low stock · {_outOfStockCount} out of stock"
                : "Below reorder level (sellable stock)");

    public string ExpiringMedicinesDisplay =>
        !CanViewInventoryAlertsSummary ? "Restricted" : (_inventoryLoaded ? (_expiringSoonCount + _expiredWithStockCount).ToString("N0") : "—");

    public string ExpiringMedicinesSubtitle =>
        !CanViewInventoryAlertsSummary
            ? "Restricted"
            : (_inventoryLoaded
                ? $"{_expiringSoonCount} expiring (30d) · {_expiredWithStockCount} expired"
                : "Batches expiring within 30 days or expired");

    public string ActiveSuppliersDisplay =>
        !CanViewPurchasingDashboard ? "Restricted" : PurchaseDashboard.ActiveSuppliersCount.ToString("N0");

    public string DashboardScopeMessage =>
        IsAdminDashboard
            ? "Administrator overview: live business-wide LKR sales revenue, gross profit, user accounts, inventory alerts, and supplier purchasing summaries."
            : IsInventoryManagerDashboard
                ? "Inventory Manager overview: live available stock, active & recently received batches, low-stock/expiry alerts, active suppliers, and purchasing summaries. Sales revenue and gross profit are restricted."
                : IsPharmacistDashboard
                    ? "Pharmacist overview: active medicines, sellable stock, expiry & low-stock monitoring, medicine quick actions, and personal counter summaries. Stock adjustments, purchasing, and store-wide financials are restricted."
                    : IsCashierDashboard
                        ? "Cashier overview: your personal sales today, completed invoices, payment summaries, POS checkout, and customer lookup. Inventory, purchasing, other cashiers' sales, and store-wide financials are restricted."
                        : "Sign in with an authorized role to view operational summaries.";

    public async Task InitializeAsync()
    {
        if (!_authorizationService.IsAuthenticated())
        {
            ClearSensitiveData();
            return;
        }

        IsBusy = true;
        _refreshAllCommand.RaiseCanExecuteChanged();

        try
        {
            List<Task> tasks = new();

            if (CanViewPurchasingDashboard)
            {
                tasks.Add(PurchaseDashboard.LoadAsync());
            }
            else
            {
                PurchaseDashboard.ClearSensitiveData();
            }

            if (CanViewSalesDashboard)
            {
                tasks.Add(SalesDashboard.LoadAsync());
            }
            else
            {
                SalesDashboard.ClearSensitiveData();
            }

            if (CanViewInventoryAlertsSummary)
            {
                tasks.Add(LoadInventorySummaryAsync());
            }
            else
            {
                ClearInventoryMetrics();
            }

            if (CanViewUserSummary)
            {
                tasks.Add(LoadUserSummaryAsync());
            }
            else
            {
                ClearUserMetrics();
            }

            if (tasks.Count > 0)
            {
                await Task.WhenAll(tasks);
            }
        }
        finally
        {
            IsBusy = false;
            _refreshAllCommand.RaiseCanExecuteChanged();
        }
    }

    public async Task LoadInventorySummaryAsync()
    {
        if (!CanViewInventoryAlertsSummary)
        {
            ClearInventoryMetrics();
            return;
        }

        try
        {
            DashboardInventorySnapshot snapshot = await _inventoryAlertService
                .GetDashboardInventorySnapshotAsync(expiringWithinDays: 30);

            _inventoryLoaded = true;
            _totalActiveMedicines = snapshot.TotalActiveMedicines;
            _totalPhysicalUnits = snapshot.TotalPhysicalUnits;
            _totalSellableUnits = snapshot.TotalSellableUnits;
            _activeBatchCount = snapshot.ActiveBatchCount;
            _sellableBatchCount = snapshot.SellableBatchCount;
            _lowStockCount = snapshot.LowStockMedicinesCount;
            _outOfStockCount = snapshot.OutOfStockMedicinesCount;
            _expiringSoonCount = snapshot.ExpiringSoonBatchesCount;
            _expiredWithStockCount = snapshot.ExpiredBatchesWithStockCount;

            NotifyInventoryMetricsChanged();

            IReadOnlyList<BatchExpiryAlertItem> expiryAlerts = await _inventoryAlertService
                .GetPriorityExpiryAlertsAsync(withinDays: 30, limit: 5);
            IReadOnlyList<StockLevelAlertItem> stockAlerts = await _inventoryAlertService
                .GetPriorityStockLevelAlertsAsync(limit: 5);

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

            if (CanViewRecentlyReceivedBatches)
            {
                IReadOnlyList<DashboardRecentBatchItem> recentBatches = await _inventoryAlertService
                    .GetRecentlyReceivedBatchesAsync(limit: 5);

                RecentlyReceivedBatches.Clear();
                foreach (DashboardRecentBatchItem batch in recentBatches)
                {
                    RecentlyReceivedBatches.Add(new DashboardRecentBatchRow(
                        BatchNumber: batch.BatchNumber,
                        MedicineDisplayName: batch.MedicineDisplayName,
                        SupplierName: batch.SupplierName,
                        ExpiryDateDisplay: batch.ExpiryDateDisplay,
                        QuantityDisplay: batch.QuantityDisplay,
                        StatusLabel: batch.StatusLabel,
                        StatusBadgeState: batch.StatusBadgeState));
                }

                OnPropertyChanged(nameof(HasRecentBatches));
                OnPropertyChanged(nameof(IsRecentBatchesEmpty));
            }
            else
            {
                RecentlyReceivedBatches.Clear();
                OnPropertyChanged(nameof(HasRecentBatches));
                OnPropertyChanged(nameof(IsRecentBatchesEmpty));
            }
        }
        catch
        {
            // Keep safe fallback display on transient connectivity errors without crashing the shell.
        }
    }

    public async Task LoadUserSummaryAsync()
    {
        if (!CanViewUserSummary || _userManagementService is null)
        {
            ClearUserMetrics();
            return;
        }

        try
        {
            UserListResult result = await _userManagementService.LoadUsersAsync();
            if (!result.IsSuccess)
            {
                ClearUserMetrics();
                return;
            }

            _usersLoaded = true;
            _totalUsersCount = result.Summary.TotalUsers;
            _activeUsersCount = result.Summary.ActiveUsers;
            _inactiveUsersCount = result.Summary.InactiveUsers;
            NotifyUserMetricsChanged();
        }
        catch
        {
            // Keep safe fallback display on transient errors without leaking exception internals.
        }
    }

    public void ClearSensitiveData()
    {
        ClearInventoryMetrics();
        ClearUserMetrics();
        SalesDashboard.ClearSensitiveData();
        PurchaseDashboard.ClearSensitiveData();
        NotifyRoleVisibilityChanged();
    }

    public void Detach()
    {
        if (_detached)
        {
            return;
        }

        _detached = true;
        if (_sessionService is not null)
        {
            _sessionService.SessionChanged -= OnSessionChanged;
        }

        ClearSensitiveData();
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        System.Windows.Threading.Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(ClearSensitiveData);
            return;
        }

        ClearSensitiveData();
    }

    private void ClearInventoryMetrics()
    {
        _inventoryLoaded = false;
        _totalActiveMedicines = 0;
        _totalPhysicalUnits = 0;
        _totalSellableUnits = 0;
        _activeBatchCount = 0;
        _sellableBatchCount = 0;
        _lowStockCount = 0;
        _outOfStockCount = 0;
        _expiringSoonCount = 0;
        _expiredWithStockCount = 0;

        InventoryAlerts.Clear();
        RecentlyReceivedBatches.Clear();
        NotifyInventoryMetricsChanged();
        OnPropertyChanged(nameof(HasInventoryAlerts));
        OnPropertyChanged(nameof(IsInventoryAlertsEmpty));
        OnPropertyChanged(nameof(HasRecentBatches));
        OnPropertyChanged(nameof(IsRecentBatchesEmpty));
    }

    private void ClearUserMetrics()
    {
        _usersLoaded = false;
        _totalUsersCount = 0;
        _activeUsersCount = 0;
        _inactiveUsersCount = 0;
        NotifyUserMetricsChanged();
    }

    private void NotifyInventoryMetricsChanged()
    {
        OnPropertyChanged(nameof(TotalMedicinesDisplay));
        OnPropertyChanged(nameof(TotalMedicinesSubtitle));
        OnPropertyChanged(nameof(SellableStockDisplay));
        OnPropertyChanged(nameof(SellableStockSubtitle));
        OnPropertyChanged(nameof(ActiveBatchesDisplay));
        OnPropertyChanged(nameof(ActiveBatchesSubtitle));
        OnPropertyChanged(nameof(ExpiredBatchesDisplay));
        OnPropertyChanged(nameof(NearExpiryBatchesDisplay));
        OnPropertyChanged(nameof(LowStockOnlyDisplay));
        OnPropertyChanged(nameof(OutOfStockDisplay));
        OnPropertyChanged(nameof(LowStockItemsDisplay));
        OnPropertyChanged(nameof(LowStockItemsSubtitle));
        OnPropertyChanged(nameof(ExpiringMedicinesDisplay));
        OnPropertyChanged(nameof(ExpiringMedicinesSubtitle));
    }

    private void NotifyUserMetricsChanged()
    {
        OnPropertyChanged(nameof(TotalUsersDisplay));
        OnPropertyChanged(nameof(TotalUsersSubtitle));
    }

    private void NotifyRoleVisibilityChanged()
    {
        OnPropertyChanged(nameof(CanViewFinancialSummary));
        OnPropertyChanged(nameof(CanViewUserSummary));
        OnPropertyChanged(nameof(CanManageMedicines));
        OnPropertyChanged(nameof(CanManageCategories));
        OnPropertyChanged(nameof(CanViewInventoryWorkspace));
        OnPropertyChanged(nameof(CanManageSuppliers));
        OnPropertyChanged(nameof(CanViewPurchaseReports));
        OnPropertyChanged(nameof(CanViewMedicineCatalogSummary));
        OnPropertyChanged(nameof(CanViewInventoryAlertsSummary));
        OnPropertyChanged(nameof(CanViewRecentlyReceivedBatches));
        OnPropertyChanged(nameof(CanViewPurchasingDashboard));
        OnPropertyChanged(nameof(CanViewSalesDashboard));
        OnPropertyChanged(nameof(CanViewSalesCounterSummary));
        OnPropertyChanged(nameof(IsAdminDashboard));
        OnPropertyChanged(nameof(IsPharmacistDashboard));
        OnPropertyChanged(nameof(IsInventoryManagerDashboard));
        OnPropertyChanged(nameof(IsCashierDashboard));
        OnPropertyChanged(nameof(ShowRightInventoryAlertsColumn));
        OnPropertyChanged(nameof(TodaysSalesDisplay));
        OnPropertyChanged(nameof(TodaysSalesSubtitle));
        OnPropertyChanged(nameof(ActiveSuppliersDisplay));
        OnPropertyChanged(nameof(DashboardScopeMessage));

        _refreshAllCommand.RaiseCanExecuteChanged();
        _openMedicinesCommand.RaiseCanExecuteChanged();
        _openCategoriesCommand.RaiseCanExecuteChanged();
        _openInventoryCommand.RaiseCanExecuteChanged();
        _openSuppliersCommand.RaiseCanExecuteChanged();
        _openInventoryReportsCommand.RaiseCanExecuteChanged();
        _openPurchaseReportsCommand.RaiseCanExecuteChanged();
        _openUsersCommand.RaiseCanExecuteChanged();
    }

    private void NavigateIfAuthorized(NavigationKey key)
    {
        if (_navigationService is null || !_authorizationService.CanAccessNavigation(key))
        {
            return;
        }

        _navigationService.NavigateTo(key);
    }

    private void OpenCategories()
    {
        if (_navigationService is null || !CanManageCategories || !_authorizationService.CanAccessNavigation(NavigationKey.Medicines))
        {
            return;
        }

        _navigationService.NavigateTo(NavigationKey.Medicines);
        if (_navigationService.CurrentViewModel is MedicinesViewModel medicinesVm)
        {
            medicinesVm.SelectSectionCommand.Execute("Categories");
        }
    }

    private void OpenReportsSection(string sectionKey)
    {
        if (_navigationService is null || !_authorizationService.CanAccessNavigation(NavigationKey.Reports))
        {
            return;
        }

        _navigationService.NavigateTo(NavigationKey.Reports);
        if (_navigationService.CurrentViewModel is ReportsViewModel reportsVm
            && reportsVm.SelectReportSectionCommand.CanExecute(sectionKey))
        {
            reportsVm.SelectReportSectionCommand.Execute(sectionKey);
        }
    }
}
