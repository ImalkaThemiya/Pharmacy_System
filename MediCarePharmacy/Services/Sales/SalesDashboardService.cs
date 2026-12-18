using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Sales.Contracts;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Concrete implementation of <see cref="ISalesDashboardService"/> providing live role-scoped
/// MySQL dashboard metrics.
/// Administrator metrics enforce <see cref="Permission.ViewFinancialReports"/>; Cashier/Pharmacist
/// own-shift counter summaries enforce <see cref="Permission.ProcessSales"/> and strictly scope
/// queries to the authenticated user's <c>UserId</c> without COGS or gross profit.
/// </summary>
public sealed class SalesDashboardService : ISalesDashboardService
{
    private readonly ISalesReportRepository _reportRepository;
    private readonly IAuthorizationService _authorizationService;
    private readonly ISessionService _sessionService;

    public SalesDashboardService(
        ISalesReportRepository reportRepository,
        IAuthorizationService authorizationService,
        ISessionService sessionService)
    {
        _reportRepository = reportRepository ?? throw new ArgumentNullException(nameof(reportRepository));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
    }

    public async Task<SalesDashboardSummary> GetAdminDashboardSummaryAsync(
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequireAuthenticatedUserIdAsync(Permission.ViewFinancialReports, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _reportRepository
                .GetAdminDashboardSummaryAsync(DateOnly.FromDateTime(DateTime.Today), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw SalesExceptionHelper.TranslateException(ex, "sales dashboard summary");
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
            throw SalesExceptionHelper.TranslateException(ex, "cashier shift dashboard summary");
        }
    }
}
