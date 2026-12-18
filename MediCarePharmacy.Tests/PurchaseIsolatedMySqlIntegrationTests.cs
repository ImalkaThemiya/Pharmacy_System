using System.Data;
using System.IO;
using System.Security.Cryptography;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Auth;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Isolated MySQL transactional integration tests for Member 03 Prompt 04 (Tests A through I).
/// Provisions and drops the dedicated <c>medicare_pharmacy_test</c> schema cleanly and
/// strictly refuses to run against the shared <c>medicare_pharmacy</c> database.
/// </summary>
internal static class PurchaseIsolatedMySqlIntegrationTests
{
    private const string IsolatedDatabaseName = "medicare_pharmacy_test";

    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        if (string.Equals(IsolatedDatabaseName, DatabaseConfiguration.DefaultDatabase, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to execute integration tests against the shared database.");
        }

        string? password = DatabaseConfiguration.ResolveEnvironmentVariable(DatabaseConfiguration.DefaultPasswordEnvironmentVariable);
        if (string.IsNullOrEmpty(password))
        {
            record("PUR-INT-00: Isolated MySQL setup", false, "MEDICARE_DB_PASSWORD environment variable is not set.");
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

        await ProvisionIsolatedDatabaseAsync(baseConfig, password, schemaSqlPath, seedSqlPath);

        try
        {
            DatabaseConnection db = new(isolatedConfig);
            (uint operatorUserId, uint invRoleId) = await SeedIsolatedOperatorAsync(db);

            SessionService session = new();
            ((ISessionInitializer)session).InitializeSession(new User
            {
                UserId = operatorUserId,
                RoleId = invRoleId,
                RoleName = SystemRoleNames.InventoryManager,
                IsRoleActive = true,
                Username = "pur_int_invmgr",
                FullName = "Purchase Integration Inventory Manager",
                IsActive = true
            }, DateTime.UtcNow);

            AuthorizationService auth = new(session, session, new DatabaseAccountStatusRevalidator(db));
            PurchasingSessionAuthorizationAdapter invAuth = new(auth, session);

            PurchaseRepository purchaseRepo = new(db);
            MedicineBatchRepository batchRepo = new(db);
            StockMovementRepository movementRepo = new(db);
            InventoryStockService inventoryStockService = new(db, batchRepo, movementRepo, invAuth);
            PurchaseService purchaseService = new(db, purchaseRepo, inventoryStockService, auth, session, new PendingOperationTracker());

            // Test A — Successful single-item purchase
            await RunCaseAsync("PUR-INT-01 (Test A): Successful single-item purchase creates header, item, batch & PURCHASE_IN movement", async () =>
            {
                DateOnly expiry = DateOnly.FromDateTime(DateTime.Today.AddMonths(12));
                DateOnly mfg = DateOnly.FromDateTime(DateTime.Today.AddMonths(-1));

                PurchaseCreateRequest req = new(
                    SupplierId: 1,
                    SupplierInvoiceNumber: "SINV-A-001",
                    PurchaseDate: DateTime.Today,
                    DiscountAmount: 50.00m,
                    Notes: "Single item integration test",
                    Items: [new PurchaseLineRequest(1, "INT-A-BATCH-01", mfg, expiry, 20, 25.00m, 40.00m)]);

                PurchaseReceiptResult receipt = await purchaseService.RecordAndReceivePurchaseAsync(req);
                TestAssert.True(receipt.PurchaseId > 0, "PurchaseId assigned.");
                TestAssert.Equal(PurchaseStatus.Received, receipt.Status, "Status RECEIVED.");
                TestAssert.Equal(1, receipt.LineCount, "1 line.");
                TestAssert.Equal(20, receipt.TotalUnitsReceived, "20 units.");
                TestAssert.Equal(500.00m, receipt.SubtotalAmountLkr, "Subtotal 500.00.");
                TestAssert.Equal(50.00m, receipt.DiscountAmountLkr, "Discount 50.00.");
                TestAssert.Equal(450.00m, receipt.TotalAmountLkr, "Grand total 450.00.");
                TestAssert.Equal(1, receipt.CreatedBatchIds.Count, "1 batch created.");

                PurchaseDetailsDto? details = await purchaseRepo.GetPurchaseDetailsByIdAsync(receipt.PurchaseId);
                TestAssert.True(details is not null, "Purchase persisted.");
                TestAssert.Equal(operatorUserId, details!.RecordedByUserId, "Recorded by authenticated user.");
                TestAssert.Equal(1, details.Items.Count, "1 purchase_item.");
                TestAssert.Equal(20, details.Items[0].BatchAvailableQuantity ?? -1, "Batch available_quantity == 20.");

                int movementCount = await CountPurchaseMovementsAsync(db, receipt.PurchaseId, operatorUserId);
                TestAssert.Equal(1, movementCount, "Exactly 1 PURCHASE_IN stock_movement for purchase.");
            }, record);

            // Test B — Exact Section 40 multi-item end-to-end verification example
            await RunCaseAsync("PUR-INT-02 (Test B): Multi-item purchase (10x100 + 5x250 - 250 = 2000) creates 2 items, 2 batches & 2 movements", async () =>
            {
                DateOnly expA = DateOnly.FromDateTime(DateTime.Today.AddMonths(10));
                DateOnly expB = DateOnly.FromDateTime(DateTime.Today.AddMonths(14));

                PurchaseCreateRequest req = new(
                    SupplierId: 1,
                    SupplierInvoiceNumber: "SINV-B-002",
                    PurchaseDate: DateTime.Today,
                    DiscountAmount: 250.00m,
                    Notes: "Section 40 multi-item verification",
                    Items:
                    [
                        new PurchaseLineRequest(1, "INT-B-LOT-A", null, expA, 10, 100.00m, 150.00m),
                        new PurchaseLineRequest(2, "INT-B-LOT-B", null, expB, 5, 250.00m, 350.00m)
                    ]);

                PurchaseReceiptResult receipt = await purchaseService.RecordAndReceivePurchaseAsync(req);
                TestAssert.Equal(2, receipt.LineCount, "2 lines.");
                TestAssert.Equal(15, receipt.TotalUnitsReceived, "Total qty 15.");
                TestAssert.Equal(2250.00m, receipt.SubtotalAmountLkr, "Subtotal 2250.00.");
                TestAssert.Equal(250.00m, receipt.DiscountAmountLkr, "Discount 250.00.");
                TestAssert.Equal(2000.00m, receipt.TotalAmountLkr, "Grand total 2000.00.");
                TestAssert.Equal(2, receipt.CreatedBatchIds.Count, "2 new batches.");

                PurchaseDetailsDto details = (await purchaseRepo.GetPurchaseDetailsByIdAsync(receipt.PurchaseId))!;
                TestAssert.Equal(2, details.Items.Count, "2 purchase_items persisted.");
                TestAssert.Equal(10, details.Items[0].BatchAvailableQuantity ?? -1, "First batch available == 10.");
                TestAssert.Equal(1000.00m, details.Items[0].LineTotalLkr, "Line A total == 1000.00.");
                TestAssert.Equal(5, details.Items[1].BatchAvailableQuantity ?? -1, "Second batch available == 5.");
                TestAssert.Equal(1250.00m, details.Items[1].LineTotalLkr, "Line B total == 1250.00.");

                int movementCount = await CountPurchaseMovementsAsync(db, receipt.PurchaseId, operatorUserId);
                TestAssert.Equal(2, movementCount, "Exactly 2 PURCHASE_IN movements persisted.");
            }, record);

            // Test C — Real MySQL transaction rollback after line-1 write
            await RunCaseAsync("PUR-INT-03 (Test C): Controlled failure on line 2 rolls back header, items, batches & stock movements atomically", async () =>
            {
                (int pBefore, int piBefore, int bBefore, int smBefore) = await GetTableCountsAsync(db);

                FailingOnSecondLineInventoryStockService failingInv = new(inventoryStockService);
                PurchaseService rollbackSvc = new(db, purchaseRepo, failingInv, auth, session, new PendingOperationTracker());

                PurchaseCreateRequest req = new(
                    SupplierId: 1,
                    SupplierInvoiceNumber: "SINV-ROLLBACK",
                    PurchaseDate: DateTime.Today,
                    DiscountAmount: 0m,
                    Notes: null,
                    Items:
                    [
                        new PurchaseLineRequest(1, "INT-RB-LOT-1", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(8)), 10, 50m, 80m),
                        new PurchaseLineRequest(2, "INT-RB-LOT-2", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(8)), 5, 60m, 90m)
                    ],
                    PurchaseNumber: "PO-TEST-ROLLBACK-001");

                await TestAssert.ThrowsAsync<InvalidOperationException>(
                    () => rollbackSvc.RecordAndReceivePurchaseAsync(req),
                    "Controlled line-2 failure must throw.");

                TestAssert.Equal(2, failingInv.CallCount, "Line 1 actually wrote before line 2 threw.");
                (int pAfter, int piAfter, int bAfter, int smAfter) = await GetTableCountsAsync(db);
                TestAssert.Equal(pBefore, pAfter, "No purchase header committed on rollback.");
                TestAssert.Equal(piBefore, piAfter, "No purchase items committed on rollback.");
                TestAssert.Equal(bBefore, bAfter, "No medicine batches committed on rollback.");
                TestAssert.Equal(smBefore, smAfter, "No stock movements committed on rollback.");
            }, record);

            // Test D — Duplicate existing medicine batch rejected cleanly
            await RunCaseAsync("PUR-INT-04 (Test D): Duplicate existing (medicine_id, batch_number) rejects entire purchase with zero partial rows", async () =>
            {
                (int pBefore, int piBefore, int bBefore, int smBefore) = await GetTableCountsAsync(db);

                PurchaseCreateRequest dupBatchReq = new(
                    SupplierId: 1,
                    SupplierInvoiceNumber: null,
                    PurchaseDate: DateTime.Today,
                    DiscountAmount: 0m,
                    Notes: null,
                    Items:
                    [
                        new PurchaseLineRequest(3, "INT-D-UNIQUE-OK", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(8)), 4, 20m, 35m),
                        new PurchaseLineRequest(1, "INT-A-BATCH-01", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(8)), 5, 25m, 40m) // already exists from Test A!
                    ]);

                InvalidOperationException ex = await CatchAsync<InvalidOperationException>(
                    () => purchaseService.RecordAndReceivePurchaseAsync(dupBatchReq),
                    "Existing medicine batch must reject purchase.");
                TestAssert.True(ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase), $"Clear duplicate batch message expected, got: {ex.Message}");

