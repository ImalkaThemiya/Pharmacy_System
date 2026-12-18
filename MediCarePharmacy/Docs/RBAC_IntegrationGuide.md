# MediCarePharmacy — RBAC Integration Guide (Members 01, 02, 03 & 04)

This guide defines the centralized Role-Based Access Control (RBAC) architecture implemented in `MediCarePharmacy/Services/Auth/`, `MediCarePharmacy/Models/Permission.cs`, and `MediCarePharmacy/Services/Navigation/` so all four modules enforce consistent, deny-by-default permissions.

---

## 1. Available Roles

Roles are resolved by **name** (`SystemRoleNames`) from the MySQL `roles` table—never by hardcoded numeric `role_id` values:

1. **`Administrator`** (`SystemRole.Administrator`) — Full system administration, user/role administration, settings, catalog, inventory, purchasing, POS sales, voids/refunds, and all reports.
2. **`Pharmacist`** (`SystemRole.Pharmacist`) — Medicine catalog, categories, suppliers, purchases, batch receiving, stock adjustments, expiry write-offs, POS sales/customers/payments, and inventory/purchase reports.
3. **`Cashier`** (`SystemRole.Cashier`) — Read-only sellable catalog/inventory lookup, POS sales/customers/payments, and own profile/password change.
4. **`Inventory Manager`** (`SystemRole.InventoryManager`) — Read-only medicine lookup, full inventory/batch management, stock adjustments, expiry write-offs, low-stock monitoring, supplier management, purchase management, stock receiving, inventory/purchase reports, and own profile/password change. Strictly denied user administration, medicine master CRUD, category administration, POS sales, payments, customers, sale voiding, financial/gross profit reports, and system settings.

---

## 2. Permission Definitions (`Models/Permission.cs`)

| Permission | Description | Administrator | Pharmacist | Cashier | Inventory Manager |
| :--- | :--- | :---: | :---: | :---: | :---: |
| `AccessDashboard` | Open Dashboard shell view | Allow | Allow | Allow | Allow |
| `ViewMedicines` | View medicine catalog (read-only lookup) | Allow | Allow | Allow | Allow |
| `ManageMedicines` | Create, edit, deactivate medicines | Allow | Allow | Deny | Deny |
| `ManageCategories` | Create, edit, deactivate medicine categories | Allow | Allow | Deny | Deny |
| `ViewInventory` | View sellable batch inventory | Allow | Allow | Allow | Allow |
| `ManageInventory` | Edit batch metadata / selling prices | Allow | Allow | Deny | Allow |
| `AdjustStock` | Perform manual `ADJUSTMENT_IN` / `ADJUSTMENT_OUT` | Allow | Allow | Deny | Allow |
| `ManageExpiry` | Perform `EXPIRED_WRITE_OFF` and expiry actions | Allow | Allow | Deny | Allow |
| `ManageSuppliers` | View, create, edit, deactivate suppliers | Allow | Allow | Deny | Allow |
| `ManagePurchases` | View and record supplier purchases | Allow | Allow | Deny | Allow |
| `ReceiveStock` | Receive purchased stock into `medicine_batches` | Allow | Allow | Deny | Allow |
| `ProcessSales` | Process POS invoices and checkout | Allow | Allow | Allow | Deny |
| `ManageCustomers` | Search, add, and edit customer records | Allow | Allow | Allow | Deny |
| `ManagePayments` | Collect POS payments (`CASH`, `CARD`, etc.) | Allow | Allow | Allow | Deny |
| `ViewInventoryReports` | Inventory valuation, low-stock & expiry reports | Allow | Allow | Deny | Allow |
| `ViewPurchaseReports` | Supplier purchase summary & intake reports | Allow | Allow | Deny | Allow |
| `ViewFinancialReports` | All-cashier sales, revenue, COGS & profit reports | Allow | Deny | Deny | Deny |
| `ManageUsers` | User CRUD, role assignment, password reset | Allow | Deny | Deny | Deny |
| `ManageOwnProfile` | View own profile & change own password | Allow | Allow | Allow | Allow |
| `ManageApplicationSettings` | Application configuration & DB diagnostics | Allow | Deny | Deny | Deny |

