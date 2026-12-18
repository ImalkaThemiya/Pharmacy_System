using System.IO;
using System.Text;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.ViewModels.Purchasing;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Non-destructive in-memory unit tests for Member 03 Prompt 06 (Supplier &amp; Purchase Reports:
/// calculations, RECEIVED-only normalization, RBAC, ViewModel sorting/charts/filters,
/// empty/error states, and formula-injection-safe UTF-8 BOM CSV export).
/// </summary>
internal static class PurchaseReportsUnitTests
{
    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("PREP-01: Expenditure summary average calculation, date validation & RECEIVED-only enforcement", TestCalculationsAndValidationAsync, record);
        await RunCaseAsync("PREP-02: PurchaseReportService RBAC enforces Permission.ViewPurchaseReports (Admin/Pharm allow; Cashier/unauth/expired deny)", TestReportAuthorizationAsync, record);
        await RunCaseAsync("PREP-03: PurchaseReportsViewModel KPIs, supplier sort modes, inactive suppliers & bar charts", TestViewModelReportsAndChartsAsync, record);
        await RunCaseAsync("PREP-04: PurchaseReportsViewModel date validation, Clear Filters, empty results & error retry", TestViewModelEmptyAndErrorStatesAsync, record);
        await RunCaseAsync("PREP-05: CSV export handles Unicode, RFC-4180 escaping & spreadsheet formula injection neutralization", TestCsvFormulaInjectionAndUnicodeAsync, record);
        await RunCaseAsync("PREP-06: CSV export handles cancelled SaveFileDialog and IOException cleanly", TestCsvCancelAndFileErrorsAsync, record);
    }

    private static async Task TestCalculationsAndValidationAsync()
    {
        PurchaseExpenditureSummary zeroSummary = new(0, 0, 0, 0m, 0m, 0m);
        TestAssert.Equal(0.00m, zeroSummary.AverageReceivedPurchaseValueLkr, "Zero purchases yields 0.00 average.");

        PurchaseExpenditureSummary threePurchases = new(3, 7, 50, 10200.00m, 200.00m, 10000.00m);
        TestAssert.Equal(3333.33m, threePurchases.AverageReceivedPurchaseValueLkr, "10000 / 3 rounds AwayFromZero to 3333.33.");

        PurchaseExpenditureSummary midpointSummary = new(2, 2, 10, 10.01m, 0.00m, 10.01m);
        TestAssert.Equal(5.01m, midpointSummary.AverageReceivedPurchaseValueLkr, "10.01 / 2 = 5.005 rounds AwayFromZero to 5.01.");

        // Service enforces RECEIVED status even if caller attempts Pending/Cancelled, and rejects StartDate > EndDate
        StubReportRepository repo = new();
        (SessionService session, AuthorizationService auth) = CreateAuth(SystemRoleNames.InventoryManager);
        PurchaseReportService service = new(repo, auth);

        await service.GetExpenditureSummaryAsync(new PurchaseReportFilter(StatusFilter: PurchaseStatus.Cancelled));
        TestAssert.Equal(PurchaseStatus.Received, repo.LastFilter?.StatusFilter, "Service must force RECEIVED-only financial filter.");

        PurchaseReportFilter badDates = new(StartDate: new DateOnly(2026, 12, 25), EndDate: new DateOnly(2026, 12, 10));
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => service.GetExpenditureSummaryAsync(badDates), "Invalid date range must fail.");
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => service.GetPeriodBreakdownAsync(badDates), "Period breakdown date range must fail.");
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => service.GetSupplierPurchaseReportAsync(badDates), "Supplier report date range must fail.");
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => service.GetMedicinePurchaseReportAsync(badDates), "Medicine report date range must fail.");
    }

    private static async Task TestReportAuthorizationAsync()
    {
        StubReportRepository repo = new();

        // Administrator allowed
        (_, AuthorizationService adminAuth) = CreateAuth(SystemRoleNames.Administrator);
        PurchaseReportService adminSvc = new(repo, adminAuth);
        PurchaseExpenditureSummary adminSum = await adminSvc.GetExpenditureSummaryAsync(new PurchaseReportFilter());
        TestAssert.True(adminSum is not null, "Administrator can view purchase reports.");

        // Inventory Manager allowed
        (SessionService invSession, AuthorizationService invAuth) = CreateAuth(SystemRoleNames.InventoryManager);
        PurchaseReportService invSvc = new(repo, invAuth);
        TestAssert.True(await invSvc.GetSupplierPurchaseReportAsync(new PurchaseReportFilter()) is not null, "Inventory Manager can view purchase reports.");

        // Pharmacist denied under revised 4-role matrix
        (_, AuthorizationService pharmAuth) = CreateAuth(SystemRoleNames.Pharmacist);
        PurchaseReportService pharmSvc = new(repo, pharmAuth);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => pharmSvc.GetExpenditureSummaryAsync(new PurchaseReportFilter()), "Pharmacist denied purchase summary.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => pharmSvc.GetSupplierPurchaseReportAsync(new PurchaseReportFilter()), "Pharmacist denied supplier purchase report.");

        // Cashier denied across all report methods
        (_, AuthorizationService cashierAuth) = CreateAuth(SystemRoleNames.Cashier);
        PurchaseReportService cashierSvc = new(repo, cashierAuth);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => cashierSvc.GetExpenditureSummaryAsync(new PurchaseReportFilter()), "Cashier denied summary.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => cashierSvc.GetPeriodBreakdownAsync(new PurchaseReportFilter()), "Cashier denied period.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => cashierSvc.GetSupplierPurchaseReportAsync(new PurchaseReportFilter()), "Cashier denied supplier report.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => cashierSvc.GetMedicinePurchaseReportAsync(new PurchaseReportFilter()), "Cashier denied medicine report.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => cashierSvc.GetReportFilterSuppliersAsync(), "Cashier denied supplier filter list.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => cashierSvc.GetReportFilterMedicinesAsync(), "Cashier denied medicine filter list.");

        // Unauthenticated denied
        (_, AuthorizationService unauthAuth) = CreateAuth(null);
        PurchaseReportService unauthSvc = new(repo, unauthAuth);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => unauthSvc.GetExpenditureSummaryAsync(new PurchaseReportFilter()), "Unauthenticated denied.");

        // Expired session denied
        invSession.ExpireSession();
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => invSvc.GetExpenditureSummaryAsync(new PurchaseReportFilter()), "Expired session denied.");
    }

    private static async Task TestViewModelReportsAndChartsAsync()
    {
        SessionService session = CreateSession(SystemRoleNames.InventoryManager);
        AuthorizationService auth = new(session, session, new ValidRevalidator());
        FakePurchaseReportService reportSvc = new();

        PurchaseReportsViewModel vm = new(
            reportSvc,
            auth,
            new CsvExportService(),
            new FakeExportDialogService(null));

        await vm.InitializeAsync();

        // KPI cards match summary
        TestAssert.Equal(5000.00m, vm.TotalExpenditureLkr, "Net expenditure 5000.00.");
        TestAssert.Equal(3, vm.TotalReceivedPurchases, "3 received purchases.");
        TestAssert.Equal(300.00m, vm.TotalDiscountsLkr, "300.00 discounts.");
        TestAssert.Equal(45, vm.TotalPurchasedQuantity, "45 purchased units.");
        TestAssert.Equal("LKR 1,666.67", vm.AveragePurchaseValueDisplay, "Average 5000/3 formatted.");

        // Charts populated with positive proportional widths
        TestAssert.Equal(2, vm.MonthlyChartPoints.Count, "2 monthly chart points.");
        TestAssert.True(vm.MonthlyChartPoints.All(p => p.BarWidth >= 6.0 && p.BarWidth <= 210.0), "Monthly bar widths bounded.");
        TestAssert.Equal(2, vm.SupplierChartPoints.Count, "2 supplier chart points.");
        TestAssert.True(vm.SupplierChartPoints.Any(p => p.Label.Contains("(Inactive)", StringComparison.Ordinal)),
            "Inactive supplier included and labeled in chart.");

        // Supplier report sorting: by Expenditure (default) vs by Purchase Count
        vm.SelectedReportType = vm.ReportTypes[2]; // Supplier Summary
        await vm.GenerateReportAsync();
        TestAssert.Equal(2, vm.SupplierRows.Count, "2 suppliers in report.");
        TestAssert.Equal("SUP-01", vm.SupplierRows[0].SupplierCode, "Highest expenditure supplier first by default.");
        TestAssert.Equal("Inactive", vm.SupplierRows[1].StatusLabel, "Inactive supplier status preserved.");

        vm.SelectedSupplierSort = vm.SupplierSortOptions[1]; // By Purchase Count Desc
        TestAssert.Equal("SUP-02", vm.SupplierRows[0].SupplierCode, "Highest purchase count supplier first when sorted by count.");

        // Medicine report
        vm.SelectedReportType = vm.ReportTypes[3]; // Medicine Summary
        await vm.GenerateReportAsync();
        TestAssert.Equal(1, vm.MedicineRows.Count, "1 medicine row.");
        TestAssert.Equal("LKR 140.00", vm.MedicineRows[0].AverageUnitCostDisplay, "Weighted avg cost displayed.");
        TestAssert.Equal("LKR 4,200.00", vm.MedicineRows[0].GrossCostDisplay, "Gross cost before discounts displayed.");
    }

    private static async Task TestViewModelEmptyAndErrorStatesAsync()
    {
        SessionService session = CreateSession(SystemRoleNames.InventoryManager);
        AuthorizationService auth = new(session, session, new ValidRevalidator());
        FakePurchaseReportService reportSvc = new()
        {
            Summary = new(0, 0, 0, 0m, 0m, 0m),
            PeriodItems = [],
            SupplierItems = [],
            MedicineItems = []
        };

        PurchaseReportsViewModel vm = new(reportSvc, auth, new CsvExportService(), new FakeExportDialogService(null));
        await vm.InitializeAsync();
        TestAssert.True(vm.IsCurrentReportEmpty && !vm.HasCurrentReportRows, "Empty state active for zero rows.");
        TestAssert.True(!vm.ExportCsvCommand.CanExecute(null), "Export CSV disabled when report has no rows.");

        // Invalid date range shows DateRangeError
        vm.FromDate = new DateTime(2026, 12, 20);
        vm.ToDate = new DateTime(2026, 12, 01);
        TestAssert.True(vm.HasDateRangeError, "DateRangeError shown.");

        // Clear Filters clears date range
        await vm.ClearFiltersAsync();
        TestAssert.True(!vm.HasDateRangeError && vm.FromDate is null && vm.ToDate is null, "ClearFilters resets date range.");

        // Database failure shows ErrorMessage and Retry clears it
        reportSvc.ThrowOnNextCall = new InvalidOperationException("Database unavailable.");
        await vm.GenerateReportAsync();
        TestAssert.True(vm.HasError, "ErrorMessage shown on DB failure.");

        await vm.GenerateReportAsync();
        TestAssert.True(!vm.HasError, "Retry clears ErrorMessage.");
    }

    private static async Task TestCsvFormulaInjectionAndUnicodeAsync()
    {
        // Unit checks on formula injection sanitizer
        TestAssert.Equal("'=SUM(A1:A5)", PurchaseReportCsvFormatter.SanitizeTextCell("=SUM(A1:A5)"), "Leading '=' neutralized.");
        TestAssert.Equal("'+1+2", PurchaseReportCsvFormatter.SanitizeTextCell("+1+2"), "Leading '+' neutralized.");
        TestAssert.Equal("'-cmd|' /C calc'!A0", PurchaseReportCsvFormatter.SanitizeTextCell("-cmd|' /C calc'!A0"), "Leading '-' neutralized.");
        TestAssert.Equal("'@HYPERLINK(\"http://evil\")", PurchaseReportCsvFormatter.SanitizeTextCell("@HYPERLINK(\"http://evil\")"), "Leading '@' neutralized.");
        TestAssert.Equal("'  =1+1", PurchaseReportCsvFormatter.SanitizeTextCell("  =1+1"), "Leading whitespace + '=' neutralized.");
        TestAssert.Equal("'\t=2+2", PurchaseReportCsvFormatter.SanitizeTextCell("\t=2+2"), "Leading tab neutralized.");
        TestAssert.Equal("Lanka Pharma, \"Colombo\" (සෙරන්ඩිබ්)", PurchaseReportCsvFormatter.SanitizeTextCell("Lanka Pharma, \"Colombo\" (සෙරන්ඩිබ්)"),
            "Normal Unicode text left intact.");

        // End-to-end temp file export verifying UTF-8 BOM, RFC-4180 quoting, Unicode & formula neutralization
        string tempPath = Path.Combine(Path.GetTempPath(), $"medicare_pur_report_{Guid.NewGuid():N}.csv");
        try
        {
            SessionService session = CreateSession(SystemRoleNames.InventoryManager);
            AuthorizationService auth = new(session, session, new ValidRevalidator());
            FakePurchaseReportService reportSvc = new()
            {
                SupplierItems =
                [
                    new(1, "=EVIL", "Lanka, \"Meds\" (සෙරන්ඩිබ්)\nColombo", 2, 4, 25, 3100m, 100m, 3000m, new DateTime(2026, 12, 18), true)
                ]
            };

            PurchaseReportsViewModel vm = new(reportSvc, auth, new CsvExportService(), new FakeExportDialogService(tempPath));
            vm.SelectedReportType = vm.ReportTypes[2]; // Supplier Report
            await vm.InitializeAsync();
            await vm.GenerateReportAsync();

            bool exported = await vm.ExportCurrentReportToCsvAsync();
            TestAssert.True(exported && File.Exists(tempPath), "CSV file created.");

            byte[] rawBytes = await File.ReadAllBytesAsync(tempPath);
            TestAssert.True(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF,
                "CSV must include UTF-8 BOM.");

            string content = await File.ReadAllTextAsync(tempPath, Encoding.UTF8);
            TestAssert.True(content.Contains("'=EVIL", StringComparison.Ordinal), "Formula injection cell neutralized in exported CSV.");
            TestAssert.True(content.Contains("සෙරන්ඩිබ්", StringComparison.Ordinal), "Unicode preserved.");
            TestAssert.True(content.Contains("\"\"Meds\"\"", StringComparison.Ordinal), "Quotes RFC-4180 escaped.");
            TestAssert.True(content.Contains("3000.00", StringComparison.Ordinal), "Exact LKR amount exported.");
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private static async Task TestCsvCancelAndFileErrorsAsync()
    {
        SessionService session = CreateSession(SystemRoleNames.InventoryManager);
        AuthorizationService auth = new(session, session, new ValidRevalidator());
        FakePurchaseReportService reportSvc = new();

        // 1. Cancelled SaveFileDialog (returns null) -> no error, friendly status
        PurchaseReportsViewModel cancelVm = new(reportSvc, auth, new CsvExportService(), new FakeExportDialogService(null));
        await cancelVm.InitializeAsync();
        bool cancelledExport = await cancelVm.ExportCurrentReportToCsvAsync();
        TestAssert.True(!cancelledExport && !cancelVm.HasError && cancelVm.StatusMessage.Contains("cancelled", StringComparison.OrdinalIgnoreCase),
            "Cancelled export must not show an error.");

        // 2. IOException during write -> caught cleanly with readable error message
        PurchaseReportsViewModel errorVm = new(
            reportSvc,
            auth,
            new ThrowingCsvExportService(),
            new FakeExportDialogService("C:\\fake\\locked.csv"));
        await errorVm.InitializeAsync();
        bool failedExport = await errorVm.ExportCurrentReportToCsvAsync();
        TestAssert.True(!failedExport && errorVm.HasError && errorVm.ErrorMessage.Contains("Unable to export CSV", StringComparison.OrdinalIgnoreCase),
            "IOException must surface clean user-facing error.");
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
                Username = $"rep_{roleName.ToLowerInvariant()}",
                FullName = $"Report {roleName}",
                IsActive = true
            };
            ((ISessionInitializer)session).InitializeSession(user, DateTime.UtcNow);
        }

        return (session, new AuthorizationService(session, session, new ValidRevalidator(user)));
    }

    private static SessionService CreateSession(string? roleName) => CreateAuth(roleName).Session;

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

        public ValidRevalidator(User? user = null) => _user = user;

        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountRevalidationResult(AccountRevalidationOutcome.Valid, _user));
    }

    private sealed class FakeExportDialogService : IReportExportDialogService
    {
        private readonly string? _path;
        public FakeExportDialogService(string? path) => _path = path;
        public string? ShowSaveCsvDialog(string defaultFileName) => _path;
    }

    private sealed class ThrowingCsvExportService : ICsvExportService
    {
        public Task ExportAsync(string filePath, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows, CancellationToken cancellationToken = default) =>
            throw new IOException("The file is in use by another process.");
    }

    private sealed class StubReportRepository : IPurchaseReportRepository
    {
        public PurchaseReportFilter? LastFilter { get; private set; }
        public Task<PurchaseExpenditureSummary> GetExpenditureSummaryAsync(PurchaseReportFilter f, CancellationToken ct = default)
        {
            LastFilter = f;
            return Task.FromResult(new PurchaseExpenditureSummary(1, 2, 10, 1000m, 0m, 1000m));
        }
        public Task<IReadOnlyList<PurchasePeriodReportItem>> GetPeriodBreakdownAsync(PurchaseReportFilter f, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchasePeriodReportItem>>([]);
        public Task<IReadOnlyList<SupplierPurchaseReportItem>> GetSupplierSummaryReportAsync(PurchaseReportFilter f, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SupplierPurchaseReportItem>>([]);
        public Task<IReadOnlyList<MedicinePurchaseReportItem>> GetMedicineSummaryReportAsync(PurchaseReportFilter f, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MedicinePurchaseReportItem>>([]);
        public Task<PurchaseDashboardSummary> GetDashboardSummaryAsync(DateOnly today, CancellationToken ct = default) => Task.FromResult(new PurchaseDashboardSummary(0, 0m, 0, 0m, 0));
        public Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetReportFilterSuppliersAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseSupplierFilterItem>>([]);
        public Task<IReadOnlyList<PurchaseMedicineFilterItem>> GetReportFilterMedicinesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseMedicineFilterItem>>([]);
    }

    private sealed class FakePurchaseReportService : IPurchaseReportService
    {
        public Exception? ThrowOnNextCall { get; set; }

        public PurchaseExpenditureSummary Summary { get; set; } = new(3, 5, 45, 5300m, 300m, 5000m);

        public IReadOnlyList<PurchasePeriodReportItem> PeriodItems { get; set; } =
        [
            new("2026-12", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 18), 2, 30, 3600m, 200m, 3400m),
            new("2026-11", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 1, 15, 1700m, 100m, 1600m)
        ];

        public IReadOnlyList<SupplierPurchaseReportItem> SupplierItems { get; set; } =
        [
            new(1, "SUP-01", "Lanka Pharma", 1, 2, 20, 3200m, 200m, 3000m, new DateTime(2026, 12, 18), true),
            new(2, "SUP-02", "Legacy Meds", 2, 3, 25, 2100m, 100m, 2000m, new DateTime(2026, 11, 20), false)
        ];

        public IReadOnlyList<MedicinePurchaseReportItem> MedicineItems { get; set; } =
        [
            new(1, "MED-01", "Paracetamol", "Panadol", "500mg", "Tablet", 2, 2, 30, 4200m, 140.00m, true)
        ];

        public Task<PurchaseExpenditureSummary> GetExpenditureSummaryAsync(PurchaseReportFilter f, CancellationToken ct = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(Summary);
        }

        public Task<IReadOnlyList<PurchasePeriodReportItem>> GetPeriodBreakdownAsync(PurchaseReportFilter f, CancellationToken ct = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(PeriodItems);
        }

        public Task<IReadOnlyList<SupplierPurchaseReportItem>> GetSupplierPurchaseReportAsync(PurchaseReportFilter f, CancellationToken ct = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(SupplierItems);
        }

        public Task<IReadOnlyList<MedicinePurchaseReportItem>> GetMedicinePurchaseReportAsync(PurchaseReportFilter f, CancellationToken ct = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(MedicineItems);
        }

        public Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetReportFilterSuppliersAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PurchaseSupplierFilterItem>>([
                new(1, "SUP-01", "Lanka Pharma", true),
                new(2, "SUP-02", "Legacy Meds", false)
            ]);

        public Task<IReadOnlyList<PurchaseMedicineFilterItem>> GetReportFilterMedicinesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PurchaseMedicineFilterItem>>([
                new(1, "MED-01", "Panadol", "Paracetamol", true)
            ]);

        private void ThrowIfConfigured()
        {
            if (ThrowOnNextCall is not null)
            {
                Exception ex = ThrowOnNextCall;
                ThrowOnNextCall = null;
                throw ex;
            }
        }
    }
}
