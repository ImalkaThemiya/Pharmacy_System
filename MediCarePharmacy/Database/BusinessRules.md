# MediCarePharmacy — Business Rules & Requirements Analysis

This document captures the functional scope, assumptions, role permissions, inventory rules, financial rules, and data-integrity policies governing the **MediCarePharmacy** WPF application and its `medicare_pharmacy` MySQL database.

---

## 1. System Scope & Key Assumptions

1. **Single-Branch Retail Pharmacy:** The system serves a single retail pharmacy branch operating in **Sri Lankan Rupees (`LKR`)**.
2. **Exact Monetary Arithmetic:** All prices, discounts, totals, payments, and change values are stored in MySQL as `DECIMAL(12,2)` and represented in C# using `decimal` (never `float` or `double`).
3. **Undergraduate Coursework Architecture:** Clean MVVM separation (`Views`, `ViewModels`, `Services`, `Repositories`, `Data`, `Models`, `Helpers`) using `MySqlConnector` directly with parameterized SQL and explicit transactions—no Entity Framework or unnecessary third-party layers.
4. **No Hardcoded Credentials:** Database passwords are supplied via the `MEDICARE_DB_PASSWORD` environment variable. User passwords are stored strictly as salted cryptographic hashes in `users.password_hash`.
5. **No Physical Deletion of Referenced Records:** Historical financial and inventory records (`purchases`, `purchase_items`, `medicine_batches`, `stock_movements`, `sales`, `sale_items`, `payments`) are protected by `ON DELETE RESTRICT`. Master records (`users`, `roles`, `medicine_categories`, `medicines`, `suppliers`, `customers`, `medicine_batches`) are deactivated via `is_active = 0` rather than deleted.

---

## 2. User Roles & Permissions Matrix (RBAC)

Four fixed system roles are supported: **Administrator**, **Pharmacist**, **Inventory Manager**, and **Cashier**. Permissions are enforced in both the ViewModel navigation/UI layer and the Service layer via `RolePermissionMatrix` and `IAuthorizationService` before executing any database operation.

| Functional Area / Operation | Administrator | Pharmacist | Inventory Manager | Cashier |
| :--- | :---: | :---: | :---: | :---: |
| Dashboard Access | Allow | Allow | Allow | Allow |
| Login / Logout / Personal Profile / Change Own Password | Allow | Allow | Allow | Allow |
| Manage Users & Assign Roles (Create, Edit, Deactivate, Reset Password) | Allow | Deny | Deny | Deny |
| Manage Application / System Settings | Allow | Deny | Deny | Deny |
| Medicine Lookup (Read-Only Catalog / POS Lookup) | Allow | Allow | Allow | Allow (POS lookup) |
| Manage Medicines Master Catalog (CRUD / Deactivate) | Allow | Allow | Deny | Deny |
| Manage Medicine Categories (CRUD / Deactivate) | Allow | Allow | Deny | Deny |
| Inventory Monitoring, FEFO Queue, Low-Stock & Expiry Alerts | Allow | Allow (Monitor) | Allow | Deny |
| Authorized Batch Metadata & Selling Price Updates | Allow | Allow | Allow | Deny |
| Stock Movement History (Read-Only Audit Trail) | Allow | Allow (Monitor) | Allow | Deny |
| Perform Manual Stock Adjustments (`ADJUSTMENT_IN` / `ADJUSTMENT_OUT`) | Allow | Deny | Allow (reason required) | Deny |
| Perform Expired Stock Write-Off (`EXPIRED_WRITE_OFF`) | Allow | Deny | Allow | Deny |
| Manage Suppliers (CRUD / Deactivate) | Allow | Deny | Allow | Deny |
| Record Supplier Purchases & Receive Batches (`PURCHASE_IN`) | Allow | Deny | Allow | Deny |
| Manage Customers (Add / Edit / Search) | Allow | Allow | Deny | Allow |
| Process POS Sales, Billing, Payments & Invoices | Allow | Allow | Deny | Allow |
| Apply Standard Discounts (within configured policy) | Allow | Allow | Deny | Restricted (policy cap) |
| Void Completed Sale / Record Refund (`Permission.VoidSales`) | Allow | Deny | Deny | Deny |
| View Inventory Reports | Allow | Allow | Allow | Deny |
| View Purchase Reports | Allow | Deny | Allow | Deny |
| View Store-Wide Financial Reports (All Cashiers / COGS / Gross Profit) | Allow | Deny | Deny | Deny |
| View Personal Sales History & Own-Shift Summary | Allow (Store-Wide) | Allow (Own Only) | Deny | Allow (Own Only) |

