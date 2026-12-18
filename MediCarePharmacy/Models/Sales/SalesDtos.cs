namespace MediCarePharmacy.Models.Sales;

// ----------------------------------------------------------------------------
// Customer DTOs
// ----------------------------------------------------------------------------

public enum CustomerStatusFilter
{
    All = 0,
    ActiveOnly = 1,
    InactiveOnly = 2
}

public sealed record CustomerSearchCriteria(
    string? SearchTerm = null,
    CustomerStatusFilter StatusFilter = CustomerStatusFilter.All);

public sealed record CustomerLookupItem(
    uint CustomerId,
    string FullName,
    string? Phone)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Phone)
        ? FullName
        : $"{FullName} ({Phone})";
}

public sealed record CustomerListItem(
    uint CustomerId,
    string FullName,
    string? Phone,
    string? Email,
    string? Address,
    bool IsActive,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    public string StatusLabel => IsActive ? "Active" : "Inactive";
    public string StatusBadgeState => IsActive ? "Success" : "Neutral";
}

public sealed record CustomerCreateRequest(
    string FullName,
    string? Phone,
    string? Email,
    string? Address);

public sealed record CustomerUpdateRequest(
    uint CustomerId,
    string FullName,
    string? Phone,
    string? Email,
    string? Address);

public sealed record CustomerSalesSummaryDto(
    uint CustomerId,
    string FullName,
    bool IsActive,
    int CompletedSaleCount,
    decimal TotalSpentLkr,
    DateTime? LastSaleDate,
    int TotalSaleCount = 0);

public sealed record CustomerDetailsDto(
    Customer Customer,
    CustomerSalesSummaryDto SalesSummary);

// ----------------------------------------------------------------------------
// Sales Checkout, History & Invoice DTOs
// ----------------------------------------------------------------------------

/// <summary>
/// Medicine-level POS cart line submitted for FEFO preview or atomic checkout.
/// Duplicate medicines in a cart are aggregated by <see cref="MedicineId"/> prior to
/// <c>IInventoryStockService.DeductStockFefoAsync</c> so <c>uq_sale_items_sale_batch</c> is respected.
/// </summary>
public sealed record SaleCartItemRequest(
    uint MedicineId,
    int Quantity,
    decimal ItemDiscountAmount = 0m);

/// <summary>
/// Single payment settlement entry for a sale. Multiple entries support split payments
/// whose <see cref="AmountDue"/> values must sum exactly to the invoice grand total.
/// </summary>
public sealed record PaymentSettlementRequest(
    PaymentMethod PaymentMethod,
    decimal AmountDue,
    decimal AmountPaid,
    string? ReferenceNumber = null);

/// <summary>
/// Sale creation request submitted to <c>ISaleService.ProcessSaleAsync</c>.
/// Intentionally omits <c>CashierUserId</c> and <c>ReceivedByUserId</c> so operator identity
/// is derived strictly from <c>IAuthorizationService</c>.
/// </summary>
public sealed record SaleCreateRequest(
    uint? CustomerId,
    decimal InvoiceDiscountAmount,
    string? Notes,
    IReadOnlyList<SaleCartItemRequest> Items,
    IReadOnlyList<PaymentSettlementRequest> Payments,
    string? InvoiceNumber = null,
    decimal? ExpectedTotalAmountLkr = null,
    string? PrescriptionVerificationReference = null);

/// <summary>
/// Administrator-only request to void a completed sale.
/// <see cref="RefundConfirmed"/> must be explicitly confirmed (recording a refund in the system
/// does not transfer funds through an external payment provider).
/// <see cref="RestoreVerifiedStockToInventory"/> defaults to <c>false</c> so dispensed medicines
/// are never automatically returned to sellable inventory without an approved return policy and
/// physical verification of unexpired, unopened stock.
/// </summary>
public sealed record SaleVoidRequest(
    uint SaleId,
    string Reason,
    bool RestoreVerifiedStockToInventory = false,
    bool RefundConfirmed = false);

public sealed record SaleSearchCriteria(
    string? SearchTerm = null,
    uint? CustomerId = null,
    uint? CashierUserId = null,
    SaleStatus? Status = null,
    PaymentMethod? PaymentMethod = null,
    DateTime? FromDate = null,
    DateTime? ToDate = null);

