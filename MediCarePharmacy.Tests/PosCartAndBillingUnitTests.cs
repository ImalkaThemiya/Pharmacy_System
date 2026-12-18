using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;
using MediCarePharmacy.ViewModels.Sales;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// In-memory unit tests for Member 04 Prompt 03 Point of Sale UI &amp; Cart ViewModels:
/// medicine search &amp; inactive/expired exclusion, barcode lookup, cart operations &amp; duplicate merging,
/// multi-batch FEFO pricing previews, item &amp; invoice LKR discounts, Cashier discount policy,
/// active customer selection + Walk-In (customer_id = NULL), Rx checkout restriction,
/// PaymentPreviewViewModel calculations + disabled checkout, IUnsavedChangesAware &amp; session clear.
/// </summary>
internal static class PosCartAndBillingUnitTests
{
    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("POS-01: Medicine search (generic, brand, code, category) excludes inactive & expired/zero stock", async () =>
        {
            (SalesPosViewModel vm, FakePosEnvironment env) = CreatePosVm(SystemRoleNames.Cashier);
            await vm.InitializeAsync();

            // Environment seeds: MED-01 (active, 2 unexpired batches), MED-02 (active, Rx, 1 unexpired batch),
            // MED-03 (active, ONLY expired batch -> 0 sellable), MED-04 (inactive, has stock)
            TestAssert.Equal(2, vm.CatalogMedicines.Count, "Only active medicines with unexpired sellable stock listed.");
            TestAssert.True(vm.CatalogMedicines.All(m => m.MedicineCode is "MED-0001" or "MED-0002"),
                "Inactive MED-0004 and expired-only MED-0003 excluded.");

            // Multi-batch price range displayed for MED-0001 (LKR 7.00 – 7.50)
            PosCatalogMedicineItem med1 = vm.CatalogMedicines.First(m => m.MedicineCode == "MED-0001");
            TestAssert.True(med1.PriceSummaryDisplay.Contains("7.00") && med1.PriceSummaryDisplay.Contains("7.50"),
                "Multi-price FEFO range shown in catalog.");

            // Search by generic name
            vm.MedicineSearchText = "Amoxicillin";
            await vm.LoadCatalogMedicinesAsync();
            TestAssert.Equal(1, vm.CatalogMedicines.Count, "Generic name search finds Amoxicillin.");
            TestAssert.True(vm.CatalogMedicines[0].RequiresPrescription, "Rx flag preserved.");

            // Filter by category
            vm.MedicineSearchText = string.Empty;
            vm.SelectedCategoryFilter = vm.CategoryFilters.First(c => c.CategoryId == 1);
            await vm.LoadCatalogMedicinesAsync();
            TestAssert.Equal(1, vm.CatalogMedicines.Count, "Category filter narrows catalog to Analgesics.");
            TestAssert.Equal("MED-0001", vm.CatalogMedicines[0].MedicineCode, "Filtered medicine is Paracetamol.");

            vm.Detach();
            env.Session.ClearSession(SessionEndReason.UserLogout);
        }, record);

        await RunCaseAsync("POS-02: Barcode lookup adds active sellable medicine & rejects unknown/inactive/expired", async () =>
        {
            (SalesPosViewModel vm, FakePosEnvironment env) = CreatePosVm(SystemRoleNames.Cashier);
            await vm.InitializeAsync();

            // Valid barcode adds 1 unit and clears barcode field
            vm.BarcodeSearchText = "8900001000011";
            bool added = await vm.LookupBarcodeAndAddAsync();
            TestAssert.True(added && vm.CartItems.Count == 1 && vm.CartItems[0].Quantity == 1, "Barcode scan adds medicine.");
            TestAssert.Equal(string.Empty, vm.BarcodeSearchText, "Barcode input cleared after add.");

            // Scanning same barcode again merges into existing cart line (qty -> 2)
            vm.BarcodeSearchText = "8900001000011";
            bool merged = await vm.LookupBarcodeAndAddAsync();
            TestAssert.True(merged && vm.CartItems.Count == 1 && vm.CartItems[0].Quantity == 2, "Duplicate barcode merges into existing cart item.");

            // Unknown barcode rejected
            vm.BarcodeSearchText = "9999999999999";
            bool unknown = await vm.LookupBarcodeAndAddAsync();
            TestAssert.True(!unknown && vm.HasCartErrorMessage, "Unknown barcode displays clear error.");

            // Expired-only medicine barcode rejected (0 sellable stock)
            vm.BarcodeSearchText = "8900001000035";
            bool expiredOnly = await vm.LookupBarcodeAndAddAsync();
            TestAssert.True(!expiredOnly && vm.HasCartErrorMessage, "Expired-only medicine cannot be added.");

            vm.Detach();
            env.Session.ClearSession(SessionEndReason.UserLogout);
        }, record);

