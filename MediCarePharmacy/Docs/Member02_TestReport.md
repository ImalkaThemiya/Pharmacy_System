# MediCarePharmacy — Member 02 Test & Quality Review Report

**Module:** Medicine and Inventory Management (Member 02)  
**Branch:** `feature/inventory`  
**Framework / Database:** .NET 10 (WPF / MVVM) · MySQL Server 8.0.46 (`MySqlConnector 3.0.0`)  
**Test Database Strategy:** Isolated database `medicare_pharmacy_test` provisioned fresh from `01_create_schema.sql` and `02_seed_data.sql`, then dropped after execution. The shared `medicare_pharmacy` database was **not** modified by integration tests.  
**Test Date:** 2026-12-17

---

## 1. Build & Automated Test Execution Summary

| Verification Step | Command | Result |
| :--- | :--- | :--- |
| Debug Build | `dotnet build .\MediCarePharmacy.slnx --configuration Debug` | **PASS** — `0 Warning(s), 0 Error(s)` |
| Release Build | `dotnet build .\MediCarePharmacy.slnx --configuration Release` | **PASS** — `0 Warning(s), 0 Error(s)` |
| Unit Tests (`InventoryUnitTests`) | `dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj` | **PASS** — `8 / 8` passed |
| Headless WPF Layout Smoke Tests (`WpfLayoutSmokeTests`) | Included in test runner (`[STAThread]`) | **PASS** — `2 / 2` passed |
| Isolated MySQL Integration Tests (`IsolatedMySqlIntegrationTests`) | `dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj -- --integration` | **PASS** — `8 / 8` passed |
| **Total Automated Cases Executed** | — | **18 / 18 PASS (0 FAIL)** |

---

## 2. Code, UI & Security Review Audit Findings

### 2.1 Defects Identified & Fixed During Review
1. **Horizontal filter overflow at minimum window width (`1024px`):** `StockMovementsView.xaml` and `BatchStockView.xaml` used rigid single-row `Grid` toolbars exceeding the `740px` available content width at `MinWidth="1024"`. Replaced with responsive `WrapPanel` toolbars so controls wrap cleanly without clipping.
2. **Vertical squeeze at minimum height (`680px`):** `InventoryOverviewView.xaml` stacked KPI cards, aggregate table, and drill-down grid without an outer scroll container. Wrapped the view in `<ScrollViewer VerticalScrollBarVisibility="Auto">` with balanced `MinHeight`/`MaxHeight` bounds.
3. **Async report switching race condition:** Rapidly switching `SelectedReport` and clicking Refresh in `InventoryReportsViewModel` could interleave two async loads. Added a `CancellationTokenSource` + `_loadGeneration` guard so superseded loads are canceled and ignored.
4. **Cross-tab `async void` hardening:** Added `try/catch` guards around `MedicinesViewModel.OnCategoriesChanged` and `InventoryViewModel.OnStockMutated` so transient database disconnects cannot propagate unhandled exceptions to the WPF dispatcher.

### 2.2 Security & Architecture Audit Results
- **Parameterized SQL:** Audited all repositories (`MedicineRepository`, `MedicineCategoryRepository`, `MedicineBatchRepository`, `StockMovementRepository`, `InventoryReportRepository`). All user-supplied parameters use `MySqlCommand.Parameters.AddWithValue(...)`; zero SQL string concatenation of user input.
- **Connection & Transaction Disposal:** Every `MySqlConnection`, `MySqlCommand`, `MySqlDataReader`, and `MySqlTransaction` is disposed via `await using`. Failed transactions call `SafeRollbackAsync`.
- **No Hardcoded Credentials:** All database connectivity uses `Data/DatabaseConnection` reading `MEDICARE_DB_PASSWORD` from environment variables.
- **No Authentication Bypass:** Default wiring uses `DefaultDenyInventoryAuthorizationProvider` (fail-closed). Restricted write operations require `IsAuthenticated == true`, `CanManageMedicines == true` (`Administrator` or `Pharmacist`), and a valid `CurrentUserId > 0`.
- **No Schema or Unrelated Module Interference:** `Database/01_create_schema.sql`, `Database/02_seed_data.sql`, `Database/03_test_queries.sql`, `Resources/`, `MainWindow.xaml`, `MainViewModel.cs`, and Member 1/3/4 modules were not altered. Shared `Views/Reports/ReportsView.xaml` preserves Member 3 and Member 4 report slots.

