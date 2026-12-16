-- ============================================================================
-- MediCarePharmacy - Phase 02 Read-Only Verification & Report Queries
-- File: 03_test_queries.sql
-- Target RDBMS: MySQL Server 8.0+ (ONLY_FULL_GROUP_BY compatible)
-- Currency: LKR
--
-- Notes:
--   * Strictly READ-ONLY (SELECT statements only). Safe to run anytime in
--     MySQL Workbench without modifying or deleting any data.
--   * Transactional sales/payment queries return 0 rows until sales are
--     recorded in later phases, while validating joins and report expressions.
-- ============================================================================

USE medicare_pharmacy;

-- ----------------------------------------------------------------------------
-- Query 1: Table Row Count Overview (Schema & Seed Verification)
-- ----------------------------------------------------------------------------
SELECT 'roles'               AS table_name, COUNT(*) AS row_count FROM roles
UNION ALL SELECT 'users',               COUNT(*) FROM users
UNION ALL SELECT 'medicine_categories', COUNT(*) FROM medicine_categories
UNION ALL SELECT 'medicines',           COUNT(*) FROM medicines
UNION ALL SELECT 'suppliers',           COUNT(*) FROM suppliers
UNION ALL SELECT 'purchases',           COUNT(*) FROM purchases
UNION ALL SELECT 'purchase_items',      COUNT(*) FROM purchase_items
UNION ALL SELECT 'medicine_batches',    COUNT(*) FROM medicine_batches
UNION ALL SELECT 'stock_movements',     COUNT(*) FROM stock_movements
UNION ALL SELECT 'customers',           COUNT(*) FROM customers
UNION ALL SELECT 'sales',               COUNT(*) FROM sales
UNION ALL SELECT 'sale_items',          COUNT(*) FROM sale_items
UNION ALL SELECT 'payments',            COUNT(*) FROM payments;

-- ----------------------------------------------------------------------------
-- Query 2: Current Sellable Inventory Summary by Medicine
--          Excludes expired batches (expiry_date <= CURDATE()) and inactive rows.
-- ----------------------------------------------------------------------------
SELECT
    m.medicine_id,
    m.medicine_code,
    m.generic_name,
    m.brand_name,
    c.category_name,
    m.dosage_strength,
    m.dosage_form,
    m.unit_of_measure,
    m.requires_prescription,
    m.reorder_level,
    COALESCE(SUM(CASE
        WHEN b.is_active = 1 AND b.expiry_date > CURDATE() THEN b.available_quantity
        ELSE 0
    END), 0) AS sellable_quantity,
    COALESCE(SUM(CASE
        WHEN b.is_active = 1 AND b.expiry_date <= CURDATE() THEN b.available_quantity
        ELSE 0
    END), 0) AS expired_quantity
FROM medicines m
INNER JOIN medicine_categories c ON c.category_id = m.category_id
LEFT JOIN medicine_batches b ON b.medicine_id = m.medicine_id
WHERE m.is_active = 1
GROUP BY
    m.medicine_id,
    m.medicine_code,
    m.generic_name,
    m.brand_name,
    c.category_name,
    m.dosage_strength,
    m.dosage_form,
    m.unit_of_measure,
    m.requires_prescription,
    m.reorder_level
ORDER BY m.medicine_code;

-- ----------------------------------------------------------------------------
-- Query 3: Low-Stock Alert Report
--          Flags active medicines whose total sellable (non-expired) stock is
--          at or below reorder_level.
-- ----------------------------------------------------------------------------
SELECT
    m.medicine_code,
    m.generic_name,
    m.brand_name,
    m.dosage_strength,
    m.reorder_level,
    COALESCE(SUM(CASE
        WHEN b.is_active = 1 AND b.expiry_date > CURDATE() THEN b.available_quantity
        ELSE 0
    END), 0) AS sellable_quantity,
    (m.reorder_level - COALESCE(SUM(CASE
        WHEN b.is_active = 1 AND b.expiry_date > CURDATE() THEN b.available_quantity
        ELSE 0
    END), 0)) AS shortage_below_reorder
