using System.Data;
using System.IO;
using System.Security.Cryptography;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Isolated MySQL transactional integration tests for Member 04 Prompt 04 (Sales Checkout,
/// FEFO Multi-Batch Deduction, Split Payments, Concurrency, Rollback, Reconciliation &amp; Invoices).
/// Provisions and cleanly drops <c>medicare_pharmacy_test</c> and strictly refuses <c>medicare_pharmacy</c>.
/// </summary>
internal static class SaleCheckoutIsolatedMySqlIntegrationTests
{
    private const string IsolatedDatabaseName = "medicare_pharmacy_test";

    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        if (string.Equals(IsolatedDatabaseName, DatabaseConfiguration.DefaultDatabase, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to run integration tests against the shared database.");
        }

        string? password = DatabaseConfiguration.ResolveEnvironmentVariable(DatabaseConfiguration.DefaultPasswordEnvironmentVariable);
        if (string.IsNullOrEmpty(password))
        {
            record("SALE-INT-00: Isolated MySQL setup", false, "MEDICARE_DB_PASSWORD environment variable is not set.");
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
            (uint adminUserId, uint cashierUserId) = await SeedUsersAsync(db);

            SessionService adminSession = CreateSession(adminUserId, 1, SystemRoleNames.Administrator, "sale_int_admin", "Sale Admin");
            AuthorizationService adminAuth = new(adminSession, adminSession, new DatabaseAccountStatusRevalidator(db));

            SessionService cashierSession = CreateSession(cashierUserId, 3, SystemRoleNames.Cashier, "sale_int_cashier", "Sale Cashier");
            AuthorizationService cashierAuth = new(cashierSession, cashierSession, new DatabaseAccountStatusRevalidator(db));

            MedicineRepository medRepo = new(db);
            MedicineCategoryRepository catRepo = new(db);
            MedicineBatchRepository batchRepo = new(db);
            StockMovementRepository movementRepo = new(db);
            InventoryReportRepository invReportRepo = new(db);
            MedicineService medLookup = new(medRepo, catRepo);
            InventoryStockService stockSvc = new(db, batchRepo, movementRepo);
            InventoryReportService invReportSvc = new(invReportRepo, movementRepo);

            SaleRepository saleRepo = new(db);
            CustomerRepository customerRepo = new(db);

            SaleService adminSaleSvc = new(db, saleRepo, customerRepo, medLookup, stockSvc, adminAuth, adminSession, new PendingOperationTracker(), SettingsService.Shared);
            SaleService cashierSaleSvc = new(db, saleRepo, customerRepo, medLookup, stockSvc, cashierAuth, cashierSession, new PendingOperationTracker(), SettingsService.Shared);

            // Seed MED-0001 (Paracetamol, OTC): Batch PCM-2026-A1 (140 @ buy 4.50, sell 7.00, +90d) + PCM-2026-B2 (300 @ buy 5.00, sell 7.50, +365d)
            // Seed MED-0003 (Cetirizine, OTC):  Batch CTZ-2024-EXP (12 EXPIRED -15d) + CTZ-2026-V1 (120 @ buy 6.50, sell 11.00, +270d)
            // Seed MED-0008 (Vitamin C, OTC):   Batch VTC-2026-A1 (180 @ buy 8.50, sell 15.00, +360d)
            // Seed MED-0002 (Amoxicillin, Rx):  requires_prescription = 1

            await RunCaseAsync("SALE-INT-01: Single-medicine Walk-In sale creates header, item, payment & SALE_OUT movement", async () =>
            {
                int stockBefore = await stockSvc.GetSellableStockAsync(8); // MED-0008 Vitamin C @ LKR 15.00
                SaleReceiptResult receipt = await cashierSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: null,
                    InvoiceDiscountAmount: 0m,
                    Notes: "Walk-in OTC purchase",
                    Items: [new SaleCartItemRequest(8, 4, 0m)], // 4 * 15.00 = 60.00
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Cash, 60.00m, 100.00m, null)],
                    ExpectedTotalAmountLkr: 60.00m));

                TestAssert.True(receipt.SaleId > 0 && receipt.InvoiceNumber.StartsWith("INV-"), "Valid sale ID & INV number.");
                TestAssert.Equal(60.00m, receipt.TotalAmountLkr, "Total 60.00.");
                TestAssert.Equal(100.00m, receipt.TotalAmountPaidLkr, "Paid 100.00.");
                TestAssert.Equal(40.00m, receipt.TotalChangeAmountLkr, "Change 40.00.");
                TestAssert.Equal("Walk-In Customer", receipt.CustomerDisplayName, "Walk-In preserved.");

                int stockAfter = await stockSvc.GetSellableStockAsync(8);
                TestAssert.Equal(stockBefore - 4, stockAfter, "Stock deducted by exact 4 units.");
                TestAssert.Equal(1, await CountSaleOutMovementsAsync(db, receipt.SaleId, cashierUserId), "1 SALE_OUT movement.");
            }, record);

            await RunCaseAsync("SALE-INT-02: Multiple-medicine registered-customer sale with duplicate cart lines aggregated cleanly", async () =>
            {
                // Duplicate medicineId 8 passed twice (2 + 3 = 5 units @ 15.00 = 75.00) + medicineId 3 (2 units @ 11.00 = 22.00) -> 97.00
                SaleReceiptResult receipt = await cashierSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: 1,
                    InvoiceDiscountAmount: 0m,
                    Notes: null,
                    Items:
                    [
                        new SaleCartItemRequest(8, 2, 0m),
                        new SaleCartItemRequest(3, 2, 0m),
                        new SaleCartItemRequest(8, 3, 0m)
                    ],
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Card, 97.00m, 97.00m, "POS-CARD-4411")],
                    ExpectedTotalAmountLkr: 97.00m));

                SaleDetailsDto details = (await saleRepo.GetSaleDetailsByIdAsync(receipt.SaleId))!;
                TestAssert.Equal(1u, details.CustomerId!.Value, "Customer linked.");
                TestAssert.Equal(2, details.Items.Count, "Duplicate cart lines merged into 2 batch rows (respects uq_sale_items_sale_batch).");
                TestAssert.Equal(7, receipt.TotalUnitsSold, "Total units == 5 + 2 = 7.");
                TestAssert.Equal(97.00m, details.TotalAmountLkr, "Exact total 97.00.");
            }, record);

            await RunCaseAsync("SALE-INT-03: FEFO multi-batch sale across differing selling prices + split payment + exact discount reconciliation", async () =>
            {
                // MED-0001 has 140 @ 7.00 (PCM-2026-A1) + 300 @ 7.50 (PCM-2026-B2)
                // Buy 150 units -> 140 * 7.00 (980.00) + 10 * 7.50 (75.00) = 1,055.00 gross
                // Admin applies LKR 5.00 item discount (reconciled across 2 slices) + LKR 50.00 invoice discount -> 1,000.00 grand total
                // Split payment: Card 600.00 (exact) + Cash 400.00 (paid 500.00, change 100.00)
                SaleReceiptResult receipt = await adminSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: 2,
                    InvoiceDiscountAmount: 50.00m,
                    Notes: "FEFO multi-batch + split payment",
                    Items: [new SaleCartItemRequest(1, 150, 5.00m)],
                    Payments:
                    [
                        new PaymentSettlementRequest(PaymentMethod.Card, 600.00m, 600.00m, "AUTH-SPLIT-01"),
                        new PaymentSettlementRequest(PaymentMethod.Cash, 400.00m, 500.00m, null)
                    ],
                    ExpectedTotalAmountLkr: 1000.00m));

                SaleDetailsDto details = (await saleRepo.GetSaleDetailsByIdAsync(receipt.SaleId))!;
                TestAssert.Equal(2, details.Items.Count, "Split across 2 FEFO batches.");
                TestAssert.Equal("PCM-2026-A1", details.Items[0].BatchNumber, "Earliest-expiry batch consumed first.");
                TestAssert.Equal(140, details.Items[0].Quantity, "140 from A1.");
                TestAssert.Equal(4.50m, details.Items[0].UnitPurchasePriceLkr, "Historical cost 4.50 preserved.");
                TestAssert.Equal(7.00m, details.Items[0].UnitSellingPriceLkr, "Historical selling price 7.00 preserved.");
                TestAssert.Equal("PCM-2026-B2", details.Items[1].BatchNumber, "Second batch consumed next.");
                TestAssert.Equal(10, details.Items[1].Quantity, "10 from B2.");
                TestAssert.Equal(5.00m, details.Items[1].UnitPurchasePriceLkr, "Historical cost 5.00 preserved.");
                TestAssert.Equal(7.50m, details.Items[1].UnitSellingPriceLkr, "Historical selling price 7.50 preserved.");
                TestAssert.Equal(5.00m, details.Items.Sum(i => i.DiscountAmountLkr), "Reconciled slice discounts sum exact 5.00.");
                TestAssert.Equal(1050.00m, details.SubtotalAmountLkr, "Subtotal 1050.00.");
                TestAssert.Equal(50.00m, details.DiscountAmountLkr, "Invoice discount 50.00.");
                TestAssert.Equal(1000.00m, details.TotalAmountLkr, "Final payable 1000.00.");
                TestAssert.Equal(2, details.Payments.Count, "2 split payment rows persisted.");
                TestAssert.Equal(100.00m, receipt.TotalChangeAmountLkr, "Cash split change 100.00.");
            }, record);

            await RunCaseAsync("SALE-INT-04: Expired batch strictly excluded & insufficient sellable stock rejected atomically", async () =>
            {
                // MED-0003 has 12 expired (CTZ-2024-EXP) and 118 valid (CTZ-2026-V1 after INT-02 sold 2)
                int sellableBefore = await stockSvc.GetSellableStockAsync(3);
                TestAssert.Equal(118, sellableBefore, "Sellable stock excludes 12 expired units.");
                (int sBefore, int siBefore, int pBefore, int smBefore) = await GetTableCountsAsync(db);

                // Attempt to buy 125 units (would require expired batch) -> must fail cleanly with zero writes
                await CatchAsync<InvalidOperationException>(() => cashierSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    null, 0m, null,
                    [new SaleCartItemRequest(3, 125, 0m)],
                    [new PaymentSettlementRequest(PaymentMethod.Cash, 1375.00m, 1400.00m)])),
                    "Insufficient unexpired stock rejected.");

                (int sAfter, int siAfter, int pAfter, int smAfter) = await GetTableCountsAsync(db);
                TestAssert.Equal(sBefore, sAfter, "Zero sales rows written.");
                TestAssert.Equal(siBefore, siAfter, "Zero sale_items rows written.");
                TestAssert.Equal(pBefore, pAfter, "Zero payments rows written.");
                TestAssert.Equal(smBefore, smAfter, "Zero stock_movements written.");

                // Expired batch quantity untouched at 12
                int expiredRemaining = await GetBatchAvailableQtyAsync(db, "CTZ-2024-EXP");
                TestAssert.Equal(12, expiredRemaining, "Expired batch never deducted.");
            }, record);

            await RunCaseAsync("SALE-INT-05: Duplicate submission idempotency & mismatched invoice number reuse rejection", async () =>
            {
                string fixedInvoice = new InvoiceNumberGenerator().Generate();
                SaleCreateRequest req = new(
                    CustomerId: null, InvoiceDiscountAmount: 0m, Notes: "Idempotent test",
                    Items: [new SaleCartItemRequest(8, 2, 0m)],
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Cash, 30.00m, 50.00m)],
                    InvoiceNumber: fixedInvoice,
                    ExpectedTotalAmountLkr: 30.00m);

                SaleReceiptResult first = await cashierSaleSvc.ProcessSaleAsync(req);
                int stockAfterFirst = await stockSvc.GetSellableStockAsync(8);

                // Safe identical retry returns same receipt without deducting stock again
                SaleReceiptResult retry = await cashierSaleSvc.ProcessSaleAsync(req);
                TestAssert.Equal(first.SaleId, retry.SaleId, "Identical retry returns existing SaleId.");
                TestAssert.Equal(stockAfterFirst, await stockSvc.GetSellableStockAsync(8), "Stock not deducted twice on retry.");

                // Mismatched payload reusing same invoice number rejected
                await CatchAsync<InvalidOperationException>(() => cashierSaleSvc.ProcessSaleAsync(req with
                {
                    Items = [new SaleCartItemRequest(8, 5, 0m)],
                    Payments = [new PaymentSettlementRequest(PaymentMethod.Cash, 75.00m, 100.00m)],
                    ExpectedTotalAmountLkr = 75.00m
                }), "Mismatched invoice number reuse must fail.");
            }, record);

            await RunCaseAsync("SALE-INT-06: Rollback on price drift after stock deduction & rollback on payment insertion failure", async () =>
            {
                (int sBefore, int siBefore, int pBefore, int smBefore) = await GetTableCountsAsync(db);
                int med8Before = await stockSvc.GetSellableStockAsync(8);

                // 1. Price drift: MED-0008 is LKR 15.00 (2 units = 30.00), pass stale ExpectedTotalAmountLkr = 25.00
                //    DeductStockFefoAsync runs first, then drift check throws -> entire tx must roll back!
                await CatchAsync<SalePriceOrAllocationChangedException>(() => cashierSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    null, 0m, null,
                    [new SaleCartItemRequest(8, 2, 0m)],
                    [new PaymentSettlementRequest(PaymentMethod.Cash, 25.00m, 30.00m)],
                    ExpectedTotalAmountLkr: 25.00m)),
                    "Price drift must throw SalePriceOrAllocationChangedException and roll back.");

                TestAssert.Equal(med8Before, await stockSvc.GetSellableStockAsync(8), "Stock restored after price-drift rollback.");

                // 2. Payment insertion failure after stock deduction & sale_items insert -> full rollback
                FailingPaymentSaleRepository failPayRepo = new(saleRepo);
                SaleService failPaySvc = new(db, failPayRepo, customerRepo, medLookup, stockSvc, cashierAuth, cashierSession, new PendingOperationTracker(), SettingsService.Shared);

                await CatchAsync<InvalidOperationException>(() => failPaySvc.ProcessSaleAsync(new SaleCreateRequest(
                    null, 0m, null,
                    [new SaleCartItemRequest(8, 3, 0m)],
                    [new PaymentSettlementRequest(PaymentMethod.Cash, 45.00m, 50.00m)],
                    ExpectedTotalAmountLkr: 45.00m)),
                    "Payment insert failure must fail and roll back.");

                (int sAfter, int siAfter, int pAfter, int smAfter) = await GetTableCountsAsync(db);
                TestAssert.Equal(med8Before, await stockSvc.GetSellableStockAsync(8), "Stock completely rolled back on payment failure.");
                TestAssert.Equal(sBefore, sAfter, "Zero sales persisted.");
                TestAssert.Equal(siBefore, siAfter, "Zero sale_items persisted.");
                TestAssert.Equal(pBefore, pAfter, "Zero payments persisted.");
                TestAssert.Equal(smBefore, smAfter, "Zero SALE_OUT movements persisted.");
            }, record);

            await RunCaseAsync("SALE-INT-07: Concurrent checkout on scarce stock prevents overselling & negative stock", async () =>
            {
                // Leave exactly 10 units on MED-0003 (currently 118 sellable -> deduct 108 via a quick sale first)
                await cashierSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    null, 0m, null,
                    [new SaleCartItemRequest(3, 108, 0m)],
                    [new PaymentSettlementRequest(PaymentMethod.Cash, 1188.00m, 1200.00m)],
                    ExpectedTotalAmountLkr: 1188.00m));
                TestAssert.Equal(10, await stockSvc.GetSellableStockAsync(3), "Exactly 10 units remaining on MED-0003.");

                // Fire 5 parallel checkouts each requesting 4 units (max 2 can succeed -> 8 sold, 2 left; 3 must fail)
                Task<bool>[] concurrentTasks = Enumerable.Range(0, 5).Select(async _ =>
                {
                    try
                    {
                        await cashierSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                            null, 0m, null,
                            [new SaleCartItemRequest(3, 4, 0m)],
                            [new PaymentSettlementRequest(PaymentMethod.Cash, 44.00m, 50.00m)],
                            ExpectedTotalAmountLkr: 44.00m));
                        return true;
                    }
                    catch
                    {
                        return false;
                    }
                }).ToArray();

                bool[] outcomes = await Task.WhenAll(concurrentTasks);
                int winners = outcomes.Count(x => x);
                int remaining = await stockSvc.GetSellableStockAsync(3);
                TestAssert.Equal(2, winners, "Exactly 2 of 5 concurrent 4-unit sales succeed against 10 units.");
                TestAssert.Equal(2, remaining, "Exactly 2 units remain (zero negative stock / zero overselling).");
            }, record);

            await RunCaseAsync("SALE-INT-08: Uncertain commit reconciliation (committed, rolled-back & unreachable lookup)", async () =>
            {
                // 1. CommitThenThrow -> reconciles as committed and returns receipt
                SaleService commitDropSvc = new(
                    new SimulatedCommitTransactionFactory(db, SimulatedMode.CommitThenThrow),
                    saleRepo, customerRepo, medLookup, stockSvc, cashierAuth, cashierSession, new PendingOperationTracker(), SettingsService.Shared);
                string inv1 = new InvoiceNumberGenerator().Generate();
                SaleReceiptResult reconciled = await commitDropSvc.ProcessSaleAsync(new SaleCreateRequest(
                    null, 0m, null, [new SaleCartItemRequest(8, 1, 0m)],
                    [new PaymentSettlementRequest(PaymentMethod.Cash, 15.00m, 20.00m)], InvoiceNumber: inv1, ExpectedTotalAmountLkr: 15.00m));
                TestAssert.Equal(inv1, reconciled.InvoiceNumber, "CommitThenThrow reconciled as committed.");

                // 2. CommitThenThrow + unreachable lookup -> throws SaleCommitOutcomeUncertainException
                SaleService uncertainSvc = new(
                    new SimulatedCommitTransactionFactory(db, SimulatedMode.CommitThenThrow),
                    new UnreachableLookupSaleRepository(saleRepo),
                    customerRepo, medLookup, stockSvc, cashierAuth, cashierSession, new PendingOperationTracker(), SettingsService.Shared);
                string inv2 = new InvoiceNumberGenerator().Generate();
                SaleCommitOutcomeUncertainException uncEx = await CatchAsync<SaleCommitOutcomeUncertainException>(() =>
                    uncertainSvc.ProcessSaleAsync(new SaleCreateRequest(
                        null, 0m, null, [new SaleCartItemRequest(8, 1, 0m)],
                        [new PaymentSettlementRequest(PaymentMethod.Cash, 15.00m, 20.00m)], InvoiceNumber: inv2, ExpectedTotalAmountLkr: 15.00m)),
                    "Unreachable post-commit lookup must raise SaleCommitOutcomeUncertainException.");
                TestAssert.Equal(inv2, uncEx.InvoiceNumber, "Preserves invoice number for safe verification.");

                // Operator clicks Verify Sale Status once DB is reachable -> recovers committed receipt!
                SaleReceiptResult? verified = await cashierSaleSvc.VerifySubmittedSaleAsync(inv2);
                TestAssert.True(verified is not null && verified.InvoiceNumber == inv2, "VerifySubmittedSaleAsync recovers committed sale.");
            }, record);

            await RunCaseAsync("SALE-INT-09: Historical price preservation, persisted invoice generation & 0-variance stock reconciliation", async () =>
            {
                SaleReceiptResult receipt = await cashierSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: 1, InvoiceDiscountAmount: 0m, Notes: "Price preservation test",
                    Items: [new SaleCartItemRequest(8, 2, 0m)], // LKR 15.00
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Cash, 30.00m, 50.00m)],
                    ExpectedTotalAmountLkr: 30.00m));

                // Mutate batch selling_price in DB after sale -> past invoice must keep LKR 15.00!
                await ExecuteSqlAsync(db, "UPDATE medicine_batches SET selling_price = 99.00 WHERE batch_number = 'VTC-2026-A1';");

                SaleInvoiceDto invoice = (await cashierSaleSvc.GetSaleInvoiceAsync(receipt.SaleId))!;
                TestAssert.Equal(15.00m, invoice.Sale.Items[0].UnitSellingPriceLkr, "Historical selling price 15.00 unaffected by later batch price update.");
                TestAssert.Equal(0.00m, invoice.Sale.Items[0].UnitPurchasePriceLkr, "Acquisition cost redacted from Cashier DTO.");
                TestAssert.Equal(30.00m, invoice.Sale.TotalAmountLkr, "Historical total 30.00 unchanged.");

                SaleDetailsDto adminHistorical = (await adminSaleSvc.GetSaleDetailsAsync(receipt.SaleId))!;
                TestAssert.Equal(8.50m, adminHistorical.Items[0].UnitPurchasePriceLkr, "Historical acquisition cost 8.50 preserved for Administrator.");

                // Member 02 Stock Ledger Reconciliation across ALL batches must have 0 variance!
                IReadOnlyList<StockReconciliationItem> recon = await invReportSvc.GetLedgerReconciliationAsync();
                int discrepancies = recon.Count(r => !r.IsReconciled);
                TestAssert.Equal(0, discrepancies, "Zero stock_movements vs medicine_batches variance across all batches.");
            }, record);

            await RunCaseAsync("SALE-INT-10: Unauthorized checkout, Rx block & mid-checkout session expiration rollback", async () =>
            {
                // 1. Unauthenticated denied
                SessionService emptySession = new();
                AuthorizationService emptyAuth = new(emptySession, emptySession, new DatabaseAccountStatusRevalidator(db));
                SaleService unauthSvc = new(db, saleRepo, customerRepo, medLookup, stockSvc, emptyAuth, emptySession, new PendingOperationTracker(), SettingsService.Shared);
                await CatchAsync<AuthorizationDeniedException>(() => unauthSvc.ProcessSaleAsync(new SaleCreateRequest(
                    null, 0m, null, [new SaleCartItemRequest(8, 1, 0m)], [new PaymentSettlementRequest(PaymentMethod.Cash, 99.00m, 100.00m)])),
                    "Unauthenticated checkout denied.");

                // 2. Prescription-required medicine (MED-0002) blocked by DefaultDenyPrescriptionVerificationPolicy
                await CatchAsync<InvalidOperationException>(() => adminSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    null, 0m, null, [new SaleCartItemRequest(2, 1, 0m)], [new PaymentSettlementRequest(PaymentMethod.Cash, 26.00m, 30.00m)])),
                    "Rx medicine checkout blocked until approved Rx workflow exists.");

                // 3. Session cleared mid-checkout (just after payment insert, before commit) -> rolls back cleanly!
                int med8Before = await stockSvc.GetSellableStockAsync(8);
                SessionService expiringSession = CreateSession(cashierUserId, 3, SystemRoleNames.Cashier, "sale_int_cashier", "Sale Cashier");
                AuthorizationService expiringAuth = new(expiringSession, expiringSession, new DatabaseAccountStatusRevalidator(db));
                SaleService expiringSvc = new(
                    db,
                    new ClearSessionOnPaymentSaleRepository(saleRepo, expiringSession),
                    customerRepo, medLookup, stockSvc, expiringAuth, expiringSession, new PendingOperationTracker(), SettingsService.Shared);

                await CatchAsync<AuthorizationDeniedException>(() => expiringSvc.ProcessSaleAsync(new SaleCreateRequest(
                    null, 0m, null, [new SaleCartItemRequest(8, 2, 0m)], [new PaymentSettlementRequest(PaymentMethod.Cash, 198.00m, 200.00m)])),
                    "Session expiration mid-checkout must throw AuthorizationDeniedException and roll back.");
                TestAssert.Equal(med8Before, await stockSvc.GetSellableStockAsync(8), "Stock untouched after mid-checkout session expiry rollback.");
            }, record);

            await RunCaseAsync("SALE-INT-11: Sales history search, filters, cashier filter lookups & row-level Cashier isolation", async () =>
            {
                // Admin sees all sales (both Admin's and Cashier's); Cashier sees ONLY Cashier's own sales
                IReadOnlyList<SaleListItem> adminAll = await adminSaleSvc.SearchSalesAsync();
                IReadOnlyList<SaleListItem> cashierAll = await cashierSaleSvc.SearchSalesAsync();

                TestAssert.True(adminAll.Count > cashierAll.Count, "Admin sees store-wide sales while Cashier sees own subset.");
                TestAssert.True(cashierAll.Count >= 2 && cashierAll.All(s => s.CashierUserId == cashierUserId),
                    "Every row returned to Cashier belongs strictly to cashierUserId.");

                // Even if Cashier tries to explicitly request Admin's CashierUserId, SQL/service forces cashierUserId
                IReadOnlyList<SaleListItem> cashierAttemptOther = await cashierSaleSvc.SearchSalesAsync(
                    new SaleSearchCriteria(CashierUserId: adminUserId));
                TestAssert.True(cashierAttemptOther.All(s => s.CashierUserId == cashierUserId),
                    "Cashier cannot bypass row-level scope by supplying another CashierUserId.");

                // Cashier cannot open Admin's sale details
                SaleListItem adminOwnedSale = adminAll.First(s => s.CashierUserId == adminUserId);
                await CatchAsync<AuthorizationDeniedException>(() => cashierSaleSvc.GetSaleDetailsAsync(adminOwnedSale.SaleId),
                    "Cashier must be denied GetSaleDetailsAsync on another employee's sale.");

                // Cashier viewing OWN sale receives redacted UnitPurchasePriceLkr == 0.00 (no acquisition cost leak)
                SaleListItem cashierOwnedSale = cashierAll[0];
                SaleDetailsDto cashierOwnDetails = (await cashierSaleSvc.GetSaleDetailsAsync(cashierOwnedSale.SaleId))!;
                TestAssert.True(cashierOwnDetails.Items.All(i => i.UnitPurchasePriceLkr == 0.00m),
                    "Service-level defense-in-depth redacts unit_purchase_price for Cashiers.");

                // Admin viewing the same sale receives authoritative persisted acquisition cost > 0
                SaleDetailsDto adminViewDetails = (await adminSaleSvc.GetSaleDetailsAsync(cashierOwnedSale.SaleId))!;
                TestAssert.True(adminViewDetails.Items.All(i => i.UnitPurchasePriceLkr > 0.00m),
                    "Admin receives persisted historical unit_purchase_price.");

                // Filter combinations: PaymentMethod=Card + CustomerId=1 + Status=Completed
                IReadOnlyList<SaleListItem> cardCustomer1 = await adminSaleSvc.SearchSalesAsync(
                    new SaleSearchCriteria(CustomerId: 1, PaymentMethod: PaymentMethod.Card, Status: SaleStatus.Completed));
                TestAssert.True(cardCustomer1.Count >= 1 && cardCustomer1.All(s => s.CustomerId == 1 && s.PaymentMethodsSummary.Contains("Card")),
                    "Combined customer + payment method + status filter returns exact matches.");

                // Filter lookups: Admin gets cashiers, Cashier gets empty list
                IReadOnlyList<SaleCashierFilterItem> adminCashiers = await adminSaleSvc.GetHistoryFilterCashiersAsync();
                IReadOnlyList<SaleCashierFilterItem> cashierCashiers = await cashierSaleSvc.GetHistoryFilterCashiersAsync();
                TestAssert.True(adminCashiers.Count >= 2, "Admin receives distinct cashiers for filter dropdown.");
                TestAssert.Equal(0, cashierCashiers.Count, "Cashier receives empty cashier filter list.");
            }, record);

            await RunCaseAsync("SALE-INT-12: Admin full-sale void marks VOIDED + REFUNDED, preserves rows, excludes revenue & prints VOIDED invoice with historical prices", async () =>
            {
                // Record a fresh sale on MED-0008 (currently 99.00/unit from SALE-INT-08)
                SaleReceiptResult receipt = await adminSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: 1,
                    InvoiceDiscountAmount: 0m,
                    Notes: "Sale for void audit test",
                    Items: [new SaleCartItemRequest(8, 2, 0m)], // 2 * 99.00 = 198.00
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Card, 198.00m, 198.00m, "POS-VOID-12")],
                    ExpectedTotalAmountLkr: 198.00m));

                SaleHistorySummaryDto summaryBefore = await adminSaleSvc.GetSalesHistorySummaryAsync(new SaleSearchCriteria(SearchTerm: receipt.InvoiceNumber));
                TestAssert.Equal(1, summaryBefore.CompletedSaleCount, "1 completed sale before void.");
                TestAssert.Equal(198.00m, summaryBefore.TotalCompletedRevenueLkr, "198.00 revenue before void.");

                int stockBeforeVoid = await stockSvc.GetSellableStockAsync(8);

                // Void financially (default fail-closed policy: RefundConfirmed=true, RestoreVerifiedStockToInventory=false)
                await adminSaleSvc.VoidSaleAsync(new SaleVoidRequest(
                    SaleId: receipt.SaleId,
                    Reason: "Duplicate billing error confirmed by supervisor",
                    RestoreVerifiedStockToInventory: false,
                    RefundConfirmed: true));

                // Verify sale preserved with VOIDED status, payment marked REFUNDED, stock untouched
                SaleDetailsDto voidedDetails = (await adminSaleSvc.GetSaleDetailsAsync(receipt.SaleId))!;
                TestAssert.Equal(SaleStatus.Voided, voidedDetails.Status, "Sale status updated to VOIDED.");
                TestAssert.True(voidedDetails.Items.Count == 1, "Original sale_items row preserved (never deleted).");
                TestAssert.True(voidedDetails.Payments.Count == 1 && voidedDetails.Payments[0].PaymentStatus == PaymentStatus.Refunded,
                    "Associated payment row preserved and updated to REFUNDED.");
                TestAssert.True(voidedDetails.Notes is not null && voidedDetails.Notes.Contains("VOIDED", StringComparison.Ordinal),
                    "Void reason appended to audit notes.");
                TestAssert.Equal(stockBeforeVoid, await stockSvc.GetSellableStockAsync(8),
                    "Financial void without restocking leaves physical stock untouched.");

                // Voided sale excluded from completed revenue summary
                SaleHistorySummaryDto summaryAfter = await adminSaleSvc.GetSalesHistorySummaryAsync(new SaleSearchCriteria(SearchTerm: receipt.InvoiceNumber));
                TestAssert.Equal(1, summaryAfter.TotalSaleCount, "Total count still 1.");
                TestAssert.Equal(0, summaryAfter.CompletedSaleCount, "Completed count == 0.");
                TestAssert.Equal(1, summaryAfter.VoidedSaleCount, "Voided count == 1.");
                TestAssert.Equal(0.00m, summaryAfter.TotalCompletedRevenueLkr, "Voided sale excluded from completed revenue.");

                // Mutate batch selling price AFTER void -> reprinted invoice MUST still show historical 99.00 & VOIDED status
                await ExecuteSqlAsync(db, "UPDATE medicine_batches SET selling_price = 123.45 WHERE medicine_id = 8;");
                SaleInvoiceDto reprinted = (await adminSaleSvc.GetSaleInvoiceAsync(receipt.SaleId))!;
                TestAssert.Equal(SaleStatus.Voided, reprinted.Sale.Status, "Reprinted invoice reflects VOIDED status.");
                TestAssert.Equal(99.00m, reprinted.Sale.Items[0].UnitSellingPriceLkr, "Reprinted invoice preserves historical 99.00 price.");
                TestAssert.Equal(198.00m, reprinted.Sale.TotalAmountLkr, "Reprinted invoice preserves historical 198.00 total.");
            }, record);

            await RunCaseAsync("SALE-INT-13: Duplicate void, concurrent void race, Cashier/Pharmacist void denial & unconfirmed refund rejection", async () =>
            {
                // Seed a Pharmacist user as well to verify neither Cashier nor Pharmacist can void
                uint pharmacistUserId = await SeedPharmacistAsync(db);
                SessionService pharmSession = CreateSession(pharmacistUserId, 2, SystemRoleNames.Pharmacist, "sale_int_pharm", "Sale Pharmacist");
                AuthorizationService pharmAuth = new(pharmSession, pharmSession, new DatabaseAccountStatusRevalidator(db));
                SaleService pharmSaleSvc = new(db, saleRepo, customerRepo, medLookup, stockSvc, pharmAuth, pharmSession, new PendingOperationTracker(), SettingsService.Shared);

                SaleReceiptResult target = await adminSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: null, InvoiceDiscountAmount: 0m, Notes: "Void race target",
                    Items: [new SaleCartItemRequest(8, 1, 0m)], // 123.45
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Cash, 123.45m, 150.00m, null)],
                    ExpectedTotalAmountLkr: 123.45m));

                // Cashier & Pharmacist denied
                await CatchAsync<AuthorizationDeniedException>(() => cashierSaleSvc.VoidSaleAsync(new SaleVoidRequest(target.SaleId, "Cashier try", false, true)),
                    "Cashier must be denied VoidSaleAsync.");
                await CatchAsync<AuthorizationDeniedException>(() => pharmSaleSvc.VoidSaleAsync(new SaleVoidRequest(target.SaleId, "Pharmacist try", false, true)),
                    "Pharmacist must be denied VoidSaleAsync.");

                // Blank reason & unconfirmed refund rejected
                await CatchAsync<InvalidOperationException>(() => adminSaleSvc.VoidSaleAsync(new SaleVoidRequest(target.SaleId, "   ", false, true)),
                    "Blank void reason rejected.");
                await CatchAsync<InvalidOperationException>(() => adminSaleSvc.VoidSaleAsync(new SaleVoidRequest(target.SaleId, "Valid reason", false, RefundConfirmed: false)),
                    "Unconfirmed refund rejected.");

                // 3-way concurrent void race -> exactly 1 succeeds, 2 cleanly rejected
                Task<bool>[] racers = Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
                {
                    SaleService worker = new(db, saleRepo, customerRepo, medLookup, stockSvc, adminAuth, adminSession, new PendingOperationTracker(), SettingsService.Shared);
                    try
                    {
                        await worker.VoidSaleAsync(new SaleVoidRequest(target.SaleId, "Concurrent void test", false, true));
                        return true;
                    }
                    catch (InvalidOperationException)
                    {
                        return false;
                    }
                })).ToArray();

                bool[] raceOutcomes = await Task.WhenAll(racers);
                TestAssert.Equal(1, raceOutcomes.Count(x => x), "Exactly 1 concurrent void attempt succeeds.");
                TestAssert.Equal(2, raceOutcomes.Count(x => !x), "Remaining 2 concurrent attempts cleanly rejected.");

                // Subsequent repeated void rejected
                await CatchAsync<InvalidOperationException>(() => adminSaleSvc.VoidSaleAsync(new SaleVoidRequest(target.SaleId, "Second void try", false, true)),
                    "Already-voided sale cannot be voided again.");
            }, record);

            await RunCaseAsync("SALE-INT-14: Mid-void failure rolls back atomically & default policy blocks unapproved restocking", async () =>
            {
                SaleReceiptResult target = await adminSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: null, InvoiceDiscountAmount: 0m, Notes: "Void rollback target",
                    Items: [new SaleCartItemRequest(8, 2, 0m)], // 2 * 123.45 = 246.90
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Cash, 246.90m, 250.00m, null)],
                    ExpectedTotalAmountLkr: 246.90m));

                int stockBefore = await stockSvc.GetSellableStockAsync(8);

                // Default fail-closed policy rejects RestoreVerifiedStockToInventory=true cleanly
                await CatchAsync<InvalidOperationException>(() => adminSaleSvc.VoidSaleAsync(
                    new SaleVoidRequest(target.SaleId, "Trying restock under default policy", RestoreVerifiedStockToInventory: true, RefundConfirmed: true)),
                    "Default policy must block unapproved physical stock return.");

                // Simulate failure during UpdatePaymentsStatusToRefundedAsync -> sales.status MUST remain COMPLETED
                SaleService failingVoidSvc = new(db, new FailingRefundUpdateSaleRepository(saleRepo), customerRepo, medLookup, stockSvc,
                    adminAuth, adminSession, new PendingOperationTracker(), SettingsService.Shared);

                await CatchAsync<InvalidOperationException>(() => failingVoidSvc.VoidSaleAsync(
                    new SaleVoidRequest(target.SaleId, "Trigger refund update failure", RestoreVerifiedStockToInventory: false, RefundConfirmed: true)),
                    "Simulated refund update failure must abort transaction.");

                SaleDetailsDto afterRollback = (await adminSaleSvc.GetSaleDetailsAsync(target.SaleId))!;
                TestAssert.Equal(SaleStatus.Completed, afterRollback.Status, "Rolled-back void leaves sale COMPLETED.");
                TestAssert.Equal(PaymentStatus.Paid, afterRollback.Payments[0].PaymentStatus, "Rolled-back void leaves payment PAID.");
                TestAssert.Equal(stockBefore, await stockSvc.GetSellableStockAsync(8), "Stock unchanged after rollback.");
            }, record);

            await RunCaseAsync("SALE-INT-15: Approved return policy restores unexpired stock via RETURN_IN (0-variance) and rejects expired batch return", async () =>
            {
                SaleService approvedReturnSvc = new(
                    db, saleRepo, customerRepo, medLookup, stockSvc,
                    adminAuth, adminSession, new PendingOperationTracker(), SettingsService.Shared,
                    voidReturnPolicy: new TestApprovedVoidReturnPolicy());

                // 1) Unexpired batch return succeeds with exact RETURN_IN movement & 0-variance stock reconciliation
                int stockBeforeSale = await stockSvc.GetSellableStockAsync(8);
                SaleReceiptResult goodReturnSale = await approvedReturnSvc.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: null, InvoiceDiscountAmount: 0m, Notes: "Eligible unexpired return test",
                    Items: [new SaleCartItemRequest(8, 3, 0m)], // 3 * 123.45 = 370.35
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Cash, 370.35m, 400.00m, null)],
                    ExpectedTotalAmountLkr: 370.35m));
                TestAssert.Equal(stockBeforeSale - 3, await stockSvc.GetSellableStockAsync(8), "Stock deducted by 3 on sale.");

                await approvedReturnSvc.VoidSaleAsync(new SaleVoidRequest(
                    goodReturnSale.SaleId, "Unopened blister pack inspected & returned immediately",
                    RestoreVerifiedStockToInventory: true, RefundConfirmed: true));

                TestAssert.Equal(stockBeforeSale, await stockSvc.GetSellableStockAsync(8), "Stock restored by exact 3 units via RETURN_IN.");
                TestAssert.Equal(1, await CountReturnInMovementsAsync(db, goodReturnSale.SaleId, adminUserId), "1 RETURN_IN movement recorded.");

                IReadOnlyList<StockReconciliationItem> recon = await invReportSvc.GetLedgerReconciliationAsync();
                TestAssert.Equal(0, recon.Count(r => !r.IsReconciled), "Every batch maintains 0-variance reconciliation after SALE_OUT + RETURN_IN.");

                // 2) Batch that expires after sale MUST be rejected from restocking and rolled back completely
                SaleReceiptResult expReturnSale = await approvedReturnSvc.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: null, InvoiceDiscountAmount: 0m, Notes: "Expired batch return safeguard",
                    Items: [new SaleCartItemRequest(3, 2, 0m)], // MED-0003 Cetirizine CTZ-2026-V1 @ 11.00 = 22.00
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Cash, 22.00m, 50.00m, null)],
                    ExpectedTotalAmountLkr: 22.00m));

                SaleDetailsDto expSaleDetails = (await adminSaleSvc.GetSaleDetailsAsync(expReturnSale.SaleId))!;
                uint soldBatchId = expSaleDetails.Items[0].BatchId;
                int batchQtyBeforeVoid = await GetBatchAvailableQtyAsync(db, expSaleDetails.Items[0].BatchNumber);

                // Force sold batch expiry_date to yesterday to simulate an expired medicine return attempt
                await ExecuteSqlAsync(db, $"UPDATE medicine_batches SET expiry_date = DATE_SUB(CURDATE(), INTERVAL 1 DAY) WHERE batch_id = {soldBatchId};");

                await CatchAsync<InvalidOperationException>(() => approvedReturnSvc.VoidSaleAsync(new SaleVoidRequest(
                    expReturnSale.SaleId, "Attempt to restock expired batch",
                    RestoreVerifiedStockToInventory: true, RefundConfirmed: true)),
                    "Expired batch must never be restored to sellable stock.");

                SaleDetailsDto stillCompleted = (await adminSaleSvc.GetSaleDetailsAsync(expReturnSale.SaleId))!;
                TestAssert.Equal(SaleStatus.Completed, stillCompleted.Status, "Rejected expired-batch restock rolled back sale to COMPLETED.");
                TestAssert.Equal(batchQtyBeforeVoid, await GetBatchAvailableQtyAsync(db, expSaleDetails.Items[0].BatchNumber),
                    "Expired batch quantity remained untouched.");
            }, record);
        }
        finally
        {
            await DropIsolatedDatabaseAsync(baseConfig, password);
        }
    }

    private static SessionService CreateSession(uint userId, uint roleId, string roleName, string username, string fullName)
    {
        SessionService session = new();
        ((ISessionInitializer)session).InitializeSession(new User
        {
            UserId = userId, RoleId = roleId, RoleName = roleName, IsRoleActive = true,
            Username = username, FullName = fullName, IsActive = true
        }, DateTime.UtcNow);
        return session;
    }

    private static async Task<(uint AdminId, uint CashierId)> SeedUsersAsync(DatabaseConnection db)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        string h1 = "TEST_ONLY_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        string h2 = "TEST_ONLY_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

        await using MySqlCommand c1 = new("""
            INSERT INTO users (role_id, username, password_hash, full_name, email, phone, is_active)
            VALUES (1, 'sale_int_admin', @h, 'Sale Admin', 'sale.admin@example.local', '0770000201', 1);
            """, conn);
        c1.Parameters.AddWithValue("@h", h1);
        await c1.ExecuteNonQueryAsync();
        uint adminId = checked((uint)c1.LastInsertedId);

        await using MySqlCommand c2 = new("""
            INSERT INTO users (role_id, username, password_hash, full_name, email, phone, is_active)
            VALUES (3, 'sale_int_cashier', @h, 'Sale Cashier', 'sale.cashier@example.local', '0770000202', 1);
            """, conn);
        c2.Parameters.AddWithValue("@h", h2);
        await c2.ExecuteNonQueryAsync();
        uint cashierId = checked((uint)c2.LastInsertedId);

        return (adminId, cashierId);
    }

    private static async Task<uint> SeedPharmacistAsync(DatabaseConnection db)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        string hash = "TEST_ONLY_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using MySqlCommand cmd = new("""
            INSERT INTO users (role_id, username, password_hash, full_name, email, phone, is_active)
            VALUES (2, 'sale_int_pharm', @h, 'Sale Pharmacist', 'sale.pharm@example.local', '0770000203', 1);
            """, conn);
        cmd.Parameters.AddWithValue("@h", hash);
        await cmd.ExecuteNonQueryAsync();
        return checked((uint)cmd.LastInsertedId);
    }

    private static async Task<int> CountReturnInMovementsAsync(DatabaseConnection db, uint saleId, uint userId)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand cmd = new("""
            SELECT COUNT(*) FROM stock_movements
            WHERE movement_type = 'RETURN_IN' AND reference_type = 'SALE' AND reference_id = @s AND performed_by_user_id = @u;
            """, conn);
        cmd.Parameters.AddWithValue("@s", saleId);
        cmd.Parameters.AddWithValue("@u", userId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task<(int Sales, int SaleItems, int Payments, int StockMovements)> GetTableCountsAsync(DatabaseConnection db)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand cmd = new("""
            SELECT
                (SELECT COUNT(*) FROM sales) AS s,
                (SELECT COUNT(*) FROM sale_items) AS si,
                (SELECT COUNT(*) FROM payments) AS p,
                (SELECT COUNT(*) FROM stock_movements) AS sm;
            """, conn);
        await using MySqlDataReader r = await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        return (r.GetInt32("s"), r.GetInt32("si"), r.GetInt32("p"), r.GetInt32("sm"));
    }

    private static async Task<int> CountSaleOutMovementsAsync(DatabaseConnection db, uint saleId, uint userId)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand cmd = new("""
            SELECT COUNT(*) FROM stock_movements
            WHERE movement_type = 'SALE_OUT' AND reference_type = 'SALE' AND reference_id = @s AND performed_by_user_id = @u;
            """, conn);
        cmd.Parameters.AddWithValue("@s", saleId);
        cmd.Parameters.AddWithValue("@u", userId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task<int> GetBatchAvailableQtyAsync(DatabaseConnection db, string batchNumber)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand cmd = new("SELECT available_quantity FROM medicine_batches WHERE batch_number = @b;", conn);
        cmd.Parameters.AddWithValue("@b", batchNumber);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task ExecuteSqlAsync(DatabaseConnection db, string sql)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand cmd = new(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task ProvisionIsolatedDatabaseAsync(DatabaseConfiguration baseConfig, string password, string schemaSqlPath, string seedSqlPath)
    {
        string cs = new MySqlConnectionStringBuilder { Server = baseConfig.Server, Port = baseConfig.Port, UserID = baseConfig.Username, Password = password, AllowUserVariables = true, ConnectionTimeout = 10 }.ConnectionString;
        await using MySqlConnection conn = new(cs);
        await conn.OpenAsync();
        await ExecuteNonQueryAsync(conn, $"DROP DATABASE IF EXISTS `{IsolatedDatabaseName}`;");
        await ExecuteNonQueryAsync(conn, $"CREATE DATABASE `{IsolatedDatabaseName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;");
        await ExecuteScriptAsync(conn, RewriteDb(await File.ReadAllTextAsync(schemaSqlPath)));
        await ExecuteScriptAsync(conn, RewriteDb(await File.ReadAllTextAsync(seedSqlPath)));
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
                await ExecuteNonQueryAsync(conn, cur.ToString());
                cur.Clear();
            }
        }
        if (cur.Length > 0) await ExecuteNonQueryAsync(conn, cur.ToString());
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

    private sealed class FailingPaymentSaleRepository : ISaleRepository
    {
        private readonly ISaleRepository _inner;
        public FailingPaymentSaleRepository(ISaleRepository inner) => _inner = inner;
        public Task<uint> CreatePaymentAsync(MySqlConnection c, MySqlTransaction t, Payment p, CancellationToken ct = default) =>
            throw new InvalidOperationException("Simulated payment insert failure.");
        public Task<bool> ExistsByInvoiceNumberAsync(string inv, CancellationToken ct = default) => _inner.ExistsByInvoiceNumberAsync(inv, ct);
        public Task<bool> ExistsByInvoiceNumberAsync(MySqlConnection c, MySqlTransaction t, string inv, CancellationToken ct = default) => _inner.ExistsByInvoiceNumberAsync(c, t, inv, ct);
        public Task<uint> CreateSaleHeaderAsync(MySqlConnection c, MySqlTransaction t, Sale s, CancellationToken ct = default) => _inner.CreateSaleHeaderAsync(c, t, s, ct);
        public Task UpdateSaleHeaderTotalsAsync(MySqlConnection c, MySqlTransaction t, uint id, decimal sub, decimal d, decimal tot, CancellationToken ct = default) => _inner.UpdateSaleHeaderTotalsAsync(c, t, id, sub, d, tot, ct);
        public Task<uint> CreateSaleItemAsync(MySqlConnection c, MySqlTransaction t, SaleItem i, CancellationToken ct = default) => _inner.CreateSaleItemAsync(c, t, i, ct);
        public Task<Sale?> LockSaleForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint id, CancellationToken ct = default) => _inner.LockSaleForUpdateAsync(c, t, id, ct);
        public Task<int> UpdateSaleStatusToVoidedAsync(MySqlConnection c, MySqlTransaction t, uint id, string? n, CancellationToken ct = default) => _inner.UpdateSaleStatusToVoidedAsync(c, t, id, n, ct);
        public Task<int> UpdatePaymentsStatusToRefundedAsync(MySqlConnection c, MySqlTransaction t, uint id, CancellationToken ct = default) => _inner.UpdatePaymentsStatusToRefundedAsync(c, t, id, ct);
        public Task<IReadOnlyList<SaleListItem>> SearchSalesAsync(SaleSearchCriteria? cr = null, CancellationToken ct = default) => _inner.SearchSalesAsync(cr, ct);
        public Task<SaleHistorySummaryDto> GetSalesHistorySummaryAsync(SaleSearchCriteria? cr = null, CancellationToken ct = default) => _inner.GetSalesHistorySummaryAsync(cr, ct);
        public Task<SaleDetailsDto?> GetSaleDetailsByIdAsync(uint id, CancellationToken ct = default) => _inner.GetSaleDetailsByIdAsync(id, ct);
        public Task<SaleDetailsDto?> GetSaleDetailsByInvoiceNumberAsync(string inv, CancellationToken ct = default) => _inner.GetSaleDetailsByInvoiceNumberAsync(inv, ct);
        public Task<IReadOnlyList<SaleListItem>> GetSalesByCustomerAsync(uint cid, CancellationToken ct = default) => _inner.GetSalesByCustomerAsync(cid, ct);
        public Task<IReadOnlyList<SaleListItem>> GetSalesByCashierAsync(uint uid, DateOnly? f = null, DateOnly? t = null, CancellationToken ct = default) => _inner.GetSalesByCashierAsync(uid, f, t, ct);
        public Task<IReadOnlyList<SaleCustomerFilterItem>> GetFilterCustomersAsync(uint? sc = null, CancellationToken ct = default) => _inner.GetFilterCustomersAsync(sc, ct);
        public Task<IReadOnlyList<SaleCashierFilterItem>> GetFilterCashiersAsync(CancellationToken ct = default) => _inner.GetFilterCashiersAsync(ct);
    }

    private sealed class ClearSessionOnPaymentSaleRepository : ISaleRepository
    {
        private readonly ISaleRepository _inner;
        private readonly SessionService _session;
        public ClearSessionOnPaymentSaleRepository(ISaleRepository inner, SessionService session) { _inner = inner; _session = session; }
        public async Task<uint> CreatePaymentAsync(MySqlConnection c, MySqlTransaction t, Payment p, CancellationToken ct = default)
        {
            uint id = await _inner.CreatePaymentAsync(c, t, p, ct);
            _session.ClearSession(SessionEndReason.InactivityTimeout);
            return id;
        }
        public Task<bool> ExistsByInvoiceNumberAsync(string inv, CancellationToken ct = default) => _inner.ExistsByInvoiceNumberAsync(inv, ct);
        public Task<bool> ExistsByInvoiceNumberAsync(MySqlConnection c, MySqlTransaction t, string inv, CancellationToken ct = default) => _inner.ExistsByInvoiceNumberAsync(c, t, inv, ct);
        public Task<uint> CreateSaleHeaderAsync(MySqlConnection c, MySqlTransaction t, Sale s, CancellationToken ct = default) => _inner.CreateSaleHeaderAsync(c, t, s, ct);
        public Task UpdateSaleHeaderTotalsAsync(MySqlConnection c, MySqlTransaction t, uint id, decimal sub, decimal d, decimal tot, CancellationToken ct = default) => _inner.UpdateSaleHeaderTotalsAsync(c, t, id, sub, d, tot, ct);
        public Task<uint> CreateSaleItemAsync(MySqlConnection c, MySqlTransaction t, SaleItem i, CancellationToken ct = default) => _inner.CreateSaleItemAsync(c, t, i, ct);
        public Task<Sale?> LockSaleForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint id, CancellationToken ct = default) => _inner.LockSaleForUpdateAsync(c, t, id, ct);
        public Task<int> UpdateSaleStatusToVoidedAsync(MySqlConnection c, MySqlTransaction t, uint id, string? n, CancellationToken ct = default) => _inner.UpdateSaleStatusToVoidedAsync(c, t, id, n, ct);
        public Task<int> UpdatePaymentsStatusToRefundedAsync(MySqlConnection c, MySqlTransaction t, uint id, CancellationToken ct = default) => _inner.UpdatePaymentsStatusToRefundedAsync(c, t, id, ct);
        public Task<IReadOnlyList<SaleListItem>> SearchSalesAsync(SaleSearchCriteria? cr = null, CancellationToken ct = default) => _inner.SearchSalesAsync(cr, ct);
        public Task<SaleHistorySummaryDto> GetSalesHistorySummaryAsync(SaleSearchCriteria? cr = null, CancellationToken ct = default) => _inner.GetSalesHistorySummaryAsync(cr, ct);
        public Task<SaleDetailsDto?> GetSaleDetailsByIdAsync(uint id, CancellationToken ct = default) => _inner.GetSaleDetailsByIdAsync(id, ct);
        public Task<SaleDetailsDto?> GetSaleDetailsByInvoiceNumberAsync(string inv, CancellationToken ct = default) => _inner.GetSaleDetailsByInvoiceNumberAsync(inv, ct);
        public Task<IReadOnlyList<SaleListItem>> GetSalesByCustomerAsync(uint cid, CancellationToken ct = default) => _inner.GetSalesByCustomerAsync(cid, ct);
        public Task<IReadOnlyList<SaleListItem>> GetSalesByCashierAsync(uint uid, DateOnly? f = null, DateOnly? t = null, CancellationToken ct = default) => _inner.GetSalesByCashierAsync(uid, f, t, ct);
        public Task<IReadOnlyList<SaleCustomerFilterItem>> GetFilterCustomersAsync(uint? sc = null, CancellationToken ct = default) => _inner.GetFilterCustomersAsync(sc, ct);
        public Task<IReadOnlyList<SaleCashierFilterItem>> GetFilterCashiersAsync(CancellationToken ct = default) => _inner.GetFilterCashiersAsync(ct);
    }

    private sealed class UnreachableLookupSaleRepository : ISaleRepository
    {
        private readonly ISaleRepository _inner;
        private int _lookupCount;
        public UnreachableLookupSaleRepository(ISaleRepository inner) => _inner = inner;
        public Task<SaleDetailsDto?> GetSaleDetailsByInvoiceNumberAsync(string inv, CancellationToken ct = default)
        {
            _lookupCount++;
            if (_lookupCount >= 2) throw new TimeoutException("Simulated post-commit verification timeout.");
            return _inner.GetSaleDetailsByInvoiceNumberAsync(inv, ct);
        }
        public Task<bool> ExistsByInvoiceNumberAsync(string inv, CancellationToken ct = default) => _inner.ExistsByInvoiceNumberAsync(inv, ct);
        public Task<bool> ExistsByInvoiceNumberAsync(MySqlConnection c, MySqlTransaction t, string inv, CancellationToken ct = default) => _inner.ExistsByInvoiceNumberAsync(c, t, inv, ct);
        public Task<uint> CreateSaleHeaderAsync(MySqlConnection c, MySqlTransaction t, Sale s, CancellationToken ct = default) => _inner.CreateSaleHeaderAsync(c, t, s, ct);
        public Task UpdateSaleHeaderTotalsAsync(MySqlConnection c, MySqlTransaction t, uint id, decimal sub, decimal d, decimal tot, CancellationToken ct = default) => _inner.UpdateSaleHeaderTotalsAsync(c, t, id, sub, d, tot, ct);
        public Task<uint> CreateSaleItemAsync(MySqlConnection c, MySqlTransaction t, SaleItem i, CancellationToken ct = default) => _inner.CreateSaleItemAsync(c, t, i, ct);
        public Task<uint> CreatePaymentAsync(MySqlConnection c, MySqlTransaction t, Payment p, CancellationToken ct = default) => _inner.CreatePaymentAsync(c, t, p, ct);
        public Task<Sale?> LockSaleForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint id, CancellationToken ct = default) => _inner.LockSaleForUpdateAsync(c, t, id, ct);
        public Task<int> UpdateSaleStatusToVoidedAsync(MySqlConnection c, MySqlTransaction t, uint id, string? n, CancellationToken ct = default) => _inner.UpdateSaleStatusToVoidedAsync(c, t, id, n, ct);
        public Task<int> UpdatePaymentsStatusToRefundedAsync(MySqlConnection c, MySqlTransaction t, uint id, CancellationToken ct = default) => _inner.UpdatePaymentsStatusToRefundedAsync(c, t, id, ct);
        public Task<IReadOnlyList<SaleListItem>> SearchSalesAsync(SaleSearchCriteria? cr = null, CancellationToken ct = default) => _inner.SearchSalesAsync(cr, ct);
        public Task<SaleHistorySummaryDto> GetSalesHistorySummaryAsync(SaleSearchCriteria? cr = null, CancellationToken ct = default) => _inner.GetSalesHistorySummaryAsync(cr, ct);
        public Task<SaleDetailsDto?> GetSaleDetailsByIdAsync(uint id, CancellationToken ct = default) => _inner.GetSaleDetailsByIdAsync(id, ct);
        public Task<IReadOnlyList<SaleListItem>> GetSalesByCustomerAsync(uint cid, CancellationToken ct = default) => _inner.GetSalesByCustomerAsync(cid, ct);
        public Task<IReadOnlyList<SaleListItem>> GetSalesByCashierAsync(uint uid, DateOnly? f = null, DateOnly? t = null, CancellationToken ct = default) => _inner.GetSalesByCashierAsync(uid, f, t, ct);
        public Task<IReadOnlyList<SaleCustomerFilterItem>> GetFilterCustomersAsync(uint? sc = null, CancellationToken ct = default) => _inner.GetFilterCustomersAsync(sc, ct);
        public Task<IReadOnlyList<SaleCashierFilterItem>> GetFilterCashiersAsync(CancellationToken ct = default) => _inner.GetFilterCashiersAsync(ct);
    }

    private sealed class FailingRefundUpdateSaleRepository : ISaleRepository
    {
        private readonly ISaleRepository _inner;
        public FailingRefundUpdateSaleRepository(ISaleRepository inner) => _inner = inner;
        public Task<int> UpdatePaymentsStatusToRefundedAsync(MySqlConnection c, MySqlTransaction t, uint id, CancellationToken ct = default) =>
            throw new InvalidOperationException("Simulated payment refund update failure.");
        public Task<bool> ExistsByInvoiceNumberAsync(string inv, CancellationToken ct = default) => _inner.ExistsByInvoiceNumberAsync(inv, ct);
        public Task<bool> ExistsByInvoiceNumberAsync(MySqlConnection c, MySqlTransaction t, string inv, CancellationToken ct = default) => _inner.ExistsByInvoiceNumberAsync(c, t, inv, ct);
        public Task<uint> CreateSaleHeaderAsync(MySqlConnection c, MySqlTransaction t, Sale s, CancellationToken ct = default) => _inner.CreateSaleHeaderAsync(c, t, s, ct);
        public Task UpdateSaleHeaderTotalsAsync(MySqlConnection c, MySqlTransaction t, uint id, decimal sub, decimal d, decimal tot, CancellationToken ct = default) => _inner.UpdateSaleHeaderTotalsAsync(c, t, id, sub, d, tot, ct);
        public Task<uint> CreateSaleItemAsync(MySqlConnection c, MySqlTransaction t, SaleItem i, CancellationToken ct = default) => _inner.CreateSaleItemAsync(c, t, i, ct);
        public Task<uint> CreatePaymentAsync(MySqlConnection c, MySqlTransaction t, Payment p, CancellationToken ct = default) => _inner.CreatePaymentAsync(c, t, p, ct);
        public Task<Sale?> LockSaleForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint id, CancellationToken ct = default) => _inner.LockSaleForUpdateAsync(c, t, id, ct);
        public Task<int> UpdateSaleStatusToVoidedAsync(MySqlConnection c, MySqlTransaction t, uint id, string? n, CancellationToken ct = default) => _inner.UpdateSaleStatusToVoidedAsync(c, t, id, n, ct);
        public Task<IReadOnlyList<SaleListItem>> SearchSalesAsync(SaleSearchCriteria? cr = null, CancellationToken ct = default) => _inner.SearchSalesAsync(cr, ct);
        public Task<SaleHistorySummaryDto> GetSalesHistorySummaryAsync(SaleSearchCriteria? cr = null, CancellationToken ct = default) => _inner.GetSalesHistorySummaryAsync(cr, ct);
        public Task<SaleDetailsDto?> GetSaleDetailsByIdAsync(uint id, CancellationToken ct = default) => _inner.GetSaleDetailsByIdAsync(id, ct);
        public Task<SaleDetailsDto?> GetSaleDetailsByInvoiceNumberAsync(string inv, CancellationToken ct = default) => _inner.GetSaleDetailsByInvoiceNumberAsync(inv, ct);
        public Task<IReadOnlyList<SaleListItem>> GetSalesByCustomerAsync(uint cid, CancellationToken ct = default) => _inner.GetSalesByCustomerAsync(cid, ct);
        public Task<IReadOnlyList<SaleListItem>> GetSalesByCashierAsync(uint uid, DateOnly? f = null, DateOnly? t = null, CancellationToken ct = default) => _inner.GetSalesByCashierAsync(uid, f, t, ct);
        public Task<IReadOnlyList<SaleCustomerFilterItem>> GetFilterCustomersAsync(uint? sc = null, CancellationToken ct = default) => _inner.GetFilterCustomersAsync(sc, ct);
        public Task<IReadOnlyList<SaleCashierFilterItem>> GetFilterCashiersAsync(CancellationToken ct = default) => _inner.GetFilterCashiersAsync(ct);
    }

    private sealed class TestApprovedVoidReturnPolicy : ISaleVoidReturnPolicy
    {
        public bool IsStockReturnPolicyApproved => true;
        public SaleVoidReturnPolicyResult EvaluateStockReturn(SaleDetailsDto saleDetails, SaleVoidRequest request) =>
            SaleVoidReturnPolicyResult.Allowed();
    }

    private enum SimulatedMode { CommitThenThrow }

    private sealed class SimulatedCommitTransactionFactory : ISaleTransactionFactory
    {
        private readonly DatabaseConnection _db;
        private readonly SimulatedMode _mode;
        public SimulatedCommitTransactionFactory(DatabaseConnection db, SimulatedMode mode) { _db = db; _mode = mode; }
        public async Task<ISaleTransactionScope> BeginTransactionAsync(CancellationToken ct = default)
        {
            MySqlConnection conn = await _db.OpenConnectionAsync(ct);
            MySqlTransaction tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            return new Scope(conn, tx, _mode);
        }

        private sealed class Scope : ISaleTransactionScope
        {
            private readonly SimulatedMode _mode;
            public Scope(MySqlConnection conn, MySqlTransaction tx, SimulatedMode mode) { Connection = conn; Transaction = tx; _mode = mode; }
            public MySqlConnection Connection { get; }
            public MySqlTransaction Transaction { get; }
            public async Task CommitAsync(CancellationToken ct = default)
            {
                if (_mode == SimulatedMode.CommitThenThrow) await Transaction.CommitAsync(ct);
                throw new TimeoutException("Simulated connection drop during commit.");
            }
            public Task RollbackAsync(CancellationToken ct = default) => Transaction.RollbackAsync(ct);
            public async ValueTask DisposeAsync() { await Transaction.DisposeAsync(); await Connection.DisposeAsync(); }
        }
    }
}
