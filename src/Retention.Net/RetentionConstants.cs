using Anonymization;

namespace Retention;

public static class RetentionConstants
{
    public const string PlanSchemaVersion = "1.0";
    public const string ReceiptSchemaVersion = "1.0";

    public const string DisplayLabelSeparator = ".";
    public const string RedactProbe = "x";
    public const string AnonymizedAtProperty = nameof(IAnonymizable.AnonymizedAt);

    public const int DefaultBatchSize = 500;
    public const string DefaultLockResource = "retention-sweep";

    public const string NoDistributedLockWarning =
        "Retention is running without a distributed sweep lock; this is safe only for a single instance. "
        + "Register an ISweepLock for multi-instance deployments.";

    public const string TphDefaultLabel = "TPH (default)";
    public const string TphLabel = "TPH";

    internal const string RetentionPurpose = "retention";
    internal const string CandidateQueryTag = "Retention.Candidates";
    internal const string CountQueryTag = "Retention.Count";
    internal const string SweepFailedWarning = "Retention sweep failed: ";
    internal const string RedactContractViolated = "The core RedactStrategy returned a non-string placeholder for a non-null probe.";
    internal const string HashStrategyMissing =
        "Hash scrubs require a HashStrategy. Register one with AddRetentionHash(new HashStrategy(key, salt)).";
}
