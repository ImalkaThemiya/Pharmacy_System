using System.Data;
using System.Globalization;
using System.IO;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Internal transaction scope abstraction allowing <see cref="PurchaseService"/> to own
/// a real <see cref="MySqlConnection"/> + <see cref="MySqlTransaction"/> in production while
/// enabling deterministic rollback and commit-outcome reconciliation tests in <c>MediCarePharmacy.Tests</c>
/// without any production failure switches.
/// </summary>
internal interface IPurchaseTransactionScope : IAsyncDisposable
{
    MySqlConnection Connection { get; }

    MySqlTransaction Transaction { get; }

    Task CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);
}

internal interface IPurchaseTransactionFactory
{
    Task<IPurchaseTransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default);
}

internal sealed class MySqlPurchaseTransactionFactory : IPurchaseTransactionFactory
{
    private readonly DatabaseConnection _databaseConnection;

    public MySqlPurchaseTransactionFactory(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<IPurchaseTransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        try
        {
            MySqlTransaction transaction = await connection
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                .ConfigureAwait(false);

            return new MySqlPurchaseTransactionScope(connection, transaction);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private sealed class MySqlPurchaseTransactionScope : IPurchaseTransactionScope
    {
        public MySqlPurchaseTransactionScope(MySqlConnection connection, MySqlTransaction transaction)
        {
            Connection = connection;
            Transaction = transaction;
        }

        public MySqlConnection Connection { get; }

        public MySqlTransaction Transaction { get; }

        public Task CommitAsync(CancellationToken cancellationToken = default) =>
            Transaction.CommitAsync(cancellationToken);

        public Task RollbackAsync(CancellationToken cancellationToken = default) =>
            Transaction.RollbackAsync(cancellationToken);

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Transaction.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                await Connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}

/// <summary>
/// Authoritative transactional service implementing <see cref="IPurchaseService"/>.
/// Coordinates RBAC + live user revalidation, authoritative validation and LKR calculations,
/// collision-resistant purchase number generation, single-transaction MySQL persistence
/// (<c>purchases</c>, <c>purchase_items</c>), Member 02 <see cref="IInventoryStockService.ReceivePurchaseBatchAsync"/>
/// batch/stock-movement intake, safe rollback, duplicate submission verification,
/// bounded deadlock retry, and uncertain commit outcome reconciliation.
/// </summary>
public sealed class PurchaseService : IPurchaseService
{
    private const int MaxTransientRetries = 2;
    private static readonly TimeSpan RollbackTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(10);

    private readonly IPurchaseTransactionFactory _transactionFactory;
    private readonly IPurchaseRepository _purchaseRepository;
    private readonly IInventoryStockService _inventoryStockService;
    private readonly IAuthorizationService _authorizationService;
    private readonly ISessionService _sessionService;
    private readonly IPendingOperationTracker _pendingOperationTracker;
    private readonly PurchaseCalculationService _calculationService;
    private readonly PurchaseValidationService _validationService;
    private readonly PurchaseNumberGenerator _purchaseNumberGenerator;
    private readonly Func<DateOnly> _todayProvider;

    public PurchaseService(
        DatabaseConnection databaseConnection,
        IPurchaseRepository purchaseRepository,
        IInventoryStockService inventoryStockService,
        IAuthorizationService? authorizationService = null,
        ISessionService? sessionService = null,
        IPendingOperationTracker? pendingOperationTracker = null,
        PurchaseCalculationService? calculationService = null,
        PurchaseValidationService? validationService = null,
        PurchaseNumberGenerator? purchaseNumberGenerator = null,
        Func<DateOnly>? todayProvider = null)
        : this(
            new MySqlPurchaseTransactionFactory(databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection))),
            purchaseRepository,
            inventoryStockService,
            authorizationService,
            sessionService,
            pendingOperationTracker,
            calculationService,
            validationService,
            purchaseNumberGenerator,
            todayProvider)
    {
    }

    internal PurchaseService(
        IPurchaseTransactionFactory transactionFactory,
        IPurchaseRepository purchaseRepository,
        IInventoryStockService inventoryStockService,
        IAuthorizationService? authorizationService = null,
        ISessionService? sessionService = null,
        IPendingOperationTracker? pendingOperationTracker = null,
        PurchaseCalculationService? calculationService = null,
        PurchaseValidationService? validationService = null,
        PurchaseNumberGenerator? purchaseNumberGenerator = null,
        Func<DateOnly>? todayProvider = null)
    {
        _transactionFactory = transactionFactory ?? throw new ArgumentNullException(nameof(transactionFactory));
        _purchaseRepository = purchaseRepository ?? throw new ArgumentNullException(nameof(purchaseRepository));
        _inventoryStockService = inventoryStockService ?? throw new ArgumentNullException(nameof(inventoryStockService));
        _authorizationService = authorizationService ?? AuthorizationService.Shared;
        _sessionService = sessionService ?? SessionService.Shared;
        _pendingOperationTracker = pendingOperationTracker ?? PendingOperationTracker.Shared;
        _calculationService = calculationService ?? new PurchaseCalculationService();
        _validationService = validationService ?? new PurchaseValidationService(_calculationService);
        _purchaseNumberGenerator = purchaseNumberGenerator ?? new PurchaseNumberGenerator();
        _todayProvider = todayProvider ?? (() => DateOnly.FromDateTime(DateTime.Today));
    }

    public async Task<PurchaseReceiptResult> RecordAndReceivePurchaseAsync(
        PurchaseCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // 1. Authoritative server-side validation and recalculation (never trust UI validation or totals)
        (PurchaseCreateRequest normalizedRequest, PurchaseSummaryCalculationResult summary) =
            ValidateAndNormalizeRequest(request);

        // 2. Enforce BOTH ManagePurchases and ReceiveStock with live database user/role revalidation
        await _authorizationService
            .RequirePermissionAsync(Permission.ManagePurchases, cancellationToken)
            .ConfigureAwait(false);

        uint operatorUserId = await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ReceiveStock, cancellationToken)
            .ConfigureAwait(false);

        string operatorDisplayName = ResolveOperatorDisplayName(operatorUserId);

        // 3. Determine stable submission purchase number (never MAX(purchase_id) + 1)
        string purchaseNumber = ResolvePurchaseNumber(request.PurchaseNumber);

        // 4. Protect active transaction from inactivity timeout / logout interruption
        using IDisposable pendingOp = _pendingOperationTracker.BeginOperation($"Receiving purchase {purchaseNumber}");

        for (int attempt = 0; attempt <= MaxTransientRetries; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool commitAttempted = false;
            bool transactionCompleted = false;
            IPurchaseTransactionScope? txScope = null;

            try
            {
                txScope = await _transactionFactory
                    .BeginTransactionAsync(cancellationToken)
                    .ConfigureAwait(false);

                MySqlConnection connection = txScope.Connection;
                MySqlTransaction transaction = txScope.Transaction;

                // 5. Duplicate submission / purchase number collision check inside transaction
                bool purchaseNumberExists = await _purchaseRepository
                    .ExistsByPurchaseNumberAsync(connection, transaction, purchaseNumber, cancellationToken)
                    .ConfigureAwait(false);

                if (purchaseNumberExists)
                {
                    await SafeRollbackAsync(txScope).ConfigureAwait(false);
                    transactionCompleted = true;

                    return await ResolveDuplicatePurchaseNumberAsync(
                        purchaseNumber,
                        normalizedRequest,
                        summary,
                        cancellationToken).ConfigureAwait(false);
                }

                // 6. Lock & validate active supplier (FOR UPDATE)
                PurchaseSupplierLockInfo? supplier = await _purchaseRepository
                    .LockSupplierForUpdateAsync(connection, transaction, normalizedRequest.SupplierId, cancellationToken)
                    .ConfigureAwait(false);

                if (supplier is null)
                {
                    throw new InvalidOperationException(
                        "The selected supplier does not exist. Refresh the supplier list and select a valid active supplier.");
                }

                if (!supplier.IsActive)
                {
                    throw new InvalidOperationException(
                        $"Supplier '{supplier.SupplierName}' ({supplier.SupplierCode}) is inactive and cannot be used for new purchases.");
                }

                // 7. Lock & validate all referenced medicines in deterministic ascending ID order (FOR UPDATE)
                uint[] distinctSortedMedicineIds = normalizedRequest.Items
                    .Select(i => i.MedicineId)
                    .Distinct()
                    .OrderBy(id => id)
                    .ToArray();

                IReadOnlyDictionary<uint, PurchaseMedicineLockInfo> lockedMedicines = await _purchaseRepository
                    .LockMedicinesForUpdateAsync(connection, transaction, distinctSortedMedicineIds, cancellationToken)
                    .ConfigureAwait(false);

                foreach (uint medicineId in distinctSortedMedicineIds)
                {
                    if (!lockedMedicines.TryGetValue(medicineId, out PurchaseMedicineLockInfo? med))
                    {
                        throw new InvalidOperationException(
                            $"Medicine ID {medicineId} no longer exists. Refresh medicine lookups and review the purchase items.");
                    }

                    if (!med.IsActive)
                    {
                        throw new InvalidOperationException(
                            $"Medicine '{med.BrandName}' ({med.MedicineCode}) is inactive and cannot be received in a new purchase.");
                    }
                }

                // 8. Check existing (medicine_id, batch_number) conflicts before inserting
                foreach (PurchaseLineRequest line in normalizedRequest.Items)
                {
                    bool batchExists = await _purchaseRepository
                        .ExistsMedicineBatchAsync(connection, transaction, line.MedicineId, line.BatchNumber, cancellationToken)
                        .ConfigureAwait(false);

                    if (batchExists)
                    {
                        PurchaseMedicineLockInfo med = lockedMedicines[line.MedicineId];
                        throw new InvalidOperationException(
                            $"A batch with this medicine and batch number ({med.MedicineCode} / {line.BatchNumber}) already exists. Review the batch information before recording this purchase.");
                    }
                }

                // 9. Insert purchase header (status = RECEIVED, visible only on atomic commit)
                Purchase header = new()
                {
                    PurchaseNumber = purchaseNumber,
                    SupplierId = supplier.SupplierId,
                    RecordedByUserId = operatorUserId,
                    SupplierInvoiceNumber = normalizedRequest.SupplierInvoiceNumber,
                    PurchaseDate = normalizedRequest.PurchaseDate!.Value,
                    SubtotalAmount = summary.SubtotalAmountLkr,
                    DiscountAmount = summary.NormalizedDiscountAmountLkr,
                    TotalAmount = summary.GrandTotalAmountLkr,
                    Status = PurchaseStatus.Received,
                    Notes = normalizedRequest.Notes
                };

                uint purchaseId = await _purchaseRepository
                    .CreatePurchaseHeaderAsync(connection, transaction, header, cancellationToken)
                    .ConfigureAwait(false);

                if (purchaseId == 0)
                {
                    throw new InvalidOperationException("Database did not return a valid Purchase ID.");
                }

                // 10. Insert every purchase item and receive its batch + PURCHASE_IN stock movement via Member 02
                List<uint> createdBatchIds = new(normalizedRequest.Items.Count);

                foreach (PurchaseLineRequest line in normalizedRequest.Items)
                {
                    decimal lineTotal = _calculationService.CalculateLineTotal(line.Quantity, line.UnitPurchasePrice);

                    PurchaseItem purchaseItem = new()
                    {
                        PurchaseId = purchaseId,
                        MedicineId = line.MedicineId,
                        BatchNumber = line.BatchNumber,
                        ManufactureDate = line.ManufactureDate,
                        ExpiryDate = line.ExpiryDate,
                        Quantity = line.Quantity,
                        UnitPurchasePrice = line.UnitPurchasePrice,
                        UnitSellingPrice = line.UnitSellingPrice,
                        LineTotal = lineTotal
                    };

                    uint purchaseItemId = await _purchaseRepository
                        .CreatePurchaseItemAsync(connection, transaction, purchaseItem, cancellationToken)
                        .ConfigureAwait(false);

                    if (purchaseItemId == 0)
                    {
                        throw new InvalidOperationException("Database did not return a valid Purchase Item ID.");
                    }

                    BatchIntakeRequest batchIntake = new(
                        MedicineId: line.MedicineId,
                        SupplierId: supplier.SupplierId,
                        PurchaseItemId: purchaseItemId,
                        PurchaseId: purchaseId,
                        BatchNumber: line.BatchNumber,
                        ManufactureDate: line.ManufactureDate,
                        ExpiryDate: line.ExpiryDate,
                        PurchasePrice: line.UnitPurchasePrice,
                        SellingPrice: line.UnitSellingPrice,
                        Quantity: line.Quantity,
                        PerformedByUserId: operatorUserId,
                        Reason: $"Supplier purchase {purchaseNumber}");

                    uint batchId = await _inventoryStockService
                        .ReceivePurchaseBatchAsync(connection, transaction, batchIntake, cancellationToken)
                        .ConfigureAwait(false);

                    if (batchId == 0)
                    {
                        throw new InvalidOperationException("Inventory service did not return a valid Batch ID.");
                    }

                    createdBatchIds.Add(batchId);
                }

                // 11. Commit atomically only after all header, item, batch, and stock movement writes succeed
                commitAttempted = true;
                await txScope.CommitAsync(cancellationToken).ConfigureAwait(false);
                transactionCompleted = true;

                return new PurchaseReceiptResult(
                    PurchaseId: purchaseId,
                    PurchaseNumber: purchaseNumber,
                    Status: PurchaseStatus.Received,
                    LineCount: summary.TotalLineItems,
                    TotalUnitsReceived: summary.TotalQuantity,
                    SubtotalAmountLkr: summary.SubtotalAmountLkr,
                    DiscountAmountLkr: summary.NormalizedDiscountAmountLkr,
                    TotalAmountLkr: summary.GrandTotalAmountLkr,
                    CreatedBatchIds: createdBatchIds.ToArray(),
                    SupplierId: supplier.SupplierId,
                    SupplierName: supplier.SupplierName,
                    PurchaseDate: header.PurchaseDate,
                    SupplierInvoiceNumber: header.SupplierInvoiceNumber,
                    RecordedByDisplayName: operatorDisplayName);
            }
            catch (Exception ex) when (commitAttempted && !transactionCompleted)
            {
                // Commit failed or timed out — outcome is uncertain until verified via a fresh connection!
                // Never retry under a new purchase number and never report a false success or false failure.
                PurchaseReceiptResult? reconciled = await ReconcileAfterUncertainCommitAsync(
                    purchaseNumber,
                    normalizedRequest,
                    summary,
                    ex).ConfigureAwait(false);

                if (reconciled is not null)
                {
                    return reconciled;
                }

                throw PurchasingExceptionHelper.TranslateException(ex, "purchase commit");
            }
            catch (Exception ex)
            {
                Exception? rollbackFailure = null;
                if (txScope is not null && !transactionCompleted && !commitAttempted)
                {
                    rollbackFailure = await TrySafeRollbackAsync(txScope).ConfigureAwait(false);
                }

                // Concurrent duplicate purchase number race (uq_purchases_number): verify replay safely
                if (IsDuplicatePurchaseNumberException(ex))
                {
                    return await ResolveDuplicatePurchaseNumberAsync(
                        purchaseNumber,
                        normalizedRequest,
                        summary,
                        cancellationToken).ConfigureAwait(false);
                }

                // Bounded retry ONLY for pre-commit transient deadlock (1213) or lock wait timeout (1205)
                if (IsTransientLockConflict(ex) && attempt < MaxTransientRetries && !cancellationToken.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(50 * (attempt + 1)), cancellationToken)
                        .ConfigureAwait(false);
                    continue;
                }

                if (ex is OperationCanceledException or AuthorizationDeniedException or PurchaseValidationException or PurchaseCommitOutcomeUncertainException)
                {
                    throw;
                }

                Exception translated = PurchasingExceptionHelper.TranslateException(ex, "purchase");
                if (rollbackFailure is not null)
                {
                    throw new InvalidOperationException(
                        $"{translated.Message} Additionally, rollback confirmation encountered an error; verify purchase status before retrying.",
                        new AggregateException(translated, rollbackFailure));
                }

                throw translated;
            }
            finally
            {
                if (txScope is not null)
                {
                    await txScope.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        throw new InvalidOperationException(
            "The purchase transaction could not be completed after repeated concurrent lock conflicts. Please retry.");
    }

    public async Task<PurchaseReceiptResult?> ReconcilePurchaseSubmissionAsync(
        string purchaseNumber,
        PurchaseCreateRequest expectedRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedRequest);

        if (string.IsNullOrWhiteSpace(purchaseNumber))
        {
            throw new ArgumentException("Purchase number is required for reconciliation.", nameof(purchaseNumber));
        }

        await _authorizationService
            .RequirePermissionAsync(Permission.ManagePurchases, cancellationToken)
            .ConfigureAwait(false);

        (PurchaseCreateRequest normalizedRequest, PurchaseSummaryCalculationResult summary) =
            ValidateAndNormalizeRequest(expectedRequest);

        string trimmedNumber = purchaseNumber.Trim();
        PurchaseDetailsDto? existing;
        try
        {
            existing = await _purchaseRepository
                .GetPurchaseDetailsByNumberAsync(trimmedNumber, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new PurchaseCommitOutcomeUncertainException(
                trimmedNumber,
                $"Unable to verify the status of purchase '{trimmedNumber}' because the database is currently unreachable. Do not submit a duplicate purchase until connectivity is restored and this purchase number is verified.",
                ex);
        }

        if (existing is null)
        {
            return null;
        }

        if (!MatchesRequest(existing, normalizedRequest, summary))
        {
            throw new PurchaseCommitOutcomeUncertainException(
                trimmedNumber,
                $"A committed purchase with number '{trimmedNumber}' exists in the database, but its contents do not match this submission. Review purchase history before taking further action.");
        }

        return BuildReceiptFromDetails(existing);
    }

    public async Task<IReadOnlyList<PurchaseListItem>> SearchPurchasesAsync(
        PurchaseSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        ValidateSearchDateRange(criteria);

        await _authorizationService
            .RequirePermissionAsync(Permission.ManagePurchases, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _purchaseRepository
                .SearchPurchasesAsync(criteria, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "purchase history");
        }
    }

    public async Task<PurchaseHistorySummaryDto> GetPurchaseHistorySummaryAsync(
        PurchaseSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        ValidateSearchDateRange(criteria);

        await _authorizationService
            .RequirePermissionAsync(Permission.ManagePurchases, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _purchaseRepository
                .GetPurchaseHistorySummaryAsync(criteria, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "purchase summary");
        }
    }

    public async Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetFilterSuppliersAsync(
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManagePurchases, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _purchaseRepository
                .GetFilterSuppliersAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier filters");
        }
    }

    private static void ValidateSearchDateRange(PurchaseSearchCriteria? criteria)
    {
        if (criteria?.StartDate is not null
            && criteria.EndDate is not null
            && criteria.StartDate.Value > criteria.EndDate.Value)
        {
            throw new InvalidOperationException("From Date cannot be later than To Date.");
        }
    }

    public async Task<PurchaseDetailsDto?> GetPurchaseDetailsAsync(
        uint purchaseId,
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManagePurchases, cancellationToken)
            .ConfigureAwait(false);

        if (purchaseId == 0)
        {
            return null;
        }

        try
        {
            return await _purchaseRepository
                .GetPurchaseDetailsByIdAsync(purchaseId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "purchase details");
        }
    }

