namespace Retention.Net.Tests.TestSupport;

internal sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

internal static class Fixed
{
    public static readonly DateTimeOffset AsOf = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    public static readonly TimeSpan Ninety = TimeSpan.FromDays(90);

    public static readonly DateTimeOffset Cutoff90 = AsOf - Ninety;
}

internal sealed class Sequencer
{
    private int _value;

    public int Next() => Interlocked.Increment(ref _value);
}
