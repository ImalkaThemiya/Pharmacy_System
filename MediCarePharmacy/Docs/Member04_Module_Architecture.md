# MediCarePharmacy — Member 04: Sales, Billing & Financial Management Architecture

**Owner:** Member 04  
**Development Branch:** `feature/sales` (branched from `dev1`, containing integrated Members 01, 02 & 03)  
**Database Tables Owned:** `customers`, `sales`, `sale_items`, `payments`  
**Cross-Module Tables / Contracts Consumed:** `medicines` (`IMedicineLookupService`), `medicine_batches` & `stock_movements` (`IInventoryStockService`), `users` & `roles` (`IAuthorizationService`, `ISessionService`), `ApplicationSettings` (`ISettingsService`), `ICsvExportService` & `IReportExportDialogService`

> **Status Note (Prompt 01 Foundation):** This document establishes the Member 04 architecture and clearly separates **Implemented Foundation** (models, enums, DTOs, repository/service/policy contracts, `SalesCalculationService`, `SalesValidationHelper`, `SalesExceptionHelper`, and unit tests) from **Planned Implementations** (concrete MySQL repositories, transaction services, WPF views/dialogs, reports, and dashboard wiring to be built in subsequent phases).

---

## 1. Module Responsibilities

Member 04 delivers the complete **Sales, Billing & Financial Management** subsystem for `MediCarePharmacy` (`LKR` currency, `medicare_pharmacy` MySQL database):

