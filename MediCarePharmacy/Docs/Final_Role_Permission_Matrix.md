# MediCarePharmacy — Final Four-Role Permission Matrix

**Branch:** `inventory-manager-role` (target integration branch: `dev1`)  
**Source of Truth:** `MediCarePharmacy/Models/Permission.cs`, `MediCarePharmacy/Models/SystemRole.cs`, `MediCarePharmacy/Services/Auth/RolePermissionMatrix.cs`, `MediCarePharmacy/Database/04_add_inventory_manager_role.sql`

---

## 1. System Roles

Roles are resolved strictly by canonical role name (`SystemRoleNames`) from the MySQL `roles` table—never by hardcoded numeric `role_id` values:

| Role | `SystemRole` Enum | Primary Responsibility |
| :--- | :--- | :--- |
| **Administrator** | `SystemRole.Administrator` | Full system administration, user/role management, system settings, financial reporting, authorized sale voiding, and oversight across all pharmacy modules. |
| **Pharmacist** | `SystemRole.Pharmacist` | Medicine master catalog, category administration, inventory & expiry monitoring, permissible batch metadata updates, inventory reports, customers, and authorized POS dispensing. |
| **Inventory Manager** | `SystemRole.InventoryManager` | Full inventory/batch management, authorized stock adjustments, expired-stock disposal, stock movement audit trail, suppliers, purchases, stock receiving, and inventory/purchase reports. |
| **Cashier** | `SystemRole.Cashier` | Front-desk POS billing, medicine lookup for sales, customer management, payment recording, invoice generation, and personal sales history / own-shift summaries. |

---

## 2. Complete Permission Matrix (`Models/Permission.cs`)

| # | Permission | Scope / Operation | Administrator | Pharmacist | Inventory Manager | Cashier |
| :-: | :--- | :--- | :---: | :---: | :---: | :---: |
| 1 | `AccessDashboard` | Open Dashboard shell view | Allow | Allow | Allow | Allow |
| 2 | `ViewMedicines` | Medicine lookup (POS / Inventory / Purchases) | Allow | Allow | Allow | Allow |
| 3 | `ManageMedicines` | Create, edit, deactivate medicines | Allow | Allow | **Deny** | **Deny** |
| 4 | `ManageCategories` | Create, edit, deactivate medicine categories | Allow | Allow | **Deny** | **Deny** |
| 5 | `ViewInventory` | Open Inventory workspace, monitor stock/alerts/movements | Allow | Allow | Allow | **Deny** |
| 6 | `ManageInventory` | Edit permissible batch metadata & selling price | Allow | Allow | Allow | **Deny** |
| 7 | `AdjustStock` | Perform manual `ADJUSTMENT_IN` / `ADJUSTMENT_OUT` | Allow | **Deny** | Allow | **Deny** |
| 8 | `ManageExpiry` | Perform `EXPIRED_WRITE_OFF` expired-stock disposal | Allow | **Deny** | Allow | **Deny** |
| 9 | `ManageSuppliers` | Create, view, edit, activate/deactivate suppliers | Allow | **Deny** | Allow | **Deny** |
| 10 | `ManagePurchases` | Create purchases & view purchase history/details | Allow | **Deny** | Allow | **Deny** |
| 11 | `ReceiveStock` | Receive supplier batches (`PURCHASE_IN`) | Allow | **Deny** | Allow | **Deny** |
| 12 | `ProcessSales` | POS checkout, billing, invoices, own sales history | Allow | Allow | **Deny** | Allow |
| 13 | `ManageCustomers` | Create, view, edit, activate/deactivate customers | Allow | Allow | **Deny** | Allow |
| 14 | `ManagePayments` | Record Cash / Card / Bank Transfer / Mobile payments | Allow | Allow | **Deny** | Allow |
| 15 | `VoidSales` | Full-sale voiding & refund status recording | Allow | **Deny** | **Deny** | **Deny** |
| 16 | `ViewInventoryReports` | Inventory reports & dashboard inventory alerts | Allow | Allow | Allow | **Deny** |
| 17 | `ViewPurchaseReports` | Purchase reports & dashboard purchasing metrics | Allow | **Deny** | Allow | **Deny** |
| 18 | `ViewFinancialReports` | Store-wide revenue, COGS, gross profit & all-cashier sales | Allow | **Deny** | **Deny** | **Deny** |
| 19 | `ManageUsers` | User CRUD, role assignment, admin password resets | Allow | **Deny** | **Deny** | **Deny** |
| 20 | `ManageOwnProfile` | My Profile, personal contact updates & own password change | Allow | Allow | Allow | Allow |
| 21 | `ManageApplicationSettings` | Application settings & DB diagnostics | Allow | **Deny** | **Deny** | **Deny** |
| | **Total Granted** | | **21 / 21** | **11 / 21** | **12 / 21** | **6 / 21** |

