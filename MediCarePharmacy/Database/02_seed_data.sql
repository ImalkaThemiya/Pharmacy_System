-- ============================================================================
-- MediCarePharmacy - Phase 02 Safe Development Seed Data
-- File: 02_seed_data.sql
-- Target RDBMS: MySQL Server 8.0+ (InnoDB, utf8mb4)
-- Currency: LKR
--
-- Safety & Security Guarantees:
--   * Uses INSERT IGNORE / NOT EXISTS so the script is non-destructive and
--     safe to re-run in MySQL Workbench without duplicating or deleting data.
--   * Does NOT insert any rows into `users` (no plaintext or hardcoded default
--     passwords). User accounts will be created securely in Phase 03 with
--     salted password hashing.
--   * Contains only fictional sample business records (no real personal data).
--   * Uses dates relative to CURDATE() so FEFO, near-expiry, expired, and
--     low-stock verification scenarios remain valid whenever executed.
-- ============================================================================

USE medicare_pharmacy;

-- ----------------------------------------------------------------------------
-- 1. Roles
-- ----------------------------------------------------------------------------
INSERT IGNORE INTO roles (role_name, description, is_active) VALUES
    ('Administrator',     'Full system administration including user/role management, master catalog, purchases, inventory adjustments, sales, and all reports.', 1),
    ('Pharmacist',        'Manages medicine catalog, suppliers, purchases, batch inventory, expiry write-offs, stock adjustments, and inventory/expiry reports.', 1),
    ('Cashier',           'Processes point-of-sale billing, customer lookups, payment collection, receipt generation, and own-shift sales summaries.', 1),
    ('Inventory Manager', 'Manages inventory, suppliers and purchases.', 1);

-- ----------------------------------------------------------------------------
-- 2. Medicine Categories
-- ----------------------------------------------------------------------------
INSERT IGNORE INTO medicine_categories (category_name, description, is_active) VALUES
    ('Analgesics & Antipyretics', 'Pain relief and fever-reducing medicines.', 1),
    ('Antibiotics',               'Prescription antibacterial medications.', 1),
    ('Antihistamines',            'Allergy and hay-fever relief medications.', 1),
    ('Cardiovascular',            'Blood pressure, cholesterol, and heart care medicines.', 1),
    ('Antidiabetics',             'Blood glucose control medications.', 1),
    ('Gastrointestinal',          'Antacids, proton-pump inhibitors, and digestive care.', 1),
    ('Respiratory',               'Asthma, bronchodilator, and cough relief products.', 1),
    ('Vitamins & Supplements',    'Nutritional supplements and multivitamins.', 1);

-- ----------------------------------------------------------------------------
-- 3. Suppliers (Fictional sample distributors for local coursework testing)
-- ----------------------------------------------------------------------------
INSERT IGNORE INTO suppliers (supplier_code, supplier_name, contact_person, phone, email, address, is_active) VALUES
    ('SUP-001', 'Lanka MedTech Distributors (Sample)', 'Operations Desk',    '011-000-0101', 'orders@lankamedtech.example',    '100 Sample Industrial Ave, Colombo 03', 1),
    ('SUP-002', 'Ceylon Pharma Supply Co. (Sample)',   'Procurement Office', '011-000-0102', 'supply@ceylonpharma.example',    '200 Sample Commerce Rd, Colombo 10',    1),
    ('SUP-003', 'Serendib HealthCare Imports (Sample)','Distribution Desk',  '081-000-0103', 'sales@serendibhealth.example',   '45 Sample Peradeniya Rd, Kandy',        1);

