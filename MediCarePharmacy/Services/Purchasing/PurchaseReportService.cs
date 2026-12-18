using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Auth;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Authorized business-logic service implementing <see cref="IPurchaseReportService"/>.
/// Enforces <see cref="Permission.ViewPurchaseReports"/> via <see cref="IAuthorizationService"/>,
/// validates date ranges, enforces RECEIVED-only financial reporting semantics, and translates
/// database errors without exposing credentials or SQL statements.
/// </summary>
public sealed class PurchaseReportService : IPurchaseReportService
{
    private readonly IPurchaseReportRepository _reportRepository;
    private readonly IAuthorizationService _authorizationService;

    public PurchaseReportService(
        IPurchaseReportRepository reportRepository,
        IAuthorizationService? authorizationService = null)
    {
        _reportRepository = reportRepository ?? throw new ArgumentNullException(nameof(reportRepository));
        _authorizationService = authorizationService ?? AuthorizationService.Shared;
    }

    public async Task<PurchaseExpenditureSummary> GetExpenditureSummaryAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        PurchaseReportFilter normalized = ValidateAndNormalizeFilter(filter);
        await _authorizationService
            .RequirePermissionAsync(Permission.ViewPurchaseReports, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _reportRepository
                .GetExpenditureSummaryAsync(normalized, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "purchase expenditure summary");
        }
    }

    public async Task<IReadOnlyList<PurchasePeriodReportItem>> GetPeriodBreakdownAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        PurchaseReportFilter normalized = ValidateAndNormalizeFilter(filter);
        await _authorizationService
            .RequirePermissionAsync(Permission.ViewPurchaseReports, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _reportRepository
                .GetPeriodBreakdownAsync(normalized, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "purchase period breakdown");
        }
    }

    public async Task<IReadOnlyList<SupplierPurchaseReportItem>> GetSupplierPurchaseReportAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        PurchaseReportFilter normalized = ValidateAndNormalizeFilter(filter);
        await _authorizationService
            .RequirePermissionAsync(Permission.ViewPurchaseReports, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _reportRepository
                .GetSupplierSummaryReportAsync(normalized, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "supplier purchase report");
        }
    }

    public async Task<IReadOnlyList<MedicinePurchaseReportItem>> GetMedicinePurchaseReportAsync(
        PurchaseReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        PurchaseReportFilter normalized = ValidateAndNormalizeFilter(filter);
        await _authorizationService
            .RequirePermissionAsync(Permission.ViewPurchaseReports, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _reportRepository
                .GetMedicineSummaryReportAsync(normalized, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "medicine purchasing report");
        }
    }

    public async Task<IReadOnlyList<PurchaseSupplierFilterItem>> GetReportFilterSuppliersAsync(
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ViewPurchaseReports, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _reportRepository
                .GetReportFilterSuppliersAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "report supplier filters");
        }
    }

    public async Task<IReadOnlyList<PurchaseMedicineFilterItem>> GetReportFilterMedicinesAsync(
        CancellationToken cancellationToken = default)
    {
        await _authorizationService
            .RequirePermissionAsync(Permission.ViewPurchaseReports, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await _reportRepository
                .GetReportFilterMedicinesAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AuthorizationDeniedException)
        {
            throw PurchasingExceptionHelper.TranslateException(ex, "report medicine filters");
        }
    }

    private static PurchaseReportFilter ValidateAndNormalizeFilter(PurchaseReportFilter? filter)
    {
        PurchaseReportFilter effective = filter ?? new PurchaseReportFilter();

        if (effective.StartDate.HasValue
            && effective.EndDate.HasValue
            && effective.StartDate.Value > effective.EndDate.Value)
        {
            throw new InvalidOperationException("From Date cannot be later than To Date.");
        }

        // Financial reports strictly include RECEIVED purchases only.
        return effective with { StatusFilter = PurchaseStatus.Received };
    }
}