public sealed record SaleListItem(
    uint SaleId,
    string InvoiceNumber,
    uint CashierUserId,
    string CashierUsername,
    string CashierFullName,
    uint? CustomerId,
    string? CustomerName,
    DateTime SaleDate,
    int LineCount,
    int TotalUnits,
    decimal SubtotalAmountLkr,
    decimal DiscountAmountLkr,
    decimal TotalAmountLkr,
    SaleStatus Status,
    string PaymentMethodsSummary)
{
    public string CustomerDisplayName => string.IsNullOrWhiteSpace(CustomerName) ? "Walk-In Customer" : CustomerName;
    public string StatusLabel => Status.ToDisplayLabel();
    public string StatusBadgeState => Status == SaleStatus.Completed ? "Success" : "Error";
}

public sealed record SaleHistorySummaryDto(
    int TotalSaleCount,
    int CompletedSaleCount,
    int VoidedSaleCount,
    decimal TotalCompletedRevenueLkr);

public sealed record SaleCustomerFilterItem(
    uint? CustomerId,
    string DisplayName);

public sealed record SaleCashierFilterItem(
    uint? CashierUserId,
    string DisplayName);

public sealed record SaleLineDetailsDto(
    uint SaleItemId,
    uint SaleId,
    uint BatchId,
    uint MedicineId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    string DosageStrength,
    string DosageForm,
    string UnitOfMeasure,
    string BatchNumber,
    DateOnly ExpiryDate,
    int Quantity,
    decimal UnitPurchasePriceLkr,
    decimal UnitSellingPriceLkr,
    decimal DiscountAmountLkr,
    decimal LineTotalLkr,
    bool RequiresPrescription,
    bool MedicineIsActive = true);

public sealed record SalePaymentDetailsDto(
    uint PaymentId,
    uint SaleId,
    PaymentMethod PaymentMethod,
    decimal AmountDueLkr,
    decimal AmountPaidLkr,
    decimal ChangeAmountLkr,
    string? ReferenceNumber,
    PaymentStatus PaymentStatus,
    DateTime PaymentDate,
    uint ReceivedByUserId,
    string ReceivedByUsername);

public sealed record SaleDetailsDto(
    uint SaleId,
    string InvoiceNumber,
    uint CashierUserId,
    string CashierUsername,
    string CashierFullName,
    uint? CustomerId,
    string? CustomerName,
    string? CustomerPhone,
    bool? CustomerIsActive,
    DateTime SaleDate,
    decimal SubtotalAmountLkr,
    decimal DiscountAmountLkr,
    decimal TotalAmountLkr,
    SaleStatus Status,
    string? Notes,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<SaleLineDetailsDto> Items,
    IReadOnlyList<SalePaymentDetailsDto> Payments);

/// <summary>
/// Printable / previewable invoice snapshot combining persisted sale details with workstation pharmacy metadata.
/// </summary>
public sealed record SaleInvoiceDto(
    string PharmacyName,
    string PharmacyAddress,
    string PharmacyPhone,
    string PharmacyEmail,
    string CurrencyCode,
    SaleDetailsDto Sale);

public sealed record SaleReceiptResult(
    uint SaleId,
    string InvoiceNumber,
    SaleStatus Status,
    int LineCount,
    int TotalUnitsSold,
    decimal SubtotalAmountLkr,
    decimal DiscountAmountLkr,
    decimal TotalAmountLkr,
    decimal TotalAmountPaidLkr,
    decimal TotalChangeAmountLkr,
    DateTime SaleDate,
    string CashierDisplayName,
    string CustomerDisplayName,
    IReadOnlyList<SalePaymentDetailsDto> Payments);

// ----------------------------------------------------------------------------
// Calculation & Validation DTOs
// ----------------------------------------------------------------------------

/// <summary>
/// Calculated monetary breakdown for a single FEFO batch slice ready for <c>sale_items</c>.
/// </summary>
public sealed record FefoPricedSliceResult(
    uint BatchId,
    uint MedicineId,
    string BatchNumber,
    DateOnly ExpiryDate,
    int Quantity,
    decimal UnitPurchasePriceLkr,
    decimal UnitSellingPriceLkr,
    decimal GrossAmountLkr,
    decimal AllocatedDiscountLkr,
    decimal LineTotalLkr,
    decimal HistoricalCogsLkr);