    public async Task<IReadOnlyList<PurchaseListItem>> GetSupplierPurchasesAsync(
        uint supplierId,
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ManagePurchases, cancellationToken)
            .ConfigureAwait(false);

        if (supplierId == 0)
        {
            return Array.Empty<PurchaseListItem>();
        }

        try
        {
            return await _purchaseRepository
                .GetPurchasesBySupplierAsync(supplierId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier purchases");
        }
    }

    private (PurchaseCreateRequest NormalizedRequest, PurchaseSummaryCalculationResult Summary) ValidateAndNormalizeRequest(
        PurchaseCreateRequest request)
    {
        PurchaseDraftValidationInput validationInput = new(
            SupplierId: request.SupplierId == 0 ? null : request.SupplierId,
            PurchaseDate: request.PurchaseDate,
            SupplierInvoiceNumber: request.SupplierInvoiceNumber,
            Notes: request.Notes,
            DiscountAmountText: request.DiscountAmount.ToString(CultureInfo.InvariantCulture),
            Items: request.Items ?? Array.Empty<PurchaseLineRequest>());

        PurchaseValidationResult validation = _validationService.ValidatePurchase(
            validationInput,
            out PurchaseCreateRequest? normalizedRequest,
            out PurchaseSummaryCalculationResult? summary,
            currentDate: _todayProvider());

        if (!validation.IsValid || normalizedRequest is null || summary is null)
        {
            throw new PurchaseValidationException(validation);
        }

        return (normalizedRequest, summary);
    }

