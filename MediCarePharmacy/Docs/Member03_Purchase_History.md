# MediCarePharmacy — Member 03: Purchase History & Purchase Details (Prompt 05)

**Owner:** Member 03 (Suppliers & Purchase Management)  
**Branch:** `feature/purchases` (shared integration target: `dev1`)  
**Database:** `medicare_pharmacy` (`InnoDB`, `utf8mb4_unicode_ci`)  
**Status:** Prompt 05 Complete — Read-only Purchase History DataGrid, debounced search & combined filters (including historical inactive suppliers), header-level filtered summary cards, read-only `PurchaseDetailsDialog`, cross-dialog integration from Supplier Details and Purchase Receipt, and 108/108 passing automated tests.

---

## 1. Overview

Prompt 05 replaces the reserved Purchase History placeholder in `PurchasesView` / `PurchasesViewModel` with a live, asynchronous MySQL Purchase History workspace and a read-only `PurchaseDetailsDialog`, while preserving the existing **+ New Purchase** creation and atomic stock-receiving workflow from Prompts 03–04.

---

## 2. Purchase History UI & Features

- **Main View (`Views/Purchasing/PurchasesView.xaml` & `PurchasesViewModel.cs`):**
  - Displays actual persisted MySQL purchase records sorted newest-first (`ORDER BY p.purchase_date DESC, p.purchase_id DESC`).
  - Columns: **Purchase #**, **Supplier**, **Supplier Invoice #**, **Purchase Date**, **Total Items** (`lines (units)`), **Grand Total (LKR)**, **Status** (`StatusBadge`), **Recorded By**, and **View Details**.
  - Remains strictly read-only (no editing, deletion, cancellation, or returns).
  - Automatically refreshes Purchase History and supplier filter lists whenever a new purchase is recorded via `PurchaseEntryViewModel.PurchaseRecorded`.
- **Search & Combined Filters (Responsive `WrapPanel` for `1024 × 680`):**
  - Search by purchase number, supplier name, supplier code, or supplier invoice number (debounced with `Enter` for immediate search).
  - Supplier filter dropdown populated by `GetFilterSuppliersAsync()` including both active and historical inactive suppliers (labeled with `(Inactive)`).
  - Status filter: `All Statuses`, `Received`, `Pending`, `Cancelled`.
  - Inclusive `From Date` and `To Date` filters with client- and service-side validation (`FromDate <= ToDate`).
  - `Search`, `Clear`, and `Refresh` buttons.
  - Stale async search protection via `CancellationTokenSource` + `Interlocked.Increment` sequence gating.
- **Filtered Summary Cards:**
  - **Total Purchases**
  - **Received Purchases**
  - **Total Received Expenditure (`LKR`)** — excludes `PENDING` and `CANCELLED` purchases and aggregates strictly at the `purchases` header level (never joining `purchase_items`) to guarantee zero double-counting on multi-item purchases.
- **Loading, Empty, and Error States:**
  - `LoadingOverlay`, context-aware `EmptyStateView` (filtered vs. unfiltered), date-range validation banner, and error banner with **Retry**.

---

## 3. Purchase Details Dialog & Integrations

- **Read-Only Modal (`Views/Purchasing/Dialogs/PurchaseDetailsDialog.xaml` & `PurchaseDetailsViewModel.cs`):**
  - Displays purchase header metadata (purchase number, status badge, purchase date, supplier invoice number, recorded-by full name & username, created/updated timestamps).
  - Displays supplier details (code, name, contact person, phone, and active/inactive badge).
  - Displays purchased items `DataGrid`: Medicine Code, Medicine Name (with `[Inactive]` marker if deactivated), Batch Number, Manufacture Date, Expiry Date, Purchased Qty, Unit Purchase Price (`LKR`), Unit Selling Price (`LKR`), Line Total (`LKR`), and associated `medicine_batches` reference (`Batch #ID (Avail: N)` / `Not Linked`).
  - Displays purchase notes and LKR financial breakdown (`Subtotal`, `Discount`, `Grand Total`).
  - Preserves historical records even when suppliers or medicines are later deactivated (`INNER JOIN` without `is_active = 1` filtering; `ON DELETE RESTRICT` prevents deletion).
