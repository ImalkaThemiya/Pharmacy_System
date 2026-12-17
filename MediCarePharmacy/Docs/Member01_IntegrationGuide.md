# MediCarePharmacy — Member 01 Integration Guide (For Members 02, 03 & 04)

This guide is the authoritative integration reference for connecting **Member 02 (Medicines & Inventory)**, **Member 03 (Suppliers & Purchases)**, and **Member 04 (Sales/POS, Customers & Financial Reports)** to Member 01's Authentication, RBAC, Session, Settings, and Logout infrastructure.

---

## 1. Authentication Architecture Overview

```text
App.OnStartup
  ├── SettingsService.Shared.LoadAsync()          (%LOCALAPPDATA%\MediCarePharmacy\settings.json)
  ├── AdministratorSetupService.CheckInitializationStatusAsync()
  │     ├── DatabaseUnavailable / SchemaMissing   -> Safe Error Dialog -> Shutdown(1)
  │     ├── SetupRequired (users == 0)            -> FirstTimeSetupWindow -> LoginWindow
  │     └── AlreadyInitialized (users > 0)        -> LoginWindow
  └── LoginWindow (AuthenticationService + PBKDF2-SHA256 + Throttling)
        └── Initializes SessionService.Shared -> MainWindow (RBAC-filtered Navigation)
```

- **Credential Storage:** `users.password_hash` stores `PBKDF2-SHA256$v1$600000$<16B-salt>$<32B-hash>` (`Rfc2898DeriveBytes.Pbkdf2`, verified via `CryptographicOperations.FixedTimeEquals`).
- **Safe Model Boundary:** UI ViewModels, `ISessionService`, and public repositories only receive credential-free `User` objects; `UserAuthRecord` (`PasswordHash`) is `internal` to authentication/password services.

---

## 2. Authorization Service & Role Permission Matrix

### Roles (Resolved by Name via `SystemRoleNames`)
- `Administrator` (`SystemRole.Administrator`)
- `Pharmacist` (`SystemRole.Pharmacist`)
- `Cashier` (`SystemRole.Cashier`)

### Role Permission Matrix (`RolePermissionMatrix`)

| Permission (`Models/Permission.cs`) | Administrator | Pharmacist | Cashier |
| :--- | :---: | :---: | :---: |
| `AccessDashboard` | Allow | Allow | Allow |
| `ViewMedicines`, `ViewInventory` | Allow | Allow | Allow |
| `ManageMedicines`, `ManageCategories`, `ManageInventory`, `AdjustStock`, `ManageExpiry` | Allow | Allow | Deny |
| `ManageSuppliers`, `ManagePurchases`, `ReceiveStock` | Allow | Allow | Deny |
| `ProcessSales`, `ManageCustomers`, `ManagePayments` | Allow | Allow | Allow |
| `ViewInventoryReports`, `ViewPurchaseReports` | Allow | Allow | Deny |
| `ViewFinancialReports` | Allow | Deny | Deny |
| `ManageUsers`, `ManageApplicationSettings` | Allow | Deny | Deny |
| `ManageOwnProfile` | Allow | Allow | Allow |

*Note on Sale Voids / Refunds:* `BusinessRules.md` restricts voiding completed sales and refunding payments exclusively to `Administrator`. Member 04 must check `_authorizationService.IsInRole(SystemRole.Administrator)` (or `RequirePermissionAsync(Permission.ViewFinancialReports, ct)`) before executing void/refund transactions.

---

## 3. Current-User Session & Authorization Usage

### Retrieving User Identity & Enforcing Service-Layer Authorization
**Never accept a `userId` passed from UI controls as proof of identity.** Always obtain the verified actor ID inside your service layer:

```csharp
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;

public sealed class SamplePurchasingService
{
    private readonly IAuthorizationService _authorizationService;
    private readonly IPendingOperationTracker _operationTracker;

    public SamplePurchasingService(
        IAuthorizationService? authorizationService = null,
        IPendingOperationTracker? operationTracker = null)
    {
        _authorizationService = authorizationService ?? AuthorizationService.Shared;
        _operationTracker = operationTracker ?? PendingOperationTracker.Shared;
    }

    public async Task ReceivePurchaseAsync(CancellationToken ct = default)
    {
        // 1. Verifies Permission.ReceiveStock AND revalidates live users.is_active / roles.is_active in MySQL.
        //    Throws AuthorizationDeniedException if unauthenticated, unauthorized, expired, or deactivated.
        uint actorUserId = await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ReceiveStock, ct)
            .ConfigureAwait(false);

        // 2. Wrap atomic DB transaction so inactivity timeout / logout will not interrupt it mid-flight.
        using IDisposable pendingOp = _operationTracker.BeginOperation("Receive Supplier Purchase");
        // Use actorUserId for purchases.recorded_by_user_id and stock_movements.performed_by_user_id.
    }
}
```

