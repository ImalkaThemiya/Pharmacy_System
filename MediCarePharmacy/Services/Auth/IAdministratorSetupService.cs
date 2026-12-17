using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Manages startup initialization checks and atomic first-time Administrator provisioning.
/// </summary>
public interface IAdministratorSetupService
{
    Task<SystemInitializationCheckResult> CheckInitializationStatusAsync(
        CancellationToken cancellationToken = default);

    IReadOnlyDictionary<string, string> ValidateSetupRequest(AdministratorSetupRequest request);

    Task<AdministratorSetupResult> ProvisionFirstAdministratorAsync(
        AdministratorSetupRequest request,
        CancellationToken cancellationToken = default);
}
