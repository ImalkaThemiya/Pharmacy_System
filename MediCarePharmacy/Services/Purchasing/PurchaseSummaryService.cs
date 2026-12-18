using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Purchasing.Contracts;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Authorized implementation of <see cref="IPurchaseSummaryService"/> providing live
/// RECEIVED-only purchasing KPIs, recently received purchases, and monthly expenditure trends
/// to the shared application Dashboard.
/// </summary>
public sealed class PurchaseSummaryService : IPurchaseSummaryService
{
    private readonly IPurchaseReportRepository _reportRepository;
    private readonly IAuthorizationService _authorizationService;
    private readonly Func<DateOnly> _todayProvider;

    public PurchaseSummaryService(
        IPurchaseReportRepository reportRepository,
        IAuthorizationService? authorizationService = null,
        Func<DateOnly>? todayProvider = null)
    {
        _reportRepository = reportRepository ?? throw new ArgumentNullException(nameof(reportRepository));
        _authorizationService = authorizationService ?? AuthorizationService.Shared;
        _todayProvider = todayProvider ?? (() => DateOnly.FromDateTime(DateTime.Today));
    }

    public async Task<PurchaseDashboardSummary> GetDashboardSummaryAsync(CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ViewPurchaseReports, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _reportRepository
                .GetDashboardSummaryAsync(_todayProvider(), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "purchase dashboard summary");
        }
    }
}
