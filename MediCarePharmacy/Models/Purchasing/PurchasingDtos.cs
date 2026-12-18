namespace MediCarePharmacy.Models.Purchasing;

/// <summary>
/// Active-status filter options for Supplier Directory queries.
/// </summary>
public enum SupplierStatusFilter
{
    All = 0,
    ActiveOnly = 1,
    InactiveOnly = 2
}

/// <summary>
/// Minimal read-only supplier reference exposed via <c>ISupplierLookupService</c>
/// for selection dropdowns and authorized cross-module consumers without exposing contact details.
/// </summary>
public sealed record SupplierLookupItem(
    uint SupplierId,
    string SupplierCode,
    string SupplierName)
{
    public string DisplayName => $"{SupplierCode} · {SupplierName}";
}

/// <summary>
/// Search and active-status criteria for querying suppliers.
/// </summary>
public sealed record SupplierSearchCriteria(
    string? SearchText = null,
    SupplierStatusFilter StatusFilter = SupplierStatusFilter.ActiveOnly);

/// <summary>
/// Projection displayed in the Supplier Management directory grid.
/// </summary>
public sealed record SupplierListItem(
    uint SupplierId,
    string SupplierCode,
    string SupplierName,
    string? ContactPerson,
    string Phone,
    string? Email,
    bool IsActive,
    DateTime UpdatedAt)
{
    public string StatusLabel => IsActive ? "Active" : "Inactive";

    public string StatusBadgeState => IsActive ? "Success" : "Neutral";
}

/// <summary>
/// Input payload for creating a new supplier.
/// </summary>
public sealed record SupplierCreateRequest(
    string SupplierCode,
    string SupplierName,
    string? ContactPerson,
    string Phone,
    string? Email,
    string? Address);

/// <summary>
/// Input payload for updating an existing supplier's profile.
/// </summary>
public sealed record SupplierUpdateRequest(
    uint SupplierId,
    string SupplierCode,
    string SupplierName,
    string? ContactPerson,
    string Phone,
    string? Email,
    string? Address,
    DateTime? ExpectedUpdatedAt = null);

/// <summary>
/// Directory-wide supplier status counts across all supplier records.
/// </summary>
public sealed record SupplierSummaryStatisticsDto(
    int TotalSuppliers,
    int ActiveSuppliers,
    int InactiveSuppliers);

/// <summary>
/// Aggregate purchase statistics for a single supplier (received expenditure/count exclude PENDING and CANCELLED).
/// </summary>
public sealed record SupplierPurchaseSummaryDto(
    uint SupplierId,
    string SupplierCode,
    string SupplierName,
    bool IsActive,
    int ReceivedPurchaseCount,
    decimal TotalExpenditureLkr,
    DateTime? LastPurchaseDate,
    int TotalPurchaseCount = 0);

/// <summary>
/// Full supplier detail projection including historical purchase summary metrics.
/// </summary>
public sealed record SupplierDetailsDto(
    Supplier Supplier,
    SupplierPurchaseSummaryDto PurchaseSummary);

/// <summary>
/// Single medicine batch line requested inside <see cref="PurchaseCreateRequest"/>.
/// </summary>
public sealed record PurchaseLineRequest(
    uint MedicineId,
    string BatchNumber,
    DateOnly? ManufactureDate,
    DateOnly ExpiryDate,
    int Quantity,
    decimal UnitPurchasePrice,
    decimal UnitSellingPrice);

/// <summary>
/// Input payload for recording and receiving a supplier purchase.
/// Intentionally omits <c>RecordedByUserId</c>; the service layer resolves the verified
/// authenticated operator ID from <c>IAuthorizationService</c>.
/// </summary>
public sealed record PurchaseCreateRequest(
    uint SupplierId,
    string? SupplierInvoiceNumber,
    DateTime? PurchaseDate,
    decimal DiscountAmount,
    string? Notes,
    IReadOnlyList<PurchaseLineRequest> Items,
    string? PurchaseNumber = null);

/// <summary>
/// Search and filter criteria for purchase history queries.
/// </summary>
public sealed record PurchaseSearchCriteria(
    string? SearchText = null,
    string? PurchaseNumber = null,
    string? SupplierInvoiceNumber = null,
    string? SupplierName = null,
    uint? SupplierId = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    PurchaseStatus? Status = null);

