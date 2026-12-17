using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Public read-only and logout contract for the application's shared runtime session.
/// Session creation is intentionally excluded from this interface so UI components
/// cannot create privileged sessions without successful authentication.
/// </summary>
public interface ISessionService
{
    bool IsAuthenticated { get; }

    AuthenticatedSession? CurrentSession { get; }

    uint? UserId { get; }

    string? Username { get; }

    string? FullName { get; }

    uint? RoleId { get; }

    string? RoleName { get; }

    DateTime? AuthenticatedAtUtc { get; }

    event EventHandler? SessionChanged;

    User? GetCurrentUser();

    bool HasValidSession();

    void ClearSession();
}
