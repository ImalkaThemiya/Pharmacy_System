# Member 04 — Sales, Billing & Financial Management Test Report

**Project:** MediCarePharmacy (WPF / .NET 10 / MVVM / MySQL 8.0 / MySqlConnector 3.0.0)  
**Module Owner:** Member 04 (Sales, POS, Customers, Billing, Payments, Invoices, Financial Reports & Sales Dashboard)  
**Git Branch:** `feature/sales`  
**Test Execution Date:** 2026-12-18  
**Isolated Integration Test Database:** `medicare_pharmacy_test` (provisioned from `01_create_schema.sql` + `02_seed_data.sql` and dropped cleanly after each suite; shared `medicare_pharmacy` is strictly refused at runtime).

---

## 1. Executive Summary

| Verification Category | Passed | Failed | Blocked / Unexecuted | Status |
|---|---:|---:|---:|---|
| Solution Build — Debug (`MediCarePharmacy.slnx`) | 2 projects | 0 | 0 warnings | **PASS** |
| Solution Build — Release (`MediCarePharmacy.slnx`) | 2 projects | 0 | 0 warnings | **PASS** |
| Member 01 Regression Suite (Auth, RBAC, Admin, Session) | 43 | 0 | 0 | **PASS** |
| Member 02 Regression Suite + Shared WPF Smoke (`UI-01`..`UI-08`) | 24 | 0 | 0 | **PASS** |
| Member 03 Regression Suite (Suppliers, Purchases, Reports, Dashboard) | 61 | 0 | 0 | **PASS** |
| Member 04 Unit Tests (`SALES`, `CUST`, `POS`, `SHIST`, `FREP`, `SDASH`) | 37 | 0 | 0 | **PASS** |
| Member 04 Isolated MySQL Integration Tests (`CUST-INT`, `SALE-INT`, `FREP-INT`) | 26 | 0 | 0 | **PASS** |
| **Total Automated Tests Executed** | **191** | **0** | **0** | **PASS** |
| Manual Interactive Desktop / Physical Printer Tests (`MAN-01`..`MAN-05`) | — | — | **5 unexecuted** | **PENDING MANUAL RUN** |

> **Honesty Note:** All 191 automated tests above were actually executed and verified against live .NET 10 / WPF STA / isolated MySQL 8.0. Interactive end-user tests requiring human clicks or an OS print spooler (`MAN-01`–`MAN-05`) were **not** executed automatically and are clearly separated in Section 5.

---

## 2. Member 04 Automated Unit Test Results (37 / 37 Passed)