---

## 3. Authentication & Security Rules

1. **Password Hashing:** Passwords must be hashed using a modern salted algorithm (e.g., `Rfc2898DeriveBytes` PBKDF2-SHA256 with unique per-user random salt and high iteration count, built directly into .NET 10 with zero external dependencies). Plaintext passwords must never be stored, logged, or displayed.
2. **First-Time Administrator Provisioning:** Because `02_seed_data.sql` intentionally inserts zero rows into `users`, Phase 03 will detect an empty `users` table on startup and guide the user through creating the initial `Administrator` account with a strong password.
3. **Inactive Accounts Blocked:** Users with `is_active = 0` (or belonging to an inactive role) cannot log in, while their historical `sales`, `purchases`, `payments`, and `stock_movements` remain intact.
4. **Parameterized Queries Only:** All `MySqlCommand` queries must use bound parameters (`@param`) to eliminate SQL injection risks.

---

## 4. Inventory Management, Single Source of Truth & FEFO Rules

### 4.1 Single Source of Truth
- **`medicine_batches.available_quantity`** is the single consistent source of truth for current stock on hand.
- Total sellable stock for a medicine is always derived dynamically by summing `available_quantity` across active, non-expired batches (`medicine_batches.is_active = 1 AND medicine_batches.expiry_date > CURDATE()`).
- **`stock_movements`** is an append-only audit ledger. Every change to `medicine_batches.available_quantity` MUST insert a corresponding row into `stock_movements` inside the **same database transaction**, recording `quantity_before`, `quantity_change`, and `quantity_after`. At all times, `medicine_batches.available_quantity` must equal `SUM(stock_movements.quantity_change)` for that `batch_id`.

### 4.2 Expiry & Sellability Rules
- A batch is considered **expired** when `expiry_date <= CURDATE()`.
- **Expired batches must NEVER be eligible for sale.**
- A batch is eligible for sale if and only if:
  1. `medicines.is_active = 1`
  2. `medicine_batches.is_active = 1`
  3. `medicine_batches.available_quantity > 0`
  4. `medicine_batches.expiry_date > CURDATE()`
- **Near-Expiry Threshold:** Batches expiring within **30 days** (critical) or **90 days** (warning) are surfaced in expiry monitoring alerts and reports.
- **Expired Write-Off:** Expired remaining stock is cleared via an atomic transaction that sets `available_quantity = 0`, optionally sets `is_active = 0`, and writes an `EXPIRED_WRITE_OFF` movement with a mandatory reason.

### 4.3 FEFO (First Expired, First Out) Selection Strategy
- When selling a medicine, eligible batches are automatically prioritized by **`ORDER BY expiry_date ASC, batch_id ASC`**.
- If the earliest-expiring eligible batch has fewer units than requested, the transaction automatically splits the sale across the next earliest-expiring eligible batch(es), creating one `sale_items` row and one `stock_movements` (`SALE_OUT`) row per batch consumed.

### 4.4 Preventing Negative Stock (Database + Transactional Enforcement)
Because MySQL `CHECK` constraints cannot invoke `CURDATE()`, enforcement uses a two-layer defense:

