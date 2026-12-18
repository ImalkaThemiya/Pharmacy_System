using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Navigation;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Contracts;
using MediCarePharmacy.ViewModels.Dashboard;
using MediCarePharmacy.ViewModels.Inventory;
using MediCarePharmacy.ViewModels.Purchasing;
using MediCarePharmacy.ViewModels.Reports;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Non-destructive unit tests for Member 03 Prompt 07 (IPurchaseSummaryService RBAC,
/// PurchaseDashboardWidgetViewModel KPIs/charts/empty/error states, permission-controlled
/// dashboard quick actions, and role-scoped DashboardViewModel compatibility).
/// </summary>
internal static class PurchaseDashboardUnitTests
{
    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("PDASH-01: PurchaseSummaryService RBAC (Admin/Pharm allow; Cashier/unauth/expired deny)", TestSummaryServiceAuthorizationAsync, record);
        await RunCaseAsync("PDASH-02: PurchaseDashboardWidgetViewModel KPIs, recent receipts, trend chart, empty & error recovery", TestDashboardWidgetMetricsAndStatesAsync, record);
        await RunCaseAsync("PDASH-03: Permission-controlled Quick Actions (Add Supplier, New Purchase, History, Reports & Cashier deny)", TestDashboardQuickActionsAsync, record);
        await RunCaseAsync("PDASH-04: DashboardViewModel preserves Member 01/02/04 visibility while exposing role-scoped purchasing widget", TestDashboardViewModelCompatibilityAsync, record);
    }

    private static async Task TestSummaryServiceAuthorizationAsync()
    {
        StubDashboardReportRepo repo = new();

        // Administrator allowed
        (_, AuthorizationService adminAuth) = CreateAuth(SystemRoleNames.Administrator);
        PurchaseSummaryService adminSvc = new(repo, adminAuth, () => new DateOnly(2026, 12, 18));
        PurchaseDashboardSummary adminSum = await adminSvc.GetDashboardSummaryAsync();
        TestAssert.Equal(5, adminSum.ActiveSuppliersCount, "Admin receives live active suppliers count.");
        TestAssert.Equal(12, adminSum.TotalReceivedPurchasesCount, "Admin receives total received count.");

        // Inventory Manager allowed
        (SessionService invSession, AuthorizationService invAuth) = CreateAuth(SystemRoleNames.InventoryManager);
        PurchaseSummaryService invSvc = new(repo, invAuth, () => new DateOnly(2026, 12, 18));
        PurchaseDashboardSummary invSum = await invSvc.GetDashboardSummaryAsync();
        TestAssert.Equal(2000.00m, invSum.TodayNetExpenditureLkr, "Inventory Manager receives today's expenditure.");

        // Pharmacist denied under revised 4-role matrix
        (_, AuthorizationService pharmAuth) = CreateAuth(SystemRoleNames.Pharmacist);
        PurchaseSummaryService pharmSvc = new(repo, pharmAuth);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => pharmSvc.GetDashboardSummaryAsync(),
            "Pharmacist must be denied purchasing dashboard metrics.");

        // Cashier denied
        (_, AuthorizationService cashierAuth) = CreateAuth(SystemRoleNames.Cashier);
        PurchaseSummaryService cashierSvc = new(repo, cashierAuth);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => cashierSvc.GetDashboardSummaryAsync(),
            "Cashier must be denied purchasing dashboard metrics.");

        // Unauthenticated denied
        (_, AuthorizationService unauthAuth) = CreateAuth(null);
        PurchaseSummaryService unauthSvc = new(repo, unauthAuth);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => unauthSvc.GetDashboardSummaryAsync(),
            "Unauthenticated user must be denied purchasing dashboard metrics.");

        // Expired session denied
        invSession.ExpireSession();
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => invSvc.GetDashboardSummaryAsync(),
            "Expired session must be denied purchasing dashboard metrics.");
    }

    private static async Task TestDashboardWidgetMetricsAndStatesAsync()
    {
        (_, AuthorizationService auth) = CreateAuth(SystemRoleNames.InventoryManager);
        FakeSummaryService summarySvc = new();

        PurchaseDashboardWidgetViewModel widget = new(auth, summarySvc);
        await widget.LoadAsync();

        TestAssert.Equal(5, widget.ActiveSuppliersCount, "Active suppliers count.");
        TestAssert.Equal(12, widget.TotalReceivedPurchasesCount, "Total received purchases count.");
        TestAssert.Equal("LKR 2,000.00", widget.TodayExpenditureDisplay, "Today's expenditure LKR display.");
        TestAssert.Equal("LKR 18,500.00", widget.MonthExpenditureDisplay, "Month's expenditure LKR display.");
        TestAssert.Equal(1, widget.RecentReceivedPurchases.Count, "Recent received purchase loaded.");
        TestAssert.Equal(2, widget.MonthlyTrendPoints.Count, "Monthly trend points loaded.");
        TestAssert.True(widget.MonthlyTrendPoints.All(p => p.BarWidth >= 6.0 && p.BarWidth <= 190.0), "Trend bar widths bounded.");

        // Empty state when zero purchases exist
        summarySvc.NextSummary = new PurchaseDashboardSummary(0, 0m, 0, 0m, 2, 0, Array.Empty<PurchaseListItem>(), Array.Empty<PurchasePeriodReportItem>());
        await widget.LoadAsync();
        TestAssert.True(widget.IsRecentPurchasesEmpty && !widget.HasTrendData, "Empty state shown for zero received purchases.");

        // Error state + retry recovery
        summarySvc.ThrowOnNext = new InvalidOperationException("Database temporarily unreachable.");
        await widget.LoadAsync();
        TestAssert.True(widget.HasError && !widget.IsRecentPurchasesEmpty, "Error banner displayed on failure.");

        await widget.LoadAsync();
        TestAssert.True(!widget.HasError, "Retry clears error cleanly.");
    }

    private static async Task TestDashboardQuickActionsAsync()
    {
        // Inventory Manager: all 4 quick actions enabled and route through existing NavigationKeys & ViewModels
        (_, AuthorizationService invAuth) = CreateAuth(SystemRoleNames.InventoryManager);
        NavigationService nav = new(invAuth);
        FakeSummaryService summarySvc = new();
        FakeDialogService dialog = new();
        FakeSupplierDialogService supDialog = new() { NextAddResult = true };
        FakeSupplierService supSvc = new();

        PurchasesViewModel purchasesVm = new(
            new StubSupplierLookup(),
            new StubMedicineLookup(),
            invAuth,
            dialog,
            searchDebounceDelay: TimeSpan.Zero);

        ReportsViewModel reportsVm = new(
            InventoryViewModel.CreateDefaultReportsViewModel(),
            new PurchaseReportsViewModel(new StubReportSvc(), invAuth, new CsvExportService(), new StubExportDialog()),
            authorizationService: invAuth);

        nav.Register(NavigationKey.Purchases, () => purchasesVm);
        nav.Register(NavigationKey.Reports, () => reportsVm);

        PurchaseDashboardWidgetViewModel widget = new(
            authorizationService: invAuth,
            summaryService: summarySvc,
            navigationService: nav,
            supplierService: supSvc,
            supplierDialogService: supDialog,
            dialogService: dialog);

        TestAssert.True(widget.CanAddSupplier && widget.CanCreateNewPurchase && widget.CanViewPurchaseHistory && widget.CanViewPurchaseReports,
            "Inventory Manager must have all 4 quick actions enabled.");

        // 1. Add Supplier quick action opens Add Supplier dialog and refreshes dashboard metrics
        int loadsBefore = summarySvc.CallCount;
        await widget.ExecuteAddSupplierAsync();
        TestAssert.Equal(1, supDialog.AddCalls, "Add Supplier dialog opened.");
        TestAssert.Equal(loadsBefore + 1, summarySvc.CallCount, "Dashboard refreshed after adding supplier.");

        // 2. View Purchase History quick action navigates to NavigationKey.Purchases
        widget.ExecuteViewPurchaseHistory();
        TestAssert.Equal(NavigationKey.Purchases, nav.CurrentKey, "View Purchase History navigates to Purchases.");
        TestAssert.True(!purchasesVm.IsCreatingPurchase, "History view shown (not creation form).");

        // 3. New Purchase quick action navigates to NavigationKey.Purchases AND opens New Purchase entry
        await widget.ExecuteNewPurchaseAsync();
        TestAssert.Equal(NavigationKey.Purchases, nav.CurrentKey, "New Purchase navigates to Purchases.");
        TestAssert.True(purchasesVm.IsCreatingPurchase, "New Purchase opens PurchaseEntryViewModel.");

        // 4. View Purchase Reports quick action navigates to NavigationKey.Reports AND selects Purchasing tab
        widget.ExecuteViewPurchaseReports();
        TestAssert.Equal(NavigationKey.Reports, nav.CurrentKey, "View Purchase Reports navigates to Reports.");
        TestAssert.Equal("Purchasing", reportsVm.ActiveReportSection, "ReportsView switches to Purchasing tab.");

        // Cashier: ALL 4 quick actions and purchasing metrics must be denied!
        (_, AuthorizationService cashierAuth) = CreateAuth(SystemRoleNames.Cashier);
        NavigationService cashierNav = new(cashierAuth);
        cashierNav.Register(NavigationKey.Purchases, () => purchasesVm);
        cashierNav.Register(NavigationKey.Reports, () => reportsVm);
        FakeDialogService cashierDialog = new();

        PurchaseDashboardWidgetViewModel cashierWidget = new(
            authorizationService: cashierAuth,
            summaryService: summarySvc,
            navigationService: cashierNav,
            supplierService: supSvc,
            supplierDialogService: supDialog,
            dialogService: cashierDialog);

        TestAssert.True(!cashierWidget.HasAnyPurchasingAccess && !cashierWidget.CanViewPurchasingMetrics && !cashierWidget.HasAnyQuickAction,
            "Cashier must have zero purchasing metrics or quick actions.");
        await cashierWidget.ExecuteAddSupplierAsync();
        await cashierWidget.ExecuteNewPurchaseAsync();
        cashierWidget.ExecuteViewPurchaseHistory();
        cashierWidget.ExecuteViewPurchaseReports();
        TestAssert.Equal(4, cashierDialog.AccessDeniedCalls, "Unauthorized quick actions invoke ShowAccessDenied.");
        TestAssert.True(cashierNav.CurrentKey is null, "Unauthorized quick actions must never navigate.");
    }

    private static Task TestDashboardViewModelCompatibilityAsync()
    {
        (_, AuthorizationService adminAuth) = CreateAuth(SystemRoleNames.Administrator);
        DashboardViewModel adminDash = new(adminAuth);
        TestAssert.True(adminDash.CanViewFinancialSummary && adminDash.CanViewPurchasingDashboard,
            "Admin sees both financial summary and purchasing dashboard.");

        (_, AuthorizationService invAuth) = CreateAuth(SystemRoleNames.InventoryManager);
        DashboardViewModel invDash = new(invAuth);
        TestAssert.True(!invDash.CanViewFinancialSummary && invDash.TodaysSalesDisplay == "Restricted" && invDash.CanViewPurchasingDashboard && invDash.CanViewInventoryAlertsSummary,
            "Inventory Manager hides sales financial summary while seeing inventory alerts and purchasing dashboard.");

        (_, AuthorizationService pharmAuth) = CreateAuth(SystemRoleNames.Pharmacist);
        DashboardViewModel pharmDash = new(pharmAuth);
        TestAssert.True(!pharmDash.CanViewFinancialSummary && pharmDash.TodaysSalesDisplay == "Restricted" && !pharmDash.CanViewPurchasingDashboard && pharmDash.CanViewInventoryAlertsSummary,
            "Pharmacist hides sales financial summary and purchasing dashboard while seeing inventory alerts.");

        (_, AuthorizationService cashierAuth) = CreateAuth(SystemRoleNames.Cashier);
        DashboardViewModel cashierDash = new(cashierAuth);
        TestAssert.True(!cashierDash.CanViewFinancialSummary && !cashierDash.CanViewInventoryAlertsSummary && !cashierDash.CanViewPurchasingDashboard,
            "Cashier hides financial, inventory alert, and purchasing dashboard sections.");

        return Task.CompletedTask;
    }

    private static (SessionService Session, AuthorizationService Auth) CreateAuth(string? roleName)
    {
        SessionService session = new();
        User? user = null;
        if (!string.IsNullOrWhiteSpace(roleName))
        {
            user = new User
            {
                UserId = 10,
                RoleId = roleName == SystemRoleNames.Administrator ? 1u : roleName == SystemRoleNames.Pharmacist ? 2u : roleName == SystemRoleNames.InventoryManager ? 4u : 3u,
                RoleName = roleName,
                IsRoleActive = true,
                Username = $"dash_{roleName.ToLowerInvariant()}",
                FullName = $"Dash {roleName}",
                IsActive = true
            };
            ((ISessionInitializer)session).InitializeSession(user, DateTime.UtcNow);
        }

        return (session, new AuthorizationService(session, session, new ValidRevalidator(user)));
    }

    private static async Task RunCaseAsync(string name, Func<Task> test, Action<string, bool, string> record)
    {
        try
        {
            await test();
            record(name, true, "Passed");
        }
        catch (Exception ex)
        {
            record(name, false, ex.Message);
        }
    }

    private sealed class ValidRevalidator : IAccountStatusRevalidator
    {
        private readonly User? _user;
        public ValidRevalidator(User? user) => _user = user;
        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken ct = default) =>
            Task.FromResult(new AccountRevalidationResult(AccountRevalidationOutcome.Valid, _user));
    }

    private sealed class StubDashboardReportRepo : IPurchaseReportRepository
    {
        public Task<PurchaseDashboardSummary> GetDashboardSummaryAsync(DateOnly today, CancellationToken ct = default) =>
            Task.FromResult(new PurchaseDashboardSummary(1, 2000m, 4, 18500m, 5, 12, Array.Empty<PurchaseListItem>(), Array.Empty<PurchasePeriodReportItem>()));
        public Task<PurchaseExpenditureSummary> GetExpenditureSummaryAsync(PurchaseReportFilter f, CancellationToken ct = default) => Task.FromResult(new PurchaseExpenditureSummary(0, 0, 0, 0m, 0m, 0m));
        public Task<IReadOnlyList<PurchasePeriodReportItem>> GetPeriodBreakdownAsync(PurchaseReportFilter f, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchasePeriodReportItem>>([]);
        public Task<IReadOnlyList<SupplierPurchaseReportItem>> GetSupplierSummaryReportAsync(PurchaseReportFilter f, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SupplierPurchaseReportItem>>([]);
        public Task<IReadOnlyList<MedicinePurchaseReportItem>> GetMedicineSummaryReportAsync(PurchaseReportFilter f, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MedicinePurchaseReportItem>>([]);
        public Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetReportFilterSuppliersAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseSupplierFilterItem>>([]);
        public Task<IReadOnlyList<PurchaseMedicineFilterItem>> GetReportFilterMedicinesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseMedicineFilterItem>>([]);
    }

    private sealed class FakeSummaryService : IPurchaseSummaryService
    {
        public int CallCount { get; private set; }
        public Exception? ThrowOnNext { get; set; }
        public PurchaseDashboardSummary NextSummary { get; set; } = new(
            TodayPurchaseCount: 1,
            TodayNetExpenditureLkr: 2000.00m,
            MonthPurchaseCount: 4,
            MonthNetExpenditureLkr: 18500.00m,
            ActiveSuppliersCount: 5,
            TotalReceivedPurchasesCount: 12,
            RecentReceivedPurchases:
            [
                new(1, "PO-20261218-DASH01", 1, "SUP-01", "Lanka Pharma", "INV-1", new DateTime(2026, 12, 18), 2, 15, 2250m, 250m, 2000m, PurchaseStatus.Received, "pharm")
            ],
            MonthlyExpenditureTrend:
            [
                new("2026-11", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 3, 40, 12000m, 500m, 11500m),
                new("2026-12", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 18), 4, 55, 19000m, 500m, 18500m)
            ]);

        public Task<PurchaseDashboardSummary> GetDashboardSummaryAsync(CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (ThrowOnNext is not null)
            {
                Exception ex = ThrowOnNext;
                ThrowOnNext = null;
                throw ex;
            }

            return Task.FromResult(NextSummary);
        }
    }

    private sealed class FakeDialogService : IDialogService
    {
        public int AccessDeniedCalls { get; private set; }
        public bool Confirm(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel", bool isDestructive = false) => true;
        public void ShowAccessDenied(string? message = null) => AccessDeniedCalls++;
    }

    private sealed class FakeSupplierDialogService : ISupplierDialogService
    {
        public int AddCalls { get; private set; }
        public bool NextAddResult { get; set; }
        public bool ShowAddSupplierDialog(ISupplierService supplierService) { AddCalls++; return NextAddResult; }
        public bool ShowEditSupplierDialog(ISupplierService supplierService, Supplier existingSupplier) => false;
        public void ShowSupplierDetailsDialog(SupplierDetailsDto details, IReadOnlyList<PurchaseListItem> purchaseHistory, string dateFormat, Func<uint, Task>? onViewPurchaseDetails = null) { }
    }

    private sealed class FakeSupplierService : ISupplierService
    {
        public Task<IReadOnlyList<SupplierListItem>> SearchAsync(SupplierSearchCriteria? c = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SupplierListItem>>([]);
        public Task<SupplierSummaryStatisticsDto> GetSummaryStatisticsAsync(CancellationToken ct = default) => Task.FromResult(new SupplierSummaryStatisticsDto(0, 0, 0));
        public Task<SupplierDetailsDto?> GetDetailsAsync(uint id, CancellationToken ct = default) => Task.FromResult<SupplierDetailsDto?>(null);
        public Task<uint> CreateAsync(SupplierCreateRequest r, CancellationToken ct = default) => Task.FromResult(1u);
        public Task UpdateAsync(SupplierUpdateRequest r, CancellationToken ct = default) => Task.CompletedTask;
        public Task ActivateAsync(uint id, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeactivateAsync(uint id, CancellationToken ct = default) => Task.CompletedTask;
        public Task<SupplierPurchaseSummaryDto?> GetPurchaseSummaryAsync(uint id, CancellationToken ct = default) => Task.FromResult<SupplierPurchaseSummaryDto?>(null);
        public Task<IReadOnlyList<PurchaseListItem>> GetPurchaseHistoryAsync(uint id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseListItem>>([]);
    }

    private sealed class StubSupplierLookup : ISupplierLookupService
    {
        public Task<IReadOnlyList<SupplierLookupItem>> SearchActiveSuppliersAsync(string? s = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SupplierLookupItem>>([]);
        public Task<SupplierLookupItem?> GetActiveSupplierByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<SupplierLookupItem?>(null);
        public Task<IReadOnlyList<SupplierLookupItem>> GetActiveSuppliersAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SupplierLookupItem>>([]);
        public Task<SupplierLookupItem?> GetSupplierReferenceByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<SupplierLookupItem?>(null);
    }

    private sealed class StubMedicineLookup : IMedicineLookupService
    {
        public Task<IReadOnlyList<MedicineLookupItem>> SearchActiveMedicinesAsync(string? s = null, uint? c = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MedicineLookupItem>>([]);
        public Task<MedicineLookupItem?> GetByIdAsync(uint id, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(null);
        public Task<MedicineLookupItem?> GetByBarcodeAsync(string b, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(null);
        public Task<MedicineLookupItem?> GetByCodeAsync(string c, CancellationToken ct = default) => Task.FromResult<MedicineLookupItem?>(null);
    }

    private sealed class StubReportSvc : IPurchaseReportService
    {
        public Task<PurchaseExpenditureSummary> GetExpenditureSummaryAsync(PurchaseReportFilter f, CancellationToken ct = default) => Task.FromResult(new PurchaseExpenditureSummary(0, 0, 0, 0m, 0m, 0m));
        public Task<IReadOnlyList<PurchasePeriodReportItem>> GetPeriodBreakdownAsync(PurchaseReportFilter f, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchasePeriodReportItem>>([]);
        public Task<IReadOnlyList<SupplierPurchaseReportItem>> GetSupplierPurchaseReportAsync(PurchaseReportFilter f, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SupplierPurchaseReportItem>>([]);
        public Task<IReadOnlyList<MedicinePurchaseReportItem>> GetMedicinePurchaseReportAsync(PurchaseReportFilter f, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MedicinePurchaseReportItem>>([]);
        public Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetReportFilterSuppliersAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseSupplierFilterItem>>([]);
        public Task<IReadOnlyList<PurchaseMedicineFilterItem>> GetReportFilterMedicinesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseMedicineFilterItem>>([]);
    }

    private sealed class StubExportDialog : IReportExportDialogService
    {
        public string? ShowSaveCsvDialog(string defaultFileName) => null;
    }
}