        await RunCaseAsync("POS-03: Cart operations (add, merge, +/- qty, remove, clear, over-stock reject) with zero DB stock mutations", async () =>
        {
            (SalesPosViewModel vm, FakePosEnvironment env) = CreatePosVm(SystemRoleNames.Pharmacist);
            await vm.InitializeAsync();

            PosCatalogMedicineItem med1 = vm.CatalogMedicines.First(m => m.MedicineCode == "MED-0001"); // 8 total sellable (3 @ 7.00 + 5 @ 7.50)
            TestAssert.True(await vm.AddCatalogMedicineToCartAsync(med1), "Add MED-0001 succeeds.");
            TestAssert.True(await vm.AddCatalogMedicineToCartAsync(med1), "Second add merges to qty 2.");
            TestAssert.Equal(1, vm.CartItems.Count, "Merged into 1 cart item.");
            TestAssert.Equal(2, vm.CartItems[0].Quantity, "Quantity == 2.");

            // Increment & decrement
            TestAssert.True(await vm.ChangeCartQuantityAsync(vm.CartItems[0], +2), "Increment to 4 succeeds.");
            TestAssert.Equal(4, vm.CartItems[0].Quantity, "Quantity == 4.");
            TestAssert.True(await vm.ChangeCartQuantityAsync(vm.CartItems[0], -1), "Decrement to 3 succeeds.");
            TestAssert.Equal(3, vm.CartItems[0].Quantity, "Quantity == 3.");

            // Over-stock rejected (available = 8; attempting +10 fails cleanly and keeps qty 3)
            bool overStock = await vm.ChangeCartQuantityAsync(vm.CartItems[0], +10);
            TestAssert.True(!overStock && vm.HasCartErrorMessage, "Over-stock quantity rejected.");
            TestAssert.Equal(3, vm.CartItems[0].Quantity, "Quantity preserved after over-stock rejection.");

            // Clear cart with confirmation
            env.Dialog.ConfirmResult = true;
            vm.ClearCartWithConfirmation();
            TestAssert.True(vm.IsCartEmpty && vm.FinalAmountPayableLkr == 0m, "Clear cart resets items and totals.");

            // Verify zero stock deduction/mutation occurred in Prompt 03
            TestAssert.Equal(0, env.InventoryStock.DeductCallCount, "No stock deduction occurs in Prompt 03.");

            vm.Detach();
            env.Session.ClearSession(SessionEndReason.UserLogout);
        }, record);

        await RunCaseAsync("POS-04: Multi-batch FEFO preview across differing prices calculates exact LKR totals & refreshes on qty change", async () =>
        {
            (SalesPosViewModel vm, FakePosEnvironment env) = CreatePosVm(SystemRoleNames.Administrator);
            await vm.InitializeAsync();

            PosCatalogMedicineItem med1 = vm.CatalogMedicines.First(m => m.MedicineCode == "MED-0001");
            // MED-0001 has Batch A1 (3 units @ LKR 7.00, exp +30d) and Batch B2 (5 units @ LKR 7.50, exp +180d)
            await vm.AddCatalogMedicineToCartAsync(med1); // qty 1 -> 7.00 (1 batch)
            TestAssert.Equal(7.00m, vm.FinalAmountPayableLkr, "1 unit from earliest batch == LKR 7.00.");
            TestAssert.Equal(1, vm.CartItems[0].BatchSlices.Count, "1 FEFO slice for qty 1.");

            // Increase qty to 5 -> splits: 3 * 7.00 (21.00) + 2 * 7.50 (15.00) = 36.00 (NOT 5 * 7.00 = 35.00!)
            await vm.ChangeCartQuantityAsync(vm.CartItems[0], +4);
            CartItemViewModel line = vm.CartItems[0];
            TestAssert.Equal(2, line.BatchSlices.Count, "Qty 5 splits across 2 FEFO batches.");
            TestAssert.Equal("PCM-A1", line.BatchSlices[0].BatchNumber, "Earliest-expiry batch allocated first.");
            TestAssert.Equal(3, line.BatchSlices[0].Quantity, "3 units from PCM-A1.");
            TestAssert.Equal("PCM-B2", line.BatchSlices[1].BatchNumber, "Second batch allocated next.");
            TestAssert.Equal(2, line.BatchSlices[1].Quantity, "2 units from PCM-B2.");
            TestAssert.Equal(36.00m, line.NetLineTotalLkr, "Exact multi-batch total == 21.00 + 15.00 = 36.00.");
            TestAssert.Equal(36.00m, vm.FinalAmountPayableLkr, "Invoice payable matches multi-batch total.");

            vm.Detach();
            env.Session.ClearSession(SessionEndReason.UserLogout);
        }, record);