1. **Database Layer (`01_create_schema.sql`):**
   - `chk_medicine_batches_available_qty CHECK (available_quantity >= 0)` guarantees stock can never become negative even under buggy code or direct SQL.
   - `chk_stock_movements_nonnegative`, `chk_stock_movements_math`, and `chk_stock_movements_sign` enforce ledger arithmetic integrity.
   - Composite index `idx_medicine_batches_fefo (medicine_id, is_active, expiry_date, available_quantity)` supports fast FEFO queries.
2. **Application Service Layer (Atomic MySQL Transactions in Phase 03/04):**
   - Begin an explicit `MySqlTransaction` (`IsolationLevel.ReadCommitted` or InnoDB default `RepeatableRead`).
   - Lock candidate batches using **`SELECT batch_id, available_quantity, expiry_date, purchase_price, selling_price FROM medicine_batches WHERE medicine_id = @medicineId AND is_active = 1 AND available_quantity > 0 AND expiry_date > CURDATE() ORDER BY expiry_date ASC, batch_id ASC FOR UPDATE`**.
   - Re-verify total available quantity >= requested quantity and `expiry_date > CURDATE()` inside the locked transaction.
   - Deduct stock with a guarded update: `UPDATE medicine_batches SET available_quantity = available_quantity - @qty WHERE batch_id = @batchId AND available_quantity >= @qty AND expiry_date > CURDATE()`.
   - Verify `affectedRows == 1`; if not, roll back the entire transaction and report an insufficient/expired stock error cleanly.

### 4.5 Low-Stock Alerts
- Low-stock alerts compare each active medicine's **sellable (non-expired)** stock total against `medicines.reorder_level`.
- Expired units do **not** count toward satisfying `reorder_level`.

---

## 5. Atomic Transaction Workflows

| Operation | Steps Executed Inside a Single `MySqlTransaction` | Rollback Condition |
| :--- | :--- | :--- |
| **Supplier Purchase Receipt** | 1. Insert `purchases` header.<br>2. Insert each `purchase_items` row.<br>3. Insert corresponding `medicine_batches` row (`available_quantity = received_quantity = quantity`, `purchase_item_id` linked) — or reject duplicate `(medicine_id, batch_number)` conflict.<br>4. Insert `stock_movements` row (`PURCHASE_IN`, `quantity_before = 0`, `quantity_after = quantity`, `reference_type = 'PURCHASE'`, `reference_id = purchase_id`). | Any validation failure, duplicate purchase/batch number, or SQL error rolls back all inserts. |
| **POS Sale & Payment** | 1. Lock eligible FEFO batches (`FOR UPDATE`) and validate non-expired sufficient stock.<br>2. Insert `sales` header with unique `invoice_number`.<br>3. For each consumed batch: insert `sale_items` (capturing historical `unit_purchase_price` & `unit_selling_price`), decrement `medicine_batches.available_quantity`, and insert `stock_movements` (`SALE_OUT`, `reference_type = 'SALE'`, `reference_id = sale_id`).<br>4. Insert `payments` settlement record (`amount_due`, `amount_paid`, `change_amount`). | Insufficient stock, expired batch, invalid payment amount, or any SQL error rolls back the entire invoice, stock deduction, and payment. |
| **Void Sale / Return** | 1. Verify Administrator authorization and sale is `COMPLETED`.<br>2. Update `sales.status = 'VOIDED'` and `payments.payment_status = 'REFUNDED'`.<br>3. For each `sale_items` row: restore `medicine_batches.available_quantity` and insert `stock_movements` (`RETURN_IN`, `reference_type = 'SALE'`, `reference_id = sale_id`). | Already voided, unauthorized role, or SQL failure rolls back cleanly. |
| **Manual Stock Adjustment / Expiry Write-Off** | 1. Lock target batch (`FOR UPDATE`) and read `quantity_before`.<br>2. Validate `quantity_after >= 0` and non-empty `reason`.<br>3. Update `medicine_batches.available_quantity`.<br>4. Insert `stock_movements` (`ADJUSTMENT_IN`, `ADJUSTMENT_OUT`, or `EXPIRED_WRITE_OFF`). | Negative resulting stock, missing reason, or SQL failure rolls back cleanly. |

