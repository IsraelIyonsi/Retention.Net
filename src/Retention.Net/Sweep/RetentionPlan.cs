using Anonymization;

namespace Retention;

public sealed record RetentionPlan(
    string SchemaVersion,
    DateTimeOffset PlannedAt,
    DateTimeOffset AsOf,
    IReadOnlyList<PlannedRetentionRule> Rules,
    IReadOnlyList<string> OrderingConflicts,
    IReadOnlyList<string> SoundnessWarnings,
    IReadOnlyList<StatuteCitation> Citations);

public sealed record PlannedRetentionRule(
    string EntityName,
    RetentionTerminal Terminal,
    string AnchorMember,
    TimeSpan Window,
    DateTimeOffset Cutoff,
    IReadOnlyList<PlannedScrub> Scrubs,
    int EstimatedRows,
    int HeldRows,
    AnonymizationGuarantee Guarantee,
    bool IsPseudonymizationWarning);

public sealed record PlannedScrub(string MemberName, ScrubAction Action, AnonymizationGuarantee Guarantee);
