# MediCarePharmacy — Data Dictionary

- **Database Name:** `medicare_pharmacy`
- **Storage Engine:** `InnoDB`
- **Character Set / Collation:** `utf8mb4` / `utf8mb4_unicode_ci`
- **Currency Standard:** Sri Lankan Rupees (`LKR`), stored using exact `DECIMAL(12,2)`
- **Normalization Target:** Third Normal Form (3NF)
- **Deletion Policy:** All foreign keys enforce `ON DELETE RESTRICT ON UPDATE RESTRICT` to prevent destructive cascading deletion of historical financial, inventory, or audit records. Master entities use soft deactivation (`is_active = 0`).

---

## Normalization Notes (3NF Justification)

1. **No repeating groups (1NF):** Multi-item purchases and sales are separated into `purchase_items` and `sale_items`; multiple batches per medicine live in `medicine_batches`.
2. **No partial dependencies (2NF):** Every table uses a single-column surrogate primary key (`AUTO_INCREMENT`), with natural business keys enforced via `UNIQUE` constraints.
3. **No transitive dependencies (3NF):**
   - `medicines` stores only product-level catalog metadata; batch-dependent attributes (`batch_number`, `expiry_date`, `purchase_price`, `selling_price`, `available_quantity`) live in `medicine_batches`.
   - `sale_items` references `batch_id` directly rather than duplicating `medicine_id`, preventing batch-to-medicine mismatch anomalies (`sale_item_id -> batch_id -> medicine_id`).
   - Historical snapshots (`sale_items.unit_purchase_price`, `sale_items.unit_selling_price`) are intentional point-in-time transaction attributes (not transitive duplicates of current batch prices), because batch prices can change over time while past invoices and profit calculations must remain immutable.
4. **No extra unnecessary tables:** Exactly the 13 core tables are used. Role permissions for the 3 fixed roles (`Administrator`, `Pharmacist`, `Cashier`) are documented in `BusinessRules.md` and enforced in the application layer, avoiding unnecessary dynamic-RBAC table overhead for undergraduate coursework.

---

## 1. `roles`

Defines system user roles for Role-Based Access Control (RBAC).

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `role_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `role_name` | `VARCHAR(50)` | NO | — | `UK`, non-blank `CHECK` | Unique role name (`Administrator`, `Pharmacist`, `Cashier`). |
| `description` | `VARCHAR(255)` | NO | — | — | Summary of role responsibilities. |
| `is_active` | `TINYINT(1)` | NO | `1` | `CHECK IN (0,1)` | Soft-active flag (`1` = active, `0` = inactive). |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Row creation timestamp. |
| `updated_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | `ON UPDATE` | Last modification timestamp. |

---

## 2. `users`

Stores authenticated application staff accounts. Passwords are stored exclusively as salted hashes.

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `user_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `role_id` | `INT UNSIGNED` | NO | — | `FK -> roles.role_id`, `IDX` | Assigned user role. |
| `username` | `VARCHAR(50)` | NO | — | `UK`, `CHAR_LENGTH >= 3` | Unique login identifier. |
| `password_hash` | `VARCHAR(255)` | NO | — | non-blank `CHECK` | Salted cryptographic password hash (never plaintext). |
| `full_name` | `VARCHAR(120)` | NO | — | non-blank `CHECK` | Staff member full display name. |
| `email` | `VARCHAR(150)` | YES | `NULL` | `UK` | Optional unique email address. |
| `phone` | `VARCHAR(25)` | YES | `NULL` | — | Optional contact telephone number. |
| `is_active` | `TINYINT(1)` | NO | `1` | `IDX`, `CHECK IN (0,1)` | `0` disables login without deleting historical records. |
| `last_login_at` | `DATETIME` | YES | `NULL` | — | Timestamp of most recent successful authentication. |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Account creation timestamp. |
| `updated_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | `ON UPDATE` | Last modification timestamp. |

---

## 3. `medicine_categories`

