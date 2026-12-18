using MediCarePharmacy.Models.Sales;
using MySqlConnector;

namespace MediCarePharmacy.Repositories.Sales;

/// <summary>
/// Aggregate counts of all customers regardless of active search filters.
/// </summary>
public sealed record CustomerStatusCountsDto(
    int TotalCount,
    int ActiveCount,
    int InactiveCount);

/// <summary>
/// Data-access contract for the <c>customers</c> table owned by Member 04.
/// Must never be called directly from ViewModels; all access is mediated by <c>ICustomerService</c>
/// or <c>ICustomerLookupService</c> with service-level RBAC enforcement.
/// </summary>
public interface ICustomerRepository
{
    Task<IReadOnlyList<CustomerListItem>> SearchAsync(
        CustomerSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<CustomerStatusCountsDto> GetStatusCountsAsync(
        CancellationToken cancellationToken = default);

    Task<Customer?> GetByIdAsync(
        uint customerId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transactional row lock (<c>SELECT ... FOR UPDATE</c>) used inside sale checkout
    /// to guarantee a selected customer remains active until commit.
    /// </summary>
    Task<Customer?> GetByIdForUpdateAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        uint customerId,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsByPhoneAsync(
        string phone,
        uint? excludeCustomerId = null,
        CancellationToken cancellationToken = default);

    Task<uint> CreateAsync(
        Customer customer,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(
        Customer customer,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Soft activation/deactivation (<c>is_active = 1 / 0</c>). Physical deletion is disallowed
    /// to preserve referential integrity with historical <c>sales</c>.
    /// </summary>
    Task<bool> SetActiveStatusAsync(
        uint customerId,
        bool isActive,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CustomerLookupItem>> GetActiveLookupItemsAsync(
        string? searchTerm = null,
        CancellationToken cancellationToken = default);

    Task<CustomerLookupItem?> GetActiveLookupByIdAsync(
        uint customerId,
        CancellationToken cancellationToken = default);

    Task<CustomerLookupItem?> GetActiveLookupByPhoneAsync(
        string phone,
        CancellationToken cancellationToken = default);

    Task<CustomerSalesSummaryDto?> GetSalesSummaryAsync(
        uint customerId,
        uint? restrictToCashierUserId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SaleListItem>> GetSalesHistoryAsync(
        uint customerId,
        uint? restrictToCashierUserId = null,
        CancellationToken cancellationToken = default);
}
