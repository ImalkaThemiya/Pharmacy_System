# MediCarePharmacy — Session, Settings & Logout Integration Guide

This guide documents how **Members 02 (Inventory), 03 (Purchasing), and 04 (Sales/POS & Reports)** integrate with Member 01's shared session lifecycle, inactivity timeout, unsaved-changes/transaction guards, logout, and workstation settings.

---

## 1. Shared Runtime Instances & Contracts

| Capability | Contract | Shared Runtime Instance |
| :--- | :--- | :--- |
| Authenticated Session | `ISessionService` | `SessionService.Shared` |
| Role-Based Authorization | `IAuthorizationService` | `AuthorizationService.Shared` |
| Workstation Settings | `ISettingsService` | `SettingsService.Shared` |
| Active Transaction Protection | `IPendingOperationTracker` | `PendingOperationTracker.Shared` |
| Unsaved Edits Detection | `IUnsavedChangesAware` | Implemented on module ViewModels |
| Confirmed Logout Workflow | `ILogoutService` | `LogoutService` |

---

## 2. Module Integration Checklist

### Current User Identity & Authorization
- Read identity from `ISessionService` (`SessionService.Shared.UserId`, `Username`, `FullName`, `RoleName`) **or** validate + retrieve the verified actor ID before any sensitive write via:
  ```csharp
  uint userId = await _authorizationService
      .RequireAuthenticatedUserIdAsync(Permission.ProcessSales, cancellationToken);
  ```
- Expired sessions (`SessionService.IsExpired == true`) automatically fail `HasValidSession()` and `IAuthorizationService.IsAuthenticated()`, blocking all protected commands and service calls.

### Activity Tracking & Session Timeout
- `App.xaml.cs` listens to genuine WPF keyboard and mouse input (`InputManager.Current.PreProcessInput`) while a session is active and updates `SessionService.Shared.RecordActivity()`.
- Background timers, polling loops, or database queries **must not** call `RecordActivity()`.
- Default inactivity timeout is **15 minutes** (configurable by Administrators between **5 and 30 minutes** in **Settings**).

### Protecting Active Database Transactions (`IPendingOperationTracker`)
- Wrap multi-step MySQL transactions (POS checkout, purchase receiving, stock adjustments, expiry write-offs) inside `PendingOperationTracker.Shared.BeginOperation(...)`:
  ```csharp
  using IDisposable op = _pendingOperationTracker.BeginOperation("POS Sale Checkout");
  await using MySqlTransaction tx = await connection.BeginTransactionAsync(ct);
  // ... execute atomic SQL and commit/rollback ...
  ```
- While `HasActiveOperations` is `true`:
  - `SessionInactivityMonitor` defers automatic session expiration until the transaction finishes.
  - `LogoutService` prompts the user and waits up to 10 seconds for the transaction to finish safely instead of interrupting it.

### Unsaved Form Changes (`IUnsavedChangesAware`)
- Module ViewModels with dirty form state (e.g., an active POS cart, unsaved purchase order, or medicine edit form) should implement `IUnsavedChangesAware`:
  - `HasUnsavedChanges` -> `true` when unsaved edits exist.
  - `UnsavedChangesDescription` -> short label such as `"Active POS Cart"`.
  - `DiscardUnsavedChanges()` -> clears transient unsaved state if the user confirms logout.

### Logout & Session Invalidation
- When `LogoutService.LogoutAsync` or `SessionInactivityMonitor` ends a session:
  1. `NavigationService.ClearCurrentView()` clears the active module ViewModel.
  2. `SessionService.ClearSession(...)` / `ExpireSession()` clears the runtime session.
  3. `App.xaml.cs` closes open child dialogs and closes `MainWindow`, then opens `LoginWindow`.
  4. On next successful sign-in, a brand-new `MainWindow` + `MainViewModel` + `NavigationService` are constructed so zero ViewModels or cached data from the previous user remain.

### Consuming Settings in Invoices & Reports (`ISettingsService`)
- **Member 04 (Receipts/Invoices) & Members 02/03/04 (Report Exports):** Read `SettingsService.Shared.CurrentSettings` (or subscribe to `SettingsChanged`):
  - `DateFormat` (`yyyy-MM-dd`, `dd/MM/yyyy`, `dd-MMM-yyyy`)
  - `DefaultExportDirectory` (default CSV/PDF export folder)
  - `PharmacyName`, `PharmacyAddress`, `PharmacyPhone`, `PharmacyEmail` (workstation-local receipt/report headers)
  - `ApplicationSettings.FixedCurrencyCode` (`"LKR"`)

---

## 3. Local Desktop Security Limitations

1. **Workstation-Local Settings File:** Because the approved 13-table MySQL schema has no `app_settings` table, settings are persisted locally in `%LOCALAPPDATA%\MediCarePharmacy\settings.json`. Changing pharmacy details or the inactivity timeout on one PC does not automatically update other workstations.
2. **Client-Side Session & Inactivity Enforcement:** Session timeout and logout protections operate inside the local WPF process. As documented in `RBAC_IntegrationGuide.md`, cross-workstation forced logout (e.g., immediate revocation across other PCs after an Administrator resets a password) would require adding a `security_stamp` column to `users` in a future team-approved schema migration.
