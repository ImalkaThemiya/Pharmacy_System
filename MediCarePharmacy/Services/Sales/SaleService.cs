using System.Data;
using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Sales.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Internal transaction abstraction allowing <see cref="SaleService"/> to own a real
/// <see cref="MySqlConnection"/> + <see cref="MySqlTransaction"/> in production while enabling
/// deterministic rollback and uncertain-commit reconciliation tests in <c>MediCarePharmacy.Tests</c>.
/// </summary>
internal interface ISaleTransactionScope : IAsyncDisposable
{
    MySqlConnection Connection { get; }
    MySqlTransaction Transaction { get; }
    Task CommitAsync(CancellationToken cancellationToken = default);
    Task RollbackAsync(CancellationToken cancellationToken = default);
}

internal interface ISaleTransactionFactory
{
    Task<ISaleTransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default);
}

internal sealed class MySqlSaleTransactionFactory : ISaleTransactionFactory
{
    private readonly DatabaseConnection _databaseConnection;

    public MySqlSaleTransactionFactory(DatabaseConnection databaseConnection)
    {
        _databaseConnection = databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection));
    }

    public async Task<ISaleTransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        MySqlConnection connection = await _databaseConnection
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        try
        {
            MySqlTransaction transaction = await connection
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                .ConfigureAwait(false);

            return new MySqlSaleTransactionScope(connection, transaction);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private sealed class MySqlSaleTransactionScope : ISaleTransactionScope
    {
        public MySqlSaleTransactionScope(MySqlConnection connection, MySqlTransaction transaction)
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
/// Authoritative transactional service implementing <see cref="ISaleService"/>.
/// Coordinates RBAC (<see cref="Permission.ProcessSales"/> &amp; <see cref="Permission.ManagePayments"/>)
/// + live account revalidation, prescription &amp; cashier discount policies, deterministic ascending
/// medicine locking, single-transaction MySQL persistence (<c>sales</c>, <c>sale_items</c>, <c>payments</c>),
/// Member 02 <see cref="IInventoryStockService.DeductStockFefoAsync"/> FEFO stock deduction &amp;
/// <c>SALE_OUT</c> logging, price-drift protection, idempotent retry checks, safe bounded rollback,
/// and uncertain commit outcome reconciliation.
/// </summary>
public sealed class SaleService : ISaleService
{
    private const int MaxTransientRetries = 2;
    private static readonly TimeSpan RollbackTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(10);

    private readonly ISaleTransactionFactory _transactionFactory;
    private readonly ISaleRepository _saleRepository;
    private readonly ICustomerRepository _customerRepository;
    private readonly IMedicineLookupService _medicineLookupService;
    private readonly IInventoryStockService _inventoryStockService;
    private readonly IAuthorizationService _authorizationService;
    private readonly ISessionService _sessionService;
    private readonly IPendingOperationTracker _pendingOperationTracker;
    private readonly ISettingsService _settingsService;
    private readonly ISalesCalculationService _calculationService;
    private readonly ICashierDiscountPolicy _discountPolicy;
    private readonly IPrescriptionVerificationPolicy _prescriptionPolicy;
    private readonly ISaleVoidReturnPolicy _voidReturnPolicy;
    private readonly InvoiceNumberGenerator _invoiceNumberGenerator;

    public SaleService(
        DatabaseConnection databaseConnection,
        ISaleRepository saleRepository,
        ICustomerRepository customerRepository,
        IMedicineLookupService medicineLookupService,
        IInventoryStockService inventoryStockService,
        IAuthorizationService? authorizationService = null,
        ISessionService? sessionService = null,
        IPendingOperationTracker? pendingOperationTracker = null,
        ISettingsService? settingsService = null,
        ISalesCalculationService? calculationService = null,
        ICashierDiscountPolicy? discountPolicy = null,
        IPrescriptionVerificationPolicy? prescriptionPolicy = null,
        InvoiceNumberGenerator? invoiceNumberGenerator = null,
        ISaleVoidReturnPolicy? voidReturnPolicy = null)
        : this(
            new MySqlSaleTransactionFactory(databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection))),
            saleRepository,
            customerRepository,
            medicineLookupService,
            inventoryStockService,
            authorizationService,
            sessionService,
            pendingOperationTracker,
            settingsService,
            calculationService,
            discountPolicy,
            prescriptionPolicy,
            invoiceNumberGenerator,
            voidReturnPolicy)
    {
    }

    internal SaleService(
        ISaleTransactionFactory transactionFactory,
        ISaleRepository saleRepository,
        ICustomerRepository customerRepository,
        IMedicineLookupService medicineLookupService,
        IInventoryStockService inventoryStockService,
        IAuthorizationService? authorizationService = null,
        ISessionService? sessionService = null,
        IPendingOperationTracker? pendingOperationTracker = null,
        ISettingsService? settingsService = null,
        ISalesCalculationService? calculationService = null,
        ICashierDiscountPolicy? discountPolicy = null,
        IPrescriptionVerificationPolicy? prescriptionPolicy = null,
        InvoiceNumberGenerator? invoiceNumberGenerator = null,
        ISaleVoidReturnPolicy? voidReturnPolicy = null)
    {
        _transactionFactory = transactionFactory ?? throw new ArgumentNullException(nameof(transactionFactory));
        _saleRepository = saleRepository ?? throw new ArgumentNullException(nameof(saleRepository));
        _customerRepository = customerRepository ?? throw new ArgumentNullException(nameof(customerRepository));
        _medicineLookupService = medicineLookupService ?? throw new ArgumentNullException(nameof(medicineLookupService));
        _inventoryStockService = inventoryStockService ?? throw new ArgumentNullException(nameof(inventoryStockService));
        _authorizationService = authorizationService ?? AuthorizationService.Shared;
        _sessionService = sessionService ?? SessionService.Shared;
        _pendingOperationTracker = pendingOperationTracker ?? PendingOperationTracker.Shared;
        _settingsService = settingsService ?? SettingsService.Shared;
        _calculationService = calculationService ?? new SalesCalculationService();
        _discountPolicy = discountPolicy ?? new DefaultRestrictedCashierDiscountPolicy();
        _prescriptionPolicy = prescriptionPolicy ?? new DefaultDenyPrescriptionVerificationPolicy();
        _voidReturnPolicy = voidReturnPolicy ?? new DefaultSupervisedSaleVoidReturnPolicy();
        _invoiceNumberGenerator = invoiceNumberGenerator ?? new InvoiceNumberGenerator();
    }

    public async Task<(IReadOnlyList<SaleLineCalculationResult> Lines, SaleTotalsCalculationResult Totals)> PreviewCartAsync(
        IReadOnlyList<SaleCartItemRequest> items,
        decimal invoiceDiscountAmount = 0m,
        CancellationToken cancellationToken = default)
    {
        await _authorizationService.RequirePermissionAsync(Permission.ProcessSales, cancellationToken).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(items);

        List<AggregatedCartMedicine> aggregated = AggregateCartItems(items);
        List<SaleLineCalculationResult> lineResults = new(aggregated.Count);

        foreach (AggregatedCartMedicine line in aggregated)
        {
            IReadOnlyList<FefoBatchAllocation> slices = await _inventoryStockService
                .PlanFefoAllocationAsync(line.MedicineId, line.TotalQuantity, cancellationToken)
                .ConfigureAwait(false);

            lineResults.Add(_calculationService.CalculateLineFromFefoSlices(slices, line.TotalItemDiscount));
        }

        SaleTotalsCalculationResult totals = _calculationService.CalculateInvoiceTotals(lineResults, invoiceDiscountAmount);
        return (lineResults, totals);
    }

    public async Task<SaleReceiptResult> ProcessSaleAsync(
        SaleCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // 1. Live authorization & operator identity resolution (never trust UI-supplied cashier_user_id)
        uint cashierUserId = await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ProcessSales, cancellationToken)
            .ConfigureAwait(false);

        await _authorizationService
            .RequirePermissionAsync(Permission.ManagePayments, cancellationToken)
            .ConfigureAwait(false);

        if (!_sessionService.HasValidSession()
            || !_sessionService.UserId.HasValue
            || _sessionService.UserId.Value != cashierUserId)
        {
            throw new AuthorizationDeniedException("Your active session is no longer valid. Sign in again before processing a sale.");
        }

        SystemRole operatorRole = SystemRoleNames.TryParse(_sessionService.RoleName, out SystemRole parsedRole)
            ? parsedRole
            : default;

        // 2. Authoritative structural & policy validation before touching DB transaction
        ValidatePreTransactionRequest(request, operatorRole, out List<AggregatedCartMedicine> aggregatedItems, out decimal normalizedInvoiceDiscount);

        // 3. Validate active medicines & enforce prescription verification policy
        List<uint> rxMedicineIds = new();
        foreach (AggregatedCartMedicine line in aggregatedItems)
        {
            MedicineLookupItem? med = await _medicineLookupService
                .GetByIdAsync(line.MedicineId, cancellationToken)
                .ConfigureAwait(false);

            if (med is null || !med.IsActive)
            {
                throw new InvalidOperationException(
                    $"Medicine ID {line.MedicineId} is inactive or no longer available. Refresh the POS catalog and review the cart.");
            }

            if (med.RequiresPrescription)
            {
                rxMedicineIds.Add(med.MedicineId);
            }
        }

        if (rxMedicineIds.Count > 0)
        {
            PrescriptionVerificationResult rxResult = await _prescriptionPolicy
                .VerifyAsync(
                    new PrescriptionVerificationContext(operatorRole, cashierUserId, rxMedicineIds, request.PrescriptionVerificationReference),
                    cancellationToken)
                .ConfigureAwait(false);

            if (!rxResult.IsApproved)
            {
                throw new InvalidOperationException(
                    rxResult.DenialMessage ?? DefaultDenyPrescriptionVerificationPolicy.DefaultDenialMessage);
            }
        }

        // 4. Stable submission-scoped invoice number & idempotent retry check
        string invoiceNumber = ResolveInvoiceNumber(request.InvoiceNumber);
        SaleDetailsDto? existingSale = await _saleRepository
            .GetSaleDetailsByInvoiceNumberAsync(invoiceNumber, cancellationToken)
            .ConfigureAwait(false);

        if (existingSale is not null)
        {
            if (IsEquivalentRetry(existingSale, request, aggregatedItems))
            {
                return BuildReceiptFromDetails(existingSale);
            }

            throw new InvalidOperationException(
                $"Invoice number '{invoiceNumber}' already exists for a different sale. Start a new submission.");
        }

        // 5. Pending-operation lock protects checkout from inactivity timeout / logout interruption
        using IDisposable pendingOp = _pendingOperationTracker.BeginOperation($"Process POS Sale {invoiceNumber}");

        int attempt = 0;
        while (true)
        {
            attempt++;
            try
            {
                uint committedSaleId = await ExecuteCheckoutTransactionAsync(
                    request,
                    invoiceNumber,
                    cashierUserId,
                    operatorRole,
                    aggregatedItems,
                    normalizedInvoiceDiscount,
                    cancellationToken).ConfigureAwait(false);

                SaleDetailsDto committedDetails = await _saleRepository
                    .GetSaleDetailsByIdAsync(committedSaleId, cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new InvalidOperationException("Sale committed, but persisted receipt details could not be reloaded.");

                return BuildReceiptFromDetails(committedDetails);
            }
            catch (SaleCommitOutcomeUncertainException)
            {
                throw;
            }
            catch (MySqlException ex) when (ex.Number == 1213 && attempt <= MaxTransientRetries)
            {
                // Bounded deadlock retry
                await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException
                                       and not AuthorizationDeniedException
                                       and not SaleValidationException
                                       and not SalePriceOrAllocationChangedException)
            {
                throw SalesExceptionHelper.TranslateException(ex, "sale checkout");
            }
        }
    }

    public async Task<SaleReceiptResult?> VerifySubmittedSaleAsync(
        string invoiceNumber,
        CancellationToken cancellationToken = default)
    {
        uint actorUserId = await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ProcessSales, cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(invoiceNumber))
        {
            return null;
        }

        try
        {
            SaleDetailsDto? existing = await _saleRepository
                .GetSaleDetailsByInvoiceNumberAsync(invoiceNumber.Trim(), cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return null;
            }

            // Cashiers without ViewFinancialReports may only verify their own invoices.
            if (!_authorizationService.HasPermission(Permission.ViewFinancialReports)
                && existing.CashierUserId != actorUserId)
            {
                throw new AuthorizationDeniedException("You can only verify invoices created under your own account.");
            }

            return BuildReceiptFromDetails(existing);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "sale verification");
        }
    }

    public async Task VoidSaleAsync(SaleVoidRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // 1. Fresh Administrator-only authorization + live DB user/role revalidation
        uint adminUserId = await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ViewFinancialReports, cancellationToken)
            .ConfigureAwait(false);

        await _authorizationService
            .RequirePermissionAsync(Permission.ProcessSales, cancellationToken)
            .ConfigureAwait(false);

        if (!_authorizationService.IsInRole(SystemRole.Administrator)
            || !_sessionService.HasValidSession()
            || _sessionService.UserId != adminUserId)
        {
            throw new AuthorizationDeniedException(
                "Only an active Administrator account is authorized to void completed sales.");
        }

        // 2. Validate mandatory void reason and explicit refund confirmation
        SalesValidationResult validation = SalesValidationHelper.ValidateVoidRequest(request);
        if (!validation.IsValid)
        {
            throw new SaleValidationException(validation.ErrorSummary, validation);
        }

        if (!request.RefundConfirmed)
        {
            throw new InvalidOperationException(
                "Refund handling must be explicitly confirmed before voiding a completed sale. " +
                "Note: recording a refund updates internal records only and does not transfer funds via an external payment gateway.");
        }

        // 3. Load persisted sale details & evaluate stock return policy before opening transaction
        SaleDetailsDto? details = await _saleRepository
            .GetSaleDetailsByIdAsync(request.SaleId, cancellationToken)
            .ConfigureAwait(false);

        if (details is null)
        {
            throw new InvalidOperationException($"Sale (ID {request.SaleId}) was not found.");
        }

        if (details.Status == SaleStatus.Voided)
        {
            throw new InvalidOperationException($"Invoice '{details.InvoiceNumber}' has already been voided.");
        }

        SaleVoidReturnPolicyResult returnPolicyDecision = _voidReturnPolicy.EvaluateStockReturn(details, request);
        if (!returnPolicyDecision.IsStockReturnAllowed)
        {
            throw new InvalidOperationException(
                returnPolicyDecision.DenialMessage ?? DefaultSupervisedSaleVoidReturnPolicy.StockReturnBlockedMessage);
        }

        string trimmedReason = request.Reason.Trim();
        string actorTag = string.IsNullOrWhiteSpace(_sessionService.Username) ? $"User #{adminUserId}" : _sessionService.Username;

        using IDisposable pendingOp = _pendingOperationTracker.BeginOperation($"Void Sale {details.InvoiceNumber}");

        await using ISaleTransactionScope scope = await _transactionFactory
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        bool committed = false;
        try
        {
            // 4. Lock sale row exclusively to prevent concurrent duplicate voids / double restocking
            Sale? lockedSale = await _saleRepository
                .LockSaleForUpdateAsync(scope.Connection, scope.Transaction, request.SaleId, cancellationToken)
                .ConfigureAwait(false);

            if (lockedSale is null)
            {
                throw new InvalidOperationException($"Sale (ID {request.SaleId}) was not found.");
            }

            if (lockedSale.Status == SaleStatus.Voided)
            {
                throw new InvalidOperationException(
                    $"Invoice '{lockedSale.InvoiceNumber}' has already been voided by another operation.");
            }

            // 5. Append void audit note (truncated safely to fit VARCHAR(500) without losing original notes)
            string auditSuffix = $"[VOIDED by {actorTag} on {DateTime.Now:yyyy-MM-dd HH:mm}: {trimmedReason}]";
            string combinedNotes = string.IsNullOrWhiteSpace(lockedSale.Notes)
                ? auditSuffix
                : $"{lockedSale.Notes} | {auditSuffix}";
            if (combinedNotes.Length > Sale.MaxNotesLength)
            {
                combinedNotes = combinedNotes[..Sale.MaxNotesLength];
            }

            int updatedSales = await _saleRepository
                .UpdateSaleStatusToVoidedAsync(scope.Connection, scope.Transaction, lockedSale.SaleId, combinedNotes, cancellationToken)
                .ConfigureAwait(false);

            if (updatedSales != 1)
            {
                throw new InvalidOperationException(
                    $"Invoice '{lockedSale.InvoiceNumber}' could not be voided because its status changed concurrently.");
            }

            // 6. Mark associated PAID payments as REFUNDED (preserves original payment records)
            await _saleRepository
                .UpdatePaymentsStatusToRefundedAsync(scope.Connection, scope.Transaction, lockedSale.SaleId, cancellationToken)
                .ConfigureAwait(false);

            // 7. Restore stock ONLY when explicitly requested AND approved by ISaleVoidReturnPolicy
            //    AND every returned batch is verified unexpired (expiry_date > today)
            if (request.RestoreVerifiedStockToInventory && _voidReturnPolicy.IsStockReturnPolicyApproved)
            {
                DateOnly today = DateOnly.FromDateTime(DateTime.Today);
                foreach (SaleLineDetailsDto item in details.Items.OrderBy(i => i.BatchId))
                {
                    if (item.ExpiryDate <= today)
                    {
                        throw new InvalidOperationException(
                            $"Cannot return batch '{item.BatchNumber}' to sellable inventory because it is expired (expiry {item.ExpiryDate:yyyy-MM-dd}). " +
                            "Void the sale without restocking instead.");
                    }

                    string returnReason = $"Voided invoice {lockedSale.InvoiceNumber}: {trimmedReason}";
                    if (returnReason.Length > 255)
                    {
                        returnReason = returnReason[..255];
                    }

                    await _inventoryStockService
                        .RestoreStockForVoidedSaleAsync(
                            scope.Connection,
                            scope.Transaction,
                            item.BatchId,
                            item.Quantity,
                            lockedSale.SaleId,
                            adminUserId,
                            returnReason,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            // 8. Re-verify session before committing
            if (!_sessionService.HasValidSession() || _sessionService.UserId != adminUserId)
            {
                throw new AuthorizationDeniedException("Administrator session expired before void completed. Transaction rolled back.");
            }

            await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
            committed = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException and not SaleValidationException)
        {
            if (!committed)
            {
                await SafeRollbackAsync(scope).ConfigureAwait(false);
            }

            throw SalesExceptionHelper.TranslateException(ex, "sale void");
        }
        catch
        {
            if (!committed)
            {
                await SafeRollbackAsync(scope).ConfigureAwait(false);
            }

            throw;
        }
    }

    public async Task<IReadOnlyList<SaleListItem>> SearchSalesAsync(
        SaleSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        SaleSearchCriteria scoped = await ApplyRoleScopeAsync(criteria, cancellationToken).ConfigureAwait(false);
        try
        {
            return await _saleRepository.SearchSalesAsync(scoped, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "sales history");
        }
    }

    public async Task<SaleHistorySummaryDto> GetSalesHistorySummaryAsync(
        SaleSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        SaleSearchCriteria scoped = await ApplyRoleScopeAsync(criteria, cancellationToken).ConfigureAwait(false);
        try
        {
            return await _saleRepository.GetSalesHistorySummaryAsync(scoped, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "sales summary");
        }
    }

    public async Task<SaleDetailsDto?> GetSaleDetailsAsync(
        uint saleId,
        CancellationToken cancellationToken = default)
    {
        uint actorUserId = await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ProcessSales, cancellationToken)
            .ConfigureAwait(false);

        if (saleId == 0)
        {
            return null;
        }

        try
        {
            SaleDetailsDto? details = await _saleRepository
                .GetSaleDetailsByIdAsync(saleId, cancellationToken)
                .ConfigureAwait(false);

            if (details is null)
            {
                return null;
            }

            bool canViewFinancialMargins = _authorizationService.HasPermission(Permission.ViewFinancialReports);
            if (!canViewFinancialMargins && details.CashierUserId != actorUserId)
            {
                throw new AuthorizationDeniedException("You can only view details for invoices you processed.");
            }

            if (!canViewFinancialMargins)
            {
                // Defense-in-depth: never expose historical unit acquisition cost to roles lacking Permission.ViewFinancialReports.
                SaleLineDetailsDto[] redactedItems = details.Items
                    .Select(item => item with { UnitPurchasePriceLkr = 0.00m })
                    .ToArray();
                return details with { Items = redactedItems };
            }

            return details;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "sale details");
        }
    }

    public async Task<SaleInvoiceDto?> GetSaleInvoiceAsync(
        uint saleId,
        CancellationToken cancellationToken = default)
    {
        SaleDetailsDto? details = await GetSaleDetailsAsync(saleId, cancellationToken).ConfigureAwait(false);
        if (details is null)
        {
            return null;
        }

        ApplicationSettings settings = _settingsService.CurrentSettings;
        return new SaleInvoiceDto(
            PharmacyName: string.IsNullOrWhiteSpace(settings.PharmacyName) ? "MediCarePharmacy" : settings.PharmacyName.Trim(),
            PharmacyAddress: settings.PharmacyAddress?.Trim() ?? string.Empty,
            PharmacyPhone: settings.PharmacyPhone?.Trim() ?? string.Empty,
            PharmacyEmail: settings.PharmacyEmail?.Trim() ?? string.Empty,
            CurrencyCode: ApplicationSettings.FixedCurrencyCode,
            Sale: details);
    }

    public async Task<IReadOnlyList<SaleListItem>> GetCustomerSalesAsync(
        uint customerId,
        CancellationToken cancellationToken = default)
    {
        return await SearchSalesAsync(new SaleSearchCriteria(CustomerId: customerId), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SaleCustomerFilterItem>> GetHistoryFilterCustomersAsync(
        CancellationToken cancellationToken = default)
    {
        uint actorUserId = await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ProcessSales, cancellationToken)
            .ConfigureAwait(false);

        uint? scopedCashierId = _authorizationService.HasPermission(Permission.ViewFinancialReports)
            ? null
            : actorUserId;

        try
        {
            return await _saleRepository
                .GetFilterCustomersAsync(scopedCashierId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "customer filter options");
        }
    }

    public async Task<IReadOnlyList<SaleCashierFilterItem>> GetHistoryFilterCashiersAsync(
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ProcessSales, cancellationToken)
            .ConfigureAwait(false);

        if (!_authorizationService.HasPermission(Permission.ViewFinancialReports))
        {
            return Array.Empty<SaleCashierFilterItem>();
        }

        try
        {
            return await _saleRepository
                .GetFilterCashiersAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "cashier filter options");
        }
    }

    private async Task<uint> ExecuteCheckoutTransactionAsync(
        SaleCreateRequest request,
        string invoiceNumber,
        uint cashierUserId,
        SystemRole operatorRole,
        List<AggregatedCartMedicine> aggregatedItems,
        decimal normalizedInvoiceDiscount,
        CancellationToken cancellationToken)
    {
        await using ISaleTransactionScope scope = await _transactionFactory
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        bool commitAttempted = false;
        bool committed = false;

        try
        {
            // Step 1: Lock and verify optional customer is active
            if (request.CustomerId.HasValue)
            {
                Customer? lockedCustomer = await _customerRepository
                    .GetByIdForUpdateAsync(scope.Connection, scope.Transaction, request.CustomerId.Value, cancellationToken)
                    .ConfigureAwait(false);

                if (lockedCustomer is null || !lockedCustomer.IsActive)
                {
                    throw new InvalidOperationException(
                        "The selected customer is inactive or no longer exists. Refresh customer selection or proceed as Walk-In Customer.");
                }
            }

            // Step 2: Insert sales header (valid 0.00 placeholders while uncommitted) to obtain sale_id
            DateTime transactionTimestamp = DateTime.Now;
            Sale initialHeader = new()
            {
                InvoiceNumber = invoiceNumber,
                CashierUserId = cashierUserId,
                CustomerId = request.CustomerId,
                SaleDate = transactionTimestamp,
                SubtotalAmount = 0.00m,
                DiscountAmount = 0.00m,
                TotalAmount = 0.00m,
                Status = SaleStatus.Completed,
                Notes = Customer.NormalizeOptionalText(request.Notes)
            };

            uint saleId = await _saleRepository
                .CreateSaleHeaderAsync(scope.Connection, scope.Transaction, initialHeader, cancellationToken)
                .ConfigureAwait(false);

            // Step 3: Process distinct medicines in deterministic ascending MedicineId order
            //         and delegate FEFO locking, stock deduction & SALE_OUT logging to Member 02
            List<SaleLineCalculationResult> lockedLineResults = new(aggregatedItems.Count);
            foreach (AggregatedCartMedicine item in aggregatedItems)
            {
                IReadOnlyList<FefoBatchAllocation> lockedSlices = await _inventoryStockService
                    .DeductStockFefoAsync(
                        scope.Connection,
                        scope.Transaction,
                        item.MedicineId,
                        item.TotalQuantity,
                        saleId,
                        cashierUserId,
                        cancellationToken)
                    .ConfigureAwait(false);

                // Authoritative item discount policy check against locked batch gross
                decimal lockedGross = lockedSlices.Sum(s => _calculationService.CalculateGrossItemAmount(s.AllocatedQuantity, s.UnitSellingPrice));
                DiscountAuthorizationResult itemDiscountDecision = _discountPolicy.EvaluateDiscount(operatorRole, item.TotalItemDiscount, lockedGross);
                if (!itemDiscountDecision.IsAllowed)
                {
                    throw new InvalidOperationException(itemDiscountDecision.ErrorMessage ?? "Item discount is not permitted.");
                }

                SaleLineCalculationResult lineCalc = _calculationService.CalculateLineFromFefoSlices(lockedSlices, item.TotalItemDiscount);
                lockedLineResults.Add(lineCalc);
            }

            // Step 4: Recalculate authoritative invoice totals using locked batch prices
            decimal authoritativeSubtotal = lockedLineResults.Sum(l => l.NetLineTotalLkr);
            SalesValidationResult invDiscCheck = SalesValidationHelper.ValidateInvoiceDiscount(
                authoritativeSubtotal,
                normalizedInvoiceDiscount,
                operatorRole,
                _discountPolicy);

            if (!invDiscCheck.IsValid)
            {
                throw new SaleValidationException(invDiscCheck.ErrorSummary, invDiscCheck);
            }

            SaleTotalsCalculationResult authoritativeTotals = _calculationService.CalculateInvoiceTotals(
                lockedLineResults,
                normalizedInvoiceDiscount);

            // Step 5: Detect concurrent stock/price drift against the approved POS cart preview
            if (request.ExpectedTotalAmountLkr.HasValue)
            {
                decimal expectedRounded = _calculationService.NormalizeMoney(request.ExpectedTotalAmountLkr.Value);
                if (expectedRounded != authoritativeTotals.GrandTotalAmountLkr)
                {
                    throw new SalePriceOrAllocationChangedException(
                        expectedRounded,
                        authoritativeTotals.GrandTotalAmountLkr,
                        $"Stock allocation or batch selling prices changed concurrently (expected {SalesCalculationService.FormatCurrency(expectedRounded)}, " +
                        $"current locked total is {SalesCalculationService.FormatCurrency(authoritativeTotals.GrandTotalAmountLkr)}). " +
                        "Please refresh and review the cart before completing checkout.");
                }
            }

            // Step 6: Validate payment reconciliation against authoritative grand total
            SalesValidationResult paymentValidation = SalesValidationHelper.ValidatePaymentSettlement(
                authoritativeTotals.GrandTotalAmountLkr,
                request.Payments,
                out PaymentSettlementCalculationResult? settlement,
                _calculationService);

            if (!paymentValidation.IsValid || settlement is null)
            {
                throw new SaleValidationException(paymentValidation.ErrorSummary, paymentValidation);
            }

            // Step 7: Insert sale_items preserving historical unit_purchase_price & unit_selling_price
            foreach (SaleLineCalculationResult line in lockedLineResults)
            {
                foreach (FefoPricedSliceResult slice in line.BatchSlices)
                {
                    SaleItem saleItem = new()
                    {
                        SaleId = saleId,
                        BatchId = slice.BatchId,
                        Quantity = slice.Quantity,
                        UnitPurchasePrice = slice.UnitPurchasePriceLkr,
                        UnitSellingPrice = slice.UnitSellingPriceLkr,
                        DiscountAmount = slice.AllocatedDiscountLkr,
                        LineTotal = slice.LineTotalLkr
                    };

                    await _saleRepository
                        .CreateSaleItemAsync(scope.Connection, scope.Transaction, saleItem, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            // Step 8: Update final sales header totals
            await _saleRepository
                .UpdateSaleHeaderTotalsAsync(
                    scope.Connection,
                    scope.Transaction,
                    saleId,
                    authoritativeTotals.SubtotalAmountLkr,
                    authoritativeTotals.InvoiceDiscountAmountLkr,
                    authoritativeTotals.GrandTotalAmountLkr,
                    cancellationToken)
                .ConfigureAwait(false);

            // Step 9: Insert payment records (single or split)
            foreach (PaymentAllocationResult allocation in settlement.Allocations)
            {
                Payment payment = new()
                {
                    SaleId = saleId,
                    PaymentMethod = allocation.PaymentMethod,
                    AmountDue = allocation.AmountDueLkr,
                    AmountPaid = allocation.AmountPaidLkr,
                    ChangeAmount = allocation.ChangeAmountLkr,
                    ReferenceNumber = allocation.ReferenceNumber,
                    PaymentStatus = PaymentStatus.Paid,
                    PaymentDate = transactionTimestamp,
                    ReceivedByUserId = cashierUserId
                };

                await _saleRepository
                    .CreatePaymentAsync(scope.Connection, scope.Transaction, payment, cancellationToken)
                    .ConfigureAwait(false);
            }

            // Step 10: Re-verify session is still active right before commit (prevents mid-checkout expiry commit)
            if (!_sessionService.HasValidSession()
                || !_sessionService.UserId.HasValue
                || _sessionService.UserId.Value != cashierUserId)
            {
                throw new AuthorizationDeniedException("Your session expired before checkout completed. The transaction was rolled back.");
            }

            // Step 11: Commit atomically
            commitAttempted = true;
            await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
            committed = true;

            return saleId;
        }
        catch (Exception ex) when (commitAttempted && !committed)
        {
            // Commit outcome uncertain (e.g., network drop / timeout during CommitAsync) -> verify via invoice_number
            return await ReconcileUncertainCommitAsync(invoiceNumber, ex).ConfigureAwait(false);
        }
        catch
        {
            if (!committed)
            {
                await SafeRollbackAsync(scope).ConfigureAwait(false);
            }

            throw;
        }
    }

    private async Task<uint> ReconcileUncertainCommitAsync(string invoiceNumber, Exception commitException)
    {
        try
        {
            using CancellationTokenSource verifyCts = new(VerificationTimeout);
            SaleDetailsDto? committedSale = await _saleRepository
                .GetSaleDetailsByInvoiceNumberAsync(invoiceNumber, verifyCts.Token)
                .ConfigureAwait(false);

            if (committedSale is not null)
            {
                return committedSale.SaleId;
            }

            // Verified NOT committed -> safe to surface translated failure so operator can retry
            throw SalesExceptionHelper.TranslateException(commitException, "sale checkout commit");
        }
        catch (Exception verifyEx) when (verifyEx is not InvalidOperationException || verifyEx is TimeoutException)
        {
            throw new SaleCommitOutcomeUncertainException(
                invoiceNumber,
                $"Connection was interrupted while finalizing invoice '{invoiceNumber}', and its status could not be verified automatically. " +
                "Click 'Verify Sale Status' before attempting another checkout to prevent duplicate sales or stock deductions.",
                commitException);
        }
    }

    private static async Task SafeRollbackAsync(ISaleTransactionScope scope)
    {
        try
        {
            using CancellationTokenSource rollbackCts = new(RollbackTimeout);
            await scope.RollbackAsync(rollbackCts.Token).ConfigureAwait(false);
        }
        catch
        {
            // Preserve the original failure exception if the connection already closed.
        }
    }

    private void ValidatePreTransactionRequest(
        SaleCreateRequest request,
        SystemRole operatorRole,
        out List<AggregatedCartMedicine> aggregatedItems,
        out decimal normalizedInvoiceDiscount)
    {
        Dictionary<string, string> errors = new(StringComparer.Ordinal);

        if (request.Items is null || request.Items.Count == 0)
        {
            errors[SalesValidationHelper.SaleFields.Items] = "Add at least one medicine to complete a sale.";
        }

        if (request.Payments is null || request.Payments.Count == 0)
        {
            errors[SalesValidationHelper.SaleFields.Payments] = "At least one payment entry is required.";
        }

        SalesValidationResult notesCheck = SalesValidationHelper.ValidateSaleNotes(request.Notes);
        foreach (KeyValuePair<string, string> kv in notesCheck.FieldErrors)
        {
            errors[kv.Key] = kv.Value;
        }

        if (request.InvoiceDiscountAmount < 0m)
        {
            errors[SalesValidationHelper.SaleFields.InvoiceDiscount] = "Invoice discount cannot be negative.";
        }

        if (request.Items is not null)
        {
            for (int i = 0; i < request.Items.Count; i++)
            {
                SaleCartItemRequest? item = request.Items[i];
                if (item is null || item.MedicineId == 0)
                {
                    errors[SalesValidationHelper.SaleFields.Items] = $"Cart item #{i + 1} does not reference a valid medicine.";
                    continue;
                }

                if (item.Quantity <= 0)
                {
                    errors[SalesValidationHelper.SaleFields.Quantity] = $"Cart item #{i + 1} quantity must be greater than zero.";
                }

                if (item.ItemDiscountAmount < 0m)
                {
                    errors[SalesValidationHelper.SaleFields.ItemDiscount] = $"Cart item #{i + 1} discount cannot be negative.";
                }
            }
        }

        // Pre-validate payment syntax & card PAN guard (full total reconciliation occurs inside transaction)
        if (request.Payments is not null)
        {
            foreach (PaymentSettlementRequest? p in request.Payments)
            {
                if (p is null)
                {
                    errors[SalesValidationHelper.SaleFields.Payments] = "Payment entry cannot be null.";
                    continue;
                }

                if (!Enum.IsDefined(p.PaymentMethod))
                {
                    errors[SalesValidationHelper.SaleFields.PaymentMethod] = "Unsupported payment method.";
                }

                if (p.AmountDue < 0m || p.AmountPaid < 0m || p.AmountPaid < p.AmountDue)
                {
                    errors[SalesValidationHelper.SaleFields.AmountPaid] = "Payment amount paid must be greater than or equal to amount due.";
                }

                if (Enum.IsDefined(p.PaymentMethod) && !p.PaymentMethod.AllowsChange() && p.AmountPaid != p.AmountDue)
                {
                    errors[SalesValidationHelper.SaleFields.AmountPaid] =
                        $"{p.PaymentMethod.ToDisplayLabel()} payments must match amount due exactly (zero change allowed).";
                }

                string? refNo = Customer.NormalizeOptionalText(p.ReferenceNumber);
                if (refNo is not null && (refNo.Length > Payment.MaxReferenceNumberLength || SalesValidationHelper.LooksLikeRawCardNumber(refNo)))
                {
                    errors[SalesValidationHelper.SaleFields.ReferenceNumber] =
                        "Payment reference must be 80 characters or fewer and must never contain full card numbers.";
                }
            }
        }

        if (errors.Count > 0)
        {
            SalesValidationResult vr = new(errors);
            throw new SaleValidationException(vr.ErrorSummary, vr);
        }

        normalizedInvoiceDiscount = _calculationService.NormalizeMoney(request.InvoiceDiscountAmount);
        if (operatorRole == SystemRole.Cashier && normalizedInvoiceDiscount > 0m && !_discountPolicy.IsCashierDiscountCapConfigured)
        {
            SalesValidationResult vr = new(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [SalesValidationHelper.SaleFields.InvoiceDiscount] = DefaultRestrictedCashierDiscountPolicy.CashierDiscountBlockedMessage
            });
            throw new SaleValidationException(vr.ErrorSummary, vr);
        }

        aggregatedItems = AggregateCartItems(request.Items!);
    }

    private List<AggregatedCartMedicine> AggregateCartItems(IReadOnlyList<SaleCartItemRequest> items)
    {
        Dictionary<uint, (int Qty, decimal Discount)> byMedicine = new();

        foreach (SaleCartItemRequest item in items)
        {
            decimal normalizedItemDiscount = _calculationService.NormalizeMoney(item.ItemDiscountAmount);
            if (byMedicine.TryGetValue(item.MedicineId, out (int Qty, decimal Discount) current))
            {
                byMedicine[item.MedicineId] = (
                    checked(current.Qty + item.Quantity),
                    _calculationService.NormalizeMoney(checked(current.Discount + normalizedItemDiscount)));
            }
            else
            {
                byMedicine[item.MedicineId] = (item.Quantity, normalizedItemDiscount);
            }
        }

        // Deterministic ascending MedicineId order prevents InnoDB cross-transaction deadlocks.
        return byMedicine
            .OrderBy(kv => kv.Key)
            .Select(kv => new AggregatedCartMedicine(kv.Key, kv.Value.Qty, kv.Value.Discount))
            .ToList();
    }

    private string ResolveInvoiceNumber(string? requestedInvoiceNumber)
    {
        if (string.IsNullOrWhiteSpace(requestedInvoiceNumber))
        {
            return _invoiceNumberGenerator.Generate();
        }

        string trimmed = requestedInvoiceNumber.Trim();
        if (trimmed.Length > Sale.MaxInvoiceNumberLength)
        {
            throw new InvalidOperationException($"Invoice number cannot exceed {Sale.MaxInvoiceNumberLength} characters.");
        }

        return trimmed;
    }

    private static bool IsEquivalentRetry(
        SaleDetailsDto existing,
        SaleCreateRequest request,
        List<AggregatedCartMedicine> aggregatedItems)
    {
        if (existing.CustomerId != request.CustomerId)
        {
            return false;
        }

        Dictionary<uint, int> existingQtyByMed = existing.Items
            .GroupBy(i => i.MedicineId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        if (existingQtyByMed.Count != aggregatedItems.Count)
        {
            return false;
        }

        foreach (AggregatedCartMedicine item in aggregatedItems)
        {
            if (!existingQtyByMed.TryGetValue(item.MedicineId, out int committedQty) || committedQty != item.TotalQuantity)
            {
                return false;
            }
        }

        return true;
    }

    private async Task<SaleSearchCriteria> ApplyRoleScopeAsync(SaleSearchCriteria? criteria, CancellationToken cancellationToken)
    {
        uint actorUserId = await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ProcessSales, cancellationToken)
            .ConfigureAwait(false);

        SaleSearchCriteria baseCriteria = criteria ?? new SaleSearchCriteria();
        bool canViewAll = _authorizationService.HasPermission(Permission.ViewFinancialReports);
        return canViewAll ? baseCriteria : baseCriteria with { CashierUserId = actorUserId };
    }

    private static SaleReceiptResult BuildReceiptFromDetails(SaleDetailsDto details)
    {
        decimal totalPaid = details.Payments.Sum(p => p.AmountPaidLkr);
        decimal totalChange = details.Payments.Sum(p => p.ChangeAmountLkr);
        int totalUnits = details.Items.Sum(i => i.Quantity);

        return new SaleReceiptResult(
            SaleId: details.SaleId,
            InvoiceNumber: details.InvoiceNumber,
            Status: details.Status,
            LineCount: details.Items.Count,
            TotalUnitsSold: totalUnits,
            SubtotalAmountLkr: details.SubtotalAmountLkr,
            DiscountAmountLkr: details.DiscountAmountLkr,
            TotalAmountLkr: details.TotalAmountLkr,
            TotalAmountPaidLkr: totalPaid,
            TotalChangeAmountLkr: totalChange,
            SaleDate: details.SaleDate,
            CashierDisplayName: string.IsNullOrWhiteSpace(details.CashierFullName) ? details.CashierUsername : details.CashierFullName,
            CustomerDisplayName: string.IsNullOrWhiteSpace(details.CustomerName) ? "Walk-In Customer" : details.CustomerName,
            Payments: details.Payments);
    }

    private sealed record AggregatedCartMedicine(uint MedicineId, int TotalQuantity, decimal TotalItemDiscount);
}
