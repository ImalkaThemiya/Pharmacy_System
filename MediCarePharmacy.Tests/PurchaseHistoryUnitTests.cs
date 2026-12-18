using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Contracts;
using MediCarePharmacy.ViewModels.Purchasing;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Non-destructive in-memory unit tests for Member 03 Prompt 05 (Purchase History ViewModel,
/// search & combined filters, date-range validation, stale async protection, summary cards,
/// PurchaseDetailsViewModel, receipt/supplier View Details hooks, and RBAC enforcement).
/// </summary>
internal static class PurchaseHistoryUnitTests
{
    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("PHIST-01: PurchasesViewModel search, combined filters, date validation, Clear & stale async guard", TestHistoryFiltersAndStaleSearchAsync, record);
        await RunCaseAsync("PHIST-02: PurchaseDetailsViewModel & PurchaseReceiptViewModel View Details + inactive record preservation", TestDetailsAndReceiptHooksAsync, record);
        await RunCaseAsync("PHIST-03: SupplierDetailsViewModel View Details hook & auto-refresh after successful purchase receipt", TestSupplierHookAndAutoRefreshAsync, record);
        await RunCaseAsync("PHIST-04: PurchaseService history/summary/details RBAC enforcement & date-range guard", TestServiceAuthorizationAndDateRangeAsync, record);
        await RunCaseAsync("PHIST-05: Empty search results & error recovery with Retry", TestEmptyAndErrorStatesAsync, record);
    }

    private static async Task TestHistoryFiltersAndStaleSearchAsync()
    {
        SessionService session = CreateSession(SystemRoleNames.InventoryManager);
        AuthorizationService auth = new(session, session, new ValidRevalidator());
        FakeHistoryPurchaseService purchaseSvc = new();
        FakeHistoryDialogService dialogSvc = new();
        FakePurchaseDialogs purchaseDialogs = new();

        PurchasesViewModel vm = new(
            new StubSupplierLookup(),
            new StubMedicineLookup(),
            auth,
            dialogSvc,
            searchDebounceDelay: TimeSpan.Zero,
            purchaseService: purchaseSvc,
            purchaseDialogService: purchaseDialogs);

        await vm.InitializeAsync();

        TestAssert.Equal(3, vm.Purchases.Count, "All 3 sample purchases loaded.");
        TestAssert.Equal(3, vm.SupplierFilters.Count, "All Suppliers + 1 active + 1 inactive supplier loaded.");
        TestAssert.True(vm.SupplierFilters[2].DisplayName.Contains("(Inactive)", StringComparison.Ordinal),
            "Historical inactive supplier clearly labeled in filter.");
        TestAssert.Equal(3, vm.TotalPurchasesCount, "Total purchases card == 3.");
        TestAssert.Equal(1, vm.ReceivedPurchasesCount, "Received purchases card == 1.");
        TestAssert.Equal(2000.00m, vm.TotalReceivedExpenditureLkr, "Received expenditure excludes PENDING and CANCELLED.");
        TestAssert.Equal("LKR 2,000.00", vm.TotalReceivedExpenditureDisplay, "LKR format on summary card.");

        // Invalid date range (FromDate > ToDate) blocks query and shows DateRangeError
        int queriesBeforeBadDate = purchaseSvc.SearchCallCount;
        vm.FromDate = new DateTime(2026, 12, 20);
        vm.ToDate = new DateTime(2026, 12, 10);
        TestAssert.True(vm.HasDateRangeError, "FromDate > ToDate must display date range error.");

        // Valid combined filter (Supplier + Status + Date range)
        vm.FromDate = new DateTime(2026, 12, 01);
        vm.ToDate = new DateTime(2026, 12, 31);
        TestAssert.True(!vm.HasDateRangeError, "Valid date range clears error.");
        vm.SelectedSupplierFilter = vm.SupplierFilters[2]; // Historical inactive supplier
        vm.SelectedStatusFilter = vm.StatusFilters[2]; // Pending
        await vm.LoadHistoryAsync();
        TestAssert.Equal(2u, purchaseSvc.LastCriteria?.SupplierId, "Inactive supplier filter passed to service.");
        TestAssert.Equal(PurchaseStatus.Pending, purchaseSvc.LastCriteria?.Status, "Status filter passed.");
        TestAssert.Equal(new DateOnly(2026, 12, 01), purchaseSvc.LastCriteria?.StartDate, "StartDate passed.");
        TestAssert.Equal(new DateOnly(2026, 12, 31), purchaseSvc.LastCriteria?.EndDate, "EndDate passed.");

        // Clear Filters restores defaults
        await vm.ClearFiltersAsync();
        TestAssert.True(!vm.HasActiveFilters, "ClearFilters resets all filters.");
        TestAssert.Equal(3, vm.Purchases.Count, "All records restored after ClearFilters.");

        // Stale async search protection: delayed first search must not overwrite faster second search
        TaskCompletionSource<IReadOnlyList<PurchaseListItem>> slowTcs = new();
        PurchaseListItem fastRow = purchaseSvc.AllPurchases[0];
        PurchaseListItem staleRow = purchaseSvc.AllPurchases[2];

        purchaseSvc.CustomSearch = (criteria, _) =>
        {
            if (criteria?.SearchText == "slow")
            {
                return slowTcs.Task;
            }

            return Task.FromResult<IReadOnlyList<PurchaseListItem>>([fastRow]);
        };

        vm.SearchText = "slow";
        Task slowLoad = vm.LoadHistoryAsync();

        vm.SearchText = "fast";
        await vm.LoadHistoryAsync();
        TestAssert.Equal(1, vm.Purchases.Count, "Fast search result applied.");
        TestAssert.Equal(fastRow.PurchaseNumber, vm.Purchases[0].PurchaseNumber, "Fast PO displayed.");

        slowTcs.SetResult([staleRow]);
        await slowLoad;
        TestAssert.Equal(fastRow.PurchaseNumber, vm.Purchases[0].PurchaseNumber, "Stale search must NOT overwrite newer results.");
    }

    private static async Task TestDetailsAndReceiptHooksAsync()
    {
        PurchaseDetailsDto inactiveDetails = new(
            PurchaseId: 50,
            PurchaseNumber: "PO-20261215-HIST0001",
            SupplierId: 2,
            SupplierCode: "SUP-OLD",
            SupplierName: "Legacy Pharma Distributors",
            RecordedByUserId: 10,
            RecordedByUsername: "pharmacist1",
            RecordedByFullName: "Nimal Perera",
            SupplierInvoiceNumber: "OLD-INV-42",
            PurchaseDate: new DateTime(2026, 12, 15),
            SubtotalAmountLkr: 2250.00m,
            DiscountAmountLkr: 250.00m,
            TotalAmountLkr: 2000.00m,
            Status: PurchaseStatus.Received,
            Notes: "Historical delivery note",
            CreatedAt: new DateTime(2026, 12, 15, 9, 30, 0),
            UpdatedAt: new DateTime(2026, 12, 15, 9, 30, 0),
            Items:
            [
                new PurchaseLineDetailsDto(
                    PurchaseItemId: 101,
                    PurchaseId: 50,
                    MedicineId: 10,
                    MedicineCode: "MED-OLD",
                    GenericName: "Paracetamol",
                    BrandName: "OldBrand",
                    DosageStrength: "500mg",
                    UnitOfMeasure: "Tablet",
                    BatchNumber: "B-HIST-01",
                    ManufactureDate: new DateOnly(2026, 1, 10),
                    ExpiryDate: new DateOnly(2027, 12, 31),
                    Quantity: 10,
                    UnitPurchasePriceLkr: 100.00m,
                    UnitSellingPriceLkr: 150.00m,
                    LineTotalLkr: 1000.00m,
                    BatchId: 501,
                    BatchAvailableQuantity: 7,
                    BatchIsActive: true,
                    MedicineIsActive: false)
            ],
            SupplierIsActive: false,
            SupplierContactPerson: "Kamal",
            SupplierPhone: "011-555-0000");

        PurchaseDetailsViewModel detailsVm = new(inactiveDetails, SupportedDateFormats.IsoDate);
        TestAssert.Equal("PO-20261215-HIST0001", detailsVm.PurchaseNumber, "PO matches.");
        TestAssert.Equal("Inactive", detailsVm.SupplierStatusLabel, "Inactive supplier status preserved.");
        TestAssert.Equal("Nimal Perera (@pharmacist1)", detailsVm.RecordedByDisplay, "Recorded-by display.");
        TestAssert.Equal("LKR 2,000.00", detailsVm.GrandTotalDisplay, "Grand total formatted.");
        TestAssert.Equal(1, detailsVm.Items.Count, "1 line item.");
        TestAssert.True(detailsVm.Items[0].MedicineDisplayName.Contains("[Inactive]", StringComparison.Ordinal),
            "Inactive medicine indicator displayed.");
        TestAssert.True(detailsVm.Items[0].BatchReferenceDisplay.Contains("Batch #501", StringComparison.Ordinal),
            "Linked batch reference displayed.");

        // Receipt dialog ViewPurchaseDetails action
        PurchaseReceiptResult receipt = new(
            50, "PO-20261215-HIST0001", PurchaseStatus.Received, 1, 10, 2250m, 250m, 2000m, [501u],
            2, "Legacy Pharma Distributors", new DateTime(2026, 12, 15), "OLD-INV-42", "Nimal Perera");
        PurchaseReceiptViewModel receiptVm = new(receipt, SupportedDateFormats.IsoDate);
        bool closed = false;
        receiptVm.CloseRequested += (_, _) => closed = true;
        receiptVm.ViewPurchaseDetailsCommand.Execute(null);
        TestAssert.True(closed && receiptVm.SelectedAction == PurchaseReceiptAction.ViewPurchaseDetails,
            "View Purchase Details command sets ViewPurchaseDetails action.");

        // PurchasesViewModel ViewDetailsCommand opens PurchaseDetailsDialog
        SessionService session = CreateSession(SystemRoleNames.InventoryManager);
        AuthorizationService auth = new(session, session, new ValidRevalidator());
        FakeHistoryPurchaseService purchaseSvc = new() { DetailsToReturn = inactiveDetails };
        FakePurchaseDialogs purchaseDialogs = new();

        PurchasesViewModel purchasesVm = new(
            new StubSupplierLookup(),
            new StubMedicineLookup(),
            auth,
            new FakeHistoryDialogService(),
            searchDebounceDelay: TimeSpan.Zero,
            purchaseService: purchaseSvc,
            purchaseDialogService: purchaseDialogs);

        await purchasesVm.InitializeAsync();
        await purchasesVm.ViewPurchaseDetailsAsync(purchasesVm.Purchases[0]);
        TestAssert.Equal(1, purchaseDialogs.DetailsShownCount, "PurchaseDetailsDialog opened once.");
        TestAssert.Equal(50u, purchaseDialogs.LastShownDetails?.PurchaseId, "Correct purchase details passed.");
    }

    private static async Task TestSupplierHookAndAutoRefreshAsync()
    {
        // 1. SupplierDetailsViewModel View Details command invokes callback with PurchaseId
        Supplier supplier = new()
        {
            SupplierId = 1, SupplierCode = "SUP-01", SupplierName = "Lanka Pharma",
            Phone = "011-234-5678", IsActive = true, CreatedAt = DateTime.Today, UpdatedAt = DateTime.Today
        };
        SupplierPurchaseSummaryDto summary = new(1, "SUP-01", "Lanka Pharma", true, 1, 2000m, DateTime.Today, 1);
        PurchaseListItem item = new(88, "PO-20261218-SUP88", 1, "SUP-01", "Lanka Pharma", "INV-88", DateTime.Today, 2, 15, 2250m, 250m, 2000m, PurchaseStatus.Received, "pharm");

        uint? openedPurchaseId = null;
        SupplierDetailsViewModel supplierDetailsVm = new(
            new SupplierDetailsDto(supplier, summary),
            [item],
            SupportedDateFormats.IsoDate,
            id =>
            {
                openedPurchaseId = id;
                return Task.CompletedTask;
            });

        TestAssert.True(supplierDetailsVm.CanViewPurchaseDetails, "View details enabled when callback supplied.");
        supplierDetailsVm.ViewPurchaseDetailsCommand.Execute(supplierDetailsVm.PurchaseHistory[0]);
        await Task.Delay(25);
        TestAssert.Equal(88u, openedPurchaseId, "Supplier purchase history View Details opens Purchase ID 88.");

        // 2. Completing a new purchase triggers automatic Purchase History refresh + View Details from receipt
        SessionService session = CreateSession(SystemRoleNames.InventoryManager);
        AuthorizationService auth = new(session, session, new ValidRevalidator());
        FakeHistoryPurchaseService purchaseSvc = new();
        FakePurchaseDialogs purchaseDialogs = new() { NextReceiptAction = PurchaseReceiptAction.ViewPurchaseDetails };

        PurchasesViewModel purchasesVm = new(
            new StubSupplierLookup(),
            new StubMedicineLookup(),
            auth,
            new FakeHistoryDialogService { NextConfirm = true },
            todayProvider: () => new DateOnly(2026, 12, 18),
            searchDebounceDelay: TimeSpan.Zero,
            purchaseService: purchaseSvc,
            purchaseDialogService: purchaseDialogs);

        await purchasesVm.InitializeAsync();
        int initialSearchCount = purchaseSvc.SearchCallCount;

        await purchasesVm.OpenNewPurchaseAsync();
        PurchaseEntryViewModel entry = purchasesVm.PurchaseEntry;
        entry.SelectedSupplier = entry.AvailableSuppliers[0];
        entry.SelectedMedicine = entry.MedicineSearchResults[0];
        entry.BatchNumber = "LOT-REFRESH-1";
        entry.ExpiryDate = new DateTime(2027, 12, 18);
        entry.Quantity = "10";
        entry.UnitPurchasePrice = "100.00";
        entry.UnitSellingPrice = "140.00";
        TestAssert.True(entry.AddPurchaseItem(), "Line added.");

        bool received = await entry.RecordAndReceivePurchaseAsync();
        await Task.Delay(30);
        TestAssert.True(received, "Purchase received.");
        TestAssert.True(purchaseSvc.SearchCallCount > initialSearchCount, "Purchase history refreshed automatically after receiving.");
        TestAssert.Equal(1, purchaseDialogs.DetailsShownCount, "View Purchase Details from receipt opened PurchaseDetailsDialog.");
        TestAssert.True(!purchasesVm.IsCreatingPurchase, "Returned to Purchase History after viewing receipt details.");
    }

    private static async Task TestServiceAuthorizationAndDateRangeAsync()
    {
        // Cashier denied on SearchPurchasesAsync, GetPurchaseHistorySummaryAsync, GetFilterSuppliersAsync, GetPurchaseDetailsAsync
        SessionService cashierSession = CreateSession(SystemRoleNames.Cashier);
        AuthorizationService cashierAuth = new(cashierSession, cashierSession, new ValidRevalidator());
        PurchaseService cashierSvc = new(
            new DummyTxFactory(),
            new DummyPurchaseRepo(),
            new DummyStockService(),
            cashierAuth,
            cashierSession,
            new PendingOperationTracker());

        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => cashierSvc.SearchPurchasesAsync(), "Cashier denied SearchPurchasesAsync.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => cashierSvc.GetPurchaseHistorySummaryAsync(), "Cashier denied GetPurchaseHistorySummaryAsync.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => cashierSvc.GetFilterSuppliersAsync(), "Cashier denied GetFilterSuppliersAsync.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => cashierSvc.GetPurchaseDetailsAsync(1), "Cashier denied GetPurchaseDetailsAsync.");

        // Unauthenticated denied
        SessionService unauthSession = CreateSession(roleName: null);
        AuthorizationService unauthAuth = new(unauthSession, unauthSession, new ValidRevalidator());
        PurchaseService unauthSvc = new(new DummyTxFactory(), new DummyPurchaseRepo(), new DummyStockService(), unauthAuth, unauthSession, new PendingOperationTracker());
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => unauthSvc.SearchPurchasesAsync(), "Unauthenticated denied.");

        // Invalid date range rejected by service even for authorized Administrator
        SessionService adminSession = CreateSession(SystemRoleNames.Administrator);
        AuthorizationService adminAuth = new(adminSession, adminSession, new ValidRevalidator());
        PurchaseService adminSvc = new(new DummyTxFactory(), new DummyPurchaseRepo(), new DummyStockService(), adminAuth, adminSession, new PendingOperationTracker());

        PurchaseSearchCriteria badRange = new(StartDate: new DateOnly(2026, 12, 20), EndDate: new DateOnly(2026, 12, 10));
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => adminSvc.SearchPurchasesAsync(badRange), "Service must reject StartDate > EndDate.");
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => adminSvc.GetPurchaseHistorySummaryAsync(badRange), "Summary must reject StartDate > EndDate.");

        // Expired session denied immediately
        adminSession.ExpireSession();
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => adminSvc.SearchPurchasesAsync(), "Expired session denied.");
    }

    private static async Task TestEmptyAndErrorStatesAsync()
    {
        SessionService session = CreateSession(SystemRoleNames.InventoryManager);
        AuthorizationService auth = new(session, session, new ValidRevalidator());
        FakeHistoryPurchaseService purchaseSvc = new() { AllPurchases = [], SummaryToReturn = new(0, 0, 0m) };

        PurchasesViewModel vm = new(
            new StubSupplierLookup(),
            new StubMedicineLookup(),
            auth,
            new FakeHistoryDialogService(),
            searchDebounceDelay: TimeSpan.Zero,
            purchaseService: purchaseSvc,
            purchaseDialogService: new FakePurchaseDialogs());

        await vm.InitializeAsync();
        TestAssert.True(vm.IsEmptyStateVisible && !vm.HasPurchases && !vm.HasError, "Empty state shown when no purchases exist.");
        TestAssert.Equal("LKR 0.00", vm.TotalReceivedExpenditureDisplay, "Zero LKR expenditure.");

        // Database error displays banner and Retry recovers cleanly
        purchaseSvc.ThrowOnNextSearch = new InvalidOperationException("MySQL connection temporarily lost.");
        await vm.LoadHistoryAsync();
        TestAssert.True(vm.HasError && !vm.IsEmptyStateVisible, "Error banner shown on DB failure.");

        await vm.LoadHistoryAsync();
        TestAssert.True(!vm.HasError && vm.IsEmptyStateVisible, "Retry clears error state cleanly.");
    }

    private static SessionService CreateSession(string? roleName)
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
                Username = $"hist_{roleName.ToLowerInvariant()}",
                FullName = $"History {roleName}",
                IsActive = true
            }, DateTime.UtcNow);
        }

        return session;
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

    private sealed class ValidRevalidator : IAccountStatusRevalidator
    {
        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountRevalidationResult(AccountRevalidationOutcome.Valid));
    }

    private sealed class FakeHistoryDialogService : IDialogService
    {
        public bool NextConfirm { get; set; } = true;
        public bool Confirm(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel", bool isDestructive = false) => NextConfirm;
        public void ShowAccessDenied(string? message = null) { }
    }

    private sealed class FakePurchaseDialogs : IPurchaseDialogService
    {
        public PurchaseReceiptAction NextReceiptAction { get; set; } = PurchaseReceiptAction.Close;
        public int DetailsShownCount { get; private set; }
        public PurchaseDetailsDto? LastShownDetails { get; private set; }

        public PurchaseReceiptAction ShowPurchaseReceiptDialog(PurchaseReceiptResult receipt, string dateFormat) => NextReceiptAction;
        public void ShowPurchaseDetailsDialog(PurchaseDetailsDto details, string dateFormat)
        {
            DetailsShownCount++;
            LastShownDetails = details;
        }
    }

    private sealed class FakeHistoryPurchaseService : IPurchaseService
    {
        public int SearchCallCount { get; private set; }
        public PurchaseSearchCriteria? LastCriteria { get; private set; }
        public Exception? ThrowOnNextSearch { get; set; }
        public Func<PurchaseSearchCriteria?, CancellationToken, Task<IReadOnlyList<PurchaseListItem>>>? CustomSearch { get; set; }

        public IReadOnlyList<PurchaseListItem> AllPurchases { get; set; } =
        [
            new(1, "PO-20261218-0001", 1, "SUP-01", "Lanka Pharma", "INV-101", new DateTime(2026, 12, 18), 2, 15, 2250m, 250m, 2000m, PurchaseStatus.Received, "pharm1"),
            new(2, "PO-20261217-0002", 2, "SUP-02", "Legacy Meds", "INV-102", new DateTime(2026, 12, 17), 1, 10, 1500m, 0m, 1500m, PurchaseStatus.Pending, "pharm1"),
            new(3, "PO-20261216-0003", 1, "SUP-01", "Lanka Pharma", null, new DateTime(2026, 12, 16), 1, 5, 500m, 0m, 500m, PurchaseStatus.Cancelled, "admin1")
        ];

        public PurchaseHistorySummaryDto SummaryToReturn { get; set; } = new(3, 1, 2000.00m);

        public PurchaseDetailsDto? DetailsToReturn { get; set; } = new(
            1, "PO-20261218-0001", 1, "SUP-01", "Lanka Pharma", 10, "pharm1", "Pharmacist One", "INV-101",
            new DateTime(2026, 12, 18), 2250m, 250m, 2000m, PurchaseStatus.Received, null, DateTime.Today, DateTime.Today, Array.Empty<PurchaseLineDetailsDto>());

        public Task<PurchaseReceiptResult> RecordAndReceivePurchaseAsync(PurchaseCreateRequest request, CancellationToken ct = default) =>
            Task.FromResult(new PurchaseReceiptResult(1, request.PurchaseNumber ?? "PO-NEW", PurchaseStatus.Received, request.Items.Count,
                request.Items.Sum(i => i.Quantity), 1000m, 0m, 1000m, [10u], request.SupplierId, "Lanka Pharma", request.PurchaseDate ?? DateTime.Today, request.SupplierInvoiceNumber, "Pharmacist"));

        public Task<PurchaseReceiptResult?> ReconcilePurchaseSubmissionAsync(string n, PurchaseCreateRequest r, CancellationToken ct = default) =>
            Task.FromResult<PurchaseReceiptResult?>(null);

        public Task<IReadOnlyList<PurchaseListItem>> SearchPurchasesAsync(PurchaseSearchCriteria? criteria = null, CancellationToken ct = default)
        {
            SearchCallCount++;
            LastCriteria = criteria;
            if (ThrowOnNextSearch is not null)
            {
                Exception ex = ThrowOnNextSearch;
                ThrowOnNextSearch = null;
                throw ex;
            }

            if (CustomSearch is not null)
            {
                return CustomSearch(criteria, ct);
            }

            return Task.FromResult(AllPurchases);
        }

        public Task<PurchaseHistorySummaryDto> GetPurchaseHistorySummaryAsync(PurchaseSearchCriteria? criteria = null, CancellationToken ct = default) =>
            Task.FromResult(SummaryToReturn);

        public Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetFilterSuppliersAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PurchaseSupplierFilterItem>>([
                new(1, "SUP-01", "Lanka Pharma", true),
                new(2, "SUP-02", "Legacy Meds", false)
            ]);

        public Task<PurchaseDetailsDto?> GetPurchaseDetailsAsync(uint purchaseId, CancellationToken ct = default) =>
            Task.FromResult(DetailsToReturn);

        public Task<IReadOnlyList<PurchaseListItem>> GetSupplierPurchasesAsync(uint supplierId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PurchaseListItem>>(AllPurchases.Where(p => p.SupplierId == supplierId).ToArray());
    }

    private sealed class StubSupplierLookup : ISupplierLookupService
    {
        private static readonly IReadOnlyList<SupplierLookupItem> Items = [new(1, "SUP-01", "Lanka Pharma")];
        public Task<IReadOnlyList<SupplierLookupItem>> SearchActiveSuppliersAsync(string? s = null, CancellationToken ct = default) => Task.FromResult(Items);
        public Task<SupplierLookupItem?> GetActiveSupplierByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<SupplierLookupItem?>(Items[0]);
        public Task<IReadOnlyList<SupplierLookupItem>> GetActiveSuppliersAsync(CancellationToken ct = default) => Task.FromResult(Items);
        public Task<SupplierLookupItem?> GetSupplierReferenceByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<SupplierLookupItem?>(Items[0]);
    }

    private sealed class StubMedicineLookup : IMedicineLookupService
    {
        private static readonly IReadOnlyList<MedicineLookupItem> Items = [new(1, "MED-01", "Paracetamol", "Panadol", 1, "Cat", "500mg", "Tab", "Tab", 50, false, null, 100, true)];
        public Task<IReadOnlyList<MedicineLookupItem>> SearchActiveMedicinesAsync(string? s = null, uint? c = null, CancellationToken ct = default) => Task.FromResult(Items);
        public Task<MedicineLookupItem?> GetByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(Items[0]);
        public Task<MedicineLookupItem?> GetByBarcodeAsync(string b, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(null);
        public Task<MedicineLookupItem?> GetByCodeAsync(string c, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(Items[0]);
    }

    private sealed class DummyTxFactory : IPurchaseTransactionFactory
    {
        public Task<IPurchaseTransactionScope> BeginTransactionAsync(CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class DummyPurchaseRepo : IPurchaseRepository
    {
        public Task<uint> CreatePurchaseHeaderAsync(MySqlConnection c, MySqlTransaction t, Purchase p, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<uint> CreatePurchaseItemAsync(MySqlConnection c, MySqlTransaction t, PurchaseItem i, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> ExistsByPurchaseNumberAsync(string n, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> ExistsByPurchaseNumberAsync(MySqlConnection c, MySqlTransaction t, string n, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> ExistsBySupplierInvoiceNumberAsync(uint s, string inv, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> IsSupplierActiveForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint s, CancellationToken ct = default) => Task.FromResult(false);
        public Task<PurchaseSupplierLockInfo?> LockSupplierForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint s, CancellationToken ct = default) => Task.FromResult<PurchaseSupplierLockInfo?>(null);
        public Task<bool> IsMedicineActiveForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint m, CancellationToken ct = default) => Task.FromResult(false);
        public Task<IReadOnlyDictionary<uint, PurchaseMedicineLockInfo>> LockMedicinesForUpdateAsync(MySqlConnection c, MySqlTransaction t, IReadOnlyList<uint> m, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<uint, PurchaseMedicineLockInfo>>(new Dictionary<uint, PurchaseMedicineLockInfo>());
        public Task<bool> ExistsMedicineBatchAsync(MySqlConnection c, MySqlTransaction t, uint m, string b, CancellationToken ct = default) => Task.FromResult(false);
        public Task<IReadOnlyList<PurchaseListItem>> SearchPurchasesAsync(PurchaseSearchCriteria? cr = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseListItem>>([]);
        public Task<PurchaseHistorySummaryDto> GetPurchaseHistorySummaryAsync(PurchaseSearchCriteria? cr = null, CancellationToken ct = default) => Task.FromResult(new PurchaseHistorySummaryDto(0, 0, 0m));
        public Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetFilterSuppliersAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseSupplierFilterItem>>([]);
        public Task<PurchaseDetailsDto?> GetPurchaseDetailsByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<PurchaseDetailsDto?>(null);
        public Task<PurchaseDetailsDto?> GetPurchaseDetailsByNumberAsync(string n, CancellationToken ct = default) => Task.FromResult<PurchaseDetailsDto?>(null);
        public Task<IReadOnlyList<PurchaseLineDetailsDto>> GetPurchaseItemsByPurchaseIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseLineDetailsDto>>([]);
        public Task<IReadOnlyList<PurchaseListItem>> GetPurchasesBySupplierAsync(uint id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseListItem>>([]);
    }

    private sealed class DummyStockService : IInventoryStockService
    {
        public Task<int> GetSellableStockAsync(uint m, CancellationToken ct = default) => Task.FromResult(0);
        public Task<IReadOnlyList<BatchInventoryItem>> GetSellableBatchesFefoAsync(uint m, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<BatchInventoryItem>>([]);
        public Task<IReadOnlyList<FefoBatchAllocation>> PlanFefoAllocationAsync(uint m, int q, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<FefoBatchAllocation>>([]);
        public Task<uint> ReceivePurchaseBatchAsync(MySqlConnection c, MySqlTransaction t, BatchIntakeRequest r, CancellationToken ct = default) => Task.FromResult(1u);
        public Task<IReadOnlyList<FefoBatchAllocation>> DeductStockFefoAsync(MySqlConnection c, MySqlTransaction t, uint m, int q, uint s, uint u, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<FefoBatchAllocation>>([]);
        public Task RestoreStockForVoidedSaleAsync(MySqlConnection c, MySqlTransaction t, uint b, int q, uint s, uint u, string r, CancellationToken ct = default) => Task.CompletedTask;
        public Task AdjustStockAsync(StockAdjustmentRequest r, CancellationToken ct = default) => Task.CompletedTask;
        public Task WriteOffExpiredBatchAsync(uint b, uint? u, string r, bool d = true, CancellationToken ct = default) => Task.CompletedTask;
    }
}
