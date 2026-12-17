using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Auth;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// Non-destructive in-memory unit tests for Member 03 Prompt 01 architectural foundations.
/// </summary>
internal static class PurchasingFoundationUnitTests
{
    public static async Task RunAllAsync(Action<string, bool, string> record)
    {
        await RunCaseAsync("PURCH-01: PurchaseStatus mapping round-trip & invalid rejection", TestPurchaseStatusMappingAsync, record);
        await RunCaseAsync("PURCH-02: Nullable model properties & default values", TestModelNullabilityAndDefaultsAsync, record);
        await RunCaseAsync("PURCH-03: Purchasing DTO contracts & security boundaries", TestDtoContractsAsync, record);
        await RunCaseAsync("PURCH-04: PurchasingSessionAuthorizationAdapter RBAC & session lifecycle", TestAuthorizationAdapterAsync, record);
        await RunCaseAsync("PURCH-05: PurchasingExceptionHelper translation & exception preservation", TestExceptionHelperAsync, record);
    }

    private static Task TestPurchaseStatusMappingAsync()
    {
        foreach (PurchaseStatus status in Enum.GetValues<PurchaseStatus>())
        {
            string dbValue = status.ToDbValue();
            TestAssert.Equal(status, PurchaseStatusMapper.Parse(dbValue), $"Round-trip failed for {status}.");
            TestAssert.True(PurchaseStatusMapper.TryParse(dbValue.ToLowerInvariant(), out PurchaseStatus parsed) && parsed == status,
                $"Case-insensitive TryParse failed for {dbValue}.");
            TestAssert.True(!string.IsNullOrWhiteSpace(status.ToDisplayLabel()), $"Display label missing for {status}.");
        }

        TestAssert.Equal("PENDING", PurchaseStatus.Pending.ToDbValue(), "Pending DB literal mismatch.");
        TestAssert.Equal("RECEIVED", PurchaseStatus.Received.ToDbValue(), "Received DB literal mismatch.");
        TestAssert.Equal("CANCELLED", PurchaseStatus.Cancelled.ToDbValue(), "Cancelled DB literal mismatch.");
        TestAssert.True(!PurchaseStatusMapper.TryParse("VOIDED", out _), "Unsupported status must fail TryParse.");

        bool threw = false;
        try
        {
            _ = PurchaseStatusMapper.Parse("UNKNOWN_STATUS");
        }
        catch (ArgumentOutOfRangeException)
        {
            threw = true;
        }

        TestAssert.True(threw, "Parse must throw ArgumentOutOfRangeException for unknown status.");
        return Task.CompletedTask;
    }

    private static Task TestModelNullabilityAndDefaultsAsync()
    {
        Supplier supplier = new()
        {
            SupplierId = 1,
            SupplierCode = "SUP-001",
            SupplierName = "Lanka MedTech",
            Phone = "011-000-0101",
            ContactPerson = null,
            Email = null,
            Address = null
        };

        TestAssert.True(supplier.IsActive, "Supplier should default to active.");
        TestAssert.True(supplier.ContactPerson is null && supplier.Email is null && supplier.Address is null,
            "Supplier optional fields must support null.");

        Purchase purchase = new()
        {
            PurchaseId = 10,
            PurchaseNumber = "PO-2026-000001",
            SupplierId = 1,
            RecordedByUserId = 5,
            SupplierInvoiceNumber = null,
            Notes = null,
            SubtotalAmount = 1500.50m,
            DiscountAmount = 100.50m,
            TotalAmount = 1400.00m
        };

        TestAssert.Equal(PurchaseStatus.Received, purchase.Status, "Purchase should default to Received.");
        TestAssert.True(purchase.SupplierInvoiceNumber is null && purchase.Notes is null,
            "Purchase optional fields must support null.");
        TestAssert.Equal(1400.00m, purchase.TotalAmount, "Purchase decimal total mismatch.");

        PurchaseItem item = new()
        {
            PurchaseItemId = 20,
            PurchaseId = 10,
            MedicineId = 2,
            BatchNumber = "PCM-2026-A1",
            ManufactureDate = null,
            ExpiryDate = DateOnly.FromDateTime(DateTime.Today.AddDays(180)),
            Quantity = 100,
            UnitPurchasePrice = 15.00m,
            UnitSellingPrice = 22.50m,
            LineTotal = 1500.00m
        };

        TestAssert.True(item.ManufactureDate is null, "PurchaseItem.ManufactureDate must support null.");
        TestAssert.Equal(1500.00m, item.LineTotal, "PurchaseItem decimal line total mismatch.");
        return Task.CompletedTask;
    }

