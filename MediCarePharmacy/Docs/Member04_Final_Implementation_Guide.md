# Member 04 — Final Implementation Guide (Sales, Billing & Financial Management)

**Application:** MediCarePharmacy Desktop Management System  
**Stack:** C# / .NET 10 / WPF & XAML / MVVM / MySQL 8.0 / MySqlConnector 3.0.0  
**Module Scope:** Customer Management, Point of Sale (POS), Transactional Checkout, Payments, Customer Invoices, Sales History & Voiding, Financial Reports (12 Reports + CSV Export), and Role-Scoped Sales Dashboard  
**Branch:** `feature/sales`

---

## 1. Module Objective

Deliver a reliable, auditable, and strictly role-scoped Sales & Financial Management subsystem for MediCarePharmacy that:
1. Manages registered pharmacy customers while natively supporting walk-in customers (`sales.customer_id = NULL`).
2. Provides a responsive Point of Sale counter with live FEFO batch previews, multi-batch selling price handling, and atomic MySQL checkout.
3. Records single and split payments (`CASH`, `CARD`, `BANK_TRANSFER`, `MOBILE_PAYMENT`), generates print-ready historical customer invoices, and supports Administrator-only full-sale voiding with audit preservation.
4. Produces accurate LKR financial analytics (Completed-Sales Revenue, Historical COGS, Gross Profit, Margins, Payment Collections, and Voided Audit Summaries) without header double-counting or unauthorized margin exposure.

---

## 2. Architecture & File Structure

```text
MediCarePharmacy/
├── Models/Sales/
│   ├── Customer.cs, Sale.cs, SaleItem.cs, Payment.cs
│   ├── SalesEnums.cs              (SaleStatus, PaymentMethod, PaymentStatus + SQL enum mappers)
│   └── SalesDtos.cs               (Customer, Checkout, History, Invoice, Financial Report & Dashboard DTOs)
├── Repositories/Sales/
│   ├── ICustomerRepository.cs, CustomerRepository.cs
│   ├── ISaleRepository.cs, SaleRepository.cs
│   └── ISalesReportRepository.cs, SalesReportRepository.cs
├── Services/Sales/
│   ├── Contracts/                 (ICustomerLookupService, ICustomerDialogService, IPosDialogService,
│   │                               ISalesDashboardService, ICashierDiscountPolicy,
│   │                               IPrescriptionVerificationPolicy, ISaleVoidReturnPolicy)
│   ├── CustomerService.cs, CustomerLookupService.cs, CustomerDialogService.cs
│   ├── SalesCalculationService.cs, SalesValidationHelper.cs, SalesExceptionHelper.cs
│   ├── InvoiceNumberGenerator.cs, InvoiceDocumentBuilder.cs
│   ├── PosCartService.cs, PosDialogService.cs
│   ├── SaleService.cs, SaleExceptions.cs
│   ├── SalesReportService.cs, SalesReportCsvFormatter.cs
│   └── SalesDashboardService.cs
├── ViewModels/Sales/
│   ├── CustomersViewModel.cs, CustomerFormViewModel.cs, CustomerDetailsViewModel.cs
│   ├── SalesPosViewModel.cs, CartItemViewModel.cs, PaymentPreviewViewModel.cs
│   ├── InvoiceReceiptViewModel.cs
│   ├── SalesHistoryViewModel.cs, SaleDetailsViewModel.cs, VoidSaleViewModel.cs
│   ├── FinancialReportsViewModel.cs
│   └── SalesDashboardWidgetViewModel.cs
└── Views/Sales/
    ├── CustomersView.xaml(.cs), SalesPosView.xaml(.cs)
    ├── SubViews/   (SalesHistoryView, FinancialReportsView, SalesDashboardWidgetView)
    └── Dialogs/    (CustomerFormDialog, CustomerDetailsDialog, PaymentPreviewDialog,
                     InvoiceReceiptDialog, SaleDetailsDialog, VoidSaleDialog)
```

---

## 3. Database Tables & Relationships Used (No Schema Changes)

