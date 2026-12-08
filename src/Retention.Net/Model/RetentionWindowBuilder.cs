namespace Retention;

public sealed class RetentionWindowBuilder<T>
    where T : class
{
    private readonly RuleDeclaration _declaration;

    internal RetentionWindowBuilder(RuleDeclaration declaration) => _declaration = declaration;

    /// <summary>The retention window measured from the anchor. There is no Years(): a calendar year is not an exact TimeSpan.</summary>
    public RetentionTerminalBuilder<T> For(TimeSpan window)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);
        _declaration.Window = window;
        return new RetentionTerminalBuilder<T>(_declaration);
    }
}
