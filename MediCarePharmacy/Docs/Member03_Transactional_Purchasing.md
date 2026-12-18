# MediCarePharmacy — Member 03: Transactional Purchase Processing & Automatic Stock Receiving (Prompt 04)

**Owner:** Member 03 (Suppliers & Purchase Management)  
**Branch:** `feature/purchases` (shared integration target: `dev1`)  
**Database:** `medicare_pharmacy` (`InnoDB`, `utf8mb4_unicode_ci`)  
**Status:** Prompt 04 Complete — Atomic MySQL purchase persistence, automatic batch intake and `PURCHASE_IN` stock movement recording through Member 02's `InventoryStockService`, confirmation & receipt dialogs, duplicate/concurrency protection, uncertain commit reconciliation, and 100/100 passing unit, WPF layout, and isolated MySQL integration tests.

---

## 1. Transactional Purchasing Overview

Prompt 04 connects the Prompt 03 Purchase Creation Form (`PurchaseEntryViewModel`) to MySQL via `PurchaseRepository` and `PurchaseService`. Recording a supplier purchase atomically persists:
1. One `purchases` header row (`status = 'RECEIVED'`)
2. One `purchase_items` row per line
3. One new `medicine_batches` row per line (`received_quantity = available_quantity = quantity`)
4. One `stock_movements` audit row (`movement_type = 'PURCHASE_IN'`, `reference_type = 'PURCHASE'`, `reference_id = purchase_id`) per line

All four table writes execute inside a **single `MySqlConnection` and single `MySqlTransaction`** (`IsolationLevel.ReadCommitted`). If any validation, locking, uniqueness, or SQL failure occurs at any step, the entire transaction rolls back cleanly.

---

## 2. Purchase Processing Workflow

1. User completes Sections A–E in `PurchaseEntryView` and clicks **Record & Receive Purchase**.
2. `PurchaseEntryViewModel` runs `TryBuildValidatedRequest(...)` to validate all header, line, and discount fields and produce an immutable `PurchaseCreateRequest` snapshot.
3. `IDialogService.Confirm` displays **Confirm Purchase Receiving** summarizing supplier, purchase date, invoice number, item count, total quantity, subtotal, discount, and grand total in `LKR`.
4. Only after the user clicks **Confirm & Receive**, the ViewModel assigns/retains a stable submission `PurchaseNumber`, begins a `PendingOperationTracker.Shared` scope, sets `IsSubmitting = true` (locking form inputs and displaying `LoadingOverlay`: `"Recording purchase and receiving medicine batches..."`), and awaits `IPurchaseService.RecordAndReceivePurchaseAsync`.
5. `PurchaseService` authoritatively revalidates inputs, recalculates LKR totals, enforces `Permission.ManagePurchases` and `Permission.ReceiveStock` with live DB account revalidation, opens one `MySqlTransaction`, locks supplier and medicines (`FOR UPDATE`), checks batch conflicts, inserts header and items, invokes Member 02's `InventoryStockService.ReceivePurchaseBatchAsync` for every line, and commits atomically.
6. Only after commit confirmation, `PurchaseDialogService` opens **Purchase Received Successfully** (`PurchaseReceiptDialog`), resets the form, clears `HasUnsavedChanges`, and refreshes active supplier and medicine lookups.

---

## 3. Repository Implementation

`Repositories/Purchasing/PurchaseRepository.cs` implements `IPurchaseRepository` using parameterized SQL, explicit column names, `await using` disposal, and external connection/transaction ownership:

- `CreatePurchaseHeaderAsync(connection, transaction, purchase, ct)` — Inserts into `purchases`, retrieves `LastInsertedId`, validates `> 0`.
- `CreatePurchaseItemAsync(connection, transaction, item, ct)` — Inserts into `purchase_items`, retrieves `LastInsertedId`, validates `> 0`.
- `ExistsByPurchaseNumberAsync(purchaseNumber, ct)` and transactional `ExistsByPurchaseNumberAsync(connection, transaction, purchaseNumber, ct)` (`FOR UPDATE`).
- `ExistsBySupplierInvoiceNumberAsync(supplierId, supplierInvoiceNumber, ct)`.
- `LockSupplierForUpdateAsync(connection, transaction, supplierId, ct)` / `IsSupplierActiveForUpdateAsync(...)` — `SELECT ... FROM suppliers WHERE supplier_id = @supplierId FOR UPDATE`.
- `LockMedicinesForUpdateAsync(connection, transaction, medicineIds, ct)` / `IsMedicineActiveForUpdateAsync(...)` — `SELECT ... FROM medicines WHERE medicine_id IN (...) ORDER BY medicine_id ASC FOR UPDATE`.
- `ExistsMedicineBatchAsync(connection, transaction, medicineId, batchNumber, ct)` — `SELECT 1 FROM medicine_batches WHERE medicine_id = @medicineId AND batch_number = @batchNumber LIMIT 1 FOR UPDATE`.
- `GetPurchaseDetailsByIdAsync(purchaseId, ct)`, `GetPurchaseDetailsByNumberAsync(purchaseNumber, ct)`, `GetPurchaseItemsByPurchaseIdAsync(purchaseId, ct)`, `SearchPurchasesAsync(criteria, ct)`, `GetPurchasesBySupplierAsync(supplierId, ct)`.

