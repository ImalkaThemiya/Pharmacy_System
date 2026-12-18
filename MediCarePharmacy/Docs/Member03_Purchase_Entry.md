# MediCarePharmacy — Member 03: Purchase Management UI & Purchase Entry (Prompt 03)

**Owner:** Member 03 (Suppliers & Purchase Management)  
**Branch:** `feature/purchases` (shared integration target: `dev1`)  
**Status:** Prompt 03 Complete — Purchase Management landing view, multi-item Purchase Creation Form, LKR calculation engine, field/draft validation, lookup integrations, authorization, and unsaved-change protection.

> **Update (Prompts 04–08 Completed):** Transactional purchase persistence (`purchases`, `purchase_items`), automatic batch creation (`medicine_batches`), `PURCHASE_IN` stock movements (`stock_movements`), confirmation/receipt dialogs, commit-outcome reconciliation, Purchase History & Details (`Prompt 05`), Purchase Reports (`Prompt 06`), and Dashboard integration (`Prompt 07`) are all implemented. See `Docs/Member03_Final_Implementation_Guide.md` for the consolidated final guide.

---

## 1. Purchase Management Overview

The Purchase Management workspace replaces the placeholder `PurchasesView` behind `NavigationKey.Purchases` while keeping the global application shell and sidebar unchanged. It provides:

- A clean landing overview (`Purchase Management`) with a **+ New Purchase** entry action and a clearly labeled **Purchase History** section reserved for **Prompt 05** (zero fabricated records or fake summary statistics).
- An embedded **New Purchase** creation workspace (`PurchaseEntryView`) supporting active supplier selection, active medicine search, multi-batch line management, exact `LKR` calculations, inline validation, and unsaved-change confirmation.

---

## 2. Implemented UI Features

- **Main View (`Views/Purchasing/PurchasesView.xaml`):**
  - Header bar switching between `Purchase Management` and `Create New Supplier Purchase` (`+ New Purchase` / `← Back to Purchase Management`).
  - Explicit authorization-denied panel when the current session lacks `Permission.ManagePurchases`.
  - Reserved Prompt 05 Purchase History `EmptyStateView` explaining availability without showing misleading zeroed metrics or fake rows.
- **Purchase Creation Form (`Views/Purchasing/SubViews/PurchaseEntryView.xaml`):**
  - Five structured `SurfacePanelStyle` sections inside a vertical `ScrollViewer` designed for minimum `1024 × 680` (`~740px` content width) and `1440 × 900` layouts.
  - Shared design system styling (`PrimaryTealBrush`, `DarkNavyBrush`, `StandardTextBoxStyle`, `SearchTextBoxStyle`, `StandardComboBoxStyle`, `StandardDatePickerStyle`, `StandardDataGridStyle`, `StatusBadge`, `EmptyStateView`, `LoadingOverlay`).
  - Responsive horizontal scrolling on the Purchase Items `DataGrid`, inline field errors, non-blocking margin warnings, lookup error banners with **Retry** buttons, and a disabled **Record & Receive Purchase** button with an explanatory tooltip and info banner.

---

## 3. Purchase Form Structure

| Section | Title | Key Fields & Controls |
| :--- | :--- | :--- |
| **A** | Purchase Information | Active supplier search filter + ComboBox (`ISupplierLookupService`), Purchase Number (`Assigned when saved.`), Purchase Date (`DatePicker`, default today), optional Supplier Invoice Number (max 60), Refresh Lookups button |
| **B** | Add Purchase Item | Active medicine search box (`Enter` or Search button) + ComboBox (`IMedicineLookupService`), Batch Number (max 60), optional Manufacture Date, required Expiry Date, Quantity (positive int), Unit Purchase Price (LKR), Unit Selling Price (LKR), live Estimated Line Total, non-blocking low-margin warning, `+ Add Item` / `Update Item` / `Clear` |
| **C** | Purchase Items | `DataGrid` displaying Medicine Code, Medicine Name, Batch No., Mfg Date, Expiry Date, Qty, Unit Purchase (LKR), Unit Selling (LKR), Line Total (LKR), plus per-row `Edit` and `Remove` actions and an `EmptyStateView` when empty |
| **D** | Purchase Notes | Optional multiline `TextBox` with live character counter (`X / 500`) and validation error display (no silent truncation) |
| **E** | Purchase Summary | Total Line Items, Total Purchased Quantity, Subtotal (`LKR`), editable Purchase Discount (`LKR`) with inline validation, Grand Total (`LKR`), Prompt 04 availability notice, `Cancel`, and disabled `Record & Receive Purchase` |

