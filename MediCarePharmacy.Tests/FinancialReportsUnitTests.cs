using System.IO;
using System.Text;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.ViewModels.Dashboard;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Member 04 Prompt 06 unit tests covering financial report authorization, date validation,
/// all 12 report types, zero-revenue safe math, UTF-8 CSV export with default export directory,
/// and spreadsheet formula injection neutralization.
/// </summary>
internal static class FinancialReportsUnitTests
{
    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("FREP-01: SalesReportService enforces Permission.ViewFinancialReports & date range validation", async () =>
        {
            CountingReportRepository repo = new();

            // Pharmacist & Cashier denied BEFORE querying repository
            foreach (string role in new[] { SystemRoleNames.Pharmacist, SystemRoleNames.Cashier })
            {
                (AuthorizationService auth, SessionService session) = CreateAuth(10, role, "user_" + role.ToLowerInvariant());
                SalesReportService svc = new(repo, auth, session);

                await CatchAsync<AuthorizationDeniedException>(() => svc.GetFinancialSummaryAsync(new SalesReportFilter()), $"{role} denied summary.");
                await CatchAsync<AuthorizationDeniedException>(() => svc.GetPeriodBreakdownAsync(new SalesReportFilter()), $"{role} denied period.");
                await CatchAsync<AuthorizationDeniedException>(() => svc.GetMedicineSalesReportAsync(new SalesReportFilter()), $"{role} denied medicine.");
                await CatchAsync<AuthorizationDeniedException>(() => svc.GetBestSellingMedicinesAsync(new SalesReportFilter()), $"{role} denied best-selling.");
                await CatchAsync<AuthorizationDeniedException>(() => svc.GetCashierSalesReportAsync(new SalesReportFilter()), $"{role} denied cashier.");
                await CatchAsync<AuthorizationDeniedException>(() => svc.GetPaymentMethodSummaryAsync(new SalesReportFilter()), $"{role} denied payments.");
                await CatchAsync<AuthorizationDeniedException>(() => svc.GetVoidedTransactionsReportAsync(new SalesReportFilter()), $"{role} denied voided.");
            }

            TestAssert.Equal(0, repo.QueryCount, "Unauthorized roles must never invoke repository SQL queries.");

            // Unauthenticated denied
            SessionService emptySession = new();
            AuthorizationService emptyAuth = new(emptySession, emptySession, new AlwaysValidRevalidator(null));
            SalesReportService unauthSvc = new(repo, emptyAuth, emptySession);
            await CatchAsync<AuthorizationDeniedException>(() => unauthSvc.GetFinancialSummaryAsync(new SalesReportFilter()), "Unauthenticated denied.");
            TestAssert.Equal(0, repo.QueryCount, "Unauthenticated user never reaches repository.");

            // Administrator allowed & invalid date range rejected before DB query
            (AuthorizationService adminAuth, SessionService adminSession) = CreateAuth(1, SystemRoleNames.Administrator, "admin_rep");
            SalesReportService adminSvc = new(repo, adminAuth, adminSession);
            await CatchAsync<ArgumentException>(
                () => adminSvc.GetFinancialSummaryAsync(new SalesReportFilter(StartDate: new DateOnly(2026, 12, 20), EndDate: new DateOnly(2026, 12, 10))),
                "StartDate > EndDate must throw ArgumentException.");
            TestAssert.Equal(0, repo.QueryCount, "Invalid date range fails before querying repository.");

            SalesFinancialSummary summary = await adminSvc.GetFinancialSummaryAsync(new SalesReportFilter());
            TestAssert.Equal(1, repo.QueryCount, "Authorized Admin query reaches repository.");
            TestAssert.Equal(1000.00m, summary.NetRevenueLkr, "Returns repository summary.");
        }, record);

