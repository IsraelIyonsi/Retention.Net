using System.Reflection;
using Anonymization;

namespace Retention;

internal sealed record ScrubDeclaration(PropertyInfo Property, RetentionStrategy Strategy);

internal sealed class RuleDeclaration
{
    public RuleDeclaration(Type entityType) => EntityType = entityType;

    public Type EntityType { get; }

    public PropertyInfo? Anchor { get; set; }

    public TimeSpan? Window { get; set; }

    public RetentionTerminal? Terminal { get; set; }

    public List<ScrubDeclaration> Scrubs { get; } = [];

    public List<StatuteCitation> Citations { get; } = [];

    public bool Closed { get; set; }
}