| Table | Role in Member 04 | Key Constraints Respected |
|---|---|---|
| `customers` | Registered customer master records | `uq_customers_phone` (blank normalized to `NULL`); soft deactivation via `is_active` |
| `sales` | Invoice headers (`COMPLETED` / `VOIDED`) | `uq_sales_invoice_number` (`VARCHAR(40)`), nullable `customer_id` (Walk-In), `cashier_user_id` FK |
| `sale_items` | Batch-level sold lines preserving historical `unit_purchase_price` & `unit_selling_price` | `uq_sale_items_sale_batch (sale_id, batch_id)` — duplicate cart medicines merged before FEFO |
| `payments` | Single or split payment settlements (`PAID` / `REFUNDED`) | `amount_due >= 0`, `amount_paid >= amount_due`, `change_amount = amount_paid - amount_due` |
| `medicine_batches` & `stock_movements` | Read for FEFO previews; mutated **only** through Member 02 `IInventoryStockService` | Single source of truth `medicine_batches.available_quantity >= 0` |

---

## 4. Transactional Workflows

### 4.1 Atomic POS Checkout (`SaleService.ProcessSaleAsync`)
1. Enforce live RBAC (`Permission.ProcessSales` + `Permission.ManagePayments`) and derive `cashierUserId` from `IAuthorizationService`.
2. Acquire an `IPendingOperationTracker` handle and validate cart items, notes, payment syntax, card-PAN guard, discount policy, and Rx policy.
3. Aggregate duplicate medicine lines and sort distinct `MedicineId`s ascending to eliminate InnoDB deadlock cycles.
4. Generate or reuse submission-scoped `INV-yyyyMMdd-XXXXXXXXXX` (`InvoiceNumberGenerator`, never `MAX(sale_id) + 1`).
5. Inside one `MySqlConnection` + `MySqlTransaction` (`ReadCommitted`):
   - Lock & verify active `customer_id` if provided.
   - Insert `sales` header and retrieve `sale_id`.
   - Call Member 02 `IInventoryStockService.DeductStockFefoAsync` (`SELECT ... FOR UPDATE` + `SALE_OUT`).
   - Recalculate totals from locked batch prices; abort & roll back with `SalePriceOrAllocationChangedException` if total drifted from approved POS preview.
   - Reconcile split/single payments exactly to grand total (`SUM(amount_due) == total_amount`).
   - Insert `sale_items` (preserving historical acquisition cost & selling price), update final `sales` totals, and insert `payments`.
   - Re-verify active session immediately before `CommitAsync`; on uncertain commit faults, reconcile via `invoice_number`.
   - Roll back atomically on any failure.

### 4.2 Administrator-Only Full-Sale Void (`SaleService.VoidSaleAsync`)
1. Require live `SystemRole.Administrator` + `Permission.ViewFinancialReports` + `Permission.ProcessSales`.
2. Require mandatory void reason (`1–255` chars), explicit `RefundConfirmed = true`, and evaluate `ISaleVoidReturnPolicy`.
3. Inside one `MySqlTransaction` + `IPendingOperationTracker`: lock `sales` via `FOR UPDATE`, reject already-voided sales (preventing concurrent double voids), update `sales.status = 'VOIDED'` (preserving audit notes), mark `payments.payment_status = 'REFUNDED'`, and invoke `RestoreStockForVoidedSaleAsync` (`RETURN_IN`) **only** if policy-approved and every batch is unexpired (`expiry_date > today`).

---

## 5. Financial Formulas (LKR, `decimal`, MidpointRounding.AwayFromZero)

