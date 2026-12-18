# MediCarePharmacy — Member 03: Supplier & Purchase Reports (Prompt 06)

**Owner:** Member 03 (Suppliers & Purchase Management)  
**Branch:** `feature/purchases` (shared integration target: `dev1`)  
**Database:** `medicare_pharmacy` (`InnoDB`, `utf8mb4_unicode_ci`)  
**Status:** Prompt 06 Complete — Live MySQL Purchase Expenditure (Daily/Monthly), Supplier Purchase, and Medicine Purchasing reports mounted inside the reserved Purchasing slot of `ReportsView`, native WPF bar charts (zero extra NuGet dependencies), formula-injection-safe UTF-8 BOM CSV exports, and `Permission.ViewPurchaseReports` RBAC enforcement.

---

## 1. Reports Implemented

### 1.1 Purchase Expenditure Report (Daily & Monthly)
- Displays live database KPI summary cards for the selected filter range (**RECEIVED** purchases only):
  - **Total Purchase Expenditure (`LKR`)**
  - **Received Purchases**
  - **Total Purchase Discounts (`LKR`)**
  - **Total Purchased Quantity**
  - **Average Received Purchase Value (`LKR`)** (`NetExpenditure / PurchaseCount`, rounded `MidpointRounding.AwayFromZero` to 2 decimal places)
- Provides both **Daily** and **Monthly** breakdown tables aggregating header totals (`subtotal_amount`, `discount_amount`, `total_amount`) independently of a pre-aggregated `purchase_items` subquery to prevent line-join double counting.
- Strictly excludes `PENDING` and `CANCELLED` purchases from all financial totals.

### 1.2 Supplier Purchase Report
- Displays Supplier Code, Supplier Name, Supplier Status (`Active` / `Inactive` via `StatusBadge`), Total Received Purchases, Total Supplied Quantity, Total Purchase Expenditure (`LKR`), and Last Purchase Date.
- Preserves historical inactive suppliers in both the report table, comparison chart, and supplier filter dropdown.
- Supports sorting by **Purchase Expenditure (High to Low)** or **Purchase Count (High to Low)**.

### 1.3 Medicine Purchasing Report
- Displays Medicine Code, Medicine Name (brand, generic, strength), Status (`Active` / `Inactive`), Total Purchased Quantity, Received Batches (`COUNT(DISTINCT medicine_batches.batch_id)`), **Quantity-Weighted Average Unit Purchase Cost (`LKR`)** (`SUM(line_total) / SUM(quantity)`), and **Total Purchase Cost Before Discounts (`LKR`)** (`SUM(line_total)`).
- Purchase-level header discounts are intentionally **not** allocated to individual medicines because no approved allocation rule exists in `BusinessRules.md`.

---

## 2. Filters, Charts & Shared Reports Integration

- **Filters (`PurchaseReportsView.xaml`):** Report Type selector, inclusive `From Date` and `To Date` (validated `FromDate <= ToDate` in both UI and service), Supplier filter (including inactive suppliers), Medicine filter (for Medicine Purchasing Report), Supplier Sort selector (for Supplier Purchase Report), **Generate Report**, **Refresh**, **Clear Filters**, and **Export CSV**.
- **Native WPF Charts (Zero External Chart NuGet Dependencies):**
  - **Monthly Purchase Expenditure (`LKR`)** proportional horizontal bar chart (`PrimaryTealBrush`).
  - **Supplier Expenditure Comparison (`LKR`)** proportional horizontal bar chart (`DarkNavyBrush`), labeling inactive suppliers clearly.
- **ReportsView Integration:** Mounted `Views/Purchasing/SubViews/PurchaseReportsView.xaml` into the reserved Member 03 Purchasing slot in `Views/Reports/ReportsView.xaml`, wired via `ReportsViewModel` and `NavigationBootstrapper.cs` without modifying Member 02's Inventory Reports or Member 04's Financial Reports placeholder.

---

## 3. Authorization & Security

- `PurchaseReportService` enforces `Permission.ViewPurchaseReports` via `IAuthorizationService.RequirePermissionAsync` (live DB account/role revalidation) across every report and filter-lookup method.
- Expected access (`RolePermissionMatrix`): `Administrator` (allowed), `Pharmacist` (allowed), `Cashier` (denied), unauthenticated/expired sessions (denied).
- `PurchaseReportsView` renders a dedicated Access Restricted state if the active user lacks `Permission.ViewPurchaseReports`.

---

## 4. CSV Export & Formula-Injection Protection

- Reuses Member 02's `ICsvExportService` (`CsvExportService`, UTF-8 with BOM + RFC-4180 quoting) and `IReportExportDialogService` (`ReportExportDialogService`).
- `Services/Purchasing/PurchaseReportCsvFormatter.cs` sanitizes untrusted text fields against spreadsheet formula injection (`=`, `+`, `-`, `@`, `\t`, `\r`, including after leading spaces) by prefixing `'` before passing rows to `ICsvExportService`.
- Handles Unicode text (e.g., Sinhala supplier names), commas/quotes/newlines, cancelled save dialogs (friendly non-error status), and `IOException` / file errors safely.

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
- **Automated Test Execution (isolated `medicare_pharmacy_test` DB; shared `medicare_pharmacy` untouched):** **117 passed, 0 failed, 117 total executed**
  - Member 01 (Auth & Admin): **43 / 43 PASS**
  - Member 02 + WPF Layout Smoke (`UI-01`..`UI-04`, including `ReportsView` -> `"Purchasing"` -> `PurchaseReportsView` at `740×560` and `1160×760`) + Inventory Isolated MySQL (`INT-01`..`INT-08`): **20 / 20 PASS**
  - Member 03: **54 / 54 PASS**
    - Foundation (`PURCH-01`..`05`): 5/5 PASS
    - Suppliers Unit (`SUP-01`..`08`): 8/8 PASS
    - Purchase Entry Unit (`PUR-01`..`07`): 7/7 PASS
    - Transactional Receiving Unit (`PPROC-01`..`05`): 5/5 PASS
    - Purchase History Unit (`PHIST-01`..`05`): 5/5 PASS
    - Purchase Reports & CSV Unit (`PREP-01`..`06`): 6/6 PASS
    - Suppliers Isolated MySQL (`SUP-INT-01`..`03`): 3/3 PASS
    - Purchase, History & Reports Isolated MySQL (`PUR-INT-01`..`15`): 15/15 PASS

---

## 6. Known Limitations

- Charts use native WPF proportional bar visualizations rather than interactive third-party charting packages (per the no-unnecessary-NuGet-dependencies restriction).
- PDF/Excel native binary exports are not implemented; UTF-8 BOM CSV export opens cleanly in Microsoft Excel and LibreOffice Calc.
- Live interactive click-through of `SaveFileDialog` and visual layout inspection remain manual checks in the running WPF desktop window.