    private static Task TestDtoContractsAsync()
    {
        // SupplierLookupItem must expose only ID, Code, and Name (no phone/email/address)
        string[] lookupPropertyNames = typeof(SupplierLookupItem)
            .GetProperties()
            .Select(p => p.Name)
            .ToArray();
        TestAssert.True(!lookupPropertyNames.Contains(nameof(Supplier.Phone))
                        && !lookupPropertyNames.Contains(nameof(Supplier.Email))
                        && !lookupPropertyNames.Contains(nameof(Supplier.Address)),
            "SupplierLookupItem must not expose unnecessary contact details.");

        // PurchaseCreateRequest must support multiple items and must NOT accept RecordedByUserId from callers
        string[] createPropNames = typeof(PurchaseCreateRequest)
            .GetProperties()
            .Select(p => p.Name)
            .ToArray();
        TestAssert.True(!createPropNames.Contains("RecordedByUserId") && !createPropNames.Contains("UserId"),
            "PurchaseCreateRequest must never accept caller-supplied operator ID.");

        PurchaseCreateRequest request = new(
            SupplierId: 1,
            SupplierInvoiceNumber: "INV-99",
            PurchaseDate: DateTime.Now,
            DiscountAmount: 50.00m,
            Notes: "Batch intake",
            Items:
            [
                new PurchaseLineRequest(1, "B-01", null, DateOnly.FromDateTime(DateTime.Today.AddDays(120)), 10, 25.00m, 35.00m),
                new PurchaseLineRequest(2, "B-02", DateOnly.FromDateTime(DateTime.Today.AddDays(-10)), DateOnly.FromDateTime(DateTime.Today.AddDays(240)), 5, 100.00m, 140.00m)
            ]);
        TestAssert.Equal(2, request.Items.Count, "PurchaseCreateRequest must support multiple line items.");

        PurchaseExpenditureSummary summary = new(2, 4, 150, 5000.00m, 250.00m, 4750.00m);
        TestAssert.Equal(summary.GrossLineExpenditureLkr - summary.TotalDiscountsLkr, summary.NetPurchaseExpenditureLkr,
            "Expenditure summary net calculation mismatch.");

        return Task.CompletedTask;
    }

