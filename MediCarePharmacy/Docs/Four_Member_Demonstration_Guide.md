# MediCarePharmacy — Four-Member Coursework Demonstration Guide

This guide provides a structured, end-to-end demonstration script for all four group members showcasing the integrated **MediCarePharmacy** WPF application across all four roles (**Administrator**, **Pharmacist**, **Inventory Manager**, and **Cashier**).

---

## 0. Pre-Demonstration Setup Checklist

1. **MySQL Server Running:** Confirm MySQL 8.0+ is running on `localhost:3306` with database `medicare_pharmacy`.
2. **Apply Migration 04 (One-Time):** Execute `MediCarePharmacy/Database/04_add_inventory_manager_role.sql` in MySQL Workbench and verify all 4 active roles exist (`Administrator`, `Pharmacist`, `Inventory Manager`, `Cashier`).
3. **Environment Variable Configured:** Ensure `MEDICARE_DB_PASSWORD` is set in Windows User Environment Variables (never hardcode passwords in source code).
4. **Verify Clean Build:** Confirm `MediCarePharmacy.slnx` builds with 0 errors in Visual Studio Community 2026 (`Debug` or `Release`).
5. **Prepare Demo Accounts (via Administrator UI):** Before the presentation—or live during Member 01's segment—create one active test account for each of the four roles using strong passwords. Do not share or commit passwords in Git.

---

## 1. Member 01 — Authentication, RBAC, User Administration & Settings (`Administrator`)

