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
    /// Locks the target supplier row (<c>FOR UPDATE</c>) and returns its authoritative identity and active state.
    /// </summary>
    Task<PurchaseSupplierLockInfo?> LockSupplierForUpdateAsync(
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

    /// <summary>
    /// Locks all referenced medicine rows in deterministic ascending <c>medicine_id</c> order
    /// (<c>ORDER BY medicine_id ASC FOR UPDATE</c>) to minimize deadlock risk.
    /// </summary>
    Task<IReadOnlyDictionary<uint, PurchaseMedicineLockInfo>> LockMedicinesForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        IReadOnlyList<uint> medicineIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks inside the active transaction whether a <c>medicine_batches</c> row already exists
    /// for the specified <c>(medicine_id, batch_number)</c>.
    /// </summary>
    Task<bool> ExistsMedicineBatchAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint medicineId,
        string batchNumber,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseListItem>> SearchPurchasesAsync(
        PurchaseSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Computes accurate header-level summary statistics for the specified filter criteria
    /// without joining <c>purchase_items</c>, excluding PENDING and CANCELLED from received expenditure.
    /// </summary>
    Task<PurchaseHistorySummaryDto> GetPurchaseHistorySummaryAsync(
        PurchaseSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves all suppliers (both active and historical inactive) for Purchase History filtering.
    /// </summary>
    Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetFilterSuppliersAsync(
        CancellationToken cancellationToken = default);

    Task<PurchaseDetailsDto?> GetPurchaseDetailsByIdAsync(
        uint purchaseId,
        CancellationToken cancellationToken = default);

    Task<PurchaseDetailsDto?> GetPurchaseDetailsByNumberAsync(
        string purchaseNumber,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseLineDetailsDto>> GetPurchaseItemsByPurchaseIdAsync(
        uint purchaseId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseListItem>> GetPurchasesBySupplierAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);
}
