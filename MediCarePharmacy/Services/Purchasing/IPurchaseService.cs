using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Business-logic contract for supplier purchase entry, atomic stock receiving, and purchase history.
/// Future implementations must enforce <c>Permission.ManagePurchases</c> and <c>Permission.ReceiveStock</c>
/// via <c>IAuthorizationService.RequireAuthenticatedUserIdAsync</c>, own a single atomic
/// <c>MySqlConnection</c> + <c>MySqlTransaction</c>, and delegate batch/ledger creation to
/// <c>IInventoryStockService.ReceivePurchaseBatchAsync</c>.
/// </summary>
public interface IPurchaseService
{
    Task<PurchaseReceiptResult> RecordAndReceivePurchaseAsync(
        PurchaseCreateRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifies after an uncertain commit outcome whether a purchase with the specified
    /// <paramref name="purchaseNumber"/> was committed and matches <paramref name="expectedRequest"/>.
    /// Returns the authoritative <see cref="PurchaseReceiptResult"/> if confirmed committed,
    /// <c>null</c> if confirmed not committed, or throws <see cref="PurchaseCommitOutcomeUncertainException"/>
    /// if verification cannot reach MySQL or finds conflicting data.
    /// </summary>
    Task<PurchaseReceiptResult?> ReconcilePurchaseSubmissionAsync(
        string purchaseNumber,
        PurchaseCreateRequest expectedRequest,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseListItem>> SearchPurchasesAsync(
        PurchaseSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<PurchaseHistorySummaryDto> GetPurchaseHistorySummaryAsync(
        PurchaseSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetFilterSuppliersAsync(
        CancellationToken cancellationToken = default);

    Task<PurchaseDetailsDto?> GetPurchaseDetailsAsync(
        uint purchaseId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseListItem>> GetSupplierPurchasesAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);
}
