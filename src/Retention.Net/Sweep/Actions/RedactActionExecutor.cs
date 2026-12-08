using Anonymization;

namespace Retention;

/// <summary>Set-based: writes the placeholder derived from the core strategy at runtime, never a hardcoded literal.</summary>
internal sealed class RedactActionExecutor : IScrubActionExecutor
{
    public ScrubAction Action => ScrubAction.Redact;

    public ScrubExecutionShape Shape => ScrubExecutionShape.ValueIndependent;

    public async Task ApplyAsync(BatchExecution execution, RetentionScrub scrub, CancellationToken ct)
    {
        IAnonymizationStrategy strategy = execution.Strategies.Create(scrub.Strategy);
        object? raw = await strategy.ApplyAsync(RetentionConstants.RedactProbe, default(AnonymizationContext), ct);
        string placeholder = raw as string ?? throw new InvalidOperationException(RetentionConstants.RedactContractViolated);
        await execution.Worker.SetValueByKeysAsync(execution.Rule, execution.Keys, scrub.PropertyName, typeof(string), placeholder, ct);
    }
}
