using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Sales.Contracts;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Shared read-only active customer lookup service for POS billing (<c>sales.customer_id</c>).
/// Returns only active registered customers (<c>is_active = 1</c>); walk-in sales leave
/// <c>sales.customer_id = NULL</c> rather than using a synthetic customer row.
/// </summary>
public sealed class CustomerLookupService : ICustomerLookupService
{
    private readonly ICustomerRepository _customerRepository;
    private readonly IAuthorizationService _authorizationService;

    public CustomerLookupService(
        ICustomerRepository customerRepository,
        IAuthorizationService? authorizationService = null)
    {
        _customerRepository = customerRepository ?? throw new ArgumentNullException(nameof(customerRepository));
        _authorizationService = authorizationService ?? AuthorizationService.Shared;
    }

    public async Task<IReadOnlyList<CustomerLookupItem>> SearchActiveCustomersAsync(
        string? searchTerm = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureLookupAuthorizedAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await _customerRepository
                .GetActiveLookupItemsAsync(searchTerm, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "customer lookup");
        }
    }

    public async Task<CustomerLookupItem?> GetActiveCustomerByIdAsync(
        uint customerId,
        CancellationToken cancellationToken = default)
    {
        await EnsureLookupAuthorizedAsync(cancellationToken).ConfigureAwait(false);

        if (customerId == 0)
        {
            return null;
        }

        try
        {
            return await _customerRepository
                .GetActiveLookupByIdAsync(customerId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "customer lookup");
        }
    }

    public async Task<CustomerLookupItem?> GetActiveCustomerByPhoneAsync(
        string phone,
        CancellationToken cancellationToken = default)
    {
        await EnsureLookupAuthorizedAsync(cancellationToken).ConfigureAwait(false);

        string? normalized = Customer.NormalizeOptionalText(phone);
        if (normalized is null)
        {
            return null;
        }

        try
        {
            return await _customerRepository
                .GetActiveLookupByPhoneAsync(normalized, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "customer lookup");
        }
    }

    private async Task EnsureLookupAuthorizedAsync(CancellationToken cancellationToken)
    {
        if (!_authorizationService.IsAuthenticated())
        {
            throw new AuthorizationDeniedException("Sign in to search customer records.");
        }

        if (_authorizationService.HasPermission(Permission.ProcessSales))
        {
            await _authorizationService
                .RequirePermissionAsync(Permission.ProcessSales, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await _authorizationService
            .RequirePermissionAsync(Permission.ManageCustomers, cancellationToken)
            .ConfigureAwait(false);
    }
}
