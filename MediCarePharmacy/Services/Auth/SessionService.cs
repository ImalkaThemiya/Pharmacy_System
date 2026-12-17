using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Thread-safe runtime session store shared across all application modules.
/// Only <see cref="ISessionInitializer"/> (internal to authentication services) can establish a session.
/// </summary>
public sealed class SessionService : ISessionService, ISessionInitializer
{
    private static readonly Lazy<SessionService> SharedInstance =
        new(() => new SessionService());

    private readonly Lock _syncLock = new();
    private AuthenticatedSession? _currentSession;

    internal SessionService()
    {
    }

    /// <summary>
    /// Single shared session instance for the application runtime.
    /// </summary>
    public static SessionService Shared => SharedInstance.Value;

    public event EventHandler? SessionChanged;

    public bool IsAuthenticated => HasValidSession();

    public AuthenticatedSession? CurrentSession
    {
        get
        {
            lock (_syncLock)
            {
                return _currentSession;
            }
        }
    }

    public uint? UserId => CurrentSession?.UserId;

    public string? Username => CurrentSession?.Username;

    public string? FullName => CurrentSession?.FullName;

    public uint? RoleId => CurrentSession?.RoleId;

    public string? RoleName => CurrentSession?.RoleName;

    public DateTime? AuthenticatedAtUtc => CurrentSession?.AuthenticatedAtUtc;

    public User? GetCurrentUser()
    {
        lock (_syncLock)
        {
            return _currentSession?.User;
        }
    }

    public bool HasValidSession()
    {
        lock (_syncLock)
        {
            return _currentSession is not null
                && _currentSession.UserId > 0
                && _currentSession.User.IsActive
                && _currentSession.User.IsRoleActive;
        }
    }

    public void ClearSession()
    {
        bool changed;

        lock (_syncLock)
        {
            changed = _currentSession is not null;
            _currentSession = null;
        }

        if (changed)
        {
            OnSessionChanged();
        }
    }

    void ISessionInitializer.InitializeSession(User authenticatedUser, DateTime authenticatedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(authenticatedUser);

        if (authenticatedUser.UserId == 0)
        {
            throw new ArgumentException("Authenticated user must have a valid user ID.", nameof(authenticatedUser));
        }

        if (string.IsNullOrWhiteSpace(authenticatedUser.Username))
        {
            throw new ArgumentException("Authenticated user must have a username.", nameof(authenticatedUser));
        }

        if (string.IsNullOrWhiteSpace(authenticatedUser.RoleName))
        {
            throw new ArgumentException("Authenticated user must have an assigned role.", nameof(authenticatedUser));
        }

        if (!authenticatedUser.IsActive || !authenticatedUser.IsRoleActive)
        {
            throw new InvalidOperationException("Cannot initialize a session for an inactive user or inactive role.");
        }

        AuthenticatedSession newSession = new(authenticatedUser, authenticatedAtUtc);

        lock (_syncLock)
        {
            _currentSession = newSession;
        }

        OnSessionChanged();
    }

    private void OnSessionChanged() => SessionChanged?.Invoke(this, EventArgs.Empty);
}
