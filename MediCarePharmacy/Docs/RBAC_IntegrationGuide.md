# MediCarePharmacy — RBAC Integration Guide (Members 01, 02, 03 & 04)

This guide defines the centralized Role-Based Access Control (RBAC) architecture implemented in `MediCarePharmacy/Services/Auth/`, `MediCarePharmacy/Models/Permission.cs`, and `MediCarePharmacy/Services/Navigation/` so all four modules enforce consistent, deny-by-default permissions.

---

## 1. Available Roles

Roles are resolved by **name** (`SystemRoleNames`) from the MySQL `roles` table—never by hardcoded numeric `role_id` values:

1. **`Administrator`** (`SystemRole.Administrator`) — Full system administration, user/role administration, application settings, medicine/category catalog, inventory/batch management, stock adjustments, expiry disposal, suppliers, purchases, stock receiving, customers, POS sales/payments, authorized sale voiding, and all reports (Inventory, Purchase, Financial).
2. **`Pharmacist`** (`SystemRole.Pharmacist`) — Medicine lookup and master catalog management, category administration, inventory monitoring, authorized batch metadata management, expiry and low-stock monitoring, inventory reports, customer management, authorized POS sales/payments, and personal profile/password changes. Strictly denied inventory stock adjustments, expired-stock disposal, supplier administration, purchases, stock receiving, purchase reports, financial reports, user administration, system settings, and sale voiding.
3. **`Inventory Manager`** (`SystemRole.InventoryManager`) — Read-only medicine lookup, full inventory monitoring and management, batch management, authorized stock adjustments, expiry monitoring and disposal, low-stock alerts, stock movement history, supplier management, purchase management, stock receiving, inventory and purchase reports, and personal profile/password changes. Strictly denied medicine master CRUD, category administration, customer management, sales, payments, financial reports, user administration, system settings, and sale voiding.
4. **`Cashier`** (`SystemRole.Cashier`) — Medicine lookup for sales, customer management, Point of Sale billing, payment recording, invoice generation, authorized personal sales history and own-shift summaries, and personal profile/password changes. Strictly denied medicine/category administration, inventory management, stock adjustments, suppliers, purchases, stock receiving, inventory/purchase/financial reporting, gross profit information, user administration, system settings, and sale voiding.

---

## 2. Permission Definitions (`Models/Permission.cs`)

| Permission | Description | Administrator | Pharmacist | Inventory Manager | Cashier |
| :--- | :--- | :---: | :---: | :---: | :---: |
| `AccessDashboard` | Open Dashboard shell view | Allow | Allow | Allow | Allow |
| `ViewMedicines` | View medicine catalog / POS medicine lookup | Allow | Allow | Allow | Allow |
| `ManageMedicines` | Create, edit, deactivate medicines | Allow | Allow | Deny | Deny |
| `ManageCategories` | Create, edit, deactivate medicine categories | Allow | Allow | Deny | Deny |
| `ViewInventory` | Open Inventory workspace & monitor stock/alerts | Allow | Allow | Allow | Deny |
| `ManageInventory` | Edit permissible batch metadata / selling prices | Allow | Allow | Allow | Deny |
| `AdjustStock` | Perform manual `ADJUSTMENT_IN` / `ADJUSTMENT_OUT` | Allow | Deny | Allow | Deny |
| `ManageExpiry` | Perform `EXPIRED_WRITE_OFF` expired-stock disposal | Allow | Deny | Allow | Deny |
| `ManageSuppliers` | View, create, edit, deactivate suppliers | Allow | Deny | Allow | Deny |
| `ManagePurchases` | View and record supplier purchases | Allow | Deny | Allow | Deny |
| `ReceiveStock` | Receive purchased stock into `medicine_batches` | Allow | Deny | Allow | Deny |
| `ProcessSales` | Process POS invoices, billing & own sales history | Allow | Allow | Deny | Allow |
| `ManageCustomers` | Search, add, and edit customer records | Allow | Allow | Deny | Allow |
| `ManagePayments` | Collect POS payments (`CASH`, `CARD`, etc.) | Allow | Allow | Deny | Allow |
| `VoidSales` | Void completed sales and record refund handling | Allow | Deny | Deny | Deny |
| `ViewInventoryReports` | Inventory valuation, low-stock & expiry reports | Allow | Allow | Allow | Deny |
| `ViewPurchaseReports` | Supplier purchase summary & intake reports | Allow | Deny | Allow | Deny |
| `ViewFinancialReports` | All-cashier sales, revenue, COGS & profit reports | Allow | Deny | Deny | Deny |
| `ManageUsers` | User CRUD, role assignment, password reset | Allow | Deny | Deny | Deny |
| `ManageOwnProfile` | View own profile & change own password | Allow | Allow | Allow | Allow |
| `ManageApplicationSettings` | Application configuration & DB diagnostics | Allow | Deny | Deny | Deny |

