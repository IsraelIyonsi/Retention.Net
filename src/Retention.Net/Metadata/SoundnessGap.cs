namespace Retention;

public sealed record SoundnessGap(string EntityName, string Detail, SoundnessGapKind GapKind, SoundnessGapSeverity Severity, string Reason)
{
    public override string ToString() => $"{Severity} {EntityName} {Detail}: {GapKind} - {Reason}";
}
