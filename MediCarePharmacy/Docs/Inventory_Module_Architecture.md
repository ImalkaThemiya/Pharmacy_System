# MediCarePharmacy — Member 02: Medicine & Inventory Management Architecture

**Owner:** Member 02  
**Branch:** `feature/inventory`  
**Database Tables Owned:** `medicine_categories`, `medicines`, `medicine_batches`, `stock_movements`  
**Read-Only External Table References:** `suppliers` (display/dropdown reference only; owned by Member 03), `users` (`performed_by_user_id` username join for audit history; owned by Member 01)

---

## 1. Module Architecture & Folder Map

All Member 02 code is strictly isolated inside Member 02's module directories and reuses the existing shared infrastructure (`Data/DatabaseConnection`, `Helpers/ObservableObject`, `Helpers/RelayCommand`, `Helpers/AsyncRelayCommand`, `ViewModels/BaseViewModel`, `Services/Common/IDialogService`, `Resources/`, `Views/Components/`).

| Layer | Folder | Files | Responsibility |
| :--- | :--- | :--- | :--- |
| **Domain Models & DTOs** | `Models/Inventory/` | `MedicineCategory.cs`, `Medicine.cs`, `MedicineBatch.cs`, `StockMovement.cs`, `StockMovementTypes.cs`, `InventoryDtos.cs` | 1:1 entity mapping to Phase 02 tables, MySQL `ENUM` mappers, and shared cross-module / report DTOs (`LKR` decimal pricing). |
| **Data Access (Repositories)** | `Repositories/Inventory/` | `IMedicineCategoryRepository.cs`, `IMedicineRepository.cs`, `IMedicineBatchRepository.cs`, `IStockMovementRepository.cs`, `IInventoryReportRepository.cs` | Parameterized `MySqlConnector` queries, FEFO `SELECT ... FOR UPDATE` locks, atomic transaction overloads, and read-only report queries aligned with `Database/03_test_queries.sql`. |
| **Shared Contracts** | `Services/Inventory/Contracts/` | `IMedicineLookupService.cs`, `IInventoryStockService.cs` | Stable cross-module API consumed by Member 03 (Purchases) and Member 04 (Sales/POS). |
| **Module Services** | `Services/Inventory/` | `IMedicineCategoryService.cs`, `IMedicineService.cs`, `IInventoryReportService.cs` | Business validation, uniqueness checks, soft deactivation, alert thresholds, and reporting orchestration. |
| **ViewModels** | `ViewModels/Inventory/` | `MedicinesViewModel.cs` (`MedicineCatalogViewModel`, `CategoryManagementViewModel`)<br>`InventoryViewModel.cs` (`BatchStockViewModel`, `ExpiryAlertsViewModel`, `LowStockAlertsViewModel`, `StockMovementsViewModel`, `InventoryReportsViewModel`) | MVVM state, search/filter bindings, async commands, and sub-section switching within the existing `Medicines` and `Inventory` navigation routes. |
| **Views** | `Views/Inventory/` & `Views/Inventory/SubViews/` | `MedicinesView.xaml`, `InventoryView.xaml`, and 7 focused `SubViews/*.xaml` | Consistent flat business UI reusing centralized `Resources/` styles and `Views/Components/` controls. |

---

## 2. Cross-Module Dependencies & Ownership Boundaries

To avoid duplicate models, duplicate SQL, or conflicting stock mutations across the four-member team:

