using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Retention;

/// <summary>Fail-closed structural analysis of every rule against the EF model. Every finding is an Error.</summary>
public static class SoundnessAnalyzer
{
    private const string AnchorNotPersistedReason = "anchor member is not a mapped column (shadow, ignored or unmapped); the window cannot be evaluated in the database";
    private const string AnchorNotTemporalReason = "anchor member type {0} is not DateTimeOffset or DateTime";
    private const string ScrubNotPersistedReason = "scrub member is not a mapped column; it cannot be scrubbed set-based";
    private const string MissingMarkerReason = "anonymize rule requires the entity to implement IAnonymizable so the sweep is resumable and idempotent";
    private const string CompositeKeyReason = "primary key has more than one column; keyset batching needs a single key column";
    private const string InheritanceReason = "entity is part of an inheritance hierarchy ({0}); retention does not support TPH, TPT or TPC in v1";

    private static readonly IReadOnlyList<Func<IEntityType, RetentionRule, IEnumerable<SoundnessGap>>> Checks =
    [
        AnchorChecks,
        ScrubChecks,
        MarkerChecks,
        KeyChecks,
        HierarchyChecks,
    ];

    public static SoundnessReport Analyze(IModel model, RetentionModel retentionModel)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(retentionModel);

        var gaps = new List<SoundnessGap>();
        foreach (RetentionRule rule in retentionModel.Rules)
        {
            IEntityType entityType = model.FindEntityType(rule.EntityType)!;
            gaps.AddRange(Checks.SelectMany(check => check(entityType, rule)));
        }

        return new SoundnessReport(gaps);
    }

    public static void Enforce(SoundnessReport report, AnalyzerOptions options)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(options);
        if (options.FailClosedStructural && report.Errors.Count > 0)
        {
            throw new SoundnessGapException(report);
        }
    }

    private static IEnumerable<SoundnessGap> AnchorChecks(IEntityType entityType, RetentionRule rule)
    {
        string member = rule.Anchor.Property.Name;
        if (!rule.Anchor.Persisted)
        {
            yield return Error(rule, member, SoundnessGapKind.AnchorNotPersisted, AnchorNotPersistedReason);
        }

        Type unwrapped = Nullable.GetUnderlyingType(rule.Anchor.ClrType) ?? rule.Anchor.ClrType;
        if (unwrapped != typeof(DateTimeOffset) && unwrapped != typeof(DateTime))
        {
            yield return Error(rule, member, SoundnessGapKind.AnchorNotTemporal, string.Format(AnchorNotTemporalReason, rule.Anchor.ClrType.Name));
        }
    }

    private static IEnumerable<SoundnessGap> ScrubChecks(IEntityType entityType, RetentionRule rule) =>
        rule.Scrubs.Where(s => !s.Persisted).Select(s => Error(rule, s.PropertyName, SoundnessGapKind.ScrubMemberNotPersisted, ScrubNotPersistedReason));

    private static IEnumerable<SoundnessGap> MarkerChecks(IEntityType entityType, RetentionRule rule)
    {
        if (rule.Terminal == RetentionTerminal.AnonymizeKeepRow && rule.MarkerProperty is null)
        {
            yield return Error(rule, RetentionConstants.AnonymizedAtProperty, SoundnessGapKind.MissingAnonymizedMarker, MissingMarkerReason);
        }
    }

    private static IEnumerable<SoundnessGap> KeyChecks(IEntityType entityType, RetentionRule rule)
    {
        IKey primaryKey = entityType.FindPrimaryKey()!;
        if (primaryKey.Properties.Count > 1)
        {
            string detail = string.Join("+", primaryKey.Properties.Select(p => p.Name));
            yield return Error(rule, detail, SoundnessGapKind.CompositePrimaryKey, CompositeKeyReason);
        }
    }

    private static IEnumerable<SoundnessGap> HierarchyChecks(IEntityType entityType, RetentionRule rule)
    {
        if (entityType.BaseType is not null || entityType.GetDirectlyDerivedTypes().Any())
        {
            string label = entityType.GetMappingStrategy() ?? RetentionConstants.TphDefaultLabel;
            yield return Error(rule, label, SoundnessGapKind.InheritanceHierarchy, string.Format(InheritanceReason, label));
        }
    }

    private static SoundnessGap Error(RetentionRule rule, string detail, SoundnessGapKind kind, string reason) =>
        new(rule.EntityName, detail, kind, SoundnessGapSeverity.Error, reason);
}