- **Cross-Dialog Integration:**
  - **Purchase Receipt Dialog (`PurchaseReceiptDialog`):** Added **View Purchase Details** button (`PurchaseReceiptAction.ViewPurchaseDetails`) opening `PurchaseDetailsDialog` directly from a newly committed purchase receipt.
  - **Supplier Details Dialog (`SupplierDetailsDialog`):** Added **View Details** row button in the supplier purchase history table wired through `SuppliersViewModel` -> `PurchaseService.GetPurchaseDetailsAsync` -> `PurchaseDetailsDialog`.

---

## 4. Backend & Authorization

- **Repository (`Repositories/Purchasing/PurchaseRepository.cs`):**
  - Added `GetPurchaseHistorySummaryAsync(PurchaseSearchCriteria?, CancellationToken)` (header-only parameterized aggregation).
  - Added `GetFilterSuppliersAsync(CancellationToken)` (all active and historical inactive suppliers).
  - Extended `GetPurchaseDetailsByIdAsync` / `GetPurchaseDetailsByNumberAsync` to include `supplier_is_active`, `supplier_contact_person`, `supplier_phone`, and `medicine_is_active`.
- **Service (`Services/Purchasing/PurchaseService.cs`):**
  - Added `GetPurchaseHistorySummaryAsync` and `GetFilterSuppliersAsync`.
  - Added `ValidateSearchDateRange` (`StartDate <= EndDate`) on `SearchPurchasesAsync` and `GetPurchaseHistorySummaryAsync`.
  - Enforces `Permission.ManagePurchases` via `IAuthorizationService.RequirePermissionAsync` (`Administrator` and `Pharmacist` allowed; `Cashier`, unauthenticated, and expired sessions denied).

---

## 5. Build & Test Results

Executed on branch `feature/purchases`:

```powershell
dotnet build .\MediCarePharmacy.slnx --configuration Debug
dotnet build .\MediCarePharmacy.slnx --configuration Release
dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj -- --integration
```

- **Debug Build:** `0 Warning(s), 0 Error(s)`
- **Release Build:** `0 Warning(s), 0 Error(s)`
- **Automated Test Execution (`medicare_pharmacy_test` isolated DB; shared `medicare_pharmacy` untouched):** **108 passed, 0 failed, 108 total executed**
  - Member 01 (Auth & Admin): **43 / 43 PASS**
  - Member 02 + WPF Layout Smoke (`UI-01`..`UI-04`, including `PurchaseDetailsDialog`) + Inventory Isolated MySQL (`INT-01`..`INT-08`): **20 / 20 PASS**
  - Member 03: **45 / 45 PASS**
    - Foundation (`PURCH-01`..`05`): 5/5 PASS
    - Suppliers Unit (`SUP-01`..`08`): 8/8 PASS
    - Purchase Entry Unit (`PUR-01`..`07`): 7/7 PASS
    - Transactional Receiving Unit (`PPROC-01`..`05`): 5/5 PASS
    - Purchase History & Details Unit (`PHIST-01`..`05`): 5/5 PASS
    - Suppliers Isolated MySQL (`SUP-INT-01`..`03`): 3/3 PASS
    - Purchase & History Isolated MySQL (`PUR-INT-01`..`12`): 12/12 PASS

---

## 6. Known Limitations

- Purchase history is strictly read-only; purchase editing, cancellation, returns, and pending-to-received transitions are out of scope for Prompt 05.
- Purchase reports and CSV export remain scheduled for Prompt 06.
- Live visual click-through in the running desktop application remains a manual verification step.
