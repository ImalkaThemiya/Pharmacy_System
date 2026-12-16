# MediCarePharmacy — Entity Relationship Diagram (ERD)

This diagram illustrates the 13 normalized (3NF) tables in the `medicare_pharmacy` MySQL database (`InnoDB`, `utf8mb4`), including primary keys (`PK`), foreign keys (`FK`), unique keys (`UK`), and relationship cardinalities.

```mermaid
erDiagram
    ROLES ||--o{ USERS : "assigns"
    MEDICINE_CATEGORIES ||--o{ MEDICINES : "classifies"
    MEDICINES ||--o{ PURCHASE_ITEMS : "ordered in"
    MEDICINES ||--o{ MEDICINE_BATCHES : "stocked as"
    SUPPLIERS ||--o{ PURCHASES : "supplies"
    SUPPLIERS ||--o{ MEDICINE_BATCHES : "originates"
    USERS ||--o{ PURCHASES : "records"
    PURCHASES ||--|{ PURCHASE_ITEMS : "contains"
    PURCHASE_ITEMS |o--o| MEDICINE_BATCHES : "creates"
    MEDICINE_BATCHES ||--o{ STOCK_MOVEMENTS : "audited by"
    USERS |o--o{ STOCK_MOVEMENTS : "performs"
    USERS ||--o{ SALES : "processes as cashier"
    CUSTOMERS |o--o{ SALES : "purchases"
    SALES ||--|{ SALE_ITEMS : "contains"
    MEDICINE_BATCHES ||--o{ SALE_ITEMS : "dispensed in"
    SALES ||--o{ PAYMENTS : "settled by"
    USERS ||--o{ PAYMENTS : "receives"

    ROLES {
        INT role_id PK
        VARCHAR role_name UK
        VARCHAR description
        TINYINT is_active
        TIMESTAMP created_at
        TIMESTAMP updated_at
    }

    USERS {
        INT user_id PK
        INT role_id FK
        VARCHAR username UK
        VARCHAR password_hash
        VARCHAR full_name
        VARCHAR email UK
        VARCHAR phone
        TINYINT is_active
        DATETIME last_login_at
        TIMESTAMP created_at
        TIMESTAMP updated_at
    }

    MEDICINE_CATEGORIES {
        INT category_id PK
        VARCHAR category_name UK
        VARCHAR description
        TINYINT is_active
        TIMESTAMP created_at
        TIMESTAMP updated_at
    }

    MEDICINES {
        INT medicine_id PK
        VARCHAR medicine_code UK
        INT category_id FK
        VARCHAR generic_name
        VARCHAR brand_name
        VARCHAR dosage_strength
        VARCHAR dosage_form
        VARCHAR unit_of_measure
        INT reorder_level
        TINYINT requires_prescription
        VARCHAR barcode UK
        TINYINT is_active
        TIMESTAMP created_at
        TIMESTAMP updated_at
    }

    SUPPLIERS {
        INT supplier_id PK
        VARCHAR supplier_code UK
        VARCHAR supplier_name UK
        VARCHAR contact_person
        VARCHAR phone
        VARCHAR email
        VARCHAR address
        TINYINT is_active
        TIMESTAMP created_at
        TIMESTAMP updated_at
    }

    PURCHASES {
        INT purchase_id PK
        VARCHAR purchase_number UK
        INT supplier_id FK
        INT recorded_by_user_id FK
        VARCHAR supplier_invoice_number
        DATETIME purchase_date
        DECIMAL subtotal_amount
        DECIMAL discount_amount
        DECIMAL total_amount
        ENUM status
        VARCHAR notes
        TIMESTAMP created_at
        TIMESTAMP updated_at
    }

    PURCHASE_ITEMS {
        INT purchase_item_id PK
        INT purchase_id FK
        INT medicine_id FK
        VARCHAR batch_number
        DATE manufacture_date
        DATE expiry_date
        INT quantity
        DECIMAL unit_purchase_price
        DECIMAL unit_selling_price
        DECIMAL line_total
        TIMESTAMP created_at
    }

    MEDICINE_BATCHES {
        INT batch_id PK
        INT medicine_id FK
        INT supplier_id FK
        INT purchase_item_id FK
        VARCHAR batch_number
        DATE manufacture_date
        DATE expiry_date
        DECIMAL purchase_price
        DECIMAL selling_price
        INT received_quantity
        INT available_quantity
        TINYINT is_active
        TIMESTAMP created_at
        TIMESTAMP updated_at
    }

    STOCK_MOVEMENTS {
        BIGINT movement_id PK
        INT batch_id FK
        ENUM movement_type
        INT quantity_change
        INT quantity_before
        INT quantity_after
        ENUM reference_type
        INT reference_id
        INT performed_by_user_id FK
        VARCHAR reason
        DATETIME movement_date
        TIMESTAMP created_at
    }

    CUSTOMERS {
        INT customer_id PK
        VARCHAR full_name
        VARCHAR phone UK
        VARCHAR email
        VARCHAR address
        TINYINT is_active
        TIMESTAMP created_at
        TIMESTAMP updated_at
    }

    SALES {
        INT sale_id PK
        VARCHAR invoice_number UK
        INT cashier_user_id FK
        INT customer_id FK
        DATETIME sale_date
        DECIMAL subtotal_amount
        DECIMAL discount_amount
        DECIMAL total_amount
        ENUM status
        VARCHAR notes
        TIMESTAMP created_at
        TIMESTAMP updated_at
    }

    SALE_ITEMS {
        INT sale_item_id PK
        INT sale_id FK
        INT batch_id FK
        INT quantity
        DECIMAL unit_purchase_price
        DECIMAL unit_selling_price
        DECIMAL discount_amount
        DECIMAL line_total
        TIMESTAMP created_at
    }

    PAYMENTS {
        INT payment_id PK
        INT sale_id FK
        ENUM payment_method
        DECIMAL amount_due
        DECIMAL amount_paid
        DECIMAL change_amount
        VARCHAR reference_number
        ENUM payment_status
        DATETIME payment_date
        INT received_by_user_id FK
        TIMESTAMP created_at
        TIMESTAMP updated_at
    }
```