---

## 3. Executed Automated Test Cases

### 3.1 Unit Tests (In-Memory, Zero External Dependencies)

| ID | Test Case | Expected Result | Actual Result | Status |
| :--- | :--- | :--- | :--- | :---: |
| `UNIT-01` | Batch sellability & expiry boundary rules | Unexpired active batch sellable; `expiry_date == today`, inactive, zero-qty, or inactive-medicine batches ineligible (`Error`/`Neutral`). | Matched all boundary expectations exactly. | **PASS** |
| `UNIT-02` | Overview & alert status calculations | `0` sellable = `Out of Stock` (`Error`) even with expired physical stock; `<= reorder_level` = `Low Stock` (`Warning`); `> reorder_level` = `In Stock` (`Success`); expired disposed = `Neutral`. | All status labels, counts, and badge states matched. | **PASS** |
| `UNIT-03` | `StockMovementEnumMapper` round-trip | All 7 movement types & 5 reference types convert cleanly to/from MySQL `ENUM` literals; inbound/outbound flags accurate. | All enum mappings and signs verified. | **PASS** |
| `UNIT-04` | Authorization provider rules | `DefaultDeny` blocks writes; `Administrator` & `Pharmacist` allowed when authenticated; `Cashier` and unauthenticated sessions denied. | All 5 authorization cases matched. | **PASS** |
| `UNIT-05` | `MedicineService` validation & uniqueness | Rejects unauthorized write, blank code, >30-char code, invalid category ID, duplicate code, and duplicate barcode. | Every invalid payload rejected with clear exception. | **PASS** |
| `UNIT-06` | `MedicineCategoryService` validation & delete guard | Rejects blank name, duplicate name, and deletion of category with assigned medicines (`AssignedCount = 3`). | All validation and delete-guard errors thrown as expected. | **PASS** |
| `UNIT-07` | `MedicineBatchService` FEFO planner & edit guards | Splits 50 units across `B-EARLY` (30) + `B-LATER` (20), rejects over-allocation (999), blocks date edit on purchase-linked batch, rejects negative selling price & unauthorized edit. | Exact FEFO split and all guards verified. | **PASS** |
| `UNIT-08` | CSV RFC-4180 escaping & empty export | Quotes fields containing commas/quotes (`""`), writes UTF-8 BOM, and exports header-only CSV for 0-row dataset. | Escaping, BOM bytes (`EF BB BF`), and 1-line empty CSV verified. | **PASS** |

### 3.2 Headless WPF Layout & Binding Smoke Tests (`[STAThread]`)

| ID | Test Case | Expected Result | Actual Result | Status |
| :--- | :--- | :--- | :--- | :---: |
| `UI-01` | Shell navigation & window resize (`1024x680` & `1440x900`) | `MainWindow` measures/arranges cleanly at min and standard resolutions; navigates to `Medicines`, `Inventory`, and `Reports`. | Measured and arranged cleanly with zero XAML/binding exceptions. | **PASS** |
| `UI-02` | Member 02 sub-views, shared Reports tabs & 4 modal dialogs | All sub-tabs (`Catalog`, `Categories`, `Overview`, `Batches`, `Alerts`, `Movements`, `Reports`), shared `ReportsView` (M2/M3/M4), and 4 dialogs measure cleanly at `740px` min content width and `1160px`. | Zero XAML errors or measurement exceptions across all views and dialogs. | **PASS** |

### 3.3 Isolated MySQL Integration Tests (`medicare_pharmacy_test`)

