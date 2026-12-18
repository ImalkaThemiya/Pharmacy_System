using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Contracts;
using MediCarePharmacy.ViewModels.Purchasing;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Non-destructive in-memory unit tests for Member 03 Prompt 04 (PurchaseNumberGenerator,
/// authoritative PurchaseService validation & RBAC, PurchaseEntryViewModel receiving lifecycle,
/// double-click protection, PendingOperationTracker lifecycle, and uncertain commit reconciliation).
/// </summary>
internal static class PurchaseProcessingUnitTests
{
    private static readonly DateOnly FixedToday = new(2026, 12, 18);

    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("PPROC-01: PurchaseNumberGenerator format, VARCHAR(40) fit & concurrent uniqueness", TestPurchaseNumberGeneratorAsync, record);
        await RunCaseAsync("PPROC-02: PurchaseService authoritative validation rejects bad payloads before DB transaction", TestServiceValidationBeforeDbAsync, record);
        await RunCaseAsync("PPROC-03: PurchaseService RBAC enforces BOTH ManagePurchases and ReceiveStock", TestServiceAuthorizationAsync, record);
        await RunCaseAsync("PPROC-04: PurchaseEntryViewModel confirm, pending-op tracker, double-click guard, failure preservation & receipt", TestViewModelReceivingLifecycleAsync, record);
        await RunCaseAsync("PPROC-05: PurchaseEntryViewModel uncertain commit lock & reconciliation recovery", TestViewModelUncertainCommitAsync, record);
    }

    private static async Task TestPurchaseNumberGeneratorAsync()
    {
        PurchaseNumberGenerator generator = new(() => new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc));
        Task<string>[] tasks = Enumerable.Range(0, 500)
            .Select(_ => Task.Run(() => generator.Generate()))
            .ToArray();

        string[] generated = await Task.WhenAll(tasks);
        HashSet<string> unique = new(generated, StringComparer.Ordinal);
        TestAssert.Equal(500, unique.Count, "500 concurrent purchase numbers must all be unique.");

        foreach (string po in generated)
        {
            TestAssert.True(po.StartsWith("PO-20261218-", StringComparison.Ordinal), $"Unexpected prefix: {po}");
            TestAssert.True(po.Length <= Purchase.MaxPurchaseNumberLength, $"PO length exceeds VARCHAR(40): {po.Length}");
        }
    }

    private static async Task TestServiceValidationBeforeDbAsync()
    {
        CountingTransactionFactory txFactory = new();
        (PurchaseService service, _) = CreateUnitPurchaseService(txFactory, SystemRoleNames.InventoryManager);

        PurchaseLineRequest validLine = new(1, "B-1", FixedToday.AddDays(-10), FixedToday.AddMonths(6), 10, 100.00m, 140.00m);

        // Missing supplier
        await TestAssert.ThrowsAsync<PurchaseValidationException>(() => service.RecordAndReceivePurchaseAsync(
            new PurchaseCreateRequest(0, null, FixedToday.ToDateTime(TimeOnly.MinValue), 0m, null, [validLine])),
            "Missing supplier must fail validation.");

        // Empty items
        await TestAssert.ThrowsAsync<PurchaseValidationException>(() => service.RecordAndReceivePurchaseAsync(
            new PurchaseCreateRequest(1, null, FixedToday.ToDateTime(TimeOnly.MinValue), 0m, null, Array.Empty<PurchaseLineRequest>())),
            "Empty items must fail validation.");

        // Expired batch
        await TestAssert.ThrowsAsync<PurchaseValidationException>(() => service.RecordAndReceivePurchaseAsync(
            new PurchaseCreateRequest(1, null, FixedToday.ToDateTime(TimeOnly.MinValue), 0m, null,
                [validLine with { ExpiryDate = FixedToday }])),
            "Expired batch must fail validation.");

        // Invalid manufacture date >= expiry
        await TestAssert.ThrowsAsync<PurchaseValidationException>(() => service.RecordAndReceivePurchaseAsync(
            new PurchaseCreateRequest(1, null, FixedToday.ToDateTime(TimeOnly.MinValue), 0m, null,
                [validLine with { ManufactureDate = FixedToday.AddMonths(6), ExpiryDate = FixedToday.AddMonths(6) }])),
            "Manufacture date >= expiry must fail validation.");

        // Zero / negative quantity
        await TestAssert.ThrowsAsync<PurchaseValidationException>(() => service.RecordAndReceivePurchaseAsync(
            new PurchaseCreateRequest(1, null, FixedToday.ToDateTime(TimeOnly.MinValue), 0m, null,
                [validLine with { Quantity = 0 }])),
            "Zero quantity must fail validation.");

        // Monetary overflow
        await TestAssert.ThrowsAsync<PurchaseValidationException>(() => service.RecordAndReceivePurchaseAsync(
            new PurchaseCreateRequest(1, null, FixedToday.ToDateTime(TimeOnly.MinValue), 0m, null,
                [validLine with { Quantity = 1000, UnitPurchasePrice = 99_999_999.99m }])),
            "Line total overflow must fail validation.");

        // Invalid discount (> subtotal and negative)
        await TestAssert.ThrowsAsync<PurchaseValidationException>(() => service.RecordAndReceivePurchaseAsync(
            new PurchaseCreateRequest(1, null, FixedToday.ToDateTime(TimeOnly.MinValue), 1000.01m, null, [validLine])),
            "Discount > subtotal must fail validation.");
        await TestAssert.ThrowsAsync<PurchaseValidationException>(() => service.RecordAndReceivePurchaseAsync(
            new PurchaseCreateRequest(1, null, FixedToday.ToDateTime(TimeOnly.MinValue), -1m, null, [validLine])),
            "Negative discount must fail validation.");

        // Duplicate lines in request
        await TestAssert.ThrowsAsync<PurchaseValidationException>(() => service.RecordAndReceivePurchaseAsync(
            new PurchaseCreateRequest(1, null, FixedToday.ToDateTime(TimeOnly.MinValue), 0m, null,
                [validLine, validLine with { BatchNumber = "b-1" }])),
            "Duplicate (MedicineId, BatchNumber) must fail validation.");

        TestAssert.Equal(0, txFactory.BeginCalls, "Invalid requests must be rejected before opening any DB transaction.");
    }

    private static async Task TestServiceAuthorizationAsync()
    {
        PurchaseCreateRequest validRequest = new(
            SupplierId: 1,
            SupplierInvoiceNumber: "INV-01",
            PurchaseDate: FixedToday.ToDateTime(TimeOnly.MinValue),
            DiscountAmount: 0m,
            Notes: null,
            Items: [new PurchaseLineRequest(1, "B-1", null, FixedToday.AddMonths(6), 10, 100m, 150m)]);

        // Cashier denied
        CountingTransactionFactory cashierTx = new();
        (PurchaseService cashierSvc, _) = CreateUnitPurchaseService(cashierTx, SystemRoleNames.Cashier);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(
            () => cashierSvc.RecordAndReceivePurchaseAsync(validRequest),
            "Cashier must be denied purchase receiving.");
        TestAssert.Equal(0, cashierTx.BeginCalls, "Cashier must never open a DB transaction.");

        // Unauthenticated denied
        CountingTransactionFactory unauthTx = new();
        (PurchaseService unauthSvc, _) = CreateUnitPurchaseService(unauthTx, roleName: null);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(
            () => unauthSvc.RecordAndReceivePurchaseAsync(validRequest),
            "Unauthenticated caller must be denied.");
        TestAssert.Equal(0, unauthTx.BeginCalls, "Unauthenticated caller must never open a DB transaction.");

        // Pharmacist denied under revised 4-role matrix
        CountingTransactionFactory pharmTx = new();
        (PurchaseService pharmSvc, _) = CreateUnitPurchaseService(pharmTx, SystemRoleNames.Pharmacist);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(
            () => pharmSvc.RecordAndReceivePurchaseAsync(validRequest),
            "Pharmacist must be denied purchase receiving.");
        TestAssert.Equal(0, pharmTx.BeginCalls, "Pharmacist must never open a DB transaction.");

        // Expired session denied
        CountingTransactionFactory expiredTx = new();
        (PurchaseService expiredSvc, SessionService expiredSession) = CreateUnitPurchaseService(expiredTx, SystemRoleNames.InventoryManager);
        expiredSession.ExpireSession();
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(
            () => expiredSvc.RecordAndReceivePurchaseAsync(validRequest),
            "Expired session must be denied.");
        TestAssert.Equal(0, expiredTx.BeginCalls, "Expired session must never open a DB transaction.");

        // Missing ManagePurchases only (holds ReceiveStock) -> denied
        CountingTransactionFactory missingManageTx = new();
        PurchaseService missingManageSvc = new(
            missingManageTx,
            new StubPurchaseRepository(),
            new StubInventoryStockService(),
            new SelectivePermissionAuthService(userId: 5, granted: [Permission.ReceiveStock]),
            new SessionService(),
            new PendingOperationTracker(),
            todayProvider: () => FixedToday);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(
            () => missingManageSvc.RecordAndReceivePurchaseAsync(validRequest),
            "Caller missing Permission.ManagePurchases must be denied.");

        // Missing ReceiveStock only (holds ManagePurchases) -> denied
        CountingTransactionFactory missingReceiveTx = new();
        PurchaseService missingReceiveSvc = new(
            missingReceiveTx,
            new StubPurchaseRepository(),
            new StubInventoryStockService(),
            new SelectivePermissionAuthService(userId: 5, granted: [Permission.ManagePurchases]),
            new SessionService(),
            new PendingOperationTracker(),
            todayProvider: () => FixedToday);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(
            () => missingReceiveSvc.RecordAndReceivePurchaseAsync(validRequest),
            "Caller missing Permission.ReceiveStock must be denied.");
    }

    private static async Task TestViewModelReceivingLifecycleAsync()
    {
        SessionService session = CreateSession(SystemRoleNames.InventoryManager);
        AuthorizationService auth = new(session, session, new AlwaysValidRevalidator());
        PendingOperationTracker tracker = new();
        MockDialogService dialog = new();
        MockPurchaseDialogService receiptDialog = new();
        MockPurchaseService purchaseService = new();
        MockSupplierLookup supplierLookup = new();
        MockMedicineLookup medicineLookup = new();

        PurchaseEntryViewModel vm = new(
            supplierLookup,
            medicineLookup,
            auth,
            dialog,
            settingsService: null,
            todayProvider: () => FixedToday,
            searchDebounceDelay: TimeSpan.Zero,
            purchaseService: purchaseService,
            purchaseDialogService: receiptDialog,
            pendingOperationTracker: tracker);

        await vm.InitializeAsync();
        vm.SelectedSupplier = vm.AvailableSuppliers[0];
        vm.SupplierInvoiceNumber = "SUP-INV-2026-88";
        vm.SelectedMedicine = vm.MedicineSearchResults[0];
        vm.BatchNumber = "LOT-VM-01";
        vm.ExpiryDate = FixedToday.AddMonths(12).ToDateTime(TimeOnly.MinValue);
        vm.Quantity = "10";
        vm.UnitPurchasePrice = "100.00";
        vm.UnitSellingPrice = "150.00";
        TestAssert.True(vm.AddPurchaseItem(), "Adding line should succeed.");
        TestAssert.True(vm.RecordAndReceivePurchaseCommand.CanExecute(null), "Record & Receive enabled when IPurchaseService is wired.");

        // 1. Declining confirmation dialog aborts without calling IPurchaseService
        dialog.NextConfirmResult = false;
        bool cancelled = await vm.RecordAndReceivePurchaseAsync();
        TestAssert.True(!cancelled, "Declining confirmation must return false.");
        TestAssert.Equal("Confirm Purchase Receiving", dialog.LastConfirmTitle, "Confirmation title mismatch.");
        TestAssert.Equal(0, purchaseService.CallCount, "Service must not be called if confirmation declined.");
        TestAssert.Equal(1, vm.PurchaseItems.Count, "Form preserved when confirmation declined.");

        // 2. Failure preserves entered data AND retains stable submission purchase number across retry
        dialog.NextConfirmResult = true;
        purchaseService.OnRecord = _ => throw new InvalidOperationException("Temporary DB failure.");
        bool failedResult = await vm.RecordAndReceivePurchaseAsync();
        TestAssert.True(!failedResult, "Failed submission must return false.");
        TestAssert.Equal(1, vm.PurchaseItems.Count, "Form items preserved after DB failure.");
        TestAssert.Equal("SUP-INV-2026-88", vm.SupplierInvoiceNumber, "Invoice number preserved after DB failure.");
        TestAssert.True(!string.IsNullOrWhiteSpace(vm.PendingSubmissionPurchaseNumber), "Stable submission PO retained.");
        TestAssert.Equal(0, receiptDialog.ShowCount, "Receipt must NOT be shown after failure.");
        TestAssert.True(!tracker.HasActiveOperations, "PendingOperationTracker released on failure.");
        string firstSubmissionPo = vm.PendingSubmissionPurchaseNumber!;

        // 3. In-flight submission tracks PendingOperationTracker, prevents double-click, reuses PO, and shows receipt on success
        TaskCompletionSource<PurchaseReceiptResult> inFlightTcs = new();
        string? capturedPoOnRetry = null;
        purchaseService.OnRecord = req =>
        {
            capturedPoOnRetry = req.PurchaseNumber;
            return inFlightTcs.Task;
        };

        Task<bool> submitTask = vm.RecordAndReceivePurchaseAsync();
        TestAssert.True(vm.IsSubmitting && vm.IsBusy && !vm.IsFormEditable, "UI busy/locked during in-flight submit.");
        TestAssert.True(tracker.HasActiveOperations, "PendingOperationTracker active while in-flight.");
        TestAssert.True(!vm.RecordAndReceivePurchaseCommand.CanExecute(null), "Double-click prevented while submitting.");
        TestAssert.True(!await vm.RecordAndReceivePurchaseAsync(), "Direct re-entrant call blocked while submitting.");
        TestAssert.Equal(firstSubmissionPo, capturedPoOnRetry, "Retry must reuse the exact same submission purchase number.");

        PurchaseReceiptResult receipt = new(
            PurchaseId: 42,
            PurchaseNumber: firstSubmissionPo,
            Status: PurchaseStatus.Received,
            LineCount: 1,
            TotalUnitsReceived: 10,
            SubtotalAmountLkr: 1000.00m,
            DiscountAmountLkr: 0.00m,
            TotalAmountLkr: 1000.00m,
            CreatedBatchIds: [99u],
            SupplierId: 1,
            SupplierName: "Lanka Pharma",
            PurchaseDate: FixedToday.ToDateTime(TimeOnly.MinValue),
            SupplierInvoiceNumber: "SUP-INV-2026-88",
            RecordedByDisplayName: "Test Pharmacist");

        receiptDialog.NextAction = PurchaseReceiptAction.CreateAnotherPurchase;
        bool closeRaised = false;
        vm.CloseRequested += (_, _) => closeRaised = true;

        inFlightTcs.SetResult(receipt);
        bool succeeded = await submitTask;

        TestAssert.True(succeeded, "Confirmed commit must return true.");
        TestAssert.Equal(1, receiptDialog.ShowCount, "Receipt dialog shown once after confirmed commit.");
        TestAssert.Equal(0, vm.PurchaseItems.Count, "Form cleared after confirmed success.");
        TestAssert.True(!vm.HasUnsavedChanges, "Unsaved changes cleared after confirmed success.");
        TestAssert.True(!tracker.HasActiveOperations, "PendingOperationTracker released on success.");
        TestAssert.True(!closeRaised, "CreateAnotherPurchase keeps purchase entry open.");
        TestAssert.True(medicineLookup.SearchCount >= 2, "Lookups refreshed after successful purchase.");
    }

    private static async Task TestViewModelUncertainCommitAsync()
    {
        SessionService session = CreateSession(SystemRoleNames.InventoryManager);
        AuthorizationService auth = new(session, session, new AlwaysValidRevalidator());
        MockDialogService dialog = new() { NextConfirmResult = true };
        MockPurchaseDialogService receiptDialog = new() { NextAction = PurchaseReceiptAction.Close };
        MockPurchaseService purchaseService = new();

        PurchaseEntryViewModel vm = new(
            new MockSupplierLookup(),
            new MockMedicineLookup(),
            auth,
            dialog,
            todayProvider: () => FixedToday,
            searchDebounceDelay: TimeSpan.Zero,
            purchaseService: purchaseService,
            purchaseDialogService: receiptDialog,
            pendingOperationTracker: new PendingOperationTracker());

        await vm.InitializeAsync();
        vm.SelectedSupplier = vm.AvailableSuppliers[0];
        vm.SelectedMedicine = vm.MedicineSearchResults[0];
        vm.BatchNumber = "LOT-UNC-01";
        vm.ExpiryDate = FixedToday.AddMonths(12).ToDateTime(TimeOnly.MinValue);
        vm.Quantity = "5";
        vm.UnitPurchasePrice = "200.00";
        vm.UnitSellingPrice = "260.00";
        TestAssert.True(vm.AddPurchaseItem(), "Line added.");

        purchaseService.OnRecord = req =>
            throw new PurchaseCommitOutcomeUncertainException(req.PurchaseNumber!, "Connection lost during commit.");

        bool firstAttempt = await vm.RecordAndReceivePurchaseAsync();
        TestAssert.True(!firstAttempt, "Uncertain commit returns false.");
        TestAssert.True(vm.HasUncertainCommitOutcome, "Uncertain commit state active.");
        TestAssert.True(!vm.RecordAndReceivePurchaseCommand.CanExecute(null), "Submit stays locked during uncertain outcome.");
        TestAssert.True(vm.VerifyPendingPurchaseCommand.CanExecute(null), "Verify Status command enabled.");
        TestAssert.Equal(1, vm.PurchaseItems.Count, "Form preserved during uncertain outcome.");
        string uncertainPo = vm.UncertainCommitPurchaseNumber!;

        // Case 1: Reconcile finds NOT committed -> unlocks form cleanly without losing data
        purchaseService.OnReconcile = (_, _) => Task.FromResult<PurchaseReceiptResult?>(null);
        bool verifiedCommitted = await vm.VerifyPendingPurchaseAsync();
        TestAssert.True(!verifiedCommitted, "Not-committed verification returns false.");
        TestAssert.True(!vm.HasUncertainCommitOutcome, "Uncertain lock released after confirmed non-commit.");
        TestAssert.Equal(uncertainPo, vm.PendingSubmissionPurchaseNumber, "Original PO preserved for safe retry.");
        TestAssert.True(vm.RecordAndReceivePurchaseCommand.CanExecute(null), "Submit re-enabled after confirmed non-commit.");

        // Case 2: Re-enter uncertain state, then reconcile finds COMMITTED -> shows receipt and resets
        await vm.RecordAndReceivePurchaseAsync();
        TestAssert.True(vm.HasUncertainCommitOutcome, "Uncertain state active again.");

        bool closedAfterCloseChoice = false;
        vm.CloseRequested += (_, _) => closedAfterCloseChoice = true;
        purchaseService.OnReconcile = (po, _) => Task.FromResult<PurchaseReceiptResult?>(new PurchaseReceiptResult(
            77, po, PurchaseStatus.Received, 1, 5, 1000m, 0m, 1000m, [88u], 1, "Lanka Pharma", FixedToday.ToDateTime(TimeOnly.MinValue), null, "Test Pharmacist"));

        bool reconciledSuccess = await vm.VerifyPendingPurchaseAsync();
        TestAssert.True(reconciledSuccess, "Committed verification returns true.");
        TestAssert.Equal(1, receiptDialog.ShowCount, "Receipt dialog shown after reconciled commit.");
        TestAssert.True(closedAfterCloseChoice, "Close action returns to Purchase Management overview.");
        TestAssert.True(!vm.HasUncertainCommitOutcome && vm.PurchaseItems.Count == 0, "Form reset after reconciled commit.");
    }

    private static (PurchaseService Service, SessionService Session) CreateUnitPurchaseService(
        IPurchaseTransactionFactory txFactory,
        string? roleName)
    {
        SessionService session = CreateSession(roleName);
        AuthorizationService auth = new(session, session, new AlwaysValidRevalidator());
        PurchaseService service = new(
            txFactory,
            new StubPurchaseRepository(),
            new StubInventoryStockService(),
            auth,
            session,
            new PendingOperationTracker(),
            todayProvider: () => FixedToday);
        return (service, session);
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
                Username = $"test_{roleName.ToLowerInvariant()}",
                FullName = $"Test {roleName}",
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

    private sealed class AlwaysValidRevalidator : IAccountStatusRevalidator
    {
        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountRevalidationResult(AccountRevalidationOutcome.Valid));
    }

    private sealed class SelectivePermissionAuthService : IAuthorizationService
    {
        private readonly uint _userId;
        private readonly HashSet<Permission> _granted;

        public SelectivePermissionAuthService(uint userId, IEnumerable<Permission> granted)
        {
            _userId = userId;
            _granted = new HashSet<Permission>(granted);
        }

        public event EventHandler? AuthorizationChanged { add { } remove { } }
        public bool IsAuthenticated() => true;
        public uint? GetCurrentUserId() => _userId;
        public uint RequireAuthenticatedUserId() => _userId;
        public bool IsInRole(string roleName) => false;
        public bool IsInRole(SystemRole role) => false;
        public bool HasPermission(Permission permission) => _granted.Contains(permission);
        public bool HasAnyPermission(params Permission[] permissions) => permissions.Any(_granted.Contains);
        public bool CanAccessNavigation(MediCarePharmacy.Services.Navigation.NavigationKey navigationKey) => true;
        public IReadOnlySet<Permission> GetAssignedPermissions() => _granted;

        public void RequirePermission(Permission permission)
        {
            if (!_granted.Contains(permission))
            {
                throw new AuthorizationDeniedException($"Missing permission {permission}.");
            }
        }

        public Task RequirePermissionAsync(Permission permission, CancellationToken cancellationToken = default)
        {
            RequirePermission(permission);
            return Task.CompletedTask;
        }

        public Task<uint> RequireAuthenticatedUserIdAsync(Permission permission, CancellationToken cancellationToken = default)
        {
            RequirePermission(permission);
            return Task.FromResult(_userId);
        }
    }

    private sealed class CountingTransactionFactory : IPurchaseTransactionFactory
    {
        public int BeginCalls { get; private set; }
        public Task<IPurchaseTransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default)
        {
            BeginCalls++;
            throw new InvalidOperationException("Unit test did not expect BeginTransactionAsync.");
        }
    }

    private sealed class StubPurchaseRepository : IPurchaseRepository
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

    private sealed class StubInventoryStockService : IInventoryStockService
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

    private sealed class MockDialogService : IDialogService
    {
        public bool NextConfirmResult { get; set; } = true;
        public string? LastConfirmTitle { get; private set; }
        public bool Confirm(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel", bool isDestructive = false)
        {
            LastConfirmTitle = title;
            return NextConfirmResult;
        }
        public void ShowAccessDenied(string? message = null) { }
    }

    private sealed class MockPurchaseDialogService : IPurchaseDialogService
    {
        public int ShowCount { get; private set; }
        public PurchaseReceiptAction NextAction { get; set; } = PurchaseReceiptAction.Close;
        public PurchaseReceiptAction ShowPurchaseReceiptDialog(PurchaseReceiptResult receipt, string dateFormat)
        {
            ShowCount++;
            return NextAction;
        }
        public void ShowPurchaseDetailsDialog(PurchaseDetailsDto details, string dateFormat) { }
    }

    private sealed class MockPurchaseService : IPurchaseService
    {
        public int CallCount { get; private set; }
        public Func<PurchaseCreateRequest, Task<PurchaseReceiptResult>>? OnRecord { get; set; }
        public Func<string, PurchaseCreateRequest, Task<PurchaseReceiptResult?>>? OnReconcile { get; set; }

        public Task<PurchaseReceiptResult> RecordAndReceivePurchaseAsync(PurchaseCreateRequest request, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return OnRecord is not null
                ? OnRecord(request)
                : throw new InvalidOperationException("No mock handler configured.");
        }

        public Task<PurchaseReceiptResult?> ReconcilePurchaseSubmissionAsync(string purchaseNumber, PurchaseCreateRequest expectedRequest, CancellationToken cancellationToken = default) =>
            OnReconcile is not null
                ? OnReconcile(purchaseNumber, expectedRequest)
                : Task.FromResult<PurchaseReceiptResult?>(null);

        public Task<IReadOnlyList<PurchaseListItem>> SearchPurchasesAsync(PurchaseSearchCriteria? criteria = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PurchaseListItem>>([]);
        public Task<PurchaseHistorySummaryDto> GetPurchaseHistorySummaryAsync(PurchaseSearchCriteria? criteria = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PurchaseHistorySummaryDto(0, 0, 0m));
        public Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetFilterSuppliersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PurchaseSupplierFilterItem>>([]);
        public Task<PurchaseDetailsDto?> GetPurchaseDetailsAsync(uint purchaseId, CancellationToken cancellationToken = default) =>
            Task.FromResult<PurchaseDetailsDto?>(null);
        public Task<IReadOnlyList<PurchaseListItem>> GetSupplierPurchasesAsync(uint supplierId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PurchaseListItem>>([]);
    }

    private sealed class MockSupplierLookup : ISupplierLookupService
    {
        private static readonly IReadOnlyList<SupplierLookupItem> Items = [new(1, "SUP-01", "Lanka Pharma")];
        public Task<IReadOnlyList<SupplierLookupItem>> SearchActiveSuppliersAsync(string? s = null, CancellationToken ct = default) => Task.FromResult(Items);
        public Task<SupplierLookupItem?> GetActiveSupplierByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<SupplierLookupItem?>(Items[0]);
        public Task<IReadOnlyList<SupplierLookupItem>> GetActiveSuppliersAsync(CancellationToken ct = default) => Task.FromResult(Items);
        public Task<SupplierLookupItem?> GetSupplierReferenceByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<SupplierLookupItem?>(Items[0]);
    }

    private sealed class MockMedicineLookup : IMedicineLookupService
    {
        public int SearchCount { get; private set; }
        private static readonly IReadOnlyList<MedicineLookupItem> Items =
            [new(1, "MED-01", "Paracetamol", "Panadol", 1, "Analgesics", "500mg", "Tablet", "Tablet", 50, false, null, 100, true)];
        public Task<IReadOnlyList<MedicineLookupItem>> SearchActiveMedicinesAsync(string? s = null, uint? c = null, CancellationToken ct = default)
        {
            SearchCount++;
            return Task.FromResult(Items);
        }
        public Task<MedicineLookupItem?> GetByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(Items[0]);
        public Task<MedicineLookupItem?> GetByBarcodeAsync(string b, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(null);
        public Task<MedicineLookupItem?> GetByCodeAsync(string c, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(Items[0]);
    }
}
