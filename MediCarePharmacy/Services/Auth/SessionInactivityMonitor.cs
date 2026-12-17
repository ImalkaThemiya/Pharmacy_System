using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Common;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Event arguments raised when an active session enters the pre-expiration warning window.
/// </summary>
public sealed class InactivityWarningEventArgs : EventArgs
{
    public InactivityWarningEventArgs(TimeSpan remainingTime)
    {
        RemainingTime = remainingTime;
    }

    public TimeSpan RemainingTime { get; }
}

/// <summary>
/// Deterministic inactivity monitor evaluating genuine user activity against the configured
/// workstation timeout. Defers automatic expiration while an active database transaction
/// or critical business operation is in progress.
/// </summary>
public sealed class SessionInactivityMonitor : IDisposable
{
    private readonly ISessionService _sessionService;
    private readonly ISettingsService _settingsService;
    private readonly IPendingOperationTracker _pendingOperationTracker;
    private readonly TimeSpan _warningWindow;
    private readonly Lock _syncLock = new();

    private TimeSpan? _timeoutOverride;
    private bool _isWarningShown;
    private bool _isDisposed;

    public SessionInactivityMonitor(
        ISessionService sessionService,
        ISettingsService settingsService,
        IPendingOperationTracker pendingOperationTracker,
        TimeSpan? warningWindow = null,
        TimeSpan? timeoutOverride = null)
    {
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _pendingOperationTracker = pendingOperationTracker ?? throw new ArgumentNullException(nameof(pendingOperationTracker));
        _warningWindow = warningWindow ?? TimeSpan.FromSeconds(60);
        _timeoutOverride = timeoutOverride;

        _sessionService.SessionChanged += OnSessionChanged;
    }

    public event EventHandler<InactivityWarningEventArgs>? InactivityWarningTriggered;

    public event EventHandler? InactivityWarningCleared;

    public event EventHandler? SessionExpiredDueToInactivity;

    public bool IsWarningActive
    {
        get
        {
            lock (_syncLock)
            {
                return _isWarningShown;
            }
        }
    }

    public TimeSpan ConfiguredTimeout
    {
        get
        {
            if (_timeoutOverride.HasValue && _timeoutOverride.Value > TimeSpan.Zero)
            {
                return _timeoutOverride.Value;
            }

            int minutes = _settingsService.CurrentSettings.InactivityTimeoutMinutes;
            return TimeSpan.FromMinutes(minutes);
        }
    }

    public void RecordUserActivity()
    {
        if (_isDisposed || !_sessionService.HasValidSession())
        {
            return;
        }

        _sessionService.RecordActivity();

        bool shouldClearWarning;
        lock (_syncLock)
        {
            shouldClearWarning = _isWarningShown;
            _isWarningShown = false;
        }

        if (shouldClearWarning)
        {
            InactivityWarningCleared?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Evaluates the current session's inactivity status.
    /// Does NOT treat background tasks as user activity.
    /// Defers expiration safely if <see cref="IPendingOperationTracker.HasActiveOperations"/> is true.
    /// </summary>
    public void Evaluate()
    {
        if (_isDisposed || !_sessionService.HasValidSession())
        {
            ClearWarningFlag();
            return;
        }

        TimeSpan timeout = ConfiguredTimeout;
        TimeSpan? remaining = _sessionService.GetRemainingTime(timeout);
        if (!remaining.HasValue)
        {
            return;
        }

        if (remaining.Value <= TimeSpan.Zero)
        {
            if (_pendingOperationTracker.HasActiveOperations)
            {
                // Do not interrupt active database transactions; keep warning state active until transaction completes.
                TriggerWarningIfNeeded(TimeSpan.FromSeconds(1));
                return;
            }

            ClearWarningFlag();
            _sessionService.ExpireSession();
            SessionExpiredDueToInactivity?.Invoke(this, EventArgs.Empty);
            return;
        }

        TimeSpan effectiveWarningWindow = _warningWindow < timeout
            ? _warningWindow
            : TimeSpan.FromTicks(timeout.Ticks / 3);

        if (remaining.Value <= effectiveWarningWindow)
        {
            TriggerWarningIfNeeded(remaining.Value);
        }
    }

    private void TriggerWarningIfNeeded(TimeSpan remaining)
    {
        bool shouldRaise;
        lock (_syncLock)
        {
            shouldRaise = !_isWarningShown;
            _isWarningShown = true;
        }

        if (shouldRaise)
        {
            InactivityWarningTriggered?.Invoke(this, new InactivityWarningEventArgs(remaining));
        }
    }

    private void ClearWarningFlag()
    {
        bool shouldClear;
        lock (_syncLock)
        {
            shouldClear = _isWarningShown;
            _isWarningShown = false;
        }

        if (shouldClear)
        {
            InactivityWarningCleared?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        ClearWarningFlag();
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _sessionService.SessionChanged -= OnSessionChanged;
    }
}
