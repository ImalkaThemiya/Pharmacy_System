# MediCarePharmacy — Member 03: Supplier Management Implementation Guide

**Owner:** Member 03 (Suppliers & Purchase Management)  
**Branch:** `feature/purchases` (integration target: `dev1`)  
**Prompt Scope:** Prompt 02 — Complete Supplier Management UI and Backend CRUD  
**Database Target:** `medicare_pharmacy` (`suppliers`, `purchases`, `purchase_items`, `users`)

---

## 1. Supplier Management Overview

The Supplier Management module provides end-to-end supplier administration inside `MediCarePharmacy` using MVVM, `MySqlConnector 3.0.0`, and Member 01's authentication/RBAC/session infrastructure. All supplier reads, writes, search queries, status updates, and purchase history lookups run asynchronously against MySQL with parameterized SQL and zero hardcoded credentials.

---

## 2. Implemented Features

- **Supplier Directory & Summary Cards:** Displays total, active, and inactive supplier counts sourced from MySQL alongside a sortable, read-only `DataGrid` and footer record counter.
- **Debounced Case-Insensitive Search & Status Filtering:** Searches across `supplier_code`, `supplier_name`, `contact_person`, `phone`, and `email` (with 300ms debounce, explicit `Search` command, safe `LIKE` wildcard escaping, and stale-request cancellation) combined with `All Suppliers`, `Active Suppliers`, and `Inactive Suppliers` filters.
- **Create & Edit Supplier Modal (`SupplierFormDialog`):** Single reusable form supporting `Add New Supplier` and `Edit Supplier` modes, field-level validation, Unicode and multiline address support, double-submit prevention, optimistic timestamp concurrency checking (`ExpectedUpdatedAt`), and `IUnsavedChangesAware` dirty-edit confirmation.
- **Read-Only Supplier Details & Purchase History (`SupplierDetailsDialog`):** Shows complete supplier metadata formatted with `ISettingsService.CurrentSettings.DateFormat` and a supplier-scoped purchase history table with LKR expenditure metrics.
- **Soft Activation & Deactivation:** Updates `suppliers.is_active` via `ActivateAsync` / `DeactivateAsync` with `IDialogService` confirmation prior to deactivation, preserving all historical `purchases` and `medicine_batches` records (`DELETE FROM suppliers` is never implemented).
- **Shared Supplier Lookup (`ISupplierLookupService`):** Provides `SupplierLookupService` returning minimal `SupplierLookupItem` references (`SupplierId`, `SupplierCode`, `SupplierName`) for Purchasing and approved Inventory consumers.

---

## 3. Database Schema Mapping

Mapped directly to the existing `suppliers` and `purchases` tables in `Database/01_create_schema.sql` without schema or seed modifications:

| C# Member (`Supplier`) | Type | MySQL Column | Schema Rules |
| :--- | :--- | :--- | :--- |
| `SupplierId` | `uint` | `supplier_id` | `INT UNSIGNED PK AUTO_INCREMENT` |
| `SupplierCode` | `string` | `supplier_code` | `VARCHAR(30) NOT NULL`, `uq_suppliers_code` |
| `SupplierName` | `string` | `supplier_name` | `VARCHAR(150) NOT NULL`, `uq_suppliers_name` |
| `ContactPerson` | `string?` | `contact_person` | `VARCHAR(120) NULL` |
| `Phone` | `string` | `phone` | `VARCHAR(25) NOT NULL` |
| `Email` | `string?` | `email` | `VARCHAR(150) NULL` (not unique in schema) |
| `Address` | `string?` | `address` | `VARCHAR(255) NULL` |
| `IsActive` | `bool` | `is_active` | `TINYINT(1) NOT NULL DEFAULT 1` |
| `CreatedAt` | `DateTime` | `created_at` | `TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP` |
| `UpdatedAt` | `DateTime` | `updated_at` | `TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP` |

---

