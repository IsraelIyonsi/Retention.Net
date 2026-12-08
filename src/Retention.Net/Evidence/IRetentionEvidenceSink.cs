namespace Retention;

public interface IRetentionEvidenceSink
{
    ValueTask RecordAsync(RetentionReceipt receipt, CancellationToken ct = default);
}
