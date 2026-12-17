using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Authenticates staff users against MySQL and initializes the runtime session upon success.
/// </summary>
public interface IAuthenticationService
{
    Task<AuthenticationResult> AuthenticateAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default);
}
