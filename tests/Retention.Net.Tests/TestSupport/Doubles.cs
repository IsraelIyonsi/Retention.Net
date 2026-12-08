using System.Globalization;
using Retention;

namespace Retention.Net.Tests.TestSupport;

internal sealed class RecordingSink : IRetentionEvidenceSink
{
    public List<RetentionReceipt> Receipts { get; } = new();

    public bool ThrowOnRecord { get; set; }

    public ValueTask RecordAsync(RetentionReceipt receipt, CancellationToken ct = default)
    {
        if (ThrowOnRecord)
        {
            throw new IOException("sink down");
        }

        Receipts.Add(receipt);
        return ValueTask.CompletedTask;
    }
}

internal sealed class RecordingSweepLock : ISweepLock, IAsyncDisposable
{
    public int Acquires { get; private set; }

    public int Disposes { get; private set; }

    public bool ReturnNull { get; set; }

    public ValueTask<ISweepLockHandle?> TryAcquireAsync(string resource, CancellationToken ct = default)
    {
        Acquires++;
        return ValueTask.FromResult<ISweepLockHandle?>(ReturnNull ? null : new Handle(this));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private sealed class Handle(RecordingSweepLock owner) : ISweepLockHandle
    {
        public ValueTask DisposeAsync()
        {
            owner.Disposes++;
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed record HoldCall(int Sequence, int KeyCount, object First, object Last);

internal sealed class StubHold : IRetentionLegalHold
{
    private readonly Sequencer _sequencer;

    public StubHold(Func<int, IReadOnlyCollection<object>, IReadOnlyCollection<object>>? behavior = null, Sequencer? sequencer = null)
    {
        Behavior = behavior ?? ((_, _) => Array.Empty<object>());
        _sequencer = sequencer ?? new Sequencer();
    }

    public Func<int, IReadOnlyCollection<object>, IReadOnlyCollection<object>> Behavior { get; set; }

    public List<HoldCall> Calls { get; } = new();

    public static StubHold Range(long from, long to, Sequencer? sequencer = null) =>
        new((_, keys) => keys.Where(k => Convert.ToInt64(k, CultureInfo.InvariantCulture) >= from && Convert.ToInt64(k, CultureInfo.InvariantCulture) <= to).ToList(), sequencer);

    public static StubHold Set(params object[] held) =>
        new((_, keys) => keys.Where(k => held.Contains(k)).ToList());

    public static StubHold ThrowingFirst(int calls, Func<int, IReadOnlyCollection<object>, IReadOnlyCollection<object>>? then = null, Sequencer? sequencer = null) =>
        new(
            (index, keys) => index < calls ? throw new IOException("hold store down") : (then?.Invoke(index, keys) ?? Array.Empty<object>()),
            sequencer);

    public ValueTask<IReadOnlyCollection<object>> FilterHeldAsync(Type entityType, IReadOnlyCollection<object> candidateKeys, CancellationToken ct = default)
    {
        int index = Calls.Count;
        Calls.Add(new HoldCall(_sequencer.Next(), candidateKeys.Count, candidateKeys.First(), candidateKeys.Last()));
        return ValueTask.FromResult(Behavior(index, candidateKeys));
    }
}

internal sealed class CultureScope : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _ui = CultureInfo.CurrentUICulture;

    public CultureScope(string name)
    {
        var target = CultureInfo.GetCultureInfo(name);
        CultureInfo.CurrentCulture = target;
        CultureInfo.CurrentUICulture = target;
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _ui;
    }
}

internal static class TimeoutGuard
{
    public static readonly TimeSpan DefaultLimit = TimeSpan.FromSeconds(30);

    public static async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, TimeSpan? limit = null)
    {
        using var cts = new CancellationTokenSource(limit ?? DefaultLimit);
        try
        {
            return await Task.Run(() => work(cts.Token));
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            throw new Xunit.Sdk.XunitException("sweep did not terminate within the hard timeout");
        }
    }
}

internal static class ReceiptAssert
{
    public static void StructurallyEqual(RetentionReceipt expected, RetentionReceipt? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal((expected.SchemaVersion, expected.At, expected.AsOf, expected.Outcome), (actual.SchemaVersion, actual.At, actual.AsOf, actual.Outcome));
        Assert.True(expected.Rules.SequenceEqual(actual.Rules));
        Assert.True(expected.Citations.SequenceEqual(actual.Citations));
        Assert.Equal(RetentionJson.Serialize(expected), RetentionJson.Serialize(actual));
    }
}
