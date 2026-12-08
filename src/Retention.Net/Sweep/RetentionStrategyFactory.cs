using Anonymization;

namespace Retention;

/// <summary>The ONLY place the ScrubAction to core-strategy mapping lives.</summary>
public sealed class RetentionStrategyFactory
{
    private readonly HashStrategy? _hashStrategy;
    private readonly Func<RedactStrategy> _redact;

    public RetentionStrategyFactory(HashStrategy? hashStrategy = null)
        : this(hashStrategy, static () => new RedactStrategy())
    {
    }

    internal RetentionStrategyFactory(HashStrategy? hashStrategy, Func<RedactStrategy> redact)
    {
        _hashStrategy = hashStrategy;
        _redact = redact;
    }

    public IAnonymizationStrategy Create(RetentionStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        return strategy.Action switch
        {
            ScrubAction.AnonymizeNull => new NullStrategy(),
            ScrubAction.Redact => _redact(),
            ScrubAction.Mask => new MaskStrategy(strategy.MaskKeepFirst, strategy.MaskKeepLast),
            ScrubAction.Hash => _hashStrategy ?? throw new InvalidOperationException(RetentionConstants.HashStrategyMissing),
            _ => throw new ArgumentOutOfRangeException(nameof(strategy)),
        };
    }

    public AnonymizationGuarantee GuaranteeOf(RetentionStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        return strategy.Action == ScrubAction.Hash
            ? _hashStrategy?.Guarantee ?? AnonymizationGuarantee.Pseudonymized
            : Create(strategy).Guarantee;
    }

    internal AnonymizationGuarantee WorstGuaranteeOf(RetentionRule rule) =>
        rule.Scrubs.Any(s => GuaranteeOf(s.Strategy) == AnonymizationGuarantee.Pseudonymized)
            ? AnonymizationGuarantee.Pseudonymized
            : AnonymizationGuarantee.Irreversible;
}
