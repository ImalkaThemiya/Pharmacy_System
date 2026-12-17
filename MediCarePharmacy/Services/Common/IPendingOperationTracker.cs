namespace MediCarePharmacy.Services.Common;

/// <summary>
/// Tracks in-flight database transactions or critical business operations across modules
/// so inactivity timeout and logout do not silently interrupt active work.
/// </summary>
public interface IPendingOperationTracker
{
    bool HasActiveOperations { get; }

    int ActiveOperationCount { get; }

    event EventHandler? ActiveOperationsChanged;

    IDisposable BeginOperation(string? operationName = null);
}

/// <summary>
/// Thread-safe runtime tracker for active database/business operations.
/// </summary>
public sealed class PendingOperationTracker : IPendingOperationTracker
{
    private static readonly Lazy<PendingOperationTracker> SharedInstance =
        new(() => new PendingOperationTracker());

    private readonly Lock _syncLock = new();
    private int _activeCount;

    public static PendingOperationTracker Shared => SharedInstance.Value;

    public event EventHandler? ActiveOperationsChanged;

    public bool HasActiveOperations
    {
        get
        {
            lock (_syncLock)
            {
                return _activeCount > 0;
            }
        }
    }

    public int ActiveOperationCount
    {
        get
        {
            lock (_syncLock)
            {
                return _activeCount;
            }
        }
    }

    public IDisposable BeginOperation(string? operationName = null)
    {
        lock (_syncLock)
        {
            _activeCount++;
        }

        ActiveOperationsChanged?.Invoke(this, EventArgs.Empty);
        return new OperationScope(this);
    }

    private void EndOperation()
    {
        lock (_syncLock)
        {
            if (_activeCount > 0)
            {
                _activeCount--;
            }
        }

        ActiveOperationsChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class OperationScope : IDisposable
    {
        private PendingOperationTracker? _owner;

        public OperationScope(PendingOperationTracker owner)
        {
            _owner = owner;
        }

        public void Dispose()
        {
            PendingOperationTracker? owner = Interlocked.Exchange(ref _owner, null);
            owner?.EndOperation();
        }
    }
}
