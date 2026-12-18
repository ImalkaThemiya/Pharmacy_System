using System.Windows.Documents;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Member 04 Prompt 05 unit tests covering Sales History filters, date-range validation,
/// role-scoped visibility, Sale Details cost/profit redaction, VOIDED invoice watermarking,
/// and Administrator-only Void dialog validation and policy enforcement.
/// </summary>
internal static class SalesHistoryAndVoidUnitTests
{
    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("SHIST-01: SalesHistoryViewModel search, combined filters, date validation & ClearFilters", async () =>
        {
            (AuthorizationService auth, SessionService session) = CreateAuth(1, SystemRoleNames.Administrator, "admin_hist");
            FakeSaleService fakeSaleSvc = new();
            FakePosDialogs dialogs = new();
            SalesHistoryViewModel vm = new(fakeSaleSvc, auth, session, new FakeDialog(), dialogs);

            await vm.InitializeAsync();
            TestAssert.Equal(2, vm.Sales.Count, "All 2 seeded rows loaded for Admin.");
            TestAssert.Equal(2, vm.TotalSalesCount, "Summary Total == 2.");
            TestAssert.Equal(1, vm.CompletedSalesCount, "Summary Completed == 1.");
            TestAssert.Equal(1, vm.VoidedSalesCount, "Summary Voided == 1.");
            TestAssert.Equal("LKR 150.00", vm.CompletedRevenueDisplay, "Completed revenue excludes voided sale.");

            // Date range validation: setting FromDate alone triggers one valid reload; setting ToDate < FromDate blocks further queries
            vm.FromDate = new DateTime(2026, 12, 20);
            int callsBeforeInvalidToDate = fakeSaleSvc.SearchCallCount;
            vm.ToDate = new DateTime(2026, 12, 10);
            TestAssert.True(vm.HasDateRangeError, "Invalid date range must set DateRangeError.");
            await vm.LoadSalesAsync();
            TestAssert.Equal(callsBeforeInvalidToDate, fakeSaleSvc.SearchCallCount, "Invalid date range must not execute query.");

            // Fix date range and test ClearFilters
            await vm.ClearFiltersAsync();
            TestAssert.True(!vm.HasDateRangeError && !vm.HasActiveFilters, "ClearFilters resets all filters and errors.");
            TestAssert.Equal(2, vm.Sales.Count, "ClearFilters reloads full list.");
        }, record);

        await RunCaseAsync("SHIST-02: Role scoping hides Cashier filter, Admin margins & Void actions for Cashiers", async () =>
        {
            (AuthorizationService cashierAuth, SessionService cashierSession) = CreateAuth(20, SystemRoleNames.Cashier, "cashier_hist");
            FakeSaleService fakeSaleSvc = new();
            SalesHistoryViewModel cashierVm = new(fakeSaleSvc, cashierAuth, cashierSession, new FakeDialog(), new FakePosDialogs());

            await cashierVm.InitializeAsync();
            TestAssert.True(cashierVm.CanProcessSales, "Cashier can view own sales history.");
            TestAssert.True(!cashierVm.CanViewAllSalesHistory, "Cashier must not see store-wide scope or Cashier filter.");
            TestAssert.True(!cashierVm.CanViewFinancialMargins, "Cashier must not see COGS/Gross Profit.");
            TestAssert.True(!cashierVm.CanVoidSales, "Cashier must not be able to void sales.");
            TestAssert.Equal(1, cashierVm.CashierFilters.Count, "Cashier filter list remains default-only (not queried).");
            TestAssert.True(cashierVm.Sales.All(r => !r.CanVoidThisSale), "No row exposes Void button to Cashier.");

            // Administrator sees Completed rows as voidable, Voided rows as non-voidable
            (AuthorizationService adminAuth, SessionService adminSession) = CreateAuth(1, SystemRoleNames.Administrator, "admin_hist2");
            SalesHistoryViewModel adminVm = new(fakeSaleSvc, adminAuth, adminSession, new FakeDialog(), new FakePosDialogs());
            await adminVm.InitializeAsync();
            TestAssert.True(adminVm.CanViewAllSalesHistory && adminVm.CanVoidSales, "Admin sees store-wide history & Void action.");
            TestAssert.True(adminVm.Sales.Single(r => r.Status == SaleStatus.Completed).CanVoidThisSale, "Completed sale is voidable by Admin.");
            TestAssert.True(!adminVm.Sales.Single(r => r.Status == SaleStatus.Voided).CanVoidThisSale, "Already voided sale is not voidable.");
        }, record);

