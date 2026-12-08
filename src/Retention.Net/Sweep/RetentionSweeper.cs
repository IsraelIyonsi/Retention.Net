using Anonymization;
using Microsoft.EntityFrameworkCore;
using Retention.Engine;
using Retention.Ordering;

namespace Retention;

public sealed class RetentionSweeper : IRetentionSweeper
{
    private readonly DbContext _context;
    private readonly RetentionModelProvider _models;
    private readonly RetentionStrategyFactory _strategies;
    private readonly RetentionOptions _options;
    private readonly IRetentionLegalHold _hold;
    private readonly ISweepLock _lock;
    private readonly IRetentionEvidenceSink _sink;
    private readonly TimeProvider _time;

    public RetentionSweeper(
        DbContext context,
        RetentionModelProvider models,
        RetentionStrategyFactory strategies,
        RetentionOptions options,
        IRetentionLegalHold? legalHold = null,
        ISweepLock? sweepLock = null,
        IRetentionEvidenceSink? sink = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(strategies);
        ArgumentNullException.ThrowIfNull(options);
        _context = context;
        _models = models;
        _strategies = strategies;
        _options = options;
        _hold = legalHold ?? new NullRetentionLegalHold();
        _lock = sweepLock ?? new NullSweepLock(options.OnWarning);
        _sink = sink ?? new NullRetentionEvidenceSink();
        _time = time ?? TimeProvider.System;
    }

    public async Task<RetentionPlan> PlanAsync(CancellationToken ct = default)
    {
        DateTimeOffset asOf = _time.GetUtcNow();
        ResolvedRetention resolved = _models.Require();
        OrderedRules ordered = RuleOrdering.Resolve(resolved.Model, resolved.Retention);
        return await new RetentionPlanner(_context, _strategies, _lock, _hold, _options.BatchSize).PlanAsync(ordered, asOf, ct);
    }

    public async Task<RetentionReceipt> ExecuteAsync(RetentionPlan plan, ExecuteOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Confirm)
        {
            throw new InvalidOperationException("Retention sweeps are destructive: ExecuteOptions.Confirm must be explicitly true.");
        }

        if (plan.OrderingConflicts.Count > 0)
        {
            throw new OrderingConflictException(plan.OrderingConflicts);
        }

        RequireTrustedPlan(plan);
        ResolvedRetention resolved = _models.Require();
        OrderedRules ordered = RuleOrdering.Resolve(resolved.Model, resolved.Retention);
        if (ordered.Conflicts.Count > 0)
        {
            throw new OrderingConflictException(ordered.Conflicts);
        }

        RequireNoAmbientState();
        int batchSize = options.BatchSize ?? _options.BatchSize;
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

        ISweepLockHandle? handle = await _lock.TryAcquireAsync(options.LockResource ?? _options.LockResource, ct);
        if (handle is null)
        {
            return await RecordAsync(NewReceipt(plan.AsOf, RetentionOutcome.SkippedByLock, [], []), ct);
        }

        await using (handle)
        {
            List<RuleSweepSummary> summaries = await new RuleSweepRunner(_context, _strategies, _hold)
                .RunAsync(ordered.Rules, plan.AsOf, batchSize, options.MaxBatches, ct);
            RetentionOutcome outcome = summaries.Sum(s => s.RowsAffected) > 0 ? RetentionOutcome.Swept : RetentionOutcome.NothingToSweep;
            List<StatuteCitation> citations = Citations.Aggregate(ordered.Rules.Where(r => summaries.Any(s => s.EntityName == r.EntityName)));
            return await RecordAsync(NewReceipt(plan.AsOf, outcome, summaries, citations), ct);
        }
    }

    private void RequireTrustedPlan(RetentionPlan plan)
    {
        if (plan.SchemaVersion != RetentionConstants.PlanSchemaVersion)
        {
            throw new InvalidOperationException(
                $"The plan schema version '{plan.SchemaVersion}' is not supported; expected '{RetentionConstants.PlanSchemaVersion}'.");
        }

        if (plan.AsOf > _time.GetUtcNow())
        {
            throw new InvalidOperationException($"The plan AsOf {plan.AsOf:O} is in the future; a forged plan would expire live rows.");
        }
    }

    private void RequireNoAmbientState()
    {
        if (_context.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("Retention owns its per-batch transactions and cannot run inside an ambient transaction.");
        }

        if (_context.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException("The DbContext has pending changes; save or discard them before sweeping.");
        }
    }

    private RetentionReceipt NewReceipt(
        DateTimeOffset asOf,
        RetentionOutcome outcome,
        IReadOnlyList<RuleSweepSummary> rules,
        IReadOnlyList<StatuteCitation> citations) =>
        new(RetentionConstants.ReceiptSchemaVersion, _time.GetUtcNow(), asOf, outcome, rules, citations);

    private async Task<RetentionReceipt> RecordAsync(RetentionReceipt receipt, CancellationToken ct)
    {
        await _sink.RecordAsync(receipt, ct);
        return receipt;
    }
}
