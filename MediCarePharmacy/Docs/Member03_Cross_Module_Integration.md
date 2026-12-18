# MediCarePharmacy — Member 03: Dashboard & Cross-Module Integration (Prompt 07)

**Owner:** Member 03 (Suppliers & Purchase Management)  
**Branch:** `feature/purchases` (shared integration target: `dev1`)  
**Database:** `medicare_pharmacy` (`InnoDB`, `utf8mb4_unicode_ci`)  
**Status:** Prompt 07 Complete — Live MySQL purchasing dashboard KPIs, recently received purchases, 6-month expenditure trend, permission-controlled dashboard quick actions, and end-to-end verified cross-module consistency across Member 01 (Auth/RBAC), Member 02 (Inventory), and Member 03 (Suppliers/Purchases/Reports).

---

## 1. Dashboard Integration (`IPurchaseSummaryService`)

- Implemented `Services/Purchasing/PurchaseSummaryService.cs` (`IPurchaseSummaryService.GetDashboardSummaryAsync`) backed by `PurchaseReportRepository.GetDashboardSummaryAsync(DateOnly today, CancellationToken)`.
- Enforces `Permission.ViewPurchaseReports` via `IAuthorizationService.RequirePermissionAsync` (live database user/role revalidation).
- Computes live MySQL metrics strictly from `status = 'RECEIVED'` purchases (excluding `PENDING` and `CANCELLED` from all counts and LKR expenditure totals):
  - **Total Active Suppliers** (`suppliers.is_active = 1`)
  - **Total Received Purchases** (`purchases.status = 'RECEIVED'`)
  - **Today's Purchase Expenditure (`LKR`)** + today's received count
  - **Current Month's Purchase Expenditure (`LKR`)** + current month's received count
  - **Recently Received Purchases** (latest 5 `RECEIVED` purchases with supplier, date, line/unit counts, grand total, and **Details** action)
  - **Monthly Purchase Expenditure Trend** (last 6 months rendered via a zero-dependency native WPF proportional bar chart in Primary Teal)
- Mounted via `PurchaseDashboardWidgetView` / `PurchaseDashboardWidgetViewModel` below the existing Member 1/2/4 dashboard cards in `Views/Dashboard/DashboardView.xaml`, preserving all existing role-scoped notices and placeholders untouched.

---

## 2. Permission-Controlled Quick Actions

| Quick Action | Required Permission(s) | Behavior (Reuses Existing Navigation / Dialogs) |
| :--- | :--- | :--- |
| **+ Add Supplier** | `Permission.ManageSuppliers` | Opens `ISupplierDialogService.ShowAddSupplierDialog` and refreshes Dashboard active supplier count on save |
| **+ New Purchase** | `Permission.ManagePurchases` & `Permission.ReceiveStock` | Navigates to existing `NavigationKey.Purchases` and opens `PurchasesViewModel.OpenNewPurchaseAsync()` |
| **Purchase History** | `Permission.ManagePurchases` | Navigates to existing `NavigationKey.Purchases` |
| **Purchase Reports** | `Permission.ViewPurchaseReports` | Navigates to existing `NavigationKey.Reports` and activates the `"Purchasing"` section on `ReportsViewModel` |

All four quick actions and dashboard metrics are hidden and programmatically blocked (`ShowAccessDenied`) for unauthorized roles (e.g., `Cashier`, unauthenticated, or expired sessions).

---

## 3. Cross-Module Consistency Verified (Isolated MySQL `medicare_pharmacy_test`)

Verified end-to-end after both a **successful** purchase (`PUR-INT-16`) and a **controlled rolled-back** purchase (`PUR-INT-17`):

1. **Member 02 Inventory Integration:**
   - `InventoryStockService.GetSellableStockAsync` & `IMedicineLookupService.GetByIdAsync` immediately reflect the exact received quantity (`+25` units).
   - `MedicineBatchService.GetBatchDetailsAsync` returns the newly created `medicine_batches` row with exact batch number, manufacture/expiry dates, LKR purchase/selling prices, and `purchase_item_id` link.
   - `StockMovementRepository.SearchAsync` contains exactly 1 `PURCHASE_IN` audit movement with `reference_type = 'PURCHASE'`, `reference_id = purchase_id`, and the authenticated `performed_by_user_id`.
   - `InventoryReportService.GetCurrentStockReportAsync` and `IInventoryAlertSummaryService.GetDashboardAlertSummaryAsync` reflect updated stock totals consistently without manual stock writes or duplicate movements.