Unsupported schema fields (tax, shipping charges, additional charges, supplier payments, credit balances, outstanding amounts) are intentionally excluded.

---

## 4. Supplier Lookup Integration

- Consumes `ISupplierLookupService` (`SupplierLookupService`) implemented in Prompt 02.
- Calls `GetActiveSuppliersAsync` / `SearchActiveSuppliersAsync` to load real active `SupplierLookupItem` records (`SupplierCode · SupplierName`) from MySQL without duplicating SQL inside ViewModels.
- Inactive suppliers are excluded from selection.
- Displays a clear warning banner when no active suppliers exist, instructing the user to create or reactivate a supplier before recording a purchase.
- Preserves draft form entries on lookup failure and exposes **Retry** / **Refresh Lookups** actions.
- Final active-supplier eligibility will be revalidated inside the Prompt 04 transaction (`IsSupplierActiveForUpdateAsync`).

---

## 5. Medicine Lookup Integration

- Reuses Member 02's `IMedicineLookupService` (`MedicineService`) via `NavigationBootstrapper` with `PurchasingSessionAuthorizationAdapter` (`IInventoryAuthorizationProvider`).
- Calls `SearchActiveMedicinesAsync(searchTerm, categoryId: null, ct)` supporting searches across medicine code, generic name, brand name, and barcode.
- Reuses `MedicineLookupItem` directly without duplicating medicine models or repositories; defensively filters `IsActive == true` and binds the selected medicine's `MedicineId` into each `PurchaseLineViewModel`.
- Uses `CancellationTokenSource` + `Interlocked.Increment` sequence gating so slower/stale async search responses never overwrite newer results.
- Preserves draft data on lookup failure and provides a **Retry** button.

---

## 6. Purchase Line Management

- **Add Item:** Validates all line inputs, normalizes monetary values, computes `LineTotal`, checks duplicate `(MedicineId, BatchNumber)`, appends a `PurchaseLineViewModel`, recalculates header totals, clears item-entry fields, and preserves purchase header information.
- **Edit Item:** Populates item-entry fields with the selected line's values (ensuring the line's medicine is selectable even if search text changed), enters edit mode (`Update Item` visible, `Add Item` hidden), excludes the line's `LineKey` from duplicate checks, updates the existing `PurchaseLineViewModel` in place, and recalculates totals.
- **Remove Item:** Prompts confirmation via `IDialogService.Confirm`, removes the unsaved row from memory only (never deletes from MySQL), cancels edit mode if that row was being edited, and recalculates totals/discount validation.

---

## 7. Calculation Formulas

Implemented in `Services/Purchasing/PurchaseCalculationService.cs` using C# `decimal` exclusively (zero `float`/`double`):

- `NormalizedUnitPurchasePrice = decimal.Round(UnitPurchasePrice, 2, MidpointRounding.AwayFromZero)`
- `NormalizedUnitSellingPrice = decimal.Round(UnitSellingPrice, 2, MidpointRounding.AwayFromZero)`
- `LineTotal = decimal.Round(checked(Quantity * NormalizedUnitPurchasePrice), 2, MidpointRounding.AwayFromZero)`
- `Subtotal = Sum(LineTotal)` (using `checked` arithmetic, capped at `DECIMAL(12,2)` max `9,999,999,999.99`)
- `TotalQuantity = Sum(Quantity)` (using `checked` signed `int` addition)
- `GrandTotal = Subtotal - NormalizedDiscount` (requiring `0.00 <= NormalizedDiscount <= Subtotal`)

All displayed currency values use `ApplicationSettings.FixedCurrencyCode` (`LKR`), formatted consistently as `LKR 0.00`, `LKR 1,250.00`, `LKR 25,000.00`. Formatted currency strings are never parsed back for internal arithmetic.

---

## 8. Monetary Rounding Policy

Aligned with `Database/BusinessRules.md`, `InventoryStockService.cs`, and `MedicineBatchService.cs`:

- `MidpointRounding.AwayFromZero` to 2 decimal places (`DECIMAL(12,2)`).
- Unit purchase prices are normalized **before** multiplying by quantity so `purchase_items.unit_purchase_price`, `purchase_items.line_total`, and `medicine_batches.purchase_price` remain mathematically identical.

---

## 9. Validation Rules

Implemented in `Services/Purchasing/PurchaseValidationService.cs` (reusable by UI and Prompt 04 `PurchaseService`):

