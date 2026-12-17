-- ============================================================================
-- MediCarePharmacy - Phase 02 Relational Database Schema
-- File: 01_create_schema.sql
-- Target RDBMS: MySQL Server 8.0+ (InnoDB, utf8mb4)
-- Currency: LKR (DECIMAL(12,2))
--
-- Notes:
--   * Safe to execute in MySQL Workbench.
--   * Does NOT drop the database or existing tables.
--   * Normalized to 3NF with strict referential integrity (ON DELETE RESTRICT)
--     to protect historical financial and inventory records.
-- ============================================================================

CREATE DATABASE IF NOT EXISTS medicare_pharmacy
    CHARACTER SET utf8mb4
    COLLATE utf8mb4_unicode_ci;

USE medicare_pharmacy;

-- ----------------------------------------------------------------------------
-- 1. roles
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS roles (
    role_id     INT UNSIGNED NOT NULL AUTO_INCREMENT,
    role_name   VARCHAR(50)  NOT NULL,
    description VARCHAR(255) NOT NULL,
    is_active   TINYINT(1)   NOT NULL DEFAULT 1,
    created_at  TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at  TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,

    CONSTRAINT pk_roles PRIMARY KEY (role_id),
    CONSTRAINT uq_roles_role_name UNIQUE (role_name),
    CONSTRAINT chk_roles_name_not_blank CHECK (CHAR_LENGTH(TRIM(role_name)) > 0),
    CONSTRAINT chk_roles_is_active CHECK (is_active IN (0, 1))
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 2. users
--    Stores password hashes only (e.g., PBKDF2/BCrypt/Argon2); never plaintext.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS users (
    user_id       INT UNSIGNED NOT NULL AUTO_INCREMENT,
    role_id       INT UNSIGNED NOT NULL,
    username      VARCHAR(50)  NOT NULL,
    password_hash VARCHAR(255) NOT NULL,
    full_name     VARCHAR(120) NOT NULL,
    email         VARCHAR(150) NULL,
    phone         VARCHAR(25)  NULL,
    is_active     TINYINT(1)   NOT NULL DEFAULT 1,
    last_login_at DATETIME     NULL,
    created_at    TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at    TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,

    CONSTRAINT pk_users PRIMARY KEY (user_id),
    CONSTRAINT uq_users_username UNIQUE (username),
    CONSTRAINT uq_users_email UNIQUE (email),
    CONSTRAINT fk_users_role
        FOREIGN KEY (role_id) REFERENCES roles (role_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT chk_users_username_len CHECK (CHAR_LENGTH(TRIM(username)) >= 3),
    CONSTRAINT chk_users_password_hash CHECK (CHAR_LENGTH(TRIM(password_hash)) > 0),
    CONSTRAINT chk_users_full_name CHECK (CHAR_LENGTH(TRIM(full_name)) > 0),
    CONSTRAINT chk_users_is_active CHECK (is_active IN (0, 1)),

    INDEX idx_users_role_id (role_id),
    INDEX idx_users_is_active (is_active)
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 3. medicine_categories
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS medicine_categories (
    category_id   INT UNSIGNED NOT NULL AUTO_INCREMENT,
    category_name VARCHAR(100) NOT NULL,
    description   VARCHAR(255) NULL,
    is_active     TINYINT(1)   NOT NULL DEFAULT 1,
    created_at    TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at    TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,

    CONSTRAINT pk_medicine_categories PRIMARY KEY (category_id),
    CONSTRAINT uq_medicine_categories_name UNIQUE (category_name),
    CONSTRAINT chk_medicine_categories_name CHECK (CHAR_LENGTH(TRIM(category_name)) > 0),
    CONSTRAINT chk_medicine_categories_active CHECK (is_active IN (0, 1))
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 4. medicines
--    Master product catalog. Stock quantities and prices are managed at batch
--    level in medicine_batches.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS medicines (
    medicine_id           INT UNSIGNED NOT NULL AUTO_INCREMENT,
    medicine_code         VARCHAR(30)  NOT NULL,
    category_id           INT UNSIGNED NOT NULL,
    generic_name          VARCHAR(150) NOT NULL,
    brand_name            VARCHAR(150) NOT NULL,
    dosage_strength       VARCHAR(60)  NOT NULL,
    dosage_form           VARCHAR(60)  NOT NULL,
    unit_of_measure       VARCHAR(40)  NOT NULL,
    reorder_level         INT UNSIGNED NOT NULL DEFAULT 10,
    requires_prescription TINYINT(1)   NOT NULL DEFAULT 0,
    barcode               VARCHAR(64)  NULL,
    is_active             TINYINT(1)   NOT NULL DEFAULT 1,
    created_at            TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at            TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,

    CONSTRAINT pk_medicines PRIMARY KEY (medicine_id),
    CONSTRAINT uq_medicines_code UNIQUE (medicine_code),
    CONSTRAINT uq_medicines_barcode UNIQUE (barcode),
    CONSTRAINT uq_medicines_identity UNIQUE (generic_name, brand_name, dosage_strength, dosage_form, unit_of_measure),
    CONSTRAINT fk_medicines_category
        FOREIGN KEY (category_id) REFERENCES medicine_categories (category_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT chk_medicines_code CHECK (CHAR_LENGTH(TRIM(medicine_code)) > 0),
    CONSTRAINT chk_medicines_generic CHECK (CHAR_LENGTH(TRIM(generic_name)) > 0),
    CONSTRAINT chk_medicines_brand CHECK (CHAR_LENGTH(TRIM(brand_name)) > 0),
    CONSTRAINT chk_medicines_strength CHECK (CHAR_LENGTH(TRIM(dosage_strength)) > 0),
    CONSTRAINT chk_medicines_form CHECK (CHAR_LENGTH(TRIM(dosage_form)) > 0),
    CONSTRAINT chk_medicines_uom CHECK (CHAR_LENGTH(TRIM(unit_of_measure)) > 0),
    CONSTRAINT chk_medicines_rx CHECK (requires_prescription IN (0, 1)),
    CONSTRAINT chk_medicines_active CHECK (is_active IN (0, 1)),

    INDEX idx_medicines_category_id (category_id),
    INDEX idx_medicines_generic_name (generic_name),
    INDEX idx_medicines_brand_name (brand_name),
    INDEX idx_medicines_is_active (is_active)
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 5. suppliers
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS suppliers (
    supplier_id    INT UNSIGNED NOT NULL AUTO_INCREMENT,
    supplier_code  VARCHAR(30)  NOT NULL,
    supplier_name  VARCHAR(150) NOT NULL,
    contact_person VARCHAR(120) NULL,
    phone          VARCHAR(25)  NOT NULL,
    email          VARCHAR(150) NULL,
    address        VARCHAR(255) NULL,
    is_active      TINYINT(1)   NOT NULL DEFAULT 1,
    created_at     TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at     TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,

    CONSTRAINT pk_suppliers PRIMARY KEY (supplier_id),
    CONSTRAINT uq_suppliers_code UNIQUE (supplier_code),
    CONSTRAINT uq_suppliers_name UNIQUE (supplier_name),
    CONSTRAINT chk_suppliers_code CHECK (CHAR_LENGTH(TRIM(supplier_code)) > 0),
    CONSTRAINT chk_suppliers_name CHECK (CHAR_LENGTH(TRIM(supplier_name)) > 0),
    CONSTRAINT chk_suppliers_phone CHECK (CHAR_LENGTH(TRIM(phone)) > 0),
    CONSTRAINT chk_suppliers_active CHECK (is_active IN (0, 1)),

    INDEX idx_suppliers_is_active (is_active)
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 6. purchases
--    Supplier purchase / stock-receipt header records (values in LKR).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS purchases (
    purchase_id             INT UNSIGNED                        NOT NULL AUTO_INCREMENT,
    purchase_number         VARCHAR(40)                         NOT NULL,
    supplier_id             INT UNSIGNED                        NOT NULL,
    recorded_by_user_id     INT UNSIGNED                        NOT NULL,
    supplier_invoice_number VARCHAR(60)                         NULL,
    purchase_date           DATETIME                            NOT NULL DEFAULT CURRENT_TIMESTAMP,
    subtotal_amount         DECIMAL(12,2)                       NOT NULL DEFAULT 0.00,
    discount_amount         DECIMAL(12,2)                       NOT NULL DEFAULT 0.00,
    total_amount            DECIMAL(12,2)                       NOT NULL DEFAULT 0.00,
    status                  ENUM('PENDING','RECEIVED','CANCELLED') NOT NULL DEFAULT 'RECEIVED',
    notes                   VARCHAR(500)                        NULL,
    created_at              TIMESTAMP                           NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at              TIMESTAMP                           NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,

    CONSTRAINT pk_purchases PRIMARY KEY (purchase_id),
    CONSTRAINT uq_purchases_number UNIQUE (purchase_number),
    CONSTRAINT fk_purchases_supplier
        FOREIGN KEY (supplier_id) REFERENCES suppliers (supplier_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT fk_purchases_user
        FOREIGN KEY (recorded_by_user_id) REFERENCES users (user_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT chk_purchases_number CHECK (CHAR_LENGTH(TRIM(purchase_number)) > 0),
    CONSTRAINT chk_purchases_subtotal CHECK (subtotal_amount >= 0.00),
    CONSTRAINT chk_purchases_discount CHECK (discount_amount >= 0.00 AND discount_amount <= subtotal_amount),
    CONSTRAINT chk_purchases_total CHECK (total_amount >= 0.00 AND total_amount = subtotal_amount - discount_amount),

    INDEX idx_purchases_supplier_id (supplier_id),
    INDEX idx_purchases_recorded_by (recorded_by_user_id),
    INDEX idx_purchases_date (purchase_date),
    INDEX idx_purchases_status (status)
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 7. purchase_items
--    Individual medicine batch lines within a supplier purchase (values in LKR).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS purchase_items (
    purchase_item_id    INT UNSIGNED  NOT NULL AUTO_INCREMENT,
    purchase_id         INT UNSIGNED  NOT NULL,
    medicine_id         INT UNSIGNED  NOT NULL,
    batch_number        VARCHAR(60)   NOT NULL,
    manufacture_date    DATE          NULL,
    expiry_date         DATE          NOT NULL,
    quantity            INT UNSIGNED  NOT NULL,
    unit_purchase_price DECIMAL(12,2) NOT NULL,
    unit_selling_price  DECIMAL(12,2) NOT NULL,
    line_total          DECIMAL(12,2) NOT NULL,
    created_at          TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT pk_purchase_items PRIMARY KEY (purchase_item_id),
    CONSTRAINT uq_purchase_items_line UNIQUE (purchase_id, medicine_id, batch_number),
    CONSTRAINT fk_purchase_items_purchase
        FOREIGN KEY (purchase_id) REFERENCES purchases (purchase_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT fk_purchase_items_medicine
        FOREIGN KEY (medicine_id) REFERENCES medicines (medicine_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT chk_purchase_items_batch CHECK (CHAR_LENGTH(TRIM(batch_number)) > 0),
    CONSTRAINT chk_purchase_items_qty CHECK (quantity > 0),
    CONSTRAINT chk_purchase_items_purchase_price CHECK (unit_purchase_price >= 0.00),
    CONSTRAINT chk_purchase_items_selling_price CHECK (unit_selling_price >= 0.00),
    CONSTRAINT chk_purchase_items_line_total CHECK (line_total = quantity * unit_purchase_price),
    CONSTRAINT chk_purchase_items_dates CHECK (manufacture_date IS NULL OR expiry_date > manufacture_date),

    INDEX idx_purchase_items_purchase_id (purchase_id),
    INDEX idx_purchase_items_medicine_id (medicine_id)
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 8. medicine_batches
--    Single source of truth for available batch inventory, expiry dates, and
--    current batch purchase/selling prices (LKR).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS medicine_batches (
    batch_id           INT UNSIGNED  NOT NULL AUTO_INCREMENT,
    medicine_id        INT UNSIGNED  NOT NULL,
    supplier_id        INT UNSIGNED  NOT NULL,
    purchase_item_id   INT UNSIGNED  NULL,
    batch_number       VARCHAR(60)   NOT NULL,
    manufacture_date   DATE          NULL,
    expiry_date        DATE          NOT NULL,
    purchase_price     DECIMAL(12,2) NOT NULL,
    selling_price      DECIMAL(12,2) NOT NULL,
    received_quantity  INT           NOT NULL,
    available_quantity INT           NOT NULL,
    is_active          TINYINT(1)    NOT NULL DEFAULT 1,
    created_at         TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at         TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,

    CONSTRAINT pk_medicine_batches PRIMARY KEY (batch_id),
    CONSTRAINT uq_medicine_batches_med_batch UNIQUE (medicine_id, batch_number),
    CONSTRAINT uq_medicine_batches_purchase_item UNIQUE (purchase_item_id),
    CONSTRAINT fk_medicine_batches_medicine
        FOREIGN KEY (medicine_id) REFERENCES medicines (medicine_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT fk_medicine_batches_supplier
        FOREIGN KEY (supplier_id) REFERENCES suppliers (supplier_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT fk_medicine_batches_purchase_item
        FOREIGN KEY (purchase_item_id) REFERENCES purchase_items (purchase_item_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT chk_medicine_batches_batch_no CHECK (CHAR_LENGTH(TRIM(batch_number)) > 0),
    CONSTRAINT chk_medicine_batches_purchase_price CHECK (purchase_price >= 0.00),
    CONSTRAINT chk_medicine_batches_selling_price CHECK (selling_price >= 0.00),
    CONSTRAINT chk_medicine_batches_received_qty CHECK (received_quantity > 0),
    CONSTRAINT chk_medicine_batches_available_qty CHECK (available_quantity >= 0),
    CONSTRAINT chk_medicine_batches_dates CHECK (manufacture_date IS NULL OR expiry_date > manufacture_date),
    CONSTRAINT chk_medicine_batches_active CHECK (is_active IN (0, 1)),

    -- Composite index tailored for FEFO (First Expired, First Out) selection
    INDEX idx_medicine_batches_fefo (medicine_id, is_active, expiry_date, available_quantity),
    INDEX idx_medicine_batches_expiry_date (expiry_date),
    INDEX idx_medicine_batches_supplier_id (supplier_id)
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 9. stock_movements
--    Append-only audit trail for every inventory change applied to
--    medicine_batches.available_quantity inside atomic DB transactions.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS stock_movements (
    movement_id          BIGINT UNSIGNED NOT NULL AUTO_INCREMENT,
    batch_id             INT UNSIGNED    NOT NULL,
    movement_type        ENUM(
                             'OPENING_STOCK',
                             'PURCHASE_IN',
                             'SALE_OUT',
                             'RETURN_IN',
                             'ADJUSTMENT_IN',
                             'ADJUSTMENT_OUT',
                             'EXPIRED_WRITE_OFF'
                         )               NOT NULL,
    quantity_change      INT             NOT NULL,
    quantity_before      INT             NOT NULL,
    quantity_after       INT             NOT NULL,
    reference_type       ENUM('OPENING','PURCHASE','SALE','ADJUSTMENT','EXPIRY') NOT NULL,
    reference_id         INT UNSIGNED    NULL,
    performed_by_user_id INT UNSIGNED    NULL,
    reason               VARCHAR(255)    NULL,
    movement_date        DATETIME        NOT NULL DEFAULT CURRENT_TIMESTAMP,
    created_at           TIMESTAMP       NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT pk_stock_movements PRIMARY KEY (movement_id),
    CONSTRAINT fk_stock_movements_batch
        FOREIGN KEY (batch_id) REFERENCES medicine_batches (batch_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT fk_stock_movements_user
        FOREIGN KEY (performed_by_user_id) REFERENCES users (user_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT chk_stock_movements_nonzero CHECK (quantity_change <> 0),
    CONSTRAINT chk_stock_movements_nonnegative CHECK (quantity_before >= 0 AND quantity_after >= 0),
    CONSTRAINT chk_stock_movements_math CHECK (quantity_after = quantity_before + quantity_change),
    CONSTRAINT chk_stock_movements_sign CHECK (
        (movement_type IN ('OPENING_STOCK', 'PURCHASE_IN', 'RETURN_IN', 'ADJUSTMENT_IN') AND quantity_change > 0)
        OR
        (movement_type IN ('SALE_OUT', 'ADJUSTMENT_OUT', 'EXPIRED_WRITE_OFF') AND quantity_change < 0)
    ),

    INDEX idx_stock_movements_batch_date (batch_id, movement_date),
    INDEX idx_stock_movements_type (movement_type),
    INDEX idx_stock_movements_reference (reference_type, reference_id),
    INDEX idx_stock_movements_user (performed_by_user_id)
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 10. customers
--     Optional customer master records for repeat patients and sales tracking.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS customers (
    customer_id INT UNSIGNED NOT NULL AUTO_INCREMENT,
    full_name   VARCHAR(120) NOT NULL,
    phone       VARCHAR(25)  NULL,
    email       VARCHAR(150) NULL,
    address     VARCHAR(255) NULL,
    is_active   TINYINT(1)   NOT NULL DEFAULT 1,
    created_at  TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at  TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,

    CONSTRAINT pk_customers PRIMARY KEY (customer_id),
    CONSTRAINT uq_customers_phone UNIQUE (phone),
    CONSTRAINT chk_customers_name CHECK (CHAR_LENGTH(TRIM(full_name)) > 0),
    CONSTRAINT chk_customers_active CHECK (is_active IN (0, 1)),

    INDEX idx_customers_full_name (full_name),
    INDEX idx_customers_is_active (is_active)
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 11. sales
--     POS sales invoice headers (values in LKR).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS sales (
    sale_id         INT UNSIGNED                  NOT NULL AUTO_INCREMENT,
    invoice_number  VARCHAR(40)                   NOT NULL,
    cashier_user_id INT UNSIGNED                  NOT NULL,
    customer_id     INT UNSIGNED                  NULL,
    sale_date       DATETIME                      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    subtotal_amount DECIMAL(12,2)                 NOT NULL DEFAULT 0.00,
    discount_amount DECIMAL(12,2)                 NOT NULL DEFAULT 0.00,
    total_amount    DECIMAL(12,2)                 NOT NULL DEFAULT 0.00,
    status          ENUM('COMPLETED','VOIDED')    NOT NULL DEFAULT 'COMPLETED',
    notes           VARCHAR(500)                  NULL,
    created_at      TIMESTAMP                     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at      TIMESTAMP                     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,

    CONSTRAINT pk_sales PRIMARY KEY (sale_id),
    CONSTRAINT uq_sales_invoice_number UNIQUE (invoice_number),
    CONSTRAINT fk_sales_cashier
        FOREIGN KEY (cashier_user_id) REFERENCES users (user_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT fk_sales_customer
        FOREIGN KEY (customer_id) REFERENCES customers (customer_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT chk_sales_invoice CHECK (CHAR_LENGTH(TRIM(invoice_number)) > 0),
    CONSTRAINT chk_sales_subtotal CHECK (subtotal_amount >= 0.00),
    CONSTRAINT chk_sales_discount CHECK (discount_amount >= 0.00 AND discount_amount <= subtotal_amount),
    CONSTRAINT chk_sales_total CHECK (total_amount >= 0.00 AND total_amount = subtotal_amount - discount_amount),

    INDEX idx_sales_date (sale_date),
    INDEX idx_sales_cashier (cashier_user_id),
    INDEX idx_sales_customer (customer_id),
    INDEX idx_sales_status (status)
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 12. sale_items
--     Batch-level invoice line items. Preserves historical unit_purchase_price
--     and unit_selling_price (LKR) at the time of sale.
--     References batch_id directly (strict 3NF; medicine is resolved via batch).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS sale_items (
    sale_item_id        INT UNSIGNED  NOT NULL AUTO_INCREMENT,
    sale_id             INT UNSIGNED  NOT NULL,
    batch_id            INT UNSIGNED  NOT NULL,
    quantity            INT UNSIGNED  NOT NULL,
    unit_purchase_price DECIMAL(12,2) NOT NULL,
    unit_selling_price  DECIMAL(12,2) NOT NULL,
    discount_amount     DECIMAL(12,2) NOT NULL DEFAULT 0.00,
    line_total          DECIMAL(12,2) NOT NULL,
    created_at          TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT pk_sale_items PRIMARY KEY (sale_item_id),
    CONSTRAINT uq_sale_items_sale_batch UNIQUE (sale_id, batch_id),
    CONSTRAINT fk_sale_items_sale
        FOREIGN KEY (sale_id) REFERENCES sales (sale_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT fk_sale_items_batch
        FOREIGN KEY (batch_id) REFERENCES medicine_batches (batch_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT chk_sale_items_qty CHECK (quantity > 0),
    CONSTRAINT chk_sale_items_purchase_price CHECK (unit_purchase_price >= 0.00),
    CONSTRAINT chk_sale_items_selling_price CHECK (unit_selling_price >= 0.00),
    CONSTRAINT chk_sale_items_discount CHECK (discount_amount >= 0.00),
    CONSTRAINT chk_sale_items_line_total CHECK (
        line_total >= 0.00
        AND line_total = (quantity * unit_selling_price) - discount_amount
    ),

    INDEX idx_sale_items_sale_id (sale_id),
    INDEX idx_sale_items_batch_id (batch_id)
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;

-- ----------------------------------------------------------------------------
-- 13. payments
--     Payment settlements for sales invoices (values in LKR).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS payments (
    payment_id          INT UNSIGNED                                           NOT NULL AUTO_INCREMENT,
    sale_id             INT UNSIGNED                                           NOT NULL,
    payment_method      ENUM('CASH','CARD','BANK_TRANSFER','MOBILE_PAYMENT')   NOT NULL,
    amount_due          DECIMAL(12,2)                                          NOT NULL,
    amount_paid         DECIMAL(12,2)                                          NOT NULL,
    change_amount       DECIMAL(12,2)                                          NOT NULL DEFAULT 0.00,
    reference_number    VARCHAR(80)                                            NULL,
    payment_status      ENUM('PAID','REFUNDED')                                NOT NULL DEFAULT 'PAID',
    payment_date        DATETIME                                               NOT NULL DEFAULT CURRENT_TIMESTAMP,
    received_by_user_id INT UNSIGNED                                           NOT NULL,
    created_at          TIMESTAMP                                              NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at          TIMESTAMP                                              NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,

    CONSTRAINT pk_payments PRIMARY KEY (payment_id),
    CONSTRAINT fk_payments_sale
        FOREIGN KEY (sale_id) REFERENCES sales (sale_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT fk_payments_user
        FOREIGN KEY (received_by_user_id) REFERENCES users (user_id)
        ON DELETE RESTRICT
        ON UPDATE RESTRICT,
    CONSTRAINT chk_payments_amount_due CHECK (amount_due >= 0.00),
    CONSTRAINT chk_payments_amount_paid CHECK (amount_paid >= amount_due),
    CONSTRAINT chk_payments_change CHECK (change_amount >= 0.00 AND change_amount = amount_paid - amount_due),
    CONSTRAINT chk_payments_non_cash_change CHECK (payment_method = 'CASH' OR change_amount = 0.00),

    INDEX idx_payments_sale_id (sale_id),
    INDEX idx_payments_method (payment_method),
    INDEX idx_payments_date (payment_date),
    INDEX idx_payments_received_by (received_by_user_id)
) ENGINE=InnoDB
  DEFAULT CHARSET=utf8mb4
  COLLATE=utf8mb4_unicode_ci;
