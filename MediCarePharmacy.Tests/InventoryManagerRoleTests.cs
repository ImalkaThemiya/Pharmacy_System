using System.IO;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Models.Sales;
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
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.ViewModels;
using MediCarePharmacy.ViewModels.Dashboard;
using MediCarePharmacy.ViewModels.Reports;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Unit and isolated MySQL integration tests for the fourth system role: Inventory Manager.
/// Verifies permission matrix boundaries, granular inventory/purchasing authorization,
/// navigation/Reports/Dashboard visibility, User Management assignment, and strict rejection
/// of medicine master writes, category administration, sales, customers, financial reports, and user admin.
/// </summary>
internal static class InventoryManagerRoleTests
{
    private const string IsolatedDatabaseName = "medicare_pharmacy_test";

    public static async Task RunUnitTestsAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("INVMGR-01: SystemRole.InventoryManager parsing & complete RolePermissionMatrix boundaries", () =>
        {
            TestAssert.Equal("Inventory Manager", SystemRoleNames.ToRoleName(SystemRole.InventoryManager), "Canonical role name.");
            TestAssert.True(SystemRoleNames.TryParse("Inventory Manager", out SystemRole parsed) && parsed == SystemRole.InventoryManager, "Exact parse succeeds.");
            TestAssert.True(SystemRoleNames.TryParse("  inventory manager  ", out SystemRole parsedCase) && parsedCase == SystemRole.InventoryManager, "Case-insensitive trimmed parse succeeds.");

            IReadOnlySet<Permission> granted = RolePermissionMatrix.GetPermissionsForRole(SystemRole.InventoryManager);

            // Must be GRANTED
            Permission[] expectedAllowed =
            [
                Permission.AccessDashboard,
                Permission.ViewMedicines,
                Permission.ViewInventory,
                Permission.ManageInventory,
                Permission.AdjustStock,
                Permission.ManageExpiry,
                Permission.ManageSuppliers,
                Permission.ManagePurchases,
                Permission.ReceiveStock,
                Permission.ViewInventoryReports,
                Permission.ViewPurchaseReports,
                Permission.ManageOwnProfile
            ];

            foreach (Permission p in expectedAllowed)
            {
                TestAssert.True(granted.Contains(p), $"Inventory Manager must be granted {p}.");
            }

            // Must be DENIED
            Permission[] expectedDenied =
            [
                Permission.ManageMedicines,
                Permission.ManageCategories,
                Permission.ProcessSales,
                Permission.ManageCustomers,
                Permission.ManagePayments,
                Permission.VoidSales,
                Permission.ViewFinancialReports,
                Permission.ManageUsers,
                Permission.ManageApplicationSettings
            ];

            foreach (Permission p in expectedDenied)
            {
                TestAssert.True(!granted.Contains(p), $"Inventory Manager must be DENIED {p}.");
            }

            TestAssert.Equal(expectedAllowed.Length, granted.Count, "Exact Inventory Manager permission count with no excessive privileges.");

            // Verify all 4 roles exact permission counts and VoidSales exclusivity
            IReadOnlySet<Permission> adminPerms = RolePermissionMatrix.GetPermissionsForRole(SystemRole.Administrator);
            IReadOnlySet<Permission> pharmPerms = RolePermissionMatrix.GetPermissionsForRole(SystemRole.Pharmacist);
            IReadOnlySet<Permission> cashierPerms = RolePermissionMatrix.GetPermissionsForRole(SystemRole.Cashier);

            TestAssert.Equal(Enum.GetValues<Permission>().Length, adminPerms.Count, "Administrator holds every defined permission.");
            TestAssert.True(adminPerms.Contains(Permission.VoidSales), "Administrator holds Permission.VoidSales.");
            TestAssert.Equal(11, pharmPerms.Count, "Pharmacist holds exact 11 revised permissions.");
            TestAssert.True(!pharmPerms.Contains(Permission.AdjustStock) && !pharmPerms.Contains(Permission.ManageExpiry)
                && !pharmPerms.Contains(Permission.ManageSuppliers) && !pharmPerms.Contains(Permission.ManagePurchases)
                && !pharmPerms.Contains(Permission.ReceiveStock) && !pharmPerms.Contains(Permission.ViewPurchaseReports)
                && !pharmPerms.Contains(Permission.VoidSales) && !pharmPerms.Contains(Permission.ViewFinancialReports),
                "Pharmacist denied stock adjustments, expiry disposal, purchasing, purchase/financial reports, and voiding.");
            TestAssert.Equal(6, cashierPerms.Count, "Cashier holds exact 6 revised permissions.");
            TestAssert.True(!cashierPerms.Contains(Permission.ViewInventory) && !cashierPerms.Contains(Permission.VoidSales),
                "Cashier denied Inventory workspace and sale voiding.");
            return Task.CompletedTask;
        }, record);

