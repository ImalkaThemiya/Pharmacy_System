using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Internal capability interface used exclusively by the authentication service
/// to initialize an authenticated session after credential verification succeeds.
/// </summary>
internal interface ISessionInitializer
{
    void InitializeSession(User authenticatedUser, DateTime authenticatedAtUtc);
}