        await RunCaseAsync("SHIST-03: SaleDetailsViewModel hides acquisition cost & profit for Cashiers and shows them for Admins", () =>
        {
            SaleDetailsDto completedSale = CreateSampleSaleDetails(SaleStatus.Completed);
            SaleDetailsViewModel cashierDetails = new(completedSale, canViewFinancialMargins: false);
            TestAssert.True(!cashierDetails.CanViewFinancialMargins, "Cashier margin visibility is false.");
            TestAssert.Equal(string.Empty, cashierDetails.HistoricalCogsDisplay, "COGS hidden for Cashier.");
            TestAssert.Equal(string.Empty, cashierDetails.GrossProfitDisplay, "Gross profit hidden for Cashier.");
            TestAssert.Equal(string.Empty, cashierDetails.Items[0].UnitPurchasePriceDisplay, "Unit cost hidden on line items for Cashier.");

            // Admin sees exact historical COGS (3*4.50 = 13.50) and Gross Profit (21.00 - 13.50 = 7.50 -> 35.71%)
            SaleDetailsViewModel adminDetails = new(completedSale, canViewFinancialMargins: true);
            TestAssert.True(adminDetails.CanViewFinancialMargins, "Admin margin visibility is true.");
            TestAssert.Equal(13.50m, adminDetails.HistoricalCogsLkr, "Historical COGS == 13.50.");
            TestAssert.Equal(7.50m, adminDetails.GrossProfitLkr, "Gross profit == 7.50.");
            TestAssert.Equal("LKR 4.50", adminDetails.Items[0].UnitPurchasePriceDisplay, "Historical unit purchase price visible to Admin.");

            // Voided sale excludes profit from Admin summary
            SaleDetailsDto voidedSale = CreateSampleSaleDetails(SaleStatus.Voided);
            SaleDetailsViewModel adminVoidedDetails = new(voidedSale, canViewFinancialMargins: true);
            TestAssert.True(adminVoidedDetails.IsVoided, "IsVoided == true.");
            TestAssert.Equal(0.00m, adminVoidedDetails.GrossProfitLkr, "Voided sale contributes 0.00 gross profit.");
            return Task.CompletedTask;
        }, record);

        await RunCaseAsync("SHIST-04: InvoiceDocumentBuilder clearly marks VOIDED invoices and preserves historical prices", () =>
        {
            SaleDetailsDto voidedSale = CreateSampleSaleDetails(SaleStatus.Voided);
            SaleInvoiceDto voidedInvoice = new("MediCarePharmacy", "Colombo 07", "011-222-3333", "info@medicare.lk", "LKR", voidedSale);
            FlowDocument doc = InvoiceDocumentBuilder.BuildFlowDocument(voidedInvoice, SupportedDateFormats.IsoDate);
            string text = new TextRange(doc.ContentStart, doc.ContentEnd).Text;

            TestAssert.True(text.Contains("VOIDED", StringComparison.Ordinal), "Voided invoice renders VOIDED watermark/banner.");
            TestAssert.True(text.Contains("Refunded", StringComparison.OrdinalIgnoreCase), "Voided invoice shows Refunded payment status.");
            TestAssert.True(text.Contains("LKR 7.00", StringComparison.Ordinal) && text.Contains("LKR 21.00", StringComparison.Ordinal),
                "Historical selling price and line total preserved.");
            TestAssert.True(!text.Contains("4.50", StringComparison.Ordinal) && !text.Contains("COGS", StringComparison.OrdinalIgnoreCase),
                "Customer invoice never exposes acquisition cost.");
            return Task.CompletedTask;
        }, record);