| Test ID | Scenario | Expected Result | Actual Result | Status |
|---|---|---|---|---|
| `SALES-01` | Enum DB round-trip (`SaleStatus`, `PaymentMethod`, `PaymentStatus`) | Exact SQL `ENUM` string mapping & error on invalid values | All values round-tripped cleanly | **PASS** |
| `SALES-02` | Multi-batch FEFO line calculation with differing batch selling prices | Exact LKR line total & proportional item discount reconciliation | Matched to `0.01` LKR | **PASS** |
| `SALES-03` | Invoice totals with both item & invoice discounts | Subtotal reflects item discounts; Grand Total deducts invoice discount | Exact decimal arithmetic | **PASS** |
| `SALES-04` | Monetary overflow & negative input guards | Throws `ArgumentOutOfRangeException` / `OverflowException` | Rejected cleanly | **PASS** |
| `SALES-05` | Payment settlement (cash change, non-cash exact, split payments) | Cash calculates change; Card/Bank/Mobile reject overpayment; split sums match total | All edge cases verified | **PASS** |
| `SALES-06` | Historical COGS & Gross Profit calculation (incl. loss margin) | `COGS = SUM(qty * unit_purchase_price)`, `GP = NetRevenue - COGS` | Exact including negative margin | **PASS** |
| `SALES-07` | Customer validation, blank phone `NULL` normalization, card-PAN guard | Blank phone -> `NULL`; 13–19 digit card numbers rejected in `reference_number` | Validated cleanly | **PASS** |
| `SALES-08` | Fail-closed Cashier discount policy, Rx policy & MySQL exception translation | Cashier discount blocked by default; Rx blocked by default; safe error text | Enforced fail-closed | **PASS** |
| `CUST-01` | Customer create/update, optional fields, blank phone `NULL`, duplicate phone | Rejects duplicate non-null phone; accepts multiple `NULL` phones | Verified | **PASS** |
| `CUST-02` | Customer RBAC (`Permission.ManageCustomers`) | Admin/Pharmacist/Cashier allowed; unauth/expired denied | Verified | **PASS** |
| `CUST-03` | Role-scoped customer sales history | Admin sees all; Cashier sees own sales only | Verified | **PASS** |
| `CUST-04` | `ICustomerLookupService` active-only filtering + RBAC | Returns only active customers; rejects unauthorized | Verified | **PASS** |
| `CUST-05` | `CustomersViewModel` search, filters, KPIs, activate/deactivate, DB retry | Updates table & KPIs; recovers from DB failure | Verified | **PASS** |
| `CUST-06` | `CustomerFormViewModel` validation & `IUnsavedChangesAware` | Tracks dirty state; preserves inputs on failure | Verified | **PASS** |
| `CUST-07` | `CustomerDetailsViewModel` formatting, empty state & role notice | Clean formatting & cashier-scope banner | Verified | **PASS** |
| `POS-01` | POS medicine search excludes inactive, expired & zero-stock medicines | Only active medicines with sellable stock shown | Verified | **PASS** |
| `POS-02` | Barcode lookup adds active sellable item & rejects invalid/inactive/expired | Exact lookup & clear feedback | Verified | **PASS** |
| `POS-03` | Cart add, duplicate merge, `+/-`, remove, clear, over-stock guard | Zero DB stock mutations during cart preview | Verified | **PASS** |
| `POS-04` | Multi-batch FEFO preview across differing prices & qty refresh | Recalculates exact multi-batch slices & LKR totals | Verified | **PASS** |
| `POS-05` | Role-aware item & invoice discounts | Admin/Pharmacist allowed; Cashier blocked by fail-closed policy | Verified | **PASS** |
| `POS-06` | Customer selector (Walk-In `NULL` default, active lookup, refresh) | Inactive customers excluded; Walk-In sets `CustomerId = null` | Verified | **PASS** |
| `POS-07` | Prescription-required (`Rx`) indicator & fail-closed checkout block | Checkout blocked cleanly with amber policy notice | Verified | **PASS** |
| `POS-08` | `PaymentPreviewViewModel` cash change, non-cash exact, PAN guard | Accurate settlement preview & PAN rejection | Verified | **PASS** |
| `POS-09` | `IUnsavedChangesAware` cart warning & automatic clear on session end | Warns on unsaved cart; clears cart on logout/user switch | Verified | **PASS** |
| `SHIST-01` | `SalesHistoryViewModel` search, filters, invalid date guard & Clear | `FromDate > ToDate` skips query; Clear resets filters | Verified | **PASS** |
| `SHIST-02` | Role scoping hides Cashier filter, Admin margins & Void button for Cashiers | Admin sees store-wide + Void; Cashier restricted | Verified | **PASS** |
| `SHIST-03` | `SaleDetailsViewModel` hides COGS/profit for Cashiers, shows for Admins | Exact LKR COGS/GP for Admin; empty/hidden for Cashier | Verified | **PASS** |
| `SHIST-04` | `InvoiceDocumentBuilder` marks VOIDED invoices & preserves historical prices | Renders red `VOIDED` banner & `Refunded` status; zero cost leakage | Verified | **PASS** |
| `SHIST-05` | `VoidSaleViewModel` mandatory reason, refund checkbox & fail-closed restock | Blocks submit without reason + refund confirmation; restock disabled | Verified | **PASS** |
| `SHIST-06` | `SalesHistoryViewModel` clears rows & totals on session end | Zero residual data after logout | Verified | **PASS** |
| `FREP-01` | `SalesReportService` enforces `Permission.ViewFinancialReports` & date check | Pharmacist/Cashier/unauth denied before SQL runs | Verified | **PASS** |
| `FREP-02` | `FinancialReportsViewModel` 12 report types, shortcuts, empty state & logout | All 12 report types, Daily/Weekly/Monthly shortcuts, zero-safe margin | Verified | **PASS** |
| `FREP-03` | `SalesReportCsvFormatter` formula injection neutralization | Neutralizes `=`, `+`, `-`, `@`, `\t`, leading whitespace triggers | Verified | **PASS** |
| `FREP-04` | CSV export uses `DefaultExportDirectory`, UTF-8 BOM, cancel & IO error handling | Writes UTF-8 BOM file; handles cancel & `IOException` | Verified | **PASS** |
| `FREP-05` | Zero-revenue safe financial DTO calculations | Zero division prevented across Avg, Margin %, COGS % | Verified | **PASS** |
| `FREP-06` | `SalesReportService.GetOwnShiftSummaryAsync` scopes to authenticated Cashier | Uses session `UserId` strictly | Verified | **PASS** |
| `SDASH-01` | `SalesDashboardService` & `SalesDashboardWidgetViewModel` Admin vs Cashier scoping | Admin sees revenue/GP/trend; Cashier denied store-wide, sees own shift | Verified | **PASS** |