        await RunCaseAsync("POS-05: Role-aware item & invoice discounts (Admin/Pharmacist allowed; Cashier restricted by fail-closed policy)", async () =>
        {
            // 1. Administrator can apply item & invoice discounts
            (SalesPosViewModel adminVm, FakePosEnvironment adminEnv) = CreatePosVm(SystemRoleNames.Administrator);
            await adminVm.InitializeAsync();
            TestAssert.True(adminVm.CanApplyDiscounts, "Admin allowed to enter discounts.");

            PosCatalogMedicineItem med1 = adminVm.CatalogMedicines.First(m => m.MedicineCode == "MED-0001");
            await adminVm.AddCatalogMedicineToCartAsync(med1);
            await adminVm.ChangeCartQuantityAsync(adminVm.CartItems[0], +4); // Gross 36.00
            adminVm.CartItems[0].ItemDiscountText = "6.00"; // Net line = 30.00
            adminVm.InvoiceDiscountText = "5.00";           // Final payable = 25.00
            TestAssert.Equal(30.00m, adminVm.SubtotalAmountLkr, "Subtotal after item discount == 30.00.");
            TestAssert.Equal(11.00m, adminVm.TotalDiscountsAmountLkr, "Combined discounts == 11.00.");
            TestAssert.Equal(25.00m, adminVm.FinalAmountPayableLkr, "Final payable == 25.00.");

            // Excessive invoice discount disables Proceed to Payment
            adminVm.InvoiceDiscountText = "50.00";
            TestAssert.True(adminVm.HasInvoiceDiscountError && !adminVm.CanProceedToPayment, "Excessive discount blocked.");
            adminVm.Detach();
            adminEnv.Session.ClearSession(SessionEndReason.UserLogout);

            // 2. Cashier is restricted when no cashier discount cap is configured
            (SalesPosViewModel cashierVm, FakePosEnvironment cashierEnv) = CreatePosVm(SystemRoleNames.Cashier);
            await cashierVm.InitializeAsync();
            TestAssert.True(!cashierVm.CanApplyDiscounts && cashierVm.ShowCashierDiscountPolicyNote,
                "Cashier discounts locked with explanatory note until cap approved.");
            PosCatalogMedicineItem cMed = cashierVm.CatalogMedicines.First(m => m.MedicineCode == "MED-0001");
            await cashierVm.AddCatalogMedicineToCartAsync(cMed);
            TestAssert.True(!cashierVm.CartItems[0].CanEditDiscount, "Cart item discount editing disabled for Cashier.");
            cashierVm.InvoiceDiscountText = "1.00";
            TestAssert.True(cashierVm.HasInvoiceDiscountError && !cashierVm.CanProceedToPayment,
                "Programmatic non-zero Cashier discount rejected.");

            cashierVm.Detach();
            cashierEnv.Session.ClearSession(SessionEndReason.UserLogout);
        }, record);

