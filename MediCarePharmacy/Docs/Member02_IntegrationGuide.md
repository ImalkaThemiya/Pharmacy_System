# MediCarePharmacy — Member 02 Integration Guide (For Members 01, 03 & 04)

This guide explains how **Member 03 (Purchases)**, **Member 04 (Sales/POS)**, **Member 01 (Authentication & RBAC)**, and the **Shared Dashboard / Reports** shell integrate with Member 02's Medicine & Inventory Management contracts without duplicating SQL, models, or stock logic.

---

## 1. Golden Integration Rules

1. **Single Source of Truth:** `medicine_batches.available_quantity` is the sole authoritative stock count. Never store duplicated stock totals on `medicines` or invent a second stock table.
2. **Never Mutate `medicine_batches` or `stock_movements` Directly:** Always call `IInventoryStockService` inside your active `MySqlTransaction` so `available_quantity` and `stock_movements` never drift out of sync.
3. **Never Re-Implement FEFO or Sellability SQL:** Sellable batches strictly require `m.is_active = 1 AND b.is_active = 1 AND b.available_quantity > 0 AND b.expiry_date > CURDATE()`, ordered `expiry_date ASC, batch_id ASC`. Always use `IMedicineLookupService`, `IMedicineBatchService`, or `IInventoryStockService`.
4. **Preserve Historical Pricing (`LKR` `decimal`):** Always copy `UnitPurchasePrice` and `UnitSellingPrice` from `FefoBatchAllocation` into `sale_items` so future batch price updates never alter historical invoices or gross profit.

---

## 2. Shared Contract Reference

| Contract Interface | Namespace | Concrete Implementation | Primary Consumers |
| :--- | :--- | :--- | :--- |
| `IMedicineLookupService` | `MediCarePharmacy.Services.Inventory.Contracts` | `MedicineService` | Member 03 (Purchases), Member 04 (Sales/POS) |
| `IInventoryStockService` | `MediCarePharmacy.Services.Inventory.Contracts` | `InventoryStockService` | Member 03 (Purchases), Member 04 (Sales/POS), Member 02 |
| `IMedicineBatchService` | `MediCarePharmacy.Services.Inventory` | `MedicineBatchService` | Member 04 (FEFO lookup/planning), Member 02 |
| `IInventoryAuthorizationProvider` | `MediCarePharmacy.Services.Inventory.Contracts` | `RoleBasedInventoryAuthorizationProvider` (or Member 01 adapter) | Member 01 (Auth/Session) → Member 02 |
| `IInventoryAlertSummaryService` | `MediCarePharmacy.Services.Inventory.Contracts` | `InventoryReportService` | Shared Dashboard |

---

## 3. Member 03 Integration — Purchases & Stock Receiving

### 3.1 Looking Up Active Medicines for Purchase Entry
Use `IMedicineLookupService` to populate medicine dropdowns or barcode scan lookups:

```csharp
// Search active medicines by code, generic name, brand name, or barcode
IReadOnlyList<MedicineLookupItem> results = await _medicineLookupService
    .SearchActiveMedicinesAsync(searchTerm: query, categoryId: selectedCategoryId, cancellationToken: ct);

// Exact barcode lookup
MedicineLookupItem? medicine = await _medicineLookupService.GetByBarcodeAsync(scannedBarcode, ct);
```

### 3.2 Atomic Purchase Receiving (`ReceivePurchaseBatchAsync`)
Inside your purchase-receiving `MySqlTransaction` — **after** inserting `purchases` and `purchase_items` — invoke `IInventoryStockService.ReceivePurchaseBatchAsync` on the **same** `MySqlConnection` and `MySqlTransaction`:

