using System.Text;
using System.Text.Json;
using Anonymization;
using AuditChain;
using Microsoft.Extensions.DependencyInjection;
using Retention.AuditChain;

namespace Retention.Net.AuditChain.Tests;

public class RetentionAuditChainSinkTests
{
    private static readonly DateTimeOffset At = new(2026, 6, 1, 0, 5, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset AsOf = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private sealed class FixedClock : IAuditClock
    {
        public DateTimeOffset UtcNow => At;
    }

    private static AuditLog NewLog() => new(new InMemoryAuditStore(), new FixedClock());

    private static RetentionReceipt Receipt(int rows = 2) => new(
        RetentionConstants.ReceiptSchemaVersion,
        At,
        AsOf,
        RetentionOutcome.Swept,
        [
            new RuleSweepSummary("Invoice", RetentionTerminal.AnonymizeKeepRow, rows, AnonymizationGuarantee.Pseudonymized, true),
            new RuleSweepSummary("AuditBlob", RetentionTerminal.Delete, rows + 1, AnonymizationGuarantee.Irreversible, false),
        ],
        [StatuteCatalog.GdprStorageLimitation, StatuteCatalog.NdpaStorageLimitation]);

    [Fact]
    public async Task RetentionAuditChainSink_Appends_Receipt()
    {
        AuditLog log = NewLog();
        RetentionReceipt receipt = Receipt();

        await new RetentionAuditChainSink(log).RecordAsync(receipt);

        AuditRecord record = Assert.Single(log.GetAll());
        Assert.Equal(0, record.SequenceNumber);
        string json = Encoding.UTF8.GetString(record.Payload.Span);
        RetentionReceipt? roundTrip = JsonSerializer.Deserialize<RetentionReceipt>(json, RetentionJson.Options);
        Assert.NotNull(roundTrip);
        Assert.Equal((receipt.SchemaVersion, receipt.At, receipt.AsOf, receipt.Outcome), (roundTrip.SchemaVersion, roundTrip.At, roundTrip.AsOf, roundTrip.Outcome));
        Assert.True(receipt.Rules.SequenceEqual(roundTrip.Rules));
        Assert.True(receipt.Citations.SequenceEqual(roundTrip.Citations));
        Assert.Equal(RetentionJson.Serialize(receipt), json);
    }

    [Fact]
    public async Task RetentionAuditChainSink_Payload_Is_PII_Free()
    {
        AuditLog log = NewLog();

        await new RetentionAuditChainSink(log).RecordAsync(Receipt());

        string json = Encoding.UTF8.GetString(log.GetAll()[0].Payload.Span);
        Assert.DoesNotContain("ada@x.io", json, StringComparison.Ordinal);
        Assert.DoesNotContain("08031234567", json, StringComparison.Ordinal);
        Assert.Contains("\"RowsAffected\":2", json, StringComparison.Ordinal);
        Assert.Contains("\"RowsAffected\":3", json, StringComparison.Ordinal);
        Assert.Contains("Art.5(1)(e)", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetentionAuditChainSink_Chain_Verifies()
    {
        AuditLog log = NewLog();
        var sink = new RetentionAuditChainSink(log);

        await sink.RecordAsync(Receipt(2));
        await sink.RecordAsync(Receipt(3));

        Assert.Equal(2, log.GetAll().Count);
        Assert.True(AuditChainVerifier.VerifyChain(log.GetAll()).IsValid);
        Assert.Equal(new long[] { 0, 1 }, log.GetAll().Select(r => r.SequenceNumber).ToArray());
    }

    [Fact]
    public async Task RetentionAuditChainSink_Honours_Cancellation_Without_Appending()
    {
        AuditLog log = NewLog();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await new RetentionAuditChainSink(log).RecordAsync(Receipt(), cts.Token));

        Assert.Empty(log.GetAll());
    }

    [Fact]
    public void Di_Helper_Registers_The_Sink_As_The_Evidence_Sink()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAuditLog>(NewLog());
        services.AddSingleton<IRetentionEvidenceSink, NullRetentionEvidenceSink>();

        services.AddRetentionAuditChainSink();
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.IsType<RetentionAuditChainSink>(provider.GetRequiredService<IRetentionEvidenceSink>());
    }
}