Lookup table classifying medicines by therapeutic or product category.

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `category_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `category_name` | `VARCHAR(100)` | NO | — | `UK`, non-blank `CHECK` | Unique category name (e.g., `Antibiotics`). |
| `description` | `VARCHAR(255)` | YES | `NULL` | — | Optional category notes. |
| `is_active` | `TINYINT(1)` | NO | `1` | `CHECK IN (0,1)` | Soft-active flag. |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Creation timestamp. |
| `updated_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | `ON UPDATE` | Last modification timestamp. |

---

## 4. `medicines`

Master catalog of medicines independent of individual stock batches.

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `medicine_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `medicine_code` | `VARCHAR(30)` | NO | — | `UK`, non-blank `CHECK` | Human-readable internal SKU (e.g., `MED-0001`). |
| `category_id` | `INT UNSIGNED` | NO | — | `FK -> medicine_categories.category_id`, `IDX` | Therapeutic category reference. |
| `generic_name` | `VARCHAR(150)` | NO | — | `UK` (composite), `IDX` | Active pharmaceutical ingredient name. |
| `brand_name` | `VARCHAR(150)` | NO | — | `UK` (composite), `IDX` | Commercial brand name. |
| `dosage_strength` | `VARCHAR(60)` | NO | — | `UK` (composite) | Strength specification (e.g., `500 mg`, `100 mcg/dose`). |
| `dosage_form` | `VARCHAR(60)` | NO | — | `UK` (composite) | Physical form (e.g., `Tablet`, `Capsule`, `Syrup`, `Inhaler`). |
| `unit_of_measure` | `VARCHAR(40)` | NO | — | `UK` (composite) | Dispensing/counting unit (e.g., `Tablet`, `Bottle`, `Inhaler`). |
| `reorder_level` | `INT UNSIGNED` | NO | `10` | unsigned (`>= 0`) | Minimum sellable stock threshold for low-stock alerts. |
| `requires_prescription` | `TINYINT(1)` | NO | `0` | `CHECK IN (0,1)` | `1` = Prescription required (Rx), `0` = Over-the-counter (OTC). |
| `barcode` | `VARCHAR(64)` | YES | `NULL` | `UK` | Optional product barcode (EAN/UPC). Multiple `NULL`s allowed. |
| `is_active` | `TINYINT(1)` | NO | `1` | `IDX`, `CHECK IN (0,1)` | `0` deactivates medicine from new purchases/sales. |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Creation timestamp. |
| `updated_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | `ON UPDATE` | Last modification timestamp. |

**Composite Unique Constraint:** `uq_medicines_identity (generic_name, brand_name, dosage_strength, dosage_form, unit_of_measure)`.

---

## 5. `suppliers`

Pharmaceutical wholesalers and distributors supplying medicine stock.

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `supplier_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `supplier_code` | `VARCHAR(30)` | NO | — | `UK`, non-blank `CHECK` | Internal supplier identifier (e.g., `SUP-001`). |
| `supplier_name` | `VARCHAR(150)` | NO | — | `UK`, non-blank `CHECK` | Registered supplier name. |
| `contact_person` | `VARCHAR(120)` | YES | `NULL` | — | Primary sales/dispatch contact person. |
| `phone` | `VARCHAR(25)` | NO | — | non-blank `CHECK` | Supplier contact phone number. |
| `email` | `VARCHAR(150)` | YES | `NULL` | — | Optional email address. |
| `address` | `VARCHAR(255)` | YES | `NULL` | — | Business street address. |
| `is_active` | `TINYINT(1)` | NO | `1` | `IDX`, `CHECK IN (0,1)` | Soft-active flag. |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Creation timestamp. |
| `updated_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | `ON UPDATE` | Last modification timestamp. |

---

## 6. `purchases`