                (int pAfter, int piAfter, int bAfter, int smAfter) = await GetTableCountsAsync(db);
                TestAssert.Equal(pBefore, pAfter, "Zero purchase headers committed.");
                TestAssert.Equal(piBefore, piAfter, "Zero purchase items committed.");
                TestAssert.Equal(bBefore, bAfter, "Existing batches unchanged.");
                TestAssert.Equal(smBefore, smAfter, "Zero stock movements committed.");
            }, record);

            // Test E — Inactive supplier rejected
            await RunCaseAsync("PUR-INT-05 (Test E): Inactive supplier rejects entire purchase with zero partial rows", async () =>
            {
                await SetRowActiveAsync(db, "suppliers", "supplier_id", 3, false);
                try
                {
                    (int pBefore, int piBefore, int bBefore, int smBefore) = await GetTableCountsAsync(db);
                    PurchaseCreateRequest req = new(3, null, DateTime.Today, 0m, null,
                        [new PurchaseLineRequest(1, "INT-INACT-SUP-1", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(6)), 5, 10m, 15m)]);

                    InvalidOperationException ex = await CatchAsync<InvalidOperationException>(
                        () => purchaseService.RecordAndReceivePurchaseAsync(req),
                        "Inactive supplier must be rejected.");
                    TestAssert.True(ex.Message.Contains("inactive", StringComparison.OrdinalIgnoreCase), "Inactive supplier message.");

                    (int pAfter, int piAfter, int bAfter, int smAfter) = await GetTableCountsAsync(db);
                    TestAssert.Equal(pBefore, pAfter, "No header written.");
                    TestAssert.Equal(piBefore, piAfter, "No items written.");
                    TestAssert.Equal(bBefore, bAfter, "No batches written.");
                    TestAssert.Equal(smBefore, smAfter, "No movements written.");
                }
                finally
                {
                    await SetRowActiveAsync(db, "suppliers", "supplier_id", 3, true);
                }
            }, record);

            // Test F — Inactive medicine rejected
            await RunCaseAsync("PUR-INT-06 (Test F): Inactive medicine rejects entire purchase with zero partial rows", async () =>
            {
                await SetRowActiveAsync(db, "medicines", "medicine_id", 4, false);
                try
                {
                    (int pBefore, int piBefore, int bBefore, int smBefore) = await GetTableCountsAsync(db);
                    PurchaseCreateRequest req = new(1, null, DateTime.Today, 0m, null,
                        [new PurchaseLineRequest(4, "INT-INACT-MED-1", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(6)), 5, 10m, 15m)]);

                    InvalidOperationException ex = await CatchAsync<InvalidOperationException>(
                        () => purchaseService.RecordAndReceivePurchaseAsync(req),
                        "Inactive medicine must be rejected.");
                    TestAssert.True(ex.Message.Contains("inactive", StringComparison.OrdinalIgnoreCase), "Inactive medicine message.");

                    (int pAfter, int piAfter, int bAfter, int smAfter) = await GetTableCountsAsync(db);
                    TestAssert.Equal(pBefore, pAfter, "No header written.");
                    TestAssert.Equal(piBefore, piAfter, "No items written.");
                    TestAssert.Equal(bBefore, bAfter, "No batches written.");
                    TestAssert.Equal(smBefore, smAfter, "No movements written.");
                }
                finally
                {
                    await SetRowActiveAsync(db, "medicines", "medicine_id", 4, true);
                }
            }, record);

            // Test G — Concurrent receiving with conflicting (medicine_id, batch_number)
            await RunCaseAsync("PUR-INT-07 (Test G): Concurrent receiving on same (medicine, batch) allows only one commit & zero partial rows", async () =>
            {
                (int pBefore, int piBefore, int bBefore, int smBefore) = await GetTableCountsAsync(db);

                PurchaseCreateRequest req1 = new(1, "CONC-1", DateTime.Today, 0m, null,
                    [new PurchaseLineRequest(2, "INT-CONC-BATCH-99", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(9)), 12, 30m, 45m)]);
                PurchaseCreateRequest req2 = new(1, "CONC-2", DateTime.Today, 0m, null,
                    [new PurchaseLineRequest(2, "INT-CONC-BATCH-99", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(9)), 12, 30m, 45m)]);

                Task<PurchaseReceiptResult>[] race =
                [
                    Task.Run(() => purchaseService.RecordAndReceivePurchaseAsync(req1)),
                    Task.Run(() => purchaseService.RecordAndReceivePurchaseAsync(req2))
                ];

                int successes = 0;
                int failures = 0;
                foreach (Task<PurchaseReceiptResult> t in race)
                {
                    try
                    {
                        await t;
                        successes++;
                    }
                    catch (InvalidOperationException)
                    {
                        failures++;
                    }
                }

                TestAssert.Equal(1, successes, "Exactly 1 concurrent submission must succeed.");
                TestAssert.Equal(1, failures, "Conflicting concurrent submission must fail cleanly.");

                (int pAfter, int piAfter, int bAfter, int smAfter) = await GetTableCountsAsync(db);
                TestAssert.Equal(pBefore + 1, pAfter, "Exactly 1 purchase header added.");
                TestAssert.Equal(piBefore + 1, piAfter, "Exactly 1 purchase item added.");
                TestAssert.Equal(bBefore + 1, bAfter, "Exactly 1 batch added.");
                TestAssert.Equal(smBefore + 1, smAfter, "Exactly 1 PURCHASE_IN movement added.");
            }, record);

            // Test H — Duplicate submission replay protection
            await RunCaseAsync("PUR-INT-08 (Test H): Repeated submission with same PurchaseNumber returns existing receipt & rejects mismatched reuse", async () =>
            {
                (int pBefore, int piBefore, int bBefore, int smBefore) = await GetTableCountsAsync(db);
                string stablePo = "PO-20261218-REPLAY0001";

                PurchaseCreateRequest req = new(
                    SupplierId: 2,
                    SupplierInvoiceNumber: "SINV-REPLAY",
                    PurchaseDate: DateTime.Today,
                    DiscountAmount: 10.00m,
                    Notes: "Replay test",
                    Items: [new PurchaseLineRequest(3, "INT-REPLAY-B1", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(11)), 6, 50.00m, 75.00m)],
                    PurchaseNumber: stablePo);

                PurchaseReceiptResult first = await purchaseService.RecordAndReceivePurchaseAsync(req);
                PurchaseReceiptResult replay = await purchaseService.RecordAndReceivePurchaseAsync(req);

                TestAssert.Equal(first.PurchaseId, replay.PurchaseId, "Replay must return original PurchaseId.");
                TestAssert.Equal(first.PurchaseNumber, replay.PurchaseNumber, "Replay PO matches.");
                TestAssert.Equal(first.TotalAmountLkr, replay.TotalAmountLkr, "Replay total matches.");

                (int pAfter, int piAfter, int bAfter, int smAfter) = await GetTableCountsAsync(db);
                TestAssert.Equal(pBefore + 1, pAfter, "Only 1 purchase header created.");
                TestAssert.Equal(piBefore + 1, piAfter, "Only 1 purchase item created.");
                TestAssert.Equal(bBefore + 1, bAfter, "Only 1 batch created.");
                TestAssert.Equal(smBefore + 1, smAfter, "Only 1 movement created.");

                // Different payload reusing same PO must NOT be treated as the same submission!
                PurchaseCreateRequest mismatchedReq = req with { DiscountAmount = 20.00m };
                await TestAssert.ThrowsAsync<InvalidOperationException>(
                    () => purchaseService.RecordAndReceivePurchaseAsync(mismatchedReq),
                    "Mismatched request reusing existing PurchaseNumber must be rejected.");
            }, record);

            // Test I — Commit outcome reconciliation (known committed, known failed, unresolved)
            await RunCaseAsync("PUR-INT-09 (Test I): Commit outcome reconciliation handles known committed, known failed & unresolved states", async () =>
            {
                // 1. Known committed (commit succeeds on MySQL, then network error thrown) -> reconciles & returns receipt
                SimulatedCommitOutcomeTransactionFactory committedDropFactory = new(db, SimulatedCommitMode.CommitThenThrow);
                PurchaseService committedDropSvc = new(committedDropFactory, purchaseRepo, inventoryStockService, auth, session, new PendingOperationTracker());

                PurchaseCreateRequest committedReq = new(
                    1, "SINV-REC-1", DateTime.Today, 0m, null,
                    [new PurchaseLineRequest(1, "INT-REC-COMMIT-1", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(10)), 4, 40m, 60m)],
                    PurchaseNumber: "PO-20261218-RECONOK001");

                PurchaseReceiptResult reconciled = await committedDropSvc.RecordAndReceivePurchaseAsync(committedReq);
                TestAssert.Equal("PO-20261218-RECONOK001", reconciled.PurchaseNumber, "Known committed purchase reconciled.");
                TestAssert.Equal(160.00m, reconciled.TotalAmountLkr, "Reconciled total matches.");

                // 2. Known failed (rolled back on commit error) -> fresh verification sees no row -> surfaces failure
                SimulatedCommitOutcomeTransactionFactory failedDropFactory = new(db, SimulatedCommitMode.RollbackThenThrow);
                PurchaseService failedDropSvc = new(failedDropFactory, purchaseRepo, inventoryStockService, auth, session, new PendingOperationTracker());

                PurchaseCreateRequest failedReq = new(
                    1, "SINV-REC-2", DateTime.Today, 0m, null,
                    [new PurchaseLineRequest(1, "INT-REC-FAIL-1", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(10)), 4, 40m, 60m)],
                    PurchaseNumber: "PO-20261218-RECONFAIL1");

                Exception failedEx = await CatchAsync<Exception>(
                    () => failedDropSvc.RecordAndReceivePurchaseAsync(failedReq),
                    "Known failed commit must throw.");
                TestAssert.True(failedEx is not PurchaseCommitOutcomeUncertainException, "Verified non-commit should report failure rather than uncertain.");
                TestAssert.True(await purchaseRepo.GetPurchaseDetailsByNumberAsync("PO-20261218-RECONFAIL1") is null, "No row committed.");

                // 3. Unresolved outcome (commit throws AND verification lookup throws) -> PurchaseCommitOutcomeUncertainException
                UnreachableLookupPurchaseRepository unreachableVerifyRepo = new(purchaseRepo);
                PurchaseService unresolvedSvc = new(
                    new SimulatedCommitOutcomeTransactionFactory(db, SimulatedCommitMode.RollbackThenThrow),
                    unreachableVerifyRepo,
                    inventoryStockService,
                    auth,
                    session,
                    new PendingOperationTracker());

                PurchaseCreateRequest unresolvedReq = new(
                    1, "SINV-REC-3", DateTime.Today, 0m, null,
                    [new PurchaseLineRequest(1, "INT-REC-UNRES-1", null, DateOnly.FromDateTime(DateTime.Today.AddMonths(10)), 4, 40m, 60m)],
                    PurchaseNumber: "PO-20261218-RECONUNR01");

                PurchaseCommitOutcomeUncertainException uncertainEx = await CatchAsync<PurchaseCommitOutcomeUncertainException>(
                    () => unresolvedSvc.RecordAndReceivePurchaseAsync(unresolvedReq),
                    "Unverifiable commit failure must throw PurchaseCommitOutcomeUncertainException.");
                TestAssert.Equal("PO-20261218-RECONUNR01", uncertainEx.PurchaseNumber, "Uncertain exception preserves PurchaseNumber.");
            }, record);

            // Prompt 05 Integration Tests — Search, Combined Filters, Date Boundaries, Non-Double-Counted Summary, Inactive Preservation, Empty Results
            await RunCaseAsync("PUR-INT-10: Purchase history search, combined filters, date boundaries & accurate header-only expenditure summary", async () =>
            {
                // Seed one PENDING and one CANCELLED purchase directly in isolated test DB to verify status filtering and expenditure exclusion
                DateTime oldDate = DateTime.Today.AddDays(-5);
                await InsertDirectStatusPurchaseAsync(db, "PO-HIST-PENDING-01", 2, operatorUserId, "INV-PEND-77", oldDate, 900.00m, PurchaseStatus.Pending);
                await InsertDirectStatusPurchaseAsync(db, "PO-HIST-CANCEL-01", 2, operatorUserId, "INV-CANC-88", oldDate, 700.00m, PurchaseStatus.Cancelled);

                // Verify search by purchase number, invoice number, and newest-first ordering
                IReadOnlyList<PurchaseListItem> all = await purchaseService.SearchPurchasesAsync();
                TestAssert.True(all.Count >= 4, "Multiple purchases present.");
                for (int i = 1; i < all.Count; i++)
                {
                    TestAssert.True(all[i - 1].PurchaseDate >= all[i].PurchaseDate, "Default sort must be newest purchase first.");
                }

                // Multi-item purchase from Test B (SINV-B-002, 2 lines, LKR 2,000.00) must NOT double-count header total in summary!
                PurchaseSearchCriteria multiItemFilter = new(SearchText: "SINV-B-002");
                IReadOnlyList<PurchaseListItem> multiMatches = await purchaseService.SearchPurchasesAsync(multiItemFilter);
                PurchaseHistorySummaryDto multiSummary = await purchaseService.GetPurchaseHistorySummaryAsync(multiItemFilter);
                TestAssert.Equal(1, multiMatches.Count, "Invoice search matches Test B purchase.");
                TestAssert.Equal(2, multiMatches[0].LineCount, "Test B has 2 line items.");
                TestAssert.Equal(1, multiSummary.TotalPurchases, "Header count == 1.");
                TestAssert.Equal(1, multiSummary.ReceivedPurchases, "Received count == 1.");
                TestAssert.Equal(2000.00m, multiSummary.TotalReceivedExpenditureLkr, "Summary must NOT double-count 2-line purchase (must be 2000.00, not 4000.00).");

                // Combined date-boundary + supplier 2 filter covering PENDING + CANCELLED only -> Received Expenditure must be 0.00!
                DateOnly oldDay = DateOnly.FromDateTime(oldDate);
                PurchaseSearchCriteria pendingCancelRange = new(SupplierId: 2, StartDate: oldDay, EndDate: oldDay);
                IReadOnlyList<PurchaseListItem> oldRows = await purchaseService.SearchPurchasesAsync(pendingCancelRange);
                PurchaseHistorySummaryDto oldSummary = await purchaseService.GetPurchaseHistorySummaryAsync(pendingCancelRange);
                TestAssert.Equal(2, oldRows.Count, "Date boundary inclusive matched both PENDING and CANCELLED rows.");
                TestAssert.Equal(2, oldSummary.TotalPurchases, "TotalPurchases == 2.");
                TestAssert.Equal(0, oldSummary.ReceivedPurchases, "ReceivedPurchases == 0.");
                TestAssert.Equal(0.00m, oldSummary.TotalReceivedExpenditureLkr, "PENDING and CANCELLED must be excluded from received expenditure.");

                // Status filter: Pending only
                IReadOnlyList<PurchaseListItem> pendingOnly = await purchaseService.SearchPurchasesAsync(new PurchaseSearchCriteria(Status: PurchaseStatus.Pending));
                TestAssert.Equal(1, pendingOnly.Count, "Status Pending returns 1 row.");
                TestAssert.Equal("PO-HIST-PENDING-01", pendingOnly[0].PurchaseNumber, "Pending PO matches.");
            }, record);

            await RunCaseAsync("PUR-INT-11: Historical inactive supplier & inactive medicine preserved in filters, history & PurchaseDetails", async () =>
            {
                // Deactivate supplier 1 and medicine 1 AFTER Test A & Test B already recorded purchases with them
                await SetRowActiveAsync(db, "suppliers", "supplier_id", 1, false);
                await SetRowActiveAsync(db, "medicines", "medicine_id", 1, false);
                try
                {
                    IReadOnlyList<PurchaseSupplierFilterItem> filterSuppliers = await purchaseService.GetFilterSuppliersAsync();
                    PurchaseSupplierFilterItem? inactiveSup = filterSuppliers.FirstOrDefault(s => s.SupplierId == 1);
                    TestAssert.True(inactiveSup is not null && !inactiveSup.IsActive, "Historical inactive supplier must remain available in filter list.");

                    IReadOnlyList<PurchaseListItem> hist = await purchaseService.SearchPurchasesAsync(new PurchaseSearchCriteria(SupplierId: 1, SearchText: "SINV-A-001"));
                    TestAssert.Equal(1, hist.Count, "Historical purchase for inactive supplier still returned.");

                    PurchaseDetailsDto? details = await purchaseService.GetPurchaseDetailsAsync(hist[0].PurchaseId);
                    TestAssert.True(details is not null, "PurchaseDetails preserved for inactive supplier.");
                    TestAssert.True(!details!.SupplierIsActive, "Details exposes SupplierIsActive == false.");
                    TestAssert.Equal(1, details.Items.Count, "Purchased item preserved for inactive medicine.");
                    TestAssert.True(!details.Items[0].MedicineIsActive, "Details exposes MedicineIsActive == false.");
                    TestAssert.True(details.Items[0].BatchId is > 0, "Linked medicine_batches ID preserved.");
                }
                finally
                {
                    await SetRowActiveAsync(db, "suppliers", "supplier_id", 1, true);
                    await SetRowActiveAsync(db, "medicines", "medicine_id", 1, true);
                }
            }, record);

            await RunCaseAsync("PUR-INT-12: Empty purchase history search returns zero rows and LKR 0.00 summary", async () =>
            {
                PurchaseSearchCriteria noMatch = new(SearchText: "DOES-NOT-EXIST-999999");
                IReadOnlyList<PurchaseListItem> rows = await purchaseService.SearchPurchasesAsync(noMatch);
                PurchaseHistorySummaryDto summary = await purchaseService.GetPurchaseHistorySummaryAsync(noMatch);
                TestAssert.Equal(0, rows.Count, "No rows for unmatched query.");
                TestAssert.Equal(0, summary.TotalPurchases, "Zero total purchases.");
                TestAssert.Equal(0, summary.ReceivedPurchases, "Zero received purchases.");
                TestAssert.Equal(0.00m, summary.TotalReceivedExpenditureLkr, "Zero received expenditure.");
            }, record);

            // Prompt 06 Integration Tests — Expenditure Summary, Daily/Monthly, Inactive Supplier Report, Weighted Average Medicine Report
            PurchaseReportRepository reportRepo = new(db);
            PurchaseReportService reportService = new(reportRepo, auth);

            await RunCaseAsync("PUR-INT-13: Expenditure summary & Daily/Monthly breakdowns exclude PENDING/CANCELLED and never double-count multi-item headers", async () =>
            {
                // Date range covering only the 5-days-ago PENDING + CANCELLED rows -> RECEIVED expenditure must be 0.00!
                DateOnly oldDay = DateOnly.FromDateTime(DateTime.Today.AddDays(-5));
                PurchaseExpenditureSummary oldOnly = await reportService.GetExpenditureSummaryAsync(new PurchaseReportFilter(StartDate: oldDay, EndDate: oldDay));
                TestAssert.Equal(0, oldOnly.PurchaseCount, "PENDING/CANCELLED excluded from RECEIVED purchase count.");
                TestAssert.Equal(0.00m, oldOnly.NetPurchaseExpenditureLkr, "PENDING/CANCELLED excluded from net expenditure.");

                // Today's RECEIVED purchases include multi-item Test B (2 lines, LKR 2,000.00 net, 250.00 discount)
                DateOnly today = DateOnly.FromDateTime(DateTime.Today);
                PurchaseExpenditureSummary todaySummary = await reportService.GetExpenditureSummaryAsync(new PurchaseReportFilter(StartDate: today, EndDate: today));
                IReadOnlyList<PurchasePeriodReportItem> dailyRows = await reportService.GetPeriodBreakdownAsync(
                    new PurchaseReportFilter(StartDate: today, EndDate: today, Granularity: PurchaseReportGranularity.Daily));
                IReadOnlyList<PurchasePeriodReportItem> monthlyRows = await reportService.GetPeriodBreakdownAsync(
                    new PurchaseReportFilter(StartDate: today, EndDate: today, Granularity: PurchaseReportGranularity.Monthly));

                TestAssert.True(todaySummary.PurchaseCount >= 4, "Today's RECEIVED purchases counted.");
                TestAssert.Equal(todaySummary.GrossLineExpenditureLkr - todaySummary.TotalDiscountsLkr, todaySummary.NetPurchaseExpenditureLkr,
                    "Gross - Discounts == Net expenditure (zero double-counting).");
                TestAssert.Equal(1, dailyRows.Count, "Single daily bucket for today.");
                TestAssert.Equal(todaySummary.NetPurchaseExpenditureLkr, dailyRows[0].NetPurchaseExpenditureLkr, "Daily net matches summary.");
                TestAssert.Equal(1, monthlyRows.Count, "Single monthly bucket for current month.");
                TestAssert.Equal(todaySummary.NetPurchaseExpenditureLkr, monthlyRows[0].NetPurchaseExpenditureLkr, "Monthly net matches summary.");
            }, record);

            await RunCaseAsync("PUR-INT-14: Supplier purchase report preserves historical inactive suppliers with accurate RECEIVED totals", async () =>
            {
                await SetRowActiveAsync(db, "suppliers", "supplier_id", 2, false);
                try
                {
                    IReadOnlyList<SupplierPurchaseReportItem> supplierRows = await reportService.GetSupplierPurchaseReportAsync(new PurchaseReportFilter());
                    SupplierPurchaseReportItem? inactiveSup = supplierRows.FirstOrDefault(s => s.SupplierId == 2);
                    TestAssert.True(inactiveSup is not null, "Inactive supplier 2 must appear in Supplier Purchase Report.");
                    TestAssert.True(!inactiveSup!.IsActive, "Inactive supplier status accurately reported.");
                    // Supplier 2 has 1 RECEIVED purchase from Test H (6 x 50.00 - 10.00 = 290.00) plus 1 PENDING and 1 CANCELLED (which MUST be excluded!)
                    TestAssert.Equal(1, inactiveSup.PurchaseCount, "Only RECEIVED purchase counted for supplier 2.");
                    TestAssert.Equal(6, inactiveSup.TotalUnitsPurchased, "Supplied quantity == 6.");
                    TestAssert.Equal(290.00m, inactiveSup.NetPurchaseExpenditureLkr, "Net expenditure == 290.00 (PENDING/CANCELLED excluded).");
                    TestAssert.True(inactiveSup.LastPurchaseDate.HasValue, "LastPurchaseDate populated.");
                }
                finally
                {
                    await SetRowActiveAsync(db, "suppliers", "supplier_id", 2, true);
                }
            }, record);

            await RunCaseAsync("PUR-INT-15: Medicine purchasing report computes quantity-weighted average cost before discounts & handles empty ranges", async () =>
            {
                // Record two distinct RECEIVED purchases for Medicine 5 with different quantities & unit prices (plus header discounts)
                // Batch 1: 10 units @ LKR 100.00 = 1,000.00 (with LKR 100 header discount)
                // Batch 2: 20 units @ LKR 160.00 = 3,200.00 (with LKR 200 header discount)
                // Quantity-weighted avg MUST be (1000 + 3200) / 30 = 140.00 (NOT simple avg 130.00!),
                // and Gross Cost Before Discounts MUST be 4,200.00 (header discounts NOT allocated to medicine!).
                DateOnly exp = DateOnly.FromDateTime(DateTime.Today.AddMonths(12));
                await purchaseService.RecordAndReceivePurchaseAsync(new PurchaseCreateRequest(
                    1, "WAVG-1", DateTime.Today, 100.00m, null,
                    [new PurchaseLineRequest(5, "INT-WAVG-B1", null, exp, 10, 100.00m, 150.00m)]));
                await purchaseService.RecordAndReceivePurchaseAsync(new PurchaseCreateRequest(
                    1, "WAVG-2", DateTime.Today, 200.00m, null,
                    [new PurchaseLineRequest(5, "INT-WAVG-B2", null, exp, 20, 160.00m, 220.00m)]));

                IReadOnlyList<MedicinePurchaseReportItem> medReport = await reportService.GetMedicinePurchaseReportAsync(
                    new PurchaseReportFilter(MedicineId: 5));

                TestAssert.Equal(1, medReport.Count, "Single aggregated row for Medicine 5.");
                TestAssert.Equal(2, medReport[0].PurchaseCount, "2 received purchases.");
                TestAssert.Equal(2, medReport[0].BatchCount, "2 received batches.");
                TestAssert.Equal(30, medReport[0].TotalUnitsPurchased, "30 total units.");
                TestAssert.Equal(4200.00m, medReport[0].GrossLineExpenditureLkr, "Total cost before purchase-level discounts == 4200.00.");
                TestAssert.Equal(140.00m, medReport[0].AverageUnitCostLkr, "Quantity-weighted average cost == 140.00 (not 130.00).");

                // Empty date range in the past -> clean zero/empty results
                DateOnly emptyDay = new(2020, 1, 1);
                IReadOnlyList<MedicinePurchaseReportItem> emptyMed = await reportService.GetMedicinePurchaseReportAsync(
                    new PurchaseReportFilter(StartDate: emptyDay, EndDate: emptyDay));
                TestAssert.Equal(0, emptyMed.Count, "Empty date range returns 0 medicine rows.");
            }, record);

            // Prompt 07 Cross-Module Integration Tests — Dashboard, Supplier & Member 02 Inventory Consistency + Rollback Isolation
            PurchaseSummaryService summaryService = new(reportRepo, auth);
            SupplierRepository supplierRepo = new(db);
            SupplierService supplierService = new(supplierRepo, auth, new PendingOperationTracker());
            SupplierLookupService supplierLookupSvc = new(supplierRepo, auth);
            MedicineBatchService batchService = new(batchRepo, invAuth);
            InventoryReportService inventoryReportService = new(new InventoryReportRepository(db), movementRepo);
            IMedicineLookupService medicineLookupSvc = new MedicineService(new MedicineRepository(db), new MedicineCategoryRepository(db), invAuth);

            await RunCaseAsync("PUR-INT-16: Successful purchase updates Dashboard KPIs, Supplier history/reports, and Member 02 Inventory (stock, batch, movements, reports, alerts)", async () =>
            {
                PurchaseDashboardSummary dashBefore = await summaryService.GetDashboardSummaryAsync();
                SupplierDetailsDto supBefore = (await supplierService.GetDetailsAsync(3))!;
                int med3StockBefore = await inventoryStockService.GetSellableStockAsync(3);
                InventoryAlertSummary alertBefore = await inventoryReportService.GetDashboardAlertSummaryAsync();

                DateOnly exp = DateOnly.FromDateTime(DateTime.Today.AddMonths(14));
                PurchaseReceiptResult receipt = await purchaseService.RecordAndReceivePurchaseAsync(new PurchaseCreateRequest(
                    SupplierId: 3,
                    SupplierInvoiceNumber: "CROSS-MOD-001",
                    PurchaseDate: DateTime.Today,
                    DiscountAmount: 100.00m,
                    Notes: "Cross-module consistency verification",
                    Items: [new PurchaseLineRequest(3, "INT-XMOD-B1", DateOnly.FromDateTime(DateTime.Today.AddDays(-15)), exp, 25, 80.00m, 120.00m)]));

                // 1. Dashboard summary updates accurately (net +1,900.00, count +1, recent receipt present, monthly trend updated)
                PurchaseDashboardSummary dashAfter = await summaryService.GetDashboardSummaryAsync();
                TestAssert.Equal(dashBefore.TotalReceivedPurchasesCount + 1, dashAfter.TotalReceivedPurchasesCount, "Dashboard total received count +1.");
                TestAssert.Equal(dashBefore.TodayPurchaseCount + 1, dashAfter.TodayPurchaseCount, "Dashboard today count +1.");
                TestAssert.Equal(dashBefore.TodayNetExpenditureLkr + 1900.00m, dashAfter.TodayNetExpenditureLkr, "Dashboard today spend +1900.00.");
                TestAssert.Equal(dashBefore.MonthNetExpenditureLkr + 1900.00m, dashAfter.MonthNetExpenditureLkr, "Dashboard month spend +1900.00.");
                TestAssert.True(dashAfter.RecentReceivedPurchases!.Any(p => p.PurchaseId == receipt.PurchaseId), "New PO appears in Dashboard recent receipts.");
                TestAssert.True(dashAfter.MonthlyExpenditureTrend!.Count >= 1, "Dashboard monthly trend populated.");

                // 2. Supplier Management & Reports update accurately
                SupplierDetailsDto supAfter = (await supplierService.GetDetailsAsync(3))!;
                IReadOnlyList<PurchaseListItem> supHistory = await supplierService.GetPurchaseHistoryAsync(3);
                IReadOnlyList<SupplierPurchaseReportItem> supReport = await reportService.GetSupplierPurchaseReportAsync(new PurchaseReportFilter(SupplierId: 3));
                TestAssert.Equal(supBefore.PurchaseSummary.ReceivedPurchaseCount + 1, supAfter.PurchaseSummary.ReceivedPurchaseCount, "Supplier received count +1.");
                TestAssert.Equal(supBefore.PurchaseSummary.TotalExpenditureLkr + 1900.00m, supAfter.PurchaseSummary.TotalExpenditureLkr, "Supplier expenditure +1900.00.");
                TestAssert.True(supAfter.PurchaseSummary.LastPurchaseDate.HasValue, "Supplier last purchase date set.");
                TestAssert.True(supHistory.Any(p => p.PurchaseId == receipt.PurchaseId), "Supplier history lists new purchase.");
                TestAssert.Equal(supAfter.PurchaseSummary.TotalExpenditureLkr, supReport[0].NetPurchaseExpenditureLkr, "Supplier report matches supplier summary.");

                // Deactivate supplier 3 -> still visible in historical records/reports, excluded from active new-purchase selector
                await supplierService.DeactivateAsync(3);
                try
                {
                    IReadOnlyList<SupplierLookupItem> activeOnly = await supplierLookupSvc.GetActiveSuppliersAsync();
                    TestAssert.True(activeOnly.All(s => s.SupplierId != 3), "Inactive supplier excluded from active purchase selector.");
                    IReadOnlyList<SupplierPurchaseReportItem> histReport = await reportService.GetSupplierPurchaseReportAsync(new PurchaseReportFilter(SupplierId: 3));
                    TestAssert.Equal(1, histReport.Count, "Inactive supplier remains visible in supplier report.");
                    TestAssert.True(!histReport[0].IsActive, "Supplier report marks deactivated supplier inactive.");
                }
                finally
                {
                    await supplierService.ActivateAsync(3);
                }

                // 3. Member 02 Inventory consistency (medicine lookup, sellable stock, batch details, stock movements, current stock report, dashboard alerts)
                int med3StockAfter = await inventoryStockService.GetSellableStockAsync(3);
                MedicineLookupItem? med3Lookup = await medicineLookupSvc.GetByIdAsync(3);
                BatchDetailItem? batchDetail = await batchService.GetBatchDetailAsync(receipt.CreatedBatchIds[0]);
                IReadOnlyList<StockMovementHistoryItem> movements = await movementRepo.GetHistoryAsync(batchId: receipt.CreatedBatchIds[0], medicineId: 3);
                IReadOnlyList<InventorySummaryItem> stockReport = await inventoryReportService.GetInventorySummaryAsync();
                InventoryAlertSummary alertAfter = await inventoryReportService.GetDashboardAlertSummaryAsync();

                TestAssert.Equal(med3StockBefore + 25, med3StockAfter, "Inventory sellable stock increased by exact 25 units.");
                TestAssert.Equal(med3StockAfter, med3Lookup!.SellableQuantity, "IMedicineLookupService reflects updated sellable stock.");
                TestAssert.True(batchDetail is not null && batchDetail.Batch.BatchNumber == "INT-XMOD-B1" && batchDetail.Batch.AvailableQuantity == 25 && batchDetail.Batch.PurchasePrice == 80.00m && batchDetail.Batch.SellingPrice == 120.00m,
                    "MedicineBatchService returns accurate newly received batch details.");
                TestAssert.Equal(1, movements.Count, "Exactly 1 PURCHASE_IN stock movement recorded for new batch.");
                TestAssert.Equal(StockMovementType.PurchaseIn, movements[0].MovementType, "Movement type is PURCHASE_IN.");
                TestAssert.Equal(25, movements[0].QuantityChange, "Movement quantity change == 25.");
                InventorySummaryItem? med3ReportRow = stockReport.FirstOrDefault(r => r.MedicineId == 3);
                TestAssert.True(med3ReportRow is not null && med3ReportRow.SellableQuantity == med3StockAfter, "Inventory Current Stock Report reflects newly received stock.");
                TestAssert.True(alertAfter.TotalActiveMedicines == alertBefore.TotalActiveMedicines, "Inventory alert summary remains consistent.");
            }, record);

            await RunCaseAsync("PUR-INT-17: Rolled-back purchase leaves Dashboard KPIs, Supplier totals & Inventory stock completely unchanged", async () =>
            {
                PurchaseDashboardSummary dashBefore = await summaryService.GetDashboardSummaryAsync();
                SupplierDetailsDto supBefore = (await supplierService.GetDetailsAsync(1))!;
                int med1StockBefore = await inventoryStockService.GetSellableStockAsync(1);

                FailingOnSecondLineInventoryStockService failingInv = new(inventoryStockService);
                PurchaseService rollbackSvc = new(db, purchaseRepo, failingInv, auth, session, new PendingOperationTracker());

                DateOnly exp = DateOnly.FromDateTime(DateTime.Today.AddMonths(10));
                await CatchAsync<InvalidOperationException>(() => rollbackSvc.RecordAndReceivePurchaseAsync(new PurchaseCreateRequest(
                    SupplierId: 1,
                    SupplierInvoiceNumber: "ROLLBACK-XMOD",
                    PurchaseDate: DateTime.Today,
                    DiscountAmount: 0m,
                    Notes: null,
                    Items:
                    [
                        new PurchaseLineRequest(1, "INT-XRB-1", null, exp, 15, 50m, 75m),
                        new PurchaseLineRequest(2, "INT-XRB-2", null, exp, 10, 60m, 90m)
                    ])),
                    "Controlled rollback purchase must throw.");

                PurchaseDashboardSummary dashAfter = await summaryService.GetDashboardSummaryAsync();
                SupplierDetailsDto supAfter = (await supplierService.GetDetailsAsync(1))!;
                int med1StockAfter = await inventoryStockService.GetSellableStockAsync(1);

                TestAssert.Equal(dashBefore.TotalReceivedPurchasesCount, dashAfter.TotalReceivedPurchasesCount, "Dashboard total count unchanged.");
                TestAssert.Equal(dashBefore.TodayNetExpenditureLkr, dashAfter.TodayNetExpenditureLkr, "Dashboard today spend unchanged.");
                TestAssert.Equal(dashBefore.MonthNetExpenditureLkr, dashAfter.MonthNetExpenditureLkr, "Dashboard month spend unchanged.");
                TestAssert.Equal(supBefore.PurchaseSummary.ReceivedPurchaseCount, supAfter.PurchaseSummary.ReceivedPurchaseCount, "Supplier count unchanged.");
                TestAssert.Equal(supBefore.PurchaseSummary.TotalExpenditureLkr, supAfter.PurchaseSummary.TotalExpenditureLkr, "Supplier spend unchanged.");
                TestAssert.Equal(med1StockBefore, med1StockAfter, "Inventory sellable stock unchanged.");
            }, record);

            await RunCaseAsync("PUR-INT-18: Full DB integrity audit (zero orphans, exact LKR totals, 1:1 PURCHASE_IN movements & 0 ledger variance)", async () =>
            {
                await using MySqlConnection conn = await db.OpenConnectionAsync();

                // 1. Zero orphaned purchase_items or invalid user references
                int orphanItems = Convert.ToInt32(await ExecuteScalarAsync(conn, """
                    SELECT COUNT(*)
                    FROM purchase_items pi
                    LEFT JOIN purchases p ON p.purchase_id = pi.purchase_id
                    WHERE p.purchase_id IS NULL;
                    """));
                TestAssert.Equal(0, orphanItems, "Zero orphaned purchase_items rows.");

                int invalidUserRefs = Convert.ToInt32(await ExecuteScalarAsync(conn, """
                    SELECT COUNT(*)
                    FROM purchases p
                    LEFT JOIN users u ON u.user_id = p.recorded_by_user_id
                    WHERE u.user_id IS NULL;
                    """));
                TestAssert.Equal(0, invalidUserRefs, "Every purchase references a valid authenticated user.");

                // 2. Exact purchase_items line_total and purchases header monetary parity
                int lineTotalMismatches = Convert.ToInt32(await ExecuteScalarAsync(conn, """
                    SELECT COUNT(*)
                    FROM purchase_items
                    WHERE line_total <> ROUND(quantity * unit_purchase_price, 2);
                    """));
                TestAssert.Equal(0, lineTotalMismatches, "Every purchase_items.line_total equals quantity * unit_purchase_price.");

                int headerTotalMismatches = Convert.ToInt32(await ExecuteScalarAsync(conn, """
                    SELECT COUNT(*)
                    FROM purchases
                    WHERE total_amount <> (subtotal_amount - discount_amount)
                       OR discount_amount < 0
                       OR discount_amount > subtotal_amount;
                    """));
                TestAssert.Equal(0, headerTotalMismatches, "Every purchases.total_amount equals subtotal_amount - discount_amount.");

                int headerSubtotalMismatches = Convert.ToInt32(await ExecuteScalarAsync(conn, """
                    SELECT COUNT(*)
                    FROM purchases p
                    JOIN (
                        SELECT purchase_id, COALESCE(SUM(line_total), 0.00) AS sum_lines
                        FROM purchase_items
                        GROUP BY purchase_id
                    ) agg ON agg.purchase_id = p.purchase_id
                    WHERE p.status = 'RECEIVED'
                      AND p.subtotal_amount <> agg.sum_lines;
                    """));
                TestAssert.Equal(0, headerSubtotalMismatches, "Every RECEIVED purchase subtotal matches SUM(purchase_items.line_total).");

                // 3. Exact 1:1 batch link & price/quantity parity for every RECEIVED purchase_item
                int receivedItemCount = Convert.ToInt32(await ExecuteScalarAsync(conn, """
                    SELECT COUNT(*)
                    FROM purchase_items pi
                    JOIN purchases p ON p.purchase_id = pi.purchase_id
                    WHERE p.status = 'RECEIVED';
                    """));
                TestAssert.True(receivedItemCount > 0, "Expected at least one RECEIVED purchase item in isolated DB.");

                int mismatchedBatches = Convert.ToInt32(await ExecuteScalarAsync(conn, """
                    SELECT COUNT(*)
                    FROM purchase_items pi
                    JOIN purchases p ON p.purchase_id = pi.purchase_id
                    LEFT JOIN medicine_batches mb ON mb.purchase_item_id = pi.purchase_item_id
                    WHERE p.status = 'RECEIVED'
                      AND (
                          mb.batch_id IS NULL
                          OR mb.medicine_id <> pi.medicine_id
                          OR mb.batch_number <> pi.batch_number
                          OR mb.received_quantity <> pi.quantity
                          OR mb.purchase_price <> pi.unit_purchase_price
                          OR mb.selling_price <> pi.unit_selling_price
                      );
                    """));
                TestAssert.Equal(0, mismatchedBatches, "Every RECEIVED purchase item links 1:1 to a matching medicine_batch.");

                // 4. Exact 1:1 PURCHASE_IN stock_movements count (zero duplicates, zero missing)
                int purchaseInMovementCount = Convert.ToInt32(await ExecuteScalarAsync(conn, """
                    SELECT COUNT(*)
                    FROM stock_movements sm
                    JOIN medicine_batches mb ON mb.batch_id = sm.batch_id
                    WHERE sm.movement_type = 'PURCHASE_IN'
                      AND sm.reference_type = 'PURCHASE'
                      AND mb.purchase_item_id IS NOT NULL;
                    """));
                TestAssert.Equal(receivedItemCount, purchaseInMovementCount, "Exact 1:1 PURCHASE_IN stock_movements count per RECEIVED purchase item.");

                // 5. Member 02 Stock Ledger Reconciliation reports zero variance for all purchase-received batches
                IReadOnlyList<StockReconciliationItem> reconciliation = await inventoryReportService.GetLedgerReconciliationAsync();
                int purchaseBatchDiscrepancies = 0;
                foreach (StockReconciliationItem row in reconciliation)
                {
                    if (!row.IsReconciled)
                    {
                        // Check whether this batch came from a purchase_item (seed batches without initial ledger rows excluded)
                        await using MySqlCommand batchCheckCmd = new(
                            "SELECT COUNT(*) FROM medicine_batches WHERE batch_id = @batchId AND purchase_item_id IS NOT NULL;",
                            conn);
                        batchCheckCmd.Parameters.AddWithValue("@batchId", row.BatchId);
                        int isPurchaseBatch = Convert.ToInt32(await batchCheckCmd.ExecuteScalarAsync());
                        if (isPurchaseBatch > 0)
                        {
                            purchaseBatchDiscrepancies++;
                        }
                    }
                }
                TestAssert.Equal(0, purchaseBatchDiscrepancies, "All purchase-received batches reconcile with 0 variance against stock_movements.");
            }, record);
        }
        finally
        {
            await DropIsolatedDatabaseAsync(baseConfig, password);
        }
    }

    private static async Task<(int Purchases, int PurchaseItems, int Batches, int StockMovements)> GetTableCountsAsync(DatabaseConnection db)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand cmd = new("""
            SELECT
                (SELECT COUNT(*) FROM purchases) AS p_cnt,
                (SELECT COUNT(*) FROM purchase_items) AS pi_cnt,
                (SELECT COUNT(*) FROM medicine_batches) AS b_cnt,
                (SELECT COUNT(*) FROM stock_movements) AS sm_cnt;
            """, conn);
        await using MySqlDataReader reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        return (reader.GetInt32("p_cnt"), reader.GetInt32("pi_cnt"), reader.GetInt32("b_cnt"), reader.GetInt32("sm_cnt"));
    }

    private static async Task<int> CountPurchaseMovementsAsync(DatabaseConnection db, uint purchaseId, uint userId)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand cmd = new("""
            SELECT COUNT(*)
            FROM stock_movements
            WHERE movement_type = 'PURCHASE_IN'
              AND reference_type = 'PURCHASE'
              AND reference_id = @purchaseId
              AND performed_by_user_id = @userId;
            """, conn);
        cmd.Parameters.AddWithValue("@purchaseId", purchaseId);
        cmd.Parameters.AddWithValue("@userId", userId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task SetRowActiveAsync(DatabaseConnection db, string table, string idCol, uint id, bool active)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand cmd = new($"UPDATE {table} SET is_active = @active WHERE {idCol} = @id;", conn);
        cmd.Parameters.AddWithValue("@active", active ? 1 : 0);
        cmd.Parameters.AddWithValue("@id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task InsertDirectStatusPurchaseAsync(
        DatabaseConnection db,
        string purchaseNumber,
        uint supplierId,
        uint userId,
        string invoiceNo,
        DateTime purchaseDate,
        decimal totalAmount,
        PurchaseStatus status)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand cmd = new("""
            INSERT INTO purchases (
                purchase_number, supplier_id, recorded_by_user_id, supplier_invoice_number,
                purchase_date, subtotal_amount, discount_amount, total_amount, status, notes
            )
            VALUES (
                @po, @supId, @userId, @inv, @dt, @tot, 0.00, @tot, @status, 'Test status record'
            );
            """, conn);
        cmd.Parameters.AddWithValue("@po", purchaseNumber);
        cmd.Parameters.AddWithValue("@supId", supplierId);
        cmd.Parameters.AddWithValue("@userId", userId);
        cmd.Parameters.AddWithValue("@inv", invoiceNo);
        cmd.Parameters.AddWithValue("@dt", purchaseDate);
        cmd.Parameters.AddWithValue("@tot", totalAmount);
        cmd.Parameters.AddWithValue("@status", status.ToDbValue());
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<(uint UserId, uint RoleId)> SeedIsolatedOperatorAsync(DatabaseConnection db)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand roleCmd = new("SELECT role_id FROM roles WHERE role_name = 'Inventory Manager' LIMIT 1;", conn);
        uint roleId = Convert.ToUInt32(await roleCmd.ExecuteScalarAsync());
        string dummyHash = "TEST_ONLY_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using MySqlCommand cmd = new("""
            INSERT INTO users (role_id, username, password_hash, full_name, email, phone, is_active)
            VALUES (@roleId, 'pur_int_invmgr', @hash, 'Purchase Integration Inventory Manager', 'pur.int@example.local', '0770000001', 1);
            """, conn);
        cmd.Parameters.AddWithValue("@roleId", roleId);
        cmd.Parameters.AddWithValue("@hash", dummyHash);
        await cmd.ExecuteNonQueryAsync();
        return (checked((uint)cmd.LastInsertedId), roleId);
    }

    private static async Task ProvisionIsolatedDatabaseAsync(
        DatabaseConfiguration baseConfig,
        string password,
        string schemaSqlPath,
        string seedSqlPath)
    {
        string serverConnStr = new MySqlConnectionStringBuilder
        {
            Server = baseConfig.Server,
            Port = baseConfig.Port,
            UserID = baseConfig.Username,
            Password = password,
            AllowUserVariables = true,
            ConnectionTimeout = 10
        }.ConnectionString;

        await using MySqlConnection conn = new(serverConnStr);
        await conn.OpenAsync();

        await ExecuteNonQueryAsync(conn, $"DROP DATABASE IF EXISTS `{IsolatedDatabaseName}`;");
        await ExecuteNonQueryAsync(conn, $"CREATE DATABASE `{IsolatedDatabaseName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;");

        string schemaSql = RewriteDatabaseName(await File.ReadAllTextAsync(schemaSqlPath));
        string seedSql = RewriteDatabaseName(await File.ReadAllTextAsync(seedSqlPath));

        await ExecuteScriptAsync(conn, schemaSql);
        await ExecuteScriptAsync(conn, seedSql);
    }

    private static async Task DropIsolatedDatabaseAsync(DatabaseConfiguration baseConfig, string password)
    {
        string serverConnStr = new MySqlConnectionStringBuilder
        {
            Server = baseConfig.Server,
            Port = baseConfig.Port,
            UserID = baseConfig.Username,
            Password = password,
            ConnectionTimeout = 10
        }.ConnectionString;

        await using MySqlConnection conn = new(serverConnStr);
        await conn.OpenAsync();
        await ExecuteNonQueryAsync(conn, $"DROP DATABASE IF EXISTS `{IsolatedDatabaseName}`;");
    }

    private static string RewriteDatabaseName(string sql) =>
        sql.Replace("USE medicare_pharmacy;", $"USE `{IsolatedDatabaseName}`;", StringComparison.OrdinalIgnoreCase)
           .Replace("CREATE DATABASE IF NOT EXISTS medicare_pharmacy", $"CREATE DATABASE IF NOT EXISTS `{IsolatedDatabaseName}`", StringComparison.OrdinalIgnoreCase);

    private static async Task ExecuteScriptAsync(MySqlConnection conn, string sql)
    {
        IEnumerable<string> cleanedLines = sql
            .Split('\n')
            .Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal));

        string cleaned = string.Join("\n", cleanedLines);
        foreach (string rawStatement in cleaned.Split(';'))
        {
            string statement = rawStatement.Trim();
            if (statement.Length == 0)
            {
                continue;
            }

            await using MySqlCommand cmd = new(statement, conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    private static async Task<TException> CatchAsync<TException>(Func<Task> action, string message) where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException ex)
        {
            return ex;
        }

        throw new InvalidOperationException($"Expected {typeof(TException).Name}: {message}");
    }

    private static async Task ExecuteNonQueryAsync(MySqlConnection conn, string sql)
    {
        await using MySqlCommand cmd = new(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<object?> ExecuteScalarAsync(MySqlConnection conn, string sql)
    {
        await using MySqlCommand cmd = new(sql, conn);
        return await cmd.ExecuteScalarAsync();
    }

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MediCarePharmacy.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing MediCarePharmacy.slnx.");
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

    private sealed class FailingOnSecondLineInventoryStockService : IInventoryStockService
    {
        private readonly IInventoryStockService _inner;
        public int CallCount { get; private set; }

        public FailingOnSecondLineInventoryStockService(IInventoryStockService inner) => _inner = inner;

        public Task<uint> ReceivePurchaseBatchAsync(MySqlConnection c, MySqlTransaction t, BatchIntakeRequest r, CancellationToken ct = default)
        {
            CallCount++;
            if (CallCount == 2)
            {
                throw new InvalidOperationException("Simulated controlled failure on second purchase item.");
            }

            return _inner.ReceivePurchaseBatchAsync(c, t, r, ct);
        }

        public Task<int> GetSellableStockAsync(uint m, CancellationToken ct = default) => _inner.GetSellableStockAsync(m, ct);
        public Task<IReadOnlyList<BatchInventoryItem>> GetSellableBatchesFefoAsync(uint m, CancellationToken ct = default) => _inner.GetSellableBatchesFefoAsync(m, ct);
        public Task<IReadOnlyList<FefoBatchAllocation>> PlanFefoAllocationAsync(uint m, int q, CancellationToken ct = default) => _inner.PlanFefoAllocationAsync(m, q, ct);
        public Task<IReadOnlyList<FefoBatchAllocation>> DeductStockFefoAsync(MySqlConnection c, MySqlTransaction t, uint m, int q, uint s, uint u, CancellationToken ct = default) => _inner.DeductStockFefoAsync(c, t, m, q, s, u, ct);
        public Task RestoreStockForVoidedSaleAsync(MySqlConnection c, MySqlTransaction t, uint b, int q, uint s, uint u, string r, CancellationToken ct = default) => _inner.RestoreStockForVoidedSaleAsync(c, t, b, q, s, u, r, ct);
        public Task AdjustStockAsync(StockAdjustmentRequest r, CancellationToken ct = default) => _inner.AdjustStockAsync(r, ct);
        public Task WriteOffExpiredBatchAsync(uint b, uint? u, string r, bool d = true, CancellationToken ct = default) => _inner.WriteOffExpiredBatchAsync(b, u, r, d, ct);
    }

    private enum SimulatedCommitMode { CommitThenThrow, RollbackThenThrow }

    private sealed class SimulatedCommitOutcomeTransactionFactory : IPurchaseTransactionFactory
    {
        private readonly DatabaseConnection _db;
        private readonly SimulatedCommitMode _mode;

        public SimulatedCommitOutcomeTransactionFactory(DatabaseConnection db, SimulatedCommitMode mode)
        {
            _db = db;
            _mode = mode;
        }

        public async Task<IPurchaseTransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default)
        {
            MySqlConnection conn = await _db.OpenConnectionAsync(cancellationToken);
            MySqlTransaction tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            return new Scope(conn, tx, _mode);
        }

        private sealed class Scope : IPurchaseTransactionScope
        {
            private readonly SimulatedCommitMode _mode;

            public Scope(MySqlConnection conn, MySqlTransaction tx, SimulatedCommitMode mode)
            {
                Connection = conn;
                Transaction = tx;
                _mode = mode;
            }

            public MySqlConnection Connection { get; }
            public MySqlTransaction Transaction { get; }

            public async Task CommitAsync(CancellationToken cancellationToken = default)
            {
                if (_mode == SimulatedCommitMode.CommitThenThrow)
                {
                    await Transaction.CommitAsync(cancellationToken);
                }
                else
                {
                    await Transaction.RollbackAsync(cancellationToken);
                }

                throw new TimeoutException("Simulated connection drop during transaction commit.");
            }

            public Task RollbackAsync(CancellationToken cancellationToken = default) => Transaction.RollbackAsync(cancellationToken);

            public async ValueTask DisposeAsync()
            {
                await Transaction.DisposeAsync();
                await Connection.DisposeAsync();
            }
        }
    }

    private sealed class UnreachableLookupPurchaseRepository : IPurchaseRepository
    {
        private readonly IPurchaseRepository _inner;
        public UnreachableLookupPurchaseRepository(IPurchaseRepository inner) => _inner = inner;

        public Task<PurchaseDetailsDto?> GetPurchaseDetailsByNumberAsync(string purchaseNumber, CancellationToken cancellationToken = default) =>
            throw new TimeoutException("Simulated verification query timeout (DB still unreachable).");

        public Task<uint> CreatePurchaseHeaderAsync(MySqlConnection c, MySqlTransaction t, Purchase p, CancellationToken ct = default) => _inner.CreatePurchaseHeaderAsync(c, t, p, ct);
        public Task<uint> CreatePurchaseItemAsync(MySqlConnection c, MySqlTransaction t, PurchaseItem i, CancellationToken ct = default) => _inner.CreatePurchaseItemAsync(c, t, i, ct);
        public Task<bool> ExistsByPurchaseNumberAsync(string n, CancellationToken ct = default) => _inner.ExistsByPurchaseNumberAsync(n, ct);
        public Task<bool> ExistsByPurchaseNumberAsync(MySqlConnection c, MySqlTransaction t, string n, CancellationToken ct = default) => _inner.ExistsByPurchaseNumberAsync(c, t, n, ct);
        public Task<bool> ExistsBySupplierInvoiceNumberAsync(uint s, string inv, CancellationToken ct = default) => _inner.ExistsBySupplierInvoiceNumberAsync(s, inv, ct);
        public Task<bool> IsSupplierActiveForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint s, CancellationToken ct = default) => _inner.IsSupplierActiveForUpdateAsync(c, t, s, ct);
        public Task<PurchaseSupplierLockInfo?> LockSupplierForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint s, CancellationToken ct = default) => _inner.LockSupplierForUpdateAsync(c, t, s, ct);
        public Task<bool> IsMedicineActiveForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint m, CancellationToken ct = default) => _inner.IsMedicineActiveForUpdateAsync(c, t, m, ct);
        public Task<IReadOnlyDictionary<uint, PurchaseMedicineLockInfo>> LockMedicinesForUpdateAsync(MySqlConnection c, MySqlTransaction t, IReadOnlyList<uint> m, CancellationToken ct = default) => _inner.LockMedicinesForUpdateAsync(c, t, m, ct);
        public Task<bool> ExistsMedicineBatchAsync(MySqlConnection c, MySqlTransaction t, uint m, string b, CancellationToken ct = default) => _inner.ExistsMedicineBatchAsync(c, t, m, b, ct);
        public Task<IReadOnlyList<PurchaseListItem>> SearchPurchasesAsync(PurchaseSearchCriteria? cr = null, CancellationToken ct = default) => _inner.SearchPurchasesAsync(cr, ct);
        public Task<PurchaseHistorySummaryDto> GetPurchaseHistorySummaryAsync(PurchaseSearchCriteria? cr = null, CancellationToken ct = default) => _inner.GetPurchaseHistorySummaryAsync(cr, ct);
        public Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetFilterSuppliersAsync(CancellationToken ct = default) => _inner.GetFilterSuppliersAsync(ct);
        public Task<PurchaseDetailsDto?> GetPurchaseDetailsByIdAsync(uint id, CancellationToken ct = default) => _inner.GetPurchaseDetailsByIdAsync(id, ct);
        public Task<IReadOnlyList<PurchaseLineDetailsDto>> GetPurchaseItemsByPurchaseIdAsync(uint id, CancellationToken ct = default) => _inner.GetPurchaseItemsByPurchaseIdAsync(id, ct);
        public Task<IReadOnlyList<PurchaseListItem>> GetPurchasesBySupplierAsync(uint id, CancellationToken ct = default) => _inner.GetPurchasesBySupplierAsync(id, ct);
    }
}
