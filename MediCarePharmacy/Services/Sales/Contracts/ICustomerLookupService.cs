using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales.Contracts;

/// <summary>
/// Shared read-only active customer lookup contract for POS billing selection.
/// Requires <see cref="MediCarePharmacy.Models.Permission.ProcessSales"/> or
/// <see cref="MediCarePharmacy.Models.Permission.ManageCustomers"/>.
/// </summary>
public interface ICustomerLookupService
{
    Task<IReadOnlyList<CustomerLookupItem>> SearchActiveCustomersAsync(
        string? searchTerm = null,
        CancellationToken cancellationToken = default);

    Task<CustomerLookupItem?> GetActiveCustomerByIdAsync(
        uint customerId,
        CancellationToken cancellationToken = default);

    Task<CustomerLookupItem?> GetActiveCustomerByPhoneAsync(
        string phone,
        CancellationToken cancellationToken = default);
}