    private static async Task TestAuthorizationAdapterAsync()
    {
        SessionService sessionService = new();
        IAuthorizationService authService = new AuthorizationService(
            sessionService,
            sessionService,
            new StubRevalidator());
        PurchasingSessionAuthorizationAdapter adapter = new(authService, sessionService);

        // 1. Unauthenticated state must deny everything
        TestAssert.True(!adapter.IsAuthenticated, "Unauthenticated adapter must report IsAuthenticated=false.");
        TestAssert.True(adapter.CurrentUserId is null, "Unauthenticated adapter must have null CurrentUserId.");
        TestAssert.True(adapter.CurrentRoleName is null, "Unauthenticated adapter must have null CurrentRoleName.");
        TestAssert.True(!adapter.CanManageMedicines, "Unauthenticated adapter must deny CanManageMedicines.");

        // 2. InventoryStockService must reject unauthorized calls when adapter reports unauthenticated
        DatabaseConnection db = new();
        InventoryStockService stockService = new(
            db,
            new MedicineBatchRepository(db),
            new StockMovementRepository(db),
            adapter);

        await TestAssert.ThrowsAsync<UnauthorizedAccessException>(
            () => stockService.AdjustStockAsync(new StockAdjustmentRequest(1, StockMovementType.AdjustmentOut, 1, null, "Test")),
            "Unauthenticated adapter must cause InventoryStockService to throw UnauthorizedAccessException.");

        // 3. Cashier session: authenticated, but denied CanManageMedicines
        ((ISessionInitializer)sessionService).InitializeSession(new User
        {
            UserId = 30,
            RoleId = 3,
            RoleName = SystemRoleNames.Cashier,
            IsRoleActive = true,
            Username = "cashier_test",
            FullName = "Cashier Test",
            IsActive = true
        }, DateTime.UtcNow);

        TestAssert.True(adapter.IsAuthenticated, "Active Cashier session must be authenticated.");
        TestAssert.Equal(30u, adapter.CurrentUserId!.Value, "Cashier UserId mismatch.");
        TestAssert.Equal(SystemRoleNames.Cashier, adapter.CurrentRoleName, "Cashier RoleName mismatch.");
        TestAssert.True(!adapter.CanManageMedicines, "Cashier must not be granted CanManageMedicines.");

        await TestAssert.ThrowsAsync<UnauthorizedAccessException>(
            () => stockService.AdjustStockAsync(new StockAdjustmentRequest(1, StockMovementType.AdjustmentOut, 1, 30, "Test")),
            "Cashier adapter must deny InventoryStockService mutations.");

        // 4. Pharmacist session: permitted for purchasing & inventory intake
        ((ISessionInitializer)sessionService).InitializeSession(new User
        {
            UserId = 20,
            RoleId = 2,
            RoleName = SystemRoleNames.Pharmacist,
            IsRoleActive = true,
            Username = "pharm_test",
            FullName = "Pharmacist Test",
            IsActive = true
        }, DateTime.UtcNow);

        TestAssert.True(adapter.IsAuthenticated && adapter.CanManageMedicines, "Pharmacist must satisfy CanManageMedicines.");
        TestAssert.Equal(20u, adapter.CurrentUserId!.Value, "Pharmacist UserId mismatch.");

        // 5. Administrator session: permitted
        ((ISessionInitializer)sessionService).InitializeSession(new User
        {
            UserId = 10,
            RoleId = 1,
            RoleName = SystemRoleNames.Administrator,
            IsRoleActive = true,
            Username = "admin_test",
            FullName = "Admin Test",
            IsActive = true
        }, DateTime.UtcNow);

        TestAssert.True(adapter.IsAuthenticated && adapter.CanManageMedicines, "Administrator must satisfy CanManageMedicines.");
        TestAssert.Equal(10u, adapter.CurrentUserId!.Value, "Administrator UserId mismatch.");

        // 6. Session expiration and logout must immediately invalidate adapter (no sticky cache)
        sessionService.ExpireSession();
        TestAssert.True(!adapter.IsAuthenticated && !adapter.CanManageMedicines && adapter.CurrentUserId is null,
            "Expired session must immediately deny adapter access.");

        ((ISessionInitializer)sessionService).InitializeSession(new User
        {
            UserId = 20,
            RoleId = 2,
            RoleName = SystemRoleNames.Pharmacist,
            IsRoleActive = true,
            Username = "pharm_test",
            FullName = "Pharmacist Test",
            IsActive = true
        }, DateTime.UtcNow);
        sessionService.ClearSession(SessionEndReason.UserLogout);
        TestAssert.True(!adapter.IsAuthenticated && !adapter.CanManageMedicines && adapter.CurrentUserId is null,
            "Logged-out session must immediately deny adapter access.");
    }

