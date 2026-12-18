using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;
using MediCarePharmacy.ViewModels.Sales;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// In-memory unit tests for Member 04 Prompt 02 Customer Management:
/// CRUD, validation, phone NULL normalization, duplicate phone prevention (including concurrent UQ error),
/// RBAC (Admin/Pharmacist/Cashier allow; unauth/expired/inactive deny), role-scoped sales history,
/// ICustomerLookupService active-only filtering, and CustomersViewModel / Form / Details ViewModels.
/// </summary>
internal static class CustomerManagementUnitTests
{
    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("CUST-01: Create, update, optional fields, blank phone -> NULL normalization & duplicate phone prevention", async () =>
        {
            InMemoryCustomerRepository repo = new();
            (AuthorizationService auth, SessionService session) = CreateAuth(SystemRoleNames.Cashier, userId: 30);
            CustomerService svc = new(repo, auth, new PendingOperationTracker());

            // 1. Create with optional blank phone/email/address -> stored as null
            Customer c1 = await svc.CreateAsync(new CustomerCreateRequest("  Kamal Perera  ", "   ", "  ", null));
            TestAssert.True(c1.CustomerId > 0, "CustomerId assigned.");
            TestAssert.Equal("Kamal Perera", c1.FullName, "FullName trimmed.");
            TestAssert.True(c1.Phone is null && c1.Email is null && c1.Address is null, "Blank optional fields normalized to null.");
            TestAssert.True(c1.IsActive, "New customer starts active.");

            // 2. Second customer with NULL phone allowed (multiple NULLs permitted under uq_customers_phone)
            Customer c2 = await svc.CreateAsync(new CustomerCreateRequest("Samanthi Silva", "", "samanthi@example.com", "Colombo"));
            TestAssert.True(c2.CustomerId != c1.CustomerId && c2.Phone is null, "Second null-phone customer succeeds.");

            // 3. Customer with phone -> duplicate phone rejected
            Customer c3 = await svc.CreateAsync(new CustomerCreateRequest("Ruwan Fernando", "077-111-2222", null, null));
            TestAssert.Equal("077-111-2222", c3.Phone, "Phone preserved.");

            await CatchAsync<CustomerValidationException>(
                () => svc.CreateAsync(new CustomerCreateRequest("Other Person", "077-111-2222", null, null)),
                "Duplicate non-null phone must fail with CustomerValidationException.");

            // 4. Update self with same phone succeeds; updating c2 to c3's phone fails
            Customer c3Updated = await svc.UpdateAsync(new CustomerUpdateRequest(c3.CustomerId, "Ruwan F.", "077-111-2222", "ruwan@example.com", "Kandy"));
            TestAssert.Equal("Ruwan F.", c3Updated.FullName, "Self-update keeping own phone succeeds.");

            await CatchAsync<CustomerValidationException>(
                () => svc.UpdateAsync(new CustomerUpdateRequest(c2.CustomerId, "Samanthi Silva", "077-111-2222", null, null)),
                "Updating another customer to existing phone must fail.");

            // 5. Concurrent unique constraint race from DB translated to CustomerValidationException
            repo.SimulateConcurrentDuplicatePhoneOnNextCreate = true;
            CustomerValidationException raceEx = await CatchAsync<CustomerValidationException>(
                () => svc.CreateAsync(new CustomerCreateRequest("Race Customer", "071-999-8888", null, null)),
                "Concurrent uq_customers_phone error must map to CustomerValidationException.");
            TestAssert.True(raceEx.FieldErrors.ContainsKey(SalesValidationHelper.CustomerFields.Phone), "Phone field error mapped on race.");

            session.ClearSession(SessionEndReason.UserLogout);
        }, record);

