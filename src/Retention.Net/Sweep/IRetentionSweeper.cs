namespace Retention;

/// <summary>
/// Sweeps expired rows in the primary EF-mapped relational database ONLY. It does NOT touch backups, replicas, transaction
/// logs, caches, search indexes, queues, blob stores or warehouses, and makes no "deleted everywhere" claim.
/// </summary>
public interface IRetentionSweeper
{
    /// <summary>Dry run. Reads only; opens no transaction, takes no lock, writes nothing.</summary>
    Task<RetentionPlan> PlanAsync(CancellationToken ct = default);

    Task<RetentionReceipt> ExecuteAsync(RetentionPlan plan, ExecuteOptions options, CancellationToken ct = default);
}