        await RunCaseAsync("INVMGR-02: Role-specific sidebar navigation, common account actions, protected factories & session-switch clearing for all 4 roles", () =>
        {
            (AuthorizationService auth, SessionService session) = CreateInMemoryAuth(1, SystemRoleNames.Administrator, "nav_admin");
            INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(auth);
            MainViewModel shell = new(nav, session, auth);

            try
            {
                // 1. Administrator: exact 10 sidebar items + common account navigation
                NavigationKey[] adminExpected =
                [
                    NavigationKey.Dashboard, NavigationKey.Medicines, NavigationKey.Inventory,
                    NavigationKey.Suppliers, NavigationKey.Purchases, NavigationKey.SalesPos,
                    NavigationKey.Customers, NavigationKey.Users, NavigationKey.Reports, NavigationKey.Settings
                ];
                AssertExactSidebar(shell, auth, nav, adminExpected, "Administrator");
                TestAssert.True(shell.CanAccessAccountActions && shell.OpenProfileCommand.CanExecute(null) && shell.ChangePasswordCommand.CanExecute(null) && shell.LogoutCommand.CanExecute(null),
                    "Administrator has My Profile, Change Password, and Logout.");
                BaseViewModel? adminDashVm = shell.CurrentViewModel;
                TestAssert.True(adminDashVm is DashboardViewModel, "Admin lands on Dashboard.");

                // 2. Switch to Pharmacist -> previous Admin ViewModel cleared & replaced; exact 6 sidebar items
                ((ISessionInitializer)session).InitializeSession(new User
                {
                    UserId = 20, RoleId = 2, RoleName = SystemRoleNames.Pharmacist, IsRoleActive = true,
                    Username = "nav_pharm", FullName = "Nav Pharmacist", IsActive = true
                }, DateTime.UtcNow);
                TestAssert.True(!ReferenceEquals(adminDashVm, shell.CurrentViewModel),
                    "Switching from Admin to Pharmacist must clear and replace previous user's DashboardViewModel.");
                NavigationKey[] pharmExpected =
                [
                    NavigationKey.Dashboard, NavigationKey.Medicines, NavigationKey.Inventory,
                    NavigationKey.SalesPos, NavigationKey.Customers, NavigationKey.Reports
                ];
                AssertExactSidebar(shell, auth, nav, pharmExpected, "Pharmacist");
                TestAssert.True(shell.CanAccessAccountActions && shell.OpenProfileCommand.CanExecute(null) && shell.ChangePasswordCommand.CanExecute(null) && shell.LogoutCommand.CanExecute(null),
                    "Pharmacist has My Profile, Change Password, and Logout.");

                // Pharmacist ReportsViewModel shows ONLY Inventory Reports
                ReportsViewModel pharmReportsVm = new(
                    MediCarePharmacy.ViewModels.Inventory.InventoryViewModel.CreateDefaultReportsViewModel(),
                    authorizationService: auth);
                TestAssert.True(pharmReportsVm.CanViewInventoryReports && !pharmReportsVm.CanViewPurchaseReports && !pharmReportsVm.CanViewFinancialReports,
                    "Pharmacist sees Inventory Reports tab ONLY (Purchase and Financial hidden).");
                TestAssert.True(!pharmReportsVm.SelectReportSectionCommand.CanExecute("Purchasing") && !pharmReportsVm.SelectReportSectionCommand.CanExecute("Financial"),
                    "Pharmacist cannot switch to Purchasing or Financial report tabs.");
                pharmReportsVm.FinancialReportsViewModel.Detach();

                // 3. Switch to Inventory Manager -> previous Pharmacist ViewModel cleared & replaced; exact 5 sidebar items
                BaseViewModel? pharmDashVm = shell.CurrentViewModel;
                ((ISessionInitializer)session).InitializeSession(new User
                {
                    UserId = 40, RoleId = 4, RoleName = SystemRoleNames.InventoryManager, IsRoleActive = true,
                    Username = "nav_invmgr", FullName = "Nav Inventory Manager", IsActive = true
                }, DateTime.UtcNow);
                TestAssert.True(!ReferenceEquals(pharmDashVm, shell.CurrentViewModel),
                    "Switching from Pharmacist to Inventory Manager must clear previous ViewModel.");
                NavigationKey[] invMgrExpected =
                [
                    NavigationKey.Dashboard, NavigationKey.Inventory, NavigationKey.Suppliers,
                    NavigationKey.Purchases, NavigationKey.Reports
                ];
                AssertExactSidebar(shell, auth, nav, invMgrExpected, "Inventory Manager");
                TestAssert.True(shell.CanAccessAccountActions && shell.OpenProfileCommand.CanExecute(null) && shell.ChangePasswordCommand.CanExecute(null) && shell.LogoutCommand.CanExecute(null),
                    "Inventory Manager has My Profile, Change Password, and Logout.");

                // Inventory Manager ReportsViewModel shows ONLY Inventory & Purchase Reports; hides & blocks Financial Reports
                ReportsViewModel reportsVm = new(
                    MediCarePharmacy.ViewModels.Inventory.InventoryViewModel.CreateDefaultReportsViewModel(),
                    authorizationService: auth);
                TestAssert.True(reportsVm.CanViewInventoryReports && reportsVm.CanViewPurchaseReports,
                    "Inventory Manager sees Inventory and Purchase report tabs.");
                TestAssert.True(!reportsVm.CanViewFinancialReports, "Financial Reports tab hidden for Inventory Manager.");
                TestAssert.True(!reportsVm.SelectReportSectionCommand.CanExecute("Financial"), "Financial Reports tab command blocked.");
                reportsVm.SelectReportSectionCommand.Execute("Financial");
                TestAssert.True(!reportsVm.IsFinancialSection, "Cannot switch to Financial section.");
                reportsVm.FinancialReportsViewModel.Detach();

                // Inventory Manager DashboardViewModel
                DashboardViewModel dashVm = new(auth);
                TestAssert.True(dashVm.CanViewMedicineCatalogSummary && dashVm.CanViewInventoryAlertsSummary && dashVm.CanViewPurchasingDashboard,
                    "Dashboard shows medicine count, inventory alerts, and purchasing overview.");
                TestAssert.True(!dashVm.CanViewFinancialSummary && !dashVm.CanViewSalesDashboard && dashVm.TodaysSalesDisplay == "Restricted",
                    "Dashboard hides store-wide sales/profit and POS widget.");
                TestAssert.True(dashVm.DashboardScopeMessage.Contains("Inventory Manager", StringComparison.OrdinalIgnoreCase),
                    "Dashboard displays Inventory Manager scope message.");

                // 4. Switch to Cashier -> previous Inventory Manager ViewModel cleared & replaced; exact 3 sidebar items
                BaseViewModel? invDashVm = shell.CurrentViewModel;
                ((ISessionInitializer)session).InitializeSession(new User
                {
                    UserId = 30, RoleId = 3, RoleName = SystemRoleNames.Cashier, IsRoleActive = true,
                    Username = "nav_cashier", FullName = "Nav Cashier", IsActive = true
                }, DateTime.UtcNow);
                TestAssert.True(!ReferenceEquals(invDashVm, shell.CurrentViewModel),
                    "Switching from Inventory Manager to Cashier must clear previous ViewModel.");
                NavigationKey[] cashierExpected =
                [
                    NavigationKey.Dashboard, NavigationKey.SalesPos, NavigationKey.Customers
                ];
                AssertExactSidebar(shell, auth, nav, cashierExpected, "Cashier");
                TestAssert.True(shell.CanAccessAccountActions && shell.OpenProfileCommand.CanExecute(null) && shell.ChangePasswordCommand.CanExecute(null) && shell.LogoutCommand.CanExecute(null),
                    "Cashier has My Profile, Change Password, and Logout.");

                // 5. Common Profile navigation works for authenticated user & Logout clears sidebar + current view
                shell.OpenProfileCommand.Execute(null);
                TestAssert.Equal(NavigationKey.Profile, nav.CurrentKey, "My Profile opens NavigationKey.Profile.");
                TestAssert.True(shell.IsProfileSelected, "IsProfileSelected highlights My Profile in sidebar.");

                session.ClearSession(SessionEndReason.UserLogout);
                TestAssert.Equal(0, shell.NavigationItems.Count, "Logout clears all sidebar navigation items.");
                TestAssert.True(shell.CurrentViewModel is null && nav.CurrentKey is null, "Logout clears current ViewModel and sensitive state.");
                TestAssert.True(!shell.CanAccessAccountActions && !shell.OpenProfileCommand.CanExecute(null) && !shell.ChangePasswordCommand.CanExecute(null),
                    "Logout disables common account actions.");
            }
            finally
            {
                shell.Detach();
            }

            return Task.CompletedTask;
        }, record);

