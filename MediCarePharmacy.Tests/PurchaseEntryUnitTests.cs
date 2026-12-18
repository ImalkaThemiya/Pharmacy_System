using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Navigation;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Contracts;
using MediCarePharmacy.ViewModels;
using MediCarePharmacy.ViewModels.Purchasing;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Non-destructive in-memory unit, ViewModel, authorization, and navigation tests for
/// Member 03 Prompt 03 (Purchase Entry UI, calculations, validation, unsaved-change protection,
/// lookup resilience, and validated PurchaseCreateRequest snapshot construction).
/// </summary>
internal static class PurchaseEntryUnitTests
{
    private static readonly DateOnly FixedToday = new(2026, 12, 18);

    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("PUR-01: PurchaseCalculationService formulas, rounding, discount bounds & overflow", TestCalculationsAsync, record);
        await RunCaseAsync("PUR-02: PurchaseValidationService header, item, duplicate batch & range rules", TestValidationAsync, record);
        await RunCaseAsync("PUR-03: PurchaseEntryViewModel add/edit/remove, recalculation, discount check & disabled receive", TestViewModelLineManagementAsync, record);
        await RunCaseAsync("PUR-04: Validated PurchaseCreateRequest immutable snapshot construction", TestRequestSnapshotAsync, record);
        await RunCaseAsync("PUR-05: Unsaved-change tracking, cancel dialog, shell navigation & logout integration", TestUnsavedChangeProtectionAsync, record);
        await RunCaseAsync("PUR-06: Lookup error handling, empty states, retry & stale async search protection", TestLookupErrorsAndStaleSearchAsync, record);
        await RunCaseAsync("PUR-07: Authorization checks (Admin/Pharmacist allow; Cashier/unauth/expired deny)", TestAuthorizationAsync, record);
    }

    private static Task TestCalculationsAsync()
    {
        PurchaseCalculationService calc = new();

        // Single item
        PurchaseLineCalculationResult single = calc.CalculateLine(10, 100.00m, 140.00m);
        TestAssert.Equal(100.00m, single.NormalizedUnitPurchasePriceLkr, "Unit purchase price normalized.");
        TestAssert.Equal(140.00m, single.NormalizedUnitSellingPriceLkr, "Unit selling price normalized.");
        TestAssert.Equal(1000.00m, single.LineTotalLkr, "10 x 100.00 must equal 1000.00.");

        // Prompt example: Item A 10 x 100.00 = 1,000.00; Item B 5 x 250.00 = 1,250.00; Subtotal 2,250.00; Discount 250.00; Grand Total 2,000.00
        PurchaseLineRequest[] items =
        [
            new(1, "B-A", null, FixedToday.AddMonths(6), 10, 100.00m, 125.00m),
            new(2, "B-B", null, FixedToday.AddMonths(12), 5, 250.00m, 310.00m)
        ];

        PurchaseSummaryCalculationResult summaryZeroDiscount = calc.CalculateSummary(items, 0m);
        TestAssert.Equal(2, summaryZeroDiscount.TotalLineItems, "Line count should be 2.");
        TestAssert.Equal(15, summaryZeroDiscount.TotalQuantity, "Total quantity should be 15.");
        TestAssert.Equal(2250.00m, summaryZeroDiscount.SubtotalAmountLkr, "Subtotal should be 2250.00.");
        TestAssert.Equal(0.00m, summaryZeroDiscount.NormalizedDiscountAmountLkr, "Zero discount.");
        TestAssert.Equal(2250.00m, summaryZeroDiscount.GrandTotalAmountLkr, "Grand total with zero discount.");

        PurchaseSummaryCalculationResult summaryWithDiscount = calc.CalculateSummary(items, 250.00m);
        TestAssert.Equal(2250.00m, summaryWithDiscount.SubtotalAmountLkr, "Subtotal should be 2250.00.");
        TestAssert.Equal(250.00m, summaryWithDiscount.NormalizedDiscountAmountLkr, "Discount should be 250.00.");
        TestAssert.Equal(2000.00m, summaryWithDiscount.GrandTotalAmountLkr, "Grand total should be 2000.00.");

        // Discount equal to subtotal -> 0.00 grand total
        PurchaseSummaryCalculationResult fullDiscount = calc.CalculateSummary(items, 2250.00m);
        TestAssert.Equal(0.00m, fullDiscount.GrandTotalAmountLkr, "Full discount yields 0.00 grand total.");

        // Discount greater than subtotal -> throws
        AssertThrows<ArgumentOutOfRangeException>(
            () => calc.CalculateSummary(items, 2250.01m),
            "Discount > subtotal must throw.");

        // Negative discount -> throws
        AssertThrows<ArgumentOutOfRangeException>(
            () => calc.CalculateSummary(items, -0.01m),
            "Negative discount must throw.");

        // Decimal MidpointRounding.AwayFromZero & consistent pre-normalization
        // 10.005 rounds AwayFromZero to 10.01; 3 * 10.01 = 30.03 (not 30.015 -> 30.02!)
        PurchaseLineCalculationResult roundedLine = calc.CalculateLine(3, 10.005m, 12.125m);
        TestAssert.Equal(10.01m, roundedLine.NormalizedUnitPurchasePriceLkr, "10.005 must round AwayFromZero to 10.01.");
        TestAssert.Equal(12.13m, roundedLine.NormalizedUnitSellingPriceLkr, "12.125 must round AwayFromZero to 12.13.");
        TestAssert.Equal(30.03m, roundedLine.LineTotalLkr, "Line total must use normalized unit purchase price (3 x 10.01 = 30.03).");

        // Monetary overflow (> 9,999,999,999.99)
        AssertThrows<OverflowException>(
            () => calc.NormalizeMoney(10_000_000_000.00m),
            "Amount exceeding DECIMAL(12,2) must throw OverflowException.");
        AssertThrows<OverflowException>(
            () => calc.CalculateLineTotal(1000, 99_999_999.99m),
            "Line total exceeding DECIMAL(12,2) must throw OverflowException.");

        // Quantity overflow (int sum overflow)
        PurchaseLineRequest[] qtyOverflowItems =
        [
            new(1, "B-1", null, FixedToday.AddDays(30), int.MaxValue, 0.01m, 0.02m),
            new(2, "B-2", null, FixedToday.AddDays(30), 1, 0.01m, 0.02m)
        ];
        AssertThrows<OverflowException>(
            () => calc.CalculateSummary(qtyOverflowItems, 0m),
            "Total quantity exceeding int.MaxValue must throw OverflowException.");

        // Currency formatting
        TestAssert.Equal("LKR 0.00", PurchaseCalculationService.FormatCurrency(0m), "Zero LKR format.");
        TestAssert.Equal("LKR 1,250.00", PurchaseCalculationService.FormatCurrency(1250m), "Thousands LKR format.");
        TestAssert.Equal("LKR 25,000.00", PurchaseCalculationService.FormatCurrency(25000m), "25k LKR format.");

        return Task.CompletedTask;
    }

    private static Task TestValidationAsync()
    {
        PurchaseValidationService validator = new();

        // Missing medicine, empty batch, missing expiry, empty qty/prices
        PurchaseValidationResult missingLine = validator.ValidateLine(
            new PurchaseLineValidationInput(null, "  ", null, null, "", "", ""),
            out PurchaseLineRequest? nullLine,
            out _,
            currentDate: FixedToday);
        TestAssert.True(!missingLine.IsValid && nullLine is null, "Empty line must be invalid.");
        TestAssert.True(!string.IsNullOrEmpty(missingLine.GetFieldError(PurchaseValidationService.Fields.Medicine)), "Missing medicine error.");
        TestAssert.True(!string.IsNullOrEmpty(missingLine.GetFieldError(PurchaseValidationService.Fields.BatchNumber)), "Missing batch error.");
        TestAssert.True(!string.IsNullOrEmpty(missingLine.GetFieldError(PurchaseValidationService.Fields.ExpiryDate)), "Missing expiry error.");
        TestAssert.True(!string.IsNullOrEmpty(missingLine.GetFieldError(PurchaseValidationService.Fields.Quantity)), "Missing quantity error.");
        TestAssert.True(!string.IsNullOrEmpty(missingLine.GetFieldError(PurchaseValidationService.Fields.UnitPurchasePrice)), "Missing buy price error.");
        TestAssert.True(!string.IsNullOrEmpty(missingLine.GetFieldError(PurchaseValidationService.Fields.UnitSellingPrice)), "Missing sell price error.");

        // Batch > 60 chars, expired today, expired in past, mfg >= expiry
        PurchaseValidationResult badBatchAndExpiry = validator.ValidateLine(
            new PurchaseLineValidationInput(
                MedicineId: 1,
                BatchNumber: new string('B', 61),
                ManufactureDate: FixedToday.AddDays(10),
                ExpiryDate: FixedToday,
                QuantityText: "0",
                UnitPurchasePriceText: "-5",
                UnitSellingPriceText: "-1"),
            out _,
            out _,
            currentDate: FixedToday);
        TestAssert.True(!badBatchAndExpiry.IsValid, "Invalid batch/expiry/qty/prices must fail.");
        TestAssert.True(!string.IsNullOrEmpty(badBatchAndExpiry.GetFieldError(PurchaseValidationService.Fields.BatchNumber)), "Batch > 60 error.");
        TestAssert.True(!string.IsNullOrEmpty(badBatchAndExpiry.GetFieldError(PurchaseValidationService.Fields.ExpiryDate)), "Expiry == today error.");
        TestAssert.True(!string.IsNullOrEmpty(badBatchAndExpiry.GetFieldError(PurchaseValidationService.Fields.ManufactureDate)), "Mfg >= Expiry error.");
        TestAssert.True(!string.IsNullOrEmpty(badBatchAndExpiry.GetFieldError(PurchaseValidationService.Fields.Quantity)), "Zero qty error.");
        TestAssert.True(!string.IsNullOrEmpty(badBatchAndExpiry.GetFieldError(PurchaseValidationService.Fields.UnitPurchasePrice)), "Negative buy price error.");
        TestAssert.True(!string.IsNullOrEmpty(badBatchAndExpiry.GetFieldError(PurchaseValidationService.Fields.UnitSellingPrice)), "Negative sell price error.");

        // Negative & fractional quantity
        PurchaseValidationResult negQty = validator.ValidateLine(
            new PurchaseLineValidationInput(1, "B1", null, FixedToday.AddDays(30), "-4", "10", "15"),
            out _,
            out _,
            currentDate: FixedToday);
        TestAssert.True(!negQty.IsValid && !string.IsNullOrEmpty(negQty.GetFieldError(PurchaseValidationService.Fields.Quantity)), "Negative qty rejected.");

        PurchaseValidationResult fracQty = validator.ValidateLine(
            new PurchaseLineValidationInput(1, "B1", null, FixedToday.AddDays(30), "2.5", "10", "15"),
            out _,
            out _,
            currentDate: FixedToday);
        TestAssert.True(!fracQty.IsValid && fracQty.GetFieldError(PurchaseValidationService.Fields.Quantity).Contains("whole number", StringComparison.OrdinalIgnoreCase),
            "Fractional qty rejected with clear message.");

        // Non-blocking warning when selling < purchase
        PurchaseValidationResult lowSellValid = validator.ValidateLine(
            new PurchaseLineValidationInput(1, "B1", FixedToday.AddDays(-10), FixedToday.AddDays(60), "5", "100.00", "85.00"),
            out PurchaseLineRequest? validLowSellLine,
            out _,
            currentDate: FixedToday);
        TestAssert.True(lowSellValid.IsValid && validLowSellLine is not null, "Selling < purchase should remain valid (non-blocking).");
        TestAssert.True(lowSellValid.Warnings.Count == 1, "Selling < purchase should emit a warning.");

        // Duplicate (MedicineId, BatchNumber) case-insensitive check + self-exclusion on edit
        Guid existingKey = Guid.NewGuid();
        PurchaseLineDuplicateKey[] existing = [new(existingKey, 1, "BATCH-2026-A")];

        PurchaseValidationResult dupCheck = validator.ValidateLine(
            new PurchaseLineValidationInput(1, "  batch-2026-a  ", null, FixedToday.AddDays(60), "5", "10", "12"),
            out _,
            out _,
            existingLines: existing,
            editingLineKey: null,
            currentDate: FixedToday);
        TestAssert.True(!dupCheck.IsValid, "Case-insensitive duplicate batch must fail.");
        TestAssert.Equal(PurchaseValidationService.DuplicateLineErrorMessage,
            dupCheck.GetFieldError(PurchaseValidationService.Fields.BatchNumber),
            "Exact duplicate message required.");

        PurchaseValidationResult selfEditCheck = validator.ValidateLine(
            new PurchaseLineValidationInput(1, "batch-2026-a", null, FixedToday.AddDays(60), "8", "10", "12"),
            out _,
            out _,
            existingLines: existing,
            editingLineKey: existingKey,
            currentDate: FixedToday);
        TestAssert.True(selfEditCheck.IsValid, "Editing the same line must exclude itself from duplicate check.");

        // Header validation: missing supplier, missing date, empty items, invoice > 60, notes > 500
        PurchaseValidationResult badHeader = validator.ValidatePurchase(
            new PurchaseDraftValidationInput(
                SupplierId: null,
                PurchaseDate: null,
                SupplierInvoiceNumber: new string('I', 61),
                Notes: new string('N', 501),
                DiscountAmountText: "0",
                Items: Array.Empty<PurchaseLineRequest>()),
            out PurchaseCreateRequest? nullReq,
            out _,
            currentDate: FixedToday);
        TestAssert.True(!badHeader.IsValid && nullReq is null, "Invalid header must fail.");
        TestAssert.True(!string.IsNullOrEmpty(badHeader.GetFieldError(PurchaseValidationService.Fields.Supplier)), "Missing supplier error.");
        TestAssert.True(!string.IsNullOrEmpty(badHeader.GetFieldError(PurchaseValidationService.Fields.PurchaseDate)), "Missing date error.");
        TestAssert.True(!string.IsNullOrEmpty(badHeader.GetFieldError(PurchaseValidationService.Fields.SupplierInvoiceNumber)), "Invoice > 60 error.");
        TestAssert.True(!string.IsNullOrEmpty(badHeader.GetFieldError(PurchaseValidationService.Fields.Notes)), "Notes > 500 error.");
        TestAssert.True(!string.IsNullOrEmpty(badHeader.GetFieldError(PurchaseValidationService.Fields.Items)), "Empty items error.");

        return Task.CompletedTask;
    }

    private static async Task TestViewModelLineManagementAsync()
    {
        TestContext ctx = CreateAuthorizedContext(SystemRoleNames.InventoryManager);
        PurchaseEntryViewModel vm = ctx.EntryVm;
        await vm.InitializeAsync();

        TestAssert.Equal(PurchaseEntryViewModel.DefaultPurchaseNumberDisplay, vm.PurchaseNumberDisplay, "Purchase number display.");
        TestAssert.True(!vm.RecordAndReceivePurchaseCommand.CanExecute(null), "Record & Receive must remain disabled in Prompt 03.");

        vm.SelectedSupplier = vm.AvailableSuppliers[0];

        // Add Item A: 10 x 100.00 = 1,000.00
        vm.SelectedMedicine = vm.MedicineSearchResults[0];
        vm.BatchNumber = "LOT-A1";
        vm.ManufactureDate = FixedToday.AddDays(-30).ToDateTime(TimeOnly.MinValue);
        vm.ExpiryDate = FixedToday.AddMonths(12).ToDateTime(TimeOnly.MinValue);
        vm.Quantity = "10";
        vm.UnitPurchasePrice = "100.00";
        vm.UnitSellingPrice = "140.00";

        TestAssert.True(vm.AddPurchaseItem(), "Adding Item A should succeed.");
        TestAssert.Equal(1, vm.PurchaseItems.Count, "1 item in grid.");
        TestAssert.Equal(1000.00m, vm.Subtotal, "Subtotal after Item A.");
        TestAssert.Equal(string.Empty, vm.BatchNumber, "Item entry cleared after add.");
        TestAssert.True(vm.SelectedSupplier is not null, "Header supplier preserved after add.");

        // Duplicate prevention in VM
        vm.SelectedMedicine = vm.MedicineSearchResults[0];
        vm.BatchNumber = "lot-a1";
        vm.ExpiryDate = FixedToday.AddMonths(12).ToDateTime(TimeOnly.MinValue);
        vm.Quantity = "2";
        vm.UnitPurchasePrice = "100.00";
        vm.UnitSellingPrice = "140.00";
        TestAssert.True(!vm.AddPurchaseItem(), "Duplicate medicine + batch must be rejected.");
        TestAssert.Equal(PurchaseValidationService.DuplicateLineErrorMessage, vm.BatchNumberError, "Duplicate line message set.");

        // Add Item B: 5 x 250.00 = 1,250.00
        vm.SelectedMedicine = vm.MedicineSearchResults[1];
        vm.BatchNumber = "LOT-B1";
        vm.ExpiryDate = FixedToday.AddMonths(18).ToDateTime(TimeOnly.MinValue);
        vm.Quantity = "5";
        vm.UnitPurchasePrice = "250.00";
        vm.UnitSellingPrice = "320.00";
        TestAssert.True(vm.AddPurchaseItem(), "Adding Item B should succeed.");

        TestAssert.Equal(2, vm.TotalItemCount, "2 lines.");
        TestAssert.Equal(15, vm.TotalQuantity, "15 total units.");
        TestAssert.Equal(2250.00m, vm.Subtotal, "Subtotal 2250.00.");

        // Apply discount 1500.00 -> valid while subtotal is 2250.00
        vm.DiscountAmount = "1500.00";
        TestAssert.Equal(750.00m, vm.GrandTotal, "Grand total 2250 - 1500 = 750.");
        TestAssert.Equal(string.Empty, vm.DiscountError, "Discount 1500 <= 2250 is valid.");

        // Edit Item A in place (change qty 10 -> 8, price 100 -> 100 -> line total 800, subtotal 2050)
        PurchaseLineViewModel itemA = vm.PurchaseItems[0];
        vm.BeginEditPurchaseItem(itemA);
        TestAssert.True(vm.IsEditingLine, "Editing mode active.");
        TestAssert.True(!vm.AddPurchaseItemCommand.CanExecute(null), "Add command disabled during edit.");
        TestAssert.True(vm.UpdatePurchaseItemCommand.CanExecute(null), "Update command enabled during edit.");
        vm.Quantity = "8";
        TestAssert.True(vm.UpdatePurchaseItem(), "Updating Item A should succeed without duplicate error.");
        TestAssert.Equal(2, vm.PurchaseItems.Count, "Edit must update existing line, not duplicate.");
        TestAssert.Equal(800.00m, itemA.LineTotal, "Edited line total updated to 800.00.");
        TestAssert.Equal(2050.00m, vm.Subtotal, "Subtotal recalculated to 2050.00.");
        TestAssert.Equal(550.00m, vm.GrandTotal, "Grand total recalculated to 550.00.");

        // Remove Item B (1250.00) -> new subtotal 800.00, existing discount 1500.00 now exceeds subtotal!
        ctx.DialogService.NextConfirmResult = false;
        TestAssert.True(!vm.RemovePurchaseItem(vm.PurchaseItems[1]), "Cancelling removal confirmation keeps item.");
        TestAssert.Equal(2, vm.PurchaseItems.Count, "Item B retained.");

        ctx.DialogService.NextConfirmResult = true;
        TestAssert.True(vm.RemovePurchaseItem(vm.PurchaseItems[1]), "Confirming removal removes item.");
        TestAssert.Equal(1, vm.PurchaseItems.Count, "1 item remains.");
        TestAssert.Equal(800.00m, vm.Subtotal, "Subtotal is now 800.00.");
        TestAssert.Equal("1500.00", vm.DiscountAmount, "User discount text must NOT be silently changed.");
        TestAssert.True(!string.IsNullOrEmpty(vm.DiscountError), "Discount exceeding new subtotal must show error.");
        TestAssert.True(!vm.TryBuildValidatedRequest(out _, out _), "Invalid discount must block valid request.");
        TestAssert.True(!vm.RecordAndReceivePurchaseCommand.CanExecute(null), "Record & Receive stays disabled.");
    }

    private static async Task TestRequestSnapshotAsync()
    {
        TestContext ctx = CreateAuthorizedContext(SystemRoleNames.Administrator);
        PurchaseEntryViewModel vm = ctx.EntryVm;
        await vm.InitializeAsync();

        vm.SelectedSupplier = vm.AvailableSuppliers[0];
        vm.PurchaseDate = FixedToday.ToDateTime(TimeOnly.MinValue);
        vm.SupplierInvoiceNumber = "   "; // Should normalize to null
        vm.Notes = "  Deliver to cold storage shelf A  ";

        vm.SelectedMedicine = vm.MedicineSearchResults[0];
        vm.BatchNumber = "  B-SNAP-01 ";
        vm.ExpiryDate = FixedToday.AddMonths(6).ToDateTime(TimeOnly.MinValue);
        vm.Quantity = "4";
        vm.UnitPurchasePrice = "10.005"; // Normalizes AwayFromZero to 10.01
        vm.UnitSellingPrice = "15.125";  // Normalizes AwayFromZero to 15.13
        TestAssert.True(vm.AddPurchaseItem(), "Line add succeeds.");

        vm.DiscountAmount = "5.005"; // Normalizes to 5.01

        bool built = vm.TryBuildValidatedRequest(out PurchaseCreateRequest? snapshot, out PurchaseValidationResult result);
        TestAssert.True(built && result.IsValid && snapshot is not null, "Valid draft must build request snapshot.");
        TestAssert.Equal(vm.AvailableSuppliers[0].SupplierId, snapshot!.SupplierId, "SupplierId preserved.");
        TestAssert.True(snapshot.SupplierInvoiceNumber is null, "Blank invoice number must normalize to null.");
        TestAssert.Equal("Deliver to cold storage shelf A", snapshot.Notes, "Notes trimmed.");
        TestAssert.True(snapshot.PurchaseNumber is null, "PurchaseNumber must remain null until Prompt 04 service assigns it.");
        TestAssert.Equal(5.01m, snapshot.DiscountAmount, "Discount normalized.");
        TestAssert.Equal(1, snapshot.Items.Count, "Snapshot has 1 line.");
        TestAssert.Equal("B-SNAP-01", snapshot.Items[0].BatchNumber, "Batch trimmed.");
        TestAssert.Equal(10.01m, snapshot.Items[0].UnitPurchasePrice, "Normalized unit purchase price passed.");
        TestAssert.Equal(15.13m, snapshot.Items[0].UnitSellingPrice, "Normalized unit selling price passed.");

        // Mutating UI collection afterwards must NOT mutate previously built snapshot
        vm.PurchaseItems.Clear();
        TestAssert.Equal(1, snapshot.Items.Count, "Snapshot items must remain immutable after UI mutation.");
    }

    private static async Task TestUnsavedChangeProtectionAsync()
    {
        TestContext ctx = CreateAuthorizedContext(SystemRoleNames.InventoryManager);
        PurchasesViewModel purchasesVm = ctx.PurchasesVm;

        TestAssert.True(!purchasesVm.HasUnsavedChanges, "Overview starts clean.");
        await purchasesVm.OpenNewPurchaseAsync();
        TestAssert.True(purchasesVm.IsCreatingPurchase, "Purchase entry opened.");
        TestAssert.True(!purchasesVm.HasUnsavedChanges, "Freshly loaded form has no unsaved changes.");

        // Edit header -> dirty
        purchasesVm.PurchaseEntry.SupplierInvoiceNumber = "SUP-INV-99";
        TestAssert.True(purchasesVm.PurchaseEntry.HasUnsavedChanges, "Entry tracks unsaved changes.");
        TestAssert.True(purchasesVm.HasUnsavedChanges, "Parent PurchasesViewModel propagates IUnsavedChangesAware.");

        // Cancel declined -> stays on form and keeps edits
        ctx.DialogService.NextConfirmResult = false;
        TestAssert.True(!purchasesVm.PurchaseEntry.CancelPurchase(), "Declining discard must cancel close.");
        TestAssert.True(purchasesVm.IsCreatingPurchase && purchasesVm.HasUnsavedChanges, "Draft retained.");
        TestAssert.Equal("Discard Unsaved Purchase?", ctx.DialogService.LastConfirmTitle, "Discard title matches.");

        // Shell navigation guard when trying to leave Purchases via MainViewModel
        NavigationService nav = new(ctx.AuthService);
        nav.Register(NavigationKey.Dashboard, () => new MediCarePharmacy.ViewModels.Dashboard.DashboardViewModel(ctx.AuthService));
        nav.Register(NavigationKey.Purchases, () => purchasesVm);
        LogoutService logoutService = new(ctx.Session, ctx.DialogService, PendingOperationTracker.Shared);
        MainViewModel shell = new(nav, ctx.Session, ctx.AuthService, ctx.DialogService, logoutService);

        nav.NavigateTo(NavigationKey.Purchases);
        TestAssert.Equal(NavigationKey.Purchases, nav.CurrentKey, "Navigated to Purchases.");

        ctx.DialogService.NextConfirmResult = false;
        shell.NavigateCommand.Execute(NavigationKey.Dashboard);
        TestAssert.Equal(NavigationKey.Purchases, nav.CurrentKey, "Declining sidebar discard must keep user on Purchases.");

        // LogoutService check while dirty
        ctx.DialogService.NextConfirmResult = false;
        bool loggedOutDeclined = await logoutService.LogoutAsync(nav);
        TestAssert.True(!loggedOutDeclined && ctx.Session.HasValidSession() && purchasesVm.HasUnsavedChanges,
            "Declining logout must preserve unsaved purchase and active session.");

        // Confirm cancel -> discards & returns to overview
        ctx.DialogService.NextConfirmResult = true;
        TestAssert.True(purchasesVm.PurchaseEntry.CancelPurchase(), "Confirming discard closes purchase entry.");
        TestAssert.True(!purchasesVm.IsCreatingPurchase && !purchasesVm.HasUnsavedChanges, "Returned to overview clean.");
        TestAssert.Equal(string.Empty, purchasesVm.PurchaseEntry.SupplierInvoiceNumber, "Form reset cleanly.");

        shell.Detach();
    }

    private static async Task TestLookupErrorsAndStaleSearchAsync()
    {
        TestContext ctx = CreateAuthorizedContext(SystemRoleNames.InventoryManager);
        PurchaseEntryViewModel vm = ctx.EntryVm;

        // 1. Supplier lookup failure preserves draft and exposes retry
        vm.SupplierInvoiceNumber = "KEEP-ME-123";
        ctx.SupplierLookup.ThrowOnNextCall = new InvalidOperationException("Unable to reach MySQL server.");
        await vm.LoadSuppliersAsync();
        TestAssert.True(vm.HasSupplierLookupError, "Supplier error displayed.");
        TestAssert.Equal("KEEP-ME-123", vm.SupplierInvoiceNumber, "Draft preserved on supplier error.");

        // Retry succeeds with empty active list -> shows helpful empty state message
        ctx.SupplierLookup.ActiveSuppliers = [];
        await vm.LoadSuppliersAsync();
        TestAssert.True(!vm.HasSupplierLookupError && vm.HasNoActiveSuppliers, "Empty active supplier notice shown.");
        TestAssert.True(vm.SuppliersEmptyMessage.Contains("active supplier", StringComparison.OrdinalIgnoreCase),
            "Empty supplier guidance explains creating an active supplier.");

        // 2. Medicine lookup failure preserves draft
        ctx.MedicineLookup.ThrowOnNextCall = new InvalidOperationException("Medicine catalog temporarily unavailable.");
        await vm.SearchMedicinesAsync();
        TestAssert.True(vm.HasMedicineLookupError, "Medicine lookup error displayed.");
        TestAssert.Equal("KEEP-ME-123", vm.SupplierInvoiceNumber, "Draft preserved on medicine error.");

        // 3. Stale async medicine search protection: slow query #1 must not overwrite faster query #2
        TaskCompletionSource<IReadOnlyList<MedicineLookupItem>> slowSearchTcs = new();
        MedicineLookupItem fastItem = new(99, "FAST-01", "FastGeneric", "FastBrand", 1, "Cat", "500mg", "Tab", "Tab", 10, false, null, 20, true);
        MedicineLookupItem staleItem = new(88, "STALE-01", "StaleGeneric", "StaleBrand", 1, "Cat", "500mg", "Tab", "Tab", 10, false, null, 20, true);

        ctx.MedicineLookup.CustomSearchHandler = (term, _) =>
        {
            if (term == "slow")
            {
                return slowSearchTcs.Task;
            }

            return Task.FromResult<IReadOnlyList<MedicineLookupItem>>([fastItem]);
        };

        vm.MedicineSearchText = "slow";
        Task slowTask = vm.SearchMedicinesAsync();

        vm.MedicineSearchText = "fast";
        await vm.SearchMedicinesAsync();
        TestAssert.Equal(1, vm.MedicineSearchResults.Count, "Fast search populated.");
        TestAssert.Equal("FAST-01", vm.MedicineSearchResults[0].MedicineCode, "Fast search result shown.");

        // Now complete the stale first search
        slowSearchTcs.SetResult([staleItem]);
        await slowTask;

        TestAssert.Equal(1, vm.MedicineSearchResults.Count, "Stale search must not append.");
        TestAssert.Equal("FAST-01", vm.MedicineSearchResults[0].MedicineCode, "Stale search must NOT overwrite newer search results.");
    }

    private static async Task TestAuthorizationAsync()
    {
        // Administrator -> allowed
        TestContext adminCtx = CreateAuthorizedContext(SystemRoleNames.Administrator);
        TestAssert.True(adminCtx.PurchasesVm.CanManagePurchases && adminCtx.PurchasesVm.CanReceiveStock,
            "Administrator must have ManagePurchases & ReceiveStock.");
        await adminCtx.PurchasesVm.OpenNewPurchaseAsync();
        TestAssert.True(adminCtx.PurchasesVm.IsCreatingPurchase, "Admin can open purchase entry.");

        // Inventory Manager -> allowed
        TestContext invMgrCtx = CreateAuthorizedContext(SystemRoleNames.InventoryManager);
        TestAssert.True(invMgrCtx.PurchasesVm.CanManagePurchases && invMgrCtx.PurchasesVm.CanReceiveStock,
            "Inventory Manager must have ManagePurchases & ReceiveStock.");
        await invMgrCtx.PurchasesVm.OpenNewPurchaseAsync();
        TestAssert.True(invMgrCtx.PurchasesVm.IsCreatingPurchase, "Inventory Manager can open purchase entry.");

        // Pharmacist -> denied under revised 4-role matrix
        TestContext pharmCtx = CreateAuthorizedContext(SystemRoleNames.Pharmacist);
        TestAssert.True(!pharmCtx.PurchasesVm.CanManagePurchases && !pharmCtx.PurchasesVm.CanReceiveStock && pharmCtx.PurchasesVm.IsAccessDenied,
            "Pharmacist must be denied ManagePurchases & ReceiveStock.");
        await pharmCtx.PurchasesVm.OpenNewPurchaseAsync();
        TestAssert.True(!pharmCtx.PurchasesVm.IsCreatingPurchase, "Pharmacist cannot open purchase entry.");

        // Cashier -> denied
        TestContext cashierCtx = CreateAuthorizedContext(SystemRoleNames.Cashier);
        TestAssert.True(!cashierCtx.PurchasesVm.CanManagePurchases && cashierCtx.PurchasesVm.IsAccessDenied,
            "Cashier must be denied ManagePurchases.");
        await cashierCtx.PurchasesVm.OpenNewPurchaseAsync();
        TestAssert.True(!cashierCtx.PurchasesVm.IsCreatingPurchase, "Cashier cannot open purchase entry.");
        TestAssert.True(cashierCtx.DialogService.AccessDeniedCount >= 1, "Cashier denial dialog shown.");
        TestAssert.True(!cashierCtx.EntryVm.TryBuildValidatedRequest(out _, out _), "Cashier cannot build purchase request.");

        // Unauthenticated -> denied
        TestContext unauthCtx = CreateAuthorizedContext(roleName: null);
        TestAssert.True(!unauthCtx.PurchasesVm.CanManagePurchases && unauthCtx.PurchasesVm.IsAccessDenied,
            "Unauthenticated user must be denied.");
        await unauthCtx.EntryVm.LoadSuppliersAsync();
        TestAssert.Equal(0, unauthCtx.EntryVm.AvailableSuppliers.Count, "Unauthenticated user must not load suppliers.");

        // Expired / invalidated session -> denied immediately
        invMgrCtx.Session.ExpireSession();
        TestAssert.True(!invMgrCtx.PurchasesVm.CanManagePurchases && !invMgrCtx.EntryVm.CanManagePurchases,
            "Expired session must immediately revoke purchase permissions.");
        TestAssert.True(!invMgrCtx.EntryVm.TryBuildValidatedRequest(out _, out _),
            "Expired session must not produce a validated purchase request.");
    }

    private static TestContext CreateAuthorizedContext(string? roleName)
    {
        SessionService session = new();
        if (!string.IsNullOrWhiteSpace(roleName))
        {
            ((ISessionInitializer)session).InitializeSession(new User
            {
                UserId = 10,
                RoleId = roleName == SystemRoleNames.Administrator ? 1u : roleName == SystemRoleNames.Pharmacist ? 2u : roleName == SystemRoleNames.InventoryManager ? 4u : 3u,
                RoleName = roleName,
                IsRoleActive = true,
                Username = $"test_{roleName.ToLowerInvariant()}",
                FullName = $"Test {roleName}",
                IsActive = true
            }, DateTime.UtcNow);
        }

        AuthorizationService auth = new(session, session, new AlwaysValidAccountRevalidator(session));
        FakeDialogService dialog = new();
        FakeSupplierLookupService supplierLookup = new();
        FakeMedicineLookupService medicineLookup = new();
        FakeSettingsService settings = new();

        PurchasesViewModel purchasesVm = new(
            supplierLookupService: supplierLookup,
            medicineLookupService: medicineLookup,
            authorizationService: auth,
            dialogService: dialog,
            settingsService: settings,
            todayProvider: () => FixedToday,
            searchDebounceDelay: TimeSpan.Zero);

        return new TestContext(session, auth, dialog, supplierLookup, medicineLookup, purchasesVm, purchasesVm.PurchaseEntry);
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

    private sealed record TestContext(
        SessionService Session,
        AuthorizationService AuthService,
        FakeDialogService DialogService,
        FakeSupplierLookupService SupplierLookup,
        FakeMedicineLookupService MedicineLookup,
        PurchasesViewModel PurchasesVm,
        PurchaseEntryViewModel EntryVm);

    private static void AssertThrows<TException>(Action action, string message) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"{message} Expected {typeof(TException).Name}.");
    }

    private sealed class AlwaysValidAccountRevalidator : IAccountStatusRevalidator
    {
        public AlwaysValidAccountRevalidator(SessionService _) { }

        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountRevalidationResult(AccountRevalidationOutcome.Valid));
    }

    private sealed class FakeDialogService : IDialogService
    {
        public bool NextConfirmResult { get; set; } = true;
        public string? LastConfirmTitle { get; private set; }
        public int AccessDeniedCount { get; private set; }

        public bool Confirm(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel", bool isDestructive = false)
        {
            LastConfirmTitle = title;
            return NextConfirmResult;
        }

        public void ShowAccessDenied(string? message = null) => AccessDeniedCount++;
    }

    private sealed class FakeSettingsService : ISettingsService
    {
        public string SettingsFilePath => "in-memory-settings.json";
        public ApplicationSettings CurrentSettings { get; } = ApplicationSettings.CreateDefault();
        public bool LastLoadRecoveredFromCorruption => false;
        public string LastLoadMessage => "Default";
        public event EventHandler<ApplicationSettings>? SettingsChanged { add { } remove { } }
        public ApplicationSettings GetCurrentSettings() => CurrentSettings;
        public UserDisplayPreferences GetUserPreferences() => new();
        public WorkstationAdminSettings GetWorkstationAdminSettings() => new();
        public Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new SettingsLoadResult(CurrentSettings, false, false, "Default"));
        public IReadOnlyDictionary<string, string> ValidateSettings(ApplicationSettings settings) =>
            new Dictionary<string, string>();
        public Task<SettingsSaveResult> SaveSettingsAsync(ApplicationSettings settings, CancellationToken cancellationToken = default) =>
            Task.FromResult(SettingsSaveResult.Succeeded(CurrentSettings, "Saved"));
        public Task<SettingsSaveResult> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(SettingsSaveResult.Succeeded(CurrentSettings, "Reset"));
    }

    private sealed class FakeSupplierLookupService : ISupplierLookupService
    {
        public Exception? ThrowOnNextCall { get; set; }

        public IReadOnlyList<SupplierLookupItem> ActiveSuppliers { get; set; } =
        [
            new(1, "SUP-001", "Lanka Pharma Distributors"),
            new(2, "SUP-002", "Ceylon MedSupply (Pvt) Ltd")
        ];

        public Task<IReadOnlyList<SupplierLookupItem>> SearchActiveSuppliersAsync(string? searchTerm = null, CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            if (string.IsNullOrWhiteSpace(searchTerm))
            {
                return Task.FromResult(ActiveSuppliers);
            }

            IReadOnlyList<SupplierLookupItem> filtered = ActiveSuppliers
                .Where(s => s.SupplierCode.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                            || s.SupplierName.Contains(searchTerm, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            return Task.FromResult(filtered);
        }

        public Task<SupplierLookupItem?> GetActiveSupplierByIdAsync(uint supplierId, CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(ActiveSuppliers.FirstOrDefault(s => s.SupplierId == supplierId));
        }

        public Task<IReadOnlyList<SupplierLookupItem>> GetActiveSuppliersAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(ActiveSuppliers);
        }

        public Task<SupplierLookupItem?> GetSupplierReferenceByIdAsync(uint supplierId, CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(ActiveSuppliers.FirstOrDefault(s => s.SupplierId == supplierId));
        }

        private void ThrowIfConfigured()
        {
            if (ThrowOnNextCall is not null)
            {
                Exception ex = ThrowOnNextCall;
                ThrowOnNextCall = null;
                throw ex;
            }
        }
    }

    private sealed class FakeMedicineLookupService : IMedicineLookupService
    {
        public Exception? ThrowOnNextCall { get; set; }

        public Func<string?, CancellationToken, Task<IReadOnlyList<MedicineLookupItem>>>? CustomSearchHandler { get; set; }

        public IReadOnlyList<MedicineLookupItem> ActiveMedicines { get; set; } =
        [
            new(101, "MED-001", "Paracetamol", "Panadol", 1, "Analgesics", "500mg", "Tablet", "Tablet", 50, false, "4790001001", 120, true),
            new(102, "MED-002", "Amoxicillin", "Amoxil", 2, "Antibiotics", "250mg", "Capsule", "Capsule", 30, true, "4790001002", 45, true)
        ];

        public Task<IReadOnlyList<MedicineLookupItem>> SearchActiveMedicinesAsync(string? searchTerm = null, uint? categoryId = null, CancellationToken cancellationToken = default)
        {
            if (ThrowOnNextCall is not null)
            {
                Exception ex = ThrowOnNextCall;
                ThrowOnNextCall = null;
                throw ex;
            }

            if (CustomSearchHandler is not null)
            {
                return CustomSearchHandler(searchTerm, cancellationToken);
            }

            if (string.IsNullOrWhiteSpace(searchTerm))
            {
                return Task.FromResult(ActiveMedicines);
            }

            IReadOnlyList<MedicineLookupItem> filtered = ActiveMedicines
                .Where(m => m.MedicineCode.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                            || m.GenericName.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                            || m.BrandName.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                            || (m.Barcode?.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) ?? false))
                .ToArray();
            return Task.FromResult(filtered);
        }

        public Task<MedicineLookupItem?> GetByIdAsync(uint medicineId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ActiveMedicines.FirstOrDefault(m => m.MedicineId == medicineId));

        public Task<MedicineLookupItem?> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default) =>
            Task.FromResult(ActiveMedicines.FirstOrDefault(m => string.Equals(m.Barcode, barcode, StringComparison.OrdinalIgnoreCase)));

        public Task<MedicineLookupItem?> GetByCodeAsync(string medicineCode, CancellationToken cancellationToken = default) =>
            Task.FromResult(ActiveMedicines.FirstOrDefault(m => string.Equals(m.MedicineCode, medicineCode, StringComparison.OrdinalIgnoreCase)));
    }
}