    private string ResolvePurchaseNumber(string? callerPurchaseNumber)
    {
        if (string.IsNullOrWhiteSpace(callerPurchaseNumber))
        {
            return _purchaseNumberGenerator.Generate();
        }

        string trimmed = callerPurchaseNumber.Trim();
        if (trimmed.Length > Purchase.MaxPurchaseNumberLength)
        {
            throw new InvalidOperationException(
                $"Purchase number must not exceed {Purchase.MaxPurchaseNumberLength} characters.");
        }

        return trimmed;
    }

    private string ResolveOperatorDisplayName(uint operatorUserId)
    {
        if (!string.IsNullOrWhiteSpace(_sessionService.FullName))
        {
            return _sessionService.FullName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(_sessionService.Username))
        {
            return _sessionService.Username.Trim();
        }

        return $"User #{operatorUserId}";
    }

    private async Task<PurchaseReceiptResult> ResolveDuplicatePurchaseNumberAsync(
        string purchaseNumber,
        PurchaseCreateRequest normalizedRequest,
        PurchaseSummaryCalculationResult summary,
        CancellationToken cancellationToken)
    {
        PurchaseDetailsDto? existing = await _purchaseRepository
            .GetPurchaseDetailsByNumberAsync(purchaseNumber, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null && MatchesRequest(existing, normalizedRequest, summary))
        {
            return BuildReceiptFromDetails(existing);
        }

        throw new InvalidOperationException(
            $"Purchase number '{purchaseNumber}' already exists for a different purchase record. Please refresh and submit again.");
    }

