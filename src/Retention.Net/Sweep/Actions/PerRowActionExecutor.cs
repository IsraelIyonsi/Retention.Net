using Anonymization;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Retention;

/// <summary>Computes each replacement from the row's own current value in managed code. Never writes the marker.</summary>
internal abstract class PerRowActionExecutor : IScrubActionExecutor
{
    public abstract ScrubAction Action { get; }

    public ScrubExecutionShape Shape => ScrubExecutionShape.ValueDependent;

    public async Task ApplyAsync(BatchExecution execution, RetentionScrub scrub, CancellationToken ct)
    {
        IAnonymizationStrategy strategy = execution.Strategies.Create(scrub.Strategy);
        var context = new AnonymizationContext(null, scrub.DisplayLabel, RetentionConstants.RetentionPurpose);
        foreach (object row in await execution.RowsAsync(ct))
        {
            PropertyEntry property = execution.Context.Entry(row).Property(scrub.PropertyName);
            property.CurrentValue = await strategy.ApplyAsync(property.CurrentValue, context, ct);
        }
    }
}
