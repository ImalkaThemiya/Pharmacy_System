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

    Task<IReadOnlyList<PurchaseListItem>> SearchPurchasesAsync(
        PurchaseSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<PurchaseDetailsDto?> GetPurchaseDetailsAsync(
        uint purchaseId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseListItem>> GetSupplierPurchasesAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);
}
