# MediCarePharmacy — Member 03 Final Implementation Guide

**Module:** Suppliers & Purchase Management  
**Owner:** Member 03  
**Development Branch:** `feature/purchases` (shared integration target: `dev1`)  
**Solution:** `MediCarePharmacy.slnx` (`.NET 10`, C#, WPF/XAML, MVVM, MySQL Server 8.0+, `MySqlConnector 3.0.0`)  
**Database:** `medicare_pharmacy` (`InnoDB`, `utf8mb4_unicode_ci`) — **zero schema changes introduced**

---

## 1. Module Overview & Implemented Features

Member 03 delivers the complete end-to-end **Suppliers & Purchase Management** subsystem inside the shared `MediCarePharmacy` WPF desktop shell, covering Prompts 01 through 08:

1. **Supplier Management (`NavigationKey.Suppliers`):**
   - Full CRUD workflow (`Create`, `View Details`, `Edit`, `Deactivate`, `Reactivate`) backed by live MySQL queries.
   - Real-time debounced search across supplier code, name, contact person, phone, and email, plus Active/Inactive status filtering and summary KPI cards (`Total`, `Active`, `Inactive`).
   - Duplicate prevention (`uq_suppliers_code`, `uq_suppliers_name`) with friendly inline and dialog feedback.
   - Soft deactivation only (`suppliers.is_active = 0`) — historical suppliers remain visible in purchase history, supplier details, and reports while excluded from new purchases.
   - Supplier Details modal dialog displaying contact profile, purchase summary KPIs (`Total Records`, `Received Count`, `Received Expenditure`, `Last Received`), supplier purchase history grid, and direct **View Details** drill-down into any purchase.

2. **Purchase Creation & Atomic Transactional Stock Receiving (`NavigationKey.Purchases` -> `+ New Purchase`):**
   - Five-section structured WPF purchase entry form (`A. Purchase Information`, `B. Add Purchase Item`, `C. Purchase Items`, `D. Purchase Notes`, `E. Purchase Summary`).
   - Active supplier lookup (`ISupplierLookupService`) and active medicine search (`IMedicineLookupService`) with stale-response cancellation gating and retry recovery.
   - Multi-batch line entry with in-place editing, confirmed removal, duplicate `(MedicineId, BatchNumber)` detection, non-blocking low-margin pricing warning, exact `LKR` `decimal` arithmetic (`MidpointRounding.AwayFromZero`), header-level discount validation, and `IUnsavedChangesAware` protection on navigation/logout.
   - Single-transaction MySQL persistence (`purchases`, `purchase_items`) coordinated with Member 02's `IInventoryStockService.ReceivePurchaseBatchAsync` (`medicine_batches` + `PURCHASE_IN` `stock_movements`).
   - Deterministic `SELECT ... FOR UPDATE` row locking (`suppliers`, `medicines`), collision-resistant purchase number generation (`PO-YYYYMMDD-XXXXXXXXXX`), double-submission guard, `IPendingOperationTracker` lock, bounded rollback handling, and uncertain commit-outcome reconciliation recovery.
   - Authoritative `PurchaseReceiptDialog` displaying committed purchase summary, created batch count, **View Purchase Details**, and **Create Another Purchase**.

3. **Purchase History & Read-Only Details (`NavigationKey.Purchases`):**
   - Live MySQL purchase history DataGrid sorted newest first with debounced search (purchase number, supplier name, supplier invoice number), supplier filter (preserving historical inactive suppliers), status filter (`All`, `Received`, `Pending`, `Cancelled`), inclusive From/To date filters, Clear Filters, and Refresh.
   - Filtered database summary KPI cards (`Total Purchases`, `Received Purchases`, `Total Received Expenditure` excluding `PENDING`/`CANCELLED` and immune to item-join double-counting).
   - Read-only `PurchaseDetailsDialog` showing header metadata, supplier profile/status badge, recorded-by user, purchased items, linked batch references, and LKR financial breakdown.

4. **Supplier & Purchase Reports (`NavigationKey.Reports` -> `Purchasing`):**
   - Mounted into the reserved Purchasing slot of `ReportsView` without modifying Member 02 or Member 04 sections.
   - Four report modes: **Purchase Expenditure (Daily)**, **Purchase Expenditure (Monthly)**, **Supplier Purchase Report** (sortable by Expenditure or Purchase Count, preserving inactive suppliers), and **Medicine Purchasing Report** (quantity-weighted average unit cost & gross cost before purchase-level discounts).
   - Five RECEIVED-only KPI cards, two zero-dependency native WPF proportional bar charts (Monthly Expenditure & Supplier Comparison), date/supplier/medicine filters, and RFC-4180 + spreadsheet-formula-safe CSV export via Member 02's `ICsvExportService` and `IReportExportDialogService`.

5. **Dashboard & Cross-Module Integration (`NavigationKey.Dashboard`):**
   - Role-scoped `PurchaseDashboardWidgetView` integrated cleanly below existing Member 1/2/4 dashboard panels.
   - Live MySQL `RECEIVED`-only KPIs (`Active Suppliers`, `Received Purchases`, `Today's Purchases`, `This Month's Purchases`), `Recently Received Purchases` (latest 5 with **Details** drill-down), `Monthly Expenditure Trend` (last 6 months), and four permission-controlled quick actions (`+ Add Supplier`, `+ New Purchase`, `Purchase History`, `Purchase Reports`).

---

## 2. Architecture & File Structure

Member 03 follows strict MVVM and Repository/Service separation (`View -> ViewModel -> Service -> Repository -> MySQL`) without introducing external DI, ORM, or charting NuGet packages.

```text
MediCarePharmacy/
├── Models/Purchasing/
│   ├── PurchaseStatus.cs
│   ├── Supplier.cs
│   ├── Purchase.cs
│   ├── PurchaseItem.cs
│   └── PurchasingDtos.cs
├── Repositories/Purchasing/
│   ├── ISupplierRepository.cs
│   ├── SupplierRepository.cs
│   ├── IPurchaseRepository.cs
│   ├── PurchaseRepository.cs
│   ├── IPurchaseReportRepository.cs
│   └── PurchaseReportRepository.cs
├── Services/Purchasing/
│   ├── Auth/
│   │   └── PurchasingSessionAuthorizationAdapter.cs
│   ├── Contracts/
│   │   ├── ISupplierLookupService.cs
│   │   ├── IPurchaseSummaryService.cs
│   │   ├── ISupplierDialogService.cs
│   │   └── IPurchaseDialogService.cs
│   ├── ISupplierService.cs / SupplierService.cs
│   ├── SupplierLookupService.cs
│   ├── SupplierValidationHelper.cs
│   ├── SupplierDialogService.cs
│   ├── IPurchaseService.cs / PurchaseService.cs
│   ├── PurchaseCalculationService.cs
│   ├── PurchaseValidationService.cs
│   ├── PurchaseNumberGenerator.cs
│   ├── PurchaseDialogService.cs
│   ├── IPurchaseReportService.cs / PurchaseReportService.cs
│   ├── PurchaseReportCsvFormatter.cs
│   ├── PurchaseSummaryService.cs
│   └── PurchasingExceptionHelper.cs
├── ViewModels/Purchasing/
│   ├── SuppliersViewModel.cs
│   ├── SupplierFormViewModel.cs
│   ├── SupplierDetailsViewModel.cs
│   ├── PurchasesViewModel.cs
│   ├── PurchaseEntryViewModel.cs
│   ├── PurchaseLineViewModel.cs
│   ├── PurchaseReceiptViewModel.cs
│   ├── PurchaseDetailsViewModel.cs
│   ├── PurchaseReportsViewModel.cs
│   └── PurchaseDashboardWidgetViewModel.cs
├── Views/Purchasing/
│   ├── SuppliersView.xaml / .cs
│   ├── PurchasesView.xaml / .cs
│   ├── SubViews/
│   │   ├── PurchaseEntryView.xaml / .cs
│   │   ├── PurchaseReportsView.xaml / .cs
│   │   └── PurchaseDashboardWidgetView.xaml / .cs
│   └── Dialogs/
│       ├── SupplierFormDialog.xaml / .cs
│       ├── SupplierDetailsDialog.xaml / .cs
│       ├── PurchaseReceiptDialog.xaml / .cs
│       └── PurchaseDetailsDialog.xaml / .cs
└── Docs/
    ├── Member03_Module_Architecture.md
    ├── Member03_Supplier_Management.md
    ├── Member03_Purchase_Entry.md
    ├── Member03_Transactional_Purchasing.md
    ├── Member03_Purchase_History.md
    ├── Member03_Purchase_Reports.md
    ├── Member03_Cross_Module_Integration.md
    └── Member03_Final_Implementation_Guide.md
```

**Minimal Shared Shell Integration Points:**
- `Services/Navigation/NavigationBootstrapper.cs` — wires Member 03 services into `NavigationKey.Suppliers`, `NavigationKey.Purchases`, `NavigationKey.Reports` (`PurchaseReportsViewModel`), and `NavigationKey.Dashboard` (`PurchaseDashboardWidgetViewModel`).
- `Views/Dashboard/DashboardView.xaml` & `ViewModels/Dashboard/DashboardViewModel.cs` — mounts `PurchaseDashboardWidgetView` without altering existing Member 1/2/4 cards.
- `Views/Reports/ReportsView.xaml` & `ViewModels/Reports/ReportsViewModel.cs` — mounts `PurchaseReportsView` in the reserved `"Purchasing"` tab without altering Member 02 Inventory or Member 04 Financial tabs.

---

## 3. Database Relationships

Member 03 uses the existing Phase 02 schema (`Database/01_create_schema.sql`) unmodified:

| Table | Owner | Primary Key | Key Relationships & Enforced Constraints |
| :--- | :--- | :--- | :--- |
| `suppliers` | Member 03 | `supplier_id` | `UQ (supplier_code)` (`uq_suppliers_code`), `UQ (supplier_name)` (`uq_suppliers_name`), soft-delete `is_active` |
| `purchases` | Member 03 | `purchase_id` | `UQ (purchase_number)` (`uq_purchases_number`), `FK supplier_id -> suppliers` (`RESTRICT`), `FK recorded_by_user_id -> users` (`RESTRICT`), `ENUM('PENDING','RECEIVED','CANCELLED')`, `CHECK` monetary bounds (`subtotal >= 0`, `0 <= discount <= subtotal`, `total = subtotal - discount`) |
| `purchase_items` | Member 03 | `purchase_item_id` | `FK purchase_id -> purchases` (`RESTRICT`), `FK medicine_id -> medicines` (`RESTRICT`), `UQ (purchase_id, medicine_id, batch_number)` (`uq_purchase_items_line`), `CHECK (quantity > 0, expiry_date > manufacture_date, line_total = quantity * unit_purchase_price)` |
| `medicine_batches` | Member 02 (via `IInventoryStockService`) | `batch_id` | `FK medicine_id -> medicines`, `FK supplier_id -> suppliers`, `FK purchase_item_id -> purchase_items` (`UQ uq_medicine_batches_purchase_item`), `UQ (medicine_id, batch_number)` (`uq_medicine_batches_med_batch`), `available_quantity` single source of truth |
| `stock_movements` | Member 02 (via `IInventoryStockService`) | `movement_id` | `FK batch_id -> medicine_batches`, `FK performed_by_user_id -> users`, `movement_type = 'PURCHASE_IN'`, `reference_type = 'PURCHASE'`, `reference_id = purchase_id` |

---

## 4. Purchase Transaction Workflow

`PurchaseService.RecordAndReceivePurchaseAsync` owns the complete atomic transaction lifecycle:

1. **Authentication & Live Authorization:** Enforces both `Permission.ManagePurchases` and `Permission.ReceiveStock` via `IAuthorizationService.RequireAuthenticatedUserIdAsync` (revalidating live `users.is_active` and `roles.is_active` in MySQL). Never accepts `recorded_by_user_id` from the UI.
2. **Authoritative Re-Validation & Calculation:** Re-runs `PurchaseValidationService` and `PurchaseCalculationService` (`decimal`, `MidpointRounding.AwayFromZero`, `DECIMAL(12,2)` range check) ignoring UI-computed totals.
3. **Stable Purchase Number & Idempotent Retry Check:** Uses caller's submission-scoped `PurchaseNumber` (or generates `PO-YYYYMMDD-XXXXXXXXXX`). If the purchase number already exists, verifies payload equivalence (returning the existing receipt on exact retry, or rejecting mismatched reuse).
4. **Pending Operation Lock & Single Transaction:** Registers in `IPendingOperationTracker`, opens one `MySqlConnection`, and begins one `MySqlTransaction` (`IsolationLevel.ReadCommitted`).
5. **Deterministic Row Locking:**
   - Locks and verifies `suppliers.is_active = 1` (`LockSupplierForUpdateAsync`).
   - Sorts distinct `medicine_id` values ascending and locks/verifies all `medicines.is_active = 1` (`LockMedicinesForUpdateAsync`) to prevent lock-order deadlocks.
   - Pre-checks `(medicine_id, batch_number)` batch collisions inside the transaction (`ExistsMedicineBatchAsync`).
6. **Atomic Multi-Table Persistence:**
   - Inserts `purchases` (`status = 'RECEIVED'`) and retrieves `LAST_INSERT_ID()`.
   - For each line: inserts `purchase_items` and invokes Member 02's `IInventoryStockService.ReceivePurchaseBatchAsync(connection, transaction, BatchIntakeRequest, ct)` on the **exact same connection and transaction**, creating the `medicine_batches` row and `PURCHASE_IN` `stock_movements` audit entry.
7. **Commit, Rollback & Uncertain-Outcome Reconciliation:**
   - Commits only after every line and inventory intake succeeds.
   - On any exception prior to commit, executes a bounded rollback (`CancellationTokenSource(5s)`) so user cancellation cannot leave partial rows. Bounded retry handles transient MySQL deadlocks (`1213`).
   - If a transport/timeout fault occurs *during* `CommitAsync`, throws `PurchaseCommitOutcomeUncertainException` while locking the UI form and exposing **Verify Purchase Status** (`VerifySubmittedPurchaseAsync`) so the operator can reconcile whether the transaction committed without creating duplicate stock.

---

## 5. Setup & Configuration Instructions

1. **Prerequisites:** Windows 10/11, .NET 10 SDK (`net10.0-windows`), MySQL Server 8.0+, MySQL Workbench.
2. **Database Provisioning (MySQL Workbench):**
   - Execute `MediCarePharmacy/Database/01_create_schema.sql` against `medicare_pharmacy`.
   - Execute `MediCarePharmacy/Database/02_seed_data.sql` for sample roles, categories, suppliers, medicines, and batches.
   - Create an initial Administrator account on first application launch via Member 01's First-Time Setup screen (no default passwords are seeded).
3. **Environment Variable (Never Hardcode Passwords):**
   ```powershell
   # Current PowerShell session
   $env:MEDICARE_DB_PASSWORD = "<your-mysql-root-password>"

   # Or persistent User environment variable
   [System.Environment]::SetEnvironmentVariable("MEDICARE_DB_PASSWORD", "<your-mysql-root-password>", "User")
   ```
4. **Build & Run Application:**
   ```powershell
   dotnet build .\MediCarePharmacy.slnx --configuration Debug
   dotnet run --project .\MediCarePharmacy\MediCarePharmacy.csproj
   ```

---

## 6. User Operation Guide

- **Manage Suppliers:** Open **Suppliers** in the left sidebar -> search/filter -> click **+ Add Supplier**, **View**, **Edit**, **Deactivate**, or **Reactivate**. Click **View** -> **View Details** on any historical purchase row to inspect purchased items and linked batches.
- **Record & Receive a Purchase:** Open **Purchases** (or click **+ New Purchase** on the Dashboard) -> select an active supplier, purchase date, and optional supplier invoice number -> search and select an active medicine -> enter batch number, optional manufacture date, future expiry date, whole-unit quantity, and LKR purchase/selling prices -> click **+ Add Item** (repeat for multiple lines; use **Edit** / **Remove** as needed) -> optionally enter notes and purchase discount -> click **Record & Receive Purchase** -> review confirmation modal -> click **Confirm & Receive** -> view receipt summary.
- **Inspect Purchase History:** Open **Purchases** -> filter by search text (PO #, supplier, invoice #), supplier (including inactive), status, or From/To dates -> click **View Details** on any row.
- **Generate & Export Purchase Reports:** Open **Reports** -> select the **Purchasing** section -> choose report type (`Expenditure Daily`, `Expenditure Monthly`, `Supplier Purchase Report`, or `Medicine Purchasing Report`) -> set filters -> click **Generate Report** -> click **Export CSV** to save a UTF-8 BOM, formula-safe `.csv` file.
- **Dashboard Monitoring:** Open **Dashboard** (as Administrator or Pharmacist) to view live `Active Suppliers`, `Received Purchases`, `Today's Purchases`, `This Month's Purchases`, latest 5 receipts, 6-month trend chart, and one-click Quick Actions.

---

## 7. Security & Authorization

| Operation / Surface | Required Permission(s) | Administrator | Pharmacist | Cashier | Unauthenticated / Expired |
| :--- | :--- | :---: | :---: | :---: | :---: |
| Supplier CRUD & View | `Permission.ManageSuppliers` | Allowed | Allowed | Denied | Denied |
| Supplier Lookup (Active) | `ManageSuppliers`, `ManagePurchases`, `ViewInventory`, or `ManageInventory` | Allowed | Allowed | Denied | Denied |
| Purchase History & Details | `Permission.ManagePurchases` | Allowed | Allowed | Denied | Denied |
| Record & Receive Purchase | `Permission.ManagePurchases` **and** `Permission.ReceiveStock` | Allowed | Allowed | Denied | Denied |
| Purchase Reports & CSV Export | `Permission.ViewPurchaseReports` | Allowed | Allowed | Denied | Denied |
| Purchasing Dashboard Metrics | `Permission.ViewPurchaseReports` | Allowed | Allowed | Denied | Denied |

**Verified Security Controls:**
- **Service-Layer Enforcement:** Every repository write and sensitive read passes through service-level `IAuthorizationService.RequirePermissionAsync` / `RequireAuthenticatedUserIdAsync` with live DB account/role revalidation.
- **Zero Authorization Bypass:** `PurchasingSessionAuthorizationAdapter` maps `IInventoryAuthorizationProvider.CanManageMedicines` strictly to `Permission.ManageMedicines` (never redefined as `ReceiveStock`, never hardcoded true, clears immediately on logout/expiration).
- **Parameterized SQL Only:** 100% of MySQL commands across `SupplierRepository`, `PurchaseRepository`, and `PurchaseReportRepository` use `@param` bindings; `LIKE` wildcards (`%`, `_`, `\`) are escaped explicitly.
- **Safe Exception Handling & Zero Hardcoded Secrets:** `PurchasingExceptionHelper` translates MySQL error codes (`1062`, `1205`, `1213`, `1451`, `1452`, `3819`, connectivity/auth errors) without leaking SQL statements, credentials, or connection strings. Static scan verified zero hardcoded passwords or `.Result`/`.Wait()` deadlocks.
- **CSV Formula Injection Protection:** `PurchaseReportCsvFormatter` neutralizes leading `=`, `+`, `-`, `@`, `\t`, and `\r` characters (including after leading whitespace) with a leading apostrophe before delegating RFC-4180 quoting and UTF-8 BOM writing to `ICsvExportService`.

---

## 8. Integration Contracts

### Consumed from Member 01 (Auth, Admin & Common)
- `IAuthorizationService`, `ISessionService`, `Permission`, `AuthorizationDeniedException`
- `IPendingOperationTracker` (`PendingOperationTracker.Shared`), `IUnsavedChangesAware`
- `IDialogService`, `ISettingsService` (`SettingsService.Shared`), `INavigationService`

### Consumed from Member 02 (Inventory & Reporting Infrastructure)
- `IMedicineLookupService` (`SearchActiveMedicinesAsync`, `GetByIdAsync`)
- `IInventoryStockService.ReceivePurchaseBatchAsync(MySqlConnection, MySqlTransaction, BatchIntakeRequest, CancellationToken)`
- `ICsvExportService`, `IReportExportDialogService`

### Exposed by Member 03 (Available to Other Modules)
- `ISupplierLookupService` (`Services/Purchasing/Contracts/ISupplierLookupService.cs`): `SearchActiveSuppliersAsync`, `GetActiveSupplierByIdAsync`, `GetActiveSuppliersAsync`, `GetSupplierReferenceByIdAsync`
- `IPurchaseSummaryService` (`Services/Purchasing/Contracts/IPurchaseSummaryService.cs`): `GetDashboardSummaryAsync`
- `IPurchaseService` (`Services/Purchasing/IPurchaseService.cs`): `RecordAndReceivePurchaseAsync`, `VerifySubmittedPurchaseAsync`, `SearchPurchasesAsync`, `GetPurchaseHistorySummaryAsync`, `GetPurchaseFilterSuppliersAsync`, `GetPurchaseDetailsAsync`, `GetSupplierPurchasesAsync`
- `IPurchaseReportService` (`Services/Purchasing/IPurchaseReportService.cs`): `GetExpenditureSummaryAsync`, `GetPeriodBreakdownAsync`, `GetSupplierPurchaseReportAsync`, `GetMedicinePurchaseReportAsync`, `GetReportFilterSuppliersAsync`, `GetReportFilterMedicinesAsync`

---

## 9. Testing Instructions & Actual Verified Results

### Running Automated Tests
```powershell
# Unit + Headless WPF Layout Smoke tests (no MySQL required)
dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj

# Full suite including isolated MySQL integration tests (provisions & drops `medicare_pharmacy_test` only)
$env:MEDICARE_DB_PASSWORD = "<your-mysql-password>"
dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj -- --integration
```

> **Safety Guard:** `PurchaseIsolatedMySqlIntegrationTests` and `SupplierIsolatedMySqlIntegrationTests` hard-refuse to execute against `medicare_pharmacy`. They provision, test, and cleanly drop the dedicated `medicare_pharmacy_test` schema.

### Actual Verified Test Execution Results (Prompt 08 Final Run)

| Suite | Scope | Executed | Passed | Failed |
| :--- | :--- | :---: | :---: | :---: |
| **Member 01 (Auth & Admin)** | Hashing, login, RBAC, users, profile, settings, inactivity, logout | 43 | 43 | 0 |
| **Member 02 (Inventory Unit)** | `UNIT-01`..`UNIT-08` (sellability, FEFO, RBAC, validation, CSV) | 8 | 8 | 0 |
| **WPF Layout & Binding Smoke** | `UI-01`..`UI-04` at `1024×680` (`740×560` content) & `1440×900` (`1160×760`), covering Shell, Member 02 views/dialogs, Member 03 `SuppliersView`, `PurchasesView`, `PurchaseEntryView`, `PurchaseReportsView`, `DashboardView` (`PurchaseDashboardWidgetView`), and all 4 Member 03 dialogs | 4 | 4 | 0 |
| **Member 02 (Inventory Isolated MySQL)** | `INT-01`..`INT-08` (`medicare_pharmacy_test`) | 8 | 8 | 0 |
| **Member 03 (Unit Tests)** | Foundation (`PURCH-01`..`05`), Suppliers (`SUP-01`..`08`), Purchase Entry (`PUR-01`..`07`), Transactional Processing (`PPROC-01`..`05`), History & Details (`PHIST-01`..`05`), Reports & CSV (`PREP-01`..`06`), Dashboard & Quick Actions (`PDASH-01`..`04`) | 40 | 40 | 0 |
| **Member 03 (Isolated MySQL Integration)** | Suppliers (`SUP-INT-01`..`03`), Transactional Receiving/Rollback/Concurrency/Idempotency/Reconciliation (`PUR-INT-01`..`09`), History/Details (`PUR-INT-10`..`12`), Reports (`PUR-INT-13`..`15`), Cross-Module Dashboard/Supplier/Inventory Consistency & Rollback Isolation (`PUR-INT-16`..`17`), Full DB Integrity & 0-Variance Ledger Reconciliation (`PUR-INT-18`) | 21 | 21 | 0 |
| **Total Automated Suite** | **All modules combined** | **124** | **124** | **0** |

**Manual Interactive GUI Tests (Not Executed Automatically — Recommended Before Demo):**
- Interactive mouse/keyboard walkthrough of live `MediCarePharmacy.exe` across Administrator, Pharmacist, and Cashier sessions (confirming live `SaveFileDialog` CSV save on disk, live visual appearance at `1024×680` and maximized window, and visual verification of Dashboard -> New Purchase -> Inventory Batches refresh).

---

## 10. Known Limitations & External Integration Notes

1. **Immediate `RECEIVED` Workflow Only:** Recording a purchase persists it immediately as `RECEIVED` and intakes stock atomically. Two-step `PENDING -> RECEIVED` workflows, purchase cancellation reversals, and supplier returns are intentionally excluded because `stock_movements.movement_type` has no `PURCHASE_CANCEL_OUT` or `SUPPLIER_RETURN_OUT` enum literal in `01_create_schema.sql`.
2. **New Batch Creation Only:** `medicine_batches` enforces `UNIQUE (medicine_id, batch_number)` and `UNIQUE (purchase_item_id)`. Repeat purchases of the same medicine require a distinct supplier batch number; existing-batch top-ups are not supported without a schema/contract change.
3. **Non-Unique Supplier Invoice Number in Schema:** `purchases.supplier_invoice_number` is optional and non-unique in `01_create_schema.sql`.
4. **No Unsupported Financial Fields:** Tax, shipping charges, additional fees, supplier payments, and supplier credit/outstanding balances are omitted because the `purchases` schema supports only `subtotal_amount`, `discount_amount`, and `total_amount`.
5. **External Member 02 / Member 04 Integration Dependencies (Outside Member 03 Ownership):**
   - `NavigationBootstrapper` currently leaves Member 02's `MedicinesViewModel` and `InventoryViewModel` on Member 02's default fail-closed `DefaultDenyInventoryAuthorizationProvider` (Member 02 can wire an adapter mirroring `PurchasingSessionAuthorizationAdapter` when ready). Member 03's own purchasing stock intake works cleanly with live RBAC via its purchasing-scoped `InventoryStockService`.
   - Member 02 & Member 04 top-row Dashboard KPI placeholders and Member 04's `"Financial"` tab in `ReportsView` remain intentionally untouched for their respective owners.

---

## 11. Coursework Demonstration Steps

1. **Login as Administrator or Pharmacist:** Launch `MediCarePharmacy`, sign in, and note the live **Suppliers & Purchasing Overview** section on the **Dashboard** (`Active Suppliers`, `Received Purchases`, `Today's Purchases`, `This Month's Purchases`, recent receipts, 6-month trend, and Quick Actions).
2. **Supplier Lifecycle Demo:** Click **+ Add Supplier** (or navigate to **Suppliers**), create a new supplier, edit its contact details, verify duplicate code validation, deactivate and reactivate a test supplier, and open **View** to inspect its profile & purchase history.
3. **Multi-Item Purchase & Automatic Stock Receiving Demo:** Click **+ New Purchase**, pick an active supplier, add 2 active medicines with future expiry dates and distinct batch numbers, enter a purchase discount, observe real-time LKR totals, click **Record & Receive Purchase** -> **Confirm & Receive**, and inspect the committed **Purchase Receipt** dialog.
4. **Cross-Module Verification Demo:**
   - Click **View Purchase Details** from the receipt to inspect linked batch IDs and historical pricing.
   - Navigate to **Inventory** -> **Batches** and **Stock Movements** to show the newly created batches and exact `PURCHASE_IN` ledger entries with zero manual stock edits.
   - Navigate to **Reports** -> **Purchasing**, preview Daily/Monthly, Supplier, and Medicine reports with bar charts, and click **Export CSV**.
   - Return to **Dashboard** to confirm `Today's Purchases`, `This Month's Purchases`, and `Recently Received Purchases` updated automatically.
5. **Security / RBAC Demo:** Log out and sign in as a **Cashier** — verify that **Suppliers** and **Purchases** navigation items, Purchasing Dashboard metrics, Quick Actions, and the **Purchasing** report tab are hidden and denied.