### Clarified / Ambiguous Mapping Notes from `Database/BusinessRules.md`
- **Dashboard & Financial Isolation (`AccessDashboard` vs `ViewFinancialReports`):** `BusinessRules.md` allows all roles into the application workspace, while restricting store-wide financial revenue/profit/valuation to `Administrator`. Therefore, all roles hold `AccessDashboard`, while `DashboardViewModel` hides store-wide sales/transaction panels unless `ViewFinancialReports` is granted, hides sales counter panels unless `ProcessSales` is granted, and hides low-stock/expiry alert panels unless `ViewInventoryReports` is granted.
- **Granular Inventory Adapter (`IInventoryAuthorizationProvider`):** Separate properties (`CanManageMedicines`, `CanManageCategories`, `CanManageInventory`, `CanAdjustStock`, `CanManageExpiry`, `CanReceiveStock`) ensure `Inventory Manager` can perform batch edits, stock adjustments, expiry write-offs, and purchase stock receiving without being granted medicine master CRUD or category administration.
- **Purchase Reports (`ViewPurchaseReports`):** Assigned to `Administrator`, `Pharmacist`, and `Inventory Manager` (denied to `Cashier`).
- **Void Completed Sale / Record Refund:** Restricted exclusively to `Administrator` (`IsInRole(SystemRole.Administrator)` + `Permission.ViewFinancialReports` + `Permission.ProcessSales`).
- **Own-Shift Sales Summary (Cashier):** Strictly scoped by `SessionService.UserId` for roles with `Permission.ProcessSales` (`Cashier` / `Pharmacist`), hidden from `Inventory Manager`.

---

## 3. Navigation Destination Rules (`RolePermissionMatrix`)

| `NavigationKey` | Required Permission(s) | Admin | Pharmacist | Cashier | Inventory Manager |
| :--- | :--- | :---: | :---: | :---: | :---: |
| `Dashboard` | `AccessDashboard` | Visible | Visible | Visible | Visible |
| `Medicines` | `ViewMedicines` | Visible | Visible | Visible (read-only) | Visible (read-only lookup) |
| `Inventory` | `ViewInventory` | Visible | Visible | Visible (read-only) | Visible (full management) |
| `Suppliers` | `ManageSuppliers` | Visible | Visible | Hidden | Visible |
| `Purchases` | `ManagePurchases` | Visible | Visible | Hidden | Visible |
| `SalesPos` | `ProcessSales` | Visible | Visible | Visible | Hidden |
| `Customers` | `ManageCustomers` | Visible | Visible | Visible | Hidden |
| `Users` | `ManageUsers` | Visible | Hidden | Hidden | Hidden |
| `Reports` | Any of `ViewInventoryReports`, `ViewPurchaseReports`, `ViewFinancialReports` | Visible (All 3) | Visible (Inv/Purch only) | Hidden | Visible (Inv/Purch only) |
| `Settings` | `ManageApplicationSettings` | Visible | Hidden | Hidden | Hidden |

Both `MainViewModel.NavigateCommand` and `NavigationService.NavigateTo` enforce `IAuthorizationService.CanAccessNavigation(key)` (deny-by-default). Calling `NavigationService.NavigateTo` for an unauthorized key throws `AuthorizationDeniedException`.

---

## 4. Core Contracts

### `IAuthorizationService` (`Services/Auth/IAuthorizationService.cs`)
- `bool IsAuthenticated()`
- `uint? GetCurrentUserId()`
- `uint RequireAuthenticatedUserId()`
- `bool IsInRole(string roleName)` / `bool IsInRole(SystemRole role)`
- `bool HasPermission(Permission permission)`
- `bool HasAnyPermission(params Permission[] permissions)`
- `bool CanAccessNavigation(NavigationKey navigationKey)`
- `IReadOnlySet<Permission> GetAssignedPermissions()`
- `void RequirePermission(Permission permission)`
- `Task RequirePermissionAsync(Permission permission, CancellationToken ct = default)` — **revalidates live `users.is_active` and `roles.is_active` from MySQL before sensitive operations** and clears stale sessions if deactivated.
- `Task<uint> RequireAuthenticatedUserIdAsync(Permission permission, CancellationToken ct = default)` — revalidates permission + live account/role status and returns the verified `UserId` from the session.
- `event EventHandler? AuthorizationChanged`

### `ISessionService` (`Services/Auth/ISessionService.cs`)
Shared singleton: `SessionService.Shared`. Exposes read-only `UserId`, `Username`, `FullName`, `RoleId`, `RoleName`, `AuthenticatedAtUtc`, `IsAuthenticated`, `HasValidSession()`, `GetCurrentUser()`, `ClearSession()`, and `SessionChanged`. Never stores password hashes or allows UI code to construct privileged sessions.

---

## 5. Protecting ViewModel Commands & UI Actions

Use `IAuthorizationService.HasPermission(...)` in `CanExecute` and show `IDialogService.ShowAccessDenied(...)` if an unauthorized action is ever invoked:

```csharp
public sealed class MedicinesViewModel : BaseViewModel
{
    private readonly IAuthorizationService _authorizationService;
    private readonly IDialogService _dialogService;

    public MedicinesViewModel(IAuthorizationService authorizationService, IDialogService dialogService)
    {
        _authorizationService = authorizationService;
        _dialogService = dialogService;

        SaveMedicineCommand = new AsyncRelayCommand(SaveAsync, () => CanManageMedicines && !IsBusy);
    }

    public bool CanManageMedicines => _authorizationService.HasPermission(Permission.ManageMedicines);

    public ICommand SaveMedicineCommand { get; }

    private async Task SaveAsync()
    {
        if (!CanManageMedicines)
        {
            _dialogService.ShowAccessDenied();
            return;
        }

        // Delegate to service layer (which revalidates permission + DB active status).
    }
}
```