        await RunCaseAsync("INVMGR-03: Granular IInventoryAuthorizationProvider denies Medicine/Category writes while allowing Inventory/Batch/Stock/Expiry/Receiving", () =>
        {
            (AuthorizationService auth, SessionService session) = CreateInMemoryAuth(41, SystemRoleNames.InventoryManager, "inv_mgr_adapter");
            PurchasingSessionAuthorizationAdapter adapter = new(auth, session);

            TestAssert.True(adapter.IsAuthenticated && adapter.CurrentUserId == 41, "Adapter resolves authenticated user.");
            TestAssert.True(!adapter.CanManageMedicines, "Adapter denies ManageMedicines for Inventory Manager.");
            TestAssert.True(!adapter.CanManageCategories, "Adapter denies ManageCategories for Inventory Manager.");
            TestAssert.True(adapter.CanManageInventory, "Adapter grants ManageInventory.");
            TestAssert.True(adapter.CanAdjustStock, "Adapter grants AdjustStock.");
            TestAssert.True(adapter.CanManageExpiry, "Adapter grants ManageExpiry.");
            TestAssert.True(adapter.CanReceiveStock, "Adapter grants ReceiveStock.");

            // RoleBasedInventoryAuthorizationProvider matches identical boundaries
            RoleBasedInventoryAuthorizationProvider roleProvider = new(true, 41, SystemRoleNames.InventoryManager);
            TestAssert.True(!roleProvider.CanManageMedicines && !roleProvider.CanManageCategories, "RoleBased denies medicine/category master writes.");
            TestAssert.True(roleProvider.CanManageInventory && roleProvider.CanAdjustStock && roleProvider.CanManageExpiry && roleProvider.CanReceiveStock,
                "RoleBased grants inventory/stock/expiry/receive.");

            // Existing Cashier still denied everything
            RoleBasedInventoryAuthorizationProvider cashierProvider = new(true, 3, SystemRoleNames.Cashier);
            TestAssert.True(!cashierProvider.CanManageMedicines && !cashierProvider.CanManageInventory && !cashierProvider.CanAdjustStock && !cashierProvider.CanReceiveStock,
                "Cashier remains denied on all inventory write operations.");

            return Task.CompletedTask;
        }, record);