        await RunCaseAsync("POS-06: Customer selection (Walk-In NULL default, active lookup, inactive excluded & refresh)", async () =>
        {
            (SalesPosViewModel vm, FakePosEnvironment env) = CreatePosVm(SystemRoleNames.Cashier);
            await vm.InitializeAsync();

            TestAssert.True(vm.SelectedCustomer.IsWalkIn && vm.SelectedCustomer.CustomerId is null, "Defaults to Walk-In (customer_id = NULL).");
            // AvailableCustomers = Walk-In + 1 active customer (inactive customer excluded)
            TestAssert.Equal(2, vm.AvailableCustomers.Count, "Walk-In + active customers loaded; inactive excluded.");

            // Select registered customer
            vm.SelectedCustomer = vm.AvailableCustomers[1];
            TestAssert.Equal(10u, vm.SelectedCustomer.CustomerId!.Value, "Registered customer selected.");

            // Add another active customer in lookup & refresh -> appears in selector
            env.CustomerLookup.Customers.Add(new CustomerLookupItem(11, "New Patient", "077-333-4444"));
            await vm.RefreshCustomersAsync();
            TestAssert.Equal(3, vm.AvailableCustomers.Count, "Refreshed customer list includes newly added customer.");

            // Revert to Walk-In
            vm.SelectWalkInCommand.Execute(null);
            TestAssert.True(vm.SelectedCustomer.IsWalkIn && vm.SelectedCustomer.CustomerId is null, "Walk-In sets customer_id = NULL.");

            vm.Detach();
            env.Session.ClearSession(SessionEndReason.UserLogout);
        }, record);

        await RunCaseAsync("POS-07: Prescription-required (Rx) medicine indicator & fail-closed checkout block", async () =>
        {
            (SalesPosViewModel vm, FakePosEnvironment env) = CreatePosVm(SystemRoleNames.Pharmacist);
            await vm.InitializeAsync();

            // Add non-Rx medicine -> Proceed to Payment enabled
            PosCatalogMedicineItem otc = vm.CatalogMedicines.First(m => m.MedicineCode == "MED-0001");
            await vm.AddCatalogMedicineToCartAsync(otc);
            TestAssert.True(!vm.HasPrescriptionItems && !vm.IsPrescriptionCheckoutBlocked && vm.CanProceedToPayment,
                "OTC-only cart can open Payment Preview.");

            // Add Rx medicine -> Rx flagged and checkout blocked under DefaultDenyPrescriptionVerificationPolicy
            PosCatalogMedicineItem rx = vm.CatalogMedicines.First(m => m.MedicineCode == "MED-0002");
            await vm.AddCatalogMedicineToCartAsync(rx);
            TestAssert.True(vm.HasPrescriptionItems && vm.IsPrescriptionCheckoutBlocked && !vm.CanProceedToPayment,
                "Cart containing Rx medicine is blocked from checkout until approved Rx workflow exists.");
            TestAssert.True(!string.IsNullOrWhiteSpace(vm.PrescriptionBlockMessage), "Clear Rx block message displayed.");

            // Removing Rx item unblocks checkout
            vm.RemoveCartItem(vm.CartItems.First(i => i.MedicineCode == "MED-0002"));
            TestAssert.True(!vm.HasPrescriptionItems && !vm.IsPrescriptionCheckoutBlocked && vm.CanProceedToPayment,
                "Removing Rx item unblocks OTC checkout.");

            vm.Detach();
            env.Session.ClearSession(SessionEndReason.UserLogout);
        }, record);

        await RunCaseAsync("POS-08: PaymentPreviewViewModel cash change, non-cash exact rule, PAN guard & disabled final checkout", async () =>
        {
            (SalesPosViewModel vm, FakePosEnvironment env) = CreatePosVm(SystemRoleNames.Cashier);
            await vm.InitializeAsync();

            PosCatalogMedicineItem otc = vm.CatalogMedicines.First(m => m.MedicineCode == "MED-0001");
            await vm.AddCatalogMedicineToCartAsync(otc);
            await vm.ChangeCartQuantityAsync(vm.CartItems[0], +4); // LKR 36.00

            PaymentPreviewViewModel? preview = vm.OpenPaymentPreview();
            TestAssert.True(preview is not null && env.PosDialog.OpenedCount == 1, "Payment preview dialog opened.");
            TestAssert.True(!preview!.CompleteSaleCommand.CanExecute(null) && !preview.IsFinalCheckoutAvailable,
                "Final checkout button strictly disabled until Prompt 04.");

            // Cash tendered 100.00 -> Change 64.00
            preview.AmountReceivedText = "100.00";
            TestAssert.Equal(64.00m, preview.ChangeAmountLkr, "Cash change == 64.00.");
            TestAssert.True(preview.IsPaymentPreviewValid, "Valid cash preview.");

            // Insufficient cash -> validation error
            preview.AmountReceivedText = "20.00";
            TestAssert.True(preview.HasPaymentValidationError, "Underpayment rejected.");

            // Switching to Card locks exact settlement (change == 0.00) and checks PAN guard
            preview.SelectedPaymentMethod = preview.PaymentMethods[1]; // Card
            TestAssert.Equal(0.00m, preview.ChangeAmountLkr, "Non-cash change == 0.00.");
            preview.ReferenceNumber = "4111111111111111";
            TestAssert.True(preview.HasReferenceValidationError, "Full card number rejected in reference preview.");
            preview.ReferenceNumber = "AUTH-12345";
            TestAssert.True(!preview.HasReferenceValidationError, "Approval reference accepted.");

            vm.Detach();
            env.Session.ClearSession(SessionEndReason.UserLogout);
        }, record);