- **Customer Management (`NavigationKey.Customers`):** Search, active/inactive filtering, create, edit, soft activation/deactivation (`is_active`), phone uniqueness (`uq_customers_phone`), active customer lookup for POS, and customer sales history. Walk-in customers use `sales.customer_id = NULL` (never a fabricated customer row).
- **Point of Sale & Billing (`NavigationKey.SalesPos`):** Active medicine search/barcode scan (`IMedicineLookupService`), prescription-required (`Rx`) flagging & policy gate, non-mutating FEFO cart preview (`PlanFefoAllocationAsync`), exact LKR item/invoice discounts, single or split payment settlements (`CASH`, `CARD`, `BANK_TRANSFER`, `MOBILE_PAYMENT`), cash change calculation, atomic checkout with FEFO stock deduction (`DeductStockFefoAsync`), printable invoice generation (`FlowDocument` + `PrintDialog`), sales history, and Administrator-only full-sale voiding.
- **Financial & Sales Reporting (`Reports -> Financial` & Dashboard):** Administrator-only store-wide revenue, payment collections, historical COGS, and Gross Profit reports (`Permission.ViewFinancialReports`) with CSV export, cleanly separated from Cashier-safe own-shift summaries (`Permission.ProcessSales`, excluding COGS/gross profit and other cashiers' sales).

---

## 2. Folder Architecture

### Implemented in Prompt 01 (Foundation)
```text
MediCarePharmacy/
├── Models/Sales/
│   ├── SalesEnums.cs                # SaleStatus, PaymentMethod, PaymentStatus + explicit SQL ENUM mappers
│   ├── Customer.cs                  # 1:1 customers entity + NormalizeOptionalText
│   ├── Sale.cs                      # 1:1 sales header entity
│   ├── SaleItem.cs                  # 1:1 sale_items entity (batch_id 3NF, no medicine_id column)
│   ├── Payment.cs                   # 1:1 payments entity (multi-payment capable, no PAN/CVV)
│   └── SalesDtos.cs                 # Customer, POS, Invoice, Calculation, Validation, Report & Dashboard DTOs
├── Repositories/Sales/
│   ├── ICustomerRepository.cs
│   ├── ISaleRepository.cs
│   └── ISalesReportRepository.cs
├── Services/Sales/
│   ├── Contracts/
│   │   ├── ICustomerLookupService.cs
│   │   ├── ISalesDashboardService.cs
│   │   ├── ICashierDiscountPolicy.cs         # + DefaultRestrictedCashierDiscountPolicy (fail-closed)
│   │   └── IPrescriptionVerificationPolicy.cs # + DefaultDenyPrescriptionVerificationPolicy (fail-closed)
│   ├── ICustomerService.cs
│   ├── ISaleService.cs
│   ├── ISalesCalculationService.cs
│   ├── SalesCalculationService.cs            # Pure decimal LKR engine & FEFO discount reconciler
│   ├── ISalesReportService.cs
│   ├── SalesValidationHelper.cs              # Customer, cart, discount, payment, PAN guard & void validation
│   └── SalesExceptionHelper.cs               # Safe MySQL error translator (no SQL/credential leaks)
└── Docs/
    └── Member04_Module_Architecture.md
```

### Preserved Placeholders & Planned Concrete Implementations
- **Preserved Placeholders:** `Views/Sales/SalesPosView.xaml`, `Views/Sales/CustomersView.xaml`, `ViewModels/Sales/SalesPosViewModel.cs`, `ViewModels/Sales/CustomersViewModel.cs`, `ReportsView` (`Financial` slot), and `DashboardView` (`Today's Sales`, `Sales Overview`, `Recent Transactions`).
- **Planned (Prompts 02–08):** Concrete `CustomerRepository`, `CustomerService`, `CustomerLookupService`, `SaleRepository`, `SaleService`, `InvoiceNumberGenerator`, `SalesReportRepository`, `SalesReportService`, `SalesReportCsvFormatter`, `SalesDashboardService`, WPF Views/SubViews/Dialogs, and isolated MySQL integration tests.

---

## 3. Domain Models & Database Mappings (`01_create_schema.sql`)

### `Customer` (`Models/Sales/Customer.cs` -> `customers`)
| C# Property | Type | MySQL Column | Constraints / Rules |
| :--- | :--- | :--- | :--- |
| `CustomerId` | `uint` | `customer_id` | `PK AUTO_INCREMENT` |
| `FullName` | `string` | `full_name` | `VARCHAR(120) NOT NULL`, non-blank |
| `Phone` | `string?` | `phone` | `VARCHAR(25) NULL`, **`UQ (uq_customers_phone)`**; blank normalized to `NULL` |
| `Email` | `string?` | `email` | `VARCHAR(150) NULL` (non-unique) |
| `Address` | `string?` | `address` | `VARCHAR(255) NULL` |
| `IsActive` | `bool` | `is_active` | `TINYINT(1)` default `1` (soft deactivation only) |
| `CreatedAt` / `UpdatedAt` | `DateTime` | `created_at` / `updated_at` | Server timestamps |

### `Sale` (`Models/Sales/Sale.cs` -> `sales`)
| C# Property | Type | MySQL Column | Constraints / Rules |
| :--- | :--- | :--- | :--- |
| `SaleId` | `uint` | `sale_id` | `PK AUTO_INCREMENT` |
| `InvoiceNumber` | `string` | `invoice_number` | `VARCHAR(40) NOT NULL`, `UQ (uq_sales_invoice_number)` |
| `CashierUserId` | `uint` | `cashier_user_id` | `FK -> users.user_id` (`RESTRICT`); always from `IAuthorizationService` |
| `CustomerId` | `uint?` | `customer_id` | `FK -> customers.customer_id` (`RESTRICT`); `NULL` = walk-in customer |
| `SaleDate` | `DateTime` | `sale_date` | `DATETIME NOT NULL` |
| `SubtotalAmount` | `decimal` | `subtotal_amount` | `DECIMAL(12,2) >= 0.00` (sum of `sale_items.line_total`) |
| `DiscountAmount` | `decimal` | `discount_amount` | `DECIMAL(12,2)`, `0.00 <= discount <= subtotal` |
| `TotalAmount` | `decimal` | `total_amount` | `DECIMAL(12,2)`, `subtotal - discount` |
| `Status` | `SaleStatus` | `status` | `ENUM('COMPLETED','VOIDED')` via `SalesEnumMapper` |
| `Notes` | `string?` | `notes` | `VARCHAR(500) NULL` |
| `CreatedAt` / `UpdatedAt` | `DateTime` | `created_at` / `updated_at` | Server timestamps |

### `SaleItem` (`Models/Sales/SaleItem.cs` -> `sale_items`)
| C# Property | Type | MySQL Column | Constraints / Rules |
| :--- | :--- | :--- | :--- |
| `SaleItemId` | `uint` | `sale_item_id` | `PK AUTO_INCREMENT` |
| `SaleId` | `uint` | `sale_id` | `FK -> sales.sale_id` (`RESTRICT`) |
| `BatchId` | `uint` | `batch_id` | `FK -> medicine_batches.batch_id` (`RESTRICT`), **`UQ (sale_id, batch_id)`**; no `medicine_id` column (3NF) |
| `Quantity` | `int` | `quantity` | `INT UNSIGNED > 0` |
| `UnitPurchasePrice` | `decimal` | `unit_purchase_price` | Historical batch acquisition cost (`DECIMAL(12,2) >= 0.00`) |
| `UnitSellingPrice` | `decimal` | `unit_selling_price` | Historical batch selling price (`DECIMAL(12,2) >= 0.00`) |
| `DiscountAmount` | `decimal` | `discount_amount` | Line-level discount (`DECIMAL(12,2) >= 0.00`) |
| `LineTotal` | `decimal` | `line_total` | `(quantity * unit_selling_price) - discount_amount` (`>= 0.00`) |
| `CreatedAt` | `DateTime` | `created_at` | Server timestamp |

### `Payment` (`Models/Sales/Payment.cs` -> `payments`)
| C# Property | Type | MySQL Column | Constraints / Rules |
| :--- | :--- | :--- | :--- |
| `PaymentId` | `uint` | `payment_id` | `PK AUTO_INCREMENT` |
| `SaleId` | `uint` | `sale_id` | `FK -> sales.sale_id` (`RESTRICT`), indexed (non-unique -> supports split payments) |
| `PaymentMethod` | `PaymentMethod` | `payment_method` | `ENUM('CASH','CARD','BANK_TRANSFER','MOBILE_PAYMENT')` |
| `AmountDue` | `decimal` | `amount_due` | `DECIMAL(12,2) >= 0.00` |
| `AmountPaid` | `decimal` | `amount_paid` | `DECIMAL(12,2) >= amount_due` (no credit/unpaid sales) |
| `ChangeAmount` | `decimal` | `change_amount` | `amount_paid - amount_due`; `0.00` for all non-cash methods |
| `ReferenceNumber` | `string?` | `reference_number` | `VARCHAR(80) NULL`; receipt/approval code only (never PAN/CVV/PIN) |
| `PaymentStatus` | `PaymentStatus` | `payment_status` | `ENUM('PAID','REFUNDED')` |
| `PaymentDate` | `DateTime` | `payment_date` | `DATETIME NOT NULL` |
| `ReceivedByUserId` | `uint` | `received_by_user_id` | `FK -> users.user_id` (`RESTRICT`) |

---

## 4. Repository & Service Contracts

- **Repositories (`Repositories/Sales/` — internal to Services, never exposed directly to ViewModels):**
  - `ICustomerRepository`: CRUD, soft activation/deactivation, transactional `GetByIdForUpdateAsync`, `ExistsByPhoneAsync`, active lookup, customer sales summary.
  - `ISaleRepository`: Transaction-aware `CreateSaleHeaderAsync`, `UpdateSaleHeaderTotalsAsync`, `CreateSaleItemAsync`, `CreatePaymentAsync`, `LockSaleForUpdateAsync`, `UpdateSaleStatusToVoidedAsync`, `UpdatePaymentsStatusToRefundedAsync`, `ExistsByInvoiceNumberAsync` (standalone & transactional), plus history/detail reads.
  - `ISalesReportRepository`: Read-only aggregations (`GetFinancialSummaryAsync`, `GetPeriodBreakdownAsync`, `GetMedicineSalesReportAsync`, `GetCashierSalesReportAsync`, `GetPaymentMethodSummaryAsync`, `GetAdminDashboardSummaryAsync`, `GetCashierShiftSummaryAsync`).
- **Services (`Services/Sales/`):**
  - `ICustomerService` & `ICustomerLookupService`
  - `ISaleService` (FEFO cart preview, atomic checkout, uncertain-commit verification, Admin void, history, invoice snapshot)
  - `ISalesCalculationService` (`SalesCalculationService` — implemented)
  - `ISalesReportService` & `ISalesDashboardService` (explicitly separate Admin-only store-wide financial/profit APIs from Cashier-safe own-shift APIs)
  - Policy contracts: `ICashierDiscountPolicy` (`DefaultRestrictedCashierDiscountPolicy`) and `IPrescriptionVerificationPolicy` (`DefaultDenyPrescriptionVerificationPolicy`).

---

## 5. Financial Calculation Formulas (`SalesCalculationService`)

All arithmetic uses C# `decimal`, `MidpointRounding.AwayFromZero` (2 decimal places), `LKR`, and MySQL `DECIMAL(12,2)` ceiling (`9,999,999,999.99m`):

- **Gross Item Amount:** `Quantity * NormalizeMoney(UnitSellingPrice)`
- **Item Line Total:** `GrossItemAmount - NormalizeMoney(ItemDiscountAmount)` (`>= 0.00`)
- **Multi-Batch FEFO Discount Reconciliation:** `AllocateItemDiscountAcrossSlices` distributes a medicine-level item discount across FEFO batch slices in integer cents (`0.01 LKR`) using proportional floor shares + largest-remainder tie-breaking (earliest FEFO slice first), guaranteeing `SUM(sliceDiscounts) == normalizedItemDiscount` with zero rounding drift and `0 <= sliceDiscount <= sliceGross`.
- **Invoice Subtotal:** `SUM(sale_items.line_total)` across all batch slices
- **Final Invoice Total:** `Subtotal - InvoiceDiscountAmount` (`0.00 <= InvoiceDiscount <= Subtotal`)
- **Payment Change:** `AmountPaid - AmountDue` (`>= 0.00`; must be `0.00` for `CARD`, `BANK_TRANSFER`, `MOBILE_PAYMENT`)
- **Split Payment Reconciliation:** `SUM(payments.AmountDue) == FinalInvoiceTotal`
- **Historical COGS:** `SUM(Quantity * HistoricalUnitPurchasePrice)`
- **Gross Profit:** `FinalSalesRevenue - HistoricalCOGS` (may be negative when discounts sell below cost; **Net Profit is never calculated** because operating expenses are not stored in the schema).

---

## 6. Member 01 Integration (Authentication, RBAC, Session & Settings)

- **Consumed Contracts:** `IAuthorizationService` (`AuthorizationService.Shared`), `ISessionService` (`SessionService.Shared`), `ISettingsService` (`SettingsService.Shared`), `IPendingOperationTracker` (`PendingOperationTracker.Shared`), `IUnsavedChangesAware`, `IDialogService`.
- **Enforced Permissions (`RolePermissionMatrix`):**
  - `Permission.ManageCustomers`: Administrator, Pharmacist, Cashier
  - `Permission.ProcessSales` & `Permission.ManagePayments`: Administrator, Pharmacist, Cashier
  - `Permission.ViewFinancialReports`: **Administrator ONLY** (Pharmacist and Cashier denied)
  - **Void Sale / Refund:** **Administrator ONLY** (`IsInRole(SystemRole.Administrator)` + live `RequireAuthenticatedUserIdAsync`)
- **Operator Attribution:** Services always call `await _authorizationService.RequireAuthenticatedUserIdAsync(permission, ct)` to populate `sales.cashier_user_id`, `payments.received_by_user_id`, and `stock_movements.performed_by_user_id` (via Member 02). UI-supplied user IDs are never accepted.
- **Workstation Settings (`ApplicationSettings`):** Reuse `PharmacyName`, `PharmacyAddress`, `PharmacyPhone`, `PharmacyEmail`, `DateFormat`, `DefaultExportDirectory`, and `FixedCurrencyCode` (`"LKR"`) for invoices and report exports.

---

## 7. Member 02 Integration (Inventory, FEFO & Stock Ledger)

Verified existing signatures consumed directly without duplicating SQL or stock tables:

- **`IMedicineLookupService` (`MedicineService`):**
  - `Task<IReadOnlyList<MedicineLookupItem>> SearchActiveMedicinesAsync(string? searchTerm = null, uint? categoryId = null, CancellationToken cancellationToken = default)`
  - `Task<MedicineLookupItem?> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default)`
- **`IInventoryStockService` (`InventoryStockService`):**
  - `Task<int> GetSellableStockAsync(uint medicineId, CancellationToken cancellationToken = default)`
  - `Task<IReadOnlyList<BatchInventoryItem>> GetSellableBatchesFefoAsync(uint medicineId, CancellationToken cancellationToken = default)`
  - `Task<IReadOnlyList<FefoBatchAllocation>> PlanFefoAllocationAsync(uint medicineId, int requestedQuantity, CancellationToken cancellationToken = default)` *(non-mutating preview)*
  - `Task<IReadOnlyList<FefoBatchAllocation>> DeductStockFefoAsync(MySqlConnection connection, MySqlTransaction transaction, uint medicineId, int requestedQuantity, uint saleId, uint performedByUserId, CancellationToken cancellationToken = default)` *(authoritative `FOR UPDATE` deduction + `SALE_OUT`)*
  - `Task RestoreStockForVoidedSaleAsync(MySqlConnection connection, MySqlTransaction transaction, uint batchId, int quantity, uint saleId, uint performedByUserId, string reason, CancellationToken cancellationToken = default)` *(authorized void `RETURN_IN`)*
- **`ICsvExportService` & `IReportExportDialogService`:** Reused for financial report CSV exports (with spreadsheet formula neutralization).
- **Preview vs. Authoritative Deduction:** `PlanFefoAllocationAsync` reads unlocked batches for live cart UI previews only. `DeductStockFefoAsync` acquires InnoDB `FOR UPDATE` row locks inside the checkout transaction and returns authoritative batch slices and prices. If locked prices/totals differ from the cart preview (`ExpectedTotalAmountLkr`), checkout rolls back and prompts the operator to review the refreshed cart before confirming payment.

---

## 8. Member 03 Integration (Purchased Batches & Acquisition Cost)

- Purchases recorded via Member 03's `PurchaseService.RecordAndReceivePurchaseAsync` delegate batch creation to Member 02's `ReceivePurchaseBatchAsync`, creating active, unexpired `medicine_batches` rows with normalized `DECIMAL(12,2)` `purchase_price` and `selling_price`.
- Newly received batches immediately enter `GetSellableBatchesFefoAsync` / `DeductStockFefoAsync`.
- Member 04 snapshots `FefoBatchAllocation.UnitPurchasePrice` into `sale_items.unit_purchase_price` at checkout so future purchases or selling-price updates never distort historical COGS or gross profit.

---

## 9. Planned Atomic Sales Transaction Workflow

1. Enforce `Permission.ProcessSales` and `Permission.ManagePayments` via `IAuthorizationService.RequireAuthenticatedUserIdAsync` (live DB user/role revalidation).
2. Validate cart items, discounts (`ICashierDiscountPolicy`), payment entries (`SalesValidationHelper`), notes, and prescription policy (`IPrescriptionVerificationPolicy`).
3. Register transaction in `IPendingOperationTracker.BeginOperation(...)`.
4. Open one `MySqlConnection` and begin one `MySqlTransaction` (`IsolationLevel.ReadCommitted`).
5. If `CustomerId` is provided, lock and verify `customers.is_active = 1` via `ICustomerRepository.GetByIdForUpdateAsync`.
6. Aggregate any duplicate cart rows by `MedicineId` (preserving `uq_sale_items_sale_batch`) and sort distinct `MedicineId`s **ascending** (deterministic lock ordering prevents InnoDB deadlocks).
7. Generate or reuse a stable submission-scoped `InvoiceNumber` (collision-resistant format fitting `VARCHAR(40)`, never `MAX(sale_id) + 1`), checking idempotent retries via `ExistsByInvoiceNumberAsync`.
8. Insert `sales` header (`0.00 / 0.00 / 0.00`, `COMPLETED`, uncommitted) to obtain `sale_id`.
9. For each sorted `MedicineId`, call Member 02's `IInventoryStockService.DeductStockFefoAsync(connection, transaction, medicineId, totalQty, saleId, cashierUserId, ct)`.
10. Recalculate authoritative line totals, reconciled batch-slice discounts, subtotal, invoice discount, and grand total using the **locked** `FefoBatchAllocation` prices via `SalesCalculationService`.
11. If `ExpectedTotalAmountLkr` was provided and differs from the authoritative locked total (concurrent price/batch change), roll back and instruct the operator to review the updated cart before payment.
12. Insert one `sale_items` row per locked batch slice preserving historical `unit_purchase_price` and `unit_selling_price`.
13. Update `sales` header with authoritative `subtotal_amount`, `discount_amount`, and `total_amount`.
14. Revalidate payment settlement against the authoritative grand total and insert `payments` row(s) (`PAID`, `received_by_user_id = cashierUserId`).
15. Commit only after every step succeeds; on any error run bounded rollback (`5s` timeout) and reconcile uncertain commit faults using `VerifySubmittedSaleAsync(invoiceNumber)`.

---

## 10. Planned Administrator-Only Sale Void & Refund Workflow

- **Authorization:** Strictly `Administrator` (`IsInRole(SystemRole.Administrator)` + live `RequireAuthenticatedUserIdAsync`).
- **Audit Preservation:** Original `sales`, `sale_items`, and `payments` rows are **never deleted**. Inside a single `MySqlTransaction`:
  1. Lock `sales` row (`LockSaleForUpdateAsync`) and reject if `status == Voided` (prevents duplicate voiding and double stock restoration).
  2. Update `sales.status = 'VOIDED'` (appending audit reason/actor note) and `payments.payment_status = 'REFUNDED'`.
  3. **Stock Restoration Safeguard:** Dispensed medicines are **not** automatically returned to sellable inventory on void. `IInventoryStockService.RestoreStockForVoidedSaleAsync` (`RETURN_IN`) may only be invoked when an approved return policy and physical stock verification condition (`RestoreVerifiedStockToInventory`) are explicitly satisfied.
- **Refund Clarification:** Marking `payments.payment_status = 'REFUNDED'` records an internal accounting/audit status only—it does **not** transmit funds through an external card/bank/mobile payment gateway.
- **Unsupported Schema Features:** Partial item returns, customer store credit / credit sales, and external payment gateway processing are outside the current database schema.

---

## 11. Security Requirements & Controls

- Service-layer RBAC + live user/role revalidation via Member 01's `IAuthorizationService` (no UI-only checks, no admin bypasses).
- 100% parameterized `MySqlCommand` queries; safe error translation via `SalesExceptionHelper`.
- Zero hardcoded credentials; reuse `DatabaseConnection` (`MEDICARE_DB_PASSWORD`).
- Defensive PAN guard in `SalesValidationHelper.LooksLikeRawCardNumber` blocks accidental entry of 13–19 digit payment card numbers in `payments.reference_number`; CVV/PIN fields are never collected.
- Fail-closed defaults on both `DefaultRestrictedCashierDiscountPolicy` and `DefaultDenyPrescriptionVerificationPolicy`.

---

## 12. Outstanding Policy Decisions (Team Approval Required)

1. **Cashier Discount Cap (`BusinessRules.md`):** `ApplicationSettings` currently has no cashier discount cap property. Until approved, `DefaultRestrictedCashierDiscountPolicy` denies discretionary Cashier discounts (`> LKR 0.00`).
2. **Prescription-Required (`Rx`) Checkout Workflow:** `medicines.requires_prescription = 1` exists, but `sales` has no prescription/prescriber columns. Until the team approves a clinical verification workflow (e.g., Pharmacist override or verified Rx reference format), `DefaultDenyPrescriptionVerificationPolicy` blocks checkout of `Rx` medicines rather than accepting an unverified cashier checkbox.
3. **Voided Sale Physical Stock Return Policy:** Confirm under what pharmacy verification rules an Administrator may opt to return unopened, unexpired dispensed items back into `medicine_batches` (`RETURN_IN`) vs. recording a financial void without restocking.
4. **Invoice Number Format:** Proposed collision-resistant format `INV-YYYYMMDD-XXXXXXXXXX` (fitting `VARCHAR(40)`, matching Member 03's concurrency-safe `PO-YYYYMMDD-XXXXXXXXXX` strategy without unsafe `MAX(sale_id) + 1`).

---

## 13. Implementation Roadmap

- **Prompt 01 (Completed):** Domain models, SQL enum mappers, DTOs, repository/service/policy contracts, `SalesCalculationService`, `SalesValidationHelper`, `SalesExceptionHelper`, unit tests, and architecture documentation.
- **Prompt 02:** Customer Management (`CustomerRepository`, `CustomerService`, `CustomerLookupService`, `CustomersView`, dialogs, unit & isolated MySQL tests).
- **Prompt 03:** POS Billing UI, active medicine search, Rx indicator, live FEFO preview, cart & payment calculator (`IUnsavedChangesAware`).
- **Prompt 04:** Atomic sales checkout (`SaleRepository`, `SaleService`, `InvoiceNumberGenerator`), `InvoiceReceiptDialog` + WPF printing, concurrency/rollback integration tests.
- **Prompt 05:** Sales History, filters, `SaleDetailsDialog` reprint, and Administrator-only void/refund workflow.
- **Prompt 06:** Financial, Payment & Gross Profit Reports (`ReportsView -> Financial`) + native charts + formula-safe CSV export.
- **Prompt 07:** Dashboard integration (Admin store-wide KPIs/trend/recent sales + Cashier own-shift summary + Quick Actions) and cross-module consistency tests.
- **Prompt 08:** Final security audit, full DB integrity & 0-variance reconciliation test, WPF layout smoke tests, and `Docs/Member04_Final_Implementation_Guide.md`.
