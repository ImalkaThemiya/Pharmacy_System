using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Business-logic service for Customer Management enforcing <see cref="Permission.ManageCustomers"/>
/// with live account revalidation, input validation, blank-phone NULL normalization,
/// duplicate non-null phone detection, concurrent unique-constraint translation,
/// soft activation/deactivation, and role-scoped customer sales history retrieval.
/// </summary>
public sealed class CustomerService : ICustomerService
{
    private readonly ICustomerRepository _customerRepository;
    private readonly IAuthorizationService _authorizationService;
    private readonly IPendingOperationTracker _operationTracker;

    public CustomerService(
        ICustomerRepository customerRepository,
        IAuthorizationService? authorizationService = null,
        IPendingOperationTracker? operationTracker = null)
    {
        _customerRepository = customerRepository ?? throw new ArgumentNullException(nameof(customerRepository));
        _authorizationService = authorizationService ?? AuthorizationService.Shared;
        _operationTracker = operationTracker ?? PendingOperationTracker.Shared;
    }

    public async Task<IReadOnlyList<CustomerListItem>> SearchAsync(
        CustomerSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManageCustomers, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _customerRepository
                .SearchAsync(criteria, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "customer");
        }
    }

    public async Task<CustomerStatusCountsDto> GetStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManageCustomers, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _customerRepository
                .GetStatusCountsAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "customer");
        }
    }

    public async Task<CustomerDetailsDto?> GetDetailsAsync(
        uint customerId,
        CancellationToken cancellationToken = default)
    {
        uint actorUserId = await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ManageCustomers, cancellationToken)
            .ConfigureAwait(false);

        if (customerId == 0)
        {
            return null;
        }

        bool canViewAllSales = _authorizationService.HasPermission(Permission.ViewFinancialReports);
        bool canViewOwnSales = canViewAllSales || _authorizationService.HasPermission(Permission.ProcessSales);
        uint? cashierScope = canViewAllSales ? null : actorUserId;

        try
        {
            Customer? customer = await _customerRepository
                .GetByIdAsync(customerId, cancellationToken)
                .ConfigureAwait(false);

            if (customer is null)
            {
                return null;
            }

            CustomerSalesSummaryDto summary = canViewOwnSales
                ? (await _customerRepository
                    .GetSalesSummaryAsync(customerId, cashierScope, cancellationToken)
                    .ConfigureAwait(false)
                    ?? CreateEmptySummary(customer))
                : CreateEmptySummary(customer);

            return new CustomerDetailsDto(customer, summary);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "customer");
        }
    }

    public async Task<IReadOnlyList<SaleListItem>> GetSalesHistoryAsync(
        uint customerId,
        CancellationToken cancellationToken = default)
    {
        uint actorUserId = await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ManageCustomers, cancellationToken)
            .ConfigureAwait(false);

        if (customerId == 0)
        {
            return Array.Empty<SaleListItem>();
        }

        bool canViewAllSales = _authorizationService.HasPermission(Permission.ViewFinancialReports);
        if (!canViewAllSales && !_authorizationService.HasPermission(Permission.ProcessSales))
        {
            return Array.Empty<SaleListItem>();
        }

        uint? cashierScope = canViewAllSales ? null : actorUserId;

        try
        {
            return await _customerRepository
                .GetSalesHistoryAsync(customerId, cashierScope, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "customer sales history");
        }
    }

    public async Task<Customer> CreateAsync(
        CustomerCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ManageCustomers, cancellationToken)
            .ConfigureAwait(false);

        SalesValidationResult validation = SalesValidationHelper.ValidateCustomer(
            request.FullName,
            request.Phone,
            request.Email,
            request.Address,
            out CustomerCreateRequest? normalized);

        if (!validation.IsValid || normalized is null)
        {
            throw new CustomerValidationException(
                validation.FieldErrors.Values.First(),
                validation.FieldErrors);
        }

        using IDisposable pendingOp = _operationTracker.BeginOperation("Create Customer");

        try
        {
            if (normalized.Phone is not null)
            {
                bool phoneExists = await _customerRepository
                    .ExistsByPhoneAsync(normalized.Phone, excludeCustomerId: null, cancellationToken)
                    .ConfigureAwait(false);

                if (phoneExists)
                {
                    throw CreateDuplicatePhoneException();
                }
            }

            Customer entity = new()
            {
                FullName = normalized.FullName,
                Phone = normalized.Phone,
                Email = normalized.Email,
                Address = normalized.Address,
                IsActive = true
            };

            uint newId = await _customerRepository
                .CreateAsync(entity, cancellationToken)
                .ConfigureAwait(false);

            Customer? created = await _customerRepository
                .GetByIdAsync(newId, cancellationToken)
                .ConfigureAwait(false);

            if (created is not null)
            {
                return created;
            }

            entity.CustomerId = newId;
            return entity;
        }
        catch (CustomerValidationException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            Exception translated = SalesExceptionHelper.TranslateException(ex, "customer");
            if (IsDuplicatePhoneConflict(ex, translated))
            {
                throw CreateDuplicatePhoneException(translated);
            }

            throw translated;
        }
    }

    public async Task<Customer> UpdateAsync(
        CustomerUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ManageCustomers, cancellationToken)
            .ConfigureAwait(false);

        SalesValidationResult validation = SalesValidationHelper.ValidateCustomerUpdate(
            request.CustomerId,
            request.FullName,
            request.Phone,
            request.Email,
            request.Address,
            out CustomerUpdateRequest? normalized);

        if (!validation.IsValid || normalized is null)
        {
            throw new CustomerValidationException(
                validation.FieldErrors.Values.First(),
                validation.FieldErrors);
        }

        using IDisposable pendingOp = _operationTracker.BeginOperation("Update Customer");

        try
        {
            Customer? existing = await _customerRepository
                .GetByIdAsync(normalized.CustomerId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                throw new InvalidOperationException("This customer record no longer exists. Refresh the list and try again.");
            }

            if (normalized.Phone is not null)
            {
                bool phoneExists = await _customerRepository
                    .ExistsByPhoneAsync(normalized.Phone, excludeCustomerId: normalized.CustomerId, cancellationToken)
                    .ConfigureAwait(false);

                if (phoneExists)
                {
                    throw CreateDuplicatePhoneException();
                }
            }

            Customer updatedEntity = new()
            {
                CustomerId = normalized.CustomerId,
                FullName = normalized.FullName,
                Phone = normalized.Phone,
                Email = normalized.Email,
                Address = normalized.Address,
                IsActive = existing.IsActive
            };

            bool updated = await _customerRepository
                .UpdateAsync(updatedEntity, cancellationToken)
                .ConfigureAwait(false);

            if (!updated)
            {
                throw new InvalidOperationException("Customer could not be updated because the record was removed concurrently.");
            }

            return await _customerRepository
                .GetByIdAsync(normalized.CustomerId, cancellationToken)
                .ConfigureAwait(false)
                ?? updatedEntity;
        }
        catch (CustomerValidationException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            Exception translated = SalesExceptionHelper.TranslateException(ex, "customer");
            if (IsDuplicatePhoneConflict(ex, translated))
            {
                throw CreateDuplicatePhoneException(translated);
            }

            throw translated;
        }
    }

    public Task ActivateAsync(uint customerId, CancellationToken cancellationToken = default) =>
        SetActiveStatusAsync(customerId, isActive: true, cancellationToken);

    public Task DeactivateAsync(uint customerId, CancellationToken cancellationToken = default) =>
        SetActiveStatusAsync(customerId, isActive: false, cancellationToken);

    private async Task SetActiveStatusAsync(uint customerId, bool isActive, CancellationToken cancellationToken)
    {
        await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ManageCustomers, cancellationToken)
            .ConfigureAwait(false);

        if (customerId == 0)
        {
            throw new InvalidOperationException("A valid customer ID is required.");
        }

        using IDisposable pendingOp = _operationTracker.BeginOperation(isActive ? "Activate Customer" : "Deactivate Customer");

        try
        {
            Customer? existing = await _customerRepository
                .GetByIdAsync(customerId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                throw new InvalidOperationException("This customer record was not found. Refresh the customer list.");
            }

            if (existing.IsActive == isActive)
            {
                return;
            }

            bool changed = await _customerRepository
                .SetActiveStatusAsync(customerId, isActive, cancellationToken)
                .ConfigureAwait(false);

            if (!changed)
            {
                throw new InvalidOperationException("Unable to update customer status. Please refresh and try again.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "customer");
        }
    }

    private static CustomerSalesSummaryDto CreateEmptySummary(Customer customer) =>
        new(
            CustomerId: customer.CustomerId,
            FullName: customer.FullName,
            IsActive: customer.IsActive,
            CompletedSaleCount: 0,
            TotalSpentLkr: 0m,
            LastSaleDate: null,
            TotalSaleCount: 0);

    private static CustomerValidationException CreateDuplicatePhoneException(Exception? inner = null)
    {
        const string msg = "A customer with this phone number already exists.";
        return new CustomerValidationException(
            msg,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [SalesValidationHelper.CustomerFields.Phone] = msg
            },
            inner);
    }

    private static bool IsDuplicatePhoneConflict(Exception raw, Exception translated) =>
        raw.Message.Contains("uq_customers_phone", StringComparison.OrdinalIgnoreCase)
        || translated.Message.Contains("phone number already exists", StringComparison.OrdinalIgnoreCase);
}