---

## 3. Navigation & Reports Visibility Matrix

| Destination (`NavigationKey`) | Gate Permission(s) | Administrator | Pharmacist | Inventory Manager | Cashier |
| :--- | :--- | :---: | :---: | :---: | :---: |
| `Dashboard` | `AccessDashboard` | Visible (Admin layout) | Visible (Pharmacist layout) | Visible (Inv. Mgr. layout) | Visible (Cashier layout) |
| `Medicines` | `ManageMedicines` or `ManageCategories` | Visible | Visible | Hidden *(lookup via Inventory/Purchases)* | Hidden *(lookup via POS)* |
| `Inventory` | `ViewInventory` | Visible (Full) | Visible *(Monitor + Batch metadata; no Adjust/Dispose)* | Visible (Full) | Hidden & Blocked |
| `Suppliers` | `ManageSuppliers` | Visible | Hidden & Blocked | Visible | Hidden & Blocked |
| `Purchases` | `ManagePurchases` | Visible | Hidden & Blocked | Visible | Hidden & Blocked |
| `SalesPos` | `ProcessSales` | Visible (Store-wide history + Void) | Visible (Own history, no Void) | Hidden & Blocked | Visible (Own history, no Void) |
| `Customers` | `ManageCustomers` | Visible | Visible | Hidden & Blocked | Visible |
| `Users` | `ManageUsers` | Visible | Hidden & Blocked | Hidden & Blocked | Hidden & Blocked |
| `Reports` | Any Report Permission | All 3 Tabs (Inv, Purch, Fin) | **Inventory Tab Only** | **Inventory & Purchase Tabs** | Hidden & Blocked |
| `Settings` | `ManageApplicationSettings` | Visible | Hidden & Blocked | Hidden & Blocked | Hidden & Blocked |
| **Common Account Footer** | `ManageOwnProfile` | My Profile, Change Password, Logout | My Profile, Change Password, Logout | My Profile, Change Password, Logout | My Profile, Change Password, Logout |

---

## 4. Defense-in-Depth Enforcement Layers & Preserved Policies

1. **Sidebar Filtering & Protected Destination Factories:** `MainViewModel` rebuilds `NavigationItems` dynamically from `IAuthorizationService.CanAccessNavigation(key)`. Every factory registered in `NavigationBootstrapper.RegisterProtected(...)` re-checks `CanAccessNavigation(key)` before instantiating any ViewModel.
2. **UI Action Controls:** Restricted toolbar and DataGrid buttons (`Add`, `Edit`, `Deactivate`, `Adjust Stock`, `Dispose Stock`, `Void Sale`, restricted report tabs) are hidden and disabled via `CanExecute`.
3. **Service-Layer Live Revalidation:** All write, reporting, dashboard, and lookup services call `IAuthorizationService.RequirePermissionAsync` / `RequireAuthenticatedUserIdAsync`, which revalidates live `users.is_active`, `roles.is_active`, and current `role_name` against MySQL (`DatabaseAccountStatusRevalidator`). Role demotions or account deactivations take effect immediately.
4. **Row-Level SQL Scoping:** Cashier and Pharmacist sales history and own-shift dashboard queries filter strictly by `WHERE s.cashier_user_id = @cashierUserId`, and `SaleDetailsDto` redacts `UnitPurchasePriceLkr` to `0m` when `Permission.ViewFinancialReports` is absent.
5. **Preserved Fail-Closed Business Policies:**
   - Prescription verification (`DefaultDenyPrescriptionVerificationPolicy`) blocks checkout of `requires_prescription = 1` medicines until an approved verification workflow is configured.
   - Cashier discretionary discount cap (`DefaultRestrictedCashierDiscountPolicy`) blocks non-zero Cashier discounts until a team cap is configured.
   - Void stock restoration (`DefaultFailClosedSaleVoidReturnPolicy`) blocks automatic restocking on void until a physical return inspection policy is approved.