## 4. Repository Methods (`Repositories/Purchasing/SupplierRepository.cs`)

Implements `ISupplierRepository` using `DatabaseConnection` and explicit column lists:

- `SearchAsync(SupplierSearchCriteria? criteria = null, CancellationToken cancellationToken = default)`
- `GetByIdAsync(uint supplierId, CancellationToken cancellationToken = default)`
- `GetByIdForUpdateAsync(MySqlConnection connection, MySqlTransaction transaction, uint supplierId, CancellationToken cancellationToken = default)`
- `ExistsByCodeAsync(string supplierCode, uint? excludeSupplierId = null, CancellationToken cancellationToken = default)`
- `ExistsByNameAsync(string supplierName, uint? excludeSupplierId = null, CancellationToken cancellationToken = default)`
- `CreateAsync(Supplier supplier, CancellationToken cancellationToken = default)` and transactional overload
- `UpdateAsync(Supplier supplier, CancellationToken cancellationToken = default)` and transactional overload
- `SetActiveStatusAsync(uint supplierId, bool isActive, CancellationToken cancellationToken = default)` and transactional overload
- `GetActiveLookupItemsAsync(string? searchTerm = null, CancellationToken cancellationToken = default)`
- `GetLookupByIdAsync(uint supplierId, CancellationToken cancellationToken = default)`
- `GetPurchaseSummaryAsync(uint supplierId, CancellationToken cancellationToken = default)`
- `GetSummaryStatisticsAsync(CancellationToken cancellationToken = default)`
- `GetPurchaseHistoryAsync(uint supplierId, CancellationToken cancellationToken = default)`

---

## 5. Service Methods (`Services/Purchasing/SupplierService.cs`)

Implements `ISupplierService`:

- `SearchAsync(SupplierSearchCriteria? criteria = null, CancellationToken cancellationToken = default)`
- `GetDetailsAsync(uint supplierId, CancellationToken cancellationToken = default)`
- `CreateAsync(SupplierCreateRequest request, CancellationToken cancellationToken = default)`
- `UpdateAsync(SupplierUpdateRequest request, CancellationToken cancellationToken = default)`
- `ActivateAsync(uint supplierId, CancellationToken cancellationToken = default)`
- `DeactivateAsync(uint supplierId, CancellationToken cancellationToken = default)`
- `GetPurchaseSummaryAsync(uint supplierId, CancellationToken cancellationToken = default)`
- `GetSummaryStatisticsAsync(CancellationToken cancellationToken = default)`
- `GetPurchaseHistoryAsync(uint supplierId, CancellationToken cancellationToken = default)`

---

## 6. Supplier Lookup Contract (`Services/Purchasing/Contracts/ISupplierLookupService.cs` & `SupplierLookupService.cs`)

Consuming modules inject `ISupplierLookupService` (`SupplierLookupService`) backed by `ISupplierRepository` and `IAuthorizationService`:

- `SearchActiveSuppliersAsync(string? searchTerm = null, CancellationToken cancellationToken = default)` — active suppliers only (`is_active = 1`).
- `GetActiveSuppliersAsync(CancellationToken cancellationToken = default)` — active suppliers only.
- `GetActiveSupplierByIdAsync(uint supplierId, CancellationToken cancellationToken = default)` — returns `SupplierLookupItem` only when `is_active = 1`.
- `GetSupplierReferenceByIdAsync(uint supplierId, CancellationToken cancellationToken = default)` — returns `SupplierLookupItem` regardless of `is_active` so historical batch/purchase records preserve inactive supplier references.

Member 02's existing `IMedicineBatchRepository.GetActiveSupplierReferencesAsync` remains untouched until coordinated team migration.

---

## 7. Validation Rules (`Services/Purchasing/SupplierInputValidator.cs`)

Shared by both `SupplierService` and `SupplierFormViewModel`:

