# MediCarePharmacy — Member 01 Test Report

**Module:** Authentication, Role-Based Access Control (RBAC), User Management, User Profile, Application Settings, Session Timeout & Logout  
**Branch:** `auth-admin`  
**Target Framework / Stack:** .NET 10 WPF (`net10.0-windows`), C#, MySqlConnector `3.0.0`, MySQL Server 8.0+  
**Build Verification:** `dotnet build MediCarePharmacy.slnx --no-restore` -> **Succeeded (`0` Errors, `0` Warnings)**

---

## 1. Execution Scope & Honesty Statement

- **Automated Tests Executed (`43 / 43` Passed):** Run via `MediCarePharmacy.Tests` (`dotnet run --no-build --project MediCarePharmacy.Tests/MediCarePharmacy.Tests.csproj`) using isolated temporary settings files, `FakeTimeProvider`, and mock/in-memory repositories/stores (`FakeAuthRepository`, `FakeRoleRepository`, `FakeProvisioningStore`, `FakeUserManagementStore`, `FakeUserProfileStore`, `FakeAccountStatusRevalidator`).
- **Live Database & Interactive GUI Tests (`NOT EXECUTED` automatically):** Per project safety restrictions, no automated test mutated or queried your live local `medicare_pharmacy` MySQL database, and no interactive WPF window-rendering session was launched from the CLI. Those scenarios are explicitly marked **`Not Executed (Manual Verification Required)`** below.

---

## 2. Automated Test Cases (Executed & Passed)