/// <summary>
/// Summary row projection for Purchase History listings.
/// </summary>
public sealed record PurchaseListItem(
    uint PurchaseId,
    string PurchaseNumber,
    uint SupplierId,
    string SupplierCode,
    string SupplierName,
    string? SupplierInvoiceNumber,
    DateTime PurchaseDate,
    int LineCount,
    int TotalUnits,
    decimal SubtotalAmountLkr,
    decimal DiscountAmountLkr,
    decimal TotalAmountLkr,
    PurchaseStatus Status,
    string RecordedByUsername);

/// <summary>
/// Line-item detail projection joining <c>purchase_items</c>, <c>medicines</c>, and linked <c>medicine_batches</c>.
/// Preserves historical records even when medicines become inactive.
/// </summary>
public sealed record PurchaseLineDetailsDto(
    uint PurchaseItemId,
    uint PurchaseId,
    uint MedicineId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    string DosageStrength,
    string UnitOfMeasure,
    string BatchNumber,
    DateOnly? ManufactureDate,
    DateOnly ExpiryDate,
    int Quantity,
    decimal UnitPurchasePriceLkr,
    decimal UnitSellingPriceLkr,
    decimal LineTotalLkr,
    uint? BatchId,
    int? BatchAvailableQuantity,
    bool? BatchIsActive,
    bool MedicineIsActive = true);

/// <summary>
/// Full purchase detail header and batch-linked lines for Purchase Details dialogs.
/// Preserves historical records even when suppliers become inactive.
/// </summary>
public sealed record PurchaseDetailsDto(
    uint PurchaseId,
    string PurchaseNumber,
    uint SupplierId,
    string SupplierCode,
    string SupplierName,
    uint RecordedByUserId,
    string RecordedByUsername,
    string RecordedByFullName,
    string? SupplierInvoiceNumber,
    DateTime PurchaseDate,
    decimal SubtotalAmountLkr,
    decimal DiscountAmountLkr,
    decimal TotalAmountLkr,
    PurchaseStatus Status,
    string? Notes,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<PurchaseLineDetailsDto> Items,
    bool SupplierIsActive = true,
    string? SupplierContactPerson = null,
    string? SupplierPhone = null);

/// <summary>
/// Filtered purchase history summary metrics aggregated strictly at the <c>purchases</c> header level
/// (never double-counted across <c>purchase_items</c> joins; received expenditure excludes PENDING and CANCELLED).
/// </summary>
public sealed record PurchaseHistorySummaryDto(
    int TotalPurchases,
    int ReceivedPurchases,
    decimal TotalReceivedExpenditureLkr);

/// <summary>
/// Supplier filter option for Purchase History, supporting active and historical inactive suppliers.
/// </summary>
public sealed record PurchaseSupplierFilterItem(
    uint? SupplierId,
    string SupplierCode,
    string SupplierName,
    bool IsActive)
{
    public string DisplayName
    {
        get
        {
            if (!SupplierId.HasValue)
            {
                return SupplierName;
            }

            return IsActive
                ? $"{SupplierCode} · {SupplierName}"
                : $"{SupplierCode} · {SupplierName} (Inactive)";
        }
    }
}

/// <summary>
/// Validated LKR purchase total breakdown (<c>Total = Subtotal - Discount</c>).
/// </summary>
public sealed record PurchaseTotalsDto(
    decimal SubtotalAmountLkr,
    decimal DiscountAmountLkr,
    decimal TotalAmountLkr);

/// <summary>
/// Normalized unit prices and exact LKR line total produced by <c>PurchaseCalculationService</c>.
/// </summary>
public sealed record PurchaseLineCalculationResult(
    decimal NormalizedUnitPurchasePriceLkr,
    decimal NormalizedUnitSellingPriceLkr,
    decimal LineTotalLkr);

/// <summary>
/// Aggregate purchase summary totals produced by <c>PurchaseCalculationService</c>.
/// </summary>
public sealed record PurchaseSummaryCalculationResult(
    int TotalLineItems,
    int TotalQuantity,
    decimal SubtotalAmountLkr,
    decimal NormalizedDiscountAmountLkr,
    decimal GrandTotalAmountLkr);