    private static Task TestExceptionHelperAsync()
    {
        Exception dupCode = PurchasingExceptionHelper.TranslateMySqlError(
            MySqlErrorCode.DuplicateKeyEntry, 1062, "Duplicate entry 'SUP-001' for key 'suppliers.uq_suppliers_code'", "supplier");
        TestAssert.True(dupCode is InvalidOperationException && dupCode.Message.Contains("code", StringComparison.OrdinalIgnoreCase),
            "uq_suppliers_code translation mismatch.");

        Exception dupName = PurchasingExceptionHelper.TranslateMySqlError(
            MySqlErrorCode.DuplicateKeyEntry, 1062, "Duplicate entry 'X' for key 'suppliers.uq_suppliers_name'", "supplier");
        TestAssert.True(dupName is InvalidOperationException && dupName.Message.Contains("name", StringComparison.OrdinalIgnoreCase),
            "uq_suppliers_name translation mismatch.");

        Exception dupPo = PurchasingExceptionHelper.TranslateMySqlError(
            MySqlErrorCode.DuplicateKeyEntry, 1062, "Duplicate entry 'PO-1' for key 'purchases.uq_purchases_number'", "purchase");
        TestAssert.True(dupPo is InvalidOperationException && dupPo.Message.Contains("purchase number", StringComparison.OrdinalIgnoreCase),
            "uq_purchases_number translation mismatch.");

        Exception dupLine = PurchasingExceptionHelper.TranslateMySqlError(
            MySqlErrorCode.DuplicateKeyEntry, 1062, "Duplicate entry for key 'purchase_items.uq_purchase_items_line'", "purchase item");
        TestAssert.True(dupLine is InvalidOperationException && dupLine.Message.Contains("medicine and batch", StringComparison.OrdinalIgnoreCase),
            "uq_purchase_items_line translation mismatch.");

        Exception dupBatch = PurchasingExceptionHelper.TranslateMySqlError(
            MySqlErrorCode.DuplicateKeyEntry, 1062, "Duplicate entry for key 'medicine_batches.uq_medicine_batches_med_batch'", "batch");
        TestAssert.True(dupBatch is InvalidOperationException && dupBatch.Message.Contains("medicine and batch", StringComparison.OrdinalIgnoreCase),
            "uq_medicine_batches_med_batch translation mismatch.");

        Exception dupPurchaseItemBatch = PurchasingExceptionHelper.TranslateMySqlError(
            MySqlErrorCode.DuplicateKeyEntry, 1062, "Duplicate entry for key 'medicine_batches.uq_medicine_batches_purchase_item'", "batch");
        TestAssert.True(dupPurchaseItemBatch is InvalidOperationException && dupPurchaseItemBatch.Message.Contains("purchase item", StringComparison.OrdinalIgnoreCase),
            "uq_medicine_batches_purchase_item translation mismatch.");

        Exception fkRef = PurchasingExceptionHelper.TranslateMySqlError(
            MySqlErrorCode.RowIsReferenced2, 1451, "Cannot delete or update a parent row", "supplier");
        TestAssert.True(fkRef is InvalidOperationException && fkRef.Message.Contains("deactivation", StringComparison.OrdinalIgnoreCase),
            "FK referenced translation should not produce duplicate-record message.");

        Exception connErr = PurchasingExceptionHelper.TranslateMySqlError(
            MySqlErrorCode.UnableToConnectToHost, 2002, "Unable to connect", "purchase");
        TestAssert.True(connErr is InvalidOperationException && connErr.Message.Contains("MySQL Server", StringComparison.OrdinalIgnoreCase),
            "Connection error translation mismatch.");

        Exception timeoutEx = PurchasingExceptionHelper.TranslateException(new TimeoutException("Timed out"), "purchase");
        TestAssert.True(timeoutEx is InvalidOperationException && timeoutEx.InnerException is TimeoutException,
            "TimeoutException must be translated while preserving inner exception.");

        ArgumentException unexpected = new("Unexpected domain argument issue");
        Exception preserved = PurchasingExceptionHelper.TranslateException(unexpected, "purchase");
        TestAssert.True(ReferenceEquals(unexpected, preserved),
            "Non-MySQL unexpected exceptions must be preserved.");

        return Task.CompletedTask;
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

    private sealed class StubRevalidator : IAccountStatusRevalidator
    {
        public Task<AccountRevalidationResult> RevalidateAsync(uint userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountRevalidationResult(AccountRevalidationOutcome.VerificationUnavailable));
    }
}