| ID | Tested Functionality | Scenario / Inputs | Expected Result | Actual Result | Status |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **M1-AT-01** | PBKDF2-SHA256 Format & Length | Hash passphrase with `PasswordHasher(100_000)` | Produces versioned `PBKDF2-SHA256$v1$...` hash fitting `VARCHAR(255)` | Matches expected format and length <= 255 | **Pass** |
| **M1-AT-02** | Per-Password Random Salt | Hash identical password twice | Two distinct encoded hashes produced | Hashes differ cleanly | **Pass** |
| **M1-AT-03** | Verification & No Truncation | Verify >= 64-char passphrase and 1-char-longer mismatch | Exact passphrase passes (`needsRehash=false`); mismatch fails | Exact match passes; >64-char difference fails | **Pass** |
| **M1-AT-04** | Hash Upgrade Detection | Verify `100_000`-iteration hash using `120_000`-iteration hasher | Verification succeeds and sets `needsRehash=true` | Passed with `needsRehash=true` | **Pass** |
| **M1-AT-05** | Malformed Hash Safety | Verify `null`, empty, truncated, invalid Base64, wrong algorithm hashes | Returns `false` safely without throwing | All malformed inputs returned `false` | **Pass** |
| **M1-AT-06** | Password Creation Policy | Empty, whitespace, <12 chars, weak, repeated, sequential, username match, mismatch, 70-char passphrase | Weak/invalid/mismatched rejected; 70-char passphrase accepted | Matched expected validation results | **Pass** |
| **M1-AT-07** | Invalid Login Credentials | Wrong password vs unknown username in `AuthenticationService` | Both fail with `InvalidCredentials`, identical generic error message, no session | Generic `"Invalid username or password."`, no session | **Pass** |
| **M1-AT-08** | Inactive User & Role Rejection | Valid password for `is_active = 0` user and inactive-role user | Rejected with `InactiveAccount` / `InactiveRole`; no session | Rejected cleanly with empty session | **Pass** |
| **M1-AT-09** | Successful Auth & Hash Upgrade | Active user with legacy-iteration hash signs in | Session initialized, `last_login_at` updated, hash upgraded, `ClearSession` wipes state | All assertions passed | **Pass** |
| **M1-AT-10** | Failed-Login Throttling | 3 failed logins (threshold=3, 30s lockout), then valid login before & after cooldown | 4th attempt returns `RateLimited`; post-cooldown attempt succeeds | Throttled then recovered after `31s` advance | **Pass** |
| **M1-AT-11** | Session Creation Protection | Inspect `ISessionService` and public `SessionService` via reflection | No public `InitializeSession` method exposed | Verified absent publicly | **Pass** |
| **M1-AT-12** | First-Time Admin Provisioning | Empty `users` table + active `Administrator` role | `SetupRequired` detected; creates PBKDF2-hashed admin and commits once | Admin created and committed | **Pass** |
| **M1-AT-13** | Existing User Blocks Setup | `users` has 1 inactive account | `AlreadyInitialized` returned; provisioning rejected | Rejected with `AlreadyInitialized` | **Pass** |
| **M1-AT-14** | Setup Input Validation | Mismatched passwords, short/space username, invalid email | Returns `ValidationFailed` with field errors; 0 commits | Validation errors returned; 0 rows inserted | **Pass** |
| **M1-AT-15** | Setup Error Differentiation | Simulated DB unavailable, missing Admin role, inactive Admin role | Distinguishes `DatabaseUnavailable` vs `AdministratorRoleMissingOrInactive` | All three failure states classified accurately | **Pass** |
| **M1-AT-16** | Concurrent Setup Protection | Two simultaneous `ProvisionFirstAdministratorAsync` calls with lock delay | Exactly 1 succeeds; 2nd returns `AlreadyInitialized`; 1 user committed | 1 winner, 1 `AlreadyInitialized` | **Pass** |
| **M1-AT-17** | Setup Transaction Rollback | Post-insert verification returns `null` | Transaction rolls back; 0 users committed | `RollbackCount == 1`, `CommitCount == 0` | **Pass** |
| **M1-AT-18** | Setup ViewModel Clearing | Set passwords in `FirstTimeSetupViewModel`, execute `CancelCommand` | Password fields cleared and closes with `false` | Both password properties cleared | **Pass** |
| **M1-AT-19** | Login Empty Validation | Execute `LoginViewModel.SignInCommand` with empty fields | Inline `UsernameError` / `PasswordError` set; auth service not called | `CallCount == 0`, errors set | **Pass** |
| **M1-AT-20** | Login Error & Clearing | Wrong password and thrown DB exception in `LoginViewModel` | Safe error message, password cleared, no session | Password cleared, safe banner displayed | **Pass** |
| **M1-AT-21** | Login Success Transition | Valid credentials in `LoginViewModel` | `LoginSucceeded=true`, closes `true`, session initialized, password cleared | All assertions passed | **Pass** |
| **M1-AT-22** | Login Cancel Safety | Execute `CancelCommand` on `LoginViewModel` | Clears password, closes `false`, no session | Passed | **Pass** |
| **M1-AT-23** | Shell Identity & Routing | Unauthenticated vs Cashier vs Administrator in `MainViewModel` | Unauthenticated shows `"Not Signed In"` & 0 nav items; Cashier hides Users/Settings | Matched expected identity and routes | **Pass** |
| **M1-AT-24** | RBAC — Administrator | `AuthorizationService` with active `Administrator` | All 20 `Permission` values and all `NavigationKey` routes allowed | All allowed | **Pass** |
| **M1-AT-25** | RBAC — Pharmacist | `AuthorizationService` + `DashboardViewModel` as `Pharmacist` | Catalog/Inventory/Supplier/Purchase/POS/Inv+Purch Reports allowed; Financial Reports & Users/Settings denied | Dashboard hides financial KPIs (`"Restricted"`) | **Pass** |
| **M1-AT-26** | RBAC — Cashier | `AuthorizationService` + `DashboardViewModel` as `Cashier` | Dashboard/ViewCatalog/ViewInv/POS/Customers/Payments/Profile allowed; Admin/Suppliers/Purchases/Reports denied | 5 sidebar routes only; restricted KPIs hidden | **Pass** |
| **M1-AT-27** | RBAC — Deny by Default & Live Revalidation | Unauthenticated, unknown role, undefined enum, deactivated live user, unavailable DB | All denied; deactivated live user clears session; valid returns verified `UserId` | All 6 sub-checks passed | **Pass** |
| **M1-AT-28** | Protected Navigation & Session Refresh | Direct `NavigateTo`, unauthorized `NavigateCommand`, role downgrade, `ClearSession` | Unauthorized `NavigateTo` throws `AuthorizationDeniedException`; role downgrade redirects off `Users` | Redirected and cleared cleanly | **Pass** |
| **M1-AT-29** | User Management Search & Stats | `LoadUsersAsync` with all users, text search, role+status filter | Returns accurate `TotalUsers`, `ActiveUsers`, `InactiveUsers`, `AdministratorCount` | Counts accurate across filters | **Pass** |
| **M1-AT-30** | User CRUD & Duplicate Validation | Duplicate username, duplicate email, weak password, valid create, read-only details, edit | Duplicates/weak rejected; create hashes password; details exposes no password; edit keeps hash | All assertions passed | **Pass** |
| **M1-AT-31** | Self & Last-Admin Protection | Admin attempts self-deactivate, self-demote, deactivate 2nd admin, then last admin | Self actions return `SelfActionForbidden`; 2nd admin toggle works; last admin returns `LastAdministratorProtected` | Last active admin protected | **Pass** |
| **M1-AT-32** | Concurrent Admin Deactivation | Two concurrent `SetUserActiveStatusAsync` calls on remaining 2 admins | Exactly 1 succeeds; 2nd returns `LastAdministratorProtected` | 1 succeeded, 1 blocked | **Pass** |
| **M1-AT-33** | Unauthorized User Mgmt & DB Error | Unauthenticated list, Pharmacist create, simulated DB outage | Rejected with `Unauthorized` and `DatabaseUnavailable` | Safe errors returned | **Pass** |
| **M1-AT-34** | UsersViewModel Refresh | Initialize, add user via dialog, deactivate pharmacist | `Users` collection and summary cards refresh accurately | Counts updated (`4 -> 5`, active `4 -> 3`) | **Pass** |
| **M1-AT-35** | User Profile Update & Header Sync | Cashier views profile, tests invalid/dup email, updates name/email/phone | Invalid/dup email rejected; update refreshes `SessionService` & `MainViewModel` header without altering role/status | Header updated to `"Saman Kumara Perera"` (`SP`) | **Pass** |
| **M1-AT-36** | Self-Service Password Change | Wrong current pass, weak pass, mismatch, reuse, concurrent hash mismatch, valid change | Concurrent hash mismatch returns `ConcurrentModification`; valid change clears session (`RequiresReauthentication`) | Session cleared, new hash verifies | **Pass** |
| **M1-AT-37** | Admin Password Reset | Pharmacist attempt, wrong admin password, weak target pass, self-reset, valid reset | Unauthorized/wrong admin/weak/self-reset rejected; valid reset updates target PBKDF2 hash | Target hash updated; old password invalid | **Pass** |
| **M1-AT-38** | Settings Persistence & Corruption | Missing file, Cashier save, invalid save, valid save + restart reload, corrupt JSON, tampered secret JSON | Cashier/invalid rejected; valid persists across restart; corrupt/secret-tampered JSON restores defaults | All 6 checks passed | **Pass** |
| **M1-AT-39** | SettingsViewModel & Dirty State | Check LKR fixed display, assembly version, non-secret diagnostics, `HasUnsavedChanges` | Currency locked to LKR; no secrets exposed; dirty tracking toggles accurately | Passed | **Pass** |
| **M1-AT-40** | Inactivity Monitor & Tx Deferral | Background tick, genuine `RecordUserActivity()`, warning window, active tx deferral, post-tx expiry | Background tick does not extend session; active tx defers expiry; post-tx expires & blocks auth | Expired cleanly after tx completion | **Pass** |
| **M1-AT-41** | Logout & Multi-User Isolation | Cancel logout, confirm logout, login as 2nd user, repeat logout | Cancelled keeps session; logout clears view/session; 2nd user gets fresh shell with Cashier routes only | Zero leakage across cycles | **Pass** |
| **M1-AT-42** | Logout Unsaved & Pending Ops | Logout with `IUnsavedChangesAware` and completing `PendingOperationTracker` op | Cancel keeps edits; confirm calls `DiscardUnsavedChanges`; waits for completing op before clearing session | Passed | **Pass** |
| **M1-AT-43** | Session Expiry Math & Settings Reset | Unauthenticated `GetRemainingTime`, elapsed advances, `ResetToDefaultsAsync` | Exact remaining time & expiry transition; `ResetToDefaultsAsync` restores 15m default | Passed | **Pass** |