- **Supplier:** Required (`SupplierId > 0`).
- **Purchase Date:** Required; defaults to current local date (`DateTime.Today`); follows existing schema/business rules without inventing unapproved date restrictions.
- **Supplier Invoice Number:** Optional; trimmed (`""` -> `null`); max 60 characters. (Note: the database schema does not enforce uniqueness of `supplier_invoice_number` per supplier.)
- **Notes:** Optional; max 500 characters; multiline supported; invalid long text is rejected rather than silently truncated.
- **Purchase Items:** At least one valid line required.
- **Medicine:** Required active medicine from `IMedicineLookupService`.
- **Batch Number:** Required, trimmed, max 60 characters.
- **Expiry Date:** Required and strictly later than today (`ExpiryDate > today`), consistent with `InventoryStockService.ReceivePurchaseBatchAsync`.
- **Manufacture Date:** Optional; when provided, `ExpiryDate > ManufactureDate`.
- **Quantity:** Required positive whole integer (`1 .. Int32.MaxValue`); rejects zero, negative, fractional, and overflow values.
- **Unit Purchase & Selling Prices:** Required non-negative `decimal` within `DECIMAL(12,2)` (`0.00 .. 9,999,999,999.99`). Selling price below purchase price emits a non-blocking warning without blocking valid discounts/promotions.
- **Discount:** Valid non-negative `decimal`, `<= Subtotal`, within `DECIMAL(12,2)`. If removing an item causes an existing discount to exceed the new subtotal, a validation error is displayed without silently modifying the user's discount input.

---

## 10. Duplicate Line Prevention

- Mirrors `uq_purchase_items_line (purchase_id, medicine_id, batch_number)` using case-insensitive trimmed comparison (`StringComparison.OrdinalIgnoreCase`) matching MySQL `utf8mb4_unicode_ci`.
- Displays the exact message: `This medicine and batch combination has already been added to the purchase.`
- Excludes the currently edited line (`editingLineKey`) during in-place editing.
- Draft duplicate checks do not guarantee database-level uniqueness against existing rows in `medicine_batches` (`uq_medicine_batches_med_batch`); database-level uniqueness will be revalidated inside the Prompt 04 transaction.

---

## 11. Purchase Request Construction

`PurchaseEntryViewModel.TryBuildValidatedRequest(out PurchaseCreateRequest? request, out PurchaseValidationResult validationResult)`:

- Revalidates header, discount, and all items via `PurchaseValidationService.ValidatePurchase`.
- Builds an immutable snapshot (`Items` copied via `.ToArray()` so later UI edits cannot mutate the snapshot).
- Trims optional `SupplierInvoiceNumber` and `Notes`, converting blank strings to `null`.
- Leaves `PurchaseNumber` as `null` (never computes `MAX(purchase_id) + 1` in the UI) and never accepts `RecordedByUserId` or `PurchaseStatus` from user-editable fields.
- Passes normalized unit prices and discount to Prompt 04's `IPurchaseService`, which will independently recalculate totals before writing to MySQL.

---

## 12. Authorization Requirements

- Enforces Member 01's `IAuthorizationService` (`RolePermissionMatrix`):
  - `Permission.ManagePurchases`: required to access Purchase Management, open Purchase Entry, load supplier/medicine lookups, and build purchase requests (`Administrator` & `Pharmacist` allowed; `Cashier`, unauthenticated, and expired sessions denied).
  - `Permission.ReceiveStock`: checked via `CanReceiveStock` and required alongside `Permission.ManagePurchases` (with live DB revalidation via `RequireAuthenticatedUserIdAsync`) in Prompt 04.
- Access is enforced in ViewModels and services—not solely by hiding sidebar items.

---

## 13. Unsaved-Change Protection

- Both `PurchaseEntryViewModel` and `PurchasesViewModel` implement `IUnsavedChangesAware` (`HasUnsavedChanges`, `UnsavedChangesDescription`, `DiscardUnsavedChanges()`).
- Tracks modifications to supplier, invoice number, purchase date, added/edited/removed items, discount, and notes.
- Prompts via `IDialogService.Confirm` (`Discard Unsaved Purchase?` / `Discard Changes` / `Continue Editing`) on Cancel and returning to the Purchase Management overview.
- Integrates with `MainViewModel.ExecuteNavigate` (sidebar navigation guard) and `LogoutService.LogoutAsync` (logout guard). Unsaved drafts are kept strictly in memory and are not persisted across application shutdown.

---

## 14. Navigation Integration

- Updated only Member 03's `NavigationKey.Purchases` registration in `Services/Navigation/NavigationBootstrapper.cs` to wire `PurchasesViewModel` with `ISupplierLookupService`, `IMedicineLookupService` (using `PurchasingSessionAuthorizationAdapter`), `IAuthorizationService`, `IDialogService`, and `SettingsService.Shared`.
- Reused the existing `PurchasesViewModel -> PurchasesView` `DataTemplate` in `Resources/NavigationViewTemplates.xaml` and existing `NavigationKey.Purchases` sidebar destination.