/// <summary>
/// Structured field-level validation outcome reusable by UI ViewModels and future transactional services.
/// </summary>
public sealed class PurchaseValidationResult
{
    private static readonly IReadOnlyDictionary<string, string> EmptyErrors =
        new Dictionary<string, string>(StringComparer.Ordinal);

    private static readonly IReadOnlyList<string> EmptyWarnings = Array.Empty<string>();

    public PurchaseValidationResult(
        IReadOnlyDictionary<string, string>? fieldErrors = null,
        IReadOnlyList<string>? warnings = null)
    {
        FieldErrors = fieldErrors is null || fieldErrors.Count == 0
            ? EmptyErrors
            : new Dictionary<string, string>(fieldErrors, StringComparer.Ordinal);
        Warnings = warnings is null || warnings.Count == 0
            ? EmptyWarnings
            : warnings.ToArray();
    }

    public bool IsValid => FieldErrors.Count == 0;

    public IReadOnlyDictionary<string, string> FieldErrors { get; }

    public IReadOnlyList<string> Warnings { get; }

    public string GetFieldError(string fieldName) =>
        FieldErrors.TryGetValue(fieldName, out string? error) ? error : string.Empty;

    public string ErrorSummary => FieldErrors.Count == 0
        ? string.Empty
        : string.Join(" ", FieldErrors.Values.Distinct(StringComparer.Ordinal));

    public static PurchaseValidationResult Valid(IReadOnlyList<string>? warnings = null) =>
        new(EmptyErrors, warnings);
}

/// <summary>
/// Input payload used to validate an unsaved purchase line item before adding or updating it.
/// </summary>
public sealed record PurchaseLineValidationInput(
    uint? MedicineId,
    string? BatchNumber,
    DateOnly? ManufactureDate,
    DateOnly? ExpiryDate,
    string? QuantityText,
    string? UnitPurchasePriceText,
    string? UnitSellingPriceText);

/// <summary>
/// Existing line identity used to detect duplicate <c>(MedicineId, BatchNumber)</c> entries in a draft purchase.
/// </summary>
public sealed record PurchaseLineDuplicateKey(
    Guid LineKey,
    uint MedicineId,
    string BatchNumber);

/// <summary>
/// Input payload used to validate a complete draft purchase before request snapshot construction.
/// </summary>
public sealed record PurchaseDraftValidationInput(
    uint? SupplierId,
    DateTime? PurchaseDate,
    string? SupplierInvoiceNumber,
    string? Notes,
    string? DiscountAmountText,
    IReadOnlyList<PurchaseLineRequest> Items);

/// <summary>
/// Authoritative supplier snapshot acquired via <c>SELECT ... FOR UPDATE</c> inside a purchase transaction.
/// </summary>
public sealed record PurchaseSupplierLockInfo(
    uint SupplierId,
    string SupplierCode,
    string SupplierName,
    bool IsActive);

/// <summary>
/// Authoritative medicine snapshot acquired via <c>SELECT ... FOR UPDATE</c> inside a purchase transaction.
/// </summary>
public sealed record PurchaseMedicineLockInfo(
    uint MedicineId,
    string MedicineCode,
    string BrandName,
    string GenericName,
    bool IsActive);

/// <summary>
/// Result returned after atomically recording a purchase and receiving all batches into stock.
/// </summary>
public sealed record PurchaseReceiptResult(
    uint PurchaseId,
    string PurchaseNumber,
    PurchaseStatus Status,
    int LineCount,
    int TotalUnitsReceived,
    decimal SubtotalAmountLkr,
    decimal DiscountAmountLkr,
    decimal TotalAmountLkr,
    IReadOnlyList<uint> CreatedBatchIds,
    uint SupplierId = 0,
    string SupplierName = "",
    DateTime PurchaseDate = default,
    string? SupplierInvoiceNumber = null,
    string RecordedByDisplayName = "");

/// <summary>
/// Grouping period options for Purchase Expenditure reports.
/// </summary>
public enum PurchaseReportGranularity
{
    Daily = 0,
    Weekly = 1,
    Monthly = 2,
    CustomRange = 3
}