        await RunCaseAsync("FREP-02: FinancialReportsViewModel supports all 12 report types, shortcuts, empty state & session isolation", async () =>
        {
            (AuthorizationService adminAuth, SessionService adminSession) = CreateAuth(1, SystemRoleNames.Administrator, "admin_vm");
            CountingReportRepository repo = new();
            SalesReportService svc = new(repo, adminAuth, adminSession);
            FakeSettingsService settings = new(Path.Combine(Path.GetTempPath(), "MediCare_FREP_02"));
            FinancialReportsViewModel vm = new(svc, adminAuth, adminSession, new CsvExportService(), new FakeExportDialog(null), settings);

            TestAssert.Equal(12, vm.ReportTypes.Count, "Exposes all 12 required financial report types.");

            await vm.InitializeAsync();
            TestAssert.Equal("LKR 1,000.00", vm.CompletedRevenueDisplay, "Displays completed revenue.");
            TestAssert.Equal("LKR 600.00", vm.HistoricalCogsDisplay, "Displays historical COGS.");
            TestAssert.Equal("LKR 400.00", vm.GrossProfitDisplay, "Displays Gross Profit (Revenue - COGS).");
            TestAssert.Equal("40.00%", vm.GrossMarginPercentDisplay, "Displays Gross Margin %.");
            TestAssert.Equal(1, vm.VoidedSalesCount, "Displays voided count separately.");
            TestAssert.True(vm.HasSalesTrendChartData && vm.HasPaymentChartData, "Populates native WPF bar charts.");

            // Shortcuts set date bounds and switch granularity cleanly
            await vm.ApplyDailyShortcutAsync();
            TestAssert.Equal(DateTime.Today, vm.StartDate!.Value.Date, "Daily shortcut sets StartDate = Today.");
            TestAssert.Equal(DateTime.Today, vm.EndDate!.Value.Date, "Daily shortcut sets EndDate = Today.");

            await vm.ApplyWeeklyShortcutAsync();
            TestAssert.Equal(DateTime.Today.AddDays(-6), vm.StartDate!.Value.Date, "Weekly shortcut sets 7-day range.");

            await vm.ApplyMonthlyShortcutAsync();
            TestAssert.Equal(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), vm.StartDate!.Value.Date, "Monthly shortcut starts on day 1.");

            // Empty dataset renders EmptyState and zero-safe margin
            repo.ReturnEmpty = true;
            await vm.GenerateReportAsync();
            TestAssert.True(vm.IsCurrentReportEmpty, "Empty report toggles IsCurrentReportEmpty.");
            TestAssert.Equal("0.00%", vm.GrossMarginPercentDisplay, "Zero revenue yields safe 0.00% margin.");

            // Logout clears sensitive financial data immediately
            repo.ReturnEmpty = false;
            await vm.GenerateReportAsync();
            adminSession.ClearSession(SessionEndReason.UserLogout);
            TestAssert.True(vm.IsAccessDenied && !vm.CanViewFinancialReports, "Logout revokes financial report access.");
            TestAssert.Equal(0m, vm.CompletedRevenueLkr, "Logout clears displayed revenue.");
            TestAssert.Equal(0, vm.PeriodRows.Count, "Logout clears report rows.");
            vm.Detach();
        }, record);

        await RunCaseAsync("FREP-03: SalesReportCsvFormatter neutralizes formula injection & preserves all report headings", () =>
        {
            TestAssert.Equal("'=SUM(A1:A5)", SalesReportCsvFormatter.SanitizeSpreadsheetText("=SUM(A1:A5)"), "Leading '=' neutralized.");
            TestAssert.Equal("'+cmd|' /C calc'!A0", SalesReportCsvFormatter.SanitizeSpreadsheetText("+cmd|' /C calc'!A0"), "Leading '+' neutralized.");
            TestAssert.Equal("'-2+3", SalesReportCsvFormatter.SanitizeSpreadsheetText("-2+3"), "Leading '-' neutralized.");
            TestAssert.Equal("'@SUM(1+1)", SalesReportCsvFormatter.SanitizeSpreadsheetText("@SUM(1+1)"), "Leading '@' neutralized.");
            TestAssert.Equal("'  =1+1", SalesReportCsvFormatter.SanitizeSpreadsheetText("  =1+1"), "Leading whitespace before '=' neutralized.");
            TestAssert.Equal("Normal Medicine Name", SalesReportCsvFormatter.SanitizeSpreadsheetText("Normal Medicine Name"), "Safe text unchanged.");

            VoidedSaleReportItem maliciousVoid = new(
                9, "INV-2026-BAD", DateTime.Now, DateTime.Now, "=HYPERLINK(\"http://bad\")", "+admin", 1,
                100m, 0m, 100m, 1, 100m, "  -malicious reason");
            (IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string?>> rows) =
                SalesReportCsvFormatter.BuildVoidedTransactionsCsv("Voided Transaction Summary", "2026-12-01 to 2026-12-18", [maliciousVoid]);

            TestAssert.True(headers.Contains("Voided Total (Excluded from Revenue) (LKR)"), "Headers include clear voided column label.");
            TestAssert.Equal("'=HYPERLINK(\"http://bad\")", rows[0][5]!, "Customer formula payload neutralized.");
            TestAssert.Equal("'+admin", rows[0][6]!, "Cashier formula payload neutralized.");
            TestAssert.Equal("'  -malicious reason", rows[0][13]!, "Notes formula payload neutralized.");
            return Task.CompletedTask;
        }, record);

        await RunCaseAsync("FREP-04: CSV export uses ISettingsService DefaultExportDirectory, UTF-8 BOM, handles cancel & IO errors", async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "MediCare_FREP04_" + Guid.NewGuid().ToString("N")[..8]);
            string exportFile = Path.Combine(tempDir, "sales_report_test.csv");

            try
            {
                (AuthorizationService adminAuth, SessionService adminSession) = CreateAuth(1, SystemRoleNames.Administrator, "admin_csv");
                CountingReportRepository repo = new();
                SalesReportService svc = new(repo, adminAuth, adminSession);
                FakeSettingsService settings = new(tempDir);
                FakeExportDialog exportDialog = new(exportFile);
                FinancialReportsViewModel vm = new(svc, adminAuth, adminSession, new CsvExportService(), exportDialog, settings);

                await vm.InitializeAsync();
                bool ok = await vm.ExportCurrentReportToCsvAsync();
                TestAssert.True(ok, "CSV export succeeds.");
                TestAssert.True(exportDialog.LastDefaultFileName is not null && exportDialog.LastDefaultFileName.StartsWith(tempDir, StringComparison.OrdinalIgnoreCase),
                    "Export dialog receives path rooted in ISettingsService.DefaultExportDirectory.");

                byte[] rawBytes = await File.ReadAllBytesAsync(exportFile);
                TestAssert.True(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF,
                    "Exported CSV uses UTF-8 with BOM.");

                string content = await File.ReadAllTextAsync(exportFile, Encoding.UTF8);
                TestAssert.True(content.Contains("Completed Net Revenue (LKR)") && content.Contains("1000.00") && content.Contains("400.00"),
                    "Exported CSV contains expected headers and financial figures.");

                // Cancelled dialog handled cleanly
                exportDialog.ReturnPath = null;
                bool cancelled = await vm.ExportCurrentReportToCsvAsync();
                TestAssert.True(!cancelled && vm.StatusMessage.Contains("cancelled", StringComparison.OrdinalIgnoreCase),
                    "Cancelled SaveFileDialog reports safe status without error.");

                // IO error handled gracefully
                FinancialReportsViewModel failingVm = new(svc, adminAuth, adminSession, new ThrowingCsvExportService(), new FakeExportDialog(exportFile), settings);
                await failingVm.InitializeAsync();
                bool failed = await failingVm.ExportCurrentReportToCsvAsync();
                TestAssert.True(!failed && failingVm.HasError, "IOException surfaces safe ErrorMessage.");

                vm.Detach();
                failingVm.Detach();
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }, record);

        await RunCaseAsync("FREP-05: Zero-revenue safe financial DTO calculations (margin, COGS %, average sale)", () =>
        {
            SalesFinancialSummary emptySummary = new(0, 0, 0m, 0m, 0m, 0m, 0m, 0m);
            TestAssert.Equal(0m, emptySummary.AverageSaleValueLkr, "Zero sales -> 0.00 avg.");
            TestAssert.Equal(0m, emptySummary.GrossMarginPercent, "Zero revenue -> 0.00% margin.");

            SalesPeriodReportItem zeroRevPeriod = new("2026-12-18", new DateOnly(2026, 12, 18), new DateOnly(2026, 12, 18), 1, 2, 100m, 100m, 0m, 50m, -50m, 0m, 100m);
            TestAssert.Equal(0m, zeroRevPeriod.GrossMarginPercent, "100% discounted zero-revenue period handles margin without DivideByZero.");
            TestAssert.Equal(0m, zeroRevPeriod.CogsPercentOfRevenue, "Zero-revenue period handles COGS % without DivideByZero.");

            SalesPeriodReportItem normalPeriod = new("2026-12-18", new DateOnly(2026, 12, 18), new DateOnly(2026, 12, 18), 4, 20, 1100m, 100m, 1000m, 650m, 350m, 40m, 60m);
            TestAssert.Equal(250.00m, normalPeriod.AverageSaleValueLkr, "1000 / 4 = 250.00.");
            TestAssert.Equal(35.00m, normalPeriod.GrossMarginPercent, "350 / 1000 = 35.00%.");
            TestAssert.Equal(65.00m, normalPeriod.CogsPercentOfRevenue, "650 / 1000 = 65.00%.");
            return Task.CompletedTask;
        }, record);

        await RunCaseAsync("FREP-06: SalesReportService.GetOwnShiftSummaryAsync scopes strictly to authenticated Cashier", async () =>
        {
            CountingReportRepository repo = new();
            (AuthorizationService cashierAuth, SessionService cashierSession) = CreateAuth(77, SystemRoleNames.Cashier, "shift_cashier");
            SalesReportService svc = new(repo, cashierAuth, cashierSession);

            CashierShiftSummaryDto shift = await svc.GetOwnShiftSummaryAsync(new DateOnly(2026, 12, 18));
            TestAssert.Equal(77u, shift.CashierUserId, "Cashier shift summary uses authenticated cashier ID.");
            TestAssert.Equal(77u, repo.LastCashierShiftUserId, "Repository called with authenticated cashier ID.");
        }, record);

        await RunCaseAsync("SDASH-01: SalesDashboardService & SalesDashboardWidgetViewModel enforce Admin vs Cashier role scoping", async () =>
        {
            CountingReportRepository repo = new();

            // Admin loads store-wide revenue, GP & trend
            (AuthorizationService adminAuth, SessionService adminSession) = CreateAuth(1, SystemRoleNames.Administrator, "dash_admin");
            SalesDashboardService adminDashSvc = new(repo, adminAuth, adminSession);
            SalesDashboardWidgetViewModel adminWidget = new(adminAuth, adminDashSvc);
            DashboardViewModel adminDash = new(adminAuth, salesDashboard: adminWidget);
            await adminWidget.LoadAsync();

            TestAssert.True(adminWidget.CanViewStoreWideSales && !adminWidget.CanViewOwnShiftSummary, "Admin sees store-wide widget.");
            TestAssert.Equal("LKR 1,000.00", adminDash.TodaysSalesDisplay, "DashboardViewModel reflects live Admin today's sales.");
            TestAssert.Equal("LKR 400.00", adminWidget.TodayGrossProfitDisplay, "Admin widget shows today's Gross Profit.");
            TestAssert.True(adminWidget.HasDailyTrend, "Admin widget builds 7-day trend bars.");

            // Cashier denied store-wide summary, loads strictly own-shift counter summary
            (AuthorizationService cashierAuth, SessionService cashierSession) = CreateAuth(44, SystemRoleNames.Cashier, "dash_cashier");
            SalesDashboardService cashierDashSvc = new(repo, cashierAuth, cashierSession);
            await CatchAsync<AuthorizationDeniedException>(() => cashierDashSvc.GetAdminDashboardSummaryAsync(), "Cashier denied Admin dashboard summary.");

            SalesDashboardWidgetViewModel cashierWidget = new(cashierAuth, cashierDashSvc);
            DashboardViewModel cashierDash = new(cashierAuth, salesDashboard: cashierWidget);
            await cashierWidget.LoadAsync();

            TestAssert.True(!cashierWidget.CanViewStoreWideSales && cashierWidget.CanViewOwnShiftSummary, "Cashier sees own-shift widget only.");
            TestAssert.Equal("Restricted", cashierDash.TodaysSalesDisplay, "Store-wide Today's Sales remains 'Restricted' for Cashier.");
            TestAssert.Equal("LKR 250.00", cashierWidget.OwnShiftCollectedDisplay, "Cashier sees own shift collected LKR.");
            TestAssert.True(!cashierWidget.HasDailyTrend, "Store-wide trend chart hidden/empty for Cashier.");
        }, record);
    }

    private static (AuthorizationService Auth, SessionService Session) CreateAuth(uint userId, string roleName, string username)
    {
        SessionService session = new();
        User user = new()
        {
            UserId = userId,
            RoleId = roleName == SystemRoleNames.Administrator ? 1u : (roleName == SystemRoleNames.Pharmacist ? 2u : 3u),
            RoleName = roleName,
            IsRoleActive = true,
            Username = username,
            FullName = $"Test {roleName}",
            IsActive = true
        };
        ((ISessionInitializer)session).InitializeSession(user, DateTime.UtcNow);
        return (new AuthorizationService(session, session, new AlwaysValidRevalidator(user)), session);
    }

    private static async Task<TException> CatchAsync<TException>(Func<Task> action, string msg) where TException : Exception
    {
        try { await action(); }
        catch (TException ex) { return ex; }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}: {msg}");
    }

    private static async Task RunCaseAsync(string name, Func<Task> test, Action<string, bool, string> record)
    {
        try { await test(); record(name, true, "Passed"); }
        catch (Exception ex) { record(name, false, ex.Message); }
    }

    private sealed class AlwaysValidRevalidator : IAccountStatusRevalidator
    {
        private readonly User? _user;
        public AlwaysValidRevalidator(User? user) => _user = user;
        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken ct = default) =>
            Task.FromResult(new AccountRevalidationResult(AccountRevalidationOutcome.Valid, _user));
    }

    private sealed class FakeSettingsService : ISettingsService
    {
        public FakeSettingsService(string exportDir) =>
            CurrentSettings = new ApplicationSettings { DefaultExportDirectory = exportDir, DateFormat = SupportedDateFormats.IsoDate };
        public ApplicationSettings CurrentSettings { get; }
        public string SettingsFilePath => "in-memory";
        public bool LastLoadRecoveredFromCorruption => false;
        public string LastLoadMessage => string.Empty;
        public event EventHandler<ApplicationSettings>? SettingsChanged { add { } remove { } }
        public ApplicationSettings GetCurrentSettings() => CurrentSettings;
        public UserDisplayPreferences GetUserPreferences() => new() { DateFormat = CurrentSettings.DateFormat, DefaultExportDirectory = CurrentSettings.DefaultExportDirectory };
        public WorkstationAdminSettings GetWorkstationAdminSettings() => new() { PharmacyName = CurrentSettings.PharmacyName };
        public Task<SettingsLoadResult> LoadAsync(CancellationToken ct = default) => Task.FromResult(new SettingsLoadResult(CurrentSettings, true, false, string.Empty));
        public IReadOnlyDictionary<string, string> ValidateSettings(ApplicationSettings settings) => new Dictionary<string, string>();
        public Task<SettingsSaveResult> SaveSettingsAsync(ApplicationSettings settings, CancellationToken ct = default) => Task.FromResult(SettingsSaveResult.Succeeded(CurrentSettings, "OK"));
        public Task<SettingsSaveResult> ResetToDefaultsAsync(CancellationToken ct = default) => Task.FromResult(SettingsSaveResult.Succeeded(CurrentSettings, "OK"));
    }

    private sealed class FakeExportDialog : IReportExportDialogService
    {
        public FakeExportDialog(string? returnPath) => ReturnPath = returnPath;
        public string? ReturnPath { get; set; }
        public string? LastDefaultFileName { get; private set; }
        public string? ShowSaveCsvDialog(string defaultFileName)
        {
            LastDefaultFileName = defaultFileName;
            return ReturnPath;
        }
    }

    private sealed class ThrowingCsvExportService : ICsvExportService
    {
        public Task ExportAsync(string filePath, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows, CancellationToken ct = default) =>
            throw new IOException("Simulated disk full error.");
    }

    private sealed class CountingReportRepository : ISalesReportRepository
    {
        public int QueryCount { get; private set; }
        public bool ReturnEmpty { get; set; }
        public uint LastCashierShiftUserId { get; private set; }

        public Task<SalesFinancialSummary> GetFinancialSummaryAsync(SalesReportFilter filter, CancellationToken ct = default)
        {
            QueryCount++;
            return Task.FromResult(ReturnEmpty
                ? new SalesFinancialSummary(0, 0, 0m, 0m, 0m, 0m, 0m, 0m)
                : new SalesFinancialSummary(5, 25, 1100.00m, 40.00m, 60.00m, 1000.00m, 600.00m, 400.00m));
        }

        public Task<IReadOnlyList<SalesPeriodReportItem>> GetPeriodBreakdownAsync(SalesReportFilter filter, CancellationToken ct = default)
        {
            QueryCount++;
            if (ReturnEmpty) return Task.FromResult<IReadOnlyList<SalesPeriodReportItem>>(Array.Empty<SalesPeriodReportItem>());
            DateOnly today = DateOnly.FromDateTime(DateTime.Today);
            return Task.FromResult<IReadOnlyList<SalesPeriodReportItem>>([
                new(today.ToString("yyyy-MM-dd"), today, today, 5, 25, 1100.00m, 100.00m, 1000.00m, 600.00m, 400.00m, 40.00m, 60.00m)
            ]);
        }

        public Task<IReadOnlyList<MedicineSalesReportItem>> GetMedicineSalesReportAsync(SalesReportFilter filter, int? topLimit = null, CancellationToken ct = default)
        {
            QueryCount++;
            if (ReturnEmpty) return Task.FromResult<IReadOnlyList<MedicineSalesReportItem>>(Array.Empty<MedicineSalesReportItem>());
            return Task.FromResult<IReadOnlyList<MedicineSalesReportItem>>([
                new(1, "MED-0001", "Paracetamol", "Panadol", "500 mg", "Tablet", true, 5, 25, 1100m, 40m, 1060m, 600m, 460m)
            ]);
        }

        public Task<IReadOnlyList<CashierSalesReportItem>> GetCashierSalesReportAsync(SalesReportFilter filter, CancellationToken ct = default)
        {
            QueryCount++;
            if (ReturnEmpty) return Task.FromResult<IReadOnlyList<CashierSalesReportItem>>(Array.Empty<CashierSalesReportItem>());
            return Task.FromResult<IReadOnlyList<CashierSalesReportItem>>([
                new(1, "admin_vm", "Admin User", true, 5, 25, 1000m, 100m, DateTime.Now)
            ]);
        }

        public Task<IReadOnlyList<PaymentMethodSummaryItem>> GetPaymentMethodSummaryAsync(SalesReportFilter filter, CancellationToken ct = default)
        {
            QueryCount++;
            if (ReturnEmpty) return Task.FromResult<IReadOnlyList<PaymentMethodSummaryItem>>(Array.Empty<PaymentMethodSummaryItem>());
            return Task.FromResult<IReadOnlyList<PaymentMethodSummaryItem>>([
                new(PaymentMethod.Cash, 3, 600m, 700m, 100m, 1, 80m),
                new(PaymentMethod.Card, 2, 400m, 400m, 0m, 0, 0m)
            ]);
        }

        public Task<VoidedTransactionsReportDto> GetVoidedTransactionsReportAsync(SalesReportFilter filter, CancellationToken ct = default)
        {
            QueryCount++;
            if (ReturnEmpty)
            {
                return Task.FromResult(new VoidedTransactionsReportDto(
                    new VoidedTransactionsSummaryDto(0, 0, 0m, 0m, 0m, 0, 0m),
                    Array.Empty<VoidedSaleReportItem>()));
            }

            return Task.FromResult(new VoidedTransactionsReportDto(
                new VoidedTransactionsSummaryDto(1, 2, 80m, 0m, 80m, 1, 80m),
                [new VoidedSaleReportItem(99, "INV-VOID-01", DateTime.Now, DateTime.Now, "Walk-In Customer", "Admin User", 2, 80m, 0m, 80m, 1, 80m, "[VOIDED] Test")]));
        }

        public Task<SalesDashboardSummary> GetAdminDashboardSummaryAsync(DateOnly today, CancellationToken ct = default)
        {
            QueryCount++;
            return Task.FromResult(new SalesDashboardSummary(
                TodayCompletedSaleCount: 5,
                TodayNetRevenueLkr: 1000.00m,
                TodayGrossProfitLkr: 400.00m,
                MonthCompletedSaleCount: 12,
                MonthNetRevenueLkr: 3200.00m,
                MonthGrossProfitLkr: 1280.00m,
                RecentCompletedSales:
                [
                    new(1, "INV-DASH-01", 1, "dash_admin", "Test Administrator", null, null, DateTime.Now, 2, 5, 1000m, 0m, 1000m, SaleStatus.Completed, "Cash")
                ],
                RecentDailyTrend:
                [
                    new(today.ToString("yyyy-MM-dd"), today, today, 5, 25, 1100m, 100m, 1000m, 600m, 400m, 40m, 60m)
                ]));
        }

        public Task<CashierShiftSummaryDto> GetCashierShiftSummaryAsync(uint cashierUserId, string cashierDisplayName, DateOnly shiftDate, CancellationToken ct = default)
        {
            LastCashierShiftUserId = cashierUserId;
            return Task.FromResult(new CashierShiftSummaryDto(cashierUserId, cashierDisplayName, shiftDate, 2, 10, 250m, Array.Empty<PaymentMethodSummaryItem>(), Array.Empty<SaleListItem>()));
        }
    }
}