| Collaborating Module | Direction | Dependency / Interaction | How Duplication Is Avoided |
| :--- | :--- | :--- | :--- |
| **Member 03 — Purchasing** (`Suppliers`, `Purchases`) | **Purchases → Inventory** | 1. Looks up active medicines when creating purchase lines.<br>2. Creates `medicine_batches` + `PURCHASE_IN` `stock_movements` when receiving a purchase. | Member 03 consumes `IMedicineLookupService` and `IInventoryStockService.ReceivePurchaseBatchAsync(...)` instead of writing its own `medicine_batches` / `stock_movements` SQL. |
| **Member 03 — Purchasing** (`Suppliers`) | **Inventory → Suppliers (Read-Only)** | Displays supplier name on batches and expiry alerts, and lists active suppliers if recording opening/manual batch intake. | Member 02 uses minimal read-only `SupplierReferenceItem` (`SupplierId`, `SupplierCode`, `SupplierName`) rather than creating a duplicate `Supplier` entity or supplier CRUD repository. Once Member 03 merges a shared supplier lookup service, Member 02 can delegate directly to it. |
| **Member 04 — Sales / POS** (`Sales`, `Payments`) | **Sales → Inventory** | 1. Searches active medicines by name/code/barcode with live sellable stock.<br>2. Previews FEFO batch allocation and prices for cart items.<br>3. Atomically locks & deducts FEFO stock and records `SALE_OUT` movements.<br>4. Restores stock (`RETURN_IN`) when voiding a completed sale. | Member 04 consumes `IMedicineLookupService` and `IInventoryStockService` (`GetSellableStockAsync`, `PlanFefoAllocationAsync`, `DeductStockFefoAsync`, `RestoreStockForVoidedSaleAsync`) instead of re-implementing FEFO or touching `medicine_batches` directly. |
| **Member 01 — Auth / Admin** (`Users`, `Roles`) | **Inventory → Auth (Context)** | Records `performed_by_user_id` on manual stock adjustments and expiry write-offs; restricts edit/write-off actions to `Administrator` and `Pharmacist`. | Member 02 accepts nullable/explicit `performedByUserId` in service methods so development works cleanly now and plugs directly into Member 01's `ICurrentUserService` once Phase 04 Auth is merged. |
| **Shared Shell — Dashboard & Reports** | **Dashboard / Reports → Inventory** | Populates Dashboard KPI cards (Total Medicines, Low-Stock Items, Expiring Medicines, Inventory Alerts) and Inventory tab in `ReportsView`. | Shared views consume `IInventoryReportService` rather than querying `medicine_batches` directly. |

---

## 3. Shared Cross-Module Contracts Specification

### 3.1 Medicine Lookup (`IMedicineLookupService`)
Used by **Member 03 (Purchases)** and **Member 04 (Sales/POS)** to look up active medicines without duplicating catalog queries.

- `SearchActiveMedicinesAsync(string? searchTerm, uint? categoryId, CancellationToken)` → `IReadOnlyList<MedicineLookupItem>`
- `GetByIdAsync(uint medicineId, CancellationToken)` → `MedicineLookupItem?`
- `GetByBarcodeAsync(string barcode, CancellationToken)` → `MedicineLookupItem?`
- `GetByCodeAsync(string medicineCode, CancellationToken)` → `MedicineLookupItem?`

Every `MedicineLookupItem` includes `SellableQuantity` computed strictly from active, unexpired batches (`medicine_batches.is_active = 1 AND expiry_date > CURDATE()`), plus `RequiresPrescription` so POS can display the **Rx Required** indicator.

### 3.2 Sellable Stock & FEFO Selection (`IInventoryStockService`)
Single source of truth: **`medicine_batches.available_quantity`**. Expired batches (`expiry_date <= CURDATE()`) are **never** eligible for sale.

- `GetSellableStockAsync(uint medicineId, CancellationToken)` → `int`
- `GetSellableBatchesFefoAsync(uint medicineId, CancellationToken)` → `IReadOnlyList<BatchInventoryItem>` ordered by `expiry_date ASC, batch_id ASC`
- `PlanFefoAllocationAsync(uint medicineId, int requestedQuantity, CancellationToken)` → `IReadOnlyList<FefoBatchAllocation>` (non-mutating preview for POS cart validation before checkout)

### 3.3 Atomic Transaction Hooks (Stock Movement Recording)
Every change to `medicine_batches.available_quantity` MUST execute inside the **same `MySqlTransaction`** as its `stock_movements` audit insert:

1. **Purchase Stock Receiving (Member 03):**
   ```csharp
   // Inside Member 03's MySqlTransaction after inserting purchases + purchase_items:
   uint batchId = await _inventoryStockService.ReceivePurchaseBatchAsync(
       connection, transaction, batchIntakeRequest, cancellationToken);
   ```
   - Validates `ExpiryDate > today`, `ManufactureDate < ExpiryDate`, `Quantity > 0`, non-negative LKR prices, and unique `(medicine_id, batch_number)`.
   - Inserts `medicine_batches` (`received_quantity = available_quantity = request.Quantity`) and appends `stock_movements` (`PURCHASE_IN`, `quantity_before = 0`, `quantity_after = request.Quantity`, `reference_type = 'PURCHASE'`, `reference_id = request.PurchaseId`).