- **Gross Sales Before Discounts:** `SUM(sale_items.quantity * sale_items.unit_selling_price)` (`sales.status = 'COMPLETED'`).
- **Completed-Sales Revenue:** `SUM(sales.total_amount)` (`sales.status = 'COMPLETED'`; incorporates both item-level and invoice-level discounts; excludes `VOIDED`).
- **Historical COGS:** `SUM(sale_items.quantity * sale_items.unit_purchase_price)` (`sales.status = 'COMPLETED'`; immutable against later batch cost updates).
- **Gross Profit:** `Completed-Sales Revenue - Historical COGS` (**Gross Profit only** — Net Profit is intentionally excluded because operating expenses are not modeled in the schema).
- **Gross Margin %:** `0.00%` when revenue `<= 0`, else `ROUND((Gross Profit / Completed-Sales Revenue) * 100, 2)`.
- **Anti-Double-Counting SQL Pattern:** `sale_items` and `payments` are always pre-aggregated per `sale_id` in derived tables before joining to `sales`, preventing fan-out multiplication on multi-item invoices and split payments.
- **Payment Reconciliation:** Paid net collected sums `payments.amount_due` (`sales.status = 'COMPLETED' AND payments.payment_status = 'PAID'`) — cash `change_amount` is reported separately and never counted as revenue; refunded records are aggregated separately via `payment_status = 'REFUNDED'`.

---

## 6. Security Controls

- **Parameterized SQL:** 100% parameterized queries via `MySqlConnector` across `CustomerRepository`, `SaleRepository`, and `SalesReportRepository`; SQL `LIKE` wildcards (`%`, `_`, `|`) escaped cleanly.
- **No Sensitive Payment Credential Storage:** `SalesValidationHelper.LooksLikeRawCardNumber` blocks 13–19 digit card numbers from ever entering `payments.reference_number`; CVV/PIN fields do not exist.
- **Defense-in-Depth RBAC & Row-Level Scoping:** Cashiers/Pharmacists are restricted to their own `cashier_user_id` inside SQL queries and have `unit_purchase_price` redacted in `SaleService.GetSaleDetailsAsync`. Store-wide reports and CSV exports re-verify `Permission.ViewFinancialReports`.
- **CSV Formula Injection Protection:** `SalesReportCsvFormatter.SanitizeSpreadsheetText` prefixes `' ` before untrusted fields starting with `=`, `+`, `-`, `@`, `\t`, or `\r` (including after leading whitespace).
- **Session Isolation:** Logout/session switches immediately clear POS carts, sales history grids, and financial report rows.

---

## 7. Setup, Build & Coursework Viva Demo Guide

1. Ensure MySQL Server 8.0 is running on `localhost:3306` with `medicare_pharmacy` initialized from `01_create_schema.sql` and `02_seed_data.sql`.
2. Set the environment variable (never hardcode passwords):
   ```powershell
   $env:MEDICARE_DB_PASSWORD = "<your-mysql-password>"
   ```
3. Build and run automated + isolated MySQL tests:
   ```powershell
   dotnet build .\MediCarePharmacy.slnx --configuration Debug
   dotnet build .\MediCarePharmacy.slnx --configuration Release
   dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj --no-build -- --integration
   ```
4. **Suggested Viva Walkthrough:**
   - **Customers:** Add customer with blank phone (`NULL`), attempt duplicate phone rejection, search & deactivate/reactivate.
   - **POS & FEFO:** Search an active medicine spanning two batches with different selling prices -> show live multi-batch FEFO preview -> select Walk-In or registered customer -> complete a split Cash + Card checkout -> preview/print customer invoice (confirm no acquisition cost shown).
   - **Sales History & Void:** Switch to Cashier account to show row-level isolation (only own invoices, no COGS/Gross Profit, no Void button); switch to Administrator to view COGS/Gross Profit, execute a full-sale void with refund confirmation, and reprint the `VOIDED` invoice.
   - **Financial Reports & Dashboard:** Open `Reports -> Sales & Financial Reports` (Admin only), cycle through Daily/Weekly/Monthly, Payment Methods (Paid vs Refunded), Gross Profit, and Voided Summary, export CSV, and show live role-scoped Dashboard metrics.

---

## 8. Known Limitations

- Prescription verification (`DefaultDenyPrescriptionVerificationPolicy`), Cashier discount threshold (`DefaultRestrictedCashierDiscountPolicy`), and physical stock return on void (`DefaultSupervisedSaleVoidReturnPolicy`) remain fail-closed pending formal team policy approval.
- Partial returns, credit/installment sales, external payment gateway APIs, and Net Profit (operating expenses) are intentionally outside the approved database schema.