| ID | Test Case | Expected Result | Actual Result | Status |
| :--- | :--- | :--- | :--- | :---: |
| `INT-01` | Medicine CRUD, search, filters, duplicate prevention & soft deactivation | Creates `MED-INT-01` (`SellableQuantity = 0`), blocks duplicate code & barcode, updates brand/category/reorder level, hides under Active Only when deactivated, visible under Inactive Only, restores on reactivation. | All operations verified against MySQL 8.0.46. | **PASS** |
| `INT-02` | Category CRUD, assigned count, unsafe delete prevention & deactivation | Blocks deleting referenced category (`AssignedMedicineCount > 0`), creates/updates/deactivates unreferenced category, safely deletes unreferenced category. | All assertions passed. | **PASS** |
| `INT-03` | Batch retrieval, FEFO ordering, expired/inactive exclusion & edits | `MED-0001` returns `PCM-2026-A1` then `PCM-2026-B2`; `MED-0003` excludes expired `CTZ-2024-EXP` (`120` sellable); deactivating a batch removes it from FEFO immediately. | FEFO ordering and exclusions verified. | **PASS** |
| `INT-04` | Stock adjustment RBAC, negative-stock rejection, atomic logging & rollback | Unauthenticated & Cashier denied; `0` and `9999` deductions rejected; `-20`/`+20` atomic updates succeed; simulated `stock_movements` DB failure rolls back `available_quantity` to `300`. | Atomic commit and full rollback verified. | **PASS** |
| `INT-05` | 10-way concurrent stock deductions (`SELECT ... FOR UPDATE`) & reconciliation | 10 parallel `-15` deductions on `100` stock yield exactly `6` successes, `4` rejections, final `available_quantity = 10`, and `0` variance across all batches. | `6` succeeded, `4` rejected, final qty `10`, variance `0`. | **PASS** |
| `INT-06` | Shared Member 03/04 contracts (`Receive` → `DeductFefo` → `VoidRestore`) | `DeductStockFefoAsync` splits 200 units across `140` (`PCM-2026-A1`) + `60` (`PCM-2026-B2`); `RestoreStockForVoidedSaleAsync` restores `440`; reconciliation variance = `0`. | Exact FEFO split, restore, and `0` variance verified. | **PASS** |
| `INT-07` | Expiry boundaries (`0d`/`7d`/`8d`/`91d`) & authorized disposal | `EXP-TODAY` (`0d`) is Expired (excluded from Expiring Soon); `7d` matches `WIN-7D` only; `30d`/`90d` include `WIN-7D`+`WIN-8D` and exclude `WIN-91D`; `WriteOffExpiredBatchAsync` transitions batch from Remaining to DisposedOnly. | All date boundaries and disposal state transition verified. | **PASS** |
| `INT-08` | Valuation exact LKR math, all 6 reports & CSV file export | `Physical == Sellable + NonSellable` across all categories; `Antihistamines`: Physical `852.00`, Sellable `780.00`, Non-Sellable `72.00`, Sellable Retail `1,320.00`, Sellable Margin `540.00`; all 6 reports export valid CSVs matching preview row counts. | Exact LKR decimals and all 6 exported CSV files verified. | **PASS** |

---

## 4. Tests NOT Executed (Manual / Cross-Module Verification Required)

The following verification scenarios were **not** executed automatically and are **not** claimed as passed:

| ID | Unexecuted Test / Check | Reason Not Automated | How to Verify |
| :--- | :--- | :--- | :--- |
| `MAN-01` | Visual inspection of live WPF window rendering, DPI scaling (100%/125%/150%), column readability, and live drag-resizing | Headless `Measure`/`Arrange` checks layout math but does not visually inspect rendered pixels on a live monitor. | Launch app (`F5` / `dotnet run`) and visually check every tab at `1024×680`, `1280×780`, and maximized. |
| `MAN-02` | Interactive keyboard navigation (`Tab` / `Shift+Tab` / `Enter` / `Esc` / `Arrow` keys) through all toolbars, `DataGrid`s, and modal dialogs | Requires interactive desktop focus session. | Navigate screens using keyboard only (see Section 6). |
| `MAN-03` | Live Windows `SaveFileDialog` interaction and opening exported `.csv` files in Microsoft Excel | `SaveFileDialog` is a native OS modal dialog not invoked in headless runs (file writer itself was tested in `UNIT-08` and `INT-08`). | Click **Export CSV** on any report in the running app and open the saved `.csv` in Excel. |
| `MAN-04` | Live UI write workflows (Add/Edit/Deactivate Medicine & Category, Edit Batch, Stock Adjustment, Expired Disposal) via authenticated login | Member 1's Authentication module is not yet merged on `feature/inventory`, so the live desktop app intentionally runs in fail-closed Read-Only Mode. | Re-test interactive write buttons after Member 1 connects `IInventoryAuthorizationProvider` (service/DB write paths are already verified in `INT-01`–`INT-07`). |
| `MAN-05` | End-to-end cross-module UI workflows with Member 3 (Purchases UI) and Member 4 (POS Sales UI) | Member 3 and Member 4 modules are developed on separate branches. | Verify after merging `feature/inventory`, `feature/purchasing`, and `feature/sales` into `develop`. |