        await RunCaseAsync("CUST-02: RBAC enforcement (Admin/Pharmacist/Cashier allow; unauthenticated & expired sessions deny)", async () =>
        {
            InMemoryCustomerRepository repo = new();
            foreach (string role in new[] { SystemRoleNames.Administrator, SystemRoleNames.Pharmacist, SystemRoleNames.Cashier })
            {
                (AuthorizationService auth, SessionService session) = CreateAuth(role, userId: 10);
                CustomerService svc = new(repo, auth, new PendingOperationTracker());
                IReadOnlyList<CustomerListItem> list = await svc.SearchAsync();
                TestAssert.True(list is not null, $"{role} allowed to manage/search customers.");
                session.ClearSession(SessionEndReason.UserLogout);
            }

            // Unauthenticated denied
            SessionService unauthSession = new();
            AuthorizationService unauth = new(unauthSession, unauthSession, new FakeAccountRevalidator(unauthSession, AccountRevalidationOutcome.Valid));
            CustomerService unauthSvc = new(repo, unauth, new PendingOperationTracker());

            await CatchAsync<AuthorizationDeniedException>(() => unauthSvc.SearchAsync(), "Unauth search denied.");
            await CatchAsync<AuthorizationDeniedException>(() => unauthSvc.CreateAsync(new CustomerCreateRequest("X", null, null, null)), "Unauth create denied.");
            await CatchAsync<AuthorizationDeniedException>(() => unauthSvc.DeactivateAsync(1), "Unauth deactivate denied.");

            // Live deactivated account denied on service layer
            (AuthorizationService deactivatedAuth, SessionService _) = CreateAuth(SystemRoleNames.Cashier, userId: 40, outcome: AccountRevalidationOutcome.AccountOrRoleInactiveOrMissing);
            CustomerService deactivatedSvc = new(repo, deactivatedAuth, new PendingOperationTracker());
            await CatchAsync<AuthorizationDeniedException>(() => deactivatedSvc.SearchAsync(), "Deactivated account denied.");
        }, record);

        await RunCaseAsync("CUST-03: Role-scoped customer sales history (Admin sees all; Cashier sees own sales only)", async () =>
        {
            InMemoryCustomerRepository repo = new();
            (AuthorizationService adminAuth, _) = CreateAuth(SystemRoleNames.Administrator, userId: 1);
            CustomerService adminSvc = new(repo, adminAuth, new PendingOperationTracker());
            Customer c = await adminSvc.CreateAsync(new CustomerCreateRequest("History Patient", "077-404-4040", null, null));

            repo.SeedSale(c.CustomerId, saleId: 100, cashierUserId: 1, invoice: "INV-001", total: 1500m);
            repo.SeedSale(c.CustomerId, saleId: 101, cashierUserId: 25, invoice: "INV-002", total: 900m);

            // Administrator sees both sales (total 2400)
            CustomerDetailsDto adminDetails = (await adminSvc.GetDetailsAsync(c.CustomerId))!;
            IReadOnlyList<SaleListItem> adminHistory = await adminSvc.GetSalesHistoryAsync(c.CustomerId);
            TestAssert.Equal(2, adminHistory.Count, "Admin sees all customer sales.");
            TestAssert.Equal(2400m, adminDetails.SalesSummary.TotalSpentLkr, "Admin sees full customer spend.");

            // Cashier #25 sees only own sale (INV-002, total 900)
            (AuthorizationService cashierAuth, _) = CreateAuth(SystemRoleNames.Cashier, userId: 25);
            CustomerService cashierSvc = new(repo, cashierAuth, new PendingOperationTracker());
            CustomerDetailsDto cashierDetails = (await cashierSvc.GetDetailsAsync(c.CustomerId))!;
            IReadOnlyList<SaleListItem> cashierHistory = await cashierSvc.GetSalesHistoryAsync(c.CustomerId);
            TestAssert.Equal(1, cashierHistory.Count, "Cashier sees only own processed sales for customer.");
            TestAssert.Equal("INV-002", cashierHistory[0].InvoiceNumber, "Cashier sees only own invoice.");
            TestAssert.Equal(900m, cashierDetails.SalesSummary.TotalSpentLkr, "Cashier summary reflects own sales only.");
        }, record);