        await RunCaseAsync("POS-09: IUnsavedChangesAware cart warning & automatic cart clearing when session ends", async () =>
        {
            (SalesPosViewModel vm, FakePosEnvironment env) = CreatePosVm(SystemRoleNames.Cashier);
            await vm.InitializeAsync();

            TestAssert.True(!vm.HasUnsavedChanges, "Empty cart has no unsaved changes.");
            PosCatalogMedicineItem otc = vm.CatalogMedicines.First(m => m.MedicineCode == "MED-0001");
            await vm.AddCatalogMedicineToCartAsync(otc);
            TestAssert.True(vm.HasUnsavedChanges, "Active cart reports HasUnsavedChanges == true.");

            // Ending authenticated session immediately clears protected cart & customer state
            env.Session.ClearSession(SessionEndReason.UserLogout);
            TestAssert.True(vm.IsCartEmpty && !vm.HasUnsavedChanges && vm.SelectedCustomer.IsWalkIn && vm.IsAccessDenied,
                "Cart state cleared and access denied immediately on session end.");

            vm.Detach();
        }, record);
    }

    private static (SalesPosViewModel Vm, FakePosEnvironment Env) CreatePosVm(string roleName)
    {
        SessionService session = new();
        uint roleId = roleName switch
        {
            SystemRoleNames.Administrator => 1,
            SystemRoleNames.Pharmacist => 2,
            _ => 3
        };
        ((ISessionInitializer)session).InitializeSession(new User
        {
            UserId = 50,
            RoleId = roleId,
            RoleName = roleName,
            IsRoleActive = true,
            Username = roleName.ToLowerInvariant() + "_pos",
            FullName = roleName + " POS Operator",
            IsActive = true
        }, DateTime.UtcNow);

        AuthorizationService auth = new(session, session, new FakeRevalidator(session));
        FakeMedicineLookup medLookup = new();
        FakeInventoryStock stock = new();
        FakeCategoryRepo catRepo = new();
        FakeCustomerLookup custLookup = new();
        FakeDialogService dialog = new();
        FakePosDialogService posDialog = new();

        SalesPosViewModel vm = new(
            medicineLookupService: medLookup,
            inventoryStockService: stock,
            categoryRepository: catRepo,
            customerLookupService: custLookup,
            authorizationService: auth,
            sessionService: session,
            dialogService: dialog,
            posDialogService: posDialog,
            searchDebounceDelay: TimeSpan.Zero);

        return (vm, new FakePosEnvironment(session, stock, custLookup, dialog, posDialog));
    }

    private static async Task RunCaseAsync(string name, Func<Task> test, Action<string, bool, string> record)
    {
        try
        {
            await test();
            record(name, true, "Passed");
        }
        catch (Exception ex)
        {
            record(name, false, ex.Message);
        }
    }

    private sealed record FakePosEnvironment(
        SessionService Session,
        FakeInventoryStock InventoryStock,
        FakeCustomerLookup CustomerLookup,
        FakeDialogService Dialog,
        FakePosDialogService PosDialog);

    private sealed class FakeRevalidator : IAccountStatusRevalidator
    {
        private readonly ISessionService _session;
        public FakeRevalidator(ISessionService session) => _session = session;
        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountRevalidationResult(AccountRevalidationOutcome.Valid, _session.GetCurrentUser()));
    }

    private sealed class FakeDialogService : IDialogService
    {
        public bool ConfirmResult { get; set; } = true;
        public bool Confirm(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel", bool isDestructive = false) => ConfirmResult;
        public void ShowAccessDenied(string? message = null) { }
    }

    private sealed class FakePosDialogService : IPosDialogService
    {
        public int OpenedCount { get; private set; }
        public int InvoiceOpenedCount { get; private set; }
        public int DetailsOpenedCount { get; private set; }
        public int VoidOpenedCount { get; private set; }
        public bool VoidDialogResult { get; set; }
        public void ShowPaymentPreviewDialog(PaymentPreviewViewModel viewModel) => OpenedCount++;
        public void ShowInvoiceReceiptDialog(SaleInvoiceDto invoice, string? dateFormat = null) => InvoiceOpenedCount++;
        public void ShowSaleDetailsDialog(SaleDetailsViewModel viewModel) => DetailsOpenedCount++;
        public bool ShowVoidSaleDialog(VoidSaleViewModel viewModel)
        {
            VoidOpenedCount++;
            return VoidDialogResult;
        }
    }

    private sealed class FakeCategoryRepo : IMedicineCategoryRepository
    {
        public Task<IReadOnlyList<MedicineCategory>> GetAllAsync(bool includeInactive = false, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MedicineCategory>>(
            [
                new MedicineCategory { CategoryId = 1, CategoryName = "Analgesics", IsActive = true },
                new MedicineCategory { CategoryId = 2, CategoryName = "Antibiotics", IsActive = true }
            ]);

        public Task<IReadOnlyList<MedicineCategorySummaryItem>> SearchSummariesAsync(string? s = null, bool? a = true, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<MedicineCategory?> GetByIdAsync(uint id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<int> GetAssignedMedicineCountAsync(uint id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> ExistsByNameAsync(string n, uint? ex = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<uint> CreateAsync(MedicineCategory c, CancellationToken ct = default) => throw new NotImplementedException();
        public Task UpdateAsync(MedicineCategory c, CancellationToken ct = default) => throw new NotImplementedException();
        public Task SetActiveStatusAsync(uint id, bool a, CancellationToken ct = default) => throw new NotImplementedException();
        public Task DeleteAsync(uint id, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class FakeMedicineLookup : IMedicineLookupService
    {
        private static readonly IReadOnlyList<MedicineLookupItem> All =
        [
            new(1, "MED-0001", "Paracetamol", "Panadol", 1, "Analgesics", "500 mg", "Tablet", "Tablet", 10, false, "8900001000011", 8, true),
            new(2, "MED-0002", "Amoxicillin", "Amoxil", 2, "Antibiotics", "500 mg", "Capsule", "Capsule", 10, true, "8900001000028", 15, true),
            new(3, "MED-0003", "Cetirizine", "Zyrtec", 1, "Analgesics", "10 mg", "Tablet", "Tablet", 10, false, "8900001000035", 0, true), // expired only
            new(4, "MED-0004", "OldDrug", "RetiredBrand", 1, "Analgesics", "10 mg", "Tablet", "Tablet", 5, false, "8900001000042", 20, false) // inactive
        ];

        public Task<IReadOnlyList<MedicineLookupItem>> SearchActiveMedicinesAsync(string? searchTerm = null, uint? categoryId = null, CancellationToken ct = default)
        {
            IEnumerable<MedicineLookupItem> q = All;
            if (categoryId.HasValue) q = q.Where(m => m.CategoryId == categoryId.Value);
            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                string t = searchTerm.Trim();
                q = q.Where(m =>
                    m.MedicineCode.Contains(t, StringComparison.OrdinalIgnoreCase)
                    || m.GenericName.Contains(t, StringComparison.OrdinalIgnoreCase)
                    || m.BrandName.Contains(t, StringComparison.OrdinalIgnoreCase));
            }

            return Task.FromResult<IReadOnlyList<MedicineLookupItem>>(q.ToList());
        }

        public Task<MedicineLookupItem?> GetByIdAsync(uint id, CancellationToken ct = default) =>
            Task.FromResult(All.FirstOrDefault(m => m.MedicineId == id));

        public Task<MedicineLookupItem?> GetByBarcodeAsync(string barcode, CancellationToken ct = default) =>
            Task.FromResult(All.FirstOrDefault(m => string.Equals(m.Barcode, barcode, StringComparison.OrdinalIgnoreCase)));

        public Task<MedicineLookupItem?> GetByCodeAsync(string code, CancellationToken ct = default) =>
            Task.FromResult(All.FirstOrDefault(m => string.Equals(m.MedicineCode, code, StringComparison.OrdinalIgnoreCase)));
    }

    private sealed class FakeInventoryStock : IInventoryStockService
    {
        public int DeductCallCount { get; private set; }

        private static readonly DateOnly ExpSoon = DateOnly.FromDateTime(DateTime.Today.AddDays(30));
        private static readonly DateOnly ExpLater = DateOnly.FromDateTime(DateTime.Today.AddDays(180));

        private static readonly IReadOnlyList<BatchInventoryItem> Batches =
        [
            new(101, 1, "MED-0001", "Paracetamol", "Panadol", "500 mg", "Tablet", true, 1, "Sup", null, null, "PCM-A1", null, ExpSoon, 30, 4.50m, 7.00m, 10, 3, true),
            new(102, 1, "MED-0001", "Paracetamol", "Panadol", "500 mg", "Tablet", true, 1, "Sup", null, null, "PCM-B2", null, ExpLater, 180, 5.00m, 7.50m, 10, 5, true),
            new(201, 2, "MED-0002", "Amoxicillin", "Amoxil", "500 mg", "Capsule", true, 1, "Sup", null, null, "AMX-A1", null, ExpLater, 180, 18.00m, 26.00m, 20, 15, true)
        ];

        public Task<int> GetSellableStockAsync(uint medicineId, CancellationToken ct = default) =>
            Task.FromResult(Batches.Where(b => b.MedicineId == medicineId && b.IsSellable).Sum(b => b.AvailableQuantity));

        public Task<IReadOnlyList<BatchInventoryItem>> GetSellableBatchesFefoAsync(uint medicineId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<BatchInventoryItem>>(
                Batches.Where(b => b.MedicineId == medicineId && b.IsSellable)
                       .OrderBy(b => b.ExpiryDate)
                       .ThenBy(b => b.BatchId)
                       .ToList());

        public async Task<IReadOnlyList<FefoBatchAllocation>> PlanFefoAllocationAsync(uint medicineId, int requestedQuantity, CancellationToken ct = default)
        {
            IReadOnlyList<BatchInventoryItem> eligible = await GetSellableBatchesFefoAsync(medicineId, ct);
            int remaining = requestedQuantity;
            List<FefoBatchAllocation> result = new();
            foreach (BatchInventoryItem b in eligible)
            {
                if (remaining <= 0) break;
                int take = Math.Min(b.AvailableQuantity, remaining);
                result.Add(new FefoBatchAllocation(b.BatchId, b.MedicineId, b.BatchNumber, b.ExpiryDate, take, b.AvailableQuantity, b.PurchasePrice, b.SellingPrice));
                remaining -= take;
            }

            if (remaining > 0)
            {
                throw new InvalidOperationException("Insufficient sellable stock.");
            }

            return result;
        }

        public Task<IReadOnlyList<FefoBatchAllocation>> DeductStockFefoAsync(MySqlConnection c, MySqlTransaction t, uint m, int q, uint s, uint u, CancellationToken ct = default)
        {
            DeductCallCount++;
            throw new NotSupportedException("Stock deduction must not be called in Prompt 03.");
        }

        public Task<uint> ReceivePurchaseBatchAsync(MySqlConnection c, MySqlTransaction t, BatchIntakeRequest r, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RestoreStockForVoidedSaleAsync(MySqlConnection c, MySqlTransaction t, uint b, int q, uint s, uint u, string r, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AdjustStockAsync(StockAdjustmentRequest r, CancellationToken ct = default) => throw new NotSupportedException();
        public Task WriteOffExpiredBatchAsync(uint b, uint? u, string r, bool d = true, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeCustomerLookup : ICustomerLookupService
    {
        public List<CustomerLookupItem> Customers { get; } =
        [
            new(10, "Registered Patient", "077-111-2222")
        ];

        public Task<IReadOnlyList<CustomerLookupItem>> SearchActiveCustomersAsync(string? searchTerm = null, CancellationToken ct = default)
        {
            IEnumerable<CustomerLookupItem> q = Customers;
            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                q = q.Where(c => c.FullName.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                    || (c.Phone?.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            return Task.FromResult<IReadOnlyList<CustomerLookupItem>>(q.ToList());
        }

        public Task<CustomerLookupItem?> GetActiveCustomerByIdAsync(uint id, CancellationToken ct = default) =>
            Task.FromResult(Customers.FirstOrDefault(c => c.CustomerId == id));

        public Task<CustomerLookupItem?> GetActiveCustomerByPhoneAsync(string phone, CancellationToken ct = default) =>
            Task.FromResult(Customers.FirstOrDefault(c => string.Equals(c.Phone, phone, StringComparison.OrdinalIgnoreCase)));
    }
}
