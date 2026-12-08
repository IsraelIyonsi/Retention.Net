using Anonymization;

namespace Retention;

public enum RetentionOutcome
{
    Swept,
    NothingToSweep,
    SkippedByLock,
}

/// <summary>Counts and names only. Carries no row values and no anchor values; safe to persist and chain.</summary>
public sealed record RetentionReceipt(
    string SchemaVersion,
    DateTimeOffset At,
    DateTimeOffset AsOf,
    RetentionOutcome Outcome,
    IReadOnlyList<RuleSweepSummary> Rules,
    IReadOnlyList<StatuteCitation> Citations);

public sealed record RuleSweepSummary(
    string EntityName,
    RetentionTerminal Terminal,
    int RowsAffected,
    AnonymizationGuarantee Guarantee,
    bool IsPseudonymizationWarning);