### Clarified Policy & Separation-of-Duties Notes
- **Dashboard & Financial Isolation (`AccessDashboard` vs `ViewFinancialReports`):** All four roles hold `AccessDashboard`, while `DashboardViewModel` scopes visible panels by permission (`ViewFinancialReports` for store-wide revenue/profit, `ProcessSales` for own-shift counter summaries, `ViewInventoryReports` for low-stock/expiry alerts, and `ViewPurchaseReports` / purchasing permissions for supplier/purchase metrics).
- **Granular Inventory Adapter (`IInventoryAuthorizationProvider`):** Separate permission-backed properties (`CanManageMedicines`, `CanManageCategories`, `CanManageInventory`, `CanAdjustStock`, `CanManageExpiry`, `CanReceiveStock`) allow **Pharmacist** to manage medicines, categories, and permissible batch metadata while strictly denying stock adjustments, expiry disposal, and stock receiving, and allow **Inventory Manager** to manage batches, adjust stock, dispose expired batches, and receive purchases while strictly denying medicine and category CRUD.
- **Dedicated Sale Voiding Permission (`Permission.VoidSales`):** Split out from `ViewFinancialReports` and enforced directly in `SaleService.VoidSaleAsync` and `SalesHistoryViewModel.CanVoidSales` (Administrator only).
- **Cashier Inventory Isolation:** `Cashier` does not hold `ViewInventory`, hiding the `Inventory` navigation destination and blocking `SupplierLookupService`, while POS medicine lookup and FEFO checkout continue to operate through `ViewMedicines`, `ProcessSales`, and `ManagePayments`.
- **Preserved Fail-Closed Policies:** Prescription verification (`DefaultPrescriptionVerificationPolicy`), Cashier discretionary discount cap (`DefaultCashierDiscountPolicy`), and void stock restocking (`DefaultSaleStockReturnPolicy`) remain fail-closed.

---

## 3. Navigation Destination Rules (`RolePermissionMatrix`)

| `NavigationKey` | Required Permission(s) | Admin | Pharmacist | Inventory Manager | Cashier |
| :--- | :--- | :---: | :---: | :---: | :---: |
| `Dashboard` | `AccessDashboard` | Visible | Visible | Visible | Visible |
| `Medicines` | `ManageMedicines` or `ManageCategories` | Visible | Visible | Hidden (lookup via Inventory/Purchases) | Hidden (lookup via Sales/POS) |
| `Inventory` | `ViewInventory` | Visible | Visible (monitor + batch metadata) | Visible (full management) | Hidden |
| `Suppliers` | `ManageSuppliers` | Visible | Hidden | Visible | Hidden |
| `Purchases` | `ManagePurchases` | Visible | Hidden | Visible | Hidden |
| `SalesPos` | `ProcessSales` | Visible | Visible | Hidden | Visible |
| `Customers` | `ManageCustomers` | Visible | Visible | Hidden | Visible |
| `Users` | `ManageUsers` | Visible | Hidden | Hidden | Hidden |
| `Reports` | Any of `ViewInventoryReports`, `ViewPurchaseReports`, `ViewFinancialReports` | Visible (All 3) | Visible (Inventory only) | Visible (Inventory & Purchase) | Hidden |
| `Settings` | `ManageApplicationSettings` | Visible | Hidden | Hidden | Hidden |
| `Profile` | `ManageOwnProfile` | Visible | Visible | Visible | Visible |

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
