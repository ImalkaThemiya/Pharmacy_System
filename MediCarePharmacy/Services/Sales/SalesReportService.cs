using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Auth;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Business-service implementation of <see cref="ISalesReportService"/>.
/// Strictly restricts all store-wide financial, payment, COGS, gross profit, and voided-transaction
/// reports to <see cref="Permission.ViewFinancialReports"/> (Administrator) using live session
/// revalidation before any MySQL query runs.
/// </summary>
public sealed class SalesReportService : ISalesReportService
{
    private readonly ISalesReportRepository _reportRepository;
    private readonly IAuthorizationService _authorizationService;
    private readonly ISessionService _sessionService;

    public SalesReportService(
        ISalesReportRepository reportRepository,
        IAuthorizationService authorizationService,
        ISessionService sessionService)
    {
        _reportRepository = reportRepository ?? throw new ArgumentNullException(nameof(reportRepository));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
    }

    public async Task<SalesFinancialSummary> GetFinancialSummaryAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        await RequireFinancialReportAccessAsync(cancellationToken).ConfigureAwait(false);
        SalesReportFilter validated = ValidateFilter(filter);

        try
        {
            return await _reportRepository
                .GetFinancialSummaryAsync(validated, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "financial summary report");
        }
    }

    public async Task<IReadOnlyList<SalesPeriodReportItem>> GetPeriodBreakdownAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        await RequireFinancialReportAccessAsync(cancellationToken).ConfigureAwait(false);
        SalesReportFilter validated = ValidateFilter(filter);

        try
        {
            return await _reportRepository
                .GetPeriodBreakdownAsync(validated, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "sales period report");
        }
    }

    public async Task<IReadOnlyList<MedicineSalesReportItem>> GetMedicineSalesReportAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        await RequireFinancialReportAccessAsync(cancellationToken).ConfigureAwait(false);
        SalesReportFilter validated = ValidateFilter(filter);

        try
        {
            return await _reportRepository
                .GetMedicineSalesReportAsync(validated, topLimit: null, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "medicine sales report");
        }
    }

    public async Task<IReadOnlyList<MedicineSalesReportItem>> GetBestSellingMedicinesAsync(
        SalesReportFilter filter,
        int topLimit = 20,
        CancellationToken cancellationToken = default)
    {
        await RequireFinancialReportAccessAsync(cancellationToken).ConfigureAwait(false);
        SalesReportFilter validated = ValidateFilter(filter);
        int boundedLimit = Math.Clamp(topLimit, 1, 100);

        try
        {
            return await _reportRepository
                .GetMedicineSalesReportAsync(validated, topLimit: boundedLimit, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "best-selling medicines report");
        }
    }

    public async Task<IReadOnlyList<CashierSalesReportItem>> GetCashierSalesReportAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        await RequireFinancialReportAccessAsync(cancellationToken).ConfigureAwait(false);
        SalesReportFilter validated = ValidateFilter(filter);

        try
        {
            return await _reportRepository
                .GetCashierSalesReportAsync(validated, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "cashier sales report");
        }
    }

    public async Task<IReadOnlyList<PaymentMethodSummaryItem>> GetPaymentMethodSummaryAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        await RequireFinancialReportAccessAsync(cancellationToken).ConfigureAwait(false);
        SalesReportFilter validated = ValidateFilter(filter);

        try
        {
            return await _reportRepository
                .GetPaymentMethodSummaryAsync(validated, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "payment method report");
        }
    }

    public async Task<VoidedTransactionsReportDto> GetVoidedTransactionsReportAsync(
        SalesReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        await RequireFinancialReportAccessAsync(cancellationToken).ConfigureAwait(false);
        SalesReportFilter validated = ValidateFilter(filter);

        try
        {
            return await _reportRepository
                .GetVoidedTransactionsReportAsync(validated, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "voided transactions report");
        }
    }

    public async Task<CashierShiftSummaryDto> GetOwnShiftSummaryAsync(
        DateOnly? shiftDate = null,
        CancellationToken cancellationToken = default)
    {
        uint actorUserId = await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ProcessSales, cancellationToken)
            .ConfigureAwait(false);

        string displayName = !string.IsNullOrWhiteSpace(_sessionService.FullName)
            ? _sessionService.FullName!
            : (_sessionService.Username ?? $"User #{actorUserId}");

        DateOnly effectiveDate = shiftDate ?? DateOnly.FromDateTime(DateTime.Today);

        try
        {
            return await _reportRepository
                .GetCashierShiftSummaryAsync(actorUserId, displayName, effectiveDate, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "cashier shift summary");
        }
    }

    private async Task RequireFinancialReportAccessAsync(CancellationToken cancellationToken)
    {
        await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ViewFinancialReports, cancellationToken)
            .ConfigureAwait(false);
    }

    private static SalesReportFilter ValidateFilter(SalesReportFilter? filter)
    {
        SalesReportFilter eff = filter ?? new SalesReportFilter();
        if (eff.StartDate.HasValue && eff.EndDate.HasValue && eff.StartDate.Value > eff.EndDate.Value)
        {
            throw new ArgumentException("Start Date cannot be later than End Date.", nameof(filter));
        }

        return eff;
    }
}
