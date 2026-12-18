using MediCarePharmacy.Models.Purchasing;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Purchasing;

/// <summary>
/// Data-access contract for the <c>suppliers</c> master table in <c>medicare_pharmacy</c>.
/// Supports read queries, soft deactivation (never physical deletion), and transaction-bound
/// overloads sharing an external <see cref="MySqlConnection"/> and <see cref="MySqlTransaction"/>.
/// </summary>
public interface ISupplierRepository
{
    Task<IReadOnlyList<SupplierListItem>> SearchAsync(
        SupplierSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<Supplier?> GetByIdAsync(uint supplierId, CancellationToken cancellationToken = default);

    Task<Supplier?> GetByIdForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint supplierId,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsByCodeAsync(
        string supplierCode,
        uint? excludeSupplierId = null,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsByNameAsync(
        string supplierName,
        uint? excludeSupplierId = null,
        CancellationToken cancellationToken = default);

    Task<uint> CreateAsync(Supplier supplier, CancellationToken cancellationToken = default);

    Task<uint> CreateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        Supplier supplier,
        CancellationToken cancellationToken = default);

    Task UpdateAsync(Supplier supplier, CancellationToken cancellationToken = default);

    Task UpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        Supplier supplier,
        CancellationToken cancellationToken = default);

    Task SetActiveStatusAsync(uint supplierId, bool isActive, CancellationToken cancellationToken = default);

    Task SetActiveStatusAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint supplierId,
        bool isActive,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SupplierLookupItem>> GetActiveLookupItemsAsync(
        string? searchTerm = null,
        CancellationToken cancellationToken = default);

    Task<SupplierLookupItem?> GetLookupByIdAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);

    Task<SupplierPurchaseSummaryDto?> GetPurchaseSummaryAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);

    Task<SupplierSummaryStatisticsDto> GetSummaryStatisticsAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseListItem>> GetPurchaseHistoryAsync(
        uint supplierId,
        CancellationToken cancellationToken = default);
}