---

## 6. Sales, Pricing & Payment Rules

1. **Unique Invoice Numbers:** Generated sequentially/deterministically per year (e.g., `INV-2026-000001`) and enforced by `uq_sales_invoice_number`.
2. **Historical Price Preservation:** Every `sale_items` row copies `medicine_batches.purchase_price` into `sale_items.unit_purchase_price` and `medicine_batches.selling_price` into `sale_items.unit_selling_price` at the moment of sale. Updating a batch's selling price later will never alter past invoices or historical profit reports.
3. **Line & Invoice Totals:**
   - `sale_items.line_total = (quantity * unit_selling_price) - sale_items.discount_amount` (must be `>= 0.00`).
   - `sales.subtotal_amount = SUM(sale_items.line_total)`.
   - `sales.total_amount = sales.subtotal_amount - sales.discount_amount` (with `0.00 <= discount_amount <= subtotal_amount`).
4. **Payment Settlement & Change Calculation:**
   - Supported methods: `CASH`, `CARD`, `BANK_TRANSFER`, `MOBILE_PAYMENT`.
   - `amount_paid` must be `>= amount_due`.
   - `change_amount = amount_paid - amount_due`.
   - For non-cash methods (`CARD`, `BANK_TRANSFER`, `MOBILE_PAYMENT`), `change_amount` must be `0.00` (exact settlement enforced by `chk_payments_non_cash_change`).
5. **Prescription Warning Flag:** When adding a medicine with `requires_prescription = 1` to the POS cart, the UI displays a visible **Rx Required** indicator so the pharmacist/cashier verifies the prescription before completing checkout.
6. **Optional Customer:** Walk-in sales leave `sales.customer_id = NULL`; registered customer sales link to `customers.customer_id`.

---

## 7. Input Validation & Exception Handling Rules

1. **Client-Side (ViewModel) & Service-Side Validation:**
   - Required fields cannot be empty or whitespace-only.
   - Quantities must be positive integers (`> 0`).
   - Monetary values must be non-negative `decimal` values rounded to 2 decimal places (`MidpointRounding.AwayFromZero`).
   - `expiry_date` must be strictly later than `manufacture_date` (when provided), and new purchases cannot receive already-expired batches (`expiry_date <= today`).
2. **Database Exception Translation:**
   - `MySqlException` errors (e.g., duplicate key `1062`, foreign key constraint `1451`/`1452`, check constraint violation `3819`, deadlock/lock wait timeout `1205`/`1213`) are caught in the repository/service layer and translated into user-friendly domain messages without exposing raw SQL, stack traces, or credentials.

---

## 8. Reporting Rules

All standard operational and management reports are backed directly by the schema and validated in `03_test_queries.sql`:

1. **Inventory Status & Valuation Report:** Sellable units, expired units, cost valuation (`purchase_price`), retail valuation (`selling_price`), and potential margin in `LKR`.
2. **Low-Stock Reorder Report:** Active medicines with sellable stock `<= reorder_level`.
3. **Expiry & Near-Expiry Report:** Expired batches requiring write-off and batches expiring within 30 / 60 / 90 days, including stock cost at risk (`LKR`).
4. **Daily / Period Sales & Gross Profit Report:** Completed sales (`status = 'COMPLETED'`), invoice count, gross sales, discounts, net revenue, historical COGS (`sale_items.unit_purchase_price`), and gross profit (`LKR`).
5. **Payment Collection Summary:** Totals grouped by `payment_method` (`PAID` payments on `COMPLETED` sales) showing net collected, tendered, and change given.
6. **Stock Movement Audit Report:** Full traceable history per batch/medicine/user, plus reconciliation check ensuring zero variance between `medicine_batches.available_quantity` and `stock_movements`.