/// <summary>
/// Filter criteria for Member 03 Purchase &amp; Supplier Reports.
/// </summary>
public sealed record PurchaseReportFilter(
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    uint? SupplierId = null,
    uint? MedicineId = null,
    PurchaseReportGranularity Granularity = PurchaseReportGranularity.Daily,
    PurchaseStatus? StatusFilter = PurchaseStatus.Received);

/// <summary>
/// Aggregate LKR purchase expenditure summary distinguishing gross line expenditure,
/// header-level supplier discounts, and net purchase expenditure (RECEIVED purchases only).
/// </summary>
public sealed record PurchaseExpenditureSummary(
    int PurchaseCount,
    int TotalLineItems,
    int TotalUnitsPurchased,
    decimal GrossLineExpenditureLkr,
    decimal TotalDiscountsLkr,
    decimal NetPurchaseExpenditureLkr)
{
    public decimal AverageReceivedPurchaseValueLkr =>
        PurchaseCount > 0
            ? decimal.Round(NetPurchaseExpenditureLkr / PurchaseCount, 2, MidpointRounding.AwayFromZero)
            : 0.00m;
}

/// <summary>
/// Period-bucketed purchase expenditure report row (Daily / Weekly / Monthly / Range).
/// </summary>
public sealed record PurchasePeriodReportItem(
    string PeriodLabel,
    DateOnly PeriodStartDate,
    DateOnly PeriodEndDate,
    int PurchaseCount,
    int TotalUnitsPurchased,
    decimal GrossLineExpenditureLkr,
    decimal TotalDiscountsLkr,
    decimal NetPurchaseExpenditureLkr);

/// <summary>
/// Supplier-wise purchase summary row for Purchase Reports (includes historical inactive suppliers).
/// </summary>
public sealed record SupplierPurchaseReportItem(
    uint SupplierId,
    string SupplierCode,
    string SupplierName,
    int PurchaseCount,
    int TotalLineItems,
    int TotalUnitsPurchased,
    decimal GrossLineExpenditureLkr,
    decimal TotalDiscountsLkr,
    decimal NetPurchaseExpenditureLkr,
    DateTime? LastPurchaseDate,
    bool IsActive = true);

/// <summary>
/// Medicine-wise purchased quantity and gross line expenditure row.
/// Purchase-level discounts are intentionally not allocated to individual medicines.
/// </summary>
public sealed record MedicinePurchaseReportItem(
    uint MedicineId,
    string MedicineCode,
    string GenericName,
    string BrandName,
    string DosageStrength,
    string UnitOfMeasure,
    int PurchaseCount,
    int BatchCount,
    int TotalUnitsPurchased,
    decimal GrossLineExpenditureLkr,
    decimal AverageUnitCostLkr,
    bool IsActive = true);

/// <summary>
/// Medicine filter option for Purchase Reports, supporting active and historical inactive medicines.
/// </summary>
public sealed record PurchaseMedicineFilterItem(
    uint? MedicineId,
    string MedicineCode,
    string BrandName,
    string GenericName,
    bool IsActive)
{
    public string DisplayName
    {
        get
        {
            if (!MedicineId.HasValue)
            {
                return BrandName;
            }

            return IsActive
                ? $"{MedicineCode} · {BrandName} ({GenericName})"
                : $"{MedicineCode} · {BrandName} ({GenericName}) (Inactive)";
        }
    }
}

/// <summary>
/// Compact purchase KPI summary, recently received purchases, and monthly expenditure trend
/// for authorized Dashboard consumption (<c>Permission.ViewPurchaseReports</c>).
/// Expenditure calculations include <c>RECEIVED</c> purchases only.
/// </summary>
public sealed record PurchaseDashboardSummary(
    int TodayPurchaseCount,
    decimal TodayNetExpenditureLkr,
    int MonthPurchaseCount,
    decimal MonthNetExpenditureLkr,
    int ActiveSuppliersCount,
    int TotalReceivedPurchasesCount = 0,
    IReadOnlyList<PurchaseListItem>? RecentReceivedPurchases = null,
    IReadOnlyList<PurchasePeriodReportItem>? MonthlyExpenditureTrend = null);