FROM medicines m
LEFT JOIN medicine_batches b ON b.medicine_id = m.medicine_id
WHERE m.is_active = 1
GROUP BY
    m.medicine_id,
    m.medicine_code,
    m.generic_name,
    m.brand_name,
    m.dosage_strength,
    m.reorder_level
HAVING sellable_quantity <= m.reorder_level
ORDER BY shortage_below_reorder DESC, m.medicine_code;

-- ----------------------------------------------------------------------------
-- Query 4: FEFO (First Expired, First Out) Sellable Batch Queue
--          Lists batches eligible for sale ordered by earliest expiry first.
--          Expired batches (expiry_date <= CURDATE()) are strictly excluded.
-- ----------------------------------------------------------------------------
SELECT
    m.medicine_code,
    m.generic_name,
    m.brand_name,
    b.batch_id,
    b.batch_number,
    b.expiry_date,
    DATEDIFF(b.expiry_date, CURDATE()) AS days_until_expiry,
    b.available_quantity,
    b.selling_price AS selling_price_lkr
FROM medicine_batches b
INNER JOIN medicines m ON m.medicine_id = b.medicine_id
WHERE m.is_active = 1
  AND b.is_active = 1
  AND b.available_quantity > 0
  AND b.expiry_date > CURDATE()
ORDER BY m.medicine_code ASC, b.expiry_date ASC, b.batch_id ASC;

-- ----------------------------------------------------------------------------
-- Query 5: Expired & Near-Expiry Batch Alert Report (Next 30 Days)
--          Identifies batches already expired or expiring within 30 days.
-- ----------------------------------------------------------------------------
SELECT
    m.medicine_code,
    m.generic_name,
    m.brand_name,
    s.supplier_name,
    b.batch_number,
    b.expiry_date,
    DATEDIFF(b.expiry_date, CURDATE()) AS days_remaining,
    b.available_quantity,
    b.purchase_price AS unit_cost_lkr,
    ROUND(b.available_quantity * b.purchase_price, 2) AS stock_cost_at_risk_lkr,
    CASE
        WHEN b.expiry_date <= CURDATE() THEN 'EXPIRED - DO NOT SELL'
        WHEN b.expiry_date <= DATE_ADD(CURDATE(), INTERVAL 30 DAY) THEN 'EXPIRING WITHIN 30 DAYS'
        ELSE 'OK'
    END AS expiry_status
FROM medicine_batches b
INNER JOIN medicines m ON m.medicine_id = b.medicine_id
INNER JOIN suppliers s ON s.supplier_id = b.supplier_id
WHERE b.is_active = 1
  AND b.available_quantity > 0
  AND b.expiry_date <= DATE_ADD(CURDATE(), INTERVAL 30 DAY)
ORDER BY b.expiry_date ASC, m.medicine_code ASC;

-- ----------------------------------------------------------------------------
-- Query 6: Inventory Valuation Summary (LKR)
--          Compares cost value vs retail value for sellable active batches.
-- ----------------------------------------------------------------------------
SELECT
    c.category_name,
    COUNT(DISTINCT m.medicine_id) AS active_medicines,
    COUNT(b.batch_id) AS sellable_batches,
    COALESCE(SUM(b.available_quantity), 0) AS total_units,
    ROUND(COALESCE(SUM(b.available_quantity * b.purchase_price), 0.00), 2) AS total_cost_value_lkr,
    ROUND(COALESCE(SUM(b.available_quantity * b.selling_price), 0.00), 2) AS total_retail_value_lkr,
    ROUND(COALESCE(SUM(b.available_quantity * (b.selling_price - b.purchase_price)), 0.00), 2) AS potential_gross_margin_lkr
FROM medicine_categories c
INNER JOIN medicines m ON m.category_id = c.category_id AND m.is_active = 1
LEFT JOIN medicine_batches b
    ON b.medicine_id = m.medicine_id
   AND b.is_active = 1
   AND b.available_quantity > 0
   AND b.expiry_date > CURDATE()
GROUP BY c.category_id, c.category_name
ORDER BY total_retail_value_lkr DESC, c.category_name;

