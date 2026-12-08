namespace Retention;

public sealed class SoundnessReport
{
    public SoundnessReport(IEnumerable<SoundnessGap> gaps)
    {
        ArgumentNullException.ThrowIfNull(gaps);
        All = gaps
            .OrderBy(g => g.Severity)
            .ThenBy(g => g.EntityName, StringComparer.Ordinal)
            .ThenBy(g => g.Detail, StringComparer.Ordinal)
            .ThenBy(g => g.GapKind)
            .ToList();
    }

    public IReadOnlyList<SoundnessGap> All { get; }

    public IReadOnlyList<SoundnessGap> Errors => All.Where(g => g.Severity == SoundnessGapSeverity.Error).ToList();

    public override string ToString() => string.Join("\n", All.Select(g => g.ToString()));
}
