using System.Windows.Input;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Contracts;
using MediCarePharmacy.ViewModels;
using MediCarePharmacy.ViewModels.Purchasing;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Non-destructive in-memory unit tests for Member 03 Prompt 02 (Supplier Management CRUD,
/// validation, RBAC, shared lookup service, and ViewModel behavior).
/// </summary>
internal static class SupplierManagementUnitTests
{
    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("SUP-01: Input validation (required, whitespace, max lengths, phone, email, Unicode, nulls)", TestInputValidationAsync, record);
        await RunCaseAsync("SUP-02: Duplicate supplier code/name prevention & self-exclusion on update", TestDuplicateAndUpdateRulesAsync, record);
        await RunCaseAsync("SUP-03: Optimistic concurrency & external removal detection on update", TestConcurrencyAndMissingSupplierAsync, record);
        await RunCaseAsync("SUP-04: RBAC authorization (Admin/Pharmacist allow, Cashier/unauth/expired/deactivated deny)", TestAuthorizationAsync, record);
        await RunCaseAsync("SUP-05: Shared ISupplierLookupService active filtering, historical reference & RBAC", TestSupplierLookupServiceAsync, record);
        await RunCaseAsync("SUP-06: SuppliersViewModel search, status filtering, summary counts, commands & error handling", TestSuppliersViewModelAsync, record);
        await RunCaseAsync("SUP-07: SupplierFormViewModel validation, failure preservation & unsaved-changes tracking", TestSupplierFormViewModelAsync, record);
        await RunCaseAsync("SUP-08: SupplierDetailsViewModel date format & purchase history LKR summary exclusions", TestSupplierDetailsViewModelAsync, record);
    }

    private static async Task TestInputValidationAsync()
    {
        InMemorySupplierRepo repo = new();
        (SupplierService service, SessionService session, _) = CreateAuthenticatedService(repo, SystemRoleNames.InventoryManager);

        // Empty / whitespace required fields
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("", "Valid Name", null, "011-234-5678", null, null)),
            "Empty supplier code must fail.");
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("   ", "Valid Name", null, "011-234-5678", null, null)),
            "Whitespace supplier code must fail.");
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("SUP-01", "   ", null, "011-234-5678", null, null)),
            "Whitespace supplier name must fail.");
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("SUP-01", "Valid Name", null, "   ", null, null)),
            "Whitespace phone number must fail.");

        // Maximum field lengths
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest(new string('A', 31), "Valid Name", null, "011-234-5678", null, null)),
            "Supplier code > 30 chars must fail.");
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("SUP-01", new string('N', 151), null, "011-234-5678", null, null)),
            "Supplier name > 150 chars must fail.");
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("SUP-01", "Valid Name", new string('C', 121), "011-234-5678", null, null)),
            "Contact person > 120 chars must fail.");
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("SUP-01", "Valid Name", null, new string('1', 26), null, null)),
            "Phone > 25 chars must fail.");
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("SUP-01", "Valid Name", null, "011-234-5678", new string('e', 140) + "@example.com", null)),
            "Email > 150 chars must fail.");
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("SUP-01", "Valid Name", null, "011-234-5678", null, new string('X', 256))),
            "Address > 255 chars must fail.");

        // Invalid phone & email formats
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("SUP-01", "Valid Name", null, "12345", null, null)),
            "Short phone number (<7 digits) must fail.");
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("SUP-01", "Valid Name", null, "011-ABC-5678", null, null)),
            "Alphabetic phone number must fail.");
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("SUP-01", "Valid Name", null, "011-234-5678", "not-an-email", null)),
            "Invalid email must fail.");

        // Valid Unicode + Sri Lankan/international phone + whitespace-to-null optional fields + trimming
        uint createdId = await service.CreateAsync(new SupplierCreateRequest(
            SupplierCode: "  SUP-UNI-01  ",
            SupplierName: "  සෙරන්ඩිබ් Pharma (Colombo) Pvt Ltd  ",
            ContactPerson: "   ",
            Phone: " +94 77 123 4567 ",
            Email: "",
            Address: "  45 Galle Road,\nColombo 03  "));

        Supplier? created = repo.Stored.FirstOrDefault(s => s.SupplierId == createdId);
        TestAssert.True(created is not null, "Created Unicode supplier must be persisted.");
        TestAssert.Equal("SUP-UNI-01", created!.SupplierCode, "Supplier code must be trimmed.");
        TestAssert.Equal("සෙරන්ඩිබ් Pharma (Colombo) Pvt Ltd", created.SupplierName, "Unicode supplier name must be preserved and trimmed.");
        TestAssert.True(created.ContactPerson is null && created.Email is null, "Blank optional fields must normalize to null.");
        TestAssert.Equal("+94 77 123 4567", created.Phone, "International/Sri Lankan phone must be accepted and trimmed.");
        TestAssert.Equal("45 Galle Road,\nColombo 03", created.Address, "Multiline address must be preserved.");
        TestAssert.True(created.IsActive, "Newly created supplier must default to active.");

        session.ClearSession(SessionEndReason.UserLogout);
    }

    private static async Task TestDuplicateAndUpdateRulesAsync()
    {
        InMemorySupplierRepo repo = new();
        (SupplierService service, SessionService session, _) = CreateAuthenticatedService(repo, SystemRoleNames.Administrator);

        uint id1 = await service.CreateAsync(new SupplierCreateRequest("SUP-001", "Alpha Medicals", "Nimal", "0112233445", "a@alpha.lk", "Colombo"));
        uint id2 = await service.CreateAsync(new SupplierCreateRequest("SUP-002", "Beta Pharma", "Kamal", "0115566778", "b@beta.lk", "Kandy"));

        // Duplicate code & duplicate name rejected on create
        SupplierValidationException dupCode = await CatchAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("sup-001", "Gamma Pharma", null, "0119988776", null, null)),
            "Duplicate supplier code must be rejected.");
        TestAssert.True(dupCode.FieldErrors.ContainsKey(nameof(Supplier.SupplierCode)), "Duplicate code error must target SupplierCode.");

        SupplierValidationException dupName = await CatchAsync<SupplierValidationException>(() => service.CreateAsync(
            new SupplierCreateRequest("SUP-003", "alpha medicals", null, "0119988776", null, null)),
            "Duplicate supplier name must be rejected.");
        TestAssert.True(dupName.FieldErrors.ContainsKey(nameof(Supplier.SupplierName)), "Duplicate name error must target SupplierName.");

        // Updating supplier without changing its own unique code/name must succeed
        Supplier current1 = (await service.GetDetailsAsync(id1))!.Supplier;
        await service.UpdateAsync(new SupplierUpdateRequest(
            id1, "SUP-001", "Alpha Medicals", "Nimal Updated", "0112233445", "a@alpha.lk", "Colombo 07", current1.UpdatedAt));

        Supplier updated1 = (await service.GetDetailsAsync(id1))!.Supplier;
        TestAssert.Equal("Nimal Updated", updated1.ContactPerson, "Updating contact person while retaining same code/name must succeed.");

        // Updating supplier 2 to supplier 1's code or name must fail
        Supplier current2 = (await service.GetDetailsAsync(id2))!.Supplier;
        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.UpdateAsync(
            new SupplierUpdateRequest(id2, "SUP-001", "Beta Pharma", null, "0115566778", null, null, current2.UpdatedAt)),
            "Updating to another supplier's code must be rejected.");

        await TestAssert.ThrowsAsync<SupplierValidationException>(() => service.UpdateAsync(
            new SupplierUpdateRequest(id2, "SUP-002", "Alpha Medicals", null, "0115566778", null, null, current2.UpdatedAt)),
            "Updating to another supplier's name must be rejected.");

        session.ClearSession(SessionEndReason.UserLogout);
    }

    private static async Task TestConcurrencyAndMissingSupplierAsync()
    {
        InMemorySupplierRepo repo = new();
        (SupplierService service, SessionService session, _) = CreateAuthenticatedService(repo, SystemRoleNames.InventoryManager);

        uint id = await service.CreateAsync(new SupplierCreateRequest("SUP-100", "Concurrent Supply", null, "0771112223", null, null));
        Supplier openedSnapshot = (await service.GetDetailsAsync(id))!.Supplier;

        // Simulate external modification after form opened
        repo.Stored.First(s => s.SupplierId == id).UpdatedAt = openedSnapshot.UpdatedAt.AddMinutes(2);

        await TestAssert.ThrowsAsync<InvalidOperationException>(() => service.UpdateAsync(
            new SupplierUpdateRequest(id, "SUP-100", "Concurrent Supply Edited", null, "0771112223", null, null, openedSnapshot.UpdatedAt)),
            "External modification must be rejected by optimistic timestamp check.");

        // Simulate external deletion/removal
        repo.Stored.Clear();
        await TestAssert.ThrowsAsync<InvalidOperationException>(() => service.UpdateAsync(
            new SupplierUpdateRequest(id, "SUP-100", "Missing Supply", null, "0771112223", null, null)),
            "Updating a missing supplier must fail clearly.");

        session.ClearSession(SessionEndReason.UserLogout);
    }

    private static async Task TestAuthorizationAsync()
    {
        InMemorySupplierRepo repo = new();
        repo.Seed(new Supplier
        {
            SupplierId = 1,
            SupplierCode = "SUP-001",
            SupplierName = "Seed Supplier",
            Phone = "011-000-0101",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });

        SessionService session = new();
        MutableRevalidator revalidator = new() { Outcome = AccountRevalidationOutcome.Valid };
        AuthorizationService auth = new(session, session, revalidator);
        SupplierService service = new(repo, auth, new PendingOperationTracker());

        // 1. Unauthenticated must deny everything
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.SearchAsync(), "Unauthenticated search must fail.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.GetDetailsAsync(1), "Unauthenticated details must fail.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.CreateAsync(new SupplierCreateRequest("S2", "Name 2", null, "0112233445", null, null)), "Unauthenticated create must fail.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.DeactivateAsync(1), "Unauthenticated deactivate must fail.");

        // 2. Cashier must be denied supplier management and purchase history
        ((ISessionInitializer)session).InitializeSession(MakeUser(30, SystemRoleNames.Cashier), DateTime.UtcNow);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.SearchAsync(), "Cashier must be denied supplier search.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.GetDetailsAsync(1), "Cashier must be denied supplier details.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.CreateAsync(new SupplierCreateRequest("S2", "Name 2", null, "0112233445", null, null)), "Cashier must be denied supplier create.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.ActivateAsync(1), "Cashier must be denied supplier activate.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.DeactivateAsync(1), "Cashier must be denied supplier deactivate.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.GetPurchaseHistoryAsync(1), "Cashier must be denied supplier purchase history.");

        // 3. Pharmacist must also be denied supplier administration and purchase history under revised 4-role policy
        ((ISessionInitializer)session).InitializeSession(MakeUser(20, SystemRoleNames.Pharmacist), DateTime.UtcNow);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.SearchAsync(), "Pharmacist must be denied supplier search.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.GetDetailsAsync(1), "Pharmacist must be denied supplier details.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.CreateAsync(new SupplierCreateRequest("S2", "Name 2", null, "0112233445", null, null)), "Pharmacist must be denied supplier create.");
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.GetPurchaseHistoryAsync(1), "Pharmacist must be denied supplier purchase history.");

        // 4. Inventory Manager allowed
        ((ISessionInitializer)session).InitializeSession(MakeUser(40, SystemRoleNames.InventoryManager), DateTime.UtcNow);
        TestAssert.Equal(1, (await service.SearchAsync()).Count, "Inventory Manager must be allowed to list suppliers.");
        TestAssert.True((await service.GetDetailsAsync(1)) is not null, "Inventory Manager must be allowed to view supplier details.");
        _ = await service.GetPurchaseHistoryAsync(1);

        // 5. Administrator allowed
        ((ISessionInitializer)session).InitializeSession(MakeUser(10, SystemRoleNames.Administrator), DateTime.UtcNow);
        TestAssert.Equal(1, (await service.SearchAsync()).Count, "Administrator must be allowed to list suppliers.");

        // 5. Deactivated account / invalid revalidation must clear session and deny
        revalidator.Outcome = AccountRevalidationOutcome.AccountOrRoleInactiveOrMissing;
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.DeactivateAsync(1), "Deactivated user must be denied.");
        TestAssert.True(!session.IsAuthenticated, "Stale session must be cleared when live revalidation detects inactive user.");

        // 6. Expired session must deny
        ((ISessionInitializer)session).InitializeSession(MakeUser(10, SystemRoleNames.Administrator), DateTime.UtcNow);
        revalidator.Outcome = AccountRevalidationOutcome.Valid;
        session.ExpireSession();
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => service.SearchAsync(), "Expired session must deny access.");
    }

    private static async Task TestSupplierLookupServiceAsync()
    {
        InMemorySupplierRepo repo = new();
        repo.Seed(new Supplier { SupplierId = 1, SupplierCode = "SUP-001", SupplierName = "Active Lanka", Phone = "0111111111", IsActive = true });
        repo.Seed(new Supplier { SupplierId = 2, SupplierCode = "SUP-002", SupplierName = "Retired Ceylon", Phone = "0112222222", IsActive = false });

        SessionService session = new();
        MutableRevalidator revalidator = new() { Outcome = AccountRevalidationOutcome.Valid };
        AuthorizationService auth = new(session, session, revalidator);
        ISupplierLookupService lookup = new SupplierLookupService(repo, auth);

        // Unauthenticated denied
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => lookup.GetActiveSuppliersAsync(), "Unauthenticated lookup must fail.");

        // Cashier has no inventory or supplier permissions -> denied
        ((ISessionInitializer)session).InitializeSession(MakeUser(30, SystemRoleNames.Cashier), DateTime.UtcNow);
        await TestAssert.ThrowsAsync<AuthorizationDeniedException>(() => lookup.GetActiveSuppliersAsync(), "Cashier must be denied supplier lookup.");

        // Pharmacist has ViewInventory, so active/historical read-only reference lookup (for Batch filters) is permitted
        ((ISessionInitializer)session).InitializeSession(MakeUser(20, SystemRoleNames.Pharmacist), DateTime.UtcNow);
        IReadOnlyList<SupplierLookupItem> activeList = await lookup.GetActiveSuppliersAsync();
        TestAssert.Equal(1, activeList.Count, "Inactive suppliers must be excluded from active lookup list.");
        TestAssert.Equal("SUP-001", activeList[0].SupplierCode, "Active supplier lookup mismatch.");

        IReadOnlyList<SupplierLookupItem> searched = await lookup.SearchActiveSuppliersAsync("Retired");
        TestAssert.Equal(0, searched.Count, "Inactive suppliers must not appear in active search results.");

        SupplierLookupItem? activeByIdForInactive = await lookup.GetActiveSupplierByIdAsync(2);
        TestAssert.True(activeByIdForInactive is null, "GetActiveSupplierByIdAsync must return null for inactive supplier.");

        SupplierLookupItem? historicalById = await lookup.GetSupplierReferenceByIdAsync(2);
        TestAssert.True(historicalById is not null && historicalById.SupplierCode == "SUP-002",
            "GetSupplierReferenceByIdAsync must preserve historical inactive supplier reference.");

        session.ClearSession(SessionEndReason.UserLogout);
    }

    private static async Task TestSuppliersViewModelAsync()
    {
        InMemorySupplierRepo repo = new();
        repo.Seed(new Supplier { SupplierId = 1, SupplierCode = "SUP-001", SupplierName = "Lanka MedTech", Phone = "0110000101", IsActive = true });
        repo.Seed(new Supplier { SupplierId = 2, SupplierCode = "SUP-002", SupplierName = "Ceylon Pharma", Phone = "0110000102", IsActive = false });

        (SupplierService service, SessionService session, AuthorizationService auth) = CreateAuthenticatedService(repo, SystemRoleNames.InventoryManager);
        FakeDialogService dialogService = new();
        FakeSupplierDialogService supplierDialogService = new();

        SuppliersViewModel vm = new(service, auth, dialogService, supplierDialogService, SettingsService.Shared, TimeSpan.Zero);
        await vm.InitializeAsync();

        TestAssert.Equal(2, vm.TotalSupplierCount, "Total supplier count mismatch.");
        TestAssert.Equal(1, vm.ActiveSupplierCount, "Active supplier count mismatch.");
        TestAssert.Equal(1, vm.InactiveSupplierCount, "Inactive supplier count mismatch.");
        TestAssert.Equal(2, vm.Suppliers.Count, "Initial All Suppliers filter should list 2 rows.");
        TestAssert.True(!vm.ViewSupplierCommand.CanExecute(null), "View must be disabled when no supplier is selected.");
        TestAssert.True(!vm.EditSupplierCommand.CanExecute(null), "Edit must be disabled when no supplier is selected.");
        TestAssert.True(!vm.DeactivateSupplierCommand.CanExecute(null), "Deactivate must be disabled when no supplier is selected.");

        // Select active supplier -> Deactivate enabled, Activate disabled
        vm.SelectedSupplier = vm.Suppliers.First(s => s.SupplierId == 1);
        TestAssert.True(vm.ViewSupplierCommand.CanExecute(null), "View should enable on selection.");
        TestAssert.True(vm.EditSupplierCommand.CanExecute(null), "Edit should enable on selection.");
        TestAssert.True(vm.DeactivateSupplierCommand.CanExecute(null), "Deactivate should enable for active supplier.");
        TestAssert.True(!vm.ActivateSupplierCommand.CanExecute(null), "Activate should be disabled for active supplier.");

        // Cancel deactivation keeps supplier active
        dialogService.ConfirmResult = false;
        await ExecuteAsyncCommand(vm, vm.DeactivateSupplierCommand, vm.SelectedSupplier);
        TestAssert.Equal(1, vm.ActiveSupplierCount, "Cancelled deactivation must keep supplier active.");

        // Confirm deactivation updates status and summary cards
        dialogService.ConfirmResult = true;
        await ExecuteAsyncCommand(vm, vm.DeactivateSupplierCommand, vm.SelectedSupplier);
        TestAssert.Equal(0, vm.ActiveSupplierCount, "Active count must drop to 0 after deactivation.");
        TestAssert.Equal(2, vm.InactiveSupplierCount, "Inactive count must increase to 2.");

        // Search + Empty state check
        vm.SearchText = "NonExistentSupplierXYZ";
        await ExecuteAsyncCommand(vm, vm.SearchCommand);
        TestAssert.Equal(0, vm.Suppliers.Count, "Non-matching search should return 0 rows.");
        TestAssert.True(vm.IsEmptyStateVisible, "Empty state should be visible.");
        TestAssert.Equal("No suppliers match your search.", vm.EmptyStateTitle, "Search empty state title mismatch.");

        // Clear filters restores list
        await ExecuteAsyncCommand(vm, vm.ClearFiltersCommand);
        TestAssert.Equal(2, vm.Suppliers.Count, "Clear filters must restore full list.");

        // Database error handling
        repo.ThrowOnNextQuery = new InvalidOperationException("Unable to reach MySQL Server.");
        await ExecuteAsyncCommand(vm, vm.RefreshCommand);
        TestAssert.True(vm.HasError && vm.Suppliers.Count == 0, "Database error must clear list and show error banner.");

        session.ClearSession(SessionEndReason.UserLogout);
    }

    private static async Task TestSupplierFormViewModelAsync()
    {
        InMemorySupplierRepo repo = new();
        (SupplierService service, SessionService session, _) = CreateAuthenticatedService(repo, SystemRoleNames.InventoryManager);

        SupplierFormViewModel addVm = new(service, SupplierFormMode.Add);
        TestAssert.Equal("Add New Supplier", addVm.PageTitle, "Add title mismatch.");
        TestAssert.True(!addVm.HasUnsavedChanges, "Fresh add form must not report unsaved changes.");

        // Submit invalid form -> stays open, shows field errors, preserves entered values
        addVm.SupplierName = "  Only Name Entered  ";
        bool? closed = null;
        addVm.RequestClose += (_, saved) => closed = saved;

        await ExecuteAsyncCommand(addVm, addVm.SaveCommand);
        TestAssert.True(closed is null, "Invalid form must stay open.");
        TestAssert.True(!string.IsNullOrWhiteSpace(addVm.SupplierCodeError), "Missing supplier code error must appear.");
        TestAssert.True(!string.IsNullOrWhiteSpace(addVm.PhoneError), "Missing phone error must appear.");
        TestAssert.Equal("  Only Name Entered  ", addVm.SupplierName, "Entered name must be preserved after validation error.");
        TestAssert.True(addVm.HasUnsavedChanges, "Modified form must track unsaved changes.");

        // Valid save closes true
        addVm.SupplierCode = "SUP-500";
        addVm.Phone = "077-555-0101";
        await ExecuteAsyncCommand(addVm, addVm.SaveCommand);
        TestAssert.True(closed == true, "Successful save must request close with true.");
        TestAssert.True(!addVm.HasUnsavedChanges, "Saved form must clear unsaved-changes flag.");

        // Edit mode preserves supplier_id and detects discard
        Supplier existing = repo.Stored.Single();
        SupplierFormViewModel editVm = new(service, SupplierFormMode.Edit, existing);
        TestAssert.Equal("Edit Supplier", editVm.PageTitle, "Edit title mismatch.");
        editVm.Phone = "011-999-8888";
        TestAssert.True(editVm.HasUnsavedChanges, "Edited form must report unsaved changes.");
        editVm.DiscardUnsavedChanges();
        TestAssert.True(!editVm.HasUnsavedChanges && editVm.Phone == existing.Phone, "DiscardUnsavedChanges must revert fields.");

        session.ClearSession(SessionEndReason.UserLogout);
    }

    private static Task TestSupplierDetailsViewModelAsync()
    {
        Supplier supplier = new()
        {
            SupplierId = 5,
            SupplierCode = "SUP-005",
            SupplierName = "Details Pharma",
            ContactPerson = null,
            Phone = "011-777-8899",
            Email = null,
            Address = "Colombo 05",
            IsActive = true,
            CreatedAt = new DateTime(2026, 10, 1, 9, 30, 0),
            UpdatedAt = new DateTime(2026, 10, 5, 14, 15, 0)
        };

        SupplierPurchaseSummaryDto summary = new(
            SupplierId: 5,
            SupplierCode: "SUP-005",
            SupplierName: "Details Pharma",
            IsActive: true,
            ReceivedPurchaseCount: 1,
            TotalExpenditureLkr: 14000.00m,
            LastPurchaseDate: new DateTime(2026, 10, 5),
            TotalPurchaseCount: 3);

        List<PurchaseListItem> history =
        [
            new(1, "PO-2026-000001", 5, "SUP-005", "Details Pharma", "INV-10", new DateTime(2026, 10, 5), 2, 100, 15000m, 1000m, 14000m, PurchaseStatus.Received, "pharm1"),
            new(2, "PO-2026-000002", 5, "SUP-005", "Details Pharma", null, new DateTime(2026, 10, 6), 1, 50, 5000m, 0m, 5000m, PurchaseStatus.Pending, "pharm1"),
            new(3, "PO-2026-000003", 5, "SUP-005", "Details Pharma", null, new DateTime(2026, 10, 7), 1, 20, 2000m, 0m, 2000m, PurchaseStatus.Cancelled, "pharm1")
        ];

        SupplierDetailsViewModel detailsVm = new(new SupplierDetailsDto(supplier, summary), history, SupportedDateFormats.DayMonthYearSlash);
        TestAssert.Equal("—", detailsVm.ContactPersonDisplay, "Null contact person should display dash.");
        TestAssert.Equal("01/10/2026 09:30", detailsVm.CreatedAtDisplay, "Configured date format must apply.");
        TestAssert.Equal(3, detailsVm.TotalPurchaseCount, "Total purchase count mismatch.");
        TestAssert.Equal(1, detailsVm.ReceivedPurchaseCount, "Received purchase count must exclude PENDING and CANCELLED.");
        TestAssert.Equal("LKR 14,000.00", detailsVm.TotalExpenditureDisplay, "Received expenditure LKR format mismatch.");
        TestAssert.True(detailsVm.HasPurchaseHistory && !detailsVm.HasNoPurchaseHistory, "Purchase history visibility mismatch.");

        SupplierDetailsViewModel emptyVm = new(
            new SupplierDetailsDto(supplier, summary with { ReceivedPurchaseCount = 0, TotalExpenditureLkr = 0m, LastPurchaseDate = null, TotalPurchaseCount = 0 }),
            Array.Empty<PurchaseListItem>());
        TestAssert.True(!emptyVm.HasPurchaseHistory && emptyVm.HasNoPurchaseHistory, "Empty purchase history state mismatch.");
        TestAssert.Equal("None", emptyVm.LastReceivedDateDisplay, "No received purchases should display None.");

        return Task.CompletedTask;
    }

    private static (SupplierService Service, SessionService Session, AuthorizationService Auth) CreateAuthenticatedService(
        InMemorySupplierRepo repo,
        string roleName)
    {
        SessionService session = new();
        ((ISessionInitializer)session).InitializeSession(MakeUser(10, roleName), DateTime.UtcNow);
        MutableRevalidator revalidator = new() { Outcome = AccountRevalidationOutcome.Valid };
        AuthorizationService auth = new(session, session, revalidator);
        SupplierService service = new(repo, auth, new PendingOperationTracker());
        return (service, session, auth);
    }

    private static User MakeUser(uint userId, string roleName) => new()
    {
        UserId = userId,
        RoleId = 1,
        RoleName = roleName,
        IsRoleActive = true,
        Username = $"user_{userId}",
        FullName = $"Test {roleName}",
        IsActive = true
    };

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

    private static async Task ExecuteAsyncCommand(BaseViewModel viewModel, ICommand command, object? parameter = null)
    {
        command.Execute(parameter);
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        await Task.Delay(25).ConfigureAwait(false);
        while (viewModel.IsBusy && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }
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

    private sealed class MutableRevalidator : IAccountStatusRevalidator
    {
        public AccountRevalidationOutcome Outcome { get; set; } = AccountRevalidationOutcome.Valid;

        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Outcome == AccountRevalidationOutcome.Valid
                ? new AccountRevalidationResult(AccountRevalidationOutcome.Valid, MakeUser(userId, SystemRoleNames.Administrator))
                : new AccountRevalidationResult(Outcome));
        }
    }

    private sealed class FakeDialogService : IDialogService
    {
        public bool ConfirmResult { get; set; } = true;

        public bool Confirm(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel", bool isDestructive = false) => ConfirmResult;

        public void ShowAccessDenied(string? message = null) { }
    }

    private sealed class FakeSupplierDialogService : ISupplierDialogService
    {
        public bool ShowAddSupplierDialog(ISupplierService supplierService) => false;
        public bool ShowEditSupplierDialog(ISupplierService supplierService, Supplier existingSupplier) => false;
        public void ShowSupplierDetailsDialog(SupplierDetailsDto details, IReadOnlyList<PurchaseListItem> purchaseHistory, string dateFormat, Func<uint, Task>? onViewPurchaseDetails = null) { }
    }

    private sealed class InMemorySupplierRepo : ISupplierRepository
    {
        private uint _nextId = 1;
        public List<Supplier> Stored { get; } = new();
        public Exception? ThrowOnNextQuery { get; set; }

        public void Seed(Supplier supplier)
        {
            if (supplier.SupplierId == 0) supplier.SupplierId = _nextId++;
            else _nextId = Math.Max(_nextId, supplier.SupplierId + 1);
            Stored.Add(supplier);
        }

        private void CheckThrow()
        {
            if (ThrowOnNextQuery is not null)
            {
                Exception ex = ThrowOnNextQuery;
                ThrowOnNextQuery = null;
                throw ex;
            }
        }

        public Task<IReadOnlyList<SupplierListItem>> SearchAsync(SupplierSearchCriteria? criteria = null, CancellationToken cancellationToken = default)
        {
            CheckThrow();
            SupplierSearchCriteria c = criteria ?? new SupplierSearchCriteria();
            IEnumerable<Supplier> q = Stored;
            if (c.StatusFilter == SupplierStatusFilter.ActiveOnly) q = q.Where(s => s.IsActive);
            else if (c.StatusFilter == SupplierStatusFilter.InactiveOnly) q = q.Where(s => !s.IsActive);

            if (!string.IsNullOrWhiteSpace(c.SearchText))
            {
                string term = c.SearchText.Trim();
                q = q.Where(s =>
                    s.SupplierCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    s.SupplierName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (s.ContactPerson?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    s.Phone.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (s.Email?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            IReadOnlyList<SupplierListItem> result = q
                .OrderBy(s => s.SupplierName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.SupplierId)
                .Select(s => new SupplierListItem(s.SupplierId, s.SupplierCode, s.SupplierName, s.ContactPerson, s.Phone, s.Email, s.IsActive, s.UpdatedAt))
                .ToList();
            return Task.FromResult(result);
        }

        public Task<Supplier?> GetByIdAsync(uint supplierId, CancellationToken cancellationToken = default)
        {
            CheckThrow();
            Supplier? s = Stored.FirstOrDefault(x => x.SupplierId == supplierId);
            return Task.FromResult(s is null ? null : CloneSupplier(s));
        }

        private static Supplier CloneSupplier(Supplier s) => new()
        {
            SupplierId = s.SupplierId,
            SupplierCode = s.SupplierCode,
            SupplierName = s.SupplierName,
            ContactPerson = s.ContactPerson,
            Phone = s.Phone,
            Email = s.Email,
            Address = s.Address,
            IsActive = s.IsActive,
            CreatedAt = s.CreatedAt,
            UpdatedAt = s.UpdatedAt
        };

        public Task<Supplier?> GetByIdForUpdateAsync(MySqlConnection connection, MySqlTransaction transaction, uint supplierId, CancellationToken cancellationToken = default)
            => GetByIdAsync(supplierId, cancellationToken);

        public Task<bool> ExistsByCodeAsync(string supplierCode, uint? excludeSupplierId = null, CancellationToken cancellationToken = default)
            => Task.FromResult(Stored.Any(s => string.Equals(s.SupplierCode, supplierCode.Trim(), StringComparison.OrdinalIgnoreCase) && s.SupplierId != excludeSupplierId));

        public Task<bool> ExistsByNameAsync(string supplierName, uint? excludeSupplierId = null, CancellationToken cancellationToken = default)
            => Task.FromResult(Stored.Any(s => string.Equals(s.SupplierName, supplierName.Trim(), StringComparison.OrdinalIgnoreCase) && s.SupplierId != excludeSupplierId));

        public Task<uint> CreateAsync(Supplier supplier, CancellationToken cancellationToken = default)
        {
            supplier.SupplierId = _nextId++;
            supplier.CreatedAt = DateTime.UtcNow;
            supplier.UpdatedAt = DateTime.UtcNow;
            Stored.Add(supplier);
            return Task.FromResult(supplier.SupplierId);
        }

        public Task<uint> CreateAsync(MySqlConnection connection, MySqlTransaction transaction, Supplier supplier, CancellationToken cancellationToken = default)
            => CreateAsync(supplier, cancellationToken);

        public Task UpdateAsync(Supplier supplier, CancellationToken cancellationToken = default)
        {
            Supplier? existing = Stored.FirstOrDefault(s => s.SupplierId == supplier.SupplierId);
            if (existing is null) throw new InvalidOperationException("Not found.");
            existing.SupplierCode = supplier.SupplierCode;
            existing.SupplierName = supplier.SupplierName;
            existing.ContactPerson = supplier.ContactPerson;
            existing.Phone = supplier.Phone;
            existing.Email = supplier.Email;
            existing.Address = supplier.Address;
            existing.UpdatedAt = DateTime.UtcNow;
            return Task.CompletedTask;
        }

        public Task UpdateAsync(MySqlConnection connection, MySqlTransaction transaction, Supplier supplier, CancellationToken cancellationToken = default)
            => UpdateAsync(supplier, cancellationToken);

        public Task SetActiveStatusAsync(uint supplierId, bool isActive, CancellationToken cancellationToken = default)
        {
            Supplier? existing = Stored.FirstOrDefault(s => s.SupplierId == supplierId);
            if (existing is null) throw new InvalidOperationException("Not found.");
            existing.IsActive = isActive;
            existing.UpdatedAt = DateTime.UtcNow;
            return Task.CompletedTask;
        }

        public Task SetActiveStatusAsync(MySqlConnection connection, MySqlTransaction transaction, uint supplierId, bool isActive, CancellationToken cancellationToken = default)
            => SetActiveStatusAsync(supplierId, isActive, cancellationToken);

        public Task<IReadOnlyList<SupplierLookupItem>> GetActiveLookupItemsAsync(string? searchTerm = null, CancellationToken cancellationToken = default)
        {
            IEnumerable<Supplier> q = Stored.Where(s => s.IsActive);
            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                string term = searchTerm.Trim();
                q = q.Where(s => s.SupplierCode.Contains(term, StringComparison.OrdinalIgnoreCase) || s.SupplierName.Contains(term, StringComparison.OrdinalIgnoreCase));
            }
            IReadOnlyList<SupplierLookupItem> result = q
                .OrderBy(s => s.SupplierName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.SupplierId)
                .Select(s => new SupplierLookupItem(s.SupplierId, s.SupplierCode, s.SupplierName))
                .ToList();
            return Task.FromResult(result);
        }

        public Task<SupplierLookupItem?> GetLookupByIdAsync(uint supplierId, CancellationToken cancellationToken = default)
        {
            Supplier? s = Stored.FirstOrDefault(x => x.SupplierId == supplierId);
            return Task.FromResult(s is null ? null : new SupplierLookupItem(s.SupplierId, s.SupplierCode, s.SupplierName));
        }

        public Task<SupplierPurchaseSummaryDto?> GetPurchaseSummaryAsync(uint supplierId, CancellationToken cancellationToken = default)
        {
            Supplier? s = Stored.FirstOrDefault(x => x.SupplierId == supplierId);
            return Task.FromResult(s is null ? null : new SupplierPurchaseSummaryDto(s.SupplierId, s.SupplierCode, s.SupplierName, s.IsActive, 0, 0m, null, 0));
        }

        public Task<SupplierSummaryStatisticsDto> GetSummaryStatisticsAsync(CancellationToken cancellationToken = default)
        {
            CheckThrow();
            return Task.FromResult(new SupplierSummaryStatisticsDto(
                Stored.Count,
                Stored.Count(s => s.IsActive),
                Stored.Count(s => !s.IsActive)));
        }

        public Task<IReadOnlyList<PurchaseListItem>> GetPurchaseHistoryAsync(uint supplierId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<PurchaseListItem>>(Array.Empty<PurchaseListItem>());
    }
}
