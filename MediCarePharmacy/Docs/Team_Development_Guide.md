# MediCarePharmacy — Team Development Guide

This guide establishes folder ownership, Git branching conventions, navigation integration rules, and collaboration practices so all four developers can build their modules independently with minimal merge conflicts.

---

## 1. Team Module Allocation & Folder Ownership

| Member | Functional Responsibility | Owned Folders | Navigation Keys |
| :--- | :--- | :--- | :--- |
| **Member 1** | Authentication, login/first-admin setup, user management, RBAC enforcement, administration & settings | `Views/Auth/`, `Views/Admin/`<br>`ViewModels/Auth/`, `ViewModels/Admin/`<br>`Services/Auth/`, `Services/Admin/`<br>`Repositories/Auth/`, `Repositories/Admin/` | `Users`, `Settings` (+ Login flow) |
| **Member 2** | Medicine catalog, categories, batch inventory, FEFO queries, expiry tracking, stock adjustments & low-stock alerts | `Views/Inventory/`<br>`ViewModels/Inventory/`<br>`Services/Inventory/`<br>`Repositories/Inventory/` | `Medicines`, `Inventory` (+ Inventory Reports) |
| **Member 3** | Supplier management, purchase orders, atomic batch stock receiving & purchase reports | `Views/Purchasing/`<br>`ViewModels/Purchasing/`<br>`Services/Purchasing/`<br>`Repositories/Purchasing/` | `Suppliers`, `Purchases` (+ Purchase Reports) |
| **Member 4** | Sales / POS billing, FEFO dispensing transactions, customer management, payments & LKR financial reports | `Views/Sales/`<br>`ViewModels/Sales/`<br>`Services/Sales/`<br>`Repositories/Sales/` | `SalesPos`, `Customers` (+ Financial Reports) |

### Shared Areas (Coordinate Before Editing)
The following files are shared across all four members. Keep edits minimal and coordinate via pull requests into `develop`:
- `Data/` (`DatabaseConnection.cs`, `DatabaseConfiguration.cs`)
- `Database/` (Schema scripts — **do not alter table definitions without full-team agreement**)
- `Resources/` (`Colors.xaml`, `Typography.xaml`, `Controls.xaml`, `NavigationViewTemplates.xaml`, `Styles.xaml`)
- `Views/MainWindow.xaml`, `Views/Components/`, `Views/Dashboard/`, `Views/Reports/`
- `ViewModels/MainViewModel.cs`, `ViewModels/Dashboard/`, `ViewModels/Reports/`
- `Services/Navigation/NavigationBootstrapper.cs`, `Services/Common/`

---

## 2. Git & Branching Workflow

The repository maintains two long-lived branches:
- `main` — Stable milestone releases only.
- `develop` — Active integration branch where all approved module pull requests merge.

### Feature Branch Naming Convention
Always create feature branches from an up-to-date `develop` branch using the pattern `feature/m<member>-<short-scope>`:

| Member | Suggested Feature Branches |
| :--- | :--- |
| **Member 1** | `feature/m1-auth-rbac`, `feature/m1-user-management`, `feature/m1-settings` |
| **Member 2** | `feature/m2-medicines-categories`, `feature/m2-inventory-batches`, `feature/m2-expiry-alerts` |
| **Member 3** | `feature/m3-suppliers`, `feature/m3-purchases-receiving`, `feature/m3-purchase-reports` |
| **Member 4** | `feature/m4-customers`, `feature/m4-pos-sales-payments`, `feature/m4-financial-reports` |

### Recommended Daily Git Workflow
1. Sync your local `develop`: `git checkout develop` then `git pull origin develop`.
2. Branch off `develop`: `git checkout -b feature/m2-medicines-categories`.
3. Work strictly inside your assigned module folders.
4. Build locally (`dotnet build`) and verify zero warnings/errors before pushing.
5. Open a Pull Request into `develop` for peer review. Never push directly to `main`.

---

## 3. Adding or Wiring Your Module Into Navigation

The shell uses a decoupled registry so team members do not need to edit `MainWindow.xaml` or `MainViewModel.cs`:

1. Keep your ViewModel inside `ViewModels/<YourModule>/` inheriting from `BaseViewModel`, and set `PageTitle` and `PageSubtitle` in its constructor.
2. Keep your View (`UserControl`) inside `Views/<YourModule>/`.
3. In `Services/Navigation/NavigationBootstrapper.cs`, update **only** the registration lines under your member comment block (e.g., constructing your ViewModel with its Service/Repository dependencies).
4. If you add a new ViewModel class name, update only your member section in `Resources/NavigationViewTemplates.xaml`.

---

## 4. Database, Transaction & Security Rules

1. **Credentials:** Never hardcode MySQL passwords, connection strings with passwords, or default user passwords in code, XAML, SQL, or docs. Always rely on `DatabaseConnection` + the `MEDICARE_DB_PASSWORD` environment variable.
2. **Database Diagnostics:** To test your local MySQL setup at any time during development, navigate to **Settings → Open Connection Test** to run the preserved `SELECT 1` diagnostic utility.
3. **Authentication Notice:** The Phase 03 shell displays all 10 sidebar items for development convenience only. Placeholder navigation is **not** security—Member 1 will implement real login, salted password hashing, and role-based route/action enforcement (`Administrator`, `Pharmacist`, `Cashier`) in the next phase.
4. **Atomic Transactions:** Member 2 (stock adjustments/expiry write-offs), Member 3 (purchase receiving), and Member 4 (POS sales/payments/voids) must execute multi-table writes inside a single `MySqlTransaction` and always keep `medicine_batches.available_quantity` synchronized with `stock_movements`.
5. **No Physical Deletions:** Deactivate master records (`is_active = 0`) instead of issuing `DELETE` statements on referenced entities.
6. **Exact Money Types:** Always use C# `decimal` and MySQL `DECIMAL(12,2)` for `LKR` amounts.

---

## 5. Pull Request Checklist

Before opening a PR into `develop`, verify:
- [ ] `dotnet build .\MediCarePharmacy.slnx` succeeds with `0` errors and `0` warnings.
- [ ] All UI views reuse centralized styles from `Resources/` and shared components from `Views/Components/`.
- [ ] All SQL queries use parameterized `MySqlCommand` parameters (no string concatenation).
- [ ] No secrets, `.env` files, or local user settings are staged (`git status`).
- [ ] Only your assigned module folders (and minimal agreed navigation wiring) were modified.