---

## 6. Protecting Service-Layer Operations & Retrieving User ID

**Never accept a `userId` parameter from UI ViewModels as proof of identity.** Always obtain the authenticated actor inside the service via `RequireAuthenticatedUserIdAsync(Permission, ct)`:

```csharp
public async Task AdjustStockAsync(uint batchId, int quantityDelta, string reason, CancellationToken ct = default)
{
    // 1. Enforces Permission.AdjustStock AND revalidates live user/role active status in MySQL.
    uint performedByUserId = await _authorizationService
        .RequireAuthenticatedUserIdAsync(Permission.AdjustStock, ct)
        .ConfigureAwait(false);

    // 2. Execute atomic MySqlTransaction using performedByUserId for stock_movements.performed_by_user_id.
}
```

---

## 7. Module Integration Instructions

### Member 02 — Medicines & Inventory (`Services/Inventory/`)
- **Compatible with `origin/feature/inventory`'s `IInventoryAuthorizationProvider`:** When `auth-admin` and `feature/inventory` are integrated into `develop`, implement an adapter in `NavigationBootstrapper` (or `Services/Auth/`) bridging `IAuthorizationService` + `ISessionService` to `IInventoryAuthorizationProvider`:
  - `IsAuthenticated` -> `_authorizationService.IsAuthenticated()`
  - `CurrentUserId` -> `_authorizationService.GetCurrentUserId()`
  - `CurrentRoleName` -> `_sessionService.RoleName`
  - `CanManageMedicines` -> `_authorizationService.HasPermission(Permission.ManageMedicines)`
- In service methods (`MedicineService`, `MedicineCategoryService`, `MedicineBatchService`, `InventoryStockService`), call `_authorizationService.RequireAuthenticatedUserIdAsync(...)` with `Permission.ManageMedicines`, `Permission.ManageCategories`, `Permission.ManageInventory`, `Permission.AdjustStock`, or `Permission.ManageExpiry`.
- In `InventoryReportService`, enforce `Permission.ViewInventoryReports` (and never expose financial totals to `Cashier`).

### Member 03 — Suppliers & Purchases (`Services/Purchasing/`)
- Gate supplier CRUD with `RequirePermissionAsync(Permission.ManageSuppliers, ct)`.
- Gate purchase entry with `RequireAuthenticatedUserIdAsync(Permission.ManagePurchases, ct)` (for `purchases.recorded_by_user_id`).
- Gate stock receiving (`PURCHASE_IN`) with `RequireAuthenticatedUserIdAsync(Permission.ReceiveStock, ct)`.
- Gate purchase reports with `RequirePermission(Permission.ViewPurchaseReports)`.

### Member 04 — Sales/POS, Customers & Financial Reports (`Services/Sales/`, `Services/Reports/`)
- Gate POS checkout with `RequireAuthenticatedUserIdAsync(Permission.ProcessSales, ct)` (for `sales.cashier_user_id`).
- Gate payment collection with `RequireAuthenticatedUserIdAsync(Permission.ManagePayments, ct)` (for `payments.received_by_user_id`).
- Gate customer management with `RequirePermissionAsync(Permission.ManageCustomers, ct)`.
- **Void / Refund Operations:** Enforce `IsInRole(SystemRole.Administrator)` (via `RequirePermissionAsync(Permission.ViewFinancialReports, ct)` or explicit Administrator check) before voiding `COMPLETED` sales or refunding payments.
- **Reports:** Gate store-wide daily sales, COGS, profit, and payment collection reports with `RequirePermissionAsync(Permission.ViewFinancialReports, ct)`. Filter any Cashier own-shift summary strictly by `RequireAuthenticatedUserId()`.

---

## 8. Desktop Architecture Security Limitations

1. **Client-Side Enforcement Boundary:** MediCarePharmacy is a two-tier desktop WPF application connecting directly to MySQL (`MySqlConnector`). UI visibility and C# service checks run inside the local workstation process and protect against accidental misuse and UI/ViewModel tampering, **not** against a user who extracts the MySQL credentials (`MEDICARE_DB_PASSWORD`) and queries MySQL directly outside the app.
2. **Mitigation:** Ensure each deployment uses least-privilege database accounts where appropriate, keeps `MEDICARE_DB_PASSWORD` restricted to authorized environment configuration, and relies on `AuthorizationService.RequirePermissionAsync` to revalidate `users.is_active` and `roles.is_active` before every sensitive write or restricted report query.