---

## 3. Tests Requiring Manual Verification (Not Executed Automatically)

| ID | Scenario | Reason Not Automated | Verification Method |
| :--- | :--- | :--- | :--- |
| **M1-MT-01** | Live MySQL First-Time Setup & Login | Avoided mutating local `medicare_pharmacy` database | Run `01_create_schema.sql` + `02_seed_data.sql` -> launch app -> complete `FirstTimeSetupWindow` -> verify `LoginWindow` transition and `users` row |
| **M1-MT-02** | Live MySQL User CRUD, Role Change & Password Reset | Avoided creating/modifying real accounts | Sign in as Admin -> create Pharmacist & Cashier -> edit -> reset password -> deactivate/reactivate -> verify login behavior |
| **M1-MT-03** | Interactive WPF UI Rendering, DPI & Keyboard Navigation | CLI environment without interactive GUI session | Launch app at 100% and 125% DPI, resize windows (`1024x680` and `1280x780`), test Tab/Enter/Esc across all dialogs |
| **M1-MT-04** | Live WPF Inactivity Timer & Warning Countdown | Real-time 5-minute `DispatcherTimer` / `PreProcessInput` check | Set timeout to 5 min in Settings, leave idle 4 min, confirm `SessionTimeoutWarningWindow` appears and expires cleanly |