## Key Relationship Summary

| Parent Table | Child Table | Relationship | Referential Integrity | Purpose |
| :--- | :--- | :--- | :--- | :--- |
| `roles` | `users` | `1 : N` | `ON DELETE RESTRICT` | Every user is assigned one active role. |
| `medicine_categories` | `medicines` | `1 : N` | `ON DELETE RESTRICT` | Classifies medicines into therapeutic groups. |
| `suppliers` | `purchases` | `1 : N` | `ON DELETE RESTRICT` | Tracks which supplier fulfilled each purchase order. |
| `users` | `purchases` | `1 : N` | `ON DELETE RESTRICT` | Audits which staff member recorded each purchase. |
| `purchases` | `purchase_items` | `1 : N` | `ON DELETE RESTRICT` | Line items (medicine batches) inside a supplier purchase. |
| `medicines` | `purchase_items` | `1 : N` | `ON DELETE RESTRICT` | Links each purchase line to the catalog medicine. |
| `purchase_items` | `medicine_batches` | `0..1 : 0..1` | `ON DELETE RESTRICT` | Links a batch back to its originating purchase line (`NULL` for opening stock). |
| `medicines` | `medicine_batches` | `1 : N` | `ON DELETE RESTRICT` | Supports multiple physical batches per medicine with distinct expiry dates and prices. |
| `suppliers` | `medicine_batches` | `1 : N` | `ON DELETE RESTRICT` | Retains supplier traceability even for opening stock batches without a purchase header. |
| `medicine_batches` | `stock_movements` | `1 : N` | `ON DELETE RESTRICT` | Immutable audit ledger for every change to `available_quantity`. |
| `users` | `stock_movements` | `0..1 : N` | `ON DELETE RESTRICT` | Records the user who performed the stock movement (`NULL` only for initial seed balances). |
| `users` | `sales` | `1 : N` | `ON DELETE RESTRICT` | Records the cashier responsible for the invoice. |
| `customers` | `sales` | `0..1 : N` | `ON DELETE RESTRICT` | Optional customer link (`NULL` for walk-in cash customers). |
| `sales` | `sale_items` | `1 : N` | `ON DELETE RESTRICT` | Supports multiple medicines and batches within a single invoice. |
| `medicine_batches` | `sale_items` | `1 : N` | `ON DELETE RESTRICT` | Dispenses stock at exact batch level (strict 3NF; medicine is resolved through the batch). |
| `sales` | `payments` | `1 : N` | `ON DELETE RESTRICT` | Records payment settlement(s) and cash change per invoice. |
| `users` | `payments` | `1 : N` | `ON DELETE RESTRICT` | Audits which staff member received the payment. |
