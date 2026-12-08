namespace Retention;

public sealed class RetentionModel
{
    internal RetentionModel(IReadOnlyList<RuleDeclaration> declarations, IReadOnlyList<RetentionRule> rules)
    {
        Declarations = declarations;
        Rules = rules;
    }

    public IReadOnlyList<RetentionRule> Rules { get; }

    internal IReadOnlyList<RuleDeclaration> Declarations { get; }

    public RetentionRule? FindRule(Type entityType) => Rules.FirstOrDefault(r => r.EntityType == entityType);
}