        await RunCaseAsync("SHIST-05: VoidSaleViewModel enforces reason, refund confirmation & fail-closed stock return policy", async () =>
        {
            SaleDetailsDto completed = CreateSampleSaleDetails(SaleStatus.Completed);
            FakeSaleService fakeSaleSvc = new();
            VoidSaleViewModel defaultVm = new(completed, fakeSaleSvc, new DefaultSupervisedSaleVoidReturnPolicy());

            TestAssert.True(!defaultVm.CanRestoreStockToInventory, "Default policy disables stock restoration.");
            defaultVm.RestoreVerifiedStockToInventory = true;
            TestAssert.True(!defaultVm.RestoreVerifiedStockToInventory, "Attempt to enable restocking while policy unapproved is ignored.");
            TestAssert.True(!defaultVm.CanConfirmVoid, "Cannot confirm without reason and refund confirmation.");

            defaultVm.Reason = "Customer returned before leaving pharmacy counter";
            TestAssert.True(!defaultVm.CanConfirmVoid, "Cannot confirm without explicit RefundConfirmed checkbox.");

            defaultVm.RefundConfirmed = true;
            TestAssert.True(defaultVm.CanConfirmVoid, "Can confirm once reason and refund confirmation are provided.");

            bool ok = await defaultVm.ExecuteConfirmVoidAsync();
            TestAssert.True(ok && defaultVm.VoidCompleted, "Void executes cleanly.");
            TestAssert.True(fakeSaleSvc.LastVoidRequest is not null
                && fakeSaleSvc.LastVoidRequest.RefundConfirmed
                && !fakeSaleSvc.LastVoidRequest.RestoreVerifiedStockToInventory,
                "Submitted request carries RefundConfirmed=true and RestoreVerifiedStockToInventory=false.");
            TestAssert.True(!defaultVm.CanConfirmVoid, "Repeated submit disabled once VoidCompleted is true.");
        }, record);

        await RunCaseAsync("SHIST-06: SalesHistoryViewModel session-change cleanup clears sensitive state", async () =>
        {
            (AuthorizationService auth, SessionService session) = CreateAuth(1, SystemRoleNames.Administrator, "admin_clear");
            FakeSaleService fakeSaleSvc = new();
            SalesHistoryViewModel vm = new(fakeSaleSvc, auth, session, new FakeDialog(), new FakePosDialogs());

            await vm.InitializeAsync();
            TestAssert.Equal(2, vm.Sales.Count, "Loaded 2 sales before logout.");

            session.ClearSession(SessionEndReason.UserLogout);
            vm.ClearStateOnSessionChange();

            TestAssert.Equal(0, vm.Sales.Count, "Sales cleared on session end.");
            TestAssert.Equal(0, vm.TotalSalesCount, "Summary counts reset on session end.");
            TestAssert.Equal(0m, vm.CompletedRevenueLkr, "Revenue reset on session end.");
            TestAssert.True(!vm.CanProcessSales && !vm.CanVoidSales, "Permissions revoked after logout.");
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
        AuthorizationService auth = new(session, session, new AlwaysValidRevalidator(user));
        return (auth, session);
    }

    private static SaleDetailsDto CreateSampleSaleDetails(SaleStatus status) => new(
        SaleId: 50,
        InvoiceNumber: "INV-20261218-TEST0001",
        CashierUserId: 20,
        CashierUsername: "cashier_hist",
        CashierFullName: "Test Cashier",
        CustomerId: 1,
        CustomerName: "Nimal Perera",
        CustomerPhone: "0771234567",
        CustomerIsActive: true,
        SaleDate: new DateTime(2026, 12, 18, 10, 30, 0),
        SubtotalAmountLkr: 21.00m,
        DiscountAmountLkr: 0.00m,
        TotalAmountLkr: 21.00m,
        Status: status,
        Notes: status == SaleStatus.Voided ? "[VOIDED] Pricing error" : null,
        CreatedAt: new DateTime(2026, 12, 18, 10, 30, 0),
        UpdatedAt: new DateTime(2026, 12, 18, 10, 35, 0),
        Items:
        [
            new SaleLineDetailsDto(1, 50, 101, 1, "MED-0001", "Paracetamol", "Panadol", "500 mg", "Tablet", "Tablet",
                "PCM-2026-A1", DateOnly.FromDateTime(DateTime.Today.AddDays(90)), 3, 4.50m, 7.00m, 0.00m, 21.00m, false, true)
        ],
        Payments:
        [
            new SalePaymentDetailsDto(1, 50, PaymentMethod.Cash, 21.00m, 50.00m, 29.00m, null,
                status == SaleStatus.Voided ? PaymentStatus.Refunded : PaymentStatus.Paid,
                new DateTime(2026, 12, 18, 10, 30, 0), 20, "cashier_hist")
        ]);

    private static async Task RunCaseAsync(string name, Func<Task> test, Action<string, bool, string> record)
    {
        try { await test(); record(name, true, "Passed"); }
        catch (Exception ex) { record(name, false, ex.Message); }
    }

    private sealed class AlwaysValidRevalidator : IAccountStatusRevalidator
    {
        private readonly User _user;
        public AlwaysValidRevalidator(User user) => _user = user;
        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken ct = default) =>
            Task.FromResult(new AccountRevalidationResult(AccountRevalidationOutcome.Valid, _user));
    }

