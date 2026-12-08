namespace Retention;

public sealed class RetentionOptions
{
    public bool FailClosedStructural { get; set; } = true;

    /// <summary>Honoured by <c>ValidateRetention()</c>: runs the soundness analyzer eagerly at startup.</summary>
    public bool ValidateModelOnStartup { get; set; } = true;

    public int BatchSize { get; set; } = RetentionConstants.DefaultBatchSize;

    public string LockResource { get; set; } = RetentionConstants.DefaultLockResource;

    /// <summary>Dependency-free diagnostics seam (lock warning, sweep errors). Wire it to a logger in one line.</summary>
    /// <summary>Receives diagnostics. Hosting sweep failures arrive as the exception type name and a fixed message, never the provider's raw exception text.</summary>
    public Action<string>? OnWarning { get; set; }

    internal AnalyzerOptions ToAnalyzerOptions() => new() { FailClosedStructural = FailClosedStructural };
}
