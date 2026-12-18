# MediCarePharmacy — Member 03: Suppliers & Purchase Management Architecture

**Owner:** Member 03  
**Development Branch:** `feature/purchases` (integration target: `dev1`)  
**Database Tables Owned:** `suppliers`, `purchases`, `purchase_items`  
**Cross-Module Tables / Contracts Consumed:** `medicines` (`IMedicineLookupService`), `medicine_batches` & `stock_movements` (`IInventoryStockService.ReceivePurchaseBatchAsync`), `users` & `roles` (`IAuthorizationService`, `ISessionService`)

> **Status Note (Prompts 01–08 Completed):** All planned Member 03 functionality — domain models, repositories, services, WPF UI views/dialogs, atomic transactional stock receiving, purchase history & details, purchase/supplier/medicine reports with CSV export, Dashboard integration, and full automated unit/WPF/isolated-MySQL verification — has been implemented on `feature/purchases`. See `Docs/Member03_Final_Implementation_Guide.md` for the complete consolidated reference and final test report.

---

## 1. Module Overview

The Member 03 module manages pharmaceutical suppliers, supplier purchase entry, atomic batch-level stock receiving into inventory, purchase history inspection, and LKR purchase expenditure reporting inside the `MediCarePharmacy` WPF desktop application (`medicare_pharmacy` MySQL database).

## 2. Member 03 Responsibilities

- **Supplier Management:** Directory listing, search, active/inactive filtering, supplier creation, editing, soft activation/deactivation (`is_active = 0` / `1`), duplicate code/name prevention, and supplier purchase history.
- **Purchase Management & Stock Receiving:** Multi-item purchase creation, exact LKR (`decimal`) pricing and totals, batch metadata capture (`batch_number`, optional `manufacture_date`, `expiry_date`, `unit_purchase_price`, `unit_selling_price`), atomic transaction coordination with Member 02's `IInventoryStockService`, purchase history filtering, and purchase details view.
- **Purchase & Supplier Reporting:** Daily, weekly, monthly, and date-range expenditure summaries, supplier-wise and medicine-wise purchase reports, CSV export via Member 02's `ICsvExportService`, and authorized Dashboard KPI summary via `IPurchaseSummaryService`.

## 3. Technology Stack

- **Language / Runtime:** C#, .NET 10 (`net10.0-windows`)
- **UI Framework:** WPF & XAML (MVVM without external MVVM/DI frameworks)
- **Database & Driver:** MySQL Server 8.0+ (`InnoDB`, `utf8mb4`), `MySqlConnector 3.0.0` (parameterized SQL only)
- **Testing:** Existing `MediCarePharmacy.Tests` console/WPF test runner

## 4. Folder Structure