---

## 4. Issues Identified & Fixes Applied During Final Review

1. **Success Message Formatting Typo (`UsersViewModel.cs`):**
   - *Issue:* Password reset success message formatted `(@{target.RoleName})` instead of `({target.RoleName})`.
   - *Fix:* Corrected to `({target.RoleName})`.
2. **Users DataGrid Horizontal Overflow (`UsersView.xaml`):**
   - *Issue:* Sum of minimum column widths (`1050px`) exceeded the default `1280x780` workspace width (`996px`), causing unnecessary horizontal scrolling.
   - *Fix:* Tightened column widths and row button padding (`926px` total minimum width) so all columns fit cleanly inside `1280x780`.
3. **Duplicated Validation & Initials Logic:**
   - *Issue:* Password validation error splitting was duplicated across 4 service methods, and `ComputeInitials` was duplicated between `MainViewModel` and `UserProfileViewModel`.
   - *Fix:* Extracted `UserInputValidator.AddPasswordValidationErrors` and `UserInputValidator.ComputeInitials`.
4. **Database Diagnostics Status Staleness (`SettingsViewModel.cs`):**
   - *Issue:* Closing `DatabaseConnectionTestWindow` did not refresh the inline connection status badge in `SettingsView`.
   - *Fix:* Updated `OpenDatabaseDiagnosticsAsync` to call `CheckDatabaseStatusAsync()` after the dialog closes.
5. **Closed Owner Reference During Shell Transition (`App.xaml.cs`):**
   - *Issue:* During logout/timeout transition, `Application.MainWindow` could still point to the closing `MainWindow` until the next `MainWindow` was created.
   - *Fix:* Explicitly clear `MainWindow = null` when closing the active shell in `CloseProtectedShellAndChildWindows()`.

---

## 5. Remaining Limitations

1. **Cross-Workstation Session Invalidation:** Because `users` in `01_create_schema.sql` has no `security_stamp` or `must_change_password` column, an Administrator password reset does not remotely log out an already-open session on a *different* PC until that session re-authenticates or checks active status (`is_active = 0` is enforced immediately on `RequirePermissionAsync`).
2. **Workstation-Local Settings:** `settings.json` resides in `%LOCALAPPDATA%\MediCarePharmacy\settings.json` per Windows user/workstation because the approved 13-table schema has no `app_settings` table.
3. **Two-Tier Client Enforcement:** Direct access to MySQL outside the desktop application using DB credentials bypasses application-level RBAC and throttling.
