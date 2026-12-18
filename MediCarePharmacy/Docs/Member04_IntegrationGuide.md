# Member 04 — Cross-Module Integration Guide

**Module:** Sales, POS, Billing, Customers, Payments, Invoices, Financial Reporting & Sales Dashboard  
**Owner:** Member 04 (`feature/sales`)  
**Target Integration Branch:** `dev1`

---

## 1. Purpose

This guide documents how Member 04 integrates with Members 01, 02, and 03 through shared contracts, transaction boundaries, and DI registrations in [NavigationBootstrapper.cs](file:///E:/Pharmacy_System/MediCarePharmacy/Services/Navigation/NavigationBootstrapper.cs) without duplicating services or modifying the shared MySQL schema.

---

## 2. Member 01 Integration (Authentication, RBAC, Session & Settings)

| Contract | Usage in Member 04 |
|---|---|
| `IAuthorizationService` | Live database-backed `RequireAuthenticatedUserIdAsync(Permission)` before every write, void, report query, and CSV export. Derives `sales.cashier_user_id` and `payments.received_by_user_id` strictly from the authenticated session (never from UI inputs). |
| `ISessionService` | Listens to `SessionChanged` in `SalesPosViewModel`, `SalesHistoryViewModel`, `CustomersViewModel`, and `FinancialReportsViewModel` to immediately clear active carts, customer lists, sales rows, and financial summaries on logout or session switch. Re-checks `HasValidSession()` immediately prior to `MySqlTransaction.CommitAsync`. |
| `IPendingOperationTracker` | Acquired via `BeginOperation(...)` across customer writes, atomic POS checkout, and full-sale voiding so inactivity logout cannot terminate an in-flight MySQL transaction unsafely. |
| `IUnsavedChangesAware` | Implemented by `SalesPosViewModel` (active cart warning) and `CustomerFormViewModel` (dirty form warning) so navigation/logout prompts before losing work. |
| `ISettingsService` | Reads `PharmacyName`, `PharmacyAddress`, `PharmacyPhone`, `PharmacyEmail`, `DateFormat`, and `DefaultExportDirectory` for customer invoices and CSV report exports. |

### Role Permission Enforcement Matrix (Member 04 Scope)

| Capability | Administrator | Pharmacist | Cashier | Inventory Manager | Service-Level Gate |
|---|:---:|:---:|:---:|:---:|---|
| Customer CRUD & Lookup | Allow | Allow | Allow | **Deny** | `Permission.ManageCustomers` |
| POS Checkout & Payments | Allow | Allow | Allow | **Deny** | `Permission.ProcessSales` + `Permission.ManagePayments` |
| Own-Shift Sales History & Reprint | Store-Wide | Own Only | Own Only | **Deny** | `Permission.ProcessSales` + SQL `cashier_user_id` scope |
| View Historical COGS / Gross Profit in Details | Allow | **Deny** | **Deny** | **Deny** | `Permission.ViewFinancialReports` (UI + DTO redaction) |
| Full-Sale Void & Refund Recording | Allow | **Deny** | **Deny** | **Deny** | `SystemRole.Administrator` + `Permission.ViewFinancialReports` + `Permission.ProcessSales` |
| Store-Wide Financial Reports & CSV Export | Allow | **Deny** | **Deny** | **Deny** | `Permission.ViewFinancialReports` |
| Dashboard Sales Widget | Store-Wide (Rev/GP/Trend) | Own-Shift Counter Only | Own-Shift Counter Only | **Hidden** | `ViewFinancialReports` vs `ProcessSales` |

---

## 3. Member 02 Integration (Medicines, FEFO Inventory & Ledger Reconciliation)

Member 04 **never** creates duplicate medicine repositories and **never** writes directly to `medicine_batches` or `stock_movements`.

- **POS Medicine Search & Barcode Lookup:** Consumes `IMedicineLookupService.SearchActiveMedicinesAsync`, `GetByBarcodeAsync`, and `GetByIdAsync` alongside `IMedicineCategoryRepository.GetAllAsync(includeInactive: false)`.
- **Non-Mutating FEFO Preview:** `PosCartService` invokes `IInventoryStockService.PlanFefoAllocationAsync(medicineId, qty)` and `GetSellableBatchesFefoAsync(medicineId)` to preview earliest-expiry batch allocations and multi-batch selling prices without mutating database stock.
- **Atomic Checkout Stock Deduction:** Inside `SaleService.ExecuteCheckoutTransactionAsync`, distinct medicines are sorted in deterministic ascending `MedicineId` order (preventing InnoDB cross-transaction deadlocks) and delegated to:
  ```csharp
  IReadOnlyList<FefoBatchAllocation> lockedSlices =
      await _inventoryStockService.DeductStockFefoAsync(
          scope.Connection,
          scope.Transaction,
          item.MedicineId,
          item.TotalQuantity,
          saleId,
          cashierUserId,
          cancellationToken);
  ```
  `sale_items` records the authoritative `batch_id`, `unit_purchase_price`, and `unit_selling_price` returned by Member 02 inside the same `MySqlTransaction`.
- **Policy-Gated Void Stock Restoration:** Only when an approved `ISaleVoidReturnPolicy` is configured, `RestoreVerifiedStockToInventory = true`, and every sold batch has `expiry_date > today`, `SaleService.VoidSaleAsync` invokes `IInventoryStockService.RestoreStockForVoidedSaleAsync(...)` (`RETURN_IN`) inside the void transaction.
- **Ledger Reconciliation:** Verified by `SALE-INT-09`, `SALE-INT-15`, and `FREP-INT-07` via `InventoryReportService.GetLedgerReconciliationAsync()` -> **0 variance** across `PURCHASE_IN`, `SALE_OUT`, and `RETURN_IN`.

---

## 4. Member 03 Integration (Purchases -> Inventory -> Sales Pipeline)

- Batches received via Member 03's `IPurchaseService.RecordAndReceivePurchaseAsync` immediately become eligible for Member 04's FEFO allocation according to `expiry_date ASC, batch_id ASC`.
- Purchase acquisition costs (`medicine_batches.purchase_price`) flow into `sale_items.unit_purchase_price` at checkout time, ensuring accurate historical COGS and Gross Profit in Member 04's Financial Reports even if later purchases arrive at different unit costs.
- Shared CSV export utilities (`ICsvExportService`, `IReportExportDialogService`) and native WPF horizontal bar-chart styling are reused consistently across `PurchaseReportsView` and `FinancialReportsView`.

---

## 5. Shared Shell & Navigation Contracts

- **`NavigationKey.Customers`** -> `CustomersViewModel` / `CustomersView`
- **`NavigationKey.SalesPos`** -> `SalesPosViewModel` / `SalesPosView` (hosts `POS Checkout` + `Sales History` tabs)
- **`NavigationKey.Reports`** -> `ReportsViewModel` / `ReportsView` (hosts Member 02 Inventory, Member 03 Purchasing, and Member 04 `FinancialReportsView`)
- **`NavigationKey.Dashboard`** -> `DashboardViewModel` / `DashboardView` (hosts Member 03 `PurchaseDashboardWidgetView` and Member 04 `SalesDashboardWidgetView`)
- **Exposed Member 04 Contracts for Future Extensions:**
  - `ICustomerLookupService` (`SearchActiveCustomersAsync`, `GetActiveCustomerByIdAsync`)
  - `ISaleService` (`PreviewCartAsync`, `ProcessSaleAsync`, `VerifySubmittedSaleAsync`, `VoidSaleAsync`, `SearchSalesAsync`, `GetSaleDetailsAsync`, `GetSaleInvoiceAsync`)
  - `ISalesReportService` (7 Administrator-only financial reports + `GetOwnShiftSummaryAsync`)
  - `ISalesDashboardService` (`GetAdminDashboardSummaryAsync`, `GetOwnShiftSummaryAsync`)
  - Policy Extension Points: `ICashierDiscountPolicy`, `IPrescriptionVerificationPolicy`, `ISaleVoidReturnPolicy`