```csharp
await using MySqlConnection connection = await _databaseConnection.OpenConnectionAsync(ct);
await using MySqlTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

try
{
    // 1. Member 03 inserts purchases header -> purchaseId
    // 2. For each purchase line, Member 03 inserts purchase_items -> purchaseItemId
    // 3. Delegate batch creation + PURCHASE_IN stock_movements logging to Member 02:
    BatchIntakeRequest intake = new(
        MedicineId: line.MedicineId,
        SupplierId: purchase.SupplierId,
        PurchaseItemId: purchaseItemId,
        PurchaseId: purchaseId,
        BatchNumber: line.BatchNumber,
        ManufactureDate: line.ManufactureDate,
        ExpiryDate: line.ExpiryDate,          // Validated > today and > ManufactureDate
        PurchasePrice: line.UnitPurchasePrice, // LKR decimal(12,2)
        SellingPrice: line.UnitSellingPrice,   // LKR decimal(12,2)
        Quantity: line.Quantity,
        PerformedByUserId: currentUserId,
        Reason: $"Supplier purchase {purchase.PurchaseNumber}");

    uint createdBatchId = await _inventoryStockService
        .ReceivePurchaseBatchAsync(connection, transaction, intake, ct);

    await transaction.CommitAsync(ct);
}
catch
{
    await transaction.RollbackAsync(CancellationToken.None);
    throw;
}
```

**What `ReceivePurchaseBatchAsync` guarantees:**
- Rejects already-expired batches (`ExpiryDate <= today`), invalid manufacture/expiry date pairs, non-positive quantities, negative LKR prices, and duplicate `(medicine_id, batch_number)`.
- Inserts `medicine_batches` (`received_quantity = available_quantity = request.Quantity`, `purchase_item_id` linked) and appends `PURCHASE_IN` (`quantity_before = 0`, `quantity_after = request.Quantity`) inside your transaction.
- If any later purchase line fails, your `RollbackAsync()` atomically rolls back all batches and movements.

### 3.3 Supplier Lookup Note
Member 02 currently reads active suppliers via `SupplierReferenceItem` (`SupplierId`, `SupplierCode`, `SupplierName`) for batch filter dropdowns without duplicating Member 03's `Supplier` entity. Once Member 03 exposes an `ISupplierLookupService`, Member 02 can delegate directly to it.

---

## 4. Member 04 Integration — Sales / POS, FEFO Dispensing & Voids

### 4.1 Searching Sellable Medicines & Checking Prescription Flag (`Rx`)
```csharp
MedicineLookupItem? med = await _medicineLookupService.GetByBarcodeAsync(barcode, ct)
    ?? await _medicineLookupService.GetByCodeAsync(code, ct);

if (med is not null)
{
    // med.SellableQuantity strictly excludes expired and inactive batches
    // med.RequiresPrescription flags Rx warning in the POS cart UI
}
```

### 4.2 Previewing FEFO Batches & Cart Pricing Before Checkout
Use `PlanFefoAllocationAsync` (non-mutating) to validate cart quantities and preview batch prices before the cashier collects payment:

```csharp
// Throws InvalidOperationException if unexpired sellable stock < requestedQuantity
IReadOnlyList<FefoBatchAllocation> previewSlices = await _inventoryStockService
    .PlanFefoAllocationAsync(medicineId, requestedQuantity, ct);

// Each slice carries BatchId, BatchNumber, ExpiryDate, AllocatedQuantity,
// UnitPurchasePrice (LKR), and UnitSellingPrice (LKR) in strict FEFO order.
```

### 4.3 Atomic POS Checkout (`DeductStockFefoAsync`)
Inside your POS checkout `MySqlTransaction` — **after** inserting the `sales` header — call `DeductStockFefoAsync` for each medicine in the cart on the **same** `MySqlConnection` and `MySqlTransaction`:

```csharp
await using MySqlConnection connection = await _databaseConnection.OpenConnectionAsync(ct);
await using MySqlTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

try
{
    // 1. Member 04 inserts sales header -> saleId
    // 2. For each cart medicine, delegate FEFO lock + deduction + SALE_OUT logging to Member 02:
    IReadOnlyList<FefoBatchAllocation> allocations = await _inventoryStockService
        .DeductStockFefoAsync(connection, transaction, cartItem.MedicineId, cartItem.Quantity, saleId, cashierUserId, ct);

    // 3. Member 04 inserts one sale_items row per FEFO batch slice using historical price snapshots:
    foreach (FefoBatchAllocation slice in allocations)
    {
        // Insert into sale_items:
        //   sale_id             = saleId
        //   batch_id            = slice.BatchId
        //   quantity            = slice.AllocatedQuantity
        //   unit_purchase_price = slice.UnitPurchasePrice  (historical cost snapshot!)
        //   unit_selling_price  = slice.UnitSellingPrice   (historical selling price!)
        //   discount_amount     = allocatedLineDiscount
        //   line_total          = (slice.AllocatedQuantity * slice.UnitSellingPrice) - allocatedLineDiscount
    }

    // 4. Member 04 inserts payments row(s)
    await transaction.CommitAsync(ct);
}
catch
{
    await transaction.RollbackAsync(CancellationToken.None);
    throw;
}
```