- **Supplier Code:** Required, trimmed, non-whitespace, max `30` characters, unique (`uq_suppliers_code`). No artificial regex restriction beyond schema rules.
- **Supplier Name:** Required, trimmed, non-whitespace, max `150` characters, unique (`uq_suppliers_name`), full Unicode support.
- **Contact Person:** Optional, trimmed, empty/whitespace stored as `NULL`, max `120` characters.
- **Phone Number:** Required, trimmed, `7` to `25` characters matching digits, spaces, `+`, `-`, and parentheses (supports Sri Lankan and international formats).
- **Email Address:** Optional, trimmed, empty/whitespace stored as `NULL`, max `150` characters, syntax-validated when provided, uniqueness not enforced.
- **Address:** Optional, trimmed, empty/whitespace stored as `NULL`, max `255` characters, supports multiline text and Unicode.
- **Status:** New suppliers default to `is_active = 1`.

---

## 8. Authorization Rules

Enforced in `SupplierService` and `SupplierLookupService` via `IAuthorizationService` (with live `users.is_active` / `roles.is_active` revalidation) and wrapped in `IPendingOperationTracker` (`PendingOperationTracker.Shared`) for mutations:

- **Supplier CRUD, Directory, Summary, Activation/Deactivation:** Requires `Permission.ManageSuppliers` (`Administrator`: Allow, `Pharmacist`: Allow, `Cashier`: Deny).
- **Supplier Purchase History (`GetPurchaseHistoryAsync`):** Requires both `Permission.ManageSuppliers` and `Permission.ManagePurchases` (`Administrator`: Allow, `Pharmacist`: Allow, `Cashier`: Deny).
- **Shared Supplier Lookup (`SupplierLookupService`):** Accepts `Permission.ManageSuppliers`, `Permission.ManagePurchases`, `Permission.ViewInventory`, or `Permission.ManageInventory`.

---

## 9. Navigation Integration (`Services/Navigation/NavigationBootstrapper.cs`)

Updated only the `NavigationKey.Suppliers` registration to instantiate `SuppliersViewModel` with `SupplierService`, `AuthorizationService.Shared`, `DialogService`, `SupplierDialogService`, and `SettingsService.Shared`. Existing `NavigationViewTemplates.xaml` mapping (`SuppliersViewModel` -> `SuppliersView`) and sidebar items remain intact.

---

## 10. UI Structure

- `Views/Purchasing/SuppliersView.xaml`: Three summary cards (`Total`, `Active`, `Inactive`), responsive `WrapPanel` search/filter/action toolbar, retry-enabled error banner, success banner, read-only `StandardDataGridStyle` table with `StatusBadge` and row actions (`View`, `Edit`, `Deactivate` / `Reactivate`), context-sensitive `EmptyStateView`, footer record count, and `LoadingOverlay`.
- `Views/Purchasing/Dialogs/SupplierFormDialog.xaml`: Shared modal form for `Add New Supplier` and `Edit Supplier` with field validation messages, `LoadingOverlay`, and unsaved-change confirmation on cancel/close.
- `Views/Purchasing/Dialogs/SupplierDetailsDialog.xaml`: Read-only supplier profile and purchase history modal using `ISettingsService.CurrentSettings.DateFormat` and `LKR` currency formatting.

---

## 11. Activation and Deactivation Behavior

- Deactivation confirms via `IDialogService.Confirm` (`"Deactivate Supplier?"` -> `"Deactivate"` / `"Cancel"`), sets `is_active = 0`, excludes the supplier from active `ISupplierLookupService` dropdowns, preserves all historical `purchases` and `medicine_batches`, and never blocks deactivation due to existing purchases.
- Inactive suppliers display a `Reactivate` action (`ActivateAsync`) to restore `is_active = 1`.

---

## 12. Supplier Purchase History

