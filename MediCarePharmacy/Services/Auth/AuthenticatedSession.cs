using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Describes why an authenticated session ended.
/// </summary>
public enum SessionEndReason
{
    None = 0,
    UserLogout = 1,
    InactivityTimeout = 2,
    CredentialsChanged = 3,
    AccountOrRoleInvalidated = 4
}

/// <summary>
/// Immutable, credential-free snapshot of the currently authenticated user session.
/// </summary>
public sealed class AuthenticatedSession
{
    internal AuthenticatedSession(User user, DateTime authenticatedAtUtc, DateTime? lastActivityAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(user);

        User = new User
        {
            UserId = user.UserId,
            RoleId = user.RoleId,
            RoleName = user.RoleName,
            IsRoleActive = user.IsRoleActive,
            Username = user.Username,
            FullName = user.FullName,
            Email = user.Email,
            Phone = user.Phone,
            IsActive = user.IsActive,
            LastLoginAt = user.LastLoginAt,
            CreatedAt = user.CreatedAt,
            UpdatedAt = user.UpdatedAt
        };
        AuthenticatedAtUtc = authenticatedAtUtc;
        LastActivityAtUtc = lastActivityAtUtc ?? authenticatedAtUtc;
    }

    public User User { get; }

    public uint UserId => User.UserId;

    public string Username => User.Username;

    public string FullName => User.FullName;

    public uint RoleId => User.RoleId;

    public string RoleName => User.RoleName;

    public DateTime AuthenticatedAtUtc { get; }

    public DateTime LastActivityAtUtc { get; internal set; }
}