2. **FEFO Sale Deduction (Member 04):**
   ```csharp
   // Inside Member 04's MySqlTransaction after inserting sales header:
   IReadOnlyList<FefoBatchAllocation> allocations = await _inventoryStockService.DeductStockFefoAsync(
       connection, transaction, medicineId, requestedQty, saleId, cashierUserId, cancellationToken);
   ```
   - Locks eligible batches with `SELECT ... FROM medicine_batches WHERE medicine_id = @id AND is_active = 1 AND available_quantity > 0 AND expiry_date > CURDATE() ORDER BY expiry_date ASC, batch_id ASC FOR UPDATE`.
   - Verifies total locked stock `>= requestedQty` (otherwise throws `InvalidOperationException` so Member 04 rolls back the transaction).
   - Splits deduction across earliest-expiring batches, executes guarded `UPDATE medicine_batches SET available_quantity = available_quantity - @qty WHERE batch_id = @batchId AND available_quantity >= @qty AND expiry_date > CURDATE()`, and appends `SALE_OUT` rows to `stock_movements`.
   - Returns `FefoBatchAllocation` items carrying `BatchId`, `AllocatedQuantity`, `UnitPurchasePrice`, and `UnitSellingPrice` so Member 04 inserts accurate historical price snapshots into `sale_items`.

3. **Voided Sale Restoration (Member 04):**
   ```csharp
   // Inside Member 04's MySqlTransaction when Administrator voids a COMPLETED sale:
   await _inventoryStockService.RestoreStockForVoidedSaleAsync(
       connection, transaction, batchId, quantity, saleId, adminUserId, reason, cancellationToken);
   ```
   - Locks the batch (`FOR UPDATE`), adds `quantity` back to `medicine_batches.available_quantity`, and appends `RETURN_IN` (`reference_type = 'SALE'`, `reference_id = saleId`).

4. **Manual Stock Adjustment & Expiry Write-Off (Member 02):**
   - `AdjustStockAsync(StockAdjustmentRequest, CancellationToken)` — opens its own `MySqlTransaction`, locks batch `FOR UPDATE`, validates non-negative resulting stock and mandatory `Reason`, updates `available_quantity`, and inserts `ADJUSTMENT_IN` or `ADJUSTMENT_OUT`.
   - `WriteOffExpiredBatchAsync(uint batchId, uint? performedByUserId, string reason, bool deactivateBatch, CancellationToken)` — verifies batch is expired (`expiry_date <= CURDATE()`) and has `available_quantity > 0`, zeros `available_quantity`, optionally sets `is_active = 0`, and inserts `EXPIRED_WRITE_OFF`.

---

## 4. Phased Implementation Plan (`feature/inventory`)

1. **Stage A — Concrete MySQL Repositories (`Repositories/Inventory/`)**
   - Implement `MedicineCategoryRepository`, `MedicineRepository`, `MedicineBatchRepository`, `StockMovementRepository`, and `InventoryReportRepository` using `DatabaseConnection` and parameterized `MySqlCommand` queries.
   - Verify all queries against the `medicare_pharmacy` schema and `02_seed_data.sql` dataset.
2. **Stage B — Business Services & Shared Contracts (`Services/Inventory/`)**
   - Implement `MedicineCategoryService`, `MedicineService`, `MedicineLookupService`, `InventoryStockService` (atomic transactions + FEFO `FOR UPDATE`), and `InventoryReportService`.
   - Add domain validation and friendly `MySqlException` error translation (duplicate key `1062`, check constraint `3819`, FK constraint `1451`/`1452`).
3. **Stage C — Medicines & Categories UI (`Views/Inventory/` & `ViewModels/Inventory/`)**
   - Build `CategoryManagementView` (list, search, add/edit form, soft deactivate with `IDialogService.Confirm`).
   - Build `MedicineCatalogView` (search by name/code/barcode, category filter, active/inactive filter, add/edit form, Rx badge, reorder level validation, soft deactivate).
4. **Stage D — Batch Stock, Alerts & Stock Movements UI**
   - Build `BatchStockView` (FEFO-sorted batch grid, batch detail inspection, selling price update, manual stock adjustment modal/panel with mandatory reason).
   - Build `ExpiryAlertsView` (30/60/90-day selector, `StatusBadge` indicators for Expired vs. Near-Expiry, stock cost at risk in LKR, atomic `EXPIRED_WRITE_OFF` action).
   - Build `LowStockAlertsView` (shortage table with warning/error badges).
   - Build `StockMovementsView` (filterable audit trail by movement type, medicine, batch, and date range).
5. **Stage E — Inventory Reports, Navigation Wiring & Verification**
   - Build `InventoryReportsView` (inventory summary, LKR category valuation totals, and batch-to-ledger reconciliation status showing zero variance).
   - Wire concrete services into Member 02's two lines inside `Services/Navigation/NavigationBootstrapper.cs`.
   - Run full build and end-to-end verification against local MySQL (`medicare_pharmacy`) covering CRUD, FEFO priority, negative-stock rejection, expired-batch exclusion, and ledger reconciliation.
