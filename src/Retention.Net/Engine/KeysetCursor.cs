namespace Retention.Engine;

/// <summary>Keyset progress marker. The start cursor has no value, so the first page carries no "key greater than" clause.</summary>
internal readonly struct KeysetCursor
{
    private KeysetCursor(object lastKey) => LastKey = lastKey;

    public object? LastKey { get; }

    public bool HasValue => LastKey is not null;

    public static KeysetCursor Start => default;

    public static KeysetCursor After(object lastKey)
    {
        ArgumentNullException.ThrowIfNull(lastKey);
        return new KeysetCursor(lastKey);
    }
}