Header records for supplier stock intake transactions (LKR).

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `purchase_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `purchase_number` | `VARCHAR(40)` | NO | — | `UK`, non-blank `CHECK` | Internal purchase reference number (e.g., `PO-2026-0001`). |
| `supplier_id` | `INT UNSIGNED` | NO | — | `FK -> suppliers.supplier_id`, `IDX` | Originating supplier. |
| `recorded_by_user_id` | `INT UNSIGNED` | NO | — | `FK -> users.user_id`, `IDX` | Staff member who entered the purchase. |
| `supplier_invoice_number` | `VARCHAR(60)` | YES | `NULL` | — | Supplier's external bill/invoice number. |
| `purchase_date` | `DATETIME` | NO | `CURRENT_TIMESTAMP` | `IDX` | Date and time stock was purchased/received. |
| `subtotal_amount` | `DECIMAL(12,2)` | NO | `0.00` | `CHECK >= 0.00` | Sum of purchase item line totals before discount (LKR). |
| `discount_amount` | `DECIMAL(12,2)` | NO | `0.00` | `CHECK 0 <= discount <= subtotal` | Supplier invoice discount (LKR). |
| `total_amount` | `DECIMAL(12,2)` | NO | `0.00` | `CHECK = subtotal - discount` | Final net purchase total (LKR). |
| `status` | `ENUM` | NO | `'RECEIVED'` | `'PENDING','RECEIVED','CANCELLED'`, `IDX` | Workflow status of purchase record. |
| `notes` | `VARCHAR(500)` | YES | `NULL` | — | Optional delivery or invoice remarks. |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Creation timestamp. |
| `updated_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | `ON UPDATE` | Last modification timestamp. |

---

## 7. `purchase_items`

Line items belonging to a supplier purchase. Preserves historical intake cost per batch (LKR).

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `purchase_item_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `purchase_id` | `INT UNSIGNED` | NO | — | `FK -> purchases.purchase_id`, `IDX` | Parent purchase header. |
| `medicine_id` | `INT UNSIGNED` | NO | — | `FK -> medicines.medicine_id`, `IDX` | Medicine purchased. |
| `batch_number` | `VARCHAR(60)` | NO | — | `UK` (composite), non-blank `CHECK` | Manufacturer batch/lot number on packaging. |
| `manufacture_date` | `DATE` | YES | `NULL` | `CHECK (< expiry_date)` | Optional manufacturing date. |
| `expiry_date` | `DATE` | NO | — | `CHECK (> manufacture_date)` | Batch expiration date. |
| `quantity` | `INT UNSIGNED` | NO | — | `CHECK > 0` | Units received in this purchase line. |
| `unit_purchase_price` | `DECIMAL(12,2)` | NO | — | `CHECK >= 0.00` | Historical supplier unit cost (LKR). |
| `unit_selling_price` | `DECIMAL(12,2)` | NO | — | `CHECK >= 0.00` | Initial intended retail unit price (LKR). |
| `line_total` | `DECIMAL(12,2)` | NO | — | `CHECK = quantity * unit_purchase_price` | Line total cost (LKR). |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Creation timestamp. |

**Composite Unique Constraint:** `uq_purchase_items_line (purchase_id, medicine_id, batch_number)`.

---

## 8. `medicine_batches`

**Single Consistent Source of Truth for available stock.** Tracks each physical batch's expiry date, pricing, and remaining quantity.

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `batch_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `medicine_id` | `INT UNSIGNED` | NO | — | `FK -> medicines.medicine_id`, `UK` (composite), `IDX` | Catalog medicine reference. |
| `supplier_id` | `INT UNSIGNED` | NO | — | `FK -> suppliers.supplier_id`, `IDX` | Supplier that provided this batch. |
| `purchase_item_id` | `INT UNSIGNED` | YES | `NULL` | `FK -> purchase_items.purchase_item_id`, `UK` | Originating purchase line (`NULL` for opening/seed stock). |
| `batch_number` | `VARCHAR(60)` | NO | — | `UK` (composite), non-blank `CHECK` | Lot/batch identifier unique per medicine. |
| `manufacture_date` | `DATE` | YES | `NULL` | `CHECK (< expiry_date)` | Optional manufacturing date. |
| `expiry_date` | `DATE` | NO | — | `IDX`, `CHECK (> manufacture_date)` | Expiration date used by FEFO and expiry alerts. |
| `purchase_price` | `DECIMAL(12,2)` | NO | — | `CHECK >= 0.00` | Batch unit cost (LKR). |
| `selling_price` | `DECIMAL(12,2)` | NO | — | `CHECK >= 0.00` | Current batch retail selling price (LKR). |
| `received_quantity` | `INT` | NO | — | `CHECK > 0` | Total initial units received into this batch. |
| `available_quantity` | `INT` | NO | — | `CHECK >= 0` | Current live sellable/on-hand stock count (never negative). |
| `is_active` | `TINYINT(1)` | NO | `1` | `CHECK IN (0,1)` | `0` quarantines/deactivates a batch from sale. |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Creation timestamp. |
| `updated_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | `ON UPDATE` | Last modification timestamp. |

**Key Indexes:**
- `uq_medicine_batches_med_batch (medicine_id, batch_number)`
- `idx_medicine_batches_fefo (medicine_id, is_active, expiry_date, available_quantity)` — accelerates FEFO batch selection.
- `idx_medicine_batches_expiry_date (expiry_date)` — accelerates near-expiry and expired-stock queries.

---

## 9. `stock_movements`

Immutable audit ledger logging every increase or decrease applied to `medicine_batches.available_quantity`.

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `movement_id` | `BIGINT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | High-capacity surrogate primary key. |
| `batch_id` | `INT UNSIGNED` | NO | — | `FK -> medicine_batches.batch_id`, `IDX` | Affected medicine batch. |
| `movement_type` | `ENUM` | NO | — | `IDX`, sign `CHECK` | One of `OPENING_STOCK`, `PURCHASE_IN`, `SALE_OUT`, `RETURN_IN`, `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`, `EXPIRED_WRITE_OFF`. |
| `quantity_change` | `INT` | NO | — | `CHECK <> 0`, sign `CHECK` | Signed delta (`> 0` for inbound, `< 0` for outbound). |
| `quantity_before` | `INT` | NO | — | `CHECK >= 0` | Batch available quantity immediately prior to movement. |
| `quantity_after` | `INT` | NO | — | `CHECK = quantity_before + quantity_change` (`>= 0`) | Batch available quantity immediately after movement. |
| `reference_type` | `ENUM` | NO | — | `IDX` (composite) | Source category: `OPENING`, `PURCHASE`, `SALE`, `ADJUSTMENT`, `EXPIRY`. |
| `reference_id` | `INT UNSIGNED` | YES | `NULL` | `IDX` (composite) | Optional ID of linked `purchase_id` or `sale_id`. |
| `performed_by_user_id` | `INT UNSIGNED` | YES | `NULL` | `FK -> users.user_id`, `IDX` | Staff member who triggered the movement (`NULL` only for seed opening rows). |
| `reason` | `VARCHAR(255)` | YES | `NULL` | — | Mandatory in app UI for manual adjustments and expiry write-offs. |
| `movement_date` | `DATETIME` | NO | `CURRENT_TIMESTAMP` | `IDX` (composite) | Effective date/time of the movement. |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Audit insertion timestamp. |