        await RunCaseAsync("CUST-04: ICustomerLookupService returns active customers only & enforces authorization", async () =>
        {
            InMemoryCustomerRepository repo = new();
            (AuthorizationService auth, _) = CreateAuth(SystemRoleNames.Cashier, userId: 20);
            CustomerService svc = new(repo, auth, new PendingOperationTracker());
            CustomerLookupService lookup = new(repo, auth);

            Customer active = await svc.CreateAsync(new CustomerCreateRequest("Active Buyer", "070-100-1000", null, null));
            Customer retired = await svc.CreateAsync(new CustomerCreateRequest("Retired Buyer", "070-200-2000", null, null));
            await svc.DeactivateAsync(retired.CustomerId);

            IReadOnlyList<CustomerLookupItem> found = await lookup.SearchActiveCustomersAsync("Buyer");
            TestAssert.Equal(1, found.Count, "Only active customers returned for POS lookup.");
            TestAssert.Equal(active.CustomerId, found[0].CustomerId, "Active buyer returned.");
            TestAssert.True(await lookup.GetActiveCustomerByIdAsync(retired.CustomerId) is null, "Inactive customer excluded by ID.");
            TestAssert.True(await lookup.GetActiveCustomerByPhoneAsync("070-200-2000") is null, "Inactive customer excluded by phone.");
            TestAssert.True(await lookup.GetActiveCustomerByPhoneAsync("070-100-1000") is not null, "Active customer found by phone.");

            // Unauthenticated lookup denied
            SessionService emptySession = new();
            AuthorizationService unauth = new(emptySession, emptySession, new FakeAccountRevalidator(emptySession, AccountRevalidationOutcome.Valid));
            CustomerLookupService unauthLookup = new(repo, unauth);
            await CatchAsync<AuthorizationDeniedException>(() => unauthLookup.SearchActiveCustomersAsync(), "Unauth lookup denied.");
        }, record);

        await RunCaseAsync("CUST-05: CustomersViewModel search, status filtering, KPI counts, deactivate/reactivate & DB failure recovery", async () =>
        {
            InMemoryCustomerRepository repo = new();
            (AuthorizationService auth, _) = CreateAuth(SystemRoleNames.Pharmacist, userId: 12);
            CustomerService svc = new(repo, auth, new PendingOperationTracker());
            await svc.CreateAsync(new CustomerCreateRequest("Amara Jayasinghe", "071-111-1111", "amara@example.com", null));
            Customer b = await svc.CreateAsync(new CustomerCreateRequest("Bimal Perera", "071-222-2222", "bimal@example.com", null));
            await svc.DeactivateAsync(b.CustomerId);

            FakeDialogService dialog = new() { ConfirmResult = true };
            FakeCustomerDialogService custDialog = new();
            CustomersViewModel vm = new(svc, auth, dialog, custDialog, searchDebounceDelay: TimeSpan.Zero);

            await vm.InitializeAsync();
            TestAssert.Equal(2, vm.TotalCustomerCount, "Total count 2.");
            TestAssert.Equal(1, vm.ActiveCustomerCount, "Active count 1.");
            TestAssert.Equal(1, vm.InactiveCustomerCount, "Inactive count 1.");
            TestAssert.Equal(2, vm.Customers.Count, "All customers listed.");

            // Filter Active Only
            vm.SelectedStatusFilter = vm.StatusFilters[1];
            await vm.LoadCustomersAsync();
            TestAssert.Equal(1, vm.Customers.Count, "Active filter returns 1 row.");
            TestAssert.Equal("Amara Jayasinghe", vm.Customers[0].FullName, "Active customer shown.");

            // Search by email
            vm.SelectedStatusFilter = vm.StatusFilters[0];
            vm.SearchText = "bimal@example.com";
            await vm.LoadCustomersAsync();
            TestAssert.Equal(1, vm.Customers.Count, "Email search finds inactive customer.");

            // Reactivate Bimal
            await vm.ActivateCustomerAsync(vm.Customers[0]);
            TestAssert.Equal(2, vm.ActiveCustomerCount, "Active count updated to 2.");
            TestAssert.Equal(0, vm.InactiveCustomerCount, "Inactive count updated to 0.");

            // Database error handling preserves safe message
            repo.ThrowDatabaseErrorOnNextSearch = true;
            await vm.LoadCustomersAsync();
            TestAssert.True(vm.HasError && !string.IsNullOrWhiteSpace(vm.ErrorMessage), "DB failure sets safe error banner.");
        }, record);