1. **Sign In:** Launch `MediCarePharmacy` and sign in with the **Administrator** account.
2. **Administrator Dashboard:** Point out the 10-item sidebar, common **Account** footer (**My Profile**, **Change Password**, **Logout**), and live business-wide KPIs (**Today's Sales**, **Total Medicines**, **Total Users**, **Low-Stock Items**, **Expiring Batches**, Monthly Revenue/Gross Profit, 7-Day Sales Trend, Inventory Alerts, and Purchasing Overview).
3. **User Management (`Users`):**
   - Open **Users** and click **Add User** to show all four roles dynamically loaded from MySQL (`Administrator`, `Pharmacist`, `Inventory Manager`, `Cashier`).
   - Show creating/editing a staff account and point out self-demotion and last-Administrator protections.
4. **Application Settings (`Settings`):** Open **Settings** to demonstrate pharmacy header details (used on invoices), date format, default CSV export directory, inactivity auto-lock timeout, and non-sensitive MySQL connectivity diagnostics.
5. **Profile & Security:** Click **My Profile** and **Change Password** in the sidebar footer, then click **Logout** (demonstrating full session and cached view cleanup).

---

## 2. Member 02 — Medicine Catalog, Categories, Batch Monitoring & Expiry (`Pharmacist`)

1. **Sign In as Pharmacist:** Show that the sidebar dynamically shrinks to **6 destinations** (**Dashboard**, **Medicines**, **Inventory**, **Sales / POS**, **Customers**, **Reports**) — **Suppliers**, **Purchases**, **Users**, and **Settings** are hidden.
2. **Pharmacist Dashboard:** Highlight **Total Active Medicines**, **Sellable Stock**, **Expired Batches**, **Near-Expiry Batches (30d)**, **Low-Stock Medicines**, **Out-of-Stock Medicines**, and Medicine quick actions (`Manage Medicines`, `Manage Categories`, `Monitor Inventory`, `Inventory Reports`). Confirm zero purchase expenditure or store-wide financial revenue is shown.
3. **Categories & Medicines (`Medicines`):**
   - Open **Categories** tab and create or inspect a category.
   - Open **Medicine Catalog** tab and register a new OTC medicine (e.g., an Oral Rehydration Sachet with `Requires Prescription = No` and a barcode). Note that stock cannot be typed directly on the medicine form (derived strictly from `medicine_batches`).
4. **Inventory Monitoring (`Inventory`):**
   - Open **Inventory Overview**, **Batches & Stock**, and **Expiry & Stock Alerts**.
   - Show that **Adjust Stock** and **Dispose Stock** buttons are hidden/restricted for Pharmacist (separation of duties), while **Edit** (permissible selling price/metadata) works on batches.
5. **Reports (`Reports`):** Open **Reports** and show that **only Inventory Reports** is visible (Purchasing and Financial tabs are hidden and blocked). Sign out.

---

## 3. Member 03 — Suppliers, Purchases, Stock Receiving & Adjustments (`Inventory Manager`)

1. **Sign In as Inventory Manager:** Show the **5-item sidebar** (**Dashboard**, **Inventory**, **Suppliers**, **Purchases**, **Reports**) — **Medicines** admin, **Sales / POS**, **Customers**, **Users**, and **Settings** are hidden.
2. **Inventory Manager Dashboard:** Point out **Available Stock**, **Active Batches**, **Low-Stock Medicines**, **Expiring Batches**, **Active Suppliers**, **Recently Received Batches**, **Inventory Alerts**, and **Suppliers & Purchasing Overview** — with zero sales revenue or gross profit.
3. **Supplier Management (`Suppliers`):** Register a new active supplier (or view an existing supplier's details and purchase history).
4. **Record Purchase & Receive Stock (`Purchases`):**
   - Click **New Purchase**, select the supplier, search for the medicine registered by the Pharmacist, enter batch number, manufacture/expiry dates, quantity, unit purchase price, and unit selling price.
   - Submit the purchase to demonstrate atomic MySQL transaction processing (creates `purchases` + `purchase_items` + `medicine_batches` + `PURCHASE_IN` in `stock_movements`).
5. **Inventory & Stock Adjustment (`Inventory`):**
   - Show the newly received batch in **Batches & Stock** and perform an authorized **Adjust Stock** (`ADJUSTMENT_OUT` with mandatory reason) to prove atomic stock + ledger logging.
   - Open **Stock Movements** (read-only audit trail) to show `PURCHASE_IN` and `ADJUSTMENT_OUT` entries.
6. **Reports (`Reports`):** Open **Reports** and confirm **Inventory Reports** and **Purchase Reports** are visible (with CSV export), while **Financial Reports** is hidden. Sign out.

---

## 4. Member 04 — Customers, POS Checkout, Invoices & Financial Reporting (`Cashier` + `Administrator`)

1. **Sign In as Cashier:** Show the focused **3-item sidebar** (**Dashboard**, **Sales / POS**, **Customers**). Confirm **Inventory**, **Suppliers**, **Purchases**, **Users**, **Reports**, and **Settings** are hidden.
2. **Cashier Dashboard:** Highlight **My Sales Today (LKR)**, **My Completed Transactions**, **My Payment Summary**, **My Recent Invoices**, and quick actions (**Open POS**, **+ Add Customer**). Explain that SQL queries filter strictly by the signed-in Cashier's `UserId`.
3. **Customer Management (`Customers`):** Add a customer (or use `+ Add Customer` from the Dashboard) and show duplicate phone rejection / optional blank phone normalization to `NULL`.
4. **Point of Sale (`Sales / POS`):**
   - Search the medicine by generic/brand name or barcode and add it to the cart (showing live FEFO batch allocation preview).
   - Optionally attempt adding an Rx medicine to show the fail-closed prescription verification block.
   - Select the customer (or Walk-In Customer), click **Proceed to Payment**, enter Cash received (showing automatic change calculation), and complete checkout (atomic `sales` + `sale_items` + FEFO `SALE_OUT` + `payments`).
5. **Invoice & Own History:** Preview/print the customer invoice (historical selling price, zero acquisition cost/profit) and open **Sales History** to show own-account filtering and no **Void Sale** button. Sign out.
6. **Final Admin Financial & Reconciliation Sign-Off (`Administrator`):**
   - Sign back in as **Administrator**.
   - Open **Reports -> Financial Reports** to display live store-wide Revenue, Historical COGS, Gross Profit, Payment Method Breakdown, and CSV export.
   - Open **Reports -> Inventory Reports -> Stock Reconciliation** to confirm **0 variance** across every batch across the entire Purchase -> Adjustment -> FEFO Sale lifecycle.
