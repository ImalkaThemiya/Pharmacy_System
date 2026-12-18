using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Business-service contract for Member 04 Point of Sale checkout, invoice retrieval,
/// sales history, and Administrator-only full-sale voiding.
/// Implementations own the single <c>MySqlConnection</c> + <c>MySqlTransaction</c>
/// lifecycle and delegate FEFO deduction/restoration exclusively to Member 02's
/// <c>IInventoryStockService</c>.
/// </summary>
public interface ISaleService
{
    /// <summary>
    /// Non-mutating FEFO cart preview using <c>IInventoryStockService.PlanFefoAllocationAsync</c>
    /// and <c>ISalesCalculationService</c> for live POS UI display prior to checkout.
    /// Does not acquire database locks or guarantee stock/price stability until commit.
    /// </summary>
    Task<(IReadOnlyList<SaleLineCalculationResult> Lines, SaleTotalsCalculationResult Totals)> PreviewCartAsync(
        IReadOnlyList<SaleCartItemRequest> items,
        decimal invoiceDiscountAmount = 0m,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes an atomic POS sale checkout (<c>sales</c>, <c>sale_items</c>, FEFO stock deduction
    /// + <c>SALE_OUT</c> via Member 02, and <c>payments</c>). Enforces <c>Permission.ProcessSales</c>
    /// and <c>Permission.ManagePayments</c>, deriving operator identity from <c>IAuthorizationService</c>.
    /// </summary>
    Task<SaleReceiptResult> ProcessSaleAsync(
        SaleCreateRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reconciles whether a previously submitted invoice committed after an uncertain network/commit fault.
    /// </summary>
    Task<SaleReceiptResult?> VerifySubmittedSaleAsync(
        string invoiceNumber,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Administrator-only atomic full-sale void (<c>sales.status = 'VOIDED'</c>,
    /// <c>payments.payment_status = 'REFUNDED'</c>). Restores stock via
    /// <c>IInventoryStockService.RestoreStockForVoidedSaleAsync</c> ONLY when an approved return
    /// policy and physical verification flag are explicitly satisfied.
    /// </summary>
    Task VoidSaleAsync(
        SaleVoidRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Searches sales history. For roles lacking <c>Permission.ViewFinancialReports</c>,
    /// implementations must restrict results to the authenticated cashier's own sales.
    /// </summary>
    Task<IReadOnlyList<SaleListItem>> SearchSalesAsync(
        SaleSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<SaleHistorySummaryDto> GetSalesHistorySummaryAsync(
        SaleSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<SaleDetailsDto?> GetSaleDetailsAsync(
        uint saleId,
        CancellationToken cancellationToken = default);

    Task<SaleInvoiceDto?> GetSaleInvoiceAsync(
        uint saleId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SaleListItem>> GetCustomerSalesAsync(
        uint customerId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SaleCustomerFilterItem>> GetHistoryFilterCustomersAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns cashier filter entries for Administrators (<c>Permission.ViewFinancialReports</c>);
    /// returns an empty list for Cashiers and Pharmacists to prevent leaking other staff identities.
    /// </summary>
    Task<IReadOnlyList<SaleCashierFilterItem>> GetHistoryFilterCashiersAsync(
        CancellationToken cancellationToken = default);
}
