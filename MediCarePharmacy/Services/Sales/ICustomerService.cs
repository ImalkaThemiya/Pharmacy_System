using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Business-service contract for Member 04 Customer Management.
/// All operations enforce <see cref="MediCarePharmacy.Models.Permission.ManageCustomers"/>
/// via Member 01's <c>IAuthorizationService</c>.
/// </summary>
public interface ICustomerService
{
    Task<IReadOnlyList<CustomerListItem>> SearchAsync(
        CustomerSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default);

    Task<CustomerDetailsDto?> GetDetailsAsync(
        uint customerId,
        CancellationToken cancellationToken = default);

    Task<Customer> CreateAsync(
        CustomerCreateRequest request,
        CancellationToken cancellationToken = default);

    Task<Customer> UpdateAsync(
        CustomerUpdateRequest request,
        CancellationToken cancellationToken = default);

    Task ActivateAsync(
        uint customerId,
        CancellationToken cancellationToken = default);

    Task DeactivateAsync(
        uint customerId,
        CancellationToken cancellationToken = default);
}
