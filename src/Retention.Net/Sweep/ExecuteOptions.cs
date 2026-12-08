namespace Retention;

public sealed record ExecuteOptions
{
    /// <summary>Must be explicitly true or ExecuteAsync throws.</summary>
    public bool Confirm { get; init; }

    /// <summary>Overrides <see cref="RetentionOptions.BatchSize"/> for this call.</summary>
    public int? BatchSize { get; init; }

    /// <summary>Global page ceiling across all rules. Null sweeps to completion.</summary>
    public int? MaxBatches { get; init; }

    /// <summary>Overrides <see cref="RetentionOptions.LockResource"/> for this call.</summary>
    public string? LockResource { get; init; }
}
