using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Retention.Engine;

/// <summary>Drives each rule through keyset pages. Page and cursor ownership lives in <see cref="KeysetPager"/>.</summary>
internal sealed class RuleSweepRunner
{
    private readonly DbContext _context;
    private readonly RetentionStrategyFactory _strategies;
    private readonly FailClosedHold _hold;

    public RuleSweepRunner(DbContext context, RetentionStrategyFactory strategies, IRetentionLegalHold hold)
    {
        _context = context;
        _strategies = strategies;
        _hold = new FailClosedHold(hold);
    }

    public async Task<List<RuleSweepSummary>> RunAsync(
        IReadOnlyList<RetentionRule> rules,
        DateTimeOffset asOf,
        int batchSize,
        int? maxBatches,
        CancellationToken ct)
    {
        var budget = new PageBudget(maxBatches);
        var summaries = new List<RuleSweepSummary>();
        foreach (RetentionRule rule in rules)
        {
            if (budget.Exhausted)
            {
                break;
            }

            int affected = await RunRuleAsync(rule, asOf, batchSize, budget, ct);
            var guarantee = _strategies.WorstGuaranteeOf(rule);
            summaries.Add(new RuleSweepSummary(
                rule.EntityName,
                rule.Terminal,
                affected,
                guarantee,
                guarantee == Anonymization.AnonymizationGuarantee.Pseudonymized));
        }

        return summaries;
    }

    private async Task<int> RunRuleAsync(RetentionRule rule, DateTimeOffset asOf, int batchSize, PageBudget budget, CancellationToken ct)
    {
        IEntityWorker worker = EntityWorkers.ForType(_context, rule.EntityType);
        var pager = new KeysetPager(worker, rule, asOf - rule.Window, batchSize);
        int affected = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            IReadOnlyList<object>? page = await pager.NextPageAsync(ct);
            if (page is null)
            {
                break;
            }

            IReadOnlySet<object> held = await _hold.HeldAmongAsync(rule, page, ct);
            List<object> sweepKeys = page.Where(k => !held.Contains(k)).ToList();
            if (sweepKeys.Count > 0)
            {
                affected += await SweepBatchAsync(rule, worker, sweepKeys, asOf, ct);
            }

            budget.Consume();
            if (budget.Exhausted)
            {
                break;
            }
        }

        return affected;
    }

    private async Task<int> SweepBatchAsync(RetentionRule rule, IEntityWorker worker, List<object> sweepKeys, DateTimeOffset asOf, CancellationToken ct)
    {
        IExecutionStrategy strategy = _context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            _context.ChangeTracker.Clear();
            await using IDbContextTransaction transaction = await _context.Database.BeginTransactionAsync(ct);
            if (rule.Terminal == RetentionTerminal.Delete)
            {
                await worker.DeleteAsync(rule, sweepKeys, ct);
            }
            else
            {
                await ScrubAsync(rule, worker, sweepKeys, asOf, ct);
            }

            await transaction.CommitAsync(ct);
        });
        _context.ChangeTracker.Clear();
        return sweepKeys.Count;
    }

    private async Task ScrubAsync(RetentionRule rule, IEntityWorker worker, List<object> sweepKeys, DateTimeOffset asOf, CancellationToken ct)
    {
        var execution = new BatchExecution(_context, worker, rule, sweepKeys, _strategies);
        foreach (RetentionScrub scrub in rule.Scrubs.OrderBy(s => ScrubActionExecutors.Default[s.Strategy.Action].Shape))
        {
            IScrubActionExecutor executor = ScrubActionExecutors.Default[scrub.Strategy.Action];
            await executor.ApplyAsync(execution, scrub, ct);
        }

        if (execution.LoadedRows.Count > 0)
        {
            await _context.SaveChangesAsync(ct);
        }

        await worker.SetMarkerAsync(rule, sweepKeys, asOf, ct);
    }
}
