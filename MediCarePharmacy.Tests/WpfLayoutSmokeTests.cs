using System.Windows;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Navigation;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Contracts;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.ViewModels;
using MediCarePharmacy.ViewModels.Dashboard;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.ViewModels.Reports;
using MediCarePharmacy.ViewModels.Sales;
using MediCarePharmacy.Views;
using MediCarePharmacy.Views.Dashboard;
using MediCarePharmacy.Views.Inventory;
using MediCarePharmacy.Views.Inventory.Dialogs;
using MediCarePharmacy.Views.Inventory.SubViews;
using MediCarePharmacy.Views.Purchasing;
using MediCarePharmacy.Views.Purchasing.Dialogs;
using MediCarePharmacy.Views.Purchasing.SubViews;
using MediCarePharmacy.Views.Reports;
using MediCarePharmacy.Views.Sales;
using MediCarePharmacy.Views.Sales.Dialogs;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Headless WPF STA layout and binding checks across minimum (1024x680) and standard (1440x900) sizes.
/// </summary>
internal static class WpfLayoutSmokeTests
{
    public static void RunAll(Action<string, bool, string> record)
    {
        RunCase("UI-01: Shell navigation & window resize (1024x680 and 1440x900)", () =>
        {
            App app = new();
            app.InitializeComponent();

            // Verify Member 1's unauthenticated MainWindow guard blocks opening without a session
            SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            bool blockedWithoutSession = false;
            try
            {
                _ = new MainWindow();
            }
            catch (InvalidOperationException)
            {
                blockedWithoutSession = true;
            }
            TestAssert.True(blockedWithoutSession, "MainWindow should require an authenticated session.");

            // Initialize a test Pharmacist session for shell layout & Member 2 route verification
            ((ISessionInitializer)SessionService.Shared).InitializeSession(new User
            {
                UserId = 100,
                RoleId = 2,
                RoleName = SystemRoleNames.Pharmacist,
                IsRoleActive = true,
                Username = "ui_smoke_pharmacist",
                FullName = "UI Smoke Pharmacist",
                IsActive = true
            }, DateTime.UtcNow);

            try
            {
                MainWindow mainWindow = new();
                MainViewModel shellVm = (MainViewModel)mainWindow.DataContext;

                foreach (Size size in new[] { new Size(1024, 680), new Size(1440, 900) })
                {
                    mainWindow.Measure(size);
                    mainWindow.Arrange(new Rect(size));
                }

                foreach (NavigationKey key in new[] { NavigationKey.Medicines, NavigationKey.Inventory, NavigationKey.Reports })
                {
                    shellVm.NavigateCommand.Execute(key);
                    TestAssert.True(shellVm.CurrentViewModel is not null, $"Navigation to {key} failed.");
                }

                shellVm.Detach();
            }
            finally
            {
                SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            }
        }, record);

        RunCase("UI-02: All Member 02 views, sub-tabs, and 4 modal dialogs measure cleanly", () =>
        {
            MedicinesView medView = new();
            MedicinesViewModel medVm = new();
            medView.DataContext = medVm;
            foreach (string tab in new[] { "Catalog", "Categories" })
            {
                medVm.SelectSectionCommand.Execute(tab);
                medView.Measure(new Size(740, 560)); // Exact 1024px minimum content width
                medView.Measure(new Size(1160, 760));
            }

            InventoryView invView = new();
            InventoryViewModel invVm = new();
            invView.DataContext = invVm;
            foreach (string tab in new[] { "Overview", "Batches", "Alerts", "Movements", "Reports" })
            {
                invVm.SelectSectionCommand.Execute(tab);
                invView.Measure(new Size(740, 560));
                invView.Measure(new Size(1160, 760));
            }

            ReportsView reportsView = new();
            ReportsViewModel reportsVm = new();
            reportsView.DataContext = reportsVm;
            foreach (string sec in new[] { "Inventory", "Purchasing", "Financial" })
            {
                reportsVm.SelectReportSectionCommand.Execute(sec);
                reportsView.Measure(new Size(740, 560));
            }

            // Verify all 4 modal dialogs instantiate and measure cleanly
            DatabaseConnection db = new();
            IInventoryAuthorizationProvider deny = new DefaultDenyInventoryAuthorizationProvider();
            MedicineCategoryRepository catRepo = new(db);
            MedicineRepository medRepo = new(db);
            MedicineBatchRepository batchRepo = new(db);
            StockMovementRepository movRepo = new(db);
            MedicineService medSvc = new(medRepo, catRepo, deny);
            MedicineCategoryService catSvc = new(catRepo, deny);
            MedicineBatchService batchSvc = new(batchRepo, deny);
            InventoryStockService stockSvc = new(db, batchRepo, movRepo, deny);

            MedicineCategory sampleCat = new() { CategoryId = 1, CategoryName = "Analgesics", IsActive = true };
            BatchInventoryItem sampleBatch = new(1, 1, "MED-1", "Gen", "Brand", "500mg", "Tab", true, 1, "Sup", null, null, "B-1",
                DateOnly.FromDateTime(DateTime.Today.AddDays(-30)), DateOnly.FromDateTime(DateTime.Today.AddDays(90)), 90, 5m, 8m, 100, 50, true);
            BatchDetailItem sampleDetail = new(sampleBatch, null, false, 1, DateTime.Now, DateTime.Now);

            new MedicineFormDialog(new MedicineFormViewModel(medSvc, new[] { sampleCat }, MedicineFormMode.Add)).Measure(new Size(680, 640));
            new CategoryFormDialog(new CategoryFormViewModel(catSvc, CategoryFormMode.Add)).Measure(new Size(520, 440));
            new BatchDetailsDialog(new BatchDetailsViewModel(batchSvc, sampleDetail, BatchDialogMode.View)).Measure(new Size(660, 630));
            new StockAdjustmentDialog(new StockAdjustmentViewModel(stockSvc, new DialogService(), deny, sampleBatch)).Measure(new Size(560, 560));
        }, record);

        RunCase("UI-03: Member 03 SuppliersView, NavigationKey.Suppliers, and Supplier dialogs measure cleanly", () =>
        {
            ((ISessionInitializer)SessionService.Shared).InitializeSession(new User
            {
                UserId = 101,
                RoleId = 4,
                RoleName = SystemRoleNames.InventoryManager,
                IsRoleActive = true,
                Username = "ui_sup_invmgr",
                FullName = "UI Supplier Inventory Manager",
                IsActive = true
            }, DateTime.UtcNow);

            try
            {
                INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(AuthorizationService.Shared);
                nav.NavigateTo(NavigationKey.Suppliers);
                TestAssert.True(nav.CurrentViewModel is SuppliersViewModel, "NavigationKey.Suppliers must resolve to SuppliersViewModel.");

                SuppliersView suppliersView = new()
                {
                    DataContext = new SuppliersViewModel()
                };
                foreach (Size size in new[] { new Size(740, 560), new Size(1160, 760) })
                {
                    suppliersView.Measure(size);
                    suppliersView.Arrange(new Rect(size));
                }

                DatabaseConnection db = new();
                SupplierService supplierService = new(new SupplierRepository(db), AuthorizationService.Shared, PendingOperationTracker.Shared);

                Supplier sampleSupplier = new()
                {
                    SupplierId = 1,
                    SupplierCode = "SUP-LONG-001",
                    SupplierName = "Very Long Pharmaceutical Distributor Name With Unicode (සෙරන්ඩිබ් ඖෂධ) For Layout Wrapping Verification",
                    ContactPerson = "Procurement & Logistics Desk Lead",
                    Phone = "+94 11 234 5678",
                    Email = "procurement.department@verylongpharmacydistributor.example.com",
                    Address = "No. 450/A, Long Industrial Boulevard,\nColombo 10, Sri Lanka",
                    IsActive = true,
                    CreatedAt = DateTime.Now.AddDays(-10),
                    UpdatedAt = DateTime.Now
                };

                SupplierFormDialog addDialog = new(new SupplierFormViewModel(supplierService, SupplierFormMode.Add));
                addDialog.Measure(new Size(620, 590));
                addDialog.Arrange(new Rect(new Size(620, 590)));

                SupplierFormDialog editDialog = new(new SupplierFormViewModel(supplierService, SupplierFormMode.Edit, sampleSupplier));
                editDialog.Measure(new Size(620, 590));
                editDialog.Arrange(new Rect(new Size(620, 590)));

                SupplierPurchaseSummaryDto summary = new(1, sampleSupplier.SupplierCode, sampleSupplier.SupplierName, true, 1, 25000m, DateTime.Today, 2);
                IReadOnlyList<PurchaseListItem> history =
                [
                    new(10, "PO-2026-000010", 1, sampleSupplier.SupplierCode, sampleSupplier.SupplierName, "INV-900", DateTime.Today, 3, 150, 26000m, 1000m, 25000m, PurchaseStatus.Received, "ui_sup_pharmacist"),
                    new(11, "PO-2026-000011", 1, sampleSupplier.SupplierCode, sampleSupplier.SupplierName, null, DateTime.Today, 1, 20, 3000m, 0m, 3000m, PurchaseStatus.Pending, "ui_sup_pharmacist")
                ];

                SupplierDetailsDialog detailsDialog = new(new SupplierDetailsViewModel(new SupplierDetailsDto(sampleSupplier, summary), history));
                detailsDialog.Measure(new Size(780, 630));
                detailsDialog.Arrange(new Rect(new Size(780, 630)));

                SupplierDetailsDialog emptyDetailsDialog = new(new SupplierDetailsViewModel(
                    new SupplierDetailsDto(sampleSupplier, summary with { ReceivedPurchaseCount = 0, TotalExpenditureLkr = 0m, LastPurchaseDate = null, TotalPurchaseCount = 0 }),
                    Array.Empty<PurchaseListItem>()));
                emptyDetailsDialog.Measure(new Size(780, 630));
                emptyDetailsDialog.Arrange(new Rect(new Size(780, 630)));
            }
            finally
            {
                SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            }
        }, record);

        RunCase("UI-04: Member 03 PurchasesView, NavigationKey.Purchases, and PurchaseEntryView measure cleanly", () =>
        {
            ((ISessionInitializer)SessionService.Shared).InitializeSession(new User
            {
                UserId = 102,
                RoleId = 4,
                RoleName = SystemRoleNames.InventoryManager,
                IsRoleActive = true,
                Username = "ui_pur_invmgr",
                FullName = "UI Purchase Inventory Manager",
                IsActive = true
            }, DateTime.UtcNow);

            try
            {
                INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(AuthorizationService.Shared);
                nav.NavigateTo(NavigationKey.Purchases);
                TestAssert.True(nav.CurrentViewModel is PurchasesViewModel, "NavigationKey.Purchases must resolve to PurchasesViewModel.");

                AuthorizationService auth = new(SessionService.Shared, SessionService.Shared, new SmokeAccountRevalidator(SessionService.Shared));
                SmokeDialogService dialog = new();
                SmokeSupplierLookup supplierLookup = new();
                SmokeMedicineLookup medicineLookup = new();

                PurchasesViewModel purchasesVm = new(
                    supplierLookup,
                    medicineLookup,
                    auth,
                    dialog,
                    searchDebounceDelay: TimeSpan.Zero);

                PurchasesView purchasesView = new() { DataContext = purchasesVm };
                foreach (Size size in new[] { new Size(740, 560), new Size(1160, 760) })
                {
                    purchasesView.Measure(size);
                    purchasesView.Arrange(new Rect(size));
                }

                // Open Purchase Entry, load lookups, add/edit/remove items, verify totals & disabled receive button
                purchasesVm.OpenNewPurchaseAsync().GetAwaiter().GetResult();
                TestAssert.True(purchasesVm.IsCreatingPurchase, "Purchase entry sub-view should open.");
                TestAssert.True(!purchasesVm.PurchaseEntry.RecordAndReceivePurchaseCommand.CanExecute(null),
                    "Record & Receive Purchase button must remain disabled in Prompt 03.");

                PurchaseEntryViewModel entryVm = purchasesVm.PurchaseEntry;
                entryVm.SelectedSupplier = entryVm.AvailableSuppliers[0];
                entryVm.SelectedMedicine = entryVm.MedicineSearchResults[0];
                entryVm.BatchNumber = "UI-BATCH-01";
                entryVm.ExpiryDate = DateTime.Today.AddMonths(6);
                entryVm.Quantity = "10";
                entryVm.UnitPurchasePrice = "100.00";
                entryVm.UnitSellingPrice = "140.00";
                TestAssert.True(entryVm.AddPurchaseItem(), "Adding purchase item in UI smoke test should succeed.");
                TestAssert.Equal("LKR 1,000.00", entryVm.GrandTotalDisplay, "LKR grand total formatted cleanly.");

                // Edit line and verify layout with populated DataGrid at minimum 740px and standard 1160px widths
                entryVm.BeginEditPurchaseItem(entryVm.PurchaseItems[0]);
                entryVm.Quantity = "12";
                TestAssert.True(entryVm.UpdatePurchaseItem(), "Editing purchase item in UI smoke test should succeed.");
                TestAssert.Equal("LKR 1,200.00", entryVm.GrandTotalDisplay, "Updated LKR total reflected.");

                foreach (Size size in new[] { new Size(740, 560), new Size(1160, 760) })
                {
                    purchasesView.Measure(size);
                    purchasesView.Arrange(new Rect(size));
                }

                PurchaseEntryView standaloneEntry = new() { DataContext = entryVm };
                standaloneEntry.Measure(new Size(740, 560));
                standaloneEntry.Arrange(new Rect(new Size(740, 560)));

                // Verify PurchaseReceiptDialog instantiates and measures cleanly
                PurchaseReceiptResult sampleReceipt = new(
                    PurchaseId: 10,
                    PurchaseNumber: "PO-20261218-AABBCCDDEE",
                    Status: PurchaseStatus.Received,
                    LineCount: 2,
                    TotalUnitsReceived: 15,
                    SubtotalAmountLkr: 2250.00m,
                    DiscountAmountLkr: 250.00m,
                    TotalAmountLkr: 2000.00m,
                    CreatedBatchIds: [101u, 102u],
                    SupplierId: 1,
                    SupplierName: "Lanka Pharma Distributors (Pvt) Ltd",
                    PurchaseDate: DateTime.Today,
                    SupplierInvoiceNumber: "SINV-2026-01",
                    RecordedByDisplayName: "UI Purchase Pharmacist");
                PurchaseReceiptDialog receiptDialog = new(new PurchaseReceiptViewModel(sampleReceipt, SupportedDateFormats.IsoDate));
                receiptDialog.Measure(new Size(540, 580));
                receiptDialog.Arrange(new Rect(new Size(540, 580)));

                // Verify PurchaseDetailsDialog instantiates and measures cleanly (including inactive supplier/medicine metadata)
                PurchaseDetailsDto sampleDetails = new(
                    PurchaseId: 10,
                    PurchaseNumber: "PO-20261218-AABBCCDDEE",
                    SupplierId: 1,
                    SupplierCode: "SUP-01",
                    SupplierName: "Lanka Pharma Distributors (Pvt) Ltd",
                    RecordedByUserId: 102,
                    RecordedByUsername: "ui_pur_pharmacist",
                    RecordedByFullName: "UI Purchase Pharmacist",
                    SupplierInvoiceNumber: "SINV-2026-01",
                    PurchaseDate: DateTime.Today,
                    SubtotalAmountLkr: 2250.00m,
                    DiscountAmountLkr: 250.00m,
                    TotalAmountLkr: 2000.00m,
                    Status: PurchaseStatus.Received,
                    Notes: "Delivered in cold-chain containers.",
                    CreatedAt: DateTime.Now,
                    UpdatedAt: DateTime.Now,
                    Items:
                    [
                        new PurchaseLineDetailsDto(
                            1, 10, 1, "MED-01", "Paracetamol", "Panadol", "500mg", "Tablet", "UI-BATCH-01",
                            DateOnly.FromDateTime(DateTime.Today.AddMonths(-1)), DateOnly.FromDateTime(DateTime.Today.AddMonths(12)),
                            10, 100.00m, 150.00m, 1000.00m, 501, 10, true, MedicineIsActive: true)
                    ],
                    SupplierIsActive: false,
                    SupplierContactPerson: "Nimal",
                    SupplierPhone: "011-234-5678");
                PurchaseDetailsDialog detailsDialog = new(new PurchaseDetailsViewModel(sampleDetails, SupportedDateFormats.IsoDate));
                detailsDialog.Measure(new Size(860, 640));
                detailsDialog.Arrange(new Rect(new Size(860, 640)));

                // Verify Member 03 PurchaseReportsView mounted inside ReportsView measures cleanly at 740px & 1160px
                ReportsView reportsHost = new();
                ReportsViewModel reportsVm = new();
                reportsHost.DataContext = reportsVm;
                reportsVm.SelectReportSectionCommand.Execute("Purchasing");
                foreach (Size size in new[] { new Size(740, 560), new Size(1160, 760) })
                {
                    reportsHost.Measure(size);
                    reportsHost.Arrange(new Rect(size));
                }

                // Verify DashboardView with Member 03 PurchaseDashboardWidgetView measures cleanly at 740px & 1160px
                DashboardView dashView = new() { DataContext = new DashboardViewModel(auth) };
                foreach (Size size in new[] { new Size(740, 560), new Size(1160, 760) })
                {
                    dashView.Measure(size);
                    dashView.Arrange(new Rect(size));
                }

                // Verify unsaved-change confirmation dialog on Cancel
                dialog.ConfirmResult = true;
                TestAssert.True(entryVm.CancelPurchase(), "Cancel with confirmed discard should return to overview.");
                TestAssert.True(!purchasesVm.IsCreatingPurchase, "Overview should be restored after cancel.");
            }
            finally
            {
                SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            }
        }, record);

        RunCase("UI-05: Member 04 CustomersView, NavigationKey.Customers, and Customer dialogs measure cleanly", () =>
        {
            ((ISessionInitializer)SessionService.Shared).InitializeSession(new User
            {
                UserId = 103,
                RoleId = 3,
                RoleName = SystemRoleNames.Cashier,
                IsRoleActive = true,
                Username = "ui_cust_cashier",
                FullName = "UI Customer Cashier",
                IsActive = true
            }, DateTime.UtcNow);

            try
            {
                INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(AuthorizationService.Shared);
                nav.NavigateTo(NavigationKey.Customers);
                TestAssert.True(nav.CurrentViewModel is CustomersViewModel, "NavigationKey.Customers must resolve to CustomersViewModel.");

                CustomersView customersView = new()
                {
                    DataContext = new CustomersViewModel()
                };
                foreach (Size size in new[] { new Size(740, 560), new Size(1160, 760) })
                {
                    customersView.Measure(size);
                    customersView.Arrange(new Rect(size));
                }

                DatabaseConnection db = new();
                CustomerService customerService = new(new CustomerRepository(db), AuthorizationService.Shared, PendingOperationTracker.Shared);
                Customer sampleCustomer = new()
                {
                    CustomerId = 1,
                    FullName = "Nimal Jayasekara (Registered Patient)",
                    Phone = "+94 77 123 4567",
                    Email = "nimal.jayasekara@example.com",
                    Address = "No. 25, Main Street, Colombo 05",
                    IsActive = true,
                    CreatedAt = DateTime.Now.AddDays(-15),
                    UpdatedAt = DateTime.Now
                };

                CustomerFormDialog addDialog = new(new CustomerFormViewModel(customerService, CustomerFormMode.Add));
                addDialog.Measure(new Size(580, 560));
                addDialog.Arrange(new Rect(new Size(580, 560)));

                CustomerFormDialog editDialog = new(new CustomerFormViewModel(customerService, CustomerFormMode.Edit, sampleCustomer));
                editDialog.Measure(new Size(580, 560));
                editDialog.Arrange(new Rect(new Size(580, 560)));

                CustomerSalesSummaryDto summary = new(1, sampleCustomer.FullName, true, 1, 1250.00m, DateTime.Today, 1);
                IReadOnlyList<SaleListItem> history =
                [
                    new(10, "INV-20261218-AABBCC", 103, "ui_cust_cashier", "UI Customer Cashier", 1, sampleCustomer.FullName,
                        DateTime.Now, 2, 5, 1300.00m, 50.00m, 1250.00m, SaleStatus.Completed, "Cash")
                ];

                CustomerDetailsDialog populatedDetails = new(new CustomerDetailsViewModel(new CustomerDetailsDto(sampleCustomer, summary), history, SupportedDateFormats.IsoDate, isStoreWideHistoryVisible: false));
                populatedDetails.Measure(new Size(780, 620));
                populatedDetails.Arrange(new Rect(new Size(780, 620)));

                CustomerDetailsDialog emptyDetails = new(new CustomerDetailsViewModel(
                    new CustomerDetailsDto(sampleCustomer, summary with { CompletedSaleCount = 0, TotalSpentLkr = 0m, LastSaleDate = null, TotalSaleCount = 0 }),
                    Array.Empty<SaleListItem>()));
                emptyDetails.Measure(new Size(780, 620));
                emptyDetails.Arrange(new Rect(new Size(780, 620)));
            }
            finally
            {
                SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            }
        }, record);

        RunCase("UI-06: Member 04 SalesPosView, NavigationKey.SalesPos, and PaymentPreviewDialog measure cleanly", () =>
        {
            ((ISessionInitializer)SessionService.Shared).InitializeSession(new User
            {
                UserId = 104,
                RoleId = 2,
                RoleName = SystemRoleNames.Pharmacist,
                IsRoleActive = true,
                Username = "ui_pos_pharmacist",
                FullName = "UI POS Pharmacist",
                IsActive = true
            }, DateTime.UtcNow);

            try
            {
                INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(AuthorizationService.Shared);
                nav.NavigateTo(NavigationKey.SalesPos);
                TestAssert.True(nav.CurrentViewModel is SalesPosViewModel, "NavigationKey.SalesPos must resolve to SalesPosViewModel.");

                SalesPosViewModel posVm = (SalesPosViewModel)nav.CurrentViewModel!;
                SalesPosView posView = new() { DataContext = posVm };
                foreach (Size size in new[] { new Size(740, 560), new Size(1160, 760) })
                {
                    posView.Measure(size);
                    posView.Arrange(new Rect(size));
                }

                // Populate sample catalog & multi-batch FEFO cart item + Rx badge and verify layout at 1024x680 & 1440x900
                MedicineLookupItem sampleMed = new(1, "MED-0001", "Paracetamol", "Panadol Extra Strength", 1, "Analgesics", "500 mg", "Tablet", "Tablet", 50, true, "8900001000011", 8, true);
                posVm.CatalogMedicines.Add(new PosCatalogMedicineItem(sampleMed, 8, "LKR 7.00 – 7.50", 7.00m));
                DateOnly exp1 = DateOnly.FromDateTime(DateTime.Today.AddDays(40));
                DateOnly exp2 = DateOnly.FromDateTime(DateTime.Today.AddDays(200));
                SalesCalculationService calc = new();
                SaleLineCalculationResult lineCalc = calc.CalculateLineFromFefoSlices(
                    [
                        new FefoBatchAllocation(101, 1, "PCM-A1", exp1, 3, 3, 4.50m, 7.00m),
                        new FefoBatchAllocation(102, 1, "PCM-B2", exp2, 2, 5, 5.00m, 7.50m)
                    ], 1.00m);
                posVm.CartItems.Add(new CartItemViewModel(sampleMed, lineCalc, 8, canEditDiscount: true));

                foreach (Size size in new[] { new Size(740, 560), new Size(1160, 760) })
                {
                    posView.Measure(size);
                    posView.Arrange(new Rect(size));
                }

                SaleTotalsCalculationResult totals = calc.CalculateInvoiceTotals([lineCalc], 0m);
                PaymentPreviewDialog previewDialog = new(new PaymentPreviewViewModel(totals, "Walk-In Customer", calc));
                previewDialog.Measure(new Size(620, 640));
                previewDialog.Arrange(new Rect(new Size(620, 640)));

                // Verify InvoiceReceiptDialog + FlowDocument generation (and verify NO acquisition cost leaks)
                SaleDetailsDto sampleSaleDetails = new(
                    SaleId: 1, InvoiceNumber: "INV-20261218-AABBCCDDEE", CashierUserId: 104,
                    CashierUsername: "ui_pos_pharmacist", CashierFullName: "UI POS Pharmacist",
                    CustomerId: null, CustomerName: null, CustomerPhone: null, CustomerIsActive: null,
                    SaleDate: DateTime.Now, SubtotalAmountLkr: 35.00m, DiscountAmountLkr: 0.00m, TotalAmountLkr: 35.00m,
                    Status: SaleStatus.Completed, Notes: null, CreatedAt: DateTime.Now, UpdatedAt: DateTime.Now,
                    Items:
                    [
                        new SaleLineDetailsDto(1, 1, 101, 1, "MED-0001", "Paracetamol", "Panadol", "500 mg", "Tablet", "Tablet",
                            "PCM-A1", exp1, 3, 3.77m, 7.00m, 0.50m, 20.50m, false, true),
                        new SaleLineDetailsDto(2, 1, 102, 1, "MED-0001", "Paracetamol", "Panadol", "500 mg", "Tablet", "Tablet",
                            "PCM-B2", exp2, 2, 4.13m, 7.50m, 0.50m, 14.50m, false, true)
                    ],
                    Payments:
                    [
                        new SalePaymentDetailsDto(1, 1, PaymentMethod.Cash, 35.00m, 50.00m, 15.00m, null, PaymentStatus.Paid, DateTime.Now, 104, "ui_pos_pharmacist")
                    ]);
                SaleInvoiceDto sampleInvoice = new("MediCarePharmacy", "100 Galle Rd, Colombo", "011-234-5678", "care@medicare.lk", "LKR", sampleSaleDetails);
                InvoiceReceiptViewModel invVm = new(sampleInvoice, SupportedDateFormats.IsoDate);
                string docText = new System.Windows.Documents.TextRange(invVm.Document.ContentStart, invVm.Document.ContentEnd).Text;
                TestAssert.True(docText.Contains("INV-20261218-AABBCCDDEE") && docText.Contains("Walk-In Customer") && docText.Contains("LKR 35.00"),
                    "Invoice FlowDocument renders invoice number, customer & payable total.");
                TestAssert.True(!docText.Contains("3.77") && !docText.Contains("4.13") && !docText.Contains("Gross Profit", StringComparison.OrdinalIgnoreCase),
                    "Customer invoice never exposes acquisition cost or gross profit.");

                InvoiceReceiptDialog invoiceDialog = new(invVm);
                invoiceDialog.Measure(new Size(740, 640));
                invoiceDialog.Arrange(new Rect(new Size(740, 640)));

                posVm.Detach();
            }
            finally
            {
                SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            }
        }, record);

        RunCase("UI-07: Member 04 SalesHistoryView, SaleDetailsDialog (Admin & Cashier) & VoidSaleDialog measure cleanly", () =>
        {
            ((ISessionInitializer)SessionService.Shared).InitializeSession(new User
            {
                UserId = 105,
                RoleId = 1,
                RoleName = SystemRoleNames.Administrator,
                IsRoleActive = true,
                Username = "ui_sales_admin",
                FullName = "UI Sales Admin",
                IsActive = true
            }, DateTime.UtcNow);

            try
            {
                SalesPosViewModel posVm = new();
                SalesPosView posView = new() { DataContext = posVm };

                // Switch to Sales History tab and verify layout at 1024x680 & 1440x900
                TestAssert.True(posVm.HasSalesHistory && posVm.SalesHistory is not null, "SalesPosViewModel hosts SalesHistoryViewModel.");
                posVm.SalesHistory!.Sales.Add(new SaleHistoryRowViewModel(
                    new SaleListItem(99, "INV-20261218-HIST01", 105, "ui_sales_admin", "UI Sales Admin", 1, "Nimal Perera",
                        DateTime.Now, 2, 5, 100.00m, 0.00m, 100.00m, SaleStatus.Completed, "Cash, Card"),
                    canVoidSales: true,
                    dateFormat: SupportedDateFormats.IsoDate));

                MediCarePharmacy.Views.Sales.SubViews.SalesHistoryView histView = new() { DataContext = posVm.SalesHistory };
                foreach (Size size in new[] { new Size(740, 560), new Size(1160, 760) })
                {
                    histView.Measure(size);
                    histView.Arrange(new Rect(size));
                }

                // Verify SaleDetailsDialog in Admin mode (Cost/COGS/Profit visible) and Cashier mode (collapsed)
                DateOnly exp = DateOnly.FromDateTime(DateTime.Today.AddDays(120));
                SaleDetailsDto sampleDetails = new(
                    99, "INV-20261218-HIST01", 105, "ui_sales_admin", "UI Sales Admin", 1, "Nimal Perera", "0771234567", true,
                    DateTime.Now, 100.00m, 0.00m, 100.00m, SaleStatus.Completed, "Sample historical sale", DateTime.Now, DateTime.Now,
                    [new SaleLineDetailsDto(1, 99, 101, 1, "MED-0001", "Paracetamol", "Panadol", "500 mg", "Tablet", "Tablet", "PCM-A1", exp, 5, 10.00m, 20.00m, 0.00m, 100.00m, false, true)],
                    [new SalePaymentDetailsDto(1, 99, PaymentMethod.Cash, 100.00m, 100.00m, 0.00m, null, PaymentStatus.Paid, DateTime.Now, 105, "ui_sales_admin")]);

                SaleDetailsDialog adminDetailsDialog = new(new SaleDetailsViewModel(sampleDetails, canViewFinancialMargins: true));
                adminDetailsDialog.Measure(new Size(900, 660));
                adminDetailsDialog.Arrange(new Rect(new Size(900, 660)));

                SaleDetailsDialog cashierDetailsDialog = new(new SaleDetailsViewModel(sampleDetails, canViewFinancialMargins: false));
                cashierDetailsDialog.Measure(new Size(900, 660));
                cashierDetailsDialog.Arrange(new Rect(new Size(900, 660)));

                DatabaseConnection db = new();
                SaleService saleService = new(
                    db, new SaleRepository(db), new CustomerRepository(db),
                    new MedicineService(new MedicineRepository(db), new MedicineCategoryRepository(db)),
                    new InventoryStockService(db, new MedicineBatchRepository(db), new StockMovementRepository(db)),
                    AuthorizationService.Shared, SessionService.Shared, PendingOperationTracker.Shared, MediCarePharmacy.Services.Admin.SettingsService.Shared);

                VoidSaleDialog voidDialog = new(new VoidSaleViewModel(sampleDetails, saleService));
                voidDialog.Measure(new Size(640, 610));
                voidDialog.Arrange(new Rect(new Size(640, 610)));

                posVm.Detach();
            }
            finally
            {
                SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            }
        }, record);

        RunCase("UI-08: Member 04 FinancialReportsView hosted in shared ReportsView measures cleanly (Admin & Cashier)", () =>
        {
            ((ISessionInitializer)SessionService.Shared).InitializeSession(new User
            {
                UserId = 106,
                RoleId = 1,
                RoleName = SystemRoleNames.Administrator,
                IsRoleActive = true,
                Username = "ui_fin_admin",
                FullName = "UI Financial Admin",
                IsActive = true
            }, DateTime.UtcNow);

            try
            {
                ReportsViewModel reportsVm = new();
                reportsVm.SelectReportSectionCommand.Execute("Financial");
                TestAssert.True(reportsVm.IsFinancialSection, "ReportsViewModel switches to Financial section.");
                TestAssert.True(reportsVm.InventoryReportsViewModel is not null && reportsVm.PurchaseReportsViewModel is not null,
                    "Member 02 and Member 03 report ViewModels preserved intact.");

                ReportsView reportsView = new() { DataContext = reportsVm };
                foreach (Size size in new[] { new Size(740, 560), new Size(1160, 760) })
                {
                    reportsView.Measure(size);
                    reportsView.Arrange(new Rect(size));
                }

                // Verify switching to Cashier revokes financial reports view without crashing
                ((ISessionInitializer)SessionService.Shared).InitializeSession(new User
                {
                    UserId = 107,
                    RoleId = 3,
                    RoleName = SystemRoleNames.Cashier,
                    IsRoleActive = true,
                    Username = "ui_fin_cashier",
                    FullName = "UI Financial Cashier",
                    IsActive = true
                }, DateTime.UtcNow);

                TestAssert.True(reportsVm.FinancialReportsViewModel.IsAccessDenied, "Cashier sees Access Restricted state in FinancialReportsView.");
                reportsView.Measure(new Size(740, 560));
                reportsView.Arrange(new Rect(new Size(740, 560)));

                // Verify DashboardView measures cleanly across ALL 4 role-specific layouts at 1024x680 & 1440x900 content widths
                foreach ((uint uid, uint rid, string role) in new[]
                {
                    (105u, 3u, SystemRoleNames.Cashier),
                    (106u, 1u, SystemRoleNames.Administrator),
                    (107u, 2u, SystemRoleNames.Pharmacist),
                    (108u, 4u, SystemRoleNames.InventoryManager)
                })
                {
                    ((ISessionInitializer)SessionService.Shared).InitializeSession(new User
                    {
                        UserId = uid, RoleId = rid, RoleName = role, IsRoleActive = true,
                        Username = $"ui_dash_{rid}", FullName = $"UI {role}", IsActive = true
                    }, DateTime.UtcNow);
                    DashboardView roleDashView = new() { DataContext = new DashboardViewModel(AuthorizationService.Shared) };
                    foreach (Size size in new[] { new Size(740, 560), new Size(1160, 760) })
                    {
                        roleDashView.Measure(size);
                        roleDashView.Arrange(new Rect(size));
                    }
                }

                reportsVm.FinancialReportsViewModel.Detach();
            }
            finally
            {
                SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            }
        }, record);

        RunCase("UI-09: Re-login from background thread after logout never throws cross-thread CollectionView NotSupportedException", () =>
        {
            User cashier = new()
            {
                UserId = 108, RoleId = 3, RoleName = SystemRoleNames.Cashier, IsRoleActive = true,
                Username = "relogin_cashier", FullName = "Relogin Cashier", IsActive = true
            };
            User admin = new()
            {
                UserId = 109, RoleId = 1, RoleName = SystemRoleNames.Administrator, IsRoleActive = true,
                Username = "relogin_admin", FullName = "Relogin Admin", IsActive = true
            };

            try
            {
                ((ISessionInitializer)SessionService.Shared).InitializeSession(cashier, DateTime.UtcNow);

                // Create WPF-bound views (with live CollectionView listeners on ObservableCollections)
                INavigationService nav = NavigationBootstrapper.CreateConfiguredNavigationService(AuthorizationService.Shared);
                MainViewModel mainVm = new(nav, SessionService.Shared, AuthorizationService.Shared);
                nav.NavigateTo(NavigationKey.SalesPos);
                SalesPosView posView = new() { DataContext = nav.CurrentViewModel };
                posView.Measure(new Size(740, 560));
                posView.Arrange(new Rect(new Size(740, 560)));

                // Logout & detach MainViewModel (simulating MainWindow close)
                SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
                mainVm.Detach();

                // Even if an extra live SalesPosView/FinancialReportsView were still bound, firing InitializeSession from a
                // background Task.Run thread (exactly like AuthenticationService after ConfigureAwait(false)) must NEVER throw!
                SalesPosViewModel stillAlivePosVm = new();
                SalesPosView stillAlivePosView = new() { DataContext = stillAlivePosVm };
                stillAlivePosView.Measure(new Size(740, 560));
                stillAlivePosView.Arrange(new Rect(new Size(740, 560)));

                FinancialReportsViewModel stillAliveFinVm = new();
                MediCarePharmacy.Views.Sales.SubViews.FinancialReportsView stillAliveFinView = new() { DataContext = stillAliveFinVm };
                stillAliveFinView.Measure(new Size(740, 560));
                stillAliveFinView.Arrange(new Rect(new Size(740, 560)));

                Task.Run(() => ((ISessionInitializer)SessionService.Shared).InitializeSession(admin, DateTime.UtcNow))
                    .GetAwaiter().GetResult();

                TestAssert.True(SessionService.Shared.HasValidSession() && SessionService.Shared.UserId == 109,
                    "Background-thread session initialization must succeed cleanly without cross-thread WPF exceptions.");

                stillAlivePosVm.Detach();
                stillAliveFinVm.Detach();
            }
            finally
            {
                SessionService.Shared.ClearSession(SessionEndReason.UserLogout);
            }
        }, record);
    }