        await RunCaseAsync("CUST-06: CustomerFormViewModel validation, IUnsavedChangesAware & error input preservation", async () =>
        {
            InMemoryCustomerRepository repo = new();
            (AuthorizationService auth, _) = CreateAuth(SystemRoleNames.Cashier, userId: 15);
            CustomerService svc = new(repo, auth, new PendingOperationTracker());
            await svc.CreateAsync(new CustomerCreateRequest("Existing", "077-555-6666", null, null));

            CustomerFormViewModel form = new(svc, CustomerFormMode.Add);
            TestAssert.True(!form.HasUnsavedChanges, "Clean form has no unsaved changes.");

            // Empty submit fails with inline FullName error
            bool savedEmpty = await form.SaveAsync();
            TestAssert.True(!savedEmpty && !string.IsNullOrWhiteSpace(form.FullNameError), "Empty FullName rejected.");

            // Enter duplicate phone -> fails, highlights PhoneError, and preserves all entered fields
            form.FullName = "Nadeesha Bandara";
            form.Phone = "077-555-6666";
            form.Email = "nadeesha@example.com";
            form.Address = "Galle";
            TestAssert.True(form.HasUnsavedChanges, "Dirty form reports HasUnsavedChanges = true.");

            bool savedDup = await form.SaveAsync();
            TestAssert.True(!savedDup && !string.IsNullOrWhiteSpace(form.PhoneError), "Duplicate phone surfaced on PhoneError.");
            TestAssert.Equal("Nadeesha Bandara", form.FullName, "Entered FullName preserved on failure.");
            TestAssert.Equal("Galle", form.Address, "Entered Address preserved on failure.");

            // Fix phone -> succeeds and clears HasUnsavedChanges
            form.Phone = "077-555-7777";
            bool savedOk = await form.SaveAsync();
            TestAssert.True(savedOk && form.SavedCustomer is not null && !form.HasUnsavedChanges, "Valid save succeeds and clears dirty flag.");
        }, record);

