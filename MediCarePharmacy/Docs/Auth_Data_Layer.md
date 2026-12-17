# MediCarePharmacy — Authentication & Administration Data Layer

This document describes the domain models, repository interfaces, MySQL mappings, credential-protection boundaries, and service integration points implemented for Member 01's Authentication and Administration module.

---

## 1. Domain Model Structure (`MediCarePharmacy/Models/`)

| Model / Type | Visibility | Purpose | Contains `PasswordHash`? |
| :--- | :--- | :--- | :---: |
| `Role` | `public` | Represents a row in the `roles` table (`RoleId`, `RoleName`, `Description`, `IsActive`, `CreatedAt`, `UpdatedAt`). | No |
| `SystemRole` / `SystemRoleNames` | `public` | Canonical enum and string constants (`Administrator`, `Pharmacist`, `Cashier`) for resolving roles by name without hardcoded database IDs. | No |
| `User` | `public` | Safe user model for UI bindings, administration lists, profile views, and session state. Includes joined `RoleName` and `IsRoleActive`. | **No** |
| `UserAuthRecord` | `internal` | Sensitive authentication projection retrieved solely by `IAuthRepository` during login verification. Provides `ToSafeUser()` to project to a credential-free `User`. | **Yes** (internal only) |
| `NewUserRecord` | `internal` | Internal creation payload accepting an already-generated salted `PasswordHash` from `AuthService` / `UserManagementService`. | **Yes** (write-only input) |
| `UpdateUserDetailsRequest` | `public` | Permitted editable account fields (`UserId`, `RoleId`, `FullName`, `Email`, `Phone`) without touching `PasswordHash` or `Username`. | No |
| `UserSearchFilter` | `public` | Optional filter criteria (`SearchText`, `RoleId`, `IsActive`) for parameterized user search. | No |

---

## 2. Database Table Mappings (`medicare_pharmacy`)

### `roles` -> `Role`

| MySQL Column | MySQL Type | C# Property | C# Type |
| :--- | :--- | :--- | :--- |
| `role_id` | `INT UNSIGNED PK` | `RoleId` | `uint` |
| `role_name` | `VARCHAR(50) UNIQUE` | `RoleName` | `string` |
| `description` | `VARCHAR(255)` | `Description` | `string` |
| `is_active` | `TINYINT(1)` | `IsActive` | `bool` |
| `created_at` | `TIMESTAMP` | `CreatedAt` | `DateTime` |
| `updated_at` | `TIMESTAMP` | `UpdatedAt` | `DateTime` |

### `users` -> `User` / `UserAuthRecord`

| MySQL Column | MySQL Type | C# Property | C# Type |
| :--- | :--- | :--- | :--- |
| `user_id` | `INT UNSIGNED PK` | `UserId` | `uint` |
| `role_id` | `INT UNSIGNED FK` | `RoleId` | `uint` |
| `username` | `VARCHAR(50) UNIQUE` | `Username` | `string` |
| `password_hash` | `VARCHAR(255)` | `PasswordHash` *(only on `UserAuthRecord` / `NewUserRecord`)* | `string` |
| `full_name` | `VARCHAR(120)` | `FullName` | `string` |
| `email` | `VARCHAR(150) NULL UNIQUE` | `Email` | `string?` |
| `phone` | `VARCHAR(25) NULL` | `Phone` | `string?` |
| `is_active` | `TINYINT(1)` | `IsActive` | `bool` |
| `last_login_at` | `DATETIME NULL` | `LastLoginAt` | `DateTime?` |
| `created_at` | `TIMESTAMP` | `CreatedAt` | `DateTime` |
| `updated_at` | `TIMESTAMP` | `UpdatedAt` | `DateTime` |

---

## 3. Repository Interfaces & Implementations

All repository contracts and implementations are declared `internal` so UI ViewModels and XAML bindings cannot bypass authorized application services. All database access uses `DatabaseConnection`, parameterized `MySqlCommand` queries, `CancellationToken`, and `await using` disposal.

### `Repositories/Auth/IAuthRepository` (`AuthRepository`)
- `GetAuthRecordByUsernameAsync(username, ct)`: Loads `UserAuthRecord` (joined with `roles`) for credential and active-status verification.
- `AnyUsersExistAsync(ct)` / `AnyUsersExistForUpdateAsync(connection, transaction, ct)`: Checks whether any users exist; the `FOR UPDATE` overload supports race-free first-time Administrator provisioning.
- `UpdateLastLoginAsync(userId, ct)`: Updates `last_login_at = CURRENT_TIMESTAMP` after successful authentication.
- `UpdatePasswordHashAsync(...)`: Standalone and transaction-aware overloads to persist a newly hashed password.