---

## 4. Purchase Service Implementation

`Services/Purchasing/PurchaseService.cs` implements `IPurchaseService` (`RecordAndReceivePurchaseAsync`, `ReconcilePurchaseSubmissionAsync`, `SearchPurchasesAsync`, `GetPurchaseDetailsAsync`, `GetSupplierPurchasesAsync`). No transactional business logic exists in ViewModels or XAML code-behind.

---

## 5. Transaction Ownership

- `PurchaseService` owns the single `MySqlConnection` + `MySqlTransaction` via `IPurchaseTransactionFactory` (`MySqlPurchaseTransactionFactory` wrapping `DatabaseConnection.OpenConnectionAsync`).
- Neither `PurchaseRepository` nor `InventoryStockService.ReceivePurchaseBatchAsync` opens connections or commits/rolls back transactions independently.
- Active transactions are registered with `PendingOperationTracker.Shared.BeginOperation(...)` so logout, inactivity timeout, and sidebar navigation (`MainViewModel.ExecuteNavigate`) do not interrupt in-flight commits.

---

## 6. Purchase Number Generation

`Services/Purchasing/PurchaseNumberGenerator.cs` generates `PO-YYYYMMDD-XXXXXXXXXX` (22 characters, fitting `VARCHAR(40)`), using 5 bytes (40 bits) from `System.Security.Cryptography.RandomNumberGenerator`:
- Avoids `MAX(purchase_id) + 1`, `COUNT(*) + 1`, timestamp-only IDs, and extra sequence tables.
- Stable across retries of the same UI submission attempt.
- Enforced at the database layer by `uq_purchases_number`.

---

## 7. Supplier and Medicine Validation

Inside the active transaction:
- Supplier row is locked (`FOR UPDATE`) and verified to exist and have `is_active = 1`. Authoritative `supplier_name` is captured from MySQL rather than trusting UI text.
- All distinct referenced medicine IDs are locked (`FOR UPDATE`) and verified to exist and have `is_active = 1`.
- Neither suppliers nor medicines are modified or auto-created during purchase receiving.

---

## 8. Database Locking Strategy

- Locks are acquired in a consistent deterministic order inside every purchase transaction:
  1. `purchases` (`purchase_number` check `FOR UPDATE`)
  2. `suppliers` (`supplier_id` `FOR UPDATE`)
  3. `medicines` (`ORDER BY medicine_id ASC FOR UPDATE`)
  4. `medicine_batches` (`(medicine_id, batch_number)` `FOR UPDATE`)
- Deterministic ascending `medicine_id` locking reduces deadlock probability during concurrent multi-item receiving.
- Database transactions are never held open while waiting for modal user confirmation.

---

## 9. Purchase Header Persistence

Inserts into `purchases` using:
- Authoritative `purchase_number`, `supplier_id`, `recorded_by_user_id` (from `RequireAuthenticatedUserIdAsync`), trimmed nullable `supplier_invoice_number`, `purchase_date`, recalculated `subtotal_amount`, `discount_amount`, `total_amount`, `status = 'RECEIVED'`, and trimmed nullable `notes`.
- Retrieves `purchase_id` via `MySqlCommand.LastInsertedId` (never `MAX(purchase_id)`).

---

## 10. Purchase Item Persistence

For each normalized `PurchaseLineRequest`, inserts into `purchase_items` with `purchase_id`, `medicine_id`, `batch_number`, nullable `manufacture_date`, `expiry_date`, `quantity`, normalized `unit_purchase_price`, normalized `unit_selling_price`, and recalculated `line_total`, retrieving `purchase_item_id` via `LastInsertedId`.

---

## 11. InventoryStockService Integration

For every inserted `purchase_items` row, `PurchaseService` builds a `BatchIntakeRequest` and invokes Member 02's `IInventoryStockService.ReceivePurchaseBatchAsync(connection, transaction, batchIntake, cancellationToken)` on the exact same connection and transaction.