        await RunCaseAsync("INVMGR-04: MedicineCatalogViewModel & CategoryManagementViewModel enforce read-only mode for Inventory Manager", () =>
        {
            (AuthorizationService auth, SessionService session) = CreateInMemoryAuth(42, SystemRoleNames.InventoryManager, "inv_mgr_ro");
            PurchasingSessionAuthorizationAdapter adapter = new(auth, session);

            MediCarePharmacy.ViewModels.Inventory.MedicinesViewModel medsVm = new(adapter);
            TestAssert.True(!medsVm.CatalogViewModel.CanManageMedicines && medsVm.CatalogViewModel.IsReadOnlyMode,
                "Medicines screen opens strictly read-only for Inventory Manager.");
            TestAssert.True(!medsVm.CategoriesViewModel.CanManageCategories,
                "Categories screen denies add/edit/delete for Inventory Manager.");

            MediCarePharmacy.ViewModels.Inventory.InventoryViewModel invVm = new(adapter);
            TestAssert.True(invVm.OverviewViewModel.CanAdjustStock, "Inventory overview enables stock adjustments.");
            TestAssert.True(invVm.BatchStockViewModel.CanManageBatches && invVm.BatchStockViewModel.CanAdjustStock,
                "Batch management enables batch editing & adjustments.");
            TestAssert.True(invVm.AlertsViewModel.CanDisposeStock, "Expiry alerts enables authorized disposal.");
            return Task.CompletedTask;
        }, record);
    }

    public static async Task RunIntegrationTestsAsync(Action<string, bool, string> record)
    {
        if (string.Equals(IsolatedDatabaseName, DatabaseConfiguration.DefaultDatabase, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to run integration tests against the shared database.");
        }

        string? password = DatabaseConfiguration.ResolveEnvironmentVariable(DatabaseConfiguration.DefaultPasswordEnvironmentVariable);
        if (string.IsNullOrEmpty(password))
        {
            record("INVMGR-INT-00: Isolated MySQL setup", false, "MEDICARE_DB_PASSWORD environment variable is not set.");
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
            PasswordHasher hasher = new(iterations: 100_000);

            // Provision initial Administrator via real AdministratorSetupService
            AdministratorSetupService setupSvc = new(
                new MySqlProvisioningStore(
                    db,
                    new MediCarePharmacy.Repositories.Auth.AuthRepository(db),
                    new MediCarePharmacy.Repositories.Admin.UserRepository(db),
                    new MediCarePharmacy.Repositories.Admin.RoleRepository(db)),
                hasher,
                new PasswordValidator());
            AdministratorSetupResult adminSetup = await setupSvc.ProvisionFirstAdministratorAsync(new AdministratorSetupRequest
            {
                FullName = "Integration Admin",
                Username = "invmgr_int_admin",
                Email = "invmgr.admin@example.local",
                Phone = "0770000401",
                Password = "Admin-Passphrase!2026",
                ConfirmPassword = "Admin-Passphrase!2026"
            });
            TestAssert.True(adminSetup.IsSuccess && adminSetup.CreatedUser is not null, "Admin bootstrapped.");

            SessionService adminSession = new();
            AuthenticationService adminLoginSvc = new(
                new MediCarePharmacy.Repositories.Auth.AuthRepository(db),
                new MediCarePharmacy.Repositories.Admin.RoleRepository(db),
                hasher,
                adminSession);
            AuthenticationResult adminAuthRes = await adminLoginSvc.AuthenticateAsync("invmgr_int_admin", "Admin-Passphrase!2026");
            TestAssert.True(adminAuthRes.IsSuccess, "Admin authenticated.");
            AuthorizationService adminAuth = new(adminSession, adminSession, new DatabaseAccountStatusRevalidator(db));
            UserManagementService userMgmtSvc = new(db, adminAuth);

            uint invMgrRoleId = 0;
            uint invMgrUserId = 0;

            await RunCaseAsync("INVMGR-INT-01: Idempotent 04 migration + UserManagement assigns Inventory Manager to new & existing users", async () =>
            {
                // Verify exactly 4 active roles including Inventory Manager (after running migration twice!)
                IReadOnlyList<Role> roles = await userMgmtSvc.GetActiveRolesAsync();
                TestAssert.Equal(4, roles.Count, "Exactly 4 active system roles exist after repeated idempotent migration.");
                Role invRole = roles.Single(r => r.RoleName == SystemRoleNames.InventoryManager);
                TestAssert.Equal("Manages inventory, suppliers and purchases.", invRole.Description, "Inventory Manager description matches migration and fits VARCHAR(255).");
                invMgrRoleId = invRole.RoleId;

                // Create new user directly with Inventory Manager role
                UserOperationResult createRes = await userMgmtSvc.CreateUserAsync(new CreateUserRequest
                {
                    FullName = "Nimal Inventory Lead",
                    Username = "nimal_invmgr",
                    Email = "nimal.invmgr@example.local",
                    Phone = "0770000402",
                    RoleId = invMgrRoleId,
                    Password = "Inventory-Manager!2026",
                    ConfirmPassword = "Inventory-Manager!2026",
                    IsActive = true
                });
                TestAssert.True(createRes.IsSuccess && createRes.User is not null, $"Create Inventory Manager failed: {createRes.Message}");
                TestAssert.Equal(SystemRoleNames.InventoryManager, createRes.User!.RoleName, "Assigned role is Inventory Manager.");
                invMgrUserId = createRes.User.UserId;

                // Create a Cashier, then reassign them to Inventory Manager via UpdateUserAsync
                Role cashierRole = roles.Single(r => r.RoleName == SystemRoleNames.Cashier);
                UserOperationResult createCashier = await userMgmtSvc.CreateUserAsync(new CreateUserRequest
                {
                    FullName = "Kasun Staff",
                    Username = "kasun_promoted",
                    Email = "kasun.p@example.local",
                    Phone = "0770000403",
                    RoleId = cashierRole.RoleId,
                    Password = "Staff-Passphrase!2026",
                    ConfirmPassword = "Staff-Passphrase!2026",
                    IsActive = true
                });
                TestAssert.True(createCashier.IsSuccess && createCashier.User is not null, "Created Cashier user.");

                UserOperationResult reassignRes = await userMgmtSvc.UpdateUserAsync(new EditUserRequest
                {
                    UserId = createCashier.User!.UserId,
                    Username = "kasun_promoted",
                    FullName = "Kasun Staff",
                    Email = "kasun.p@example.local",
                    Phone = "0770000403",
                    RoleId = invMgrRoleId,
                    IsActive = true
                });
                TestAssert.True(reassignRes.IsSuccess && reassignRes.User is not null && reassignRes.User.RoleName == SystemRoleNames.InventoryManager,
                    $"Admin can reassign an existing user to Inventory Manager (actual: {reassignRes.FailureReason} - {reassignRes.Message}).");

                // Self-role-change still blocked for Admin with explicit SelfActionForbidden reason
                UserOperationResult selfRoleChange = await userMgmtSvc.UpdateUserAsync(new EditUserRequest
                {
                    UserId = adminSetup.CreatedUser!.UserId,
                    Username = "invmgr_int_admin",
                    FullName = "Integration Admin",
                    Email = "invmgr.admin@example.local",
                    Phone = "0770000401",
                    RoleId = invMgrRoleId,
                    IsActive = true
                });
                TestAssert.True(!selfRoleChange.IsSuccess && selfRoleChange.FailureReason == UserOperationFailureReason.SelfActionForbidden,
                    $"Users must not be permitted to change their own role (actual: {selfRoleChange.FailureReason} - {selfRoleChange.Message}).");
            }, record);

            // Authenticate as the real Inventory Manager user in MySQL
            SessionService invSession = new();
            AuthenticationService invLoginSvc = new(
                new MediCarePharmacy.Repositories.Auth.AuthRepository(db),
                new MediCarePharmacy.Repositories.Admin.RoleRepository(db),
                hasher,
                invSession);
            AuthenticationResult invAuthRes = await invLoginSvc.AuthenticateAsync("nimal_invmgr", "Inventory-Manager!2026");
            TestAssert.True(invAuthRes.IsSuccess && invSession.HasValidSession() && invSession.RoleName == SystemRoleNames.InventoryManager,
                "Inventory Manager authenticates cleanly via AuthenticationService.");
            AuthorizationService invAuth = new(invSession, invSession, new DatabaseAccountStatusRevalidator(db));
            PurchasingSessionAuthorizationAdapter invAdapter = new(invAuth, invSession);

            MedicineRepository medRepo = new(db);
            MedicineCategoryRepository catRepo = new(db);
            MedicineBatchRepository batchRepo = new(db);
            StockMovementRepository moveRepo = new(db);
            InventoryReportRepository invReportRepo = new(db);

            MedicineService medSvc = new(medRepo, catRepo, invAdapter);
            MedicineCategoryService catSvc = new(catRepo, invAdapter);
            MedicineBatchService batchSvc = new(batchRepo, invAdapter);
            InventoryStockService stockSvc = new(db, batchRepo, moveRepo, invAdapter);
            InventoryReportService invReportSvc = new(invReportRepo, moveRepo);

            SupplierService supplierSvc = new(new SupplierRepository(db), invAuth, new PendingOperationTracker());
            PurchaseService purchaseSvc = new(db, new PurchaseRepository(db), stockSvc, invAuth, invSession, new PendingOperationTracker());
            PurchaseReportService purchaseReportSvc = new(new PurchaseReportRepository(db), invAuth);

            await RunCaseAsync("INVMGR-INT-02: Inventory Manager executes authorized Supplier, Purchase/Receive, Batch, Stock Adjustment, Expiry & Reports with 0-variance", async () =>
            {
                // 1) Medicine lookup (read-only) succeeds
                IReadOnlyList<MedicineLookupItem> meds = await medSvc.SearchActiveMedicinesAsync("Paracetamol");
                TestAssert.True(meds.Count >= 1, "Inventory Manager can look up active medicines.");

                // 2) Supplier create succeeds
                uint newSupplierId = await supplierSvc.CreateAsync(new SupplierCreateRequest(
                    "SUP-INVMGR", "Inventory Manager Pharma Supply", "Desk", "011-999-8877", "invsup@example.local", "Colombo 07"));
                TestAssert.True(newSupplierId > 0, "Inventory Manager can create suppliers.");

                // 3) Purchase & automatic stock receiving (PURCHASE_IN) succeeds
                PurchaseReceiptResult po = await purchaseSvc.RecordAndReceivePurchaseAsync(new PurchaseCreateRequest(
                    SupplierId: newSupplierId,
                    SupplierInvoiceNumber: "INV-IM-001",
                    PurchaseDate: DateTime.Today,
                    DiscountAmount: 0m,
                    Notes: "Received by Inventory Manager",
                    Items:
                    [
                        new PurchaseLineRequest(8, "VTC-INVMGR-01", DateOnly.FromDateTime(DateTime.Today.AddDays(-5)),
                            DateOnly.FromDateTime(DateTime.Today.AddDays(180)), 20, 9.00m, 16.00m)
                    ]));
                TestAssert.True(po.PurchaseId > 0 && po.CreatedBatchIds.Count == 1, "Inventory Manager can record & receive purchases.");
                uint newBatchId = po.CreatedBatchIds[0];

                // 4) Batch selling price update succeeds
                await batchSvc.UpdateBatchAsync(new BatchEditRequest(newBatchId, 16.50m, true, null, DateOnly.FromDateTime(DateTime.Today.AddDays(180)), UpdateDates: false));
                BatchDetailItem? updatedBatch = await batchSvc.GetBatchDetailAsync(newBatchId);
                TestAssert.Equal(16.50m, updatedBatch!.Batch.SellingPrice, "Inventory Manager can update permissible batch selling price.");

                // 5) Authorized stock adjustment succeeds
                await stockSvc.AdjustStockAsync(new StockAdjustmentRequest(newBatchId, StockMovementType.AdjustmentIn, 5, invMgrUserId, "Stock count surplus verified"));
                TestAssert.Equal(25, (await batchSvc.GetBatchDetailAsync(newBatchId))!.Batch.AvailableQuantity, "Stock adjusted from 20 -> 25.");

                // 6) Authorized expired batch disposal succeeds (CTZ-2024-EXP seeded expired batch)
                IReadOnlyList<BatchExpiryAlertItem> expired = await invReportSvc.GetExpiredBatchesAsync();
                BatchExpiryAlertItem targetExpired = expired.First(b => b.CanDispose);
                await stockSvc.WriteOffExpiredBatchAsync(targetExpired.BatchId, invMgrUserId, "Expired disposal by Inventory Manager", deactivateBatch: true);

                // 7) Inventory & Purchase reports succeed + 0-variance ledger reconciliation
                IReadOnlyList<StockReconciliationItem> recon = await invReportSvc.GetLedgerReconciliationAsync();
                TestAssert.Equal(0, recon.Count(r => !r.IsReconciled), "Zero variance across all stock movements.");

                PurchaseExpenditureSummary prSummary = await purchaseReportSvc.GetExpenditureSummaryAsync(new PurchaseReportFilter());
                TestAssert.True(prSummary.PurchaseCount >= 1 && prSummary.NetPurchaseExpenditureLkr >= 180.00m,
                    "Inventory Manager can view Purchase Reports.");
            }, record);

            await RunCaseAsync("INVMGR-INT-03: Inventory Manager DENIED Medicine/Category writes, Sales, Customers, Financial Reports & User Admin", async () =>
            {
                // 1) Medicine create denied
                await CatchAsync<UnauthorizedAccessException>(() => medSvc.CreateAsync(new Medicine
                {
                    MedicineCode = "MED-DENY-1", CategoryId = 1, GenericName = "Test", BrandName = "TestBrand",
                    DosageStrength = "10 mg", DosageForm = "Tablet", UnitOfMeasure = "Tablet", ReorderLevel = 10, IsActive = true
                }), "Inventory Manager must be denied MedicineService.CreateAsync.");

                // 2) Category create denied
                await CatchAsync<UnauthorizedAccessException>(() => catSvc.CreateAsync(new MedicineCategory
                {
                    CategoryName = "Blocked Category", Description = "Should fail", IsActive = true
                }), "Inventory Manager must be denied MedicineCategoryService.CreateAsync.");

                // 3) POS Sales denied
                SaleService saleSvc = new(db, new SaleRepository(db), new CustomerRepository(db), medSvc, stockSvc, invAuth, invSession, new PendingOperationTracker(), SettingsService.Shared);
                await CatchAsync<AuthorizationDeniedException>(() => saleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    null, 0m, null, [new SaleCartItemRequest(8, 1, 0m)], [new PaymentSettlementRequest(PaymentMethod.Cash, 16.50m, 20.00m)])),
                    "Inventory Manager must be denied ProcessSaleAsync.");

                // 4) Customer management denied
                CustomerService custSvc = new(new CustomerRepository(db), invAuth, new PendingOperationTracker());
                await CatchAsync<AuthorizationDeniedException>(() => custSvc.CreateAsync(new CustomerCreateRequest("Blocked Customer", null, null, null)),
                    "Inventory Manager must be denied CustomerService.CreateAsync.");

                // 5) Financial reports denied
                SalesReportService finSvc = new(new SalesReportRepository(db), invAuth, invSession);
                await CatchAsync<AuthorizationDeniedException>(() => finSvc.GetFinancialSummaryAsync(new SalesReportFilter()),
                    "Inventory Manager must be denied Financial Reports.");

                // 6) User administration denied
                UserManagementService invUserMgmt = new(db, invAuth);
                UserListResult listRes = await invUserMgmt.LoadUsersAsync();
                TestAssert.True(!listRes.IsSuccess && listRes.FailureReason == UserOperationFailureReason.Unauthorized,
                    "Inventory Manager must be denied User Management.");

                // Silence unused variable warning check
                TestAssert.True(invMgrUserId > 0, "Inventory Manager ID valid.");
            }, record);
        }
        finally
        {
            await DropIsolatedDatabaseAsync(baseConfig, password);
        }
    }

    private static void AssertExactSidebar(
        MainViewModel shell,
        IAuthorizationService auth,
        INavigationService nav,
        NavigationKey[] expectedKeys,
        string roleLabel)
    {
        NavigationKey[] actualKeys = shell.NavigationItems.Select(i => i.Key).ToArray();
        TestAssert.Equal(expectedKeys.Length, actualKeys.Length,
            $"{roleLabel} sidebar item count mismatch (expected: {string.Join(", ", expectedKeys)}; actual: {string.Join(", ", actualKeys)}).");

        for (int i = 0; i < expectedKeys.Length; i++)
        {
            TestAssert.Equal(expectedKeys[i], actualKeys[i], $"{roleLabel} sidebar order mismatch at index {i}.");
            TestAssert.True(auth.CanAccessNavigation(expectedKeys[i]), $"{roleLabel} must access {expectedKeys[i]}.");
            TestAssert.True(shell.NavigateCommand.CanExecute(expectedKeys[i]), $"{roleLabel} NavigateCommand must allow {expectedKeys[i]}.");
        }

        NavigationKey[] allSidebarKeys =
        [
            NavigationKey.Dashboard, NavigationKey.Medicines, NavigationKey.Inventory,
            NavigationKey.Suppliers, NavigationKey.Purchases, NavigationKey.SalesPos,
            NavigationKey.Customers, NavigationKey.Users, NavigationKey.Reports, NavigationKey.Settings
        ];

        HashSet<NavigationKey> allowedSet = new(expectedKeys);
        foreach (NavigationKey key in allSidebarKeys.Where(k => !allowedSet.Contains(k)))
        {
            TestAssert.True(!auth.CanAccessNavigation(key), $"{roleLabel} must NOT access {key}.");
            TestAssert.True(!shell.NavigateCommand.CanExecute(key), $"{roleLabel} NavigateCommand must disable {key}.");

            bool threw = false;
            try { nav.NavigateTo(key); }
            catch (AuthorizationDeniedException) { threw = true; }
            TestAssert.True(threw, $"{roleLabel} direct NavigateTo({key}) must throw AuthorizationDeniedException.");

            NavigationKey? beforeKey = nav.CurrentKey;
            shell.NavigateCommand.Execute(key);
            TestAssert.Equal(beforeKey, nav.CurrentKey, $"{roleLabel} unauthorized NavigateCommand({key}) must not navigate.");
        }
    }

    private static (AuthorizationService Auth, SessionService Session) CreateInMemoryAuth(uint userId, string roleName, string username)
    {
        SessionService session = new();
        User user = new()
        {
            UserId = userId,
            RoleId = 4,
            RoleName = roleName,
            IsRoleActive = true,
            Username = username,
            FullName = $"Test {roleName}",
            IsActive = true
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
        // Run migration 04 BEFORE seed data (so it performs a real strict-mode INSERT on an existing DB)
        // and run it a second time to verify idempotency, then run 02_seed_data.sql.
        string migration = RewriteDb(await File.ReadAllTextAsync(migrationSqlPath));
        await ExecuteScriptAsync(conn, migration);
        await ExecuteScriptAsync(conn, migration);
        await ExecuteScriptAsync(conn, RewriteDb(await File.ReadAllTextAsync(seedSqlPath)));
        // Re-run migration 04 after seed data as well to confirm full idempotency
        await ExecuteScriptAsync(conn, migration);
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
        if (cur.Length > 0)
        {
            string stmt = cur.ToString().Trim();
            if (!stmt.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase))
            {
                await ExecuteNonQueryAsync(conn, stmt);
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
}