public sealed record SaleLineCalculationResult(
    uint MedicineId,
    int TotalQuantity,
    decimal GrossAmountLkr,
    decimal ItemDiscountAmountLkr,
    decimal NetLineTotalLkr,
    decimal HistoricalCogsLkr,
    IReadOnlyList<FefoPricedSliceResult> BatchSlices);

public sealed record SaleTotalsCalculationResult(
    int MedicineLineCount,
    int BatchSliceCount,
    int TotalUnits,
    decimal GrossSalesBeforeDiscountsLkr,
    decimal TotalItemDiscountsLkr,
    decimal SubtotalAmountLkr,
    decimal InvoiceDiscountAmountLkr,
    decimal TotalDiscountsLkr,
    decimal GrandTotalAmountLkr,
    decimal HistoricalCogsLkr,
    decimal GrossProfitLkr);

public sealed record PaymentAllocationResult(
    PaymentMethod PaymentMethod,
    decimal AmountDueLkr,
    decimal AmountPaidLkr,
    decimal ChangeAmountLkr,
    string? ReferenceNumber);

public sealed record PaymentSettlementCalculationResult(
    decimal TotalAmountDueLkr,
    decimal TotalAmountPaidLkr,
    decimal TotalChangeAmountLkr,
    IReadOnlyList<PaymentAllocationResult> Allocations);

public sealed record SalesValidationResult(IReadOnlyDictionary<string, string> FieldErrors)
{
    public bool IsValid => FieldErrors.Count == 0;

    public string ErrorSummary => FieldErrors.Count == 0
        ? string.Empty
        : string.Join(Environment.NewLine, FieldErrors.Values.Distinct(StringComparer.Ordinal));

    public string? GetError(string fieldName) =>
        FieldErrors.TryGetValue(fieldName, out string? error) ? error : null;

    public static SalesValidationResult Valid { get; } =
        new(new Dictionary<string, string>(StringComparer.Ordinal));
}

// ----------------------------------------------------------------------------
// Reporting & Dashboard DTOs (Admin Store-Wide vs. Cashier Own-Shift Scoped)
// ----------------------------------------------------------------------------

public enum SalesReportGranularity
{
    Daily = 0,
    Weekly = 1,
    Monthly = 2
}

public sealed record SalesReportFilter(
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    uint? CashierUserId = null,
    uint? MedicineId = null,
    PaymentMethod? PaymentMethod = null,
    SalesReportGranularity Granularity = SalesReportGranularity.Daily);

/// <summary>
/// Store-wide financial summary restricted strictly to <see cref="Permission.ViewFinancialReports"/> (Administrator).
/// Reports Gross Profit (<c>NetRevenueLkr - HistoricalCogsLkr</c>) only — never Net Profit,
/// because operating expenses are outside the <c>medicare_pharmacy</c> schema.
/// </summary>
public sealed record SalesFinancialSummary(
    int CompletedSaleCount,
    int TotalUnitsSold,
    decimal GrossSalesLkr,
    decimal TotalItemDiscountsLkr,
    decimal TotalInvoiceDiscountsLkr,
    decimal NetRevenueLkr,
    decimal HistoricalCogsLkr,
    decimal GrossProfitLkr)
{
    public decimal AverageSaleValueLkr => CompletedSaleCount <= 0
        ? 0m
        : decimal.Round(NetRevenueLkr / CompletedSaleCount, 2, MidpointRounding.AwayFromZero);

    public decimal GrossMarginPercent => NetRevenueLkr <= 0m
        ? 0m
        : decimal.Round((GrossProfitLkr / NetRevenueLkr) * 100m, 2, MidpointRounding.AwayFromZero);
}

public sealed record SalesPeriodReportItem(
    string PeriodLabel,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    int CompletedSaleCount,
    int TotalUnitsSold,
    decimal GrossSalesLkr,
    decimal TotalDiscountsLkr,
    decimal NetRevenueLkr,
    decimal HistoricalCogsLkr,
    decimal GrossProfitLkr,
    decimal ItemDiscountsLkr = 0m,
    decimal InvoiceDiscountsLkr = 0m)
{
    public decimal AverageSaleValueLkr => CompletedSaleCount <= 0
        ? 0m
        : decimal.Round(NetRevenueLkr / CompletedSaleCount, 2, MidpointRounding.AwayFromZero);

    public decimal GrossMarginPercent => NetRevenueLkr <= 0m
        ? 0m
        : decimal.Round((GrossProfitLkr / NetRevenueLkr) * 100m, 2, MidpointRounding.AwayFromZero);

    public decimal CogsPercentOfRevenue => NetRevenueLkr <= 0m
        ? 0m
        : decimal.Round((HistoricalCogsLkr / NetRevenueLkr) * 100m, 2, MidpointRounding.AwayFromZero);
}