Member 03 wires a purchasing-scoped `InventoryStockService` inside `NavigationBootstrapper.cs` backed by `PurchasingSessionAuthorizationAdapter` (`IInventoryAuthorizationProvider`), preserving Member 02's exact `CanManageMedicines` semantics without modifying Member 02's global registrations.

---

## 12. Medicine Batch Creation

Delegated exclusively to Member 02's `InventoryStockService.ReceivePurchaseBatchAsync`:
- Creates one new `medicine_batches` row per purchase item (`received_quantity = available_quantity = quantity`, `is_active = 1`, exact `purchase_item_id` and `supplier_id` foreign keys, identical normalized `purchase_price` and `selling_price`).
- Existing `(medicine_id, batch_number)` collisions are detected cleanly before insert and ultimately protected by `uq_medicine_batches_med_batch` and `uq_medicine_batches_purchase_item`. Existing batches are never topped up or overwritten.

---

## 13. Stock Movement Recording

Delegated exclusively to Member 02's `InventoryStockService.ReceivePurchaseBatchAsync` inside the same transaction:
- Appends exactly one `stock_movements` row per created batch with `movement_type = 'PURCHASE_IN'`, `quantity_before = 0`, `quantity_change = quantity`, `quantity_after = quantity`, `reference_type = 'PURCHASE'`, `reference_id = purchase_id`, and `performed_by_user_id = operatorUserId`.
- Zero duplicate stock movement inserts exist in Member 03.

---

## 14. Authorization Requirements

Enforced in `PurchaseService.RecordAndReceivePurchaseAsync` before opening any database transaction:
1. `await _authorizationService.RequirePermissionAsync(Permission.ManagePurchases, cancellationToken)`
2. `uint operatorUserId = await _authorizationService.RequireAuthenticatedUserIdAsync(Permission.ReceiveStock, cancellationToken)`

Both perform live MySQL user and role active-status revalidation (`DatabaseAccountStatusRevalidator`). Expected access per `RolePermissionMatrix`: `Administrator` (allowed), `Pharmacist` (allowed), `Cashier` (denied), unauthenticated/expired/inactive (denied).

---

## 15. Monetary Calculation Rules

Reuses `PurchaseCalculationService` (`decimal`, `MidpointRounding.AwayFromZero` to 2 decimal places, `DECIMAL(12,2)` max `9,999,999,999.99`, checked arithmetic):
- Unit prices normalized before multiplying by quantity so `purchase_items` and `medicine_batches` store identical values.
- `LineTotal = Quantity × NormalizedUnitPurchasePrice`
- `Subtotal = Sum(LineTotal)`
- `0.00 <= Discount <= Subtotal`
- `GrandTotal = Subtotal - Discount`

---

## 16. Duplicate Submission Protection

- **UI Layer:** Disables **Record & Receive Purchase** and form inputs while `IsSubmitting` or `HasUncertainCommitOutcome` is true; guards against re-entrant execution; retains a stable `_pendingSubmissionPurchaseNumber` across retries of the same draft.
- **Service Layer:** Checks `ExistsByPurchaseNumberAsync` and catches `uq_purchases_number` races; verifies full payload equality (`supplier`, `date`, `invoice`, `totals`, and all lines/batches) before returning the existing committed receipt. Mismatched reuse of an existing purchase number is rejected.
- **Database Layer:** `uq_purchases_number`, `uq_purchase_items_line`, `uq_medicine_batches_med_batch`, `uq_medicine_batches_purchase_item`.

---

## 17. Concurrency Handling

- Deterministic row locking (`suppliers` -> sorted `medicines` -> `medicine_batches`).
- Bounded retry (`MaxTransientRetries = 2`, short backoff) strictly for pre-commit MySQL deadlocks (`1213`) and lock wait timeouts (`1205`), reusing the same `PurchaseNumber`.
- Never retries validation, authorization, unique constraint, or uncertain-commit errors.

---

## 18. Rollback Behavior

- Any pre-commit failure triggers `TrySafeRollbackAsync` using an independent bounded 5-second `CancellationTokenSource` so caller cancellation never aborts rollback cleanup.
- Original domain/database exceptions are preserved and translated via `PurchasingExceptionHelper` without exposing SQL, credentials, or stack traces. If rollback itself fails, both diagnostics are preserved via `AggregateException`.

---

## 19. Uncertain Commit Outcome Reconciliation