### Checking Permissions in Module ViewModels
```csharp
public bool CanEditMedicines => _authorizationService.HasPermission(Permission.ManageMedicines);
```
If an unauthorized command is ever triggered, display feedback via `IDialogService.ShowAccessDenied(...)`.

---

## 4. Protected Navigation & Module Integration Status

- `NavigationService` enforces `IAuthorizationService.CanAccessNavigation(key)` inside `NavigateTo` and throws `AuthorizationDeniedException` on unauthorized direct/programmatic navigation.
- `MainViewModel` filters `NavigationItems` dynamically when `SessionChanged` or `AuthorizationChanged` fires and opens `My Profile` (`NavigationKey.Profile`) for all roles.

### Pending Integration in Other Modules (For Branch Integration into `develop`)
1. **Member 02 (`origin/feature/inventory`):**
   - `origin/feature/inventory` already defines `IInventoryAuthorizationProvider` (`Services/Inventory/Contracts/IInventoryAuthorizationProvider.cs`) and defaults to `DefaultDenyInventoryAuthorizationProvider`.
   - When integrating `auth-admin` and `feature/inventory` into `develop`, add an adapter implementing `IInventoryAuthorizationProvider` backed by `AuthorizationService.Shared` and `SessionService.Shared`, and inject it in `NavigationBootstrapper.RegisterModules`.
   - Also wrap `InventoryStockService` atomic transactions with `PendingOperationTracker.Shared.BeginOperation(...)`.
2. **Member 03 (Purchasing & Suppliers):**
   - Still placeholder views on `develop`. Must enforce `Permission.ManageSuppliers`, `Permission.ManagePurchases`, `Permission.ReceiveStock`, and `Permission.ViewPurchaseReports` via `IAuthorizationService` and wrap receiving transactions with `PendingOperationTracker.Shared`.
3. **Member 04 (Sales/POS, Customers & Financial Reports):**
   - Still placeholder views on `develop`. Must enforce `Permission.ProcessSales`, `Permission.ManageCustomers`, `Permission.ManagePayments`, `Permission.ViewFinancialReports` (and `SystemRole.Administrator` for sale voids/refunds). Implement `IUnsavedChangesAware` on active POS cart ViewModels so logout prompts before discarding an active cart, and wrap checkout transactions with `PendingOperationTracker.Shared`.

---

## 5. Session Expiration, Unsaved Changes & Logout Integration

- **Inactivity Timeout:** `App.xaml.cs` runs `SessionInactivityMonitor` using genuine WPF keyboard/mouse activity (`InputManager.Current.PreProcessInput`). Background queries do **not** extend the timeout.
- **Unsaved Form Edits (`IUnsavedChangesAware`):** Implement on ViewModels with dirty edits (`HasUnsavedChanges`, `UnsavedChangesDescription`, `DiscardUnsavedChanges()`). `LogoutService` inspects the active ViewModel before signing out.
- **Active Transactions (`IPendingOperationTracker`):** `SessionInactivityMonitor` defers automatic session expiration while `HasActiveOperations` is `true`, and `LogoutService` offers to wait safely until completion.
- **Clean Multi-User Isolation:** On logout, timeout, or credential change, `MainWindow` and all child dialogs close, `NavigationService.ClearCurrentView()` clears the active ViewModel, and the next sign-in constructs a brand-new `MainWindow` and `MainViewModel`.

---

## 6. Consuming Application Settings (`ISettingsService`)

Use `SettingsService.Shared.CurrentSettings` (or subscribe to `SettingsService.Shared.SettingsChanged`) for:
- `DateFormat` (`yyyy-MM-dd`, `dd/MM/yyyy`, `dd-MMM-yyyy`)
- `DefaultExportDirectory` (default folder for CSV/report exports)
- `PharmacyName`, `PharmacyAddress`, `PharmacyPhone`, `PharmacyEmail` (workstation-local receipt and report headers)
- `ApplicationSettings.FixedCurrencyCode` (`"LKR"`)
