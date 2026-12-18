using System.IO;
using System.Text;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Pure non-UI unit tests covering Member 02 domain calculations, validations, RBAC rules,
/// FEFO allocation planning, and RFC-4180 CSV export without requiring MySQL connectivity.
/// </summary>
internal static class InventoryUnitTests
{
    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("UNIT-01: Batch sellability & expiry boundary calculations", TestBatchSellabilityAndStatusAsync, record);
        await RunCaseAsync("UNIT-02: Overview & alert status calculations (physical vs sellable)", TestOverviewAndAlertStatusAsync, record);
        await RunCaseAsync("UNIT-03: StockMovement enum SQL mapping round-trip", TestStockMovementEnumMappingAsync, record);
        await RunCaseAsync("UNIT-04: Fail-closed & role-based authorization rules", TestAuthorizationRulesAsync, record);
        await RunCaseAsync("UNIT-05: MedicineService validation & uniqueness rules", TestMedicineServiceValidationAsync, record);
        await RunCaseAsync("UNIT-06: MedicineCategoryService validation & unsafe delete guard", TestCategoryServiceValidationAsync, record);
        await RunCaseAsync("UNIT-07: MedicineBatchService FEFO planning & protected edit guards", TestBatchServiceFefoAndEditGuardsAsync, record);
        await RunCaseAsync("UNIT-08: CSV RFC-4180 escaping, UTF-8 BOM & empty dataset export", TestCsvExportAsync, record);
    }

    private static Task TestBatchSellabilityAndStatusAsync()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);

        MedicineBatch unexpired = new() { IsActive = true, AvailableQuantity = 10, ExpiryDate = today.AddDays(1) };
        MedicineBatch expiresToday = new() { IsActive = true, AvailableQuantity = 10, ExpiryDate = today };
        MedicineBatch inactive = new() { IsActive = false, AvailableQuantity = 10, ExpiryDate = today.AddDays(30) };
        MedicineBatch zeroStock = new() { IsActive = true, AvailableQuantity = 0, ExpiryDate = today.AddDays(30) };

        TestAssert.True(unexpired.IsEligibleForSale(today), "Batch expiring tomorrow must be eligible.");
        TestAssert.True(!expiresToday.IsEligibleForSale(today), "Batch expiring today must NOT be eligible.");
        TestAssert.True(!inactive.IsEligibleForSale(today), "Inactive batch must NOT be eligible.");
        TestAssert.True(!zeroStock.IsEligibleForSale(today), "Zero-quantity batch must NOT be eligible.");

        BatchInventoryItem expiringSoon = MakeBatch(daysUntilExpiry: 15, availableQty: 20, isActive: true, medActive: true);
        TestAssert.Equal("Expiring Soon", expiringSoon.StatusLabel, "15-day batch status mismatch.");
        TestAssert.Equal("Warning", expiringSoon.StatusBadgeState, "15-day batch badge mismatch.");
        TestAssert.True(expiringSoon.IsSellable, "15-day active batch must still be sellable.");

        BatchInventoryItem expired = MakeBatch(daysUntilExpiry: 0, availableQty: 5, isActive: true, medActive: true);
        TestAssert.Equal("Expired", expired.StatusLabel, "0-day batch must be Expired.");
        TestAssert.Equal("Error", expired.StatusBadgeState, "Expired batch must show Error badge.");
        TestAssert.True(!expired.IsSellable, "Expired batch must never be sellable.");

        BatchInventoryItem medInactive = MakeBatch(daysUntilExpiry: 90, availableQty: 15, isActive: true, medActive: false);
        TestAssert.True(!medInactive.IsSellable, "Batch of an inactive medicine must not be sellable.");
        return Task.CompletedTask;
    }

    private static Task TestOverviewAndAlertStatusAsync()
    {
        InventoryOverviewItem oosWithExpired = new(
            1, "MED-X", "Gen", "Brand", 1, "Cat", "5mg", "Tab", "Tab", 10, false,
            1, 0, TotalPhysicalQuantity: 15, SellableQuantity: 0, ExpiredQuantity: 15, InactiveBatchQuantity: 0);

        TestAssert.True(oosWithExpired.IsOutOfStock && !oosWithExpired.IsLowStock, "0 sellable stock must be Out-of-Stock.");
        TestAssert.Equal(15, oosWithExpired.NonSellableQuantity, "Non-sellable qty mismatch.");
        TestAssert.Equal("Error", oosWithExpired.StockStatusBadgeState, "Out-of-stock must use Error badge.");

        InventoryOverviewItem low = oosWithExpired with { SellableQuantity = 10, TotalPhysicalQuantity = 25 };
        TestAssert.True(low.IsLowStock && !low.IsOutOfStock, "Sellable == ReorderLevel must be Low-Stock.");
        TestAssert.Equal("Warning", low.StockStatusBadgeState, "Low-stock must use Warning badge.");

        InventoryOverviewItem healthy = oosWithExpired with { SellableQuantity = 11, TotalPhysicalQuantity = 11, ExpiredQuantity = 0 };
        TestAssert.Equal("In Stock", healthy.StockStatusLabel, "Sellable > ReorderLevel must be In Stock.");
        TestAssert.Equal("Success", healthy.StockStatusBadgeState, "Healthy stock must use Success badge.");

        BatchExpiryAlertItem expiredRemaining = new(1, 1, "M1", "G", "B", "5mg", "Sup", "B1", DateOnly.FromDateTime(DateTime.Today), 0, 20, 10, 5m, 50m, true);
        BatchExpiryAlertItem expiredDisposed = expiredRemaining with { AvailableQuantity = 0, StockCostAtRiskLkr = 0m };
        TestAssert.True(expiredRemaining.CanDispose && expiredRemaining.StatusBadgeState == "Error", "Expired with stock must be disposable (Error).");
        TestAssert.True(expiredDisposed.IsDisposed && !expiredDisposed.CanDispose && expiredDisposed.StatusBadgeState == "Neutral", "Disposed expired batch must be Neutral.");
        return Task.CompletedTask;
    }

    private static Task TestStockMovementEnumMappingAsync()
    {
        foreach (StockMovementType mt in Enum.GetValues<StockMovementType>())
        {
            string db = mt.ToDbValue();
            TestAssert.Equal(mt, StockMovementEnumMapper.ParseMovementType(db), $"MovementType round-trip failed for {mt}.");
        }

        foreach (StockMovementReferenceType rt in Enum.GetValues<StockMovementReferenceType>())
        {
            string db = rt.ToDbValue();
            TestAssert.Equal(rt, StockMovementEnumMapper.ParseReferenceType(db), $"ReferenceType round-trip failed for {rt}.");
        }

        TestAssert.True(StockMovementType.AdjustmentIn.IsInbound(), "AdjustmentIn must be inbound.");
        TestAssert.True(!StockMovementType.AdjustmentOut.IsInbound(), "AdjustmentOut must be outbound.");
        TestAssert.True(!StockMovementType.ExpiredWriteOff.IsInbound(), "ExpiredWriteOff must be outbound.");
        return Task.CompletedTask;
    }

    private static Task TestAuthorizationRulesAsync()
    {
        DefaultDenyInventoryAuthorizationProvider deny = new();
        TestAssert.True(!deny.IsAuthenticated && !deny.CanManageMedicines && deny.CurrentUserId is null, "DefaultDeny must deny all writes.");

        RoleBasedInventoryAuthorizationProvider admin = new(true, 1, "Administrator");
        RoleBasedInventoryAuthorizationProvider pharm = new(true, 2, "Pharmacist");
        RoleBasedInventoryAuthorizationProvider invMgr = new(true, 4, "Inventory Manager");
        RoleBasedInventoryAuthorizationProvider cashier = new(true, 3, "Cashier");
        RoleBasedInventoryAuthorizationProvider unauthAdmin = new(false, 1, "Administrator");

        TestAssert.True(admin.CanManageMedicines && admin.CanManageCategories && admin.CanManageInventory && admin.CanAdjustStock && admin.CanManageExpiry && admin.CanReceiveStock, "Authenticated Administrator must have full inventory permissions.");
        TestAssert.True(pharm.CanManageMedicines && pharm.CanManageCategories && pharm.CanManageInventory, "Authenticated Pharmacist must manage medicines, categories, and batch metadata.");
        TestAssert.True(!pharm.CanAdjustStock && !pharm.CanManageExpiry && !pharm.CanReceiveStock, "Pharmacist must be denied stock adjustments, expiry disposal, and purchase stock receiving.");
        TestAssert.True(!invMgr.CanManageMedicines && !invMgr.CanManageCategories && invMgr.CanManageInventory && invMgr.CanAdjustStock && invMgr.CanManageExpiry && invMgr.CanReceiveStock, "Inventory Manager must manage inventory/adjustments/expiry/receiving while denied medicine/category CRUD.");
        TestAssert.True(!cashier.CanManageMedicines && !cashier.CanManageInventory && !cashier.CanAdjustStock, "Cashier must be denied medicine/inventory writes.");
        TestAssert.True(!unauthAdmin.CanManageMedicines && unauthAdmin.CurrentUserId is null, "Unauthenticated session must never pass.");
        return Task.CompletedTask;
    }

    private static async Task TestMedicineServiceValidationAsync()
    {
        InMemoryCategoryRepo catRepo = new();
        InMemoryMedicineRepo medRepo = new();
        IInventoryAuthorizationProvider pharmAuth = new RoleBasedInventoryAuthorizationProvider(true, 1, "Pharmacist");

        MedicineService denyService = new(medRepo, catRepo, new DefaultDenyInventoryAuthorizationProvider());
        MedicineService authService = new(medRepo, catRepo, pharmAuth);

        Medicine valid = new()
        {
            MedicineCode = "MED-100",
            CategoryId = 1,
            GenericName = "Ibuprofen",
            BrandName = "Brufen",
            DosageStrength = "400 mg",
            DosageForm = "Tablet",
            UnitOfMeasure = "Tablet",
            ReorderLevel = 20,
            Barcode = "1234567890"
        };

        await TestAssert.ThrowsAsync<UnauthorizedAccessException>(() => denyService.CreateAsync(valid), "Unauthenticated CreateAsync must fail.");
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => authService.CreateAsync(new Medicine { MedicineCode = "  ", CategoryId = 1 }), "Blank code must fail.");
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => authService.CreateAsync(new Medicine
        {
            MedicineCode = new string('X', 31),
            CategoryId = 1, GenericName = "A", BrandName = "B", DosageStrength = "5mg", DosageForm = "Tab", UnitOfMeasure = "Tab"
        }), "Over-length code must fail.");
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => authService.CreateAsync(new Medicine
        {
            MedicineCode = "MED-BAD", CategoryId = 999, GenericName = "A", BrandName = "B", DosageStrength = "5mg", DosageForm = "Tab", UnitOfMeasure = "Tab"
        }), "Non-existent category must fail.");

        uint id = await authService.CreateAsync(valid);
        TestAssert.True(id > 0, "Valid medicine creation failed.");

        // Duplicate code & duplicate barcode prevented
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => authService.CreateAsync(new Medicine
        {
            MedicineCode = "MED-100", CategoryId = 1, GenericName = "Other", BrandName = "Other", DosageStrength = "10mg", DosageForm = "Tab", UnitOfMeasure = "Tab"
        }), "Duplicate medicine code must be rejected.");

        await TestAssert.ThrowsAsync<InvalidOperationException>(() => authService.CreateAsync(new Medicine
        {
            MedicineCode = "MED-101", CategoryId = 1, GenericName = "Other", BrandName = "Other", DosageStrength = "10mg", DosageForm = "Tab", UnitOfMeasure = "Tab", Barcode = "1234567890"
        }), "Duplicate barcode must be rejected.");
    }

    private static async Task TestCategoryServiceValidationAsync()
    {
        InMemoryCategoryRepo catRepo = new() { AssignedCountForCategory1 = 3 };
        MedicineCategoryService authService = new(catRepo, new RoleBasedInventoryAuthorizationProvider(true, 1, "Pharmacist"));

        await TestAssert.ThrowsAsync<InvalidOperationException>(() => authService.CreateAsync(new MedicineCategory { CategoryName = " " }), "Blank category name must fail.");
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => authService.CreateAsync(new MedicineCategory { CategoryName = "Analgesics" }), "Duplicate category name must fail.");
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => authService.DeleteAsync(1), "Deleting referenced category must be prevented.");
    }

    private static async Task TestBatchServiceFefoAndEditGuardsAsync()
    {
        InMemoryBatchRepo batchRepo = new();
        MedicineBatchService authService = new(batchRepo, new RoleBasedInventoryAuthorizationProvider(true, 1, "Pharmacist"));
        MedicineBatchService denyService = new(batchRepo, new DefaultDenyInventoryAuthorizationProvider());

        IReadOnlyList<FefoBatchAllocation> plan = await authService.PlanFefoAllocationAsync(1, 50);
        TestAssert.Equal(2, plan.Count, "Expected FEFO split across 2 batches.");
        TestAssert.Equal("B-EARLY", plan[0].BatchNumber, "Earliest-expiring batch must be allocated first.");
        TestAssert.Equal(30, plan[0].AllocatedQuantity, "First slice must consume full 30 units.");
        TestAssert.Equal("B-LATER", plan[1].BatchNumber, "Second batch must fulfill remaining 20 units.");
        TestAssert.Equal(20, plan[1].AllocatedQuantity, "Second slice must take 20 units.");

        await TestAssert.ThrowsAsync<InvalidOperationException>(() => authService.PlanFefoAllocationAsync(1, 999), "Over-allocation must fail.");

        // Purchase-linked batch cannot edit manufacture/expiry dates
        BatchEditRequest dateEditOnLinked = new(1, 25.00m, true, DateOnly.FromDateTime(DateTime.Today.AddDays(-50)), DateOnly.FromDateTime(DateTime.Today.AddDays(100)), UpdateDates: true);
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => authService.UpdateBatchAsync(dateEditOnLinked), "Purchase-linked batch dates must be protected.");
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => authService.UpdateBatchAsync(dateEditOnLinked with { SellingPriceLkr = -1m, UpdateDates = false }), "Negative selling price must fail.");
        await TestAssert.ThrowsAsync<UnauthorizedAccessException>(() => denyService.UpdateBatchAsync(dateEditOnLinked with { UpdateDates = false }), "Unauthorized batch edit must fail.");
    }

    private static async Task TestCsvExportAsync()
    {
        string line = CsvExportService.FormatCsvLine(new[] { "Paracetamol, 500mg", "Brand \"Panadol\"", "1250.50" });
        TestAssert.Equal("\"Paracetamol, 500mg\",\"Brand \"\"Panadol\"\"\",1250.50", line, "RFC-4180 escaping mismatch.");

        string tempCsv = Path.Combine(Path.GetTempPath(), $"medicare_unit_empty_{Guid.NewGuid():N}.csv");
        try
        {
            CsvExportService exporter = new();
            await exporter.ExportAsync(tempCsv, new[] { "ColA", "ColB" }, Array.Empty<IReadOnlyList<string?>>());
            byte[] bytes = await File.ReadAllBytesAsync(tempCsv);
            TestAssert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "UTF-8 BOM missing.");
            string[] lines = (await File.ReadAllLinesAsync(tempCsv, Encoding.UTF8)).Where(l => !string.IsNullOrEmpty(l)).ToArray();
            TestAssert.Equal(1, lines.Length, "Empty dataset export should contain exactly the header row.");
        }
        finally
        {
            if (File.Exists(tempCsv))
            {
                File.Delete(tempCsv);
            }
        }
    }

    private static BatchInventoryItem MakeBatch(int daysUntilExpiry, int availableQty, bool isActive, bool medActive)
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        return new BatchInventoryItem(
            1, 1, "MED-1", "Gen", "Brand", "500 mg", "Tablet", medActive,
            1, "Supplier", null, null, "B-001", today.AddDays(-60), today.AddDays(daysUntilExpiry),
            daysUntilExpiry, 5.00m, 8.00m, 100, availableQty, isActive);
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

    // Minimal in-memory fakes for zero-dependency unit testing
    private sealed class InMemoryCategoryRepo : IMedicineCategoryRepository
    {
        public int AssignedCountForCategory1 { get; init; }
        private readonly List<MedicineCategory> _items = new() { new() { CategoryId = 1, CategoryName = "Analgesics", IsActive = true } };

        public Task<IReadOnlyList<MedicineCategory>> GetAllAsync(bool includeInactive = false, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MedicineCategory>>(_items);
        public Task<IReadOnlyList<MedicineCategorySummaryItem>> SearchSummariesAsync(string? s = null, bool? a = true, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MedicineCategorySummaryItem>>(Array.Empty<MedicineCategorySummaryItem>());
        public Task<MedicineCategory?> GetByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult(_items.FirstOrDefault(c => c.CategoryId == id));
        public Task<int> GetAssignedMedicineCountAsync(uint id, CancellationToken ct = default) => Task.FromResult(id == 1 ? AssignedCountForCategory1 : 0);
        public Task<bool> ExistsByNameAsync(string name, uint? excludeId = null, CancellationToken ct = default) => Task.FromResult(_items.Any(c => c.CategoryName.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) && c.CategoryId != excludeId));
        public Task<uint> CreateAsync(MedicineCategory c, CancellationToken ct = default) { c.CategoryId = (uint)(_items.Count + 1); _items.Add(c); return Task.FromResult(c.CategoryId); }
        public Task UpdateAsync(MedicineCategory c, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetActiveStatusAsync(uint id, bool active, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteAsync(uint id, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class InMemoryMedicineRepo : IMedicineRepository
    {
        private readonly List<Medicine> _items = new();
        public Task<IReadOnlyList<MedicineLookupItem>> SearchAsync(string? s = null, uint? c = null, bool? a = true, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MedicineLookupItem>>(Array.Empty<MedicineLookupItem>());
        public Task<Medicine?> GetByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult(_items.FirstOrDefault(m => m.MedicineId == id));
        public Task<MedicineLookupItem?> GetLookupByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(null);
        public Task<MedicineLookupItem?> GetLookupByBarcodeAsync(string b, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(null);
        public Task<MedicineLookupItem?> GetLookupByCodeAsync(string c, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(null);
        public Task<bool> ExistsByCodeAsync(string code, uint? ex = null, CancellationToken ct = default) => Task.FromResult(_items.Any(m => m.MedicineCode.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase) && m.MedicineId != ex));
        public Task<bool> ExistsByBarcodeAsync(string bc, uint? ex = null, CancellationToken ct = default) => Task.FromResult(_items.Any(m => string.Equals(m.Barcode, bc.Trim(), StringComparison.Ordinal) && m.MedicineId != ex));
        public Task<bool> ExistsByIdentityAsync(string g, string b, string s, string f, string u, uint? ex = null, CancellationToken ct = default) => Task.FromResult(false);
        public Task<uint> CreateAsync(Medicine m, CancellationToken ct = default) { m.MedicineId = (uint)(_items.Count + 1); _items.Add(m); return Task.FromResult(m.MedicineId); }
        public Task UpdateAsync(Medicine m, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetActiveStatusAsync(uint id, bool a, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class InMemoryBatchRepo : IMedicineBatchRepository
    {
        private readonly DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
        public Task<IReadOnlyList<BatchInventoryItem>> GetSellableBatchesFefoAsync(uint medicineId, CancellationToken ct = default)
        {
            IReadOnlyList<BatchInventoryItem> list = new[]
            {
                new BatchInventoryItem(1, 1, "M1", "G", "B", "5mg", "Tab", true, 1, "Sup", 10, "PO-1", "B-EARLY", _today.AddDays(-30), _today.AddDays(30), 30, 5m, 8m, 50, 30, true),
                new BatchInventoryItem(2, 1, "M1", "G", "B", "5mg", "Tab", true, 1, "Sup", null, null, "B-LATER", _today.AddDays(-10), _today.AddDays(180), 180, 6m, 9m, 50, 40, true),
                new BatchInventoryItem(3, 1, "M1", "G", "B", "5mg", "Tab", true, 1, "Sup", null, null, "B-EXP", _today.AddDays(-200), _today.AddDays(-5), -5, 4m, 7m, 50, 25, true)
            };
            return Task.FromResult(list);
        }

        public Task<BatchDetailItem?> GetBatchDetailByIdAsync(uint batchId, CancellationToken ct = default)
        {
            BatchInventoryItem linked = new(1, 1, "M1", "G", "B", "5mg", "Tab", true, 1, "Sup", PurchaseItemId: 10, PurchaseNumber: "PO-1", "B-EARLY", _today.AddDays(-30), _today.AddDays(30), 30, 5m, 8m, 50, 30, true);
            return Task.FromResult<BatchDetailItem?>(new BatchDetailItem(linked, DateTime.Today, false, 1, DateTime.Now, DateTime.Now));
        }

        public Task<IReadOnlyList<BatchInventoryItem>> SearchBatchesAsync(string? s = null, uint? m = null, uint? sup = null, BatchStatusFilter f = BatchStatusFilter.All, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<BatchInventoryItem>>(Array.Empty<BatchInventoryItem>());
        public Task<BatchSummaryMetrics> GetSummaryMetricsAsync(CancellationToken ct = default) => Task.FromResult(new BatchSummaryMetrics(0, 0, 0, 0, 0, 0, 0));
        public Task<MedicineBatch?> GetByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<MedicineBatch?>(null);
        public Task<MedicineBatch?> GetByIdForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint id, CancellationToken ct = default) => Task.FromResult<MedicineBatch?>(null);
        public Task<bool> ExistsByMedicineAndBatchNumberAsync(uint m, string b, uint? ex = null, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasSaleReferencesAsync(uint id, CancellationToken ct = default) => Task.FromResult(false);
        public Task<int> GetSellableQuantityAsync(uint id, CancellationToken ct = default) => Task.FromResult(70);
        public Task<IReadOnlyList<MedicineBatch>> GetSellableBatchesFefoForUpdateAsync(MySqlConnection c, MySqlTransaction t, uint id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MedicineBatch>>(Array.Empty<MedicineBatch>());
        public Task<uint> CreateAsync(MySqlConnection c, MySqlTransaction t, MedicineBatch b, CancellationToken ct = default) => Task.FromResult(1u);
        public Task<int> UpdateAvailableQuantityAsync(MySqlConnection c, MySqlTransaction t, uint id, int q, bool r = false, CancellationToken ct = default) => Task.FromResult(1);
        public Task UpdatePermissibleFieldsAsync(uint id, decimal p, bool a, DateOnly? m, DateOnly e, bool u, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetActiveStatusAsync(uint id, bool a, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetActiveStatusAsync(MySqlConnection c, MySqlTransaction t, uint id, bool a, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<SupplierReferenceItem>> GetActiveSupplierReferencesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SupplierReferenceItem>>(Array.Empty<SupplierReferenceItem>());
    }
}
