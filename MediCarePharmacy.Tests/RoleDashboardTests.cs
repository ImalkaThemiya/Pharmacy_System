using System.IO;
using System.Security.Cryptography;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Admin;
using MediCarePharmacy.Repositories.Auth;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Navigation;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Auth;
using MediCarePharmacy.Services.Purchasing.Contracts;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;
using MediCarePharmacy.ViewModels.Dashboard;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.ViewModels.Reports;
using MediCarePharmacy.ViewModels.Sales;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Automated unit and isolated MySQL integration tests for all four role-specific dashboards
/// (Administrator, Pharmacist, Inventory Manager, Cashier): verifies permission-enforced queries,
/// zero financial leakage, role-specific quick actions, empty states, refresh, and session cleanup.
/// </summary>
internal static class RoleDashboardTests
{
    private const string IsolatedDatabaseName = "medicare_pharmacy_test";

    public static async Task RunUnitTestsAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("DASH-01: All 4 role dashboards enforce zero-query isolation & exact role layout modes", async () =>
        {
            // 1. ADMINISTRATOR — loads financial sales, users, inventory snapshot/alerts, and purchasing
            {
                (AuthorizationService auth, SessionService session) = CreateInMemoryAuth(1, 1, SystemRoleNames.Administrator, "dash_admin");
                SpyInventoryAlertService invSpy = new();
                SpySalesDashboardService salesSpy = new();
                SpyPurchaseSummaryService purchSpy = new();
                SpyUserManagementService userSpy = new();

                DashboardViewModel vm = new(
                    auth,
                    new PurchaseDashboardWidgetViewModel(auth, purchSpy),
                    new SalesDashboardWidgetViewModel(auth, salesSpy),
                    invSpy,
                    sessionService: session,
                    userManagementService: userSpy);

                await vm.InitializeAsync();

                TestAssert.True(vm.IsAdminDashboard && !vm.IsPharmacistDashboard && !vm.IsInventoryManagerDashboard && !vm.IsCashierDashboard,
                    "Administrator activates IsAdminDashboard mode only.");
                TestAssert.Equal(1, salesSpy.AdminCalls, "Admin queries store-wide financial dashboard.");
                TestAssert.Equal(0, salesSpy.OwnShiftCalls, "Admin uses store-wide dashboard, not own-shift fallback.");
                TestAssert.Equal(1, userSpy.LoadCalls, "Admin queries total user count.");
                TestAssert.Equal(1, invSpy.SnapshotCalls, "Admin queries inventory snapshot.");
                TestAssert.Equal(1, purchSpy.Calls, "Admin queries purchasing summary.");
                TestAssert.Equal("5", vm.TotalUsersDisplay, "Admin displays total users.");
                TestAssert.Equal("LKR 12,500.00", vm.TodaysSalesDisplay, "Admin displays today's sales revenue.");
                TestAssert.Equal("LKR 45,000.00", vm.SalesDashboard.MonthRevenueDisplay, "Admin displays monthly sales revenue.");
                TestAssert.Equal("LKR 9,200.00", vm.SalesDashboard.MonthGrossProfitDisplay, "Admin displays monthly gross profit.");

                // Logout / session change must immediately wipe all sensitive cached data
                session.ClearSession(SessionEndReason.UserLogout);
                TestAssert.Equal("Restricted", vm.TodaysSalesDisplay, "Logout wipes Today's Sales.");
                TestAssert.Equal("Restricted", vm.TotalUsersDisplay, "Logout wipes Total Users.");
                TestAssert.Equal(0, vm.InventoryAlerts.Count, "Logout clears InventoryAlerts.");
                TestAssert.Equal(0, vm.SalesDashboard.RecentSales.Count, "Logout clears RecentSales.");
                TestAssert.Equal(0, vm.PurchaseDashboard.RecentReceivedPurchases.Count, "Logout clears RecentReceivedPurchases.");
                vm.Detach();
            }

            // 2. PHARMACIST — active medicines, sellable stock, expired/near-expiry/low/out-of-stock + medicine quick actions; ZERO financial/purchasing/user/batch-intake queries
            {
                (AuthorizationService auth, SessionService session) = CreateInMemoryAuth(2, 2, SystemRoleNames.Pharmacist, "dash_pharm");
                SpyInventoryAlertService invSpy = new();
                SpySalesDashboardService salesSpy = new();
                SpyPurchaseSummaryService purchSpy = new();
                SpyUserManagementService userSpy = new();
                INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(auth);

                DashboardViewModel vm = new(
                    auth,
                    new PurchaseDashboardWidgetViewModel(auth, purchSpy, nav),
                    new SalesDashboardWidgetViewModel(auth, salesSpy, nav),
                    invSpy,
                    nav,
                    session,
                    userSpy);

                await vm.InitializeAsync();

                TestAssert.True(vm.IsPharmacistDashboard && !vm.IsAdminDashboard && !vm.IsInventoryManagerDashboard && !vm.IsCashierDashboard,
                    "Pharmacist activates IsPharmacistDashboard mode only.");
                TestAssert.Equal(0, salesSpy.AdminCalls, "Pharmacist must NEVER query store-wide financial sales.");
                TestAssert.Equal(1, salesSpy.OwnShiftCalls, "Pharmacist may query own-shift counter summary.");
                TestAssert.Equal(0, purchSpy.Calls, "Pharmacist must NEVER query purchasing expenditure.");
                TestAssert.Equal(0, userSpy.LoadCalls, "Pharmacist must NEVER query user directory.");
                TestAssert.Equal(0, invSpy.RecentBatchCalls, "Pharmacist does not query receive-stock batch feed.");
                TestAssert.Equal(1, invSpy.SnapshotCalls, "Pharmacist queries operational inventory snapshot.");
                TestAssert.Equal("Restricted", vm.TodaysSalesDisplay, "Store-wide sales display remains Restricted.");
                TestAssert.Equal("42", vm.TotalMedicinesDisplay, "Pharmacist sees active medicines.");
                TestAssert.Equal("1,250", vm.SellableStockDisplay, "Pharmacist sees sellable stock.");
                TestAssert.Equal("2", vm.ExpiredBatchesDisplay, "Pharmacist sees expired batches.");
                TestAssert.Equal("4", vm.NearExpiryBatchesDisplay, "Pharmacist sees near-expiry batches.");
                TestAssert.Equal("3", vm.LowStockOnlyDisplay, "Pharmacist sees low-stock medicines.");
                TestAssert.Equal("1", vm.OutOfStockDisplay, "Pharmacist sees out-of-stock medicines.");

                // Medicine & inventory quick actions work; restricted quick actions disabled
                TestAssert.True(vm.OpenMedicinesCommand.CanExecute(null) && vm.OpenCategoriesCommand.CanExecute(null)
                    && vm.OpenInventoryCommand.CanExecute(null) && vm.OpenInventoryReportsCommand.CanExecute(null),
                    "Pharmacist medicine & inventory quick actions enabled.");
                TestAssert.True(!vm.OpenSuppliersCommand.CanExecute(null) && !vm.OpenPurchaseReportsCommand.CanExecute(null) && !vm.OpenUsersCommand.CanExecute(null),
                    "Pharmacist restricted quick actions disabled.");

                vm.OpenCategoriesCommand.Execute(null);
                TestAssert.Equal(NavigationKey.Medicines, nav.CurrentKey, "Manage Categories navigates to Medicines.");
                TestAssert.True(nav.CurrentViewModel is MedicinesViewModel mvm && mvm.ActiveSectionKey == "Categories",
                    "Manage Categories opens Categories tab.");
                vm.Detach();
            }

            // 3. INVENTORY MANAGER — available stock, active batches, low-stock, expiring, active suppliers, recent purchases, recently received batches; ZERO sales/financial/user queries
            {
                (AuthorizationService auth, SessionService session) = CreateInMemoryAuth(4, 4, SystemRoleNames.InventoryManager, "dash_invmgr");
                SpyInventoryAlertService invSpy = new();
                SpySalesDashboardService salesSpy = new();
                SpyPurchaseSummaryService purchSpy = new();
                SpyUserManagementService userSpy = new();
                INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(auth);

                DashboardViewModel vm = new(
                    auth,
                    new PurchaseDashboardWidgetViewModel(auth, purchSpy, nav),
                    new SalesDashboardWidgetViewModel(auth, salesSpy, nav),
                    invSpy,
                    nav,
                    session,
                    userSpy);

                await vm.InitializeAsync();

                TestAssert.True(vm.IsInventoryManagerDashboard && !vm.IsAdminDashboard && !vm.IsPharmacistDashboard && !vm.IsCashierDashboard,
                    "Inventory Manager activates IsInventoryManagerDashboard mode only.");
                TestAssert.Equal(0, salesSpy.AdminCalls, "Inventory Manager must NEVER query store-wide sales.");
                TestAssert.Equal(0, salesSpy.OwnShiftCalls, "Inventory Manager must NEVER query cashier shift sales.");
                TestAssert.Equal(0, userSpy.LoadCalls, "Inventory Manager must NEVER query user directory.");
                TestAssert.Equal(1, invSpy.SnapshotCalls, "Inventory Manager queries inventory snapshot.");
                TestAssert.Equal(1, invSpy.RecentBatchCalls, "Inventory Manager queries recently received batches.");
                TestAssert.Equal(1, purchSpy.Calls, "Inventory Manager queries purchasing summary.");
                TestAssert.Equal("1,250", vm.SellableStockDisplay, "Inventory Manager sees available stock.");
                TestAssert.Equal("18", vm.ActiveBatchesDisplay, "Inventory Manager sees active batches.");
                TestAssert.Equal("6", vm.ActiveSuppliersDisplay, "Inventory Manager sees active suppliers.");
                TestAssert.Equal(1, vm.RecentlyReceivedBatches.Count, "Inventory Manager sees recently received batches.");
                TestAssert.Equal("Restricted", vm.TodaysSalesDisplay, "Sales revenue remains Restricted for Inventory Manager.");

                // Quick actions work cleanly
                TestAssert.True(vm.OpenInventoryCommand.CanExecute(null) && vm.OpenSuppliersCommand.CanExecute(null)
                    && vm.OpenInventoryReportsCommand.CanExecute(null) && vm.OpenPurchaseReportsCommand.CanExecute(null),
                    "Inventory Manager quick actions enabled.");
                TestAssert.True(!vm.OpenMedicinesCommand.CanExecute(null) && !vm.OpenUsersCommand.CanExecute(null),
                    "Inventory Manager cannot invoke Medicines admin or Users quick actions.");

                vm.OpenPurchaseReportsCommand.Execute(null);
                TestAssert.Equal(NavigationKey.Reports, nav.CurrentKey, "Purchase Reports quick action navigates to Reports.");
                TestAssert.True(nav.CurrentViewModel is ReportsViewModel rvm && rvm.ActiveReportSection == "Purchasing",
                    "Purchase Reports selects Purchasing tab.");
                vm.Detach();
            }

            // 4. CASHIER — ONLY own shift sales, completed transactions, recent invoices, payment summaries, Open POS & Add Customer; ZERO inventory/purchasing/financial/user queries
            {
                (AuthorizationService auth, SessionService session) = CreateInMemoryAuth(3, 3, SystemRoleNames.Cashier, "dash_cashier");
                SpyInventoryAlertService invSpy = new();
                SpySalesDashboardService salesSpy = new();
                SpyPurchaseSummaryService purchSpy = new();
                SpyUserManagementService userSpy = new();
                SpyCustomerDialogService custDialogSpy = new();
                SpyCustomerService custSvcSpy = new();
                INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(auth);

                SalesDashboardWidgetViewModel salesWidget = new(auth, salesSpy, nav, customerService: custSvcSpy, customerDialogService: custDialogSpy);
                DashboardViewModel vm = new(
                    auth,
                    new PurchaseDashboardWidgetViewModel(auth, purchSpy, nav),
                    salesWidget,
                    invSpy,
                    nav,
                    session,
                    userSpy);

                await vm.InitializeAsync();

                TestAssert.True(vm.IsCashierDashboard && !vm.IsAdminDashboard && !vm.IsPharmacistDashboard && !vm.IsInventoryManagerDashboard,
                    "Cashier activates IsCashierDashboard mode only.");
                TestAssert.Equal(0, salesSpy.AdminCalls, "Cashier must NEVER query store-wide financial sales.");
                TestAssert.Equal(1, salesSpy.OwnShiftCalls, "Cashier queries own-shift summary only.");
                TestAssert.Equal(0, invSpy.SnapshotCalls, "Cashier must NEVER query inventory dashboard snapshot.");
                TestAssert.Equal(0, invSpy.ExpiryAlertCalls, "Cashier must NEVER query expiry alerts.");
                TestAssert.Equal(0, invSpy.StockAlertCalls, "Cashier must NEVER query low-stock alerts.");
                TestAssert.Equal(0, invSpy.RecentBatchCalls, "Cashier must NEVER query received batches.");
                TestAssert.Equal(0, purchSpy.Calls, "Cashier must NEVER query purchasing summary.");
                TestAssert.Equal(0, userSpy.LoadCalls, "Cashier must NEVER query user directory.");
                TestAssert.Equal("Restricted", vm.TodaysSalesDisplay, "Store-wide Today's Sales is Restricted.");
                TestAssert.Equal("Restricted", vm.TotalMedicinesDisplay, "Inventory Total Medicines is Restricted.");
                TestAssert.Equal("LKR 850.00", vm.SalesDashboard.OwnShiftCollectedDisplay, "Cashier sees own sales today.");
                TestAssert.Equal(2, vm.SalesDashboard.OwnShiftSaleCount, "Cashier sees own completed transactions.");
                TestAssert.True(vm.SalesDashboard.OwnShiftPaymentSummary.Contains("Cash", StringComparison.OrdinalIgnoreCase),
                    "Cashier sees own payment summary.");

                // Cashier quick actions: Open POS & Add Customer work; restricted quick actions disabled
                TestAssert.True(salesWidget.OpenPosCommand.CanExecute(null) && salesWidget.AddCustomerCommand.CanExecute(null),
                    "Cashier Open POS and Add Customer quick actions enabled.");
                TestAssert.True(!vm.OpenInventoryCommand.CanExecute(null) && !vm.OpenSuppliersCommand.CanExecute(null)
                    && !vm.OpenMedicinesCommand.CanExecute(null) && !vm.OpenUsersCommand.CanExecute(null),
                    "Cashier restricted quick actions disabled.");

                salesWidget.AddCustomerCommand.Execute(null);
                TestAssert.Equal(1, custDialogSpy.AddCalls, "Add Customer quick action opens Add Customer dialog.");
                salesWidget.OpenPosCommand.Execute(null);
                TestAssert.Equal(NavigationKey.SalesPos, nav.CurrentKey, "Open POS navigates to SalesPos.");
                vm.Detach();
            }
        }, record);

