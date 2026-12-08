using System.Linq.Expressions;
using Anonymization;

namespace Retention;

public sealed class RetentionRuleBuilder<T>
    where T : class
{
    private readonly RuleDeclaration _declaration;

    internal RetentionRuleBuilder(RuleDeclaration declaration) => _declaration = declaration;

    /// <summary>The persisted business date the window is measured from. Must map to a DateTimeOffset(?) or DateTime(?) column.</summary>
    public RetentionWindowBuilder<T> Anchor(Expression<Func<T, DateTimeOffset>> anchor) => AnchorAny(anchor);

    public RetentionWindowBuilder<T> Anchor(Expression<Func<T, DateTimeOffset?>> anchor) => AnchorAny(anchor);

    public RetentionWindowBuilder<T> Anchor(Expression<Func<T, DateTime>> anchor) => AnchorAny(anchor);

    public RetentionWindowBuilder<T> Anchor(Expression<Func<T, DateTime?>> anchor) => AnchorAny(anchor);

    internal RetentionWindowBuilder<T> AnchorAny<TValue>(Expression<Func<T, TValue>> anchor)
    {
        if (_declaration.Anchor is not null)
        {
            throw new RetentionConfigurationException($"The retention rule for {typeof(T).Name} already has an anchor.");
        }

        _declaration.Anchor = ExpressionMembers.Property(anchor);
        return new RetentionWindowBuilder<T>(_declaration);
    }

    /// <summary>Rule-level statute citation (aggregated into the plan and the receipt).</summary>
    public RetentionRuleBuilder<T> Citing(StatuteCitation citation)
    {
        _declaration.Citations.Add(citation);
        return this;
    }
}