If `CommitAsync` throws a connection/timeout error:
1. `PurchaseService` opens a fresh verification query (`GetPurchaseDetailsByNumberAsync(purchaseNumber)`) with a bounded 10-second timeout.
2. **Known Committed:** If found and all fields/items match the request -> returns the confirmed `PurchaseReceiptResult`.
3. **Known Failed:** If verification succeeds and no purchase exists -> throws the translated failure so the user can safely retry.
4. **Unresolved Outcome:** If verification fails (database still unreachable) or finds mismatched data -> throws `PurchaseCommitOutcomeUncertainException(purchaseNumber, ...)`. `PurchaseEntryViewModel` locks **Record & Receive Purchase**, preserves the form and `PurchaseNumber`, and enables **Verify Purchase Status** (`VerifyPendingPurchaseCommand` -> `ReconcilePurchaseSubmissionAsync`).

---

## 20. Purchase Receipt Implementation

- `PurchaseReceiptResult` carries authoritative committed data (`PurchaseId`, `PurchaseNumber`, `Status`, `LineCount`, `TotalUnitsReceived`, `SubtotalAmountLkr`, `DiscountAmountLkr`, `TotalAmountLkr`, `CreatedBatchIds`, `SupplierId`, `SupplierName`, `PurchaseDate`, `SupplierInvoiceNumber`, `RecordedByDisplayName`).
- `PurchaseReceiptDialog` (`PurchaseReceiptViewModel`) displays strictly after a confirmed commit with **Close** and **Create Another Purchase** actions (View Purchase Details deferred to Prompt 05; no PDF export).

---

## 21. Testing Instructions

```powershell
dotnet build .\MediCarePharmacy.slnx --configuration Debug
dotnet build .\MediCarePharmacy.slnx --configuration Release
dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj -- --integration
```

The `--integration` flag provisions a dedicated `medicare_pharmacy_test` schema from `01_create_schema.sql` + `02_seed_data.sql`, runs all MySQL integration tests, and drops `medicare_pharmacy_test` in `finally` without touching `medicare_pharmacy`.

---

## 22. Actual Build & Test Results

Executed on branch `feature/purchases`:

- `dotnet build .\MediCarePharmacy.slnx --configuration Debug`: **Succeeded (0 Warnings, 0 Errors)**
- `dotnet build .\MediCarePharmacy.slnx --configuration Release`: **Succeeded (0 Warnings, 0 Errors)**
- `dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj -- --integration`: **100 passed, 0 failed, 100 total executed**
  - Member 01 (Auth & Admin): **43 / 43 PASS**
  - Member 02 (Unit + WPF Layout Smoke `UI-01`..`UI-04` including `PurchaseReceiptDialog` + Isolated MySQL `INT-01`..`INT-08`): **20 / 20 PASS**
  - Member 03: **37 / 37 PASS**
    - Foundation (`PURCH-01`..`PURCH-05`): 5/5 PASS
    - Supplier Unit (`SUP-01`..`SUP-08`): 8/8 PASS
    - Purchase Entry Unit (`PUR-01`..`PUR-07`): 7/7 PASS
    - Transactional Processing Unit (`PPROC-01`..`PPROC-05`): 5/5 PASS
    - Supplier Isolated MySQL (`SUP-INT-01`..`SUP-INT-03`): 3/3 PASS
    - Purchase Isolated MySQL (`PUR-INT-01`..`PUR-INT-09` covering Tests A–I & Section 40 multi-item example): 9/9 PASS

---

## 23. Known Limitations

1. **No Durable Idempotency Key Across App Restarts:** Submission `PurchaseNumber` is held in memory during the current session; restarting the app after an unresolved commit requires checking Purchase History (Prompt 05) before re-entering.
2. **Immediate `RECEIVED` Workflow Only:** `PENDING` purchase persistence, purchase cancellation, and supplier returns remain out of scope per current schema/business rules.
3. **New Batches Only:** Existing `(medicine_id, batch_number)` rows cannot be topped up; duplicate batches are rejected cleanly.
4. **Supplier Invoice Uniqueness Not Enforced in SQL:** `purchases.supplier_invoice_number` remains optional and non-unique per `01_create_schema.sql` pending team policy confirmation.
5. **Cross-Module Inventory Screen Refresh:** Newly received batches appear immediately in subsequent inventory queries and when reopening/refreshing Inventory screens; live push into an already-mounted background Inventory tab is not implemented (no global event bus added).

---

## 24. Future Purchase History Integration (Prompt 05)

`PurchaseRepository` and `PurchaseService` already implement the read-only contracts required by Prompt 05:
- `IPurchaseService.SearchPurchasesAsync(PurchaseSearchCriteria)`
- `IPurchaseService.GetPurchaseDetailsAsync(purchaseId)`
- `IPurchaseService.GetSupplierPurchasesAsync(supplierId)`

Prompt 05 will replace the reserved Purchase History section in `PurchasesView` with searchable/filterable purchase history tables, a `PurchaseDetailsDialog`, and a **View Purchase Details** button on `PurchaseReceiptDialog`.