-- ----------------------------------------------------------------------------
-- Query 7: Stock Movement Reconciliation Check
--          Verifies that medicine_batches.available_quantity matches the net
--          sum of stock_movements.quantity_change (variance should always be 0).
-- ----------------------------------------------------------------------------
SELECT
    b.batch_id,
    m.medicine_code,
    b.batch_number,
    b.available_quantity AS batch_available_qty,
    COALESCE(SUM(sm.quantity_change), 0) AS ledger_net_qty,
    (b.available_quantity - COALESCE(SUM(sm.quantity_change), 0)) AS variance
FROM medicine_batches b
INNER JOIN medicines m ON m.medicine_id = b.medicine_id
LEFT JOIN stock_movements sm ON sm.batch_id = b.batch_id
GROUP BY b.batch_id, m.medicine_code, b.batch_number, b.available_quantity
ORDER BY ABS(b.available_quantity - COALESCE(SUM(sm.quantity_change), 0)) DESC, b.batch_id ASC;

-- ----------------------------------------------------------------------------
-- Query 8: Daily Sales & Gross Profit Report Readiness (LKR)
--          Uses historical unit_purchase_price and unit_selling_price stored
--          in sale_items so future price changes never distort past profit.
-- ----------------------------------------------------------------------------
SELECT
    DATE(s.sale_date) AS sale_day,
    COUNT(DISTINCT s.sale_id) AS invoice_count,
    ROUND(COALESCE(SUM(si.quantity * si.unit_selling_price), 0.00), 2) AS gross_sales_lkr,
    ROUND(COALESCE(SUM(si.discount_amount), 0.00), 2) AS line_discounts_lkr,
    ROUND(COALESCE(SUM(si.line_total), 0.00), 2) AS net_line_sales_lkr,
    ROUND(COALESCE(SUM(si.quantity * si.unit_purchase_price), 0.00), 2) AS historical_cogs_lkr,
    ROUND(COALESCE(SUM(si.line_total - (si.quantity * si.unit_purchase_price)), 0.00), 2) AS estimated_gross_profit_lkr
FROM sales s
INNER JOIN sale_items si ON si.sale_id = s.sale_id
WHERE s.status = 'COMPLETED'
GROUP BY DATE(s.sale_date)
ORDER BY sale_day DESC;

-- ----------------------------------------------------------------------------
-- Query 9: Payment Method Collection Summary Report Readiness (LKR)
-- ----------------------------------------------------------------------------
SELECT
    p.payment_method,
    COUNT(p.payment_id) AS payment_count,
    ROUND(COALESCE(SUM(p.amount_due), 0.00), 2) AS net_collected_lkr,
    ROUND(COALESCE(SUM(p.amount_paid), 0.00), 2) AS total_tendered_lkr,
    ROUND(COALESCE(SUM(p.change_amount), 0.00), 2) AS total_change_given_lkr
FROM payments p
INNER JOIN sales s ON s.sale_id = p.sale_id
WHERE s.status = 'COMPLETED'
  AND p.payment_status = 'PAID'
GROUP BY p.payment_method
ORDER BY net_collected_lkr DESC;

-- ----------------------------------------------------------------------------
-- Query 10: Top-Selling Medicines Report Readiness (LKR)
-- ----------------------------------------------------------------------------
SELECT
    m.medicine_code,
    m.generic_name,
    m.brand_name,
    COALESCE(SUM(si.quantity), 0) AS total_units_sold,
    ROUND(COALESCE(SUM(si.line_total), 0.00), 2) AS total_revenue_lkr
FROM sale_items si
INNER JOIN sales s ON s.sale_id = si.sale_id
INNER JOIN medicine_batches b ON b.batch_id = si.batch_id
INNER JOIN medicines m ON m.medicine_id = b.medicine_id
WHERE s.status = 'COMPLETED'
GROUP BY m.medicine_id, m.medicine_code, m.generic_name, m.brand_name
ORDER BY total_units_sold DESC, total_revenue_lkr DESC
LIMIT 20;
