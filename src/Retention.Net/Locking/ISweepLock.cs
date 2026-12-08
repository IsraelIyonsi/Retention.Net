namespace Retention;

public interface ISweepLock
{
    /// <summary>Tries to acquire the named sweep lock. Returns null when another holder has it (the caller skips this run).</summary>
    ValueTask<ISweepLockHandle?> TryAcquireAsync(string resource, CancellationToken ct = default);
}