2. **Member 03 Supplier Integration:**
   - `SupplierService.GetDetailsAsync`, `SupplierService.GetPurchaseHistoryAsync`, and `PurchaseReportService.GetSupplierPurchaseReportAsync` reflect the new purchase, incremented received count, LKR expenditure, and updated `LastPurchaseDate`.
   - Deactivating a supplier removes it from `ISupplierLookupService.GetActiveSuppliersAsync` (new purchases) while preserving it in supplier history and supplier purchase reports (`IsActive = false`).
3. **Rollback Isolation:**
   - A controlled failure on line 2 rolls back the entire transaction; Dashboard KPIs, Supplier purchase totals/counts, and Medicine sellable stock remain bit-for-bit unchanged.

---

## 4. Data Refresh & Lifecycle Strategy

- **No global event buses or leaky static subscriptions:** `NavigationService` constructs fresh module ViewModels on navigation, and `DashboardView.Loaded` invokes `DashboardViewModel.InitializeAsync()` -> `PurchaseDashboardWidgetViewModel.LoadAsync()` (with `CancellationTokenSource` + sequence gating), ensuring every visit to Dashboard, Suppliers, Purchases, Reports, or Inventory displays current MySQL data.
- Within `PurchasesView`, `PurchaseEntryViewModel.PurchaseRecorded` triggers immediate Purchase History refresh, and after receiving a purchase `PurchaseEntryViewModel` refreshes active supplier & medicine lookups so updated sellable quantities appear immediately.

---

## 5. Build & Test Results

Executed on branch `feature/purchases`:

```powershell
dotnet build .\MediCarePharmacy.slnx --configuration Debug
dotnet build .\MediCarePharmacy.slnx --configuration Release
dotnet run --project .\MediCarePharmacy.Tests\MediCarePharmacy.Tests.csproj -- --integration
```

- **Debug Build:** `0 Warning(s), 0 Error(s)`
- **Release Build:** `0 Warning(s), 0 Error(s)`
- **Automated Test Execution (isolated `medicare_pharmacy_test` DB; shared `medicare_pharmacy` untouched):** **123 passed, 0 failed, 123 total executed**
  - Member 01 (Auth & Admin): **43 / 43 PASS**
  - Member 02 + WPF Layout Smoke (`UI-01`..`UI-04`, including `DashboardView` with `PurchaseDashboardWidgetView` at `740×560` and `1160×760`) + Inventory Isolated MySQL (`INT-01`..`INT-08`): **20 / 20 PASS**
  - Member 03: **60 / 60 PASS**
    - Foundation (`PURCH-01`..`05`): 5/5 PASS
    - Suppliers Unit (`SUP-01`..`08`): 8/8 PASS
    - Purchase Entry Unit (`PUR-01`..`07`): 7/7 PASS
    - Transactional Receiving Unit (`PPROC-01`..`05`): 5/5 PASS
    - Purchase History Unit (`PHIST-01`..`05`): 5/5 PASS
    - Purchase Reports & CSV Unit (`PREP-01`..`06`): 6/6 PASS
    - Dashboard & Quick Actions Unit (`PDASH-01`..`04`): 4/4 PASS
    - Suppliers Isolated MySQL (`SUP-INT-01`..`03`): 3/3 PASS
    - Purchase, History, Reports & Cross-Module Isolated MySQL (`PUR-INT-01`..`17`, including `PUR-INT-16` & `PUR-INT-17`): 17/17 PASS

---

## 6. Remaining Cross-Module Dependencies (Outside Member 03 Scope)

1. **Member 02 Dashboard KPI Cards (`Total Medicines`, `Low-Stock Items`, `Expiring Medicines`, `Inventory Alerts`):** Those top-row cards in `DashboardView.xaml` are owned by Member 02 and remain untouched placeholders until Member 02 wires `IInventoryAlertSummaryService` into `DashboardViewModel`.
2. **Member 04 Dashboard Cards (`Today's Sales`, `Sales Overview`, `Recent Transactions`):** Owned by Member 04 and preserved untouched.
3. **Member 02 Global Authorization Wiring:** `MedicinesViewModel` and `InventoryViewModel` in `NavigationBootstrapper.cs` still use Member 02's default fail-closed `DefaultDenyInventoryAuthorizationProvider`; Member 03's purchasing flows use `PurchasingSessionAuthorizationAdapter` cleanly without modifying Member 02's registrations.
