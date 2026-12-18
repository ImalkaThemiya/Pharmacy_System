-- ============================================================================
-- MediCarePharmacy — Migration 04: Add Inventory Manager Role
-- File: 04_add_inventory_manager_role.sql
-- Target RDBMS: MySQL Server 8.0+ (InnoDB, utf8mb4)
--
-- Safety Guarantees:
--   * Idempotent: uses INSERT ... WHERE NOT EXISTS keyed on role_name so it
--     can be re-run safely in MySQL Workbench without errors or duplicates.
--   * Does NOT hardcode role_id (uses AUTO_INCREMENT and canonical role_name).
--   * Does NOT drop tables, alter schema structure, or modify existing users.
-- ============================================================================

USE medicare_pharmacy;

INSERT INTO roles (role_name, description, is_active)
SELECT
    'Inventory Manager',
    'Manages inventory, suppliers and purchases.',
    1
WHERE NOT EXISTS (
    SELECT 1
    FROM roles
    WHERE role_name = 'Inventory Manager'
);

-- Verification query (read-only): confirm all four active system roles exist
SELECT role_id, role_name, is_active, description
FROM roles
ORDER BY role_id ASC;
