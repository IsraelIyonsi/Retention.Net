namespace Retention;

/// <summary>Set-based: nulls the member column over the batch snapshot keys.</summary>
internal sealed class AnonymizeNullActionExecutor : IScrubActionExecutor
{
    public ScrubAction Action => ScrubAction.AnonymizeNull;

    public ScrubExecutionShape Shape => ScrubExecutionShape.ValueIndependent;

    public Task ApplyAsync(BatchExecution execution, RetentionScrub scrub, CancellationToken ct) =>
        execution.Worker.SetValueByKeysAsync(execution.Rule, execution.Keys, scrub.PropertyName, scrub.Property.PropertyType, null, ct);
}