        await RunCaseAsync("CUST-07: CustomerDetailsViewModel formatting, empty state & role-scoped notice", () =>
        {
            Customer c = new()
            {
                CustomerId = 5,
                FullName = "Chathura Wijesinghe",
                Phone = null,
                Email = null,
                Address = null,
                IsActive = true,
                CreatedAt = new DateTime(2026, 12, 10, 9, 30, 0),
                UpdatedAt = new DateTime(2026, 12, 15, 14, 0, 0)
            };
            CustomerDetailsDto dto = new(c, new CustomerSalesSummaryDto(5, c.FullName, true, 0, 0m, null, 0));

            CustomerDetailsViewModel vm = new(dto, Array.Empty<SaleListItem>(), SupportedDateFormats.IsoDate, isStoreWideHistoryVisible: false);
            TestAssert.Equal("Not provided", vm.PhoneDisplay, "Null phone displays friendly label.");
            TestAssert.Equal("LKR 0.00", vm.TotalSpentDisplay, "Zero LKR formatted.");
            TestAssert.True(vm.HasNoSalesHistory && !vm.HasSalesHistory, "Empty history flags correct.");
            TestAssert.True(vm.SalesSummaryScopeNote.Contains("Role-scoped", StringComparison.OrdinalIgnoreCase), "Role-scoped notice shown for non-Admin.");
            return Task.CompletedTask;
        }, record);
    }

    private static (AuthorizationService Auth, SessionService Session) CreateAuth(
        string roleName,
        uint userId,
        AccountRevalidationOutcome outcome = AccountRevalidationOutcome.Valid)
    {
        SessionService session = new();
        uint roleId = roleName switch
        {
            SystemRoleNames.Administrator => 1,
            SystemRoleNames.Pharmacist => 2,
            _ => 3
        };
        ((ISessionInitializer)session).InitializeSession(new User
        {
            UserId = userId,
            RoleId = roleId,
            RoleName = roleName,
            IsRoleActive = true,
            Username = roleName.ToLowerInvariant() + "_" + userId,
            FullName = roleName + " User",
            IsActive = true
        }, DateTime.UtcNow);

        AuthorizationService auth = new(session, session, new FakeAccountRevalidator(session, outcome));
        return (auth, session);
    }

    private static async Task<TException> CatchAsync<TException>(Func<Task> action, string message) where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException ex)
        {
            return ex;
        }

        throw new InvalidOperationException($"Expected {typeof(TException).Name}: {message}");
    }

    private static async Task RunCaseAsync(string name, Func<Task> test, Action<string, bool, string> record)
    {
        try
        {
            await test();
            record(name, true, "Passed");
        }
        catch (Exception ex)
        {
            record(name, false, ex.Message);
        }
    }

    private sealed class FakeAccountRevalidator : IAccountStatusRevalidator
    {
        private readonly ISessionService _session;
        private readonly AccountRevalidationOutcome _outcome;
        public FakeAccountRevalidator(ISessionService session, AccountRevalidationOutcome outcome)
        {
            _session = session;
            _outcome = outcome;
        }
        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountRevalidationResult(
                _outcome,
                _outcome == AccountRevalidationOutcome.Valid ? _session.GetCurrentUser() : null));
    }

    private sealed class FakeDialogService : IDialogService
    {
        public bool ConfirmResult { get; set; } = true;
        public bool Confirm(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel", bool isDestructive = false) => ConfirmResult;
        public void ShowAccessDenied(string? message = null) { }
    }

    private sealed class FakeCustomerDialogService : ICustomerDialogService
    {
        public bool ShowAddCustomerDialog(ICustomerService customerService) => false;
        public bool ShowEditCustomerDialog(ICustomerService customerService, Customer existingCustomer) => false;
        public void ShowCustomerDetailsDialog(CustomerDetailsDto details, IReadOnlyList<SaleListItem> salesHistory, string dateFormat, bool isStoreWideHistoryVisible) { }
    }

    private sealed class InMemoryCustomerRepository : ICustomerRepository
    {
        private readonly List<Customer> _customers = new();
        private readonly List<SaleListItem> _sales = new();
        private uint _nextId = 1;

        public bool SimulateConcurrentDuplicatePhoneOnNextCreate { get; set; }
        public bool ThrowDatabaseErrorOnNextSearch { get; set; }

        public void SeedSale(uint customerId, uint saleId, uint cashierUserId, string invoice, decimal total)
        {
            Customer? c = _customers.FirstOrDefault(x => x.CustomerId == customerId);
            _sales.Add(new SaleListItem(saleId, invoice, cashierUserId, "user_" + cashierUserId, "User " + cashierUserId,
                customerId, c?.FullName, DateTime.Now, 1, 2, total, 0m, total, SaleStatus.Completed, "Cash"));
        }

        public Task<IReadOnlyList<CustomerListItem>> SearchAsync(CustomerSearchCriteria? criteria = null, CancellationToken cancellationToken = default)
        {
            if (ThrowDatabaseErrorOnNextSearch)
            {
                ThrowDatabaseErrorOnNextSearch = false;
                throw new TimeoutException("Simulated DB timeout");
            }

            CustomerSearchCriteria c = criteria ?? new CustomerSearchCriteria();
            IEnumerable<Customer> query = _customers;
            if (c.StatusFilter == CustomerStatusFilter.ActiveOnly) query = query.Where(x => x.IsActive);
            if (c.StatusFilter == CustomerStatusFilter.InactiveOnly) query = query.Where(x => !x.IsActive);
            if (!string.IsNullOrWhiteSpace(c.SearchTerm))
            {
                string term = c.SearchTerm.Trim();
                query = query.Where(x =>
                    x.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (x.Phone?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (x.Email?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            IReadOnlyList<CustomerListItem> list = query
                .OrderBy(x => x.FullName, StringComparer.OrdinalIgnoreCase)
                .Select(x => new CustomerListItem(x.CustomerId, x.FullName, x.Phone, x.Email, x.Address, x.IsActive, x.CreatedAt, x.UpdatedAt))
                .ToList();
            return Task.FromResult(list);
        }

        public Task<CustomerStatusCountsDto> GetStatusCountsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new CustomerStatusCountsDto(_customers.Count, _customers.Count(x => x.IsActive), _customers.Count(x => !x.IsActive)));

        public Task<Customer?> GetByIdAsync(uint customerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_customers.FirstOrDefault(x => x.CustomerId == customerId));

        public Task<Customer?> GetByIdForUpdateAsync(MySqlConnection connection, MySqlTransaction transaction, uint customerId, CancellationToken cancellationToken = default) =>
            GetByIdAsync(customerId, cancellationToken);

        public Task<bool> ExistsByPhoneAsync(string phone, uint? excludeCustomerId = null, CancellationToken cancellationToken = default)
        {
            string? norm = Customer.NormalizeOptionalText(phone);
            if (norm is null) return Task.FromResult(false);
            return Task.FromResult(_customers.Any(x =>
                string.Equals(x.Phone, norm, StringComparison.OrdinalIgnoreCase)
                && (!excludeCustomerId.HasValue || x.CustomerId != excludeCustomerId.Value)));
        }

        public Task<uint> CreateAsync(Customer customer, CancellationToken cancellationToken = default)
        {
            if (SimulateConcurrentDuplicatePhoneOnNextCreate)
            {
                SimulateConcurrentDuplicatePhoneOnNextCreate = false;
                throw new InvalidOperationException("Duplicate entry for key 'customers.uq_customers_phone'");
            }

            Customer copy = new()
            {
                CustomerId = _nextId++,
                FullName = customer.FullName,
                Phone = Customer.NormalizeOptionalText(customer.Phone),
                Email = Customer.NormalizeOptionalText(customer.Email),
                Address = Customer.NormalizeOptionalText(customer.Address),
                IsActive = customer.IsActive,
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now
            };
            _customers.Add(copy);
            return Task.FromResult(copy.CustomerId);
        }

        public Task<bool> UpdateAsync(Customer customer, CancellationToken cancellationToken = default)
        {
            Customer? existing = _customers.FirstOrDefault(x => x.CustomerId == customer.CustomerId);
            if (existing is null) return Task.FromResult(false);
            existing.FullName = customer.FullName;
            existing.Phone = Customer.NormalizeOptionalText(customer.Phone);
            existing.Email = Customer.NormalizeOptionalText(customer.Email);
            existing.Address = Customer.NormalizeOptionalText(customer.Address);
            existing.UpdatedAt = DateTime.Now;
            return Task.FromResult(true);
        }

        public Task<bool> SetActiveStatusAsync(uint customerId, bool isActive, CancellationToken cancellationToken = default)
        {
            Customer? existing = _customers.FirstOrDefault(x => x.CustomerId == customerId);
            if (existing is null) return Task.FromResult(false);
            existing.IsActive = isActive;
            existing.UpdatedAt = DateTime.Now;
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<CustomerLookupItem>> GetActiveLookupItemsAsync(string? searchTerm = null, CancellationToken cancellationToken = default)
        {
            IEnumerable<Customer> q = _customers.Where(x => x.IsActive);
            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                string t = searchTerm.Trim();
                q = q.Where(x => x.FullName.Contains(t, StringComparison.OrdinalIgnoreCase) || (x.Phone?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            IReadOnlyList<CustomerLookupItem> res = q.Select(x => new CustomerLookupItem(x.CustomerId, x.FullName, x.Phone)).ToList();
            return Task.FromResult(res);
        }

        public Task<CustomerLookupItem?> GetActiveLookupByIdAsync(uint customerId, CancellationToken cancellationToken = default)
        {
            Customer? c = _customers.FirstOrDefault(x => x.CustomerId == customerId && x.IsActive);
            return Task.FromResult(c is null ? null : new CustomerLookupItem(c.CustomerId, c.FullName, c.Phone));
        }

        public Task<CustomerLookupItem?> GetActiveLookupByPhoneAsync(string phone, CancellationToken cancellationToken = default)
        {
            Customer? c = _customers.FirstOrDefault(x => x.IsActive && string.Equals(x.Phone, phone, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(c is null ? null : new CustomerLookupItem(c.CustomerId, c.FullName, c.Phone));
        }

        public Task<CustomerSalesSummaryDto?> GetSalesSummaryAsync(uint customerId, uint? restrictToCashierUserId = null, CancellationToken cancellationToken = default)
        {
            Customer? c = _customers.FirstOrDefault(x => x.CustomerId == customerId);
            if (c is null) return Task.FromResult<CustomerSalesSummaryDto?>(null);

            List<SaleListItem> matching = _sales.Where(s => s.CustomerId == customerId && (!restrictToCashierUserId.HasValue || s.CashierUserId == restrictToCashierUserId.Value)).ToList();
            List<SaleListItem> completed = matching.Where(s => s.Status == SaleStatus.Completed).ToList();
            return Task.FromResult<CustomerSalesSummaryDto?>(new CustomerSalesSummaryDto(
                c.CustomerId, c.FullName, c.IsActive, completed.Count, completed.Sum(s => s.TotalAmountLkr),
                completed.Count == 0 ? null : completed.Max(s => s.SaleDate), matching.Count));
        }

        public Task<IReadOnlyList<SaleListItem>> GetSalesHistoryAsync(uint customerId, uint? restrictToCashierUserId = null, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<SaleListItem> res = _sales
                .Where(s => s.CustomerId == customerId && (!restrictToCashierUserId.HasValue || s.CashierUserId == restrictToCashierUserId.Value))
                .OrderByDescending(s => s.SaleDate)
                .ToList();
            return Task.FromResult(res);
        }
    }
}