    private sealed class SmokeAccountRevalidator : IAccountStatusRevalidator
    {
        public SmokeAccountRevalidator(SessionService _) { }

        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountRevalidationResult(AccountRevalidationOutcome.Valid));
    }

    private sealed class SmokeDialogService : IDialogService
    {
        public bool ConfirmResult { get; set; } = true;
        public bool Confirm(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel", bool isDestructive = false) => ConfirmResult;
        public void ShowAccessDenied(string? message = null) { }
    }

    private sealed class SmokeSupplierLookup : ISupplierLookupService
    {
        private static readonly IReadOnlyList<SupplierLookupItem> Items = [new(1, "SUP-01", "Lanka Pharma Distributors (Pvt) Ltd")];
        public Task<IReadOnlyList<SupplierLookupItem>> SearchActiveSuppliersAsync(string? searchTerm = null, CancellationToken cancellationToken = default) => Task.FromResult(Items);
        public Task<SupplierLookupItem?> GetActiveSupplierByIdAsync(uint supplierId, CancellationToken cancellationToken = default) => Task.FromResult<SupplierLookupItem?>(Items[0]);
        public Task<IReadOnlyList<SupplierLookupItem>> GetActiveSuppliersAsync(CancellationToken cancellationToken = default) => Task.FromResult(Items);
        public Task<SupplierLookupItem?> GetSupplierReferenceByIdAsync(uint supplierId, CancellationToken cancellationToken = default) => Task.FromResult<SupplierLookupItem?>(Items[0]);
    }

    private sealed class SmokeMedicineLookup : IMedicineLookupService
    {
        private static readonly IReadOnlyList<MedicineLookupItem> Items =
            [new(1, "MED-01", "Paracetamol", "Panadol Extra Long Brand Name", 1, "Analgesics", "500mg", "Tablet", "Tablet", 50, false, "4790001001", 100, true)];
        public Task<IReadOnlyList<MedicineLookupItem>> SearchActiveMedicinesAsync(string? searchTerm = null, uint? categoryId = null, CancellationToken cancellationToken = default) => Task.FromResult(Items);
        public Task<MedicineLookupItem?> GetByIdAsync(uint medicineId, CancellationToken cancellationToken = default) => Task.FromResult<MedicineLookupItem?>(Items[0]);
        public Task<MedicineLookupItem?> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default) => Task.FromResult<MedicineLookupItem?>(null);
        public Task<MedicineLookupItem?> GetByCodeAsync(string medicineCode, CancellationToken cancellationToken = default) => Task.FromResult<MedicineLookupItem?>(Items[0]);
    }

    private static void RunCase(string name, Action test, Action<string, bool, string> record)
    {
        try
        {
            test();
            record(name, true, "Passed");
        }
        catch (Exception ex)
        {
            record(name, false, ex.Message);
        }
    }
}