-- ----------------------------------------------------------------------------
-- 4. Medicines (Master catalog - prices & stock live in medicine_batches)
-- ----------------------------------------------------------------------------
INSERT IGNORE INTO medicines (
    medicine_code, category_id, generic_name, brand_name,
    dosage_strength, dosage_form, unit_of_measure,
    reorder_level, requires_prescription, barcode, is_active
) VALUES
    (
        'MED-0001',
        (SELECT category_id FROM medicine_categories WHERE category_name = 'Analgesics & Antipyretics'),
        'Paracetamol', 'Panadol', '500 mg', 'Tablet', 'Tablet',
        100, 0, '8900001000011', 1
    ),
    (
        'MED-0002',
        (SELECT category_id FROM medicine_categories WHERE category_name = 'Antibiotics'),
        'Amoxicillin', 'Amoxil', '500 mg', 'Capsule', 'Capsule',
        60, 1, '8900001000028', 1
    ),
    (
        'MED-0003',
        (SELECT category_id FROM medicine_categories WHERE category_name = 'Antihistamines'),
        'Cetirizine', 'Zyrtec', '10 mg', 'Tablet', 'Tablet',
        50, 0, '8900001000035', 1
    ),
    (
        'MED-0004',
        (SELECT category_id FROM medicine_categories WHERE category_name = 'Gastrointestinal'),
        'Omeprazole', 'Losec', '20 mg', 'Capsule', 'Capsule',
        40, 1, '8900001000042', 1
    ),
    (
        'MED-0005',
        (SELECT category_id FROM medicine_categories WHERE category_name = 'Antidiabetics'),
        'Metformin Hydrochloride', 'Glucophage', '500 mg', 'Tablet', 'Tablet',
        80, 1, '8900001000059', 1
    ),
    (
        'MED-0006',
        (SELECT category_id FROM medicine_categories WHERE category_name = 'Cardiovascular'),
        'Atorvastatin', 'Lipitor', '10 mg', 'Tablet', 'Tablet',
        50, 1, '8900001000066', 1
    ),
    (
        'MED-0007',
        (SELECT category_id FROM medicine_categories WHERE category_name = 'Respiratory'),
        'Salbutamol', 'Ventolin', '100 mcg/dose', 'Inhaler', 'Inhaler',
        15, 1, NULL, 1
    ),
    (
        'MED-0008',
        (SELECT category_id FROM medicine_categories WHERE category_name = 'Vitamins & Supplements'),
        'Ascorbic Acid (Vitamin C)', 'Celin', '500 mg', 'Tablet', 'Tablet',
        60, 0, NULL, 1
    );

