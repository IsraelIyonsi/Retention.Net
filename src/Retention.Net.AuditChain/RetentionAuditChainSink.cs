using System.Text.Json;
using AuditChain;

namespace Retention.AuditChain;

/// <summary>
/// Seals the no-PII retention receipt into an AuditChain.Net hash chain. The receipt carries entity names, terminal kinds,
/// counts, guarantee flags and statute citations, never a row value.
/// </summary>
public sealed class RetentionAuditChainSink : IRetentionEvidenceSink
{
    private readonly IAuditLog _log;
    private readonly JsonSerializerOptions _options;

    public RetentionAuditChainSink(IAuditLog log, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
        _options = options ?? RetentionJson.Options;
    }

    public ValueTask RecordAsync(RetentionReceipt receipt, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ct.ThrowIfCancellationRequested();
        _log.Append(JsonSerializer.SerializeToUtf8Bytes(receipt, _options));
        return ValueTask.CompletedTask;
    }
}