**What `DeductStockFefoAsync` guarantees:**
- Acquires InnoDB `SELECT ... FOR UPDATE` locks on eligible FEFO batches (`expiry_date > CURDATE()`, `is_active = 1`, `available_quantity > 0`), preventing concurrent overselling.
- Splits quantities automatically across earliest-expiring batches.
- Updates `medicine_batches.available_quantity` with an expiry/non-negative guard and logs `SALE_OUT` (`reference_type = 'SALE'`, `reference_id = saleId`).

### 4.4 Atomic Sale Void / Return (`RestoreStockForVoidedSaleAsync`)
When an Administrator voids a `COMPLETED` sale inside a `MySqlTransaction`, call `RestoreStockForVoidedSaleAsync` for each `sale_items` row:

```csharp
await _inventoryStockService.RestoreStockForVoidedSaleAsync(
    connection,
    transaction,
    batchId: saleItem.BatchId,
    quantity: saleItem.Quantity,
    saleId: sale.SaleId,
    performedByUserId: adminUserId,
    reason: $"Voided invoice {sale.InvoiceNumber}: {voidReason}",
    cancellationToken: ct);
```

---

## 5. Member 01 Integration — Authentication & RBAC Wiring

Member 02 enforces fail-closed authorization through `IInventoryAuthorizationProvider`. Once Member 01 completes login and session tracking:

1. Implement `IInventoryAuthorizationProvider` (or instantiate `RoleBasedInventoryAuthorizationProvider` from the active logged-in user session):
   ```csharp
   public sealed class SessionInventoryAuthorizationProvider : IInventoryAuthorizationProvider
   {
       private readonly IUserSession _session; // Member 01's session service
       public SessionInventoryAuthorizationProvider(IUserSession session) => _session = session;

       public bool IsAuthenticated => _session.IsAuthenticated;
       public uint? CurrentUserId => _session.CurrentUser?.UserId;
       public string? CurrentRoleName => _session.CurrentUser?.RoleName;
       public bool CanManageMedicines =>
           IsAuthenticated &&
           (string.Equals(CurrentRoleName, "Administrator", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(CurrentRoleName, "Pharmacist", StringComparison.OrdinalIgnoreCase));
       public string AccessDeniedMessage => !IsAuthenticated
           ? "Sign in to perform this action."
           : "Only Administrator and Pharmacist roles can modify medicines, categories, batches, or stock.";
   }
   ```
2. Pass that single `IInventoryAuthorizationProvider` instance when constructing `MedicinesViewModel` and `InventoryViewModel` inside `Services/Navigation/NavigationBootstrapper.cs`.
3. **Result:** Logged-in `Administrator` and `Pharmacist` sessions automatically unlock Add/Edit/Deactivate, Batch Edit, Stock Adjustments, and Expired Disposal with exact `performed_by_user_id` attribution; `Cashier` sessions remain read-only on inventory administration screens.

---

## 6. Shared Dashboard & Reports Integration

- **Dashboard KPIs & Alert Feeds:** Inject `IInventoryAlertSummaryService` (implemented by `InventoryReportService`) into `DashboardViewModel` to populate:
  - `TotalActiveMedicines`, `LowStockMedicinesCount`, `OutOfStockMedicinesCount`, `ExpiringSoonBatchesCount`, `ExpiredBatchesWithStockCount` via `GetDashboardAlertSummaryAsync(30)`.
  - Alert lists via `GetPriorityExpiryAlertsAsync(30, 10)` and `GetPriorityStockLevelAlertsAsync(10)`.
- **Reports Module (`Views/Reports/ReportsView.xaml`):** Member 02's 6 Inventory Reports are already mounted under **Inventory Reports (Member 2)**. Member 03 and Member 04 simply replace their respective `ModulePlaceholderView` blocks under **Purchase Reports (Member 3)** and **Sales & Financial Reports (Member 4)** without modifying Member 02's tab.