-- ----------------------------------------------------------------------------
-- 5. Medicine Batches (Opening sample stock in LKR)
--    Designed to demonstrate:
--      * Multiple batches per medicine with distinct prices & expiry (FEFO)
--      * Near-expiry batches (expiring within 30 days)
--      * Expired batch (expired 15 days ago - ineligible for sale)
--      * Low-stock medicine (MED-0007 below reorder level of 15)
-- ----------------------------------------------------------------------------
INSERT IGNORE INTO medicine_batches (
    medicine_id, supplier_id, purchase_item_id, batch_number,
    manufacture_date, expiry_date,
    purchase_price, selling_price,
    received_quantity, available_quantity, is_active
) VALUES
    -- MED-0001 Paracetamol: two valid batches (different expiry & pricing -> FEFO)
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0001'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-001'),
        NULL, 'PCM-2026-A1',
        DATE_SUB(CURDATE(), INTERVAL 180 DAY),
        DATE_ADD(CURDATE(), INTERVAL 90 DAY),
        4.50, 7.00, 200, 140, 1
    ),
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0001'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-002'),
        NULL, 'PCM-2026-B2',
        DATE_SUB(CURDATE(), INTERVAL 60 DAY),
        DATE_ADD(CURDATE(), INTERVAL 365 DAY),
        5.00, 7.50, 300, 300, 1
    ),

    -- MED-0002 Amoxicillin: one near-expiry batch (20 days) + one fresh batch (300 days)
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0002'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-001'),
        NULL, 'AMX-2025-N1',
        DATE_SUB(CURDATE(), INTERVAL 340 DAY),
        DATE_ADD(CURDATE(), INTERVAL 20 DAY),
        18.00, 26.00, 100, 35, 1
    ),
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0002'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-001'),
        NULL, 'AMX-2026-F2',
        DATE_SUB(CURDATE(), INTERVAL 45 DAY),
        DATE_ADD(CURDATE(), INTERVAL 300 DAY),
        19.50, 28.00, 150, 150, 1
    ),

    -- MED-0003 Cetirizine: one expired batch (ineligible for sale) + one valid batch
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0003'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-002'),
        NULL, 'CTZ-2024-EXP',
        DATE_SUB(CURDATE(), INTERVAL 380 DAY),
        DATE_SUB(CURDATE(), INTERVAL 15 DAY),
        6.00, 10.00, 50, 12, 1
    ),
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0003'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-002'),
        NULL, 'CTZ-2026-V1',
        DATE_SUB(CURDATE(), INTERVAL 30 DAY),
        DATE_ADD(CURDATE(), INTERVAL 270 DAY),
        6.50, 11.00, 120, 120, 1
    ),

    -- MED-0004 Omeprazole: valid batch + near-expiry batch (12 days)
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0004'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-003'),
        NULL, 'OMP-2025-N1',
        DATE_SUB(CURDATE(), INTERVAL 350 DAY),
        DATE_ADD(CURDATE(), INTERVAL 12 DAY),
        14.00, 22.00, 80, 25, 1
    ),
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0004'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-003'),
        NULL, 'OMP-2026-V2',
        DATE_SUB(CURDATE(), INTERVAL 20 DAY),
        DATE_ADD(CURDATE(), INTERVAL 420 DAY),
        15.00, 24.00, 100, 100, 1
    ),

    -- MED-0005 Metformin: healthy stock
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0005'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-001'),
        NULL, 'MET-2026-A1',
        DATE_SUB(CURDATE(), INTERVAL 50 DAY),
        DATE_ADD(CURDATE(), INTERVAL 320 DAY),
        9.00, 14.50, 250, 220, 1
    ),

    -- MED-0006 Atorvastatin: low stock (30 available < reorder_level 50)
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0006'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-003'),
        NULL, 'ATV-2026-L1',
        DATE_SUB(CURDATE(), INTERVAL 75 DAY),
        DATE_ADD(CURDATE(), INTERVAL 240 DAY),
        22.00, 35.00, 100, 30, 1
    ),

    -- MED-0007 Salbutamol Inhaler: critically low stock (6 available < reorder_level 15)
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0007'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-002'),
        NULL, 'SLB-2026-L1',
        DATE_SUB(CURDATE(), INTERVAL 40 DAY),
        DATE_ADD(CURDATE(), INTERVAL 290 DAY),
        980.00, 1350.00, 20, 6, 1
    ),

    -- MED-0008 Vitamin C: healthy stock
    (
        (SELECT medicine_id FROM medicines WHERE medicine_code = 'MED-0008'),
        (SELECT supplier_id FROM suppliers WHERE supplier_code = 'SUP-001'),
        NULL, 'VTC-2026-A1',
        DATE_SUB(CURDATE(), INTERVAL 30 DAY),
        DATE_ADD(CURDATE(), INTERVAL 360 DAY),
        8.50, 15.00, 180, 180, 1
    );

-- ----------------------------------------------------------------------------
-- 6. Opening Stock Movements (Reconciles stock_movements ledger with batches)
--    Idempotent: inserts only for batches that do not yet have an OPENING_STOCK row.
-- ----------------------------------------------------------------------------
INSERT INTO stock_movements (
    batch_id,
    movement_type,
    quantity_change,
    quantity_before,
    quantity_after,
    reference_type,
    reference_id,
    performed_by_user_id,
    reason
)
SELECT
    b.batch_id,
    'OPENING_STOCK',
    b.available_quantity,
    0,
    b.available_quantity,
    'OPENING',
    NULL,
    NULL,
    'Initial development seed opening balance'
FROM medicine_batches b
WHERE b.available_quantity > 0
  AND NOT EXISTS (
      SELECT 1
      FROM stock_movements sm
      WHERE sm.batch_id = b.batch_id
        AND sm.movement_type = 'OPENING_STOCK'
  );

-- ----------------------------------------------------------------------------
-- 7. Sample Customers (Fictional placeholder profiles)
-- ----------------------------------------------------------------------------
INSERT IGNORE INTO customers (full_name, phone, email, address, is_active) VALUES
    ('Sample Customer A', '070-000-0001', 'customer.a@example.com', '12 Sample Main St, Colombo', 1),
    ('Sample Customer B', '070-000-0002', 'customer.b@example.com', '34 Sample Temple Rd, Kandy',  1);

-- ----------------------------------------------------------------------------
-- NOTE ON USERS:
--   No rows are seeded into `users` in this script to ensure plaintext or
--   hardcoded default passwords are never committed to source control.
--   In Phase 03, the application will provide secure first-time Administrator
--   account provisioning using salted password hashing.
-- ----------------------------------------------------------------------------
