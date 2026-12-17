# MediCarePharmacy — Authentication & Session Services Integration Guide

> **Security Notice:** The current Phase 03 WPF application shell and sidebar navigation remain **unsecured** until the protected startup workflow, Login UI, First-Time Administrator Setup UI, and Role-Based Access Control (RBAC) enforcement are integrated in upcoming phases. Do not treat placeholder navigation as access control.

---

## 1. Service Summary

| Component | Interface / Type | Responsibility |
| :--- | :--- | :--- |
| Password Hashing | `IPasswordHasher` / `PasswordHasher` | Salted PBKDF2-SHA256 (`600,000` iterations, 16-byte random salt, 32-byte key, `FixedTimeEquals`, `PBKDF2-SHA256$v1$<iter>$<salt>$<hash>`) + `NeedsRehash` upgrade detection. |
| Password Validation | `IPasswordValidator` / `PasswordValidator` | Enforces >= 12 chars, supports passphrases/special characters and >= 64 chars (up to 128) without silent truncation, rejects whitespace-only/common weak passwords, and validates confirmation. |
| Authentication | `IAuthenticationService` / `AuthenticationService` | Async login workflow: validates input, applies per-process throttling, verifies PBKDF2 hash, verifies user & role active flags, upgrades legacy hashes, updates `last_login_at`, and initializes the session. |
| Auth Result | `AuthenticationResult` | Credential-free outcome (`IsSuccess`, safe `Message`, `User?`, `AuthenticationFailureReason`). Never holds passwords or hashes. |
| Session Management | `ISessionService` / `SessionService.Shared` | Single shared runtime session (`UserId`, `Username`, `FullName`, `RoleId`, `RoleName`, `AuthenticatedAtUtc`, `IsAuthenticated`, `SessionChanged`, `ClearSession()`). Session creation is restricted to internal `ISessionInitializer`. |

---

## 2. Failed-Login Throttling Limitations

`LoginAttemptThrottler` limits repeated failures per normalized username (5 consecutive failures trigger a 60-second cooldown) using in-memory state and `TimeProvider`.

**Documented Limitations:**
1. State is stored **in memory per process** and resets if the desktop application is restarted.
2. Lockout counters are **not shared across multiple client workstations** connecting to the same MySQL server.
3. Validated usernames that succeed clear their failure counter on sign-in.

---

## 3. Consumer Integration Points

1. **`LoginViewModel` (`ViewModels/Auth/`):**
   - Calls `IAuthenticationService.AuthenticateAsync(Username, Password, ct)`.
   - Displays `result.Message` safely on failure (`result.IsSuccess == false`).
   - On success, clears the password buffer/box and triggers shell startup/navigation.
   - Never constructs or calls `ISessionInitializer` directly.
2. **First-Time Administrator Setup (`Views/Auth/`, `Services/Auth/`):**
   - Checks `IAuthRepository.AnyUsersExistAsync` on startup.
   - Validates the new Administrator password via `IPasswordValidator.ValidatePasswordWithConfirmation`.
   - Hashes the password via `IPasswordHasher.HashPassword`, atomically verifies `AnyUsersExistForUpdateAsync` inside a `MySqlTransaction`, resolves `SystemRole.Administrator` via `IRoleRepository.GetSystemRoleAsync`, and inserts via `IUserRepository.CreateAsync`.
3. **Role-Based Authorization (`Services/Auth/`):**
   - Subscribes to `ISessionService.SessionChanged` and reads `ISessionService.CurrentSession` (`RoleName`, `IsAuthenticated`).
   - Evaluates the `BusinessRules.md` RBAC matrix (`Administrator`, `Pharmacist`, `Cashier`) before exposing sidebar routes or executing privileged service operations.
4. **User Management (`ViewModels/Admin/UsersViewModel.cs`, `Services/Admin/`):**
   - Uses `IPasswordValidator` + `IPasswordHasher` when creating users or resetting passwords, passing only the resulting hash to `IUserRepository`.
   - Uses `ISessionService.UserId` to prevent self-deactivation or accidental removal of the last active Administrator.
5. **Inventory Operations (Member 2 — `Services/Inventory/`):**
   - Reads `ISessionService.UserId` (verifying `IsAuthenticated`) to populate `stock_movements.performed_by_user_id` for manual adjustments (`ADJUSTMENT_IN`, `ADJUSTMENT_OUT`) and expiry write-offs (`EXPIRED_WRITE_OFF`).
6. **Purchase Transactions (Member 3 — `Services/Purchasing/`):**
   - Reads `ISessionService.UserId` to populate `purchases.recorded_by_user_id` and `stock_movements.performed_by_user_id` (`PURCHASE_IN`) inside atomic purchase transactions.
7. **Sales Transactions (Member 4 — `Services/Sales/`):**
   - Reads `ISessionService.UserId` to populate `sales.cashier_user_id`, `payments.received_by_user_id`, and `stock_movements.performed_by_user_id` (`SALE_OUT` / `RETURN_IN`) inside atomic POS transactions.