---

## 15. Testing Instructions

```powershell
# Build main WPF application and test project (Debug & Release)
dotnet build .\MediCarePharmacy.slnx --configuration Debug
dotnet build .\MediCarePharmacy.slnx --configuration Release

# Run non-destructive unit, ViewModel, authorization, and WPF layout smoke tests
dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj

# Optional: include isolated MySQL integration tests (targets medicare_pharmacy_test only)
dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj -- --integration
```

---

## 16. Actual Test Results

Executed on branch `feature/purchases`:

- `dotnet build .\MediCarePharmacy.slnx --configuration Debug`: **Succeeded (0 Warnings, 0 Errors)**
- `dotnet build .\MediCarePharmacy.slnx --configuration Release`: **Succeeded (0 Warnings, 0 Errors)**
- `dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj`: **75 passed, 0 failed, 75 total executed**
  - Member 01 (Auth & Admin): **43 / 43 PASS**
  - Member 02 + WPF Layout Smoke (`UI-01`..`UI-04`, including `UI-04` for `PurchasesView` & `PurchaseEntryView` at `740×560` and `1160×760`): **12 / 12 PASS**
  - Member 03 (`PURCH-01`..`PURCH-05`, `SUP-01`..`SUP-08`, and new Prompt 03 tests `PUR-01`..`PUR-07`): **20 / 20 PASS**
- **Skipped / Not Executed:** Isolated MySQL integration tests were not run in this non-database Prompt 03 pass (`--integration` omitted; zero database writes performed). Interactive manual desktop walkthrough across Windows DPI scaling and live MySQL lookups should be visually confirmed when running the WPF app locally.

---

## 17. Known Limitations

1. **No Purchase Persistence Yet (Prompt 04):** Clicking **Record & Receive Purchase** is disabled; no rows are inserted into `purchases`, `purchase_items`, `medicine_batches`, or `stock_movements`.
2. **Purchase History Unavailable (Prompt 05):** The Purchase Management overview displays a clearly labeled reserved section instead of historical purchase queries or summary metrics.
3. **No Database-Level Batch Uniqueness Pre-Check:** Draft validation prevents duplicate `(MedicineId, BatchNumber)` within the current unsaved purchase; collisions against previously received batches in `medicine_batches` will be validated inside the Prompt 04 transaction.
4. **No Supplier Invoice Uniqueness Constraint:** `purchases.supplier_invoice_number` is non-unique in `01_create_schema.sql`.
5. **No Draft Auto-Save:** Unsaved draft purchases exist only in memory and are not recoverable after application shutdown.

---

## 18. Prompt 04 Integration Requirements

To enable transactional purchase recording and stock receiving in Prompt 04:

1. Implement `Repositories/Purchasing/PurchaseRepository.cs` (`IPurchaseRepository`):
   - `IsSupplierActiveForUpdateAsync`, `IsMedicineActiveForUpdateAsync`, `ExistsByPurchaseNumberAsync`, `CreatePurchaseHeaderAsync`, `CreatePurchaseItemAsync` — all accepting external `MySqlConnection` and `MySqlTransaction`.
2. Implement `Services/Purchasing/PurchaseService.cs` (`IPurchaseService.RecordAndReceivePurchaseAsync`):
   - Reuse `PurchaseValidationService` and `PurchaseCalculationService` authoritatively on the incoming `PurchaseCreateRequest`.
   - Enforce `Permission.ManagePurchases` and `Permission.ReceiveStock` via `IAuthorizationService.RequireAuthenticatedUserIdAsync` (resolving `recorded_by_user_id` strictly from the verified session/database check).
   - Wrap a single `MySqlConnection` + `MySqlTransaction` (`ReadCommitted`) inside `PendingOperationTracker.Shared.BeginOperation(...)`.
   - Generate/assign a concurrency-safe unique `purchase_number`, insert `purchases` and `purchase_items`, and call Member 02's `IInventoryStockService.ReceivePurchaseBatchAsync(connection, transaction, BatchIntakeRequest, ct)` for each line.
   - Commit only if all lines succeed; roll back atomically on any failure and translate errors via `PurchasingExceptionHelper`.
3. Wire `IPurchaseService` into `PurchaseEntryViewModel` and `NavigationBootstrapper.cs` so `RecordAndReceivePurchaseCommand` calls `TryBuildValidatedRequest(...)`, submits the snapshot to `RecordAndReceivePurchaseAsync(...)`, displays the assigned `PurchaseNumber`, clears `HasUnsavedChanges`, and resets the form only after a committed `PurchaseReceiptResult`.
