namespace Retention;

internal interface IHoldsNothing
{
}

public sealed class NullRetentionLegalHold : IRetentionLegalHold, IHoldsNothing
{
    public ValueTask<IReadOnlyCollection<object>> FilterHeldAsync(Type entityType, IReadOnlyCollection<object> candidateKeys, CancellationToken ct = default) =>
        ValueTask.FromResult<IReadOnlyCollection<object>>(Array.Empty<object>());
}
