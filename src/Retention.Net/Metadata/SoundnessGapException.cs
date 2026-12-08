namespace Retention;

public sealed class SoundnessGapException : Exception
{
    public SoundnessGapException(SoundnessReport report)
        : base("Retention soundness gaps were found:\n" + report)
    {
        Report = report;
    }

    public SoundnessReport Report { get; }
}