    private sealed class FakeDialog : IDialogService
    {
        public bool Confirm(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel", bool isDestructive = false) => true;
        public void ShowAccessDenied(string? message = null) { }
    }

    private sealed class FakePosDialogs : IPosDialogService
    {
        public void ShowPaymentPreviewDialog(PaymentPreviewViewModel viewModel) { }
        public void ShowInvoiceReceiptDialog(SaleInvoiceDto invoice, string? dateFormat = null) { }
        public void ShowSaleDetailsDialog(SaleDetailsViewModel viewModel) { }
        public bool ShowVoidSaleDialog(VoidSaleViewModel viewModel) => true;
    }

    private sealed class FakeSaleService : ISaleService
    {
        public int SearchCallCount { get; private set; }
        public SaleVoidRequest? LastVoidRequest { get; private set; }

        private static readonly IReadOnlyList<SaleListItem> Rows =
        [
            new(1, "INV-20261218-0001", 20, "cashier_hist", "Test Cashier", 1, "Nimal Perera",
                new DateTime(2026, 12, 18, 9, 0, 0), 2, 5, 150.00m, 0.00m, 150.00m, SaleStatus.Completed, "Cash"),
            new(2, "INV-20261218-0002", 20, "cashier_hist", "Test Cashier", null, null,
                new DateTime(2026, 12, 18, 8, 30, 0), 1, 2, 80.00m, 0.00m, 80.00m, SaleStatus.Voided, "Card")
        ];

        public Task<(IReadOnlyList<SaleLineCalculationResult> Lines, SaleTotalsCalculationResult Totals)> PreviewCartAsync(IReadOnlyList<SaleCartItemRequest> items, decimal invoiceDiscountAmount = 0, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<SaleReceiptResult> ProcessSaleAsync(SaleCreateRequest request, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<SaleReceiptResult?> VerifySubmittedSaleAsync(string invoiceNumber, CancellationToken ct = default) =>
            Task.FromResult<SaleReceiptResult?>(null);
        public Task VoidSaleAsync(SaleVoidRequest request, CancellationToken ct = default)
        {
            LastVoidRequest = request;
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<SaleListItem>> SearchSalesAsync(SaleSearchCriteria? criteria = null, CancellationToken ct = default)
        {
            SearchCallCount++;
            return Task.FromResult(Rows);
        }
        public Task<SaleHistorySummaryDto> GetSalesHistorySummaryAsync(SaleSearchCriteria? criteria = null, CancellationToken ct = default) =>
            Task.FromResult(new SaleHistorySummaryDto(2, 1, 1, 150.00m));
        public Task<SaleDetailsDto?> GetSaleDetailsAsync(uint saleId, CancellationToken ct = default) =>
            Task.FromResult<SaleDetailsDto?>(CreateSampleSaleDetails(saleId == 2 ? SaleStatus.Voided : SaleStatus.Completed));
        public Task<SaleInvoiceDto?> GetSaleInvoiceAsync(uint saleId, CancellationToken ct = default) =>
            Task.FromResult<SaleInvoiceDto?>(new SaleInvoiceDto("MediCarePharmacy", "", "", "", "LKR", CreateSampleSaleDetails(SaleStatus.Completed)));
        public Task<IReadOnlyList<SaleListItem>> GetCustomerSalesAsync(uint customerId, CancellationToken ct = default) =>
            Task.FromResult(Rows);
        public Task<IReadOnlyList<SaleCustomerFilterItem>> GetHistoryFilterCustomersAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SaleCustomerFilterItem>>([new(1, "Nimal Perera")]);
        public Task<IReadOnlyList<SaleCashierFilterItem>> GetHistoryFilterCashiersAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SaleCashierFilterItem>>([new(20, "Test Cashier (cashier_hist)")]);
    }
}
