using Microsoft.EntityFrameworkCore;
using Retention.Engine;

namespace Retention;

internal enum ScrubExecutionShape
{
    ValueIndependent = 0,
    ValueDependent = 1,
}

/// <summary>The fixed snapshot keys of one batch. Executors never write the marker.</summary>
internal sealed class BatchExecution
{
    public BatchExecution(DbContext context, IEntityWorker worker, RetentionRule rule, IReadOnlyList<object> keys, RetentionStrategyFactory strategies)
    {
        Context = context;
        Worker = worker;
        Rule = rule;
        Keys = keys;
        Strategies = strategies;
    }

    public DbContext Context { get; }

    public IEntityWorker Worker { get; }

    public RetentionRule Rule { get; }

    public IReadOnlyList<object> Keys { get; }

    public RetentionStrategyFactory Strategies { get; }

    public IReadOnlyList<object> LoadedRows => _rows ?? [];

    public async Task<IReadOnlyList<object>> RowsAsync(CancellationToken ct) =>
        _rows ??= await Worker.LoadTrackedAsync(Rule, Keys, ct);

    private List<object>? _rows;
}

internal interface IScrubActionExecutor
{
    ScrubAction Action { get; }

    ScrubExecutionShape Shape { get; }

    Task ApplyAsync(BatchExecution execution, RetentionScrub scrub, CancellationToken ct);
}

internal static class ScrubActionExecutors
{
    public static IReadOnlyDictionary<ScrubAction, IScrubActionExecutor> Default { get; } =
        new IScrubActionExecutor[]
        {
            new AnonymizeNullActionExecutor(),
            new RedactActionExecutor(),
            new MaskActionExecutor(),
            new HashActionExecutor(),
        }.ToDictionary(e => e.Action);
}
