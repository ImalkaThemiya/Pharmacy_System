using System.IO;
using System.Security.Cryptography;
using System.Text;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.ViewModels.Inventory;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Full MySQL 8.0 transactional integration test suite executed strictly against an isolated
/// test database (<c>medicare_pharmacy_test</c>). Never modifies or writes to <c>medicare_pharmacy</c>.
/// </summary>
internal static class IsolatedMySqlIntegrationTests
{
    private const string IsolatedDatabaseName = "medicare_pharmacy_test";

    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        if (string.Equals(IsolatedDatabaseName, DatabaseConfiguration.DefaultDatabase, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to execute integration tests against the shared database.");
        }

        string? password = ResolvePasswordFromEnvironment();
        if (string.IsNullOrEmpty(password))
        {
            record("INT-00: Isolated MySQL integration setup", false, "MEDICARE_DB_PASSWORD environment variable is not set.");
            return;
        }

        string rootDir = LocateRepositoryRoot();
        string schemaSqlPath = Path.Combine(rootDir, "MediCarePharmacy", "Database", "01_create_schema.sql");
        string seedSqlPath = Path.Combine(rootDir, "MediCarePharmacy", "Database", "02_seed_data.sql");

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

        await ProvisionIsolatedDatabaseAsync(baseConfig, password, schemaSqlPath, seedSqlPath);

        try
        {
            DatabaseConnection db = new(isolatedConfig);
            MedicineCategoryRepository categoryRepo = new(db);
            MedicineRepository medicineRepo = new(db);
            MedicineBatchRepository batchRepo = new(db);
            StockMovementRepository movementRepo = new(db);
            InventoryReportRepository reportRepo = new(db);

            uint operatorUserId = await SeedIsolatedTestOperatorAsync(db);
            IInventoryAuthorizationProvider pharmAuth = new RoleBasedInventoryAuthorizationProvider(true, operatorUserId, "Pharmacist");
            IInventoryAuthorizationProvider invMgrAuth = new RoleBasedInventoryAuthorizationProvider(true, operatorUserId, "Inventory Manager");
            IInventoryAuthorizationProvider cashierAuth = new RoleBasedInventoryAuthorizationProvider(true, operatorUserId, "Cashier");
            IInventoryAuthorizationProvider denyAuth = new DefaultDenyInventoryAuthorizationProvider();

            MedicineCategoryService catService = new(categoryRepo, pharmAuth);
            MedicineService medService = new(medicineRepo, categoryRepo, pharmAuth);
            MedicineBatchService batchService = new(batchRepo, pharmAuth);
            InventoryStockService stockService = new(db, batchRepo, movementRepo, invMgrAuth);
            InventoryReportService reportService = new(reportRepo, movementRepo);

            await RunCaseAsync("INT-01: Medicine CRUD, search, filters, duplicate prevention & soft deactivation", async () =>
            {
                IReadOnlyList<MedicineCategory> cats = await catService.GetAllAsync();
                uint cat1 = cats[0].CategoryId;
                uint cat2 = cats[1].CategoryId;

                uint id = await medService.CreateAsync(new Medicine
                {
                    MedicineCode = "MED-INT-01",
                    CategoryId = cat1,
                    GenericName = "Loratadine",
                    BrandName = "Claritin",
                    DosageStrength = "10 mg",
                    DosageForm = "Tablet",
                    UnitOfMeasure = "Tablet",
                    ReorderLevel = 25,
                    Barcode = "8909990001112",
                    RequiresPrescription = false
                });

                TestAssert.True(id > 0, "Created medicine ID must be > 0.");
                MedicineLookupItem? byBarcode = await medService.GetByBarcodeAsync("8909990001112");
                TestAssert.True(byBarcode is not null && byBarcode.SellableQuantity == 0, "New medicine sellable stock must be 0.");

                // Duplicate code & barcode blocked
                await TestAssert.ThrowsAsync<InvalidOperationException>(() => medService.CreateAsync(new Medicine
                {
                    MedicineCode = "MED-INT-01", CategoryId = cat1, GenericName = "X", BrandName = "Y", DosageStrength = "1mg", DosageForm = "Tab", UnitOfMeasure = "Tab"
                }), "Duplicate code must be blocked.");
                await TestAssert.ThrowsAsync<InvalidOperationException>(() => medService.CreateAsync(new Medicine
                {
                    MedicineCode = "MED-INT-02", CategoryId = cat1, GenericName = "X", BrandName = "Y", DosageStrength = "1mg", DosageForm = "Tab", UnitOfMeasure = "Tab", Barcode = "8909990001112"
                }), "Duplicate barcode must be blocked.");

                // Edit & Soft deactivate
                Medicine fetched = (await medService.GetByIdAsync(id))!;
                fetched.BrandName = "Claritin Updated";
                fetched.CategoryId = cat2;
                fetched.ReorderLevel = 35;
                await medService.UpdateAsync(fetched);

                await medService.SetActiveStatusAsync(id, false);
                TestAssert.Equal(0, (await medService.SearchAsync("MED-INT-01", isActiveFilter: true)).Count, "Deactivated medicine must hide from Active Only.");
                TestAssert.Equal(1, (await medService.SearchAsync("MED-INT-01", isActiveFilter: false)).Count, "Deactivated medicine must appear in Inactive Only.");
                await medService.SetActiveStatusAsync(id, true);
            }, record);

            await RunCaseAsync("INT-02: Category CRUD, assigned count, unsafe delete prevention & deactivation", async () =>
            {
                IReadOnlyList<MedicineCategorySummaryItem> summaries = await catService.SearchSummariesAsync();
                MedicineCategorySummaryItem referenced = summaries.First(c => c.AssignedMedicineCount > 0);
                await TestAssert.ThrowsAsync<InvalidOperationException>(() => catService.DeleteAsync(referenced.CategoryId),
                    "Deleting category referenced by medicines must be blocked.");

                uint catId = await catService.CreateAsync(new MedicineCategory { CategoryName = "Dermatology IntTest", Description = "Skin care" });
                await catService.UpdateAsync(new MedicineCategory { CategoryId = catId, CategoryName = "Dermatology IntTest V2", Description = "Updated" });
                await catService.SetActiveStatusAsync(catId, false);
                TestAssert.Equal(1, (await catService.SearchSummariesAsync("Dermatology IntTest V2", isActiveFilter: false)).Count, "Deactivated category not found.");
                await catService.DeleteAsync(catId);
            }, record);

            await RunCaseAsync("INT-03: Batch retrieval, FEFO ordering, expired/inactive exclusion & permissible edits", async () =>
            {
                MedicineLookupItem pcm = (await medService.GetByCodeAsync("MED-0001"))!;
                MedicineLookupItem ctz = (await medService.GetByCodeAsync("MED-0003"))!;

                IReadOnlyList<BatchInventoryItem> pcmFefo = await batchService.GetSellableBatchesFefoAsync(pcm.MedicineId);
                TestAssert.Equal(2, pcmFefo.Count, "MED-0001 must return 2 sellable batches.");
                TestAssert.Equal("PCM-2026-A1", pcmFefo[0].BatchNumber, "Earliest-expiring batch must be first.");

                IReadOnlyList<BatchInventoryItem> ctzFefo = await batchService.GetSellableBatchesFefoAsync(ctz.MedicineId);
                TestAssert.Equal(1, ctzFefo.Count, "Expired CTZ-2024-EXP must be excluded.");
                TestAssert.Equal(120, await batchService.GetSellableStockAsync(ctz.MedicineId), "MED-0003 sellable stock must exclude expired 12.");

                // Deactivate batch -> excluded from FEFO, then restore
                BatchInventoryItem target = pcmFefo[0];
                await batchService.UpdateBatchAsync(new BatchEditRequest(target.BatchId, target.SellingPrice + 1m, IsActive: false, target.ManufactureDate, target.ExpiryDate, UpdateDates: false));
                TestAssert.Equal(1, (await batchService.GetSellableBatchesFefoAsync(pcm.MedicineId)).Count, "Inactive batch must be excluded from FEFO.");
                await batchService.UpdateBatchAsync(new BatchEditRequest(target.BatchId, target.SellingPrice, IsActive: true, target.ManufactureDate, target.ExpiryDate, UpdateDates: false));
            }, record);

            await RunCaseAsync("INT-04: Stock adjustment RBAC, negative-stock rejection, atomic logging & rollback", async () =>
            {
                BatchInventoryItem batch = (await batchService.SearchBatchesAsync(searchTerm: "PCM-2026-B2"))[0];
                InventoryStockService denySvc = new(db, batchRepo, movementRepo, denyAuth);
                InventoryStockService cashierSvc = new(db, batchRepo, movementRepo, cashierAuth);

                InventoryStockService pharmStockSvc = new(db, batchRepo, movementRepo, pharmAuth);
                await TestAssert.ThrowsAsync<UnauthorizedAccessException>(() => denySvc.AdjustStockAsync(new StockAdjustmentRequest(batch.BatchId, StockMovementType.AdjustmentOut, 5, operatorUserId, "Test")), "Unauth must be denied.");
                await TestAssert.ThrowsAsync<UnauthorizedAccessException>(() => cashierSvc.AdjustStockAsync(new StockAdjustmentRequest(batch.BatchId, StockMovementType.AdjustmentOut, 5, operatorUserId, "Test")), "Cashier must be denied.");
                await TestAssert.ThrowsAsync<UnauthorizedAccessException>(() => pharmStockSvc.AdjustStockAsync(new StockAdjustmentRequest(batch.BatchId, StockMovementType.AdjustmentOut, 5, operatorUserId, "Test")), "Pharmacist must be denied stock adjustments.");
                await TestAssert.ThrowsAsync<InvalidOperationException>(() => stockService.AdjustStockAsync(new StockAdjustmentRequest(batch.BatchId, StockMovementType.AdjustmentOut, 0, operatorUserId, "Zero")), "Zero qty must fail.");
                await TestAssert.ThrowsAsync<InvalidOperationException>(() => stockService.AdjustStockAsync(new StockAdjustmentRequest(batch.BatchId, StockMovementType.AdjustmentOut, 9999, operatorUserId, "Excess")), "Excessive deduction must fail.");

                // Atomic ADJUSTMENT_OUT (-20) & ADJUSTMENT_IN (+20)
                await stockService.AdjustStockAsync(new StockAdjustmentRequest(batch.BatchId, StockMovementType.AdjustmentOut, 20, operatorUserId, "Damaged stock: test"));
                TestAssert.Equal(280, (await batchRepo.GetByIdAsync(batch.BatchId))!.AvailableQuantity, "Expected 280 after -20.");
                await stockService.AdjustStockAsync(new StockAdjustmentRequest(batch.BatchId, StockMovementType.AdjustmentIn, 20, operatorUserId, "Stock-count correction: test"));
                TestAssert.Equal(300, (await batchRepo.GetByIdAsync(batch.BatchId))!.AvailableQuantity, "Expected 300 after +20.");

                // Simulated DB failure during stock_movements insert -> full rollback!
                InventoryStockService failingSvc = new(db, batchRepo, new FailingMovementRepo(), invMgrAuth);
                await TestAssert.ThrowsAsync<InvalidOperationException>(() => failingSvc.AdjustStockAsync(new StockAdjustmentRequest(batch.BatchId, StockMovementType.AdjustmentOut, 50, operatorUserId, "Rollback test")), "Failing repo must throw.");
                TestAssert.Equal(300, (await batchRepo.GetByIdAsync(batch.BatchId))!.AvailableQuantity, "Transaction rollback failed; quantity changed.");
            }, record);

            await RunCaseAsync("INT-05: Concurrent stock adjustments (10 parallel -15 on 100 units) & reconciliation", async () =>
            {
                MedicineLookupItem med = (await medService.GetByCodeAsync("MED-0008"))!;
                SupplierReferenceItem sup = (await batchService.GetActiveSupplierReferencesAsync())[0];

                uint concBatchId;
                await using (MySqlConnection conn = await db.OpenConnectionAsync())
                await using (MySqlTransaction tx = await conn.BeginTransactionAsync())
                {
                    concBatchId = await stockService.ReceivePurchaseBatchAsync(conn, tx, new BatchIntakeRequest(
                        med.MedicineId, sup.SupplierId, null, null, "CONC-TEST-01",
                        DateOnly.FromDateTime(DateTime.Today.AddDays(-10)),
                        DateOnly.FromDateTime(DateTime.Today.AddDays(200)),
                        10.00m, 15.00m, 100, operatorUserId, "Concurrency test intake"));
                    await tx.CommitAsync();
                }

                bool[] outcomes = await Task.WhenAll(Enumerable.Range(1, 10).Select(async i =>
                {
                    try
                    {
                        await stockService.AdjustStockAsync(new StockAdjustmentRequest(concBatchId, StockMovementType.AdjustmentOut, 15, operatorUserId, $"Concurrent #{i}"));
                        return true;
                    }
                    catch (InvalidOperationException)
                    {
                        return false;
                    }
                }));

                TestAssert.Equal(6, outcomes.Count(x => x), "Exactly 6 concurrent deductions must succeed.");
                TestAssert.Equal(4, outcomes.Count(x => !x), "Exactly 4 concurrent deductions must be rejected.");
                TestAssert.Equal(10, (await batchRepo.GetByIdAsync(concBatchId))!.AvailableQuantity, "Final batch stock must be 10.");

                IReadOnlyList<StockReconciliationItem> recon = await reportService.GetLedgerReconciliationAsync();
                TestAssert.True(recon.All(r => r.Variance == 0), "All batches must reconcile with 0 variance.");
            }, record);

            await RunCaseAsync("INT-06: Shared Member 03/04 contracts (Receive -> FEFO Deduct -> Void Restore)", async () =>
            {
                MedicineLookupItem pcm = (await medService.GetByCodeAsync("MED-0001"))!;
                uint saleId;

                await using (MySqlConnection conn = await db.OpenConnectionAsync())
                await using (MySqlTransaction tx = await conn.BeginTransactionAsync())
                {
                    await using MySqlCommand saleCmd = new("""
                        INSERT INTO sales (invoice_number, cashier_user_id, subtotal_amount, discount_amount, total_amount, status)
                        VALUES ('INV-TEST-0001', @uid, 1430.00, 0.00, 1430.00, 'COMPLETED');
                        """, conn, tx);
                    saleCmd.Parameters.AddWithValue("@uid", operatorUserId);
                    await saleCmd.ExecuteNonQueryAsync();
                    saleId = checked((uint)saleCmd.LastInsertedId);

                    // Deduct 200 units across FEFO batches (140 from PCM-2026-A1 + 60 from PCM-2026-B2)
                    IReadOnlyList<FefoBatchAllocation> slices = await stockService.DeductStockFefoAsync(conn, tx, pcm.MedicineId, 200, saleId, operatorUserId);
                    TestAssert.Equal(2, slices.Count, "FEFO deduction must split across 2 batches.");
                    TestAssert.Equal("PCM-2026-A1", slices[0].BatchNumber, "First slice must be PCM-2026-A1.");
                    TestAssert.Equal(140, slices[0].AllocatedQuantity, "First slice qty mismatch.");
                    TestAssert.Equal(60, slices[1].AllocatedQuantity, "Second slice qty mismatch.");

                    // Void sale restoration
                    foreach (FefoBatchAllocation slice in slices)
                    {
                        await stockService.RestoreStockForVoidedSaleAsync(conn, tx, slice.BatchId, slice.AllocatedQuantity, saleId, operatorUserId, "Void test");
                    }

                    await tx.CommitAsync();
                }

                TestAssert.Equal(440, await stockService.GetSellableStockAsync(pcm.MedicineId), "Void restore must return MED-0001 to 440.");
                IReadOnlyList<StockReconciliationItem> recon = await reportService.GetLedgerReconciliationAsync();
                TestAssert.True(recon.All(r => r.Variance == 0), "Reconciliation must hold 0 variance after FEFO deduct & restore.");
            }, record);

            await RunCaseAsync("INT-07: Expiry date boundaries (0d/7d/8d/60d/91d), low/out-of-stock & disposal", async () =>
            {
                DateOnly today = DateOnly.FromDateTime(DateTime.Today);
                MedicineLookupItem med = (await medService.GetByCodeAsync("MED-0001"))!;
                SupplierReferenceItem sup = (await batchService.GetActiveSupplierReferencesAsync())[0];

                uint expiredTodayId;
                await using (MySqlConnection conn = await db.OpenConnectionAsync())
                await using (MySqlTransaction tx = await conn.BeginTransactionAsync())
                {
                    expiredTodayId = await batchRepo.CreateAsync(conn, tx, new MedicineBatch
                    {
                        MedicineId = med.MedicineId, SupplierId = sup.SupplierId, BatchNumber = "EXP-TODAY",
                        ManufactureDate = today.AddDays(-60), ExpiryDate = today, PurchasePrice = 5m, SellingPrice = 8m,
                        ReceivedQuantity = 10, AvailableQuantity = 10, IsActive = true
                    });
                    await movementRepo.InsertAsync(conn, tx, new StockMovement
                    {
                        BatchId = expiredTodayId, MovementType = StockMovementType.OpeningStock,
                        QuantityChange = 10, QuantityBefore = 0, QuantityAfter = 10,
                        ReferenceType = StockMovementReferenceType.Opening, PerformedByUserId = operatorUserId, Reason = "Boundary setup"
                    });

                    uint b7 = await stockService.ReceivePurchaseBatchAsync(conn, tx, new BatchIntakeRequest(med.MedicineId, sup.SupplierId, null, null, "WIN-7D", today.AddDays(-30), today.AddDays(7), 5m, 8m, 10, operatorUserId, "7d"));
                    uint b8 = await stockService.ReceivePurchaseBatchAsync(conn, tx, new BatchIntakeRequest(med.MedicineId, sup.SupplierId, null, null, "WIN-8D", today.AddDays(-30), today.AddDays(8), 5m, 8m, 10, operatorUserId, "8d"));
                    uint b91 = await stockService.ReceivePurchaseBatchAsync(conn, tx, new BatchIntakeRequest(med.MedicineId, sup.SupplierId, null, null, "WIN-91D", today.AddDays(-30), today.AddDays(91), 5m, 8m, 10, operatorUserId, "91d"));
                    TestAssert.True(b7 > 0 && b8 > 0 && b91 > 0, "Boundary batches created.");
                    await tx.CommitAsync();
                }

                TestAssert.Equal(1, (await reportService.GetExpiredBatchesAsync("EXP-TODAY", ExpiredBatchFilter.WithRemainingStock)).Count, "Expires-today batch must be in Expired.");
                TestAssert.Equal(1, (await reportService.GetExpiringSoonBatchesAsync(7, "WIN-")).Count, "Only WIN-7D should match 7d window.");
                TestAssert.Equal(2, (await reportService.GetExpiringSoonBatchesAsync(30, "WIN-")).Count, "WIN-7D and WIN-8D should match 30d window.");
                TestAssert.Equal(2, (await reportService.GetExpiringSoonBatchesAsync(90, "WIN-")).Count, "WIN-91D must be excluded from 90d window.");

                // Dispose EXP-TODAY -> moves to DisposedOnly
                await stockService.WriteOffExpiredBatchAsync(expiredTodayId, operatorUserId, "Expired disposal test", deactivateBatch: true);
                TestAssert.Equal(0, (await reportService.GetExpiredBatchesAsync("EXP-TODAY", ExpiredBatchFilter.WithRemainingStock)).Count, "Disposed batch should leave RemainingStock.");
                TestAssert.Equal(1, (await reportService.GetExpiredBatchesAsync("EXP-TODAY", ExpiredBatchFilter.DisposedOnly)).Count, "Disposed batch must appear in DisposedOnly.");
            }, record);

            await RunCaseAsync("INT-08: Valuation exact LKR math (physical vs sellable), all 6 reports & CSV export", async () =>
            {
                IReadOnlyList<InventoryValuationItem> val = await reportService.GetInventoryValuationAsync();
                foreach (InventoryValuationItem row in val)
                {
                    TestAssert.Equal(row.PhysicalUnits, row.SellableUnits + row.NonSellableUnits, $"Unit balance failed for {row.CategoryName}.");
                    TestAssert.Equal(row.PhysicalAcquisitionCostLkr, row.SellableAcquisitionCostLkr + row.NonSellableAcquisitionCostLkr, $"Cost balance failed for {row.CategoryName}.");
                    TestAssert.Equal(row.PotentialSellableMarginLkr, row.SellableRetailValueLkr - row.SellableAcquisitionCostLkr, $"Margin failed for {row.CategoryName}.");
                }

                InventoryValuationItem anti = val.First(v => v.CategoryName == "Antihistamines");
                TestAssert.Equal(852.00m, anti.PhysicalAcquisitionCostLkr, "Antihistamines physical cost mismatch.");
                TestAssert.Equal(780.00m, anti.SellableAcquisitionCostLkr, "Antihistamines sellable cost mismatch.");
                TestAssert.Equal(72.00m, anti.NonSellableAcquisitionCostLkr, "Antihistamines non-sellable cost mismatch.");
                TestAssert.Equal(1320.00m, anti.SellableRetailValueLkr, "Antihistamines sellable retail mismatch.");
                TestAssert.Equal(540.00m, anti.PotentialSellableMarginLkr, "Antihistamines sellable margin mismatch.");

                // Export all 6 reports via InventoryReportsViewModel
                InventoryReportsViewModel rVm = new(reportService, catService, medService, new CsvExportService(), new ReportExportDialogService());
                await rVm.InitializeAsync();

                string tempDir = Path.Combine(Path.GetTempPath(), $"medicare_int_csv_{Guid.NewGuid():N}");
                Directory.CreateDirectory(tempDir);
                try
                {
                    foreach (InventoryReportDefinition def in rVm.ReportDefinitions)
                    {
                        rVm.SelectedReport = def;
                        await rVm.GenerateSelectedReportAsync();
                        string csvPath = Path.Combine(tempDir, $"{def.FileSlug}.csv");
                        await rVm.ExportCurrentReportToCsvAsync(csvPath);
                        TestAssert.True(File.Exists(csvPath), $"CSV export failed for {def.Title}.");
                        string[] lines = (await File.ReadAllLinesAsync(csvPath, Encoding.UTF8)).Where(l => !string.IsNullOrEmpty(l)).ToArray();
                        TestAssert.Equal(rVm.CurrentRowCount + 1, lines.Length, $"CSV line count mismatch for {def.Title}.");
                    }
                }
                finally
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, recursive: true);
                    }
                }
            }, record);
        }
        finally
        {
            await DropIsolatedDatabaseAsync(baseConfig, password);
        }
    }

    private static async Task ProvisionIsolatedDatabaseAsync(
        DatabaseConfiguration baseConfig,
        string password,
        string schemaSqlPath,
        string seedSqlPath)
    {
        MySqlConnectionStringBuilder builder = new()
        {
            Server = baseConfig.Server,
            Port = baseConfig.Port,
            UserID = baseConfig.Username,
            Password = password,
            AllowUserVariables = true
        };

        await using MySqlConnection conn = new(builder.ConnectionString);
        await conn.OpenAsync();

        await ExecuteScriptAsync(conn, $"DROP DATABASE IF EXISTS `{IsolatedDatabaseName}`;");
        string schemaSql = (await File.ReadAllTextAsync(schemaSqlPath)).Replace("medicare_pharmacy", IsolatedDatabaseName, StringComparison.Ordinal);
        string seedSql = (await File.ReadAllTextAsync(seedSqlPath)).Replace("medicare_pharmacy", IsolatedDatabaseName, StringComparison.Ordinal);

        await ExecuteScriptAsync(conn, schemaSql);
        await ExecuteScriptAsync(conn, seedSql);
    }

    private static async Task DropIsolatedDatabaseAsync(DatabaseConfiguration baseConfig, string password)
    {
        if (!IsolatedDatabaseName.EndsWith("_test", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Safety guard prevented dropping a non-test database.");
        }

        MySqlConnectionStringBuilder builder = new()
        {
            Server = baseConfig.Server,
            Port = baseConfig.Port,
            UserID = baseConfig.Username,
            Password = password
        };

        await using MySqlConnection conn = new(builder.ConnectionString);
        await conn.OpenAsync();
        await ExecuteScriptAsync(conn, $"DROP DATABASE IF EXISTS `{IsolatedDatabaseName}`;");
    }

    private static async Task ExecuteScriptAsync(MySqlConnection connection, string sqlScript)
    {
        // Strip single-line -- comments and execute each semicolon-terminated statement cleanly.
        IEnumerable<string> cleanedLines = sqlScript
            .Replace("\r\n", "\n")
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

            await using MySqlCommand cmd = new(statement, connection);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    private static async Task<uint> SeedIsolatedTestOperatorAsync(DatabaseConnection db)
    {
        await using MySqlConnection conn = await db.OpenConnectionAsync();
        await using MySqlCommand roleCmd = new("SELECT role_id FROM roles WHERE role_name = 'Pharmacist' LIMIT 1;", conn);
        uint roleId = Convert.ToUInt32(await roleCmd.ExecuteScalarAsync());

        string hash = $"TESTHASH${Convert.ToHexString(RandomNumberGenerator.GetBytes(32))}";
        await using MySqlCommand userCmd = new("""
            INSERT INTO users (role_id, username, password_hash, full_name, is_active)
            VALUES (@roleId, 'test_pharmacist', @hash, 'Isolated Test Pharmacist', 1);
            """, conn);
        userCmd.Parameters.AddWithValue("@roleId", roleId);
        userCmd.Parameters.AddWithValue("@hash", hash);
        await userCmd.ExecuteNonQueryAsync();
        return checked((uint)userCmd.LastInsertedId);
    }

    private static string? ResolvePasswordFromEnvironment()
    {
        string? value = Environment.GetEnvironmentVariable(DatabaseConfiguration.DefaultPasswordEnvironmentVariable, EnvironmentVariableTarget.Process);
        if (!string.IsNullOrEmpty(value)) return value;
        if (OperatingSystem.IsWindows())
        {
            value = Environment.GetEnvironmentVariable(DatabaseConfiguration.DefaultPasswordEnvironmentVariable, EnvironmentVariableTarget.User);
            if (!string.IsNullOrEmpty(value)) return value;
            value = Environment.GetEnvironmentVariable(DatabaseConfiguration.DefaultPasswordEnvironmentVariable, EnvironmentVariableTarget.Machine);
            if (!string.IsNullOrEmpty(value)) return value;
        }
        return null;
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

        throw new DirectoryNotFoundException("Could not locate MediCarePharmacy.slnx repository root.");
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

    private sealed class FailingMovementRepo : IStockMovementRepository
    {
        public Task<ulong> InsertAsync(MySqlConnection c, MySqlTransaction t, StockMovement m, CancellationToken ct = default)
            => throw new InvalidOperationException("Simulated DB failure on stock_movements insert.");
        public Task<IReadOnlyList<StockMovementHistoryItem>> GetHistoryAsync(uint? b = null, uint? m = null, StockMovementType? mt = null, DateTime? f = null, DateTime? t = null, int l = 200, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<IReadOnlyList<StockReconciliationItem>> GetReconciliationAsync(CancellationToken ct = default)
            => throw new NotImplementedException();
    }
}