    private async Task<PurchaseReceiptResult?> ReconcileAfterUncertainCommitAsync(
        string purchaseNumber,
        PurchaseCreateRequest normalizedRequest,
        PurchaseSummaryCalculationResult summary,
        Exception commitException)
    {
        using CancellationTokenSource verifyCts = new(VerificationTimeout);

        PurchaseDetailsDto? existing;
        try
        {
            existing = await _purchaseRepository
                .GetPurchaseDetailsByNumberAsync(purchaseNumber, verifyCts.Token)
                .ConfigureAwait(false);
        }
        catch (Exception verifyEx)
        {
            throw new PurchaseCommitOutcomeUncertainException(
                purchaseNumber,
                $"The connection was interrupted while committing purchase '{purchaseNumber}', and the system could not confirm whether it was saved. Do not submit this purchase again under a new number until you verify its status.",
                new AggregateException(commitException, verifyEx));
        }

        if (existing is null)
        {
            // Verification succeeded on a fresh connection and confirmed no row was committed.
            return null;
        }

        if (!MatchesRequest(existing, normalizedRequest, summary))
        {
            throw new PurchaseCommitOutcomeUncertainException(
                purchaseNumber,
                $"A purchase with number '{purchaseNumber}' was found after the commit error, but its recorded items or totals do not match this request. Inspect purchase records before retrying.",
                commitException);
        }

        return BuildReceiptFromDetails(existing);
    }

