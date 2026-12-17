using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Thread-safe runtime session store shared across all application modules.
/// Only <see cref="ISessionInitializer"/> (internal to authentication services) can establish a session.
/// </summary>
public sealed class SessionService : ISessionService, ISessionInitializer
{
    private static readonly Lazy<SessionService> SharedInstance =
        new(() => new SessionService(TimeProvider.System));

    private readonly Lock _syncLock = new();
    private readonly TimeProvider _timeProvider;
    private AuthenticatedSession? _currentSession;
    private bool _isExpired;
    private SessionEndReason _lastEndReason = SessionEndReason.None;

    internal SessionService()
        : this(TimeProvider.System)
    {
    }

    internal SessionService(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    /// <summary>
    /// Single shared session instance for the application runtime.
    /// </summary>
    public static SessionService Shared => SharedInstance.Value;

    public event EventHandler? SessionChanged;

    public bool IsAuthenticated => HasValidSession();

    public bool IsExpired
    {
        get
        {
            lock (_syncLock)
            {
                return _isExpired;
            }
        }
    }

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

    public DateTime? LastActivityAtUtc
    {
        get
        {
            lock (_syncLock)
            {
                return _currentSession?.LastActivityAtUtc;
            }
        }
    }

    public SessionEndReason LastEndReason
    {
        get
        {
            lock (_syncLock)
            {
                return _lastEndReason;
            }
        }
    }

    public User? GetCurrentUser()
    {
        lock (_syncLock)
        {
            return _isExpired ? null : _currentSession?.User;
        }
    }

    public bool HasValidSession()
    {
        lock (_syncLock)
        {
            return !_isExpired
                && _currentSession is not null
                && _currentSession.UserId > 0
                && _currentSession.User.IsActive
                && _currentSession.User.IsRoleActive;
        }
    }

    public void RecordActivity()
    {
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        lock (_syncLock)
        {
            if (_isExpired || _currentSession is null)
            {
                return;
            }

            if (nowUtc > _currentSession.LastActivityAtUtc)
            {
                _currentSession.LastActivityAtUtc = nowUtc;
            }
        }
    }

    public bool IsSessionExpired(TimeSpan inactivityTimeout)
    {
        if (inactivityTimeout <= TimeSpan.Zero)
        {
            return true;
        }

        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        lock (_syncLock)
        {
            if (_isExpired)
            {
                return true;
            }

            if (_currentSession is null)
            {
                return false;
            }

            return nowUtc - _currentSession.LastActivityAtUtc >= inactivityTimeout;
        }
    }

    public TimeSpan? GetRemainingTime(TimeSpan inactivityTimeout)
    {
        if (inactivityTimeout <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        lock (_syncLock)
        {
            if (_isExpired)
            {
                return TimeSpan.Zero;
            }

            if (_currentSession is null)
            {
                return null;
            }

            TimeSpan elapsed = nowUtc - _currentSession.LastActivityAtUtc;
            TimeSpan remaining = inactivityTimeout - elapsed;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    public void ExpireSession()
    {
        bool changed;

        lock (_syncLock)
        {
            changed = _currentSession is not null || !_isExpired;
            _currentSession = null;
            _isExpired = true;
            _lastEndReason = SessionEndReason.InactivityTimeout;
        }

        if (changed)
        {
            OnSessionChanged();
        }
    }

    public void ClearSession() => ClearSession(SessionEndReason.UserLogout);

    public void ClearSession(SessionEndReason reason)
    {
        bool changed;

        lock (_syncLock)
        {
            changed = _currentSession is not null || _isExpired;
            _currentSession = null;
            _isExpired = false;
            _lastEndReason = reason;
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

        DateTime activityUtc = _timeProvider.GetUtcNow().UtcDateTime;
        if (activityUtc < authenticatedAtUtc)
        {
            activityUtc = authenticatedAtUtc;
        }

        AuthenticatedSession newSession = new(authenticatedUser, authenticatedAtUtc, activityUtc);

        lock (_syncLock)
        {
            _currentSession = newSession;
            _isExpired = false;
            _lastEndReason = SessionEndReason.None;
        }

        OnSessionChanged();
    }

    private void OnSessionChanged() => SessionChanged?.Invoke(this, EventArgs.Empty);
}
