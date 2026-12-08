namespace Retention;

/// <summary>Controls whether structural soundness errors throw. They throw by default (fail closed).</summary>
public sealed record AnalyzerOptions
{
    public bool FailClosedStructural { get; init; } = true;
}