    private static bool MatchesRequest(
        PurchaseDetailsDto existing,
        PurchaseCreateRequest request,
        PurchaseSummaryCalculationResult summary)
    {
        if (existing.SupplierId != request.SupplierId
            || existing.Status != PurchaseStatus.Received
            || existing.SubtotalAmountLkr != summary.SubtotalAmountLkr
            || existing.DiscountAmountLkr != summary.NormalizedDiscountAmountLkr
            || existing.TotalAmountLkr != summary.GrandTotalAmountLkr
            || existing.Items.Count != request.Items.Count)
        {
            return false;
        }

        if (request.PurchaseDate.HasValue && existing.PurchaseDate.Date != request.PurchaseDate.Value.Date)
        {
            return false;
        }

        if (!string.Equals(
            existing.SupplierInvoiceNumber?.Trim() ?? string.Empty,
            request.SupplierInvoiceNumber?.Trim() ?? string.Empty,
            StringComparison.Ordinal))
        {
            return false;
        }

        // Compare purchase lines by (MedicineId, BatchNumber) case-insensitively
        Dictionary<(uint MedicineId, string BatchKey), PurchaseLineDetailsDto> existingMap = new();
        foreach (PurchaseLineDetailsDto item in existing.Items)
        {
            if (!item.BatchId.HasValue || item.BatchId.Value == 0)
            {
                return false;
            }

            existingMap[(item.MedicineId, item.BatchNumber.Trim().ToUpperInvariant())] = item;
        }

        foreach (PurchaseLineRequest expectedLine in request.Items)
        {
            (uint, string) key = (expectedLine.MedicineId, expectedLine.BatchNumber.Trim().ToUpperInvariant());
            if (!existingMap.TryGetValue(key, out PurchaseLineDetailsDto? actual))
            {
                return false;
            }

            if (actual.Quantity != expectedLine.Quantity
                || actual.UnitPurchasePriceLkr != expectedLine.UnitPurchasePrice
                || actual.UnitSellingPriceLkr != expectedLine.UnitSellingPrice
                || actual.ExpiryDate != expectedLine.ExpiryDate
                || actual.ManufactureDate != expectedLine.ManufactureDate)
            {
                return false;
            }
        }

        return true;
    }