- `SupplierRepository.GetPurchaseHistoryAsync` queries `purchases` joined with `suppliers`, `users`, and aggregated `purchase_items` filtered by `supplier_id`.
- `SupplierRepository.GetPurchaseSummaryAsync` computes `TotalPurchaseCount`, `ReceivedPurchaseCount`, `TotalExpenditureLkr`, and `LastPurchaseDate`.
- **Status Treatment:** Only `RECEIVED` purchases count toward `ReceivedPurchaseCount`, `TotalExpenditureLkr`, and `LastPurchaseDate`. `PENDING` and `CANCELLED` purchases appear in the history table and `TotalPurchaseCount` but are strictly excluded from received expenditure.
- When no purchases exist, `SupplierDetailsDialog` displays: `"No purchase history available for this supplier."`.

---

## 13. Error-Handling Strategy

`SupplierRepository` and `SupplierService` translate `MySqlException` and `TimeoutException` through `PurchasingExceptionHelper`, turning duplicate constraints (`uq_suppliers_code`, `uq_suppliers_name`), connectivity failures, timeouts, and check/FK errors into safe user-facing `InvalidOperationException` messages without exposing SQL or credentials. Validation errors raise `SupplierValidationException` (deriving from `InvalidOperationException`) to populate field-level indicators in `SupplierFormDialog`.

---

## 14. Testing Instructions

```powershell
# Build entire solution
dotnet build MediCarePharmacy.slnx

# Run Member 01, 02, and 03 unit + WPF layout smoke tests (no DB required)
dotnet run --project MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj

# Run isolated MySQL integration tests against medicare_pharmacy_test (requires local MySQL + MEDICARE_DB_PASSWORD)
dotnet run --project MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj -- --integration
```

---

## 15. Actual Test Results

- **Solution Build (`MediCarePharmacy.slnx`):** Passed (`0 Warning(s)`, `0 Error(s)`).
- **Unit & WPF Smoke Test Run (`MediCarePharmacy.Tests`):**
  - Member 01 suite: `43 passed, 0 failed, 43 total`.
  - Member 02 suite + WPF layout smoke tests (`UI-01`, `UI-02`, `UI-03`): `11 passed, 0 failed, 11 total executed`.
  - Member 03 suite (`PURCH-01`..`PURCH-05`, `SUP-01`..`SUP-08`): `13 passed, 0 failed, 13 total executed`.
- **Isolated MySQL Integration Tests (`--integration` against `medicare_pharmacy_test`):** Not executed to completion in the sandboxed environment (`MySqlConnector.MySqlException: Connect Timeout expired` because sandbox blocks localhost MySQL access). Execute `--integration` locally with MySQL Server running and `MEDICARE_DB_PASSWORD` configured.

---

## 16. Known Limitations

1. Detailed `PurchaseDetailsDialog` navigation from rows inside `SupplierDetailsDialog` is not wired yet (deferred to Prompt 05 when Purchase Details is implemented).
2. `NavigationKey.Purchases` remains on its Prompt 01 placeholder until Prompt 03/04.
3. Optimistic concurrency uses `suppliers.updated_at` (`TIMESTAMP` 1-second resolution) because adding dedicated row-version columns to `01_create_schema.sql` is prohibited.

---

## 17. Future Integration with Purchase Management

- **Prompt 03 (Purchase Entry UI):** Inject `ISupplierLookupService` into the Purchase Entry ViewModel to populate active supplier selection (`GetActiveSuppliersAsync` / `SearchActiveSuppliersAsync`), ensuring deactivated suppliers cannot be selected for new purchases.
- **Prompt 04 (Transactional Purchase Receiving):** Reuse `ISupplierRepository.GetByIdForUpdateAsync` / `IPurchaseRepository.IsSupplierActiveForUpdateAsync` inside `PurchaseService` transactions to lock and re-verify `is_active = 1` before committing.
- **Prompt 05 (Purchase History & Details):** Connect row selection / view actions in `SupplierDetailsDialog` to the full `PurchaseDetailsDialog`.
