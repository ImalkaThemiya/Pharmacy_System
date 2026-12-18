using System.IO;
using System.Security.Cryptography;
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
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Auth;
using MediCarePharmacy.Services.Sales;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Isolated MySQL integration tests for Member 04 Prompt 06 (Sales &amp; Financial Reports).
/// Verifies anti-double-counting joins, item + invoice discount gross profit accuracy,
/// historical COGS immutability, inclusive date boundaries, all 4 payment methods + split
/// payments + cash change exclusion + refunded separation, voided exclusion, and RBAC denial
/// against isolated <c>medicare_pharmacy_test</c> (strictly refuses <c>medicare_pharmacy</c>).
/// </summary>
internal static class FinancialReportsIsolatedMySqlIntegrationTests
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
            record("FREP-INT-00: Isolated MySQL setup", false, "MEDICARE_DB_PASSWORD environment variable is not set.");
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
            (uint adminId, uint pharmId, uint cashierId, uint inactiveCashierId) = await SeedUsersAsync(db);

            SessionService adminSession = CreateSession(adminId, 1, SystemRoleNames.Administrator, "frep_admin", "Report Admin");
            AuthorizationService adminAuth = new(adminSession, adminSession, new DatabaseAccountStatusRevalidator(db));

            SessionService pharmSession = CreateSession(pharmId, 2, SystemRoleNames.Pharmacist, "frep_pharm", "Report Pharmacist");
            AuthorizationService pharmAuth = new(pharmSession, pharmSession, new DatabaseAccountStatusRevalidator(db));

            SessionService cashierSession = CreateSession(cashierId, 3, SystemRoleNames.Cashier, "frep_cashier", "Report Cashier");
            AuthorizationService cashierAuth = new(cashierSession, cashierSession, new DatabaseAccountStatusRevalidator(db));

            MedicineRepository medRepo = new(db);
            MedicineCategoryRepository catRepo = new(db);
            MedicineBatchRepository batchRepo = new(db);
            StockMovementRepository moveRepo = new(db);
            MedicineService medLookup = new(medRepo, catRepo);
            InventoryStockService stockSvc = new(db, batchRepo, moveRepo);

            SaleRepository saleRepo = new(db);
            CustomerRepository customerRepo = new(db);
            SaleService adminSaleSvc = new(db, saleRepo, customerRepo, medLookup, stockSvc, adminAuth, adminSession, new PendingOperationTracker(), SettingsService.Shared);
            SaleService cashierSaleSvc = new(db, saleRepo, customerRepo, medLookup, stockSvc, cashierAuth, cashierSession, new PendingOperationTracker(), SettingsService.Shared);

            SalesReportRepository reportRepo = new(db);
            SalesReportService adminReportSvc = new(reportRepo, adminAuth, adminSession);
            SalesReportService pharmReportSvc = new(reportRepo, pharmAuth, pharmSession);
            SalesReportService cashierReportSvc = new(reportRepo, cashierAuth, cashierSession);

            // Seed real sales via SaleService so every batch, stock_movement, sale_item, and payment is 100% schema-faithful:
            // Sale 1 (Admin, multi-batch FEFO + multi-item + item discount + invoice discount + split payment Cash/Card):
            //   MED-0001: 150 units -> 140 @ buy 4.50 / sell 7.00 (980.00) + 10 @ buy 5.00 / sell 7.50 (75.00) = 1,055.00 gross, COGS = 630 + 50 = 680.00
            //   MED-0008: 10 units  -> 10  @ buy 8.50 / sell 15.00 = 150.00 gross, COGS = 85.00
            //   Item discounts: MED-0001 = 5.00, MED-0008 = 10.00 -> Total item discounts = 15.00, Subtotal = 1,190.00
            //   Invoice discount: 40.00 -> Net Total = 1,150.00
            //   Total COGS = 680 + 85 = 765.00 -> Exact Gross Profit = 1,150.00 - 765.00 = 385.00 (NOT 425.00!)
            //   Split payments: Card 650.00 (exact) + Cash 500.00 (tendered 600.00, change 100.00)
            SaleReceiptResult s1 = await adminSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                CustomerId: 1,
                InvoiceDiscountAmount: 40.00m,
                Notes: "Multi-batch + split + item & invoice discounts",
                Items:
                [
                    new SaleCartItemRequest(1, 150, 5.00m),
                    new SaleCartItemRequest(8, 10, 10.00m)
                ],
                Payments:
                [
                    new PaymentSettlementRequest(PaymentMethod.Card, 650.00m, 650.00m, "CARD-001"),
                    new PaymentSettlementRequest(PaymentMethod.Cash, 500.00m, 600.00m, null)
                ],
                ExpectedTotalAmountLkr: 1150.00m));

            // Sale 2 (Cashier, Bank Transfer, MED-0003 Cetirizine 4 units @ buy 6.50 / sell 11.00 = 44.00, COGS = 26.00, GP = 18.00)
            SaleReceiptResult s2 = await cashierSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                CustomerId: null, InvoiceDiscountAmount: 0m, Notes: "Bank transfer sale",
                Items: [new SaleCartItemRequest(3, 4, 0m)],
                Payments: [new PaymentSettlementRequest(PaymentMethod.BankTransfer, 44.00m, 44.00m, "BT-2026-01")],
                ExpectedTotalAmountLkr: 44.00m));

            // Sale 3 (Admin, Mobile Payment, MED-0008 Vitamin C 6 units @ buy 8.50 / sell 15.00 = 90.00, COGS = 51.00, GP = 39.00)
            SaleReceiptResult s3 = await adminSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                CustomerId: 2, InvoiceDiscountAmount: 0m, Notes: "Mobile payment sale",
                Items: [new SaleCartItemRequest(8, 6, 0m)],
                Payments: [new PaymentSettlementRequest(PaymentMethod.MobilePayment, 90.00m, 90.00m, "MOB-7788")],
                ExpectedTotalAmountLkr: 90.00m));

            // Sale 4 (Admin -> VOIDED with Refunded Cash payment, MED-0008 4 units @ 15.00 = 60.00): MUST be excluded from completed metrics!
            SaleReceiptResult s4 = await adminSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                CustomerId: null, InvoiceDiscountAmount: 0m, Notes: "Will be voided",
                Items: [new SaleCartItemRequest(8, 4, 0m)],
                Payments: [new PaymentSettlementRequest(PaymentMethod.Cash, 60.00m, 100.00m, null)],
                ExpectedTotalAmountLkr: 60.00m));
            await adminSaleSvc.VoidSaleAsync(new SaleVoidRequest(s4.SaleId, "Customer cancelled order", RestoreVerifiedStockToInventory: false, RefundConfirmed: true));

            // Place controlled timestamps across dates/weeks/months + reassign s2's duplicate? Keep s1/s2/s3/s4 on distinct controlled dates:
            // s1: 2026-11-10 10:15:00 (Nov, Week of 2026-11-09)
            // s2: 2026-12-07 00:00:00 (Dec, Week of 2026-12-07 — exact StartDate midnight boundary)
            // s3: 2026-12-09 23:59:59 (Dec, Week of 2026-12-07 — exact EndDate 23:59:59 boundary)
            // s4: 2026-12-08 14:00:00 (Dec, VOIDED)
            await ExecuteSqlAsync(db, $"UPDATE sales SET sale_date = '2026-11-10 10:15:00' WHERE sale_id = {s1.SaleId};");
            await ExecuteSqlAsync(db, $"UPDATE sales SET sale_date = '2026-12-07 00:00:00' WHERE sale_id = {s2.SaleId};");
            await ExecuteSqlAsync(db, $"UPDATE sales SET sale_date = '2026-12-09 23:59:59' WHERE sale_id = {s3.SaleId};");
            await ExecuteSqlAsync(db, $"UPDATE sales SET sale_date = '2026-12-08 14:00:00' WHERE sale_id = {s4.SaleId};");

            // Also test historical inactive cashier preservation by deactivating cashierId? Keep cashierId active for RBAC test;
            // assign s3 to inactiveCashierId (already inactive in DB) to verify inactive cashiers appear in historical Cashier report!
            await ExecuteSqlAsync(db, $"UPDATE sales SET cashier_user_id = {inactiveCashierId} WHERE sale_id = {s3.SaleId};");

            // Mutate batch purchase_price and selling_price AFTER sales to prove historical COGS & revenue remain immutable!
            await ExecuteSqlAsync(db, "UPDATE medicine_batches SET purchase_price = 999.99, selling_price = 1999.99;");

            await RunCaseAsync("FREP-INT-01: Zero double-counting across 3 sale_items + 2 split payments, invoice discount in Gross Profit & historical COGS immutability", async () =>
            {
                // Filter strictly to s1's day (2026-11-10)
                SalesFinancialSummary s1Summary = await adminReportSvc.GetFinancialSummaryAsync(
                    new SalesReportFilter(StartDate: new DateOnly(2026, 11, 10), EndDate: new DateOnly(2026, 11, 10)));

                TestAssert.Equal(1, s1Summary.CompletedSaleCount, "1 invoice (not multiplied by 3 sale_items or 2 payments).");
                TestAssert.Equal(160, s1Summary.TotalUnitsSold, "150 + 10 = 160 units.");
                TestAssert.Equal(1205.00m, s1Summary.GrossSalesLkr, "Gross sales before discounts == 1055 + 150 = 1205.00.");
                TestAssert.Equal(15.00m, s1Summary.TotalItemDiscountsLkr, "Item discounts == 5 + 10 = 15.00.");
                TestAssert.Equal(40.00m, s1Summary.TotalInvoiceDiscountsLkr, "Invoice discount == 40.00 (never multiplied by 3 lines!).");
                TestAssert.Equal(1150.00m, s1Summary.NetRevenueLkr, "Completed net revenue == 1150.00.");
                TestAssert.Equal(765.00m, s1Summary.HistoricalCogsLkr, "Historical COGS == 630 + 50 + 85 = 765.00 (unaffected by later 999.99 batch edit!).");
                TestAssert.Equal(385.00m, s1Summary.GrossProfitLkr, "Gross Profit == 1150.00 - 765.00 = 385.00 (includes 40.00 invoice discount!).");

                // All-dates completed summary = s1 (1150) + s2 (44) + s3 (90) = 1,284.00 (s4 VOIDED 60.00 excluded!)
                SalesFinancialSummary allSummary = await adminReportSvc.GetFinancialSummaryAsync(new SalesReportFilter());
                TestAssert.Equal(3, allSummary.CompletedSaleCount, "3 completed sales (voided s4 excluded).");
                TestAssert.Equal(1284.00m, allSummary.NetRevenueLkr, "Total completed revenue == 1284.00.");
                TestAssert.Equal(842.00m, allSummary.HistoricalCogsLkr, "Total COGS == 765 + 26 + 51 = 842.00.");
                TestAssert.Equal(442.00m, allSummary.GrossProfitLkr, "Total Gross Profit == 1284 - 842 = 442.00.");
            }, record);

            await RunCaseAsync("FREP-INT-02: Inclusive date boundaries (00:00:00 & 23:59:59 included) and empty range safe results", async () =>
            {
                // Dec 7 to Dec 9 includes s2 (Dec 7 00:00:00) and s3 (Dec 9 23:59:59), excludes s1 (Nov 10) and voided s4 (Dec 8)
                SalesFinancialSummary decWindow = await adminReportSvc.GetFinancialSummaryAsync(
                    new SalesReportFilter(StartDate: new DateOnly(2026, 12, 7), EndDate: new DateOnly(2026, 12, 9)));
                TestAssert.Equal(2, decWindow.CompletedSaleCount, "Includes 00:00:00 StartDate and 23:59:59 EndDate.");
                TestAssert.Equal(134.00m, decWindow.NetRevenueLkr, "44.00 + 90.00 = 134.00.");

                // Dec 7 to Dec 8 includes s2 ONLY (excludes s3 on Dec 9 23:59:59 and voided s4 on Dec 8)
                SalesFinancialSummary dec7To8 = await adminReportSvc.GetFinancialSummaryAsync(
                    new SalesReportFilter(StartDate: new DateOnly(2026, 12, 7), EndDate: new DateOnly(2026, 12, 8)));
                TestAssert.Equal(1, dec7To8.CompletedSaleCount, "Excludes Dec 9 sale.");
                TestAssert.Equal(44.00m, dec7To8.NetRevenueLkr, "Exact 44.00.");

                // Empty date range returns zeros and safe 0.00% margin
                SalesFinancialSummary emptyRange = await adminReportSvc.GetFinancialSummaryAsync(
                    new SalesReportFilter(StartDate: new DateOnly(2025, 1, 1), EndDate: new DateOnly(2025, 1, 31)));
                TestAssert.Equal(0, emptyRange.CompletedSaleCount, "0 sales in empty window.");
                TestAssert.Equal(0m, emptyRange.GrossMarginPercent, "0.00% margin on zero revenue.");
            }, record);

            await RunCaseAsync("FREP-INT-03: Daily, Weekly (Mon-Sun) and Monthly period breakdowns", async () =>
            {
                IReadOnlyList<SalesPeriodReportItem> daily = await adminReportSvc.GetPeriodBreakdownAsync(
                    new SalesReportFilter(Granularity: SalesReportGranularity.Daily));
                TestAssert.Equal(3, daily.Count, "3 distinct sale days.");

                IReadOnlyList<SalesPeriodReportItem> weekly = await adminReportSvc.GetPeriodBreakdownAsync(
                    new SalesReportFilter(Granularity: SalesReportGranularity.Weekly));
                TestAssert.Equal(2, weekly.Count, "2 distinct weeks (Nov 9 week + Dec 7 week).");
                SalesPeriodReportItem decWeek = weekly.Single(w => w.PeriodStart == new DateOnly(2026, 12, 7));
                TestAssert.Equal(2, decWeek.CompletedSaleCount, "Dec 7 + Dec 9 combined into Week of 2026-12-07.");
                TestAssert.Equal(134.00m, decWeek.NetRevenueLkr, "Dec week net revenue == 134.00.");

                IReadOnlyList<SalesPeriodReportItem> monthly = await adminReportSvc.GetPeriodBreakdownAsync(
                    new SalesReportFilter(Granularity: SalesReportGranularity.Monthly));
                TestAssert.Equal(2, monthly.Count, "2 distinct months (2026-12 and 2026-11).");
                TestAssert.Equal("2026-12", monthly[0].PeriodLabel, "Newest month first.");
                TestAssert.Equal(1150.00m, monthly.Single(m => m.PeriodLabel == "2026-11").NetRevenueLkr, "Nov revenue == 1150.00.");
            }, record);

            await RunCaseAsync("FREP-INT-04: Medicine-wise, Best-Selling (Top N) & Cashier-wise (including inactive cashier) reports", async () =>
            {
                IReadOnlyList<MedicineSalesReportItem> allMeds = await adminReportSvc.GetMedicineSalesReportAsync(new SalesReportFilter());
                TestAssert.Equal(3, allMeds.Count, "3 distinct medicines sold across completed sales.");
                TestAssert.Equal("MED-0001", allMeds[0].MedicineCode, "MED-0001 leads with 150 units.");
                TestAssert.Equal(16, allMeds.Single(m => m.MedicineCode == "MED-0008").TotalUnitsSold,
                    "MED-0008 units == 10 (s1) + 6 (s3) = 16 (voided s4's 4 units excluded!).");

                IReadOnlyList<MedicineSalesReportItem> top2 = await adminReportSvc.GetBestSellingMedicinesAsync(new SalesReportFilter(), topLimit: 2);
                TestAssert.Equal(2, top2.Count, "Top 2 limit respected.");
                TestAssert.Equal("MED-0001", top2[0].MedicineCode, "Rank 1: MED-0001 (150 units).");
                TestAssert.Equal("MED-0008", top2[1].MedicineCode, "Rank 2: MED-0008 (16 units).");

                IReadOnlyList<CashierSalesReportItem> cashiers = await adminReportSvc.GetCashierSalesReportAsync(new SalesReportFilter());
                TestAssert.Equal(3, cashiers.Count, "3 cashiers (Admin, inactive historical cashier, active Cashier).");
                CashierSalesReportItem inactiveRow = cashiers.Single(c => c.CashierUserId == inactiveCashierId);
                TestAssert.True(!inactiveRow.IsActive && inactiveRow.NetRevenueLkr == 90.00m,
                    "Inactive historical cashier preserved accurately in Cashier-wise report.");
            }, record);

            await RunCaseAsync("FREP-INT-05: Payment method report covers all 4 methods, split payments, excludes cash change from revenue & separates refunded payments", async () =>
            {
                IReadOnlyList<PaymentMethodSummaryItem> payments = await adminReportSvc.GetPaymentMethodSummaryAsync(new SalesReportFilter());
                TestAssert.Equal(4, payments.Count, "All 4 payment methods present (Cash, Card, Bank Transfer, Mobile Payment).");

                PaymentMethodSummaryItem cash = payments.Single(p => p.PaymentMethod == PaymentMethod.Cash);
                TestAssert.Equal(1, cash.PaymentCount, "1 PAID cash payment (s1 split).");
                TestAssert.Equal(500.00m, cash.NetCollectedLkr, "Cash net collected == 500.00 (100.00 change NOT counted as revenue!).");
                TestAssert.Equal(600.00m, cash.TotalTenderedLkr, "Cash tendered == 600.00.");
                TestAssert.Equal(100.00m, cash.TotalChangeGivenLkr, "Cash change given == 100.00.");
                TestAssert.Equal(1, cash.RefundedPaymentCount, "1 REFUNDED cash payment (voided s4).");
                TestAssert.Equal(60.00m, cash.RefundedAmountLkr, "Refunded cash amount == 60.00.");

                PaymentMethodSummaryItem card = payments.Single(p => p.PaymentMethod == PaymentMethod.Card);
                TestAssert.Equal(650.00m, card.NetCollectedLkr, "Card split portion == 650.00.");

                PaymentMethodSummaryItem bank = payments.Single(p => p.PaymentMethod == PaymentMethod.BankTransfer);
                TestAssert.Equal(44.00m, bank.NetCollectedLkr, "Bank transfer == 44.00.");

                PaymentMethodSummaryItem mobile = payments.Single(p => p.PaymentMethod == PaymentMethod.MobilePayment);
                TestAssert.Equal(90.00m, mobile.NetCollectedLkr, "Mobile payment == 90.00.");

                // Sum of Paid NetCollected across ALL methods MUST equal exact Completed-Sales Revenue!
                decimal sumNetCollected = payments.Sum(p => p.NetCollectedLkr);
                TestAssert.Equal(1284.00m, sumNetCollected, "Sum of paid payment net collected reconciles 100% with Completed-Sales Revenue (1,284.00).");
            }, record);

            await RunCaseAsync("FREP-INT-06: Voided transaction audit report + Pharmacist/Cashier RBAC denial on live DB", async () =>
            {
                VoidedTransactionsReportDto voided = await adminReportSvc.GetVoidedTransactionsReportAsync(new SalesReportFilter());
                TestAssert.Equal(1, voided.Summary.VoidedSaleCount, "1 voided sale recorded.");
                TestAssert.Equal(60.00m, voided.Summary.TotalVoidedAmountLkr, "Voided total == 60.00.");
                TestAssert.Equal(1, voided.Summary.RefundedPaymentCount, "1 refunded payment.");
                TestAssert.Equal(60.00m, voided.Summary.TotalRefundedAmountLkr, "Refunded total == 60.00.");
                TestAssert.Equal(s4.InvoiceNumber, voided.Items[0].InvoiceNumber, "Audit table lists exact voided invoice.");

                await CatchAsync<AuthorizationDeniedException>(() => pharmReportSvc.GetFinancialSummaryAsync(new SalesReportFilter()),
                    "Pharmacist denied store-wide financial report.");
                await CatchAsync<AuthorizationDeniedException>(() => cashierReportSvc.GetPaymentMethodSummaryAsync(new SalesReportFilter()),
                    "Cashier denied store-wide payment method report.");
                await CatchAsync<AuthorizationDeniedException>(() => cashierReportSvc.GetVoidedTransactionsReportAsync(new SalesReportFilter()),
                    "Cashier denied voided transactions report.");
            }, record);

            await RunCaseAsync("FREP-INT-07: End-to-end cross-module workflow (M1 Auth -> M3 Purchase Receive -> M2 FEFO Stock -> M4 Sale/Dashboard -> M2 0-Variance Ledger)", async () =>
            {
                // Restore sane selling price on existing batches before receiving a brand-new earliest-expiry batch via Member 03
                PurchasingSessionAuthorizationAdapter purchAuthAdapter = new(adminAuth, adminSession);
                InventoryStockService m3StockSvc = new(db, batchRepo, moveRepo, purchAuthAdapter);
                PurchaseService m3PurchaseSvc = new(db, new PurchaseRepository(db), m3StockSvc, adminAuth, adminSession, new PendingOperationTracker());
                InventoryReportService m2ReportSvc = new(new InventoryReportRepository(db), moveRepo);

                int stockBeforePurchase = await stockSvc.GetSellableStockAsync(3); // MED-0003 Cetirizine
                DateOnly earliestExpiry = DateOnly.FromDateTime(DateTime.Today.AddDays(30));

                // 1) Member 03 receives 25 units of MED-0003 at purchase 8.00 / selling 14.00 with earliest expiry (+30d)
                PurchaseReceiptResult purchaseReceipt = await m3PurchaseSvc.RecordAndReceivePurchaseAsync(new PurchaseCreateRequest(
                    SupplierId: 1,
                    SupplierInvoiceNumber: "SUP-XMOD-001",
                    PurchaseDate: DateTime.Today,
                    DiscountAmount: 0.00m,
                    Notes: "Cross-module end-to-end purchase batch",
                    Items:
                    [
                        new PurchaseLineRequest(
                            MedicineId: 3,
                            BatchNumber: "CTZ-XMOD-FEFO1",
                            ManufactureDate: DateOnly.FromDateTime(DateTime.Today.AddDays(-10)),
                            ExpiryDate: earliestExpiry,
                            Quantity: 25,
                            UnitPurchasePrice: 8.00m,
                            UnitSellingPrice: 14.00m)
                    ]));

                TestAssert.True(purchaseReceipt.PurchaseId > 0, "Member 03 purchase committed.");
                TestAssert.Equal(stockBeforePurchase + 25, await stockSvc.GetSellableStockAsync(3),
                    "Member 02 sellable stock increased by exact 25 units after Member 03 purchase.");

                // 2) Member 04 Cashier sells 10 units of MED-0003 -> FEFO MUST consume CTZ-XMOD-FEFO1 (earliest expiry @ 8.00 cost / 14.00 sell)
                SaleReceiptResult saleReceipt = await cashierSaleSvc.ProcessSaleAsync(new SaleCreateRequest(
                    CustomerId: 1,
                    InvoiceDiscountAmount: 0.00m,
                    Notes: "Cross-module FEFO sale",
                    Items: [new SaleCartItemRequest(3, 10, 0.00m)], // 10 * 14.00 = 140.00
                    Payments: [new PaymentSettlementRequest(PaymentMethod.Cash, 140.00m, 150.00m, null)],
                    ExpectedTotalAmountLkr: 140.00m));

                TestAssert.Equal(stockBeforePurchase + 15, await stockSvc.GetSellableStockAsync(3),
                    "Member 02 sellable stock reflects +25 PURCHASE_IN and -10 SALE_OUT.");

                SaleDetailsDto adminSaleDetails = (await adminSaleSvc.GetSaleDetailsAsync(saleReceipt.SaleId))!;
                TestAssert.Equal("CTZ-XMOD-FEFO1", adminSaleDetails.Items[0].BatchNumber, "FEFO selected newly purchased earliest-expiry batch.");
                TestAssert.Equal(8.00m, adminSaleDetails.Items[0].UnitPurchasePriceLkr, "Historical acquisition cost 8.00 preserved from M3 purchase.");
                TestAssert.Equal(14.00m, adminSaleDetails.Items[0].UnitSellingPriceLkr, "Historical selling price 14.00 preserved from M3 purchase.");

                // 3) Member 04 Dashboard Service: Admin sees today's revenue 140.00 & GP 60.00; Cashier sees own shift 140.00 without COGS
                SalesDashboardService adminDashSvc = new(reportRepo, adminAuth, adminSession);
                SalesDashboardSummary adminDash = await adminDashSvc.GetAdminDashboardSummaryAsync();
                TestAssert.Equal(140.00m, adminDash.TodayNetRevenueLkr, "Admin dashboard today revenue == 140.00.");
                TestAssert.Equal(60.00m, adminDash.TodayGrossProfitLkr, "Admin dashboard today Gross Profit == 140.00 - 80.00 = 60.00.");

                SalesDashboardService cashierDashSvc = new(reportRepo, cashierAuth, cashierSession);
                await CatchAsync<AuthorizationDeniedException>(() => cashierDashSvc.GetAdminDashboardSummaryAsync(),
                    "Cashier denied Admin store-wide dashboard summary.");
                CashierShiftSummaryDto cashierShift = await cashierDashSvc.GetOwnShiftSummaryAsync(DateOnly.FromDateTime(DateTime.Today));
                TestAssert.Equal(1, cashierShift.OwnCompletedSaleCount, "Cashier shift shows 1 sale today.");
                TestAssert.Equal(140.00m, cashierShift.OwnNetSalesCollectedLkr, "Cashier shift collected == 140.00.");

                // 4) Member 02 Stock Ledger Reconciliation across ALL batches (including CTZ-XMOD-FEFO1): ZERO variance!
                IReadOnlyList<StockReconciliationItem> recon = await m2ReportSvc.GetLedgerReconciliationAsync();
                TestAssert.Equal(0, recon.Count(r => !r.IsReconciled), "Zero ledger variance across PURCHASE_IN + SALE_OUT + RETURN_IN.");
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

    private static async Task<(uint AdminId, uint PharmId, uint CashierId, uint InactiveCashierId)> SeedUsersAsync(DatabaseConnection db)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();

        async Task<uint> InsertUserAsync(uint roleId, string username, string fullName, string email, string phone, bool isActive)
        {
            string h = "TEST_ONLY_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            await using MySqlCommand cmd = new("""
                INSERT INTO users (role_id, username, password_hash, full_name, email, phone, is_active)
                VALUES (@r, @u, @h, @fn, @e, @p, @a);
                """, conn);
            cmd.Parameters.AddWithValue("@r", roleId);
            cmd.Parameters.AddWithValue("@u", username);
            cmd.Parameters.AddWithValue("@h", h);
            cmd.Parameters.AddWithValue("@fn", fullName);
            cmd.Parameters.AddWithValue("@e", email);
            cmd.Parameters.AddWithValue("@p", phone);
            cmd.Parameters.AddWithValue("@a", isActive ? 1 : 0);
            await cmd.ExecuteNonQueryAsync();
            return checked((uint)cmd.LastInsertedId);
        }

        uint adminId = await InsertUserAsync(1, "frep_admin", "Report Admin", "frep.admin@example.local", "0770000301", true);
        uint pharmId = await InsertUserAsync(2, "frep_pharm", "Report Pharmacist", "frep.pharm@example.local", "0770000302", true);
        uint cashierId = await InsertUserAsync(3, "frep_cashier", "Report Cashier", "frep.cashier@example.local", "0770000303", true);
        uint inactiveCashierId = await InsertUserAsync(3, "frep_old_cashier", "Former Cashier", "frep.old@example.local", "0770000304", false);
        return (adminId, pharmId, cashierId, inactiveCashierId);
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
}