    private static PurchaseReceiptResult BuildReceiptFromDetails(PurchaseDetailsDto details)
    {
        uint[] batchIds = details.Items
            .Where(i => i.BatchId.HasValue && i.BatchId.Value > 0)
            .Select(i => i.BatchId!.Value)
            .ToArray();

        string recordedBy = !string.IsNullOrWhiteSpace(details.RecordedByFullName)
            ? details.RecordedByFullName
            : details.RecordedByUsername;

        return new PurchaseReceiptResult(
            PurchaseId: details.PurchaseId,
            PurchaseNumber: details.PurchaseNumber,
            Status: details.Status,
            LineCount: details.Items.Count,
            TotalUnitsReceived: details.Items.Sum(i => i.Quantity),
            SubtotalAmountLkr: details.SubtotalAmountLkr,
            DiscountAmountLkr: details.DiscountAmountLkr,
            TotalAmountLkr: details.TotalAmountLkr,
            CreatedBatchIds: batchIds,
            SupplierId: details.SupplierId,
            SupplierName: details.SupplierName,
            PurchaseDate: details.PurchaseDate,
            SupplierInvoiceNumber: details.SupplierInvoiceNumber,
            RecordedByDisplayName: recordedBy);
    }

    private static async Task SafeRollbackAsync(IPurchaseTransactionScope txScope)
    {
        using CancellationTokenSource rollbackCts = new(RollbackTimeout);
        await txScope.RollbackAsync(rollbackCts.Token).ConfigureAwait(false);
    }

