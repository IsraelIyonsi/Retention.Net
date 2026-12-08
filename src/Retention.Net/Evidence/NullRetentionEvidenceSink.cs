namespace Retention;

public sealed class NullRetentionEvidenceSink : IRetentionEvidenceSink
{
    public ValueTask RecordAsync(RetentionReceipt receipt, CancellationToken ct = default) => ValueTask.CompletedTask;
}
