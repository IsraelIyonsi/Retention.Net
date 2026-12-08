namespace Retention;

/// <summary>
/// Bring-your-own legal hold. A hold beats retention: a held row is never swept. Checked first, per batch. A throwing or
/// timed-out check is treated as "all candidate keys held" (fail closed): the batch is skipped.
/// </summary>
public interface IRetentionLegalHold
{
    /// <summary>Returns the subset of <paramref name="candidateKeys"/> that are under legal hold and must NOT be swept.</summary>
    ValueTask<IReadOnlyCollection<object>> FilterHeldAsync(Type entityType, IReadOnlyCollection<object> candidateKeys, CancellationToken ct = default);
}