    private static async Task<Exception?> TrySafeRollbackAsync(IPurchaseTransactionScope txScope)
    {
        try
        {
            using CancellationTokenSource rollbackCts = new(RollbackTimeout);
            await txScope.RollbackAsync(rollbackCts.Token).ConfigureAwait(false);
            return null;
        }
        catch (Exception rollbackEx)
        {
            return rollbackEx;
        }
    }

    private static bool IsTransientLockConflict(Exception ex)
    {
        MySqlException? mysqlEx = FindMySqlException(ex);
        return mysqlEx is not null && mysqlEx.Number is 1205 or 1213;
    }

    private static bool IsDuplicatePurchaseNumberException(Exception ex)
    {
        MySqlException? mysqlEx = FindMySqlException(ex);
        return mysqlEx is not null
            && (mysqlEx.ErrorCode == MySqlErrorCode.DuplicateKeyEntry || mysqlEx.Number == 1062)
            && mysqlEx.Message.Contains("uq_purchases_number", StringComparison.OrdinalIgnoreCase);
    }

    private static MySqlException? FindMySqlException(Exception ex)
    {
        Exception? current = ex;
        while (current is not null)
        {
            if (current is MySqlException mysqlEx)
            {
                return mysqlEx;
            }

            current = current.InnerException;
        }

        return null;
    }
}
