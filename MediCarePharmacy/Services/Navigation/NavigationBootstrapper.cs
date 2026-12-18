using MediCarePharmacy.Data;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Auth;
using MediCarePharmacy.Services.Purchasing.Contracts;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;
using MediCarePharmacy.ViewModels;
using MediCarePharmacy.ViewModels.Admin;
using MediCarePharmacy.ViewModels.Dashboard;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.ViewModels.Reports;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Services.Navigation;

/// <summary>
/// Central module registration hub for MVVM navigation.
/// Each team member can update only their module's registration line(s) here without modifying unrelated modules.
/// </summary>
public static class NavigationBootstrapper
{
    public static INavigationService CreateConfiguredNavigationService()
        => CreateConfiguredNavigationService(AuthorizationService.Shared);

    public static INavigationService CreateConfiguredNavigationService(IAuthorizationService authorizationService)
    {
        NavigationService navigationService = new(authorizationService ?? throw new ArgumentNullException(nameof(authorizationService)));
        RegisterModules(navigationService, authorizationService);
        return navigationService;
    }

    public static void RegisterModules(INavigationService navigationService)
        => RegisterModules(navigationService, AuthorizationService.Shared);

    public static void RegisterModules(INavigationService navigationService, IAuthorizationService authorizationService)
    {
        ArgumentNullException.ThrowIfNull(navigationService);
        ArgumentNullException.ThrowIfNull(authorizationService);

        DatabaseConnection databaseConnection = new();
        IUserManagementService userManagementService = new UserManagementService(databaseConnection, authorizationService);
        IUserProfileService userProfileService = new UserProfileService(databaseConnection, SessionService.Shared, authorizationService);
        IDialogService dialogService = new DialogService();
        IUserDialogService userDialogService = new UserDialogService(userManagementService, userProfileService);

        IPurchaseReportRepository purchaseReportRepository = new PurchaseReportRepository(databaseConnection);
        IPurchaseReportService purchaseReportService = new PurchaseReportService(
            purchaseReportRepository,
            authorizationService);
        IPurchaseSummaryService purchaseSummaryService = new PurchaseSummaryService(
            purchaseReportRepository,
            authorizationService);
        ICsvExportService csvExportService = new CsvExportService();
        IReportExportDialogService reportExportDialogService = new ReportExportDialogService();

        // Member 3 shared purchasing services (also consumed by Dashboard quick actions & Suppliers View Details)
        ISupplierRepository supplierRepository = new SupplierRepository(databaseConnection);
        ISupplierService supplierService = new SupplierService(
            supplierRepository,
            authorizationService,
            PendingOperationTracker.Shared);
        ISupplierLookupService supplierLookupService = new SupplierLookupService(
            supplierRepository,
            authorizationService);
        ISupplierDialogService supplierDialogService = new SupplierDialogService(dialogService);
        PurchasingSessionAuthorizationAdapter purchasingInventoryAuth = new(
            authorizationService,
            SessionService.Shared);
        IMedicineLookupService medicineLookupService = new MedicineService(
            new MedicineRepository(databaseConnection),
            new MedicineCategoryRepository(databaseConnection),
            purchasingInventoryAuth);
        IPurchaseRepository purchaseRepository = new PurchaseRepository(databaseConnection);
        IInventoryStockService purchasingInventoryStockService = new InventoryStockService(
            databaseConnection,
            new MedicineBatchRepository(databaseConnection),
            new StockMovementRepository(databaseConnection),
            purchasingInventoryAuth);
        IPurchaseService purchaseService = new PurchaseService(
            databaseConnection,
            purchaseRepository,
            purchasingInventoryStockService,
            authorizationService,
            SessionService.Shared,
            PendingOperationTracker.Shared);
        IPurchaseDialogService purchaseDialogService = new PurchaseDialogService();

        // Member 2 shared inventory alert summary service for Dashboard (enforces live RBAC before querying)
        IInventoryAlertSummaryService inventoryAlertSummaryService = new InventoryReportService(
            new InventoryReportRepository(databaseConnection),
            new StockMovementRepository(databaseConnection),
            authorizationService);

        // Member 4 shared customer, reporting & dashboard services
        ICustomerRepository customerRepository = new CustomerRepository(databaseConnection);
        ICustomerService customerService = new CustomerService(
            customerRepository,
            authorizationService,
            PendingOperationTracker.Shared);
        ICustomerLookupService customerLookupService = new CustomerLookupService(
            customerRepository,
            authorizationService);
        ICustomerDialogService customerDialogService = new CustomerDialogService(dialogService);
        ISalesReportRepository salesReportRepository = new SalesReportRepository(databaseConnection);
        ISalesReportService salesReportService = new SalesReportService(
            salesReportRepository,
            authorizationService,
            SessionService.Shared);
        ISalesDashboardService salesDashboardService = new SalesDashboardService(
            salesReportRepository,
            authorizationService,
            SessionService.Shared);

        // Shared Shell — Dashboard & Cross-Module Reports
        RegisterProtected(
            navigationService,
            authorizationService,
            NavigationKey.Dashboard,
            () => new DashboardViewModel(
                authorizationService,
                new PurchaseDashboardWidgetViewModel(
                    authorizationService: authorizationService,
                    summaryService: purchaseSummaryService,
                    navigationService: navigationService,
                    supplierService: supplierService,
                    supplierDialogService: supplierDialogService,
                    purchaseService: purchaseService,
                    purchaseDialogService: purchaseDialogService,
                    dialogService: dialogService,
                    settingsService: SettingsService.Shared),
                new SalesDashboardWidgetViewModel(
                    authorizationService: authorizationService,
                    dashboardService: salesDashboardService,
                    navigationService: navigationService,
                    settingsService: SettingsService.Shared,
                    customerService: customerService,
                    customerDialogService: customerDialogService),
                inventoryAlertSummaryService,
                navigationService,
                SessionService.Shared,
                userManagementService));
        RegisterProtected(
            navigationService,
            authorizationService,
            NavigationKey.Reports,
            () => new ReportsViewModel(
                InventoryViewModel.CreateDefaultReportsViewModel(authorizationService),
                new PurchaseReportsViewModel(
                    purchaseReportService,
                    authorizationService,
                    csvExportService,
                    reportExportDialogService,
                    SettingsService.Shared),
                new FinancialReportsViewModel(
                    salesReportService,
                    authorizationService,
                    SessionService.Shared,
                    csvExportService,
                    reportExportDialogService,
                    SettingsService.Shared),
                authorizationService));

        // Member 1 — Authentication, User Management, Administration & Settings
        RegisterProtected(
            navigationService,
            authorizationService,
            NavigationKey.Users,
            () => new UsersViewModel(userManagementService, authorizationService, dialogService, userDialogService));
        RegisterProtected(
            navigationService,
            authorizationService,
            NavigationKey.Settings,
            () => new SettingsViewModel(
                SettingsService.Shared,
                SessionService.Shared,
                authorizationService,
                userDialogService,
                dialogService,
                databaseConnection));
        RegisterProtected(
            navigationService,
            authorizationService,
            NavigationKey.Profile,
            () => new UserProfileViewModel(userProfileService, authorizationService, userDialogService, dialogService));

        // Member 2 — Medicines, Categories, Inventory, Batches, Expiry & Alerts (wired to live RBAC adapter)
        RegisterProtected(navigationService, authorizationService, NavigationKey.Medicines, () => new MedicinesViewModel(purchasingInventoryAuth));
        RegisterProtected(navigationService, authorizationService, NavigationKey.Inventory, () => new InventoryViewModel(purchasingInventoryAuth, authorizationService));

        // Member 3 — Suppliers, Purchases, Stock Receiving & Purchase Reports
        RegisterProtected(
            navigationService,
            authorizationService,
            NavigationKey.Suppliers,
            () => new SuppliersViewModel(
                supplierService,
                authorizationService,
                dialogService,
                supplierDialogService,
                SettingsService.Shared,
                purchaseService: purchaseService,
                purchaseDialogService: purchaseDialogService));
        RegisterProtected(
            navigationService,
            authorizationService,
            NavigationKey.Purchases,
            () => new PurchasesViewModel(
                supplierLookupService,
                medicineLookupService,
                authorizationService,
                dialogService,
                SettingsService.Shared,
                purchaseService: purchaseService,
                purchaseDialogService: purchaseDialogService,
                pendingOperationTracker: PendingOperationTracker.Shared));

        // Member 4 — Sales/POS, Billing, Customers, Payments & Financial Reports
        IPosDialogService posDialogService = new PosDialogService();
        IMedicineCategoryRepository posCategoryRepository = new MedicineCategoryRepository(databaseConnection);
        ISalesCalculationService salesCalculationService = new SalesCalculationService();
        ISaleRepository saleRepository = new SaleRepository(databaseConnection);
        ISaleService saleService = new SaleService(
            databaseConnection,
            saleRepository,
            customerRepository,
            medicineLookupService,
            purchasingInventoryStockService,
            authorizationService,
            SessionService.Shared,
            PendingOperationTracker.Shared,
            SettingsService.Shared,
            salesCalculationService);

        RegisterProtected(
            navigationService,
            authorizationService,
            NavigationKey.SalesPos,
            () => new SalesPosViewModel(
                medicineLookupService: medicineLookupService,
                inventoryStockService: purchasingInventoryStockService,
                categoryRepository: posCategoryRepository,
                customerLookupService: customerLookupService,
                authorizationService: authorizationService,
                sessionService: SessionService.Shared,
                dialogService: dialogService,
                posDialogService: posDialogService,
                calculationService: salesCalculationService,
                settingsService: SettingsService.Shared,
                saleService: saleService));
        RegisterProtected(
            navigationService,
            authorizationService,
            NavigationKey.Customers,
            () => new CustomersViewModel(
                customerService,
                authorizationService,
                dialogService,
                customerDialogService,
                SettingsService.Shared));
    }

    /// <summary>
    /// Wraps every ViewModel factory with a fail-closed authorization check so restricted views
    /// cannot be instantiated even if a destination factory is invoked outside normal sidebar navigation.
    /// </summary>
    private static void RegisterProtected(
        INavigationService navigationService,
        IAuthorizationService authorizationService,
        NavigationKey key,
        Func<BaseViewModel> viewModelFactory)
    {
        navigationService.Register(key, () =>
        {
            if (!authorizationService.CanAccessNavigation(key))
            {
                throw new AuthorizationDeniedException(AuthorizationDeniedException.DefaultMessage);
            }

            return viewModelFactory();
        });
    }
}