public sealed record MedicineSalesReportItem(
    uint MedicineId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    string DosageStrength,
    string UnitOfMeasure,
    bool IsActive,
    int SaleCount,
    int TotalUnitsSold,
    decimal GrossSalesLkr,
    decimal LineDiscountsLkr,
    decimal NetLineSalesLkr,
    decimal HistoricalCogsLkr,
    decimal EstimatedLineGrossProfitLkr)
{
    public decimal EstimatedLineMarginPercent => NetLineSalesLkr <= 0m
        ? 0m
        : decimal.Round((EstimatedLineGrossProfitLkr / NetLineSalesLkr) * 100m, 2, MidpointRounding.AwayFromZero);
}

public sealed record CashierSalesReportItem(
    uint CashierUserId,
    string CashierUsername,
    string CashierFullName,
    bool IsActive,
    int CompletedSaleCount,
    int TotalUnitsSold,
    decimal NetRevenueLkr,
    decimal TotalDiscountsLkr,
    DateTime? LastSaleDate)
{
    public decimal AverageSaleValueLkr => CompletedSaleCount <= 0
        ? 0m
        : decimal.Round(NetRevenueLkr / CompletedSaleCount, 2, MidpointRounding.AwayFromZero);
}

public sealed record PaymentMethodSummaryItem(
    PaymentMethod PaymentMethod,
    int PaymentCount,
    decimal NetCollectedLkr,
    decimal TotalTenderedLkr,
    decimal TotalChangeGivenLkr,
    int RefundedPaymentCount = 0,
    decimal RefundedAmountLkr = 0m);

public sealed record VoidedSaleReportItem(
    uint SaleId,
    string InvoiceNumber,
    DateTime SaleDate,
    DateTime VoidedUpdatedAt,
    string CustomerDisplayName,
    string CashierDisplayName,
    int TotalUnits,
    decimal SubtotalAmountLkr,
    decimal DiscountAmountLkr,
    decimal VoidedTotalAmountLkr,
    int RefundedPaymentCount,
    decimal RefundedAmountLkr,
    string? Notes);

public sealed record VoidedTransactionsSummaryDto(
    int VoidedSaleCount,
    int TotalVoidedUnits,
    decimal TotalVoidedSubtotalLkr,
    decimal TotalVoidedDiscountsLkr,
    decimal TotalVoidedAmountLkr,
    int RefundedPaymentCount,
    decimal TotalRefundedAmountLkr);

public sealed record VoidedTransactionsReportDto(
    VoidedTransactionsSummaryDto Summary,
    IReadOnlyList<VoidedSaleReportItem> Items);

/// <summary>
/// Cashier-scoped own-shift summary (requires <see cref="Permission.ProcessSales"/> only).
/// Intentionally excludes COGS, gross profit, and other cashiers' figures.
/// </summary>
public sealed record CashierShiftSummaryDto(
    uint CashierUserId,
    string CashierDisplayName,
    DateOnly ShiftDate,
    int OwnCompletedSaleCount,
    int OwnTotalUnitsSold,
    decimal OwnNetSalesCollectedLkr,
    IReadOnlyList<PaymentMethodSummaryItem> OwnPaymentBreakdown,
    IReadOnlyList<SaleListItem> OwnRecentSales);

/// <summary>
/// Store-wide sales dashboard summary restricted strictly to <see cref="Permission.ViewFinancialReports"/> (Administrator).
/// </summary>
public sealed record SalesDashboardSummary(
    int TodayCompletedSaleCount,
    decimal TodayNetRevenueLkr,
    decimal TodayGrossProfitLkr,
    int MonthCompletedSaleCount,
    decimal MonthNetRevenueLkr,
    decimal MonthGrossProfitLkr,
    IReadOnlyList<SaleListItem> RecentCompletedSales,
    IReadOnlyList<SalesPeriodReportItem> RecentDailyTrend);
