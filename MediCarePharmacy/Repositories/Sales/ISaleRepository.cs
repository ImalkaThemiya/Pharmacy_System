using MediCarePharmacy.Models.Sales;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Sales;

/// <summary>
/// Transaction-aware data-access contract for <c>sales</c>, <c>sale_items</c>, and <c>payments</c>.
/// All transactional write methods accept an external <see cref="MySqlConnection"/> and
/// <see cref="MySqlTransaction"/> owned by <c>ISaleService</c> so sales persistence and Member 02's
/// <c>IInventoryStockService.DeductStockFefoAsync</c> / <c>RestoreStockForVoidedSaleAsync</c>
/// execute atomically. Never writes directly to <c>medicine_batches</c> or <c>stock_movements</c>.
/// </summary>
public interface ISaleRepository
{
    Task<bool> ExistsByInvoiceNumberAsync(
        string invoiceNumber,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsByInvoiceNumberAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string invoiceNumber,
        CancellationToken cancellationToken = default);

    Task<uint> CreateSaleHeaderAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        Sale sale,
        CancellationToken cancellationToken = default);

    Task UpdateSaleHeaderTotalsAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint saleId,
        decimal subtotalAmount,
        decimal discountAmount,
        decimal totalAmount,
        CancellationToken cancellationToken = default);

    Task<uint> CreateSaleItemAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        SaleItem item,
        CancellationToken cancellationToken = default);

    Task<uint> CreatePaymentAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        Payment payment,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks a sale header (<c>SELECT ... FOR UPDATE</c>) for Administrator-only void validation,
    /// preventing duplicate voiding or concurrent double-restoration.
    /// </summary>
    Task<Sale?> LockSaleForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint saleId,
        CancellationToken cancellationToken = default);

    Task<int> UpdateSaleStatusToVoidedAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint saleId,
        string? appendedNotes,
        CancellationToken cancellationToken = default);

    Task<int> UpdatePaymentsStatusToRefundedAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint saleId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SaleListItem>> SearchSalesAsync(
        SaleSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<SaleHistorySummaryDto> GetSalesHistorySummaryAsync(
        SaleSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<SaleDetailsDto?> GetSaleDetailsByIdAsync(
        uint saleId,
        CancellationToken cancellationToken = default);

    Task<SaleDetailsDto?> GetSaleDetailsByInvoiceNumberAsync(
        string invoiceNumber,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SaleListItem>> GetSalesByCustomerAsync(
        uint customerId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SaleListItem>> GetSalesByCashierAsync(
        uint cashierUserId,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SaleCustomerFilterItem>> GetFilterCustomersAsync(
        uint? scopedCashierUserId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SaleCashierFilterItem>> GetFilterCashiersAsync(
        CancellationToken cancellationToken = default);
}
