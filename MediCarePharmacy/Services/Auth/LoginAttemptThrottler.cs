namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// In-memory per-process failed-login throttler.
/// Limitations: state is stored in memory per application process, resets on restart,
/// and is not synchronized across separate client workstations.
/// </summary>
internal sealed class LoginAttemptThrottler
{
    public const int DefaultMaxFailedAttempts = 5;
    public static readonly TimeSpan DefaultLockoutDuration = TimeSpan.FromSeconds(60);

    private readonly Lock _syncLock = new();
    private readonly Dictionary<string, AttemptState> _attemptsByUsername = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _maxFailedAttempts;
    private readonly TimeSpan _lockoutDuration;
    private readonly TimeProvider _timeProvider;

    public LoginAttemptThrottler(
        int maxFailedAttempts = DefaultMaxFailedAttempts,
        TimeSpan? lockoutDuration = null,
        TimeProvider? timeProvider = null)
    {
        if (maxFailedAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFailedAttempts), "Max failed attempts must be at least 1.");
        }

        TimeSpan resolvedDuration = lockoutDuration ?? DefaultLockoutDuration;
        if (resolvedDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lockoutDuration), "Lockout duration must be positive.");
        }

        _maxFailedAttempts = maxFailedAttempts;
        _lockoutDuration = resolvedDuration;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool IsThrottled(string normalizedUsername, out TimeSpan remainingWait)
    {
        remainingWait = TimeSpan.Zero;

        if (string.IsNullOrWhiteSpace(normalizedUsername))
        {
            return false;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        lock (_syncLock)
        {
            if (!_attemptsByUsername.TryGetValue(normalizedUsername, out AttemptState? state))
            {
                return false;
            }

            if (state.LockedUntilUtc.HasValue)
            {
                if (now < state.LockedUntilUtc.Value)
                {
                    remainingWait = state.LockedUntilUtc.Value - now;
                    return true;
                }

                _attemptsByUsername.Remove(normalizedUsername);
            }

            return false;
        }
    }

    public void RecordFailure(string normalizedUsername)
    {
        if (string.IsNullOrWhiteSpace(normalizedUsername))
        {
            return;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        lock (_syncLock)
        {
            if (!_attemptsByUsername.TryGetValue(normalizedUsername, out AttemptState? state))
            {
                state = new AttemptState();
                _attemptsByUsername[normalizedUsername] = state;
            }
            else if (state.LockedUntilUtc.HasValue && now >= state.LockedUntilUtc.Value)
            {
                state.FailedCount = 0;
                state.LockedUntilUtc = null;
            }

            state.FailedCount++;
            if (state.FailedCount >= _maxFailedAttempts)
            {
                state.LockedUntilUtc = now + _lockoutDuration;
            }
        }
    }

    public void Reset(string normalizedUsername)
    {
        if (string.IsNullOrWhiteSpace(normalizedUsername))
        {
            return;
        }

        lock (_syncLock)
        {
            _attemptsByUsername.Remove(normalizedUsername);
        }
    }

    private sealed class AttemptState
    {
        public int FailedCount { get; set; }

        public DateTimeOffset? LockedUntilUtc { get; set; }
    }
}