---

## 3. Member 04 Isolated MySQL Integration Test Results (26 / 26 Passed)

| Test ID | Scenario | Expected Result | Actual Result | Status |
|---|---|---|---|---|
| `CUST-INT-01` | Customer CRUD, multiple `NULL` phones, search & wildcard escaping | Full persistence & SQL wildcard safety | Verified in MySQL | **PASS** |
| `CUST-INT-02` | Duplicate non-null phone & concurrent `uq_customers_phone` race | Only 1 winner; duplicate translated cleanly | Verified in MySQL | **PASS** |
| `CUST-INT-03` | Soft deactivation/reactivation, active POS lookup & walk-in `NULL` sales | Inactive excluded from POS; historical sales intact | Verified in MySQL | **PASS** |
| `CUST-INT-04` | Customer sales history & row-level Cashier isolation against MySQL | Cashier sees only own rows; Admin sees all | Verified in MySQL | **PASS** |
| `SALE-INT-01` | Single-medicine Walk-In sale atomic header, item, payment & `SALE_OUT` | Stock deducted by exact 4 units; 1 `SALE_OUT` logged | Verified in MySQL | **PASS** |
| `SALE-INT-02` | Multi-medicine registered customer + duplicate cart line merging | Respects `uq_sale_items_sale_batch`; exact totals | Verified in MySQL | **PASS** |
| `SALE-INT-03` | FEFO multi-batch sale across differing prices + split payment + discounts | Earliest batch depleted first; split Card + Cash reconciled | Verified in MySQL | **PASS** |
| `SALE-INT-04` | Expired batch exclusion & insufficient stock atomic rejection | Expired batch untouched; zero partial writes | Verified in MySQL | **PASS** |
| `SALE-INT-05` | Duplicate submission idempotency & mismatched invoice reuse rejection | Equivalent retry returns committed receipt; mismatch rejected | Verified in MySQL | **PASS** |
| `SALE-INT-06` | Rollback on concurrent price drift & rollback on payment insert failure | 0 orphaned headers/items/movements; stock restored | Verified in MySQL | **PASS** |
| `SALE-INT-07` | Concurrent checkout race on scarce stock | Prevents overselling & negative stock under InnoDB row locks | Verified in MySQL | **PASS** |
| `SALE-INT-08` | Uncertain commit reconciliation (`VerifySubmittedSaleAsync`) | Recovers committed sale or throws safe uncertain exception | Verified in MySQL | **PASS** |
| `SALE-INT-09` | Historical price preservation + Cashier cost redaction + 0-variance ledger | Old invoice retains LKR 15.00 after batch edit; 0 variance | Verified in MySQL | **PASS** |
| `SALE-INT-10` | Unauthenticated deny, Rx policy block & mid-checkout session expiry rollback | Rolled back cleanly on mid-checkout logout/timeout | Verified in MySQL | **PASS** |
| `SALE-INT-11` | Sales history combined filters, filter lookups & Cashier SQL isolation | Cashier cannot view Admin's sale; own details redact cost | Verified in MySQL | **PASS** |
| `SALE-INT-12` | Admin full-sale void (`VOIDED` + `REFUNDED`), row preservation & VOIDED reprint | Original rows kept; excluded from revenue; historical price preserved | Verified in MySQL | **PASS** |
| `SALE-INT-13` | Duplicate void, 3-way concurrent void race, Cashier/Pharmacist void denial | Exactly 1 winner; non-Admins denied; unconfirmed refund rejected | Verified in MySQL | **PASS** |
| `SALE-INT-14` | Mid-void payment-update rollback & default restock policy block | Rollback leaves `COMPLETED`/`PAID`; unapproved restock blocked | Verified in MySQL | **PASS** |
| `SALE-INT-15` | Approved return policy `RETURN_IN` (0-variance) & expired batch return block | Unexpired batch restored with 0 variance; expired batch rolled back | Verified in MySQL | **PASS** |
| `FREP-INT-01` | Anti-double-counting across 3 items + 2 split payments + invoice discount in GP | `GP = 1150 - 765 = 385.00`; immutable after batch cost edit | Verified in MySQL | **PASS** |
| `FREP-INT-02` | Inclusive `00:00:00`–`23:59:59` date boundaries & empty date range | End-date `23:59:59` included; empty range returns `0.00%` | Verified in MySQL | **PASS** |
| `FREP-INT-03` | Daily, Weekly (Mon–Sun) & Monthly period breakdowns | Exact grouping across multi-week & multi-month data | Verified in MySQL | **PASS** |
| `FREP-INT-04` | Medicine-wise, Best-Selling (`topLimit`) & Cashier-wise (incl. inactive) | Inactive historical cashier preserved; voided excluded | Verified in MySQL | **PASS** |
| `FREP-INT-05` | All 4 payment methods, split payments, cash change excluded, Paid vs Refunded | Paid `NetCollected` sums exactly to completed revenue `1,284.00` | Verified in MySQL | **PASS** |
| `FREP-INT-06` | Voided transaction audit summary & live Pharmacist/Cashier RBAC denial | Voided isolated cleanly; non-Admins denied | Verified in MySQL | **PASS** |
| `FREP-INT-07` | **Full Cross-Module Workflow (M1 Auth -> M3 Purchase -> M2 FEFO -> M4 Sale/Dashboard -> M2 Ledger)** | M3 batch consumed first by M4 FEFO; Dashboard & 0-variance ledger match | Verified in MySQL | **PASS** |

