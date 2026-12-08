namespace Retention;

/// <summary>A declarative selection of a core anonymization strategy for anonymize-on-expiry.</summary>
public sealed class RetentionStrategy
{
    private RetentionStrategy(ScrubAction action, int maskKeepFirst = 0, int maskKeepLast = 0)
    {
        Action = action;
        MaskKeepFirst = maskKeepFirst;
        MaskKeepLast = maskKeepLast;
    }

    public ScrubAction Action { get; }

    public int MaskKeepFirst { get; }

    public int MaskKeepLast { get; }

    public static RetentionStrategy AnonymizeNull { get; } = new(ScrubAction.AnonymizeNull);

    public static RetentionStrategy Redact { get; } = new(ScrubAction.Redact);

    public static RetentionStrategy Hash { get; } = new(ScrubAction.Hash);

    public static RetentionStrategy Mask(int keepFirst, int keepLast)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(keepFirst);
        ArgumentOutOfRangeException.ThrowIfNegative(keepLast);
        return new RetentionStrategy(ScrubAction.Mask, keepFirst, keepLast);
    }
}
