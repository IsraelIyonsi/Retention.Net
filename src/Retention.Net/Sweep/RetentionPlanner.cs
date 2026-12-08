using Anonymization;
using Microsoft.EntityFrameworkCore;
using Retention.Engine;
using Retention.Ordering;

namespace Retention;

/// <summary>Builds the dry-run plan. Reads only: no transaction, no lock, no marker, no delete.</summary>
internal sealed class RetentionPlanner
{
    private readonly DbContext _context;
    private readonly RetentionStrategyFactory _strategies;
    private readonly ISweepLock _lock;
    private readonly FailClosedHold _hold;
    private readonly int _batchSize;

    public RetentionPlanner(DbContext context, RetentionStrategyFactory strategies, ISweepLock sweepLock, IRetentionLegalHold hold, int batchSize)
    {
        _context = context;
        _strategies = strategies;
        _lock = sweepLock;
        _hold = new FailClosedHold(hold);
        _batchSize = batchSize;
    }

    public async Task<RetentionPlan> PlanAsync(OrderedRules ordered, DateTimeOffset asOf, CancellationToken ct)
    {
        var planned = new List<PlannedRetentionRule>();
        foreach (RetentionRule rule in ordered.Rules)
        {
            DateTimeOffset cutoff = asOf - rule.Window;
            IEntityWorker worker = EntityWorkers.ForType(_context, rule.EntityType);
            int estimated = await worker.CountExpiredAsync(rule, cutoff, ct);
            int held = await CountHeldAsync(rule, worker, cutoff, ct);
            planned.Add(Describe(rule, cutoff, estimated, held));
        }

        List<string> warnings = [.. ordered.Warnings];
        if (_lock is IUnguardedLock)
        {
            warnings.Add(RetentionConstants.NoDistributedLockWarning);
        }

        return new RetentionPlan(
            RetentionConstants.PlanSchemaVersion,
            asOf,
            asOf,
            planned,
            ordered.Conflicts,
            warnings,
            Citations.Aggregate(ordered.Rules));
    }

    private async Task<int> CountHeldAsync(RetentionRule rule, IEntityWorker worker, DateTimeOffset cutoff, CancellationToken ct)
    {
        if (_hold.HoldsNothing)
        {
            return 0;
        }

        var pager = new KeysetPager(worker, rule, cutoff, _batchSize);
        int held = 0;
        while (await pager.NextPageAsync(ct) is { } page)
        {
            ct.ThrowIfCancellationRequested();
            IReadOnlySet<object> heldKeys = await _hold.HeldAmongAsync(rule, page, ct);
            held += page.Count(heldKeys.Contains);
        }

        return held;
    }

    private PlannedRetentionRule Describe(RetentionRule rule, DateTimeOffset cutoff, int estimated, int held)
    {
        List<PlannedScrub> scrubs = rule.Scrubs
            .Select(s => new PlannedScrub(s.DisplayLabel, s.Strategy.Action, _strategies.GuaranteeOf(s.Strategy)))
            .ToList();
        AnonymizationGuarantee guarantee = _strategies.WorstGuaranteeOf(rule);
        return new PlannedRetentionRule(
            rule.EntityName,
            rule.Terminal,
            rule.Anchor.DisplayLabel,
            rule.Window,
            cutoff,
            scrubs,
            estimated,
            held,
            guarantee,
            guarantee == AnonymizationGuarantee.Pseudonymized);
    }
}

internal static class Citations
{
    public static List<StatuteCitation> Aggregate(IEnumerable<RetentionRule> rules) =>
        rules.SelectMany(r => r.Citations)
            .Distinct()
            .OrderBy(c => c.Regime, StringComparer.Ordinal)
            .ThenBy(c => c.Section, StringComparer.Ordinal)
            .ToList();
}