---

## 4. WPF Layout & Binding Smoke Tests (`UI-05`–`UI-08`, Executed in STA)

- `UI-05`: `CustomersView`, `NavigationKey.Customers`, `CustomerFormDialog` (Add/Edit), `CustomerDetailsDialog` (populated & empty) measured cleanly at `740×560` and `1160×760`. **PASS**
- `UI-06`: `SalesPosView`, `NavigationKey.SalesPos`, multi-batch FEFO cart item + Rx badge, `PaymentPreviewDialog`, `InvoiceReceiptDialog` & `FlowDocument` non-leak check. **PASS**
- `UI-07`: `SalesHistoryView`, `SaleDetailsDialog` (Admin margin visible & Cashier margin collapsed), `VoidSaleDialog`. **PASS**
- `UI-08`: Shared `ReportsView` hosting `FinancialReportsView` (Admin & Cashier) + `DashboardView` hosting `SalesDashboardWidgetView` (Admin & Cashier), preserving Member 02 & Member 03 modules. **PASS**

---

## 5. Manual Verification Checklist (Not Executed Automatically)

| Manual ID | Test Scenario | Status |
|---|---|---|
| `MAN-01` | Launch desktop app (`dotnet run --project .\MediCarePharmacy`), sign in as Administrator, Pharmacist, and Cashier, and inspect visual alignment at `1024×680` and maximized resolutions. | **NOT EXECUTED** |
| `MAN-02` | Physical / Microsoft Print to PDF execution from `InvoiceReceiptDialog` (verify crisp pagination, pharmacy header from Settings, and `VOIDED` banner on voided reprint). | **NOT EXECUTED** |
| `MAN-03` | Open exported Financial Report `.csv` files in Microsoft Excel to verify UTF-8 rendering and formula neutralization (`'=...`) in spreadsheet cells. | **NOT EXECUTED** |
| `MAN-04` | Keyboard-only Tab/Enter/Escape navigation across `SalesPosView`, `PaymentPreviewDialog`, `VoidSaleDialog`, and `CustomerFormDialog`. | **NOT EXECUTED** |
| `MAN-05` | Trigger inactivity timeout warning with an active POS cart to verify `IUnsavedChangesAware` prompt and clean session clearing on timeout/logout. | **NOT EXECUTED** |