### Implemented Module Structure (Prompts 01–08 Complete)
```text
MediCarePharmacy/
├── Models/Purchasing/
│   ├── PurchaseStatus.cs
│   ├── Supplier.cs
│   ├── Purchase.cs
│   ├── PurchaseItem.cs
│   └── PurchasingDtos.cs
├── Repositories/Purchasing/
│   ├── ISupplierRepository.cs / SupplierRepository.cs
│   ├── IPurchaseRepository.cs / PurchaseRepository.cs
│   └── IPurchaseReportRepository.cs / PurchaseReportRepository.cs
├── Services/Purchasing/
│   ├── Auth/
│   │   └── PurchasingSessionAuthorizationAdapter.cs
│   ├── Contracts/
│   │   ├── ISupplierLookupService.cs
│   │   ├── IPurchaseSummaryService.cs
│   │   ├── ISupplierDialogService.cs
│   │   └── IPurchaseDialogService.cs
│   ├── ISupplierService.cs / SupplierService.cs
│   ├── SupplierLookupService.cs / SupplierValidationHelper.cs / SupplierDialogService.cs
│   ├── IPurchaseService.cs / PurchaseService.cs
│   ├── PurchaseCalculationService.cs / PurchaseValidationService.cs
│   ├── PurchaseNumberGenerator.cs / PurchaseDialogService.cs
│   ├── IPurchaseReportService.cs / PurchaseReportService.cs / PurchaseReportCsvFormatter.cs
│   ├── PurchaseSummaryService.cs
│   └── PurchasingExceptionHelper.cs
├── ViewModels/Purchasing/
│   ├── SuppliersViewModel.cs / SupplierFormViewModel.cs / SupplierDetailsViewModel.cs
│   ├── PurchasesViewModel.cs / PurchaseEntryViewModel.cs / PurchaseLineViewModel.cs
│   ├── PurchaseReceiptViewModel.cs / PurchaseDetailsViewModel.cs
│   ├── PurchaseReportsViewModel.cs / PurchaseDashboardWidgetViewModel.cs
├── Views/Purchasing/
│   ├── SuppliersView.xaml / PurchasesView.xaml
│   ├── SubViews/ (PurchaseEntryView, PurchaseReportsView, PurchaseDashboardWidgetView)
│   └── Dialogs/ (SupplierFormDialog, SupplierDetailsDialog, PurchaseReceiptDialog, PurchaseDetailsDialog)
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

## 5. Domain Model Mappings (Implemented)

### `Supplier` (`Models/Purchasing/Supplier.cs` -> `suppliers`)
| C# Property | Type | MySQL Column | Constraints / Notes |
| :--- | :--- | :--- | :--- |
| `SupplierId` | `uint` | `supplier_id` | PK `AUTO_INCREMENT` |
| `SupplierCode` | `string` | `supplier_code` | Required, max 30, `UQ (uq_suppliers_code)` |
| `SupplierName` | `string` | `supplier_name` | Required, max 150, `UQ (uq_suppliers_name)` |
| `ContactPerson` | `string?` | `contact_person` | Optional, max 120 |
| `Phone` | `string` | `phone` | Required, max 25 |
| `Email` | `string?` | `email` | Optional, max 150 (not unique in schema) |
| `Address` | `string?` | `address` | Optional, max 255 |
| `IsActive` | `bool` | `is_active` | Default `true` (`TINYINT(1)`) |
| `CreatedAt` / `UpdatedAt` | `DateTime` | `created_at` / `updated_at` | Server timestamps |

### `Purchase` (`Models/Purchasing/Purchase.cs` -> `purchases`)
| C# Property | Type | MySQL Column | Constraints / Notes |
| :--- | :--- | :--- | :--- |
| `PurchaseId` | `uint` | `purchase_id` | PK `AUTO_INCREMENT` |
| `PurchaseNumber` | `string` | `purchase_number` | Required, max 40, `UQ (uq_purchases_number)` |
| `SupplierId` | `uint` | `supplier_id` | FK -> `suppliers.supplier_id` (`ON DELETE RESTRICT`) |
| `RecordedByUserId` | `uint` | `recorded_by_user_id` | FK -> `users.user_id` (`ON DELETE RESTRICT`) |
| `SupplierInvoiceNumber` | `string?` | `supplier_invoice_number` | Optional, max 60 |
| `PurchaseDate` | `DateTime` | `purchase_date` | `DATETIME` |
| `SubtotalAmount` | `decimal` | `subtotal_amount` | `DECIMAL(12,2) >= 0.00` (LKR) |
| `DiscountAmount` | `decimal` | `discount_amount` | `DECIMAL(12,2)`, `0.00 <= discount <= subtotal` |
| `TotalAmount` | `decimal` | `total_amount` | `DECIMAL(12,2)`, `subtotal - discount` |
| `Status` | `PurchaseStatus` | `status` | `ENUM('PENDING','RECEIVED','CANCELLED')` |
| `Notes` | `string?` | `notes` | Optional, max 500 |
| `CreatedAt` / `UpdatedAt` | `DateTime` | `created_at` / `updated_at` | Server timestamps |

### `PurchaseItem` (`Models/Purchasing/PurchaseItem.cs` -> `purchase_items`)
| C# Property | Type | MySQL Column | Constraints / Notes |
| :--- | :--- | :--- | :--- |
| `PurchaseItemId` | `uint` | `purchase_item_id` | PK `AUTO_INCREMENT` |
| `PurchaseId` | `uint` | `purchase_id` | FK -> `purchases.purchase_id` |
| `MedicineId` | `uint` | `medicine_id` | FK -> `medicines.medicine_id` |
| `BatchNumber` | `string` | `batch_number` | Required, max 60; `UQ(purchase_id, medicine_id, batch_number)` |
| `ManufactureDate` | `DateOnly?` | `manufacture_date` | Optional `DATE` |
| `ExpiryDate` | `DateOnly` | `expiry_date` | Required `DATE` (`> manufacture_date`) |
| `Quantity` | `int` | `quantity` | `> 0` (constrained to signed `int` for `medicine_batches` & `BatchIntakeRequest`) |
| `UnitPurchasePrice` | `decimal` | `unit_purchase_price` | `DECIMAL(12,2) >= 0.00` |
| `UnitSellingPrice` | `decimal` | `unit_selling_price` | `DECIMAL(12,2) >= 0.00` |
| `LineTotal` | `decimal` | `line_total` | `DECIMAL(12,2) = quantity * unit_purchase_price` |
| `CreatedAt` | `DateTime` | `created_at` | Server timestamp |

### `PurchaseStatus` & `PurchaseStatusMapper` (`Models/Purchasing/PurchaseStatus.cs`)
Maps `PurchaseStatus.Pending <-> "PENDING"`, `PurchaseStatus.Received <-> "RECEIVED"`, and `PurchaseStatus.Cancelled <-> "CANCELLED"` explicitly by string literal (never by enum ordinal).

## 6. DTO Definitions (`Models/Purchasing/PurchasingDtos.cs` — Implemented)

- **Supplier DTOs:** `SupplierStatusFilter`, `SupplierLookupItem`, `SupplierSearchCriteria`, `SupplierListItem`, `SupplierCreateRequest`, `SupplierUpdateRequest`, `SupplierPurchaseSummaryDto`, `SupplierDetailsDto`.
- **Purchase DTOs:** `PurchaseLineRequest`, `PurchaseCreateRequest` (intentionally omits `RecordedByUserId`), `PurchaseSearchCriteria`, `PurchaseListItem`, `PurchaseLineDetailsDto`, `PurchaseDetailsDto`, `PurchaseTotalsDto`, `PurchaseReceiptResult`.
- **Reporting DTOs:** `PurchaseReportGranularity`, `PurchaseReportFilter`, `PurchaseExpenditureSummary`, `PurchasePeriodReportItem`, `SupplierPurchaseReportItem`, `MedicinePurchaseReportItem` (gross line expenditure only; does not allocate header-level discounts to medicines), `PurchaseDashboardSummary`.

## 7. Repository Responsibilities (Implemented)

- **`ISupplierRepository` (`SupplierRepository`):** `SearchAsync`, `GetByIdAsync`, `GetByIdForUpdateAsync`, `ExistsByCodeAsync`, `ExistsByNameAsync`, `CreateAsync` (standalone & connection/transaction overloads), `UpdateAsync` (standalone & transactional), `SetActiveStatusAsync` (standalone & transactional, soft deactivation only), `GetActiveLookupItemsAsync`, `GetLookupByIdAsync`, `GetPurchaseSummaryAsync`.
- **`IPurchaseRepository` (`PurchaseRepository`):** `CreatePurchaseHeaderAsync`, `CreatePurchaseItemAsync`, `ExistsByPurchaseNumberAsync` (standalone & transactional), `ExistsBySupplierInvoiceNumberAsync`, `IsSupplierActiveForUpdateAsync`, `LockSupplierForUpdateAsync`, `IsMedicineActiveForUpdateAsync`, `LockMedicinesForUpdateAsync`, `ExistsMedicineBatchAsync`, `SearchPurchasesAsync`, `GetPurchaseHistorySummaryAsync`, `GetFilterSuppliersAsync`, `GetPurchaseDetailsByIdAsync`, `GetPurchaseDetailsByNumberAsync`, `GetPurchaseItemsByPurchaseIdAsync`, `GetPurchasesBySupplierAsync`. All transactional writes accept external `MySqlConnection` and `MySqlTransaction` and never commit/open independently.
- **`IPurchaseReportRepository` (`PurchaseReportRepository`):** `GetExpenditureSummaryAsync`, `GetPeriodBreakdownAsync`, `GetSupplierSummaryReportAsync`, `GetMedicineSummaryReportAsync`, `GetDashboardSummaryAsync`, `GetFilterSuppliersAsync`, `GetFilterMedicinesAsync`.

## 8. Service Responsibilities (Implemented)

- **`ISupplierService` (`SupplierService`):** `SearchAsync`, `GetDetailsAsync`, `CreateAsync`, `UpdateAsync`, `ActivateAsync`, `DeactivateAsync`, `GetPurchaseSummaryAsync`. Enforces `Permission.ManageSuppliers` and full field/uniqueness validation in C#.
- **`IPurchaseService` (`PurchaseService`):** `RecordAndReceivePurchaseAsync`, `VerifySubmittedPurchaseAsync`, `SearchPurchasesAsync`, `GetPurchaseHistorySummaryAsync`, `GetPurchaseFilterSuppliersAsync`, `GetPurchaseDetailsAsync`, `GetSupplierPurchasesAsync`. Enforces `Permission.ManagePurchases` (and `Permission.ReceiveStock` for stock-receiving mutations).
- **`IPurchaseReportService` (`PurchaseReportService`) & `IPurchaseSummaryService` (`PurchaseSummaryService`):** `GetExpenditureSummaryAsync`, `GetPeriodBreakdownAsync`, `GetSupplierPurchaseReportAsync`, `GetMedicinePurchaseReportAsync`, `GetDashboardSummaryAsync`. Enforce `Permission.ViewPurchaseReports`.

## 9. Supplier Lookup Integration (`ISupplierLookupService` — Implemented Contract)

`Services/Purchasing/Contracts/ISupplierLookupService.cs` exposes `SearchActiveSuppliersAsync`, `GetActiveSupplierByIdAsync`, and `GetActiveSuppliersAsync` returning `SupplierLookupItem` (`SupplierId`, `SupplierCode`, `SupplierName`) only.
- **Authorization:** Purchasing consumers require `Permission.ManageSuppliers` or `Permission.ManagePurchases`; future Inventory consumers require `Permission.ViewInventory` or `Permission.ManageInventory`.
- **Non-interference:** Member 02's existing `IMedicineBatchRepository.GetActiveSupplierReferencesAsync` remains untouched until coordinated migration.

## 10. Authentication & Authorization Integration

- **Service-Layer Enforcement:** Planned Member 03 services will obtain verified operator identity strictly from `IAuthorizationService.RequireAuthenticatedUserIdAsync(...)` (which revalidates live `users.is_active` and `roles.is_active` in MySQL):
  - Supplier operations: `Permission.ManageSuppliers`
  - Purchase view/entry: `Permission.ManagePurchases`
  - Stock receiving: `Permission.ReceiveStock`
  - Purchase reports & dashboard summary: `Permission.ViewPurchaseReports`
- **Adapter (`PurchasingSessionAuthorizationAdapter` — Implemented):** Implements `IInventoryAuthorizationProvider` using `IAuthorizationService` and `ISessionService` so Member 02's `InventoryStockService` receives a valid authenticated operator without modifying Member 02's global wiring.
  - `IsAuthenticated` requires both `_sessionService.HasValidSession()` and `_authorizationService.IsAuthenticated()`.
  - `CanManageMedicines` maps strictly to `_authorizationService.HasPermission(Permission.ManageMedicines)` (never redefined as `ReceiveStock`).
  - Both approved purchasing roles (`Administrator`, `Pharmacist`) hold `Permission.ManageMedicines`, `Permission.ManagePurchases`, and `Permission.ReceiveStock` in `RolePermissionMatrix`.
  - No caching survives logout/session expiration; `PurchaseService` still performs independent live revalidation before entering the transaction.

## 11. Inventory Integration

- **Active Medicine Selection:** Uses Member 02's `IMedicineLookupService` (`SearchActiveMedicinesAsync`, `GetByIdAsync`, `GetByBarcodeAsync`, `GetByCodeAsync`).
- **Batch & Ledger Creation:** Calls Member 02's verified signature:
  `IInventoryStockService.ReceivePurchaseBatchAsync(MySqlConnection connection, MySqlTransaction transaction, BatchIntakeRequest request, CancellationToken cancellationToken = default)`
- **Enforced Rules:** `medicine_batches.available_quantity` remains the single source of truth; `stock_movements` receives `PURCHASE_IN` (`reference_type = 'PURCHASE'`, `reference_id = purchaseId`, `performed_by_user_id = operatorUserId`); `ExpiryDate > today`; `ExpiryDate > ManufactureDate`; non-negative LKR prices; new batch creation only (`uq_medicine_batches_med_batch` and `uq_medicine_batches_purchase_item` disallow merging into existing batches).

## 12. Transaction Ownership & Boundaries

`PurchaseService` (planned for Prompt 04) owns the single `MySqlConnection` and `MySqlTransaction` (`IsolationLevel.ReadCommitted`), wrapped in `PendingOperationTracker.Shared.BeginOperation(...)` so inactivity timeouts/logouts do not interrupt mid-flight commits. Neither `PurchaseRepository` nor `InventoryStockService.ReceivePurchaseBatchAsync` commits or opens a nested connection.

## 13. Purchase Receiving Sequence (Planned for Prompt 04)

1. Validate request inputs, monetary bounds, and unique `(MedicineId, BatchNumber)` within the request.
2. Enforce `Permission.ManagePurchases` and `Permission.ReceiveStock` via `IAuthorizationService.RequireAuthenticatedUserIdAsync` (live DB user/role check).
3. Begin `PendingOperationTracker.Shared.BeginOperation(...)`, open `MySqlConnection`, begin `MySqlTransaction`.
4. Lock and verify `suppliers.is_active = 1` (`IsSupplierActiveForUpdateAsync`).
5. For each line, lock and verify `medicines.is_active = 1` (`IsMedicineActiveForUpdateAsync`).
6. Generate/validate unique `purchase_number` and insert `purchases` header -> `purchaseId`.
7. For each line:
   - Insert `purchase_items` -> `purchaseItemId`.
   - Call `IInventoryStockService.ReceivePurchaseBatchAsync(connection, transaction, BatchIntakeRequest, ct)` -> creates `medicine_batches` and appends `PURCHASE_IN` to `stock_movements`.
8. Commit `MySqlTransaction` only after all lines succeed; roll back on any validation, concurrency, or SQL failure.

## 14. Financial Calculation Rules

- Currency is fixed to **LKR** (`DECIMAL(12,2)`, max `9,999,999,999.99m`) using C# `decimal` exclusively.
- Unit prices (`UnitPurchasePrice`, `UnitSellingPrice`) are normalized via `decimal.Round(value, 2, MidpointRounding.AwayFromZero)` **before** computing line totals so `purchase_items.unit_purchase_price`, `purchase_items.line_total`, and `medicine_batches.purchase_price` stay identical.
- `LineTotal = decimal.Round(Quantity * normalizedUnitPurchasePrice, 2, MidpointRounding.AwayFromZero)`.
- `SubtotalAmount = sum(LineTotal)`.
- `0.00m <= DiscountAmount <= SubtotalAmount`.
- `TotalAmount = SubtotalAmount - DiscountAmount`.
- Tax, shipping, and additional charges are **not supported** by the `purchases` schema.

## 15. Duplicate Receiving Prevention

- **UI/VM Layer:** Disable submit command while `IsBusy` (`AsyncRelayCommand`), prevent duplicate `(MedicineId, BatchNumber)` rows in the draft grid, and retain a generated submission `PurchaseNumber` across retries of the same form submission.
- **Database Layer (Authoritative Concurrency Guard):** Enforced by `uq_purchases_number`, `uq_purchase_items_line (purchase_id, medicine_id, batch_number)`, `uq_medicine_batches_med_batch (medicine_id, batch_number)`, and `uq_medicine_batches_purchase_item (purchase_item_id)`.
- Application pre-checks (`ExistsByPurchaseNumberAsync`, `ExistsByMedicineAndBatchNumberAsync`) improve UX only; uniqueness constraints remain the concurrency-safe authority.

## 16. Exception Handling Strategy (`PurchasingExceptionHelper` — Implemented)

Translates `MySqlException` (and `TimeoutException`) without leaking SQL, credentials, or connection strings:
- `1062` (`DuplicateKeyEntry`): specific messages for `uq_suppliers_code`, `uq_suppliers_name`, `uq_purchases_number`, `uq_purchase_items_line`, `uq_medicine_batches_med_batch`, `uq_medicine_batches_purchase_item`.
- `3819`: database check constraint validation message.
- `1451` / `1452`: foreign key reference/deactivation guidance.
- `1205` / `1213`: lock wait timeout / deadlock retry guidance.
- `2002`/`2003`, `1045`, `1049`, `CommandTimeoutExpired`: clear infrastructure/connectivity guidance.
- Unexpected non-MySQL domain/cancellation exceptions are preserved untouched.

## 17. UI Integration Plan

- Preserve existing `NavigationKey.Suppliers` and `NavigationKey.Purchases` entries in `MainViewModel`, `RolePermissionMatrix`, and `NavigationViewTemplates.xaml`.
- Reuse `Resources/` (`PrimaryTealBrush`, `SurfacePanelStyle`, `PrimaryButtonStyle`, `SecondaryButtonStyle`, `StandardTextBoxStyle`, `SearchTextBoxStyle`, `StandardComboBoxStyle`, `StandardDatePickerStyle`, `StandardDataGridStyle`) and `Views/Components/` (`StatusBadge`, `EmptyStateView`, `LoadingOverlay`, `ConfirmationDialog` via `IDialogService`).
- Use `WrapPanel` toolbars and `ScrollViewer` containers so all views fit cleanly at `MinWidth="1024", MinHeight="680"` (`~740px` min content width).
- Implement `IUnsavedChangesAware` on `PurchaseEntryViewModel` so `LogoutService` warns before discarding unsaved purchase lines.

## 18. Reporting Integration Plan

- Mount `PurchaseReportsView` / `PurchaseReportsViewModel` into the reserved `"Purchasing"` slot in `Views/Reports/ReportsView.xaml` and `ViewModels/Reports/ReportsViewModel.cs` (Prompt 06), gated by `Permission.ViewPurchaseReports`.
- **Status & Aggregation Rules:**
  - Received-stock quantity and expenditure totals filter on `status = 'RECEIVED'` by default (`CANCELLED` is always excluded from received-stock totals).
  - Header-level `discount_amount` and `total_amount` are aggregated at the `purchases` header level (never summed directly across `purchase_items` joins to avoid multiplying header totals by line count).
  - Medicine-wise reports show `GrossLineExpenditureLkr` (`SUM(line_total)`) without fabricating unapproved discount allocations.
- Reuse Member 02's `ICsvExportService` and `IReportExportDialogService` (no PDF/Excel libraries).

## 19. Dashboard Integration Plan

Expose `IPurchaseSummaryService` (`PurchaseDashboardSummary`) for authorized roles holding `Permission.ViewPurchaseReports` (Administrator & Pharmacist), displaying today/month net purchase expenditure (`LKR`) and active supplier count without exposing Member 04 sales revenue or profit metrics (Prompt 07).

## 20. Testing Strategy

- **Unit Tests (`MediCarePharmacy.Tests`):** Status mapping, model defaults/nullability, DTO contracts, `PurchasingSessionAuthorizationAdapter` permission & session-invalidation behavior, `PurchasingExceptionHelper` translation, LKR calculations, and service validation using in-memory test doubles.
- **WPF Layout Smoke Tests:** Measure/arrange Purchasing views and dialogs at `740px` (`1024x680`) and `1160px` (`1440x900`).
- **Isolated Integration Tests (`medicare_pharmacy_test` only):** End-to-end atomic purchase receiving, rollback on line-2 failure, duplicate batch rejection, concurrent receiving, and `stock_movements` reconciliation (`0` variance). Never mutate shared `medicare_pharmacy`.

## 21. Known Limitations

1. **New Batch Creation Only:** `medicine_batches` enforces `UNIQUE (medicine_id, batch_number)` and `UNIQUE (purchase_item_id)`, and `ReceivePurchaseBatchAsync` always inserts a new batch row; top-ups to existing batch numbers are not supported.
2. **No Purchase Reversal / Supplier Return Movement Type:** `stock_movements.movement_type` has no `PURCHASE_CANCEL_OUT` or `SUPPLIER_RETURN_OUT` literal.
3. **No Supplier Invoice Uniqueness in SQL:** `purchases.supplier_invoice_number` is non-unique in `01_create_schema.sql`.
4. **No Tax, Shipping, or Supplier Payable Columns:** `purchases` supports only `subtotal_amount`, `discount_amount`, and `total_amount`.
5. **Member 02 Default Wiring:** `MedicinesViewModel` and `InventoryViewModel` on `dev1` still default to `DefaultDenyInventoryAuthorizationProvider`; Member 03 solves its own scope via `PurchasingSessionAuthorizationAdapter`.

## 22. Outstanding Team Approval Questions (Proposed — Not Yet Approved)

1. **Immediate Receiving vs. `PENDING` Workflow:** Whether `PurchaseService` should only record immediate `RECEIVED` purchases (per `BusinessRules.md`) or also support two-step `PENDING` -> `RECEIVED` workflows.
2. **Purchase Cancellation / Supplier Returns:** Confirm whether cancelling a `RECEIVED` purchase and supplier returns are out of scope (or limited to cancelling `PENDING` purchases only).
3. **Duplicate Supplier Invoice Number Policy:** Decide whether duplicate `(supplier_id, supplier_invoice_number)` entries should be blocked, warned, or permitted.
4. **Existing Batch Top-Up Policy:** Confirm that repeat purchases of the same medicine require a distinct batch number rather than merging into an existing batch.
5. **Shared `IInventoryAuthorizationProvider` Wiring:** Coordinate whether Member 03's session adapter pattern should also be wired into Member 02's `NavigationBootstrapper` entries.
6. **Proposed Purchase Number Format:** Proposed convention `PO-YYYY-NNNNNN` (e.g., `PO-2026-000001`), aligned with `INV-YYYY-NNNNNN` in `BusinessRules.md`, using concurrency-safe generation/retry on `uq_purchases_number`.

## 23. Development Roadmap Status (Completed)

- **Prompt 01 (Completed):** Architecture, domain models, DTOs, repository/service contracts, `PurchasingSessionAuthorizationAdapter`, and `PurchasingExceptionHelper`.
- **Prompt 02 (Completed):** Supplier Management UI & backend CRUD (`SupplierRepository`, `SupplierService`, `SupplierLookupService`, `SuppliersView`, dialogs).
- **Prompt 03 (Completed):** Purchase Entry UI, draft cart calculations (`LKR`), and validation (`PurchaseEntryView`).
- **Prompt 04 (Completed):** Atomic transactional purchasing & stock receiving (`PurchaseRepository`, `PurchaseService`, `PurchaseNumberGenerator`, `PurchaseReceiptDialog`).
- **Prompt 05 (Completed):** Purchase History, filtering, `PurchaseDetailsDialog`, and Supplier Purchase History drill-down.
- **Prompt 06 (Completed):** Supplier, Medicine & Purchase Expenditure reports, native WPF charts, and formula-safe CSV export in `ReportsView`.
- **Prompt 07 (Completed):** Dashboard `IPurchaseSummaryService` integration, permission-controlled Quick Actions, and cross-module consistency verification.
- **Prompt 08 (Completed):** Final security audit, UI responsiveness polish, database integrity verification (`PUR-INT-18`), and consolidated guide (`Docs/Member03_Final_Implementation_Guide.md`).
