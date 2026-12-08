using System.Linq.Expressions;
using System.Reflection;

namespace Retention;

public sealed class RetentionAnonymizeBuilder<T>
    where T : class
{
    private readonly RuleDeclaration _declaration;

    internal RetentionAnonymizeBuilder(RuleDeclaration declaration) => _declaration = declaration;

    public RetentionAnonymizeBuilder<T> ThenAnonymize<TMember>(Expression<Func<T, TMember>> member, RetentionStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        if (_declaration.Closed)
        {
            throw new RetentionConfigurationException($"The anonymize rule for {typeof(T).Name} is already closed with KeepRow().");
        }

        PropertyInfo property = ExpressionMembers.Property(member);
        if (_declaration.Scrubs.Any(s => s.Property.Name == property.Name))
        {
            throw new RetentionConfigurationException($"{typeof(T).Name}.{property.Name} is declared twice in the same retention rule.");
        }

        RequireCompatible(property, strategy);
        _declaration.Scrubs.Add(new ScrubDeclaration(property, strategy));
        return this;
    }

    /// <summary>Closes an anonymize-on-expiry rule. The row stays; only the declared members are scrubbed. Required terminal.</summary>
    public void KeepRow() => _declaration.Closed = true;

    private static void RequireCompatible(PropertyInfo property, RetentionStrategy strategy)
    {
        bool nullable = !property.PropertyType.IsValueType || Nullable.GetUnderlyingType(property.PropertyType) is not null;
        bool compatible = strategy.Action == ScrubAction.AnonymizeNull ? nullable : property.PropertyType == typeof(string);
        if (!compatible)
        {
            throw new RetentionConfigurationException(
                $"{MemberKey.DisplayLabel(property)} ({property.PropertyType.Name}) cannot be scrubbed with {strategy.Action}: "
                + "AnonymizeNull needs a nullable member; Redact, Mask and Hash need a string member.");
        }
    }
}
