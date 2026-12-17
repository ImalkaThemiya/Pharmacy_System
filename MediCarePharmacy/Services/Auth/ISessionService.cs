using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Public read-only, activity-tracking, and logout contract for the application's shared runtime session.
/// Session creation is intentionally excluded from this interface so UI components
/// cannot create privileged sessions without successful authentication.
/// </summary>
public interface ISessionService
{
    bool IsAuthenticated { get; }

    bool IsExpired { get; }

    AuthenticatedSession? CurrentSession { get; }

    uint? UserId { get; }

    string? Username { get; }

    string? FullName { get; }

    uint? RoleId { get; }

    string? RoleName { get; }

    DateTime? AuthenticatedAtUtc { get; }

    DateTime? LastActivityAtUtc { get; }

    SessionEndReason LastEndReason { get; }

    event EventHandler? SessionChanged;

    User? GetCurrentUser();

    bool HasValidSession();

    void RecordActivity();

    bool IsSessionExpired(TimeSpan inactivityTimeout);

    TimeSpan? GetRemainingTime(TimeSpan inactivityTimeout);

    void ExpireSession();

    void ClearSession();

    void ClearSession(SessionEndReason reason);
}
