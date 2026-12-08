namespace Retention.Hosting;

public sealed class RetentionScheduleOptions
{
    public bool RunOnStartup { get; set; }

    public bool ContinueOnError { get; set; } = true;
}