---

## 10. `customers`

Optional customer master directory for regular patients and prescription/invoice lookup.

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `customer_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `full_name` | `VARCHAR(120)` | NO | — | `IDX`, non-blank `CHECK` | Customer full name. |
| `phone` | `VARCHAR(25)` | YES | `NULL` | `UK` | Optional unique contact number. |
| `email` | `VARCHAR(150)` | YES | `NULL` | — | Optional email address. |
| `address` | `VARCHAR(255)` | YES | `NULL` | — | Optional residential address. |
| `is_active` | `TINYINT(1)` | NO | `1` | `IDX`, `CHECK IN (0,1)` | Soft-active flag. |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Creation timestamp. |
| `updated_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | `ON UPDATE` | Last modification timestamp. |

---

## 11. `sales`

POS sales invoice headers (LKR).

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `sale_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `invoice_number` | `VARCHAR(40)` | NO | — | `UK`, non-blank `CHECK` | Unique invoice identifier (e.g., `INV-2026-000001`). |
| `cashier_user_id` | `INT UNSIGNED` | NO | — | `FK -> users.user_id`, `IDX` | User who processed the sale. |
| `customer_id` | `INT UNSIGNED` | YES | `NULL` | `FK -> customers.customer_id`, `IDX` | Optional registered customer (`NULL` for walk-in). |
| `sale_date` | `DATETIME` | NO | `CURRENT_TIMESTAMP` | `IDX` | Transaction date and time. |
| `subtotal_amount` | `DECIMAL(12,2)` | NO | `0.00` | `CHECK >= 0.00` | Sum of `sale_items.line_total` before invoice-level discount (LKR). |
| `discount_amount` | `DECIMAL(12,2)` | NO | `0.00` | `CHECK 0 <= discount <= subtotal` | Invoice-level discount (LKR). |
| `total_amount` | `DECIMAL(12,2)` | NO | `0.00` | `CHECK = subtotal - discount` | Final net payable amount (LKR). |
| `status` | `ENUM` | NO | `'COMPLETED'` | `'COMPLETED','VOIDED'`, `IDX` | Invoice lifecycle status. |
| `notes` | `VARCHAR(500)` | YES | `NULL` | — | Optional cashier/prescription notes. |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Creation timestamp. |
| `updated_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | `ON UPDATE` | Last modification timestamp. |

