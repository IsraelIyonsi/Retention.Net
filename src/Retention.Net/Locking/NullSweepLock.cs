namespace Retention;

internal interface IUnguardedLock
{
}

/// <summary>
/// Default lock: acquires unconditionally (single-instance assumption) and warns ONCE per instance that no distributed lock
/// is configured. Register your own ISweepLock (DB advisory lock, Redis, blob lease) for multi-instance safety.
/// </summary>
public sealed class NullSweepLock : ISweepLock, IUnguardedLock
{
    private readonly Action<string>? _warn;
    private int _warned;

    public NullSweepLock(Action<string>? warn = null) => _warn = warn;

    public ValueTask<ISweepLockHandle?> TryAcquireAsync(string resource, CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _warned, 1) == 0)
        {
            _warn?.Invoke(RetentionConstants.NoDistributedLockWarning);
        }

        return ValueTask.FromResult<ISweepLockHandle?>(NoOpHandle.Instance);
    }

    private sealed class NoOpHandle : ISweepLockHandle
    {
        public static readonly NoOpHandle Instance = new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
