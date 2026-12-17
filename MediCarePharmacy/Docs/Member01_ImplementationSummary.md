# MediCarePharmacy — Member 01 Implementation Summary

**Module:** Authentication, RBAC & System Administration  
**Developer:** Member 01  
**Git Branch:** `auth-admin`  
**Solution / Stack:** `MediCarePharmacy.slnx` — C#, .NET 10 WPF (`net10.0-windows`), XAML (MVVM), MySQL Server 8.0+, MySqlConnector `3.0.0`, Git & GitHub.

---

## 1. Overview of Member 01 Responsibilities

Member 01 provides the security, identity, administration, and workstation configuration foundation for the four-member MediCarePharmacy desktop application:
1. Domain modeling and parameterized MySQL repositories for `users` and `roles`.
2. Cryptographic password hashing (`PBKDF2-SHA256`), password strength validation, and credential-safe authentication with failed-login throttling.
3. Atomic first-time Administrator provisioning when `users` is empty.
4. Professional desktop Login UI and authenticated startup/window-transition lifecycle.
5. Centralized deny-by-default Role-Based Access Control (RBAC) across sidebar navigation, Dashboard summaries, and service operations.
6. Administrator-only User Management (CRUD, search, role/status filtering, summary metrics, soft deactivation, self-protection, and transactional last-Administrator protection).
7. Self-service My Profile & Change Password (all roles) and Administrator-only Password Reset.
8. Workstation-local Application Settings (`%LOCALAPPDATA%\MediCarePharmacy\settings.json`), inactivity timeout with warning countdown, and safe Logout workflow.

---

## 2. Completed Features & UI Components

| Area | Key Classes / Views | Highlights |
| :--- | :--- | :--- |
| **Domain Models** | `User`, `UserAuthRecord`, `Role`, `SystemRole`, `AuthenticationResult`, `ApplicationSettings`, `Permission` | Separates credential-free `User` from internal `UserAuthRecord`; strong typing for roles and permissions. |
| **Repositories** | `IAuthRepository` / `AuthRepository`, `IUserRepository` / `UserRepository`, `IRoleRepository` / `RoleRepository` | Parameterized MySQL queries, `await using` disposal, `FOR UPDATE` locking, conditional hash updates, soft deactivation only. |
| **Cryptography & Validation** | `PasswordHasher`, `PasswordValidator`, `UserInputValidator` | `Rfc2898DeriveBytes.Pbkdf2` (SHA-256, 600,000 iterations, 16-byte random salt, `FixedTimeEquals`); >= 12-char passphrases up to 128 chars. |
| **First-Time Setup** | `AdministratorSetupService`, `MySqlProvisioningStore`, `FirstTimeSetupWindow.xaml` | Locks `Administrator` role row inside `RepeatableRead` transaction, rechecks empty `users`, distinguishes DB/schema errors from empty `users`. |
| **Authentication & Login** | `AuthenticationService`, `LoginAttemptThrottler`, `LoginWindow.xaml`, `LoginViewModel` | Two-column teal/white login UI, `PasswordBox` show/hide toggle, timing-equalized dummy check, 5-attempt/60s throttling, no unauthenticated dashboard access. |
| **RBAC & Navigation** | `AuthorizationService`, `RolePermissionMatrix`, `NavigationService`, `DashboardViewModel` | Deny-by-default checks; live DB active-status revalidation; hides restricted sidebar routes and financial KPIs. |
| **User Management** | `UserManagementService`, `UsersView.xaml`, `AddUserWindow`, `EditUserWindow`, `UserDetailsWindow` | Live stats, search, role/status filters, active-role dropdown, transactional self- and last-Administrator protection. |
| **Profile & Passwords** | `UserProfileService`, `UserProfileView.xaml`, `ChangePasswordWindow`, `ResetPasswordWindow` | Header click opens My Profile for all roles; conditional hash update forces reauthentication; admin reset verifies admin's own password. |
| **Settings, Timeout & Logout** | `SettingsService`, `SettingsView.xaml`, `SessionService`, `SessionInactivityMonitor`, `SessionTimeoutWarningWindow`, `LogoutService` | Local JSON settings (`LKR` fixed), 5–30 min timeout (default 15m), genuine input tracking, transaction deferral, confirmed logout clearing ViewModels. |

---

## 3. Architecture & Database Tables Used

- **MVVM Pattern:** Strict separation across `Views/` (XAML + minimal WPF `PasswordBox` sync), `ViewModels/` (`BaseViewModel`, `RelayCommand`, `AsyncRelayCommand`), `Services/` (business rules, transactions, RBAC, session), `Repositories/` (parameterized MySQL SQL), and `Models/`.
- **Database Tables Used (`medicare_pharmacy`):**
  - `roles` (`role_id`, `role_name`, `description`, `is_active`, `created_at`, `updated_at`) — resolved by `role_name` (`Administrator`, `Pharmacist`, `Cashier`), never hardcoded IDs.
  - `users` (`user_id`, `role_id`, `username`, `password_hash`, `full_name`, `email`, `phone`, `is_active`, `last_login_at`, `created_at`, `updated_at`) — linked via `ON DELETE RESTRICT` to `purchases`, `stock_movements`, `sales`, and `payments`.

---

## 4. Security Mechanisms

- **No Plaintext or Hardcoded Credentials:** DB passwords come from `MEDICARE_DB_PASSWORD`; user passwords are stored only as PBKDF2-SHA256 hashes; `PasswordBox` inputs are cleared immediately after submission/close.
- **SQL Injection Prevention:** All queries use `MySqlCommand` with explicit `MySqlParameter` bindings.
- **Concurrency & Integrity:** `FOR UPDATE` locking + `RepeatableRead` transactions protect first-admin creation, last-admin survival, and conditional password updates.
- **Session & Timeout Defense:** `SessionService.Shared` restricts initialization via `internal ISessionInitializer`, tracks `LastActivityAtUtc`, expires inactive sessions cleanly, and `AuthorizationService` revalidates live user/role status before sensitive operations.

---

## 5. Testing Summary & Remaining Limitations

- **Build:** `dotnet build MediCarePharmacy.slnx --no-restore` succeeded with `0` warnings and `0` errors.
- **Automated Tests:** `43 / 43` tests passed in `MediCarePharmacy.Tests` covering hashing, password validation, authentication, throttling, first-time setup concurrency/rollback, login, RBAC, user CRUD, last-admin protection, profile/password management, settings persistence/corruption recovery, inactivity timeout deferral, and logout isolation.
- **Manual Tests Required:** Live MySQL Workbench integration tests and interactive WPF visual/DPI walkthroughs (documented in `Docs/Member01_TestReport.md`).
- **Remaining Limitations:** Workstation-local `settings.json` (no `app_settings` table in the agreed schema), local-process session timeout/logout scope, and lack of cross-workstation instant session revocation on password reset (requires a future team-approved `security_stamp` column migration on `users`).