        await RunCaseAsync("DASH-02: Service-level RBAC rejects unauthorized direct calls to InventoryReportService dashboard methods", async () =>
        {
            CountingReportRepo reportRepo = new();
            NoOpMovementRepo moveRepo = new();

            // Cashier calling inventory dashboard methods directly -> AuthorizationDeniedException BEFORE repo is touched
            (AuthorizationService cashierAuth, _) = CreateInMemoryAuth(3, 3, SystemRoleNames.Cashier, "sec_cashier");
            InventoryReportService cashierInvSvc = new(reportRepo, moveRepo, cashierAuth);
            await CatchAsync<AuthorizationDeniedException>(() => cashierInvSvc.GetDashboardInventorySnapshotAsync(), "Cashier denied snapshot.");
            await CatchAsync<AuthorizationDeniedException>(() => cashierInvSvc.GetDashboardAlertSummaryAsync(), "Cashier denied alert summary.");
            await CatchAsync<AuthorizationDeniedException>(() => cashierInvSvc.GetPriorityExpiryAlertsAsync(), "Cashier denied expiry alerts.");
            await CatchAsync<AuthorizationDeniedException>(() => cashierInvSvc.GetPriorityStockLevelAlertsAsync(), "Cashier denied stock alerts.");
            await CatchAsync<AuthorizationDeniedException>(() => cashierInvSvc.GetRecentlyReceivedBatchesAsync(), "Cashier denied recent batches.");
            TestAssert.Equal(0, reportRepo.CallCount, "Denied Cashier requests must never hit repository/MySQL.");

            // Pharmacist calling GetRecentlyReceivedBatchesAsync directly -> AuthorizationDeniedException (lacks ReceiveStock)
            (AuthorizationService pharmAuth, _) = CreateInMemoryAuth(2, 2, SystemRoleNames.Pharmacist, "sec_pharm");
            InventoryReportService pharmInvSvc = new(reportRepo, moveRepo, pharmAuth);
            await CatchAsync<AuthorizationDeniedException>(() => pharmInvSvc.GetRecentlyReceivedBatchesAsync(), "Pharmacist denied receive-stock batch feed.");
            TestAssert.Equal(0, reportRepo.CallCount, "Denied Pharmacist batch-intake query must never hit repository.");

            // Inventory Manager allowed both snapshot & recently received batches
            (AuthorizationService invAuth, _) = CreateInMemoryAuth(4, 4, SystemRoleNames.InventoryManager, "sec_invmgr");
            InventoryReportService invSvc = new(reportRepo, moveRepo, invAuth);
            _ = await invSvc.GetDashboardInventorySnapshotAsync();
            _ = await invSvc.GetRecentlyReceivedBatchesAsync();
            TestAssert.Equal(2, reportRepo.CallCount, "Authorized Inventory Manager reaches repository.");
        }, record);
    }

    public static async Task RunIntegrationTestsAsync(Action<string, bool, string> record)
    {
        string? password = Environment.GetEnvironmentVariable(DatabaseConfiguration.DefaultPasswordEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(password))
        {
            record("DASH-INT-00: Isolated MySQL setup", false, "MEDICARE_DB_PASSWORD environment variable is not set.");
            return;
        }

        DatabaseConfiguration baseConfig = DatabaseConfiguration.CreateDefault();
        DatabaseConfiguration isolatedConfig = new()
        {
            Server = baseConfig.Server,
            Port = baseConfig.Port,
            Database = IsolatedDatabaseName,
            Username = baseConfig.Username,
            PasswordEnvironmentVariable = baseConfig.PasswordEnvironmentVariable,
            ConnectionTimeoutSeconds = 10
        };

        string rootDir = LocateRepositoryRoot();
        string schemaSqlPath = Path.Combine(rootDir, "MediCarePharmacy", "Database", "01_create_schema.sql");
        string seedSqlPath = Path.Combine(rootDir, "MediCarePharmacy", "Database", "02_seed_data.sql");
        string migrationSqlPath = Path.Combine(rootDir, "MediCarePharmacy", "Database", "04_add_inventory_manager_role.sql");

        await ProvisionIsolatedDatabaseAsync(baseConfig, password, schemaSqlPath, seedSqlPath, migrationSqlPath);

        try
        {
            DatabaseConnection db = new(isolatedConfig);

            await RunCaseAsync("DASH-INT-01: Live MySQL 4-role dashboards verify Cashier A/B isolation, Admin totals, Pharmacist inventory & InvMgr recent batches", async () =>
            {
                // Seed 5 real users across all 4 roles (Admin, Pharmacist, Inventory Manager, Cashier A, Cashier B)
                (uint adminId, uint adminRoleId) = await SeedUserAsync(db, SystemRoleNames.Administrator, "dash_int_admin", "Dash Admin");
                (uint pharmId, uint pharmRoleId) = await SeedUserAsync(db, SystemRoleNames.Pharmacist, "dash_int_pharm", "Dash Pharmacist");
                (uint invId, uint invRoleId) = await SeedUserAsync(db, SystemRoleNames.InventoryManager, "dash_int_invmgr", "Dash InvMgr");
                (uint cashierAId, uint cashierRoleId) = await SeedUserAsync(db, SystemRoleNames.Cashier, "dash_int_cashier_a", "Cashier Alpha");
                (uint cashierBId, _) = await SeedUserAsync(db, SystemRoleNames.Cashier, "dash_int_cashier_b", "Cashier Beta");

                // 1) Inventory Manager receives a real purchase batch (50 units @ cost 10, selling 25)
                (SessionService invSession, AuthorizationService invAuth) = CreateLiveAuth(db, invId, invRoleId, SystemRoleNames.InventoryManager, "dash_int_invmgr", "Dash InvMgr");
                PurchasingSessionAuthorizationAdapter invAdapter = new(invAuth, invSession);
                InventoryStockService invStockSvc = new(db, new MedicineBatchRepository(db), new StockMovementRepository(db), invAdapter);
                PurchaseService purchSvc = new(db, new PurchaseRepository(db), invStockSvc, invAuth, invSession, new PendingOperationTracker());

                DateOnly futureExpiry = DateOnly.FromDateTime(DateTime.Today.AddMonths(10));
                PurchaseReceiptResult receipt = await purchSvc.RecordAndReceivePurchaseAsync(new PurchaseCreateRequest(
                    SupplierId: 1,
                    SupplierInvoiceNumber: "DASH-INV-001",
                    PurchaseDate: DateTime.Today,
                    DiscountAmount: 0m,
                    Notes: "Dashboard integration stock intake",
                    Items: [new PurchaseLineRequest(8, "DASH-BATCH-001", DateOnly.FromDateTime(DateTime.Today.AddDays(-5)), futureExpiry, 50, 10.00m, 25.00m)]));
                TestAssert.True(receipt.PurchaseId > 0, "Purchase receipt committed.");

                // 2) Cashier A completes a Cash sale of 4 units (LKR 100.00)
                (SessionService cashASession, AuthorizationService cashAAuth) = CreateLiveAuth(db, cashierAId, cashierRoleId, SystemRoleNames.Cashier, "dash_int_cashier_a", "Cashier Alpha");
                SaleService saleSvcA = BuildLiveSaleService(db, cashAAuth, cashASession);
                SaleReceiptResult saleA = await saleSvcA.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: null, InvoiceDiscountAmount: 0m, Notes: "Cashier A sale",
                    Items: [new SaleCartItemRequest(8, 4, 0m)],
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Cash, 100.00m, 100.00m)]));
                TestAssert.True(saleA.SaleId > 0, "Cashier A sale committed.");

                // 3) Cashier B completes a Card sale of 6 units (LKR 150.00)
                (SessionService cashBSession, AuthorizationService cashBAuth) = CreateLiveAuth(db, cashierBId, cashierRoleId, SystemRoleNames.Cashier, "dash_int_cashier_b", "Cashier Beta");
                SaleService saleSvcB = BuildLiveSaleService(db, cashBAuth, cashBSession);
                SaleReceiptResult saleB = await saleSvcB.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: null, InvoiceDiscountAmount: 0m, Notes: "Cashier B sale",
                    Items: [new SaleCartItemRequest(8, 6, 0m)],
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Card, 150.00m, 150.00m, "REF-CARD-B")]));
                TestAssert.True(saleB.SaleId > 0, "Cashier B sale committed.");

                // 4) Verify CASHIER A Dashboard: strictly sees ONLY Cashier A's LKR 100.00 Cash sale (NOT Cashier B's LKR 150.00 Card sale!)
                DashboardViewModel cashierADash = BuildLiveDashboard(db, cashAAuth, cashASession);
                await cashierADash.InitializeAsync();
                TestAssert.True(cashierADash.IsCashierDashboard, "Cashier A gets Cashier dashboard.");
                TestAssert.Equal(1, cashierADash.SalesDashboard.OwnShiftSaleCount, "Cashier A sees exactly 1 own sale (Cashier B excluded).");
                TestAssert.Equal("LKR 100.00", cashierADash.SalesDashboard.OwnShiftCollectedDisplay, "Cashier A sees exact LKR 100.00 own sales.");
                TestAssert.Equal(1, cashierADash.SalesDashboard.RecentSales.Count, "Cashier A sees only 1 recent invoice.");
                TestAssert.Equal(saleA.InvoiceNumber, cashierADash.SalesDashboard.RecentSales[0].InvoiceNumber, "Cashier A recent invoice belongs strictly to Cashier A.");
                TestAssert.True(!cashierADash.SalesDashboard.OwnShiftPaymentSummary.Contains("Card", StringComparison.OrdinalIgnoreCase),
                    "Cashier B's Card payment must NEVER leak into Cashier A's payment summary.");
                TestAssert.Equal("Restricted", cashierADash.TodaysSalesDisplay, "Store-wide sales Restricted for Cashier.");
                TestAssert.Equal("Restricted", cashierADash.TotalUsersDisplay, "User count Restricted for Cashier.");
                TestAssert.Equal(0, cashierADash.InventoryAlerts.Count, "Inventory alerts empty/unloaded for Cashier.");
                cashierADash.Detach();

                // 5) Verify ADMINISTRATOR Dashboard: sees combined LKR 250.00 revenue, gross profit, 5 total users, medicines, alerts & purchases
                (SessionService adminSession, AuthorizationService adminAuth) = CreateLiveAuth(db, adminId, adminRoleId, SystemRoleNames.Administrator, "dash_int_admin", "Dash Admin");
                DashboardViewModel adminDash = BuildLiveDashboard(db, adminAuth, adminSession);
                await adminDash.InitializeAsync();
                TestAssert.True(adminDash.IsAdminDashboard, "Admin gets Administrator dashboard.");
                TestAssert.Equal("LKR 250.00", adminDash.TodaysSalesDisplay, "Admin sees combined today's revenue (Cashier A + Cashier B).");
                TestAssert.Equal(2, adminDash.SalesDashboard.TodayCompletedCount, "Admin sees 2 completed sales today.");
                TestAssert.Equal("5", adminDash.TotalUsersDisplay, "Admin sees live Total Users == 5.");
                TestAssert.True(int.Parse(adminDash.TotalMedicinesDisplay.Replace(",", "")) > 0, "Admin sees live active medicines.");
                TestAssert.True(adminDash.PurchaseDashboard.TotalReceivedPurchasesCount >= 1, "Admin sees live received purchase count.");
                adminDash.Detach();

                // 6) Verify PHARMACIST Dashboard: sees live active medicines, sellable stock, expiry/low-stock metrics; zero financial/purchasing data
                (SessionService pharmSession, AuthorizationService pharmAuth) = CreateLiveAuth(db, pharmId, pharmRoleId, SystemRoleNames.Pharmacist, "dash_int_pharm", "Dash Pharmacist");
                DashboardViewModel pharmDash = BuildLiveDashboard(db, pharmAuth, pharmSession);
                await pharmDash.InitializeAsync();
                TestAssert.True(pharmDash.IsPharmacistDashboard, "Pharmacist gets Pharmacist dashboard.");
                TestAssert.True(int.Parse(pharmDash.TotalMedicinesDisplay.Replace(",", "")) > 0, "Pharmacist sees active medicines.");
                TestAssert.True(int.Parse(pharmDash.SellableStockDisplay.Replace(",", "")) >= 40, "Pharmacist sees live sellable stock.");
                TestAssert.Equal("Restricted", pharmDash.TodaysSalesDisplay, "Pharmacist does not see store-wide financial revenue.");
                TestAssert.Equal(0, pharmDash.PurchaseDashboard.RecentReceivedPurchases.Count, "Pharmacist has zero purchase rows.");
                TestAssert.Equal(0, pharmDash.RecentlyReceivedBatches.Count, "Pharmacist does not load receive-stock batches.");
                pharmDash.Detach();

                // 7) Verify INVENTORY MANAGER Dashboard: sees live available stock, active batches, DASH-BATCH-001 in Recently Received Batches, active suppliers, recent purchases; zero sales data
                DashboardViewModel invDash = BuildLiveDashboard(db, invAuth, invSession);
                await invDash.InitializeAsync();
                TestAssert.True(invDash.IsInventoryManagerDashboard, "Inventory Manager gets Inventory Manager dashboard.");
                TestAssert.True(int.Parse(invDash.SellableStockDisplay.Replace(",", "")) >= 40, "Inventory Manager sees available stock.");
                TestAssert.True(int.Parse(invDash.ActiveBatchesDisplay.Replace(",", "")) >= 1, "Inventory Manager sees active batches.");
                TestAssert.True(invDash.RecentlyReceivedBatches.Any(b => b.BatchNumber == "DASH-BATCH-001"),
                    "Inventory Manager Recently Received Batches includes newly received DASH-BATCH-001.");
                TestAssert.True(invDash.PurchaseDashboard.ActiveSuppliersCount >= 3, "Inventory Manager sees active suppliers.");
                TestAssert.True(invDash.PurchaseDashboard.RecentReceivedPurchases.Count >= 1, "Inventory Manager sees recent purchases.");
                TestAssert.Equal("Restricted", invDash.TodaysSalesDisplay, "Inventory Manager does not see sales revenue.");
                TestAssert.Equal(0, invDash.SalesDashboard.RecentSales.Count, "Inventory Manager has zero sales rows.");
                invDash.Detach();
            }, record);
        }
        finally
        {
            await DropIsolatedDatabaseAsync(baseConfig, password);
        }
    }

    private static DashboardViewModel BuildLiveDashboard(DatabaseConnection db, AuthorizationService auth, SessionService session)
    {
        SalesReportRepository salesReportRepo = new(db);
        SalesDashboardService salesDashSvc = new(salesReportRepo, auth, session);
        PurchaseSummaryService purchSummarySvc = new(new PurchaseReportRepository(db), auth);
        InventoryReportService invAlertSvc = new(new InventoryReportRepository(db), new StockMovementRepository(db), auth);
        UserManagementService userMgmtSvc = new(db, auth);

        return new DashboardViewModel(
            auth,
            new PurchaseDashboardWidgetViewModel(auth, purchSummarySvc),
            new SalesDashboardWidgetViewModel(auth, salesDashSvc),
            invAlertSvc,
            navigationService: null,
            sessionService: session,
            userManagementService: userMgmtSvc);
    }

    private static SaleService BuildLiveSaleService(DatabaseConnection db, AuthorizationService auth, SessionService session)
    {
        PurchasingSessionAuthorizationAdapter adapter = new(auth, session);
        MedicineService medSvc = new(new MedicineRepository(db), new MedicineCategoryRepository(db), adapter);
        InventoryStockService stockSvc = new(db, new MedicineBatchRepository(db), new StockMovementRepository(db), adapter);
        return new SaleService(db, new SaleRepository(db), new CustomerRepository(db), medSvc, stockSvc, auth, session, new PendingOperationTracker(), SettingsService.Shared);
    }

    private static (SessionService Session, AuthorizationService Auth) CreateLiveAuth(
        DatabaseConnection db, uint userId, uint roleId, string roleName, string username, string fullName)
    {
        SessionService session = new();
        ((ISessionInitializer)session).InitializeSession(new User
        {
            UserId = userId, RoleId = roleId, RoleName = roleName, IsRoleActive = true,
            Username = username, FullName = fullName, IsActive = true
        }, DateTime.UtcNow);
        return (session, new AuthorizationService(session, session, new DatabaseAccountStatusRevalidator(db)));
    }

    private static async Task<(uint UserId, uint RoleId)> SeedUserAsync(
        DatabaseConnection db, string roleName, string username, string fullName)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand roleCmd = new("SELECT role_id FROM roles WHERE role_name = @name LIMIT 1;", conn);
        roleCmd.Parameters.AddWithValue("@name", roleName);
        uint roleId = Convert.ToUInt32(await roleCmd.ExecuteScalarAsync());

        string hash = $"TESTHASH${Convert.ToHexString(RandomNumberGenerator.GetBytes(24))}";
        await using MySqlCommand cmd = new("""
            INSERT INTO users (role_id, username, password_hash, full_name, is_active)
            VALUES (@roleId, @username, @hash, @fullName, 1);
            """, conn);
        cmd.Parameters.AddWithValue("@roleId", roleId);
        cmd.Parameters.AddWithValue("@username", username);
        cmd.Parameters.AddWithValue("@hash", hash);
        cmd.Parameters.AddWithValue("@fullName", fullName);
        await cmd.ExecuteNonQueryAsync();
        return (checked((uint)cmd.LastInsertedId), roleId);
    }

    private static (AuthorizationService Auth, SessionService Session) CreateInMemoryAuth(
        uint userId, uint roleId, string roleName, string username)
    {
        SessionService session = new();
        User user = new()
        {
            UserId = userId, RoleId = roleId, RoleName = roleName, IsRoleActive = true,
            Username = username, FullName = $"Test {roleName}", IsActive = true
        };
        ((ISessionInitializer)session).InitializeSession(user, DateTime.UtcNow);
        return (new AuthorizationService(session, session, new AlwaysValidRevalidator(user)), session);
    }

    private static async Task ProvisionIsolatedDatabaseAsync(
        DatabaseConfiguration baseConfig, string password, string schemaSqlPath, string seedSqlPath, string migrationSqlPath)
    {
        string cs = new MySqlConnectionStringBuilder { Server = baseConfig.Server, Port = baseConfig.Port, UserID = baseConfig.Username, Password = password, AllowUserVariables = true, ConnectionTimeout = 10 }.ConnectionString;
        await using MySqlConnection conn = new(cs);
        await conn.OpenAsync();
        await ExecuteNonQueryAsync(conn, $"DROP DATABASE IF EXISTS `{IsolatedDatabaseName}`;");
        await ExecuteScriptAsync(conn, RewriteDb(await File.ReadAllTextAsync(schemaSqlPath)));
        await ExecuteScriptAsync(conn, RewriteDb(await File.ReadAllTextAsync(seedSqlPath)));
        await ExecuteScriptAsync(conn, RewriteDb(await File.ReadAllTextAsync(migrationSqlPath)));
    }

    private static async Task DropIsolatedDatabaseAsync(DatabaseConfiguration baseConfig, string password)
    {
        string cs = new MySqlConnectionStringBuilder { Server = baseConfig.Server, Port = baseConfig.Port, UserID = baseConfig.Username, Password = password, ConnectionTimeout = 10 }.ConnectionString;
        await using MySqlConnection conn = new(cs);
        await conn.OpenAsync();
        await ExecuteNonQueryAsync(conn, $"DROP DATABASE IF EXISTS `{IsolatedDatabaseName}`;");
    }

    private static string RewriteDb(string sql) =>
        sql.Replace("CREATE DATABASE IF NOT EXISTS medicare_pharmacy", $"CREATE DATABASE IF NOT EXISTS `{IsolatedDatabaseName}`", StringComparison.OrdinalIgnoreCase)
           .Replace("USE medicare_pharmacy;", $"USE `{IsolatedDatabaseName}`;", StringComparison.OrdinalIgnoreCase);

    private static async Task ExecuteScriptAsync(MySqlConnection conn, string script)
    {
        System.Text.StringBuilder cur = new();
        using StringReader sr = new(script);
        string? line;
        while ((line = sr.ReadLine()) is not null)
        {
            string t = line.Trim();
            if (t.StartsWith("--", StringComparison.Ordinal) || t.Length == 0) continue;
            cur.AppendLine(line);
            if (t.EndsWith(';'))
            {
                string stmt = cur.ToString().Trim();
                cur.Clear();
                if (!stmt.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase))
                {
                    await ExecuteNonQueryAsync(conn, stmt);
                }
            }
        }
    }

    private static async Task ExecuteNonQueryAsync(MySqlConnection conn, string sql)
    {
        await using MySqlCommand cmd = new(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MediCarePharmacy.slnx"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate MediCarePharmacy.slnx.");
    }

    private static async Task<TException> CatchAsync<TException>(Func<Task> action, string msg) where TException : Exception
    {
        try { await action(); }
        catch (TException ex) { return ex; }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}: {msg}");
    }

    private static async Task RunCaseAsync(string name, Func<Task> test, Action<string, bool, string> record)
    {
        try { await test(); record(name, true, "Passed"); }
        catch (Exception ex) { record(name, false, ex.Message); }
    }

    private sealed class AlwaysValidRevalidator : IAccountStatusRevalidator
    {
        private readonly User _user;
        public AlwaysValidRevalidator(User user) => _user = user;
        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken ct = default) =>
            Task.FromResult(new AccountRevalidationResult(AccountRevalidationOutcome.Valid, _user));
    }

    private sealed class SpyInventoryAlertService : IInventoryAlertSummaryService
    {
        public int SnapshotCalls { get; private set; }
        public int ExpiryAlertCalls { get; private set; }
        public int StockAlertCalls { get; private set; }
        public int RecentBatchCalls { get; private set; }

        public Task<InventoryAlertSummary> GetDashboardAlertSummaryAsync(int expiringWithinDays = 30, CancellationToken ct = default) =>
            Task.FromResult(new InventoryAlertSummary(42, 2, 15, 0m, 0, expiringWithinDays, 4, 80, 0m, 3, 1));

        public Task<DashboardInventorySnapshot> GetDashboardInventorySnapshotAsync(int expiringWithinDays = 30, CancellationToken ct = default)
        {
            SnapshotCalls++;
            return Task.FromResult(new DashboardInventorySnapshot(42, 1300, 1250, 18, 15, 2, 4, 3, 1));
        }

        public Task<IReadOnlyList<BatchExpiryAlertItem>> GetPriorityExpiryAlertsAsync(int withinDays = 30, int limit = 10, CancellationToken ct = default)
        {
            ExpiryAlertCalls++;
            return Task.FromResult<IReadOnlyList<BatchExpiryAlertItem>>(
            [
                new(1, 1, "MED-1", "Paracetamol", "Panadol", "500mg", "B-EXP-1", "Supplier A", DateOnly.FromDateTime(DateTime.Today.AddDays(10)), 10, 50, 25, 5m, 125m, true)
            ]);
        }

        public Task<IReadOnlyList<StockLevelAlertItem>> GetPriorityStockLevelAlertsAsync(int limit = 10, CancellationToken ct = default)
        {
            StockAlertCalls++;
            return Task.FromResult<IReadOnlyList<StockLevelAlertItem>>(Array.Empty<StockLevelAlertItem>());
        }

        public Task<IReadOnlyList<DashboardRecentBatchItem>> GetRecentlyReceivedBatchesAsync(int limit = 5, CancellationToken ct = default)
        {
            RecentBatchCalls++;
            return Task.FromResult<IReadOnlyList<DashboardRecentBatchItem>>(
            [
                new(10, "RECV-001", "MED-001", "Panadol", "Paracetamol", "500 mg", "Lanka MedTech", 100, 95, DateOnly.FromDateTime(DateTime.Today.AddMonths(8)), DateTime.Now, true)
            ]);
        }
    }

    private sealed class SpySalesDashboardService : ISalesDashboardService
    {
        public int AdminCalls { get; private set; }
        public int OwnShiftCalls { get; private set; }

        public Task<SalesDashboardSummary> GetAdminDashboardSummaryAsync(CancellationToken ct = default)
        {
            AdminCalls++;
            return Task.FromResult(new SalesDashboardSummary(
                TodayCompletedSaleCount: 8, TodayNetRevenueLkr: 12500m, TodayGrossProfitLkr: 3100m,
                MonthCompletedSaleCount: 40, MonthNetRevenueLkr: 45000m, MonthGrossProfitLkr: 9200m,
                RecentCompletedSales: [new(1, "INV-ADMIN-1", 1, "dash_admin", "Admin", null, null, DateTime.Now, 2, 10, 12500m, 0m, 12500m, SaleStatus.Completed, "Cash")],
                RecentDailyTrend: [new("Today", DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(DateTime.Today), 8, 25, 12500m, 0m, 12500m, 9400m, 3100m)]));
        }

        public Task<CashierShiftSummaryDto> GetOwnShiftSummaryAsync(DateOnly? shiftDate = null, CancellationToken ct = default)
        {
            OwnShiftCalls++;
            return Task.FromResult(new CashierShiftSummaryDto(
                CashierUserId: 3, CashierDisplayName: "Test Cashier", ShiftDate: DateOnly.FromDateTime(DateTime.Today),
                OwnCompletedSaleCount: 2, OwnTotalUnitsSold: 6, OwnNetSalesCollectedLkr: 850m,
                OwnPaymentBreakdown: [new(PaymentMethod.Cash, 2, 850m, 0m, 850m, 0, 0m)],
                OwnRecentSales: [new(2, "INV-CASH-1", 3, "dash_cashier", "Test Cashier", null, null, DateTime.Now, 1, 6, 850m, 0m, 850m, SaleStatus.Completed, "Cash")]));
        }
    }

    private sealed class SpyPurchaseSummaryService : IPurchaseSummaryService
    {
        public int Calls { get; private set; }
        public Task<PurchaseDashboardSummary> GetDashboardSummaryAsync(CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(new PurchaseDashboardSummary(
                1, 5000m, 3, 25000m, 6, 12,
                [new(1, "PO-2026-0001", 1, "SUP-1", "Lanka MedTech", "SINV-1", DateTime.Today, 1, 50, 5000m, 0m, 5000m, PurchaseStatus.Received, "dash_invmgr")],
                [new("Dec 2026", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), 3, 150, 25000m, 0m, 25000m)]));
        }
    }

    private sealed class SpyUserManagementService : IUserManagementService
    {
        public int LoadCalls { get; private set; }
        public Task<UserListResult> LoadUsersAsync(UserSearchFilter? filter = null, CancellationToken ct = default)
        {
            LoadCalls++;
            return Task.FromResult(UserListResult.Succeeded(
                Array.Empty<User>(), new UserSummaryStatistics(5, 4, 1, 1)));
        }

        public Task<IReadOnlyList<Role>> GetActiveRolesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Role>>(Array.Empty<Role>());
        public Task<User?> GetUserDetailsAsync(uint userId, CancellationToken ct = default) => Task.FromResult<User?>(null);
        public IReadOnlyDictionary<string, string> ValidateCreateRequest(CreateUserRequest request) => new Dictionary<string, string>();
        public IReadOnlyDictionary<string, string> ValidateEditRequest(EditUserRequest request) => new Dictionary<string, string>();
        public Task<UserOperationResult> CreateUserAsync(CreateUserRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<UserOperationResult> UpdateUserAsync(EditUserRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<UserOperationResult> SetUserActiveStatusAsync(uint targetUserId, bool isActive, CancellationToken ct = default) => throw new NotImplementedException();
        public IReadOnlyDictionary<string, string> ValidateResetPassword(AdminResetPasswordRequest request) => new Dictionary<string, string>();
        public Task<PasswordOperationResult> ResetUserPasswordAsync(AdminResetPasswordRequest request, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class SpyCustomerService : ICustomerService
    {
        public Task<IReadOnlyList<CustomerListItem>> SearchAsync(CustomerSearchCriteria? criteria = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CustomerListItem>>(Array.Empty<CustomerListItem>());
        public Task<CustomerStatusCountsDto> GetStatusCountsAsync(CancellationToken ct = default) => Task.FromResult(new CustomerStatusCountsDto(0, 0, 0));
        public Task<CustomerDetailsDto?> GetDetailsAsync(uint customerId, CancellationToken ct = default) => Task.FromResult<CustomerDetailsDto?>(null);
        public Task<IReadOnlyList<SaleListItem>> GetSalesHistoryAsync(uint customerId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SaleListItem>>(Array.Empty<SaleListItem>());
        public Task<Customer> CreateAsync(CustomerCreateRequest request, CancellationToken ct = default) => Task.FromResult(new Customer { CustomerId = 1, FullName = request.FullName });
        public Task<Customer> UpdateAsync(CustomerUpdateRequest request, CancellationToken ct = default) => Task.FromResult(new Customer { CustomerId = request.CustomerId, FullName = request.FullName });
        public Task ActivateAsync(uint customerId, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeactivateAsync(uint customerId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class SpyCustomerDialogService : ICustomerDialogService
    {
        public int AddCalls { get; private set; }
        public bool ShowAddCustomerDialog(ICustomerService customerService) { AddCalls++; return true; }
        public bool ShowEditCustomerDialog(ICustomerService customerService, Customer existingCustomer) => false;
        public void ShowCustomerDetailsDialog(CustomerDetailsDto details, IReadOnlyList<SaleListItem> salesHistory, string dateFormat, bool isStoreWideHistoryVisible) { }
    }

    private sealed class CountingReportRepo : IInventoryReportRepository
    {
        public int CallCount { get; private set; }
        public Task<InventoryOverviewMetrics> GetInventoryOverviewMetricsAsync(CancellationToken ct = default) { CallCount++; return Task.FromResult(new InventoryOverviewMetrics(0, 0, 0, 0, 0, 0, 0)); }
        public Task<IReadOnlyList<InventoryOverviewItem>> GetInventoryOverviewAsync(string? s = null, uint? c = null, InventoryStockStatusFilter f = InventoryStockStatusFilter.All, CancellationToken ct = default) { CallCount++; return Task.FromResult<IReadOnlyList<InventoryOverviewItem>>(Array.Empty<InventoryOverviewItem>()); }
        public Task<IReadOnlyList<InventorySummaryItem>> GetInventorySummaryAsync(uint? c = null, string? s = null, CancellationToken ct = default) { CallCount++; return Task.FromResult<IReadOnlyList<InventorySummaryItem>>(Array.Empty<InventorySummaryItem>()); }
        public Task<IReadOnlyList<LowStockAlertItem>> GetLowStockAlertsAsync(CancellationToken ct = default) { CallCount++; return Task.FromResult<IReadOnlyList<LowStockAlertItem>>(Array.Empty<LowStockAlertItem>()); }
        public Task<IReadOnlyList<ExpiryAlertItem>> GetExpiryAlertsAsync(int w = 30, bool inc = true, CancellationToken ct = default) { CallCount++; return Task.FromResult<IReadOnlyList<ExpiryAlertItem>>(Array.Empty<ExpiryAlertItem>()); }
        public Task<InventoryAlertSummary> GetAlertSummaryAsync(int w = 30, CancellationToken ct = default) { CallCount++; return Task.FromResult(new InventoryAlertSummary(0, 0, 0, 0m, 0, w, 0, 0, 0m, 0, 0)); }
        public Task<IReadOnlyList<BatchExpiryAlertItem>> GetExpiredBatchesAsync(string? s = null, ExpiredBatchFilter d = ExpiredBatchFilter.All, CancellationToken ct = default) { CallCount++; return Task.FromResult<IReadOnlyList<BatchExpiryAlertItem>>(Array.Empty<BatchExpiryAlertItem>()); }
        public Task<IReadOnlyList<BatchExpiryAlertItem>> GetExpiringSoonBatchesAsync(int w = 30, string? s = null, CancellationToken ct = default) { CallCount++; return Task.FromResult<IReadOnlyList<BatchExpiryAlertItem>>(Array.Empty<BatchExpiryAlertItem>()); }
        public Task<IReadOnlyList<StockLevelAlertItem>> GetLowStockMedicinesAsync(string? s = null, uint? c = null, CancellationToken ct = default) { CallCount++; return Task.FromResult<IReadOnlyList<StockLevelAlertItem>>(Array.Empty<StockLevelAlertItem>()); }
        public Task<IReadOnlyList<StockLevelAlertItem>> GetOutOfStockMedicinesAsync(string? s = null, uint? c = null, CancellationToken ct = default) { CallCount++; return Task.FromResult<IReadOnlyList<StockLevelAlertItem>>(Array.Empty<StockLevelAlertItem>()); }
        public Task<IReadOnlyList<InventoryValuationItem>> GetInventoryValuationByCategoryAsync(CancellationToken ct = default) { CallCount++; return Task.FromResult<IReadOnlyList<InventoryValuationItem>>(Array.Empty<InventoryValuationItem>()); }
        public Task<DashboardInventorySnapshot> GetDashboardInventorySnapshotAsync(int w = 30, CancellationToken ct = default) { CallCount++; return Task.FromResult(new DashboardInventorySnapshot(0, 0, 0, 0, 0, 0, 0, 0, 0)); }
        public Task<IReadOnlyList<DashboardRecentBatchItem>> GetRecentlyReceivedBatchesAsync(int l = 5, CancellationToken ct = default) { CallCount++; return Task.FromResult<IReadOnlyList<DashboardRecentBatchItem>>(Array.Empty<DashboardRecentBatchItem>()); }
    }

    private sealed class NoOpMovementRepo : IStockMovementRepository
    {
        public Task<ulong> InsertAsync(MySqlConnection c, MySqlTransaction t, StockMovement m, CancellationToken ct = default) => Task.FromResult(0UL);
        public Task<IReadOnlyList<StockMovementHistoryItem>> GetHistoryAsync(uint? b = null, uint? m = null, StockMovementType? t = null, DateTime? f = null, DateTime? to = null, int l = 500, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<StockMovementHistoryItem>>(Array.Empty<StockMovementHistoryItem>());
        public Task<IReadOnlyList<StockReconciliationItem>> GetReconciliationAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<StockReconciliationItem>>(Array.Empty<StockReconciliationItem>());
    }
}