---

## 6. Defects Found & Fixed During Final Review

1. **Dashboard Placeholder Gap Fixed:** `DashboardView.xaml` still contained static Member 04 placeholder panels (`"Awaiting Sales/POS module (Member 4)"`, `"Sales Overview Unavailable"`, `"No Transactions Loaded"`) and `ISalesDashboardService` had no concrete implementation. Implemented `SalesDashboardService`, `SalesDashboardWidgetViewModel`, and `SalesDashboardWidgetView`, wired live role-scoped data into `DashboardViewModel` and `DashboardView`, and verified via `SDASH-01`, `FREP-INT-07`, and `UI-08`.
2. **DI Consistency Fix in `NavigationBootstrapper.cs`:** `NavigationKey.Reports` previously instantiated `ReportsViewModel` without injecting the configured `FinancialReportsViewModel` (falling back to `AuthorizationService.Shared`). Updated `NavigationBootstrapper` to inject shared `ISalesReportService`, `ISalesDashboardService`, `FinancialReportsViewModel`, and `SalesDashboardWidgetViewModel` consistently with `authorizationService`.
3. **Service-Level Cost Redaction Hardening:** Added defense-in-depth redaction in `SaleService.GetSaleDetailsAsync` so `UnitPurchasePriceLkr` is zeroed out for roles lacking `Permission.ViewFinancialReports` even before reaching UI ViewModels.

---

## 7. Policy-Gated / Unresolved Limitations

- **Prescription Verification (`DefaultDenyPrescriptionVerificationPolicy`):** Sales of medicines where `medicines.requires_prescription = 1` remain safely blocked at both POS UI and `SaleService` until the group approves a prescription verification workflow and schema extension.
- **Cashier Discretionary Discount Cap (`DefaultRestrictedCashierDiscountPolicy`):** Administrators and Pharmacists can apply validated item/invoice discounts; Cashier discounts remain fail-closed (`0.00`) until a maximum discount threshold is approved.
- **Physical Stock Return on Void (`DefaultSupervisedSaleVoidReturnPolicy`):** Financial full-sale voids and internal `REFUNDED` payment recording work cleanly for Administrators; returning dispensed medicines to sellable inventory (`RETURN_IN`) stays disabled by default until a formal physical-return inspection policy is approved. Even under an approved policy, expired batches (`expiry_date <= today`) are strictly rejected.
- **No External Payment Gateway / No Credit Sales / No Partial Returns / No Net Profit:** Matches the approved `medicare_pharmacy` 13-table schema without unauthorized schema changes.