---

## 12. `sale_items`

Batch-level invoice line items preserving historical cost and selling prices (LKR).

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `sale_item_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `sale_id` | `INT UNSIGNED` | NO | — | `FK -> sales.sale_id`, `UK` (composite), `IDX` | Parent invoice header. |
| `batch_id` | `INT UNSIGNED` | NO | — | `FK -> medicine_batches.batch_id`, `UK` (composite), `IDX` | Exact batch dispensed (resolves medicine via `medicine_batches`). |
| `quantity` | `INT UNSIGNED` | NO | — | `CHECK > 0` | Quantity dispensed from this batch. |
| `unit_purchase_price` | `DECIMAL(12,2)` | NO | — | `CHECK >= 0.00` | Snapshot of `medicine_batches.purchase_price` at sale time (LKR) for historical profit reporting. |
| `unit_selling_price` | `DECIMAL(12,2)` | NO | — | `CHECK >= 0.00` | Snapshot of `medicine_batches.selling_price` at sale time (LKR). |
| `discount_amount` | `DECIMAL(12,2)` | NO | `0.00` | `CHECK >= 0.00` | Optional line-item discount (LKR). |
| `line_total` | `DECIMAL(12,2)` | NO | — | `CHECK >= 0.00 AND = (quantity * unit_selling_price) - discount_amount` | Net line total (LKR). |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Creation timestamp. |

**Composite Unique Constraint:** `uq_sale_items_sale_batch (sale_id, batch_id)`. Multiple batches of the same medicine appear as separate rows in the same sale when FEFO splits a requested quantity across batches.

---

## 13. `payments`

Payment settlement records linked to sales invoices (LKR).

| Column | Data Type | Null | Default | Keys / Constraints | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `payment_id` | `INT UNSIGNED` | NO | `AUTO_INCREMENT` | `PK` | Surrogate primary key. |
| `sale_id` | `INT UNSIGNED` | NO | — | `FK -> sales.sale_id`, `IDX` | Associated sale invoice. |
| `payment_method` | `ENUM` | NO | — | `'CASH','CARD','BANK_TRANSFER','MOBILE_PAYMENT'`, `IDX` | Payment tender method. |
| `amount_due` | `DECIMAL(12,2)` | NO | — | `CHECK >= 0.00` | Portion of invoice total settled by this payment (LKR). |
| `amount_paid` | `DECIMAL(12,2)` | NO | — | `CHECK >= amount_due` | Amount tendered by customer (LKR). |
| `change_amount` | `DECIMAL(12,2)` | NO | `0.00` | `CHECK = amount_paid - amount_due`, `0.00` if non-cash | Change returned to customer for cash payments (LKR). |
| `reference_number` | `VARCHAR(80)` | YES | `NULL` | — | Card approval code, bank reference, or mobile payment ID. |
| `payment_status` | `ENUM` | NO | `'PAID'` | `'PAID','REFUNDED'` | Payment settlement status. |
| `payment_date` | `DATETIME` | NO | `CURRENT_TIMESTAMP` | `IDX` | Date and time payment was recorded. |
| `received_by_user_id` | `INT UNSIGNED` | NO | — | `FK -> users.user_id`, `IDX` | Staff member who collected the payment. |
| `created_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | — | Creation timestamp. |
| `updated_at` | `TIMESTAMP` | NO | `CURRENT_TIMESTAMP` | `ON UPDATE` | Last modification timestamp. |