### `Repositories/Admin/IUserRepository` (`UserRepository`)
- `GetByIdAsync(...)`: Standalone and transaction-aware lookup returning `User?` (never `PasswordHash`).
- `GetAllAsync(ct)` & `SearchAsync(filter, ct)`: Retrieves users joined with `roles`, supporting escaped `LIKE` search (`username`, `full_name`, `email`, `phone`), `RoleId`, and `IsActive` filters.
- `UsernameExistsAsync(username, excludeUserId?, ct)` & `EmailExistsAsync(email, excludeUserId?, ct)`: Uniqueness checks supporting both create and edit validation.
- `AnyUsersExistAsync(ct)`: Checks whether any user accounts exist.
- `GetActiveAdministratorCountAsync(ct)` & `GetActiveAdministratorIdsForUpdateAsync(connection, transaction, ct)`: Counts active users assigned to the active `Administrator` role, with `FOR UPDATE` row locking for atomic last-administrator protection.
- `CreateAsync(...)`: Standalone and transaction-aware user insertion accepting an already-hashed `NewUserRecord`.
- `UpdateDetailsAsync(...)`: Standalone and transaction-aware update of permitted fields (`role_id`, `full_name`, `email`, `phone`).
- `UpdatePasswordHashAsync(...)`: Standalone and transaction-aware password hash update (for admin password reset).
- `SetActiveStatusAsync(...)`: Standalone and transaction-aware account activation/deactivation (`is_active`), preserving audit history (`ON DELETE RESTRICT` compliant—no physical deletes).

### `Repositories/Admin/IRoleRepository` (`RoleRepository`)
- `GetAllAsync(ct)` & `GetActiveAsync(ct)`: Lists all or active roles.
- `GetByIdAsync(roleId, ct)` & `GetByNameAsync(roleName, ct)`: Looks up individual roles.
- `GetSystemRoleAsync(...)`: Standalone and transaction-aware resolution of `SystemRole.Administrator`, `SystemRole.Pharmacist`, and `SystemRole.Cashier` by `role_name` without hardcoded `role_id` values.

---

## 4. Handling of Sensitive Password Information

1. **No `PasswordHash` on `User`:** UI ViewModels, user management grids, profile views, and session state hold `User`, which physically lacks a `PasswordHash` property.
2. **Internal Authentication Boundary:** `UserAuthRecord` and `NewUserRecord` are `internal` and only consumed inside `Services/Auth/` and `Services/Admin/`.
3. **Hashing Responsibility:** Repositories never hash or compare plaintext passwords; services generate salted PBKDF2-SHA256 hashes before calling `CreateAsync` or `UpdatePasswordHashAsync` and verify hashes against `UserAuthRecord.PasswordHash`.
4. **Credential-Safe Exceptions:** `RepositoryExecutionHelper.TranslateMySqlException` translates MySQL error codes (e.g., `1062` unique key, `1045` access denied, `1451`/`1452` foreign key, `3819` check constraint) into clean domain messages without exposing raw SQL, passwords, or connection strings.

---

## 5. Service Layer Integration Points (Next Phase)

- **Authentication Service (`Services/Auth/`):**
  - Calls `IAuthRepository.AnyUsersExistAsync` on startup to decide between First-Time Administrator Setup and Login.
  - For First-Time Administrator Setup, opens a `MySqlConnection` + `MySqlTransaction` via `DatabaseConnection.OpenConnectionAsync`, calls `IAuthRepository.AnyUsersExistForUpdateAsync`, resolves `SystemRole.Administrator` via `IRoleRepository.GetSystemRoleAsync`, inserts the initial admin via `IUserRepository.CreateAsync`, and commits atomically.
  - During Login, calls `IAuthRepository.GetAuthRecordByUsernameAsync`, verifies the PBKDF2 hash, checks `IsActive && IsRoleActive`, calls `IAuthRepository.UpdateLastLoginAsync`, and stores `authRecord.ToSafeUser()` in `ISessionService`.
- **Authorization & User Administration Services (`Services/Auth/`, `Services/Admin/`):**
  - Enforce role permissions from `Database/BusinessRules.md` using `User.RoleName` (`SystemRoleNames`) and `IsRoleActive`.
  - Before deactivating an account or changing a user's role away from `Administrator`, open a transaction, call `IUserRepository.GetActiveAdministratorIdsForUpdateAsync`, verify at least one other active administrator remains, and perform `SetActiveStatusAsync` / `UpdateDetailsAsync` inside the same transaction.