---

## 5. Unresolved Issues & Integration Dependencies

1. **Pending Member 1 Authentication Wiring (Expected Dependency):** `MedicinesViewModel` and `InventoryViewModel` default to `DefaultDenyInventoryAuthorizationProvider`, keeping the desktop UI in fail-closed read-only mode until Member 1 merges authentication and injects a live session-backed `IInventoryAuthorizationProvider`.
2. **Pending Member 3 Supplier Lookup Service:** `IMedicineBatchRepository.GetActiveSupplierReferencesAsync` provides a minimal read-only `SupplierReferenceItem` list for batch filter dropdowns until Member 3 exposes a shared supplier lookup service.
3. **Excel (`.xlsx`) Export:** Only `MySqlConnector` is referenced in `MediCarePharmacy.csproj`; CSV export (UTF-8 with BOM) is fully implemented without adding dependencies. Native `.xlsx` export can be added if the team approves a package later.

---

## 6. How to Re-Run Automated Tests & Perform Manual Verification

### Automated Test Commands
```powershell
# 1. Build Debug & Release
dotnet build .\MediCarePharmacy.slnx --configuration Debug
dotnet build .\MediCarePharmacy.slnx --configuration Release

# 2. Run pure in-memory Unit Tests + WPF Layout Smoke Tests (no DB required)
dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj

# 3. Run full suite INCLUDING Isolated MySQL Integration Tests (uses medicare_pharmacy_test only)
dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj -- --integration
```

### Manual Desktop Verification Checklist
1. Ensure MySQL is running and `MEDICARE_DB_PASSWORD` is configured, then launch `dotnet run --project .\MediCarePharmacy\MediCarePharmacy.csproj`.
2. Open **Medicines → Medicine Catalog**: verify 8 seeded medicines load, test search (`Panadol`, `8900001000011`), Category filter, Status filter, Refresh, and **View** dialog; confirm **Read-Only Mode** banner is shown and **Add/Edit/Deactivate** are disabled.
3. Switch to **Medicines → Categories**: verify 8 categories with assigned medicine counts (`1` each), test search/filter and **View** dialog.
4. Open **Inventory → Inventory Overview**: verify KPI cards (`8` active medicines, `1,306` sellable vs `1,318` physical units, `2` low-stock, `0` out-of-stock), click `MED-0003` (Cetirizine), and verify Batch Drill-Down separates `120` sellable (`CTZ-2026-V1`) from `12` expired (`CTZ-2024-EXP`).
5. Check **Inventory → Batches & Stock**: test search, Medicine/Supplier/Expiry filters, and **Details** dialog.
6. Check **Inventory → Expiry & Stock Alerts**: switch through all 4 tabs (**Expired**, **Expiring Soon** with `7/30/60/90` day selector, **Low-Stock**, **Out-of-Stock**).
7. Check **Inventory → Stock Movements**: verify read-only ledger, filter by Medicine/Batch/Type/Date Range, and test inverted date validation.
8. Open **Reports → Inventory Reports (Member 2)**: preview all 6 reports, click **Export CSV**, save to disk, and open in Excel; verify **Purchase Reports (Member 3)** and **Sales & Financial Reports (Member 4)** tabs remain intact.
9. Resize the window down to `1024×680` and up to maximized, verifying toolbars wrap cleanly without overlap or clipped controls, and test keyboard navigation (`Tab`, `Enter` in search bars, `Esc` in View dialogs).
