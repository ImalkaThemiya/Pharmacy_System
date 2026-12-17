using MediCarePharmacy.Models.Purchasing;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Purchasing;

/// <summary>
/// Data-access contract for <c>purchases</c> and <c>purchase_items</c>.
/// Write methods accept an external <see cref="MySqlConnection"/> and <see cref="MySqlTransaction"/>
/// so the service layer owns the complete atomic purchase-receiving transaction boundary.
/// </summary>
public interface IPurchaseRepository
{
    Task<uint> CreatePurchaseHeaderAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        Purchase purchase,
        CancellationToken cancellationToken = default);

    Task<uint> CreatePurchaseItemAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        PurchaseItem item,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsByPurchaseNumberAsync(
        string purchaseNumber,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsByPurchaseNumberAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string purchaseNumber,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsBySupplierInvoiceNumberAsync(
        uint supplierId,
        string supplierInvoiceNumber,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks the target supplier row (<c>FOR UPDATE</c>) inside an active transaction
    /// and verifies whether <c>is_active = 1</c>.
    /// </summary>
    Task<bool> IsSupplierActiveForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint supplierId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Locks the target medicine row (<c>FOR UPDATE</c>) inside an active transaction
    /// and verifies whether <c>is_active = 1</c>.
    /// </summary>
    Task<bool> IsMedicineActiveForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint medicineId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseListItem>> SearchPurchasesAsync(
        PurchaseSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<PurchaseDetailsDto?> GetPurchaseDetailsByIdAsync(
        uint purchaseId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseLineDetailsDto>> GetPurchaseItemsByPurchaseIdAsync(
        uint purchaseId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseListItem>> GetPurchasesBySupplierAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);
}
