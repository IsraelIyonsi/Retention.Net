namespace Retention;

/// <summary>Fluent retention-rule declaration surface. One rule per entity type; no attributes in v1.</summary>
public sealed class RetentionModelBuilder
{
    private readonly Dictionary<Type, RuleDeclaration> _declarations = [];

    /// <summary>Begins or continues the single retention rule for <typeparamref name="T"/>.</summary>
    public RetentionRuleBuilder<T> Retain<T>()
        where T : class
    {
        if (!_declarations.TryGetValue(typeof(T), out RuleDeclaration? declaration))
        {
            declaration = new RuleDeclaration(typeof(T));
            _declarations[typeof(T)] = declaration;
        }

        return new RetentionRuleBuilder<T>(declaration);
    }

    internal RetentionModel Build()
    {
        List<RuleDeclaration> ordered = _declarations.Values.OrderBy(d => d.EntityType.FullName, StringComparer.Ordinal).ToList();
        foreach (RuleDeclaration declaration in ordered)
        {
            Validate(declaration);
        }

        return new RetentionModel(ordered, []);
    }

    private static void Validate(RuleDeclaration declaration)
    {
        string name = declaration.EntityType.Name;
        if (declaration.Anchor is null)
        {
            throw new RetentionConfigurationException($"The retention rule for {name} has no anchor. Call Anchor(...).");
        }

        if (declaration.Window is null)
        {
            throw new RetentionConfigurationException($"The retention rule for {name} has no window. Call For(...).");
        }

        if (declaration.Terminal is null)
        {
            throw new RetentionConfigurationException($"The retention rule for {name} has no terminal. Call ThenDelete() or ThenAnonymize(...).KeepRow().");
        }

        if (declaration.Terminal == RetentionTerminal.AnonymizeKeepRow && !declaration.Closed)
        {
            throw new RetentionConfigurationException($"The anonymize rule for {name} is not closed. Finish it with KeepRow().");
        }

        if (declaration.Scrubs.Any(s => s.Property.Name == declaration.Anchor.Name))
        {
            throw new RetentionConfigurationException($"The retention rule for {name} scrubs its own anchor member {declaration.Anchor.Name}.");
        }
    }
}
