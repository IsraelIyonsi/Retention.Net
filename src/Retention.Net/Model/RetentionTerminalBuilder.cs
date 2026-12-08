using System.Linq.Expressions;

namespace Retention;

public sealed class RetentionTerminalBuilder<T>
    where T : class
{
    private readonly RuleDeclaration _declaration;

    internal RetentionTerminalBuilder(RuleDeclaration declaration) => _declaration = declaration;

    /// <summary>Delete-on-expiry: removes the whole row, child-first in FK order. Terminal and chain-closing.</summary>
    public void ThenDelete()
    {
        ClaimTerminal(RetentionTerminal.Delete);
        _declaration.Closed = true;
    }

    /// <summary>Anonymize-on-expiry: scrubs one member and keeps the row. Chain more scrubs, then close with KeepRow().</summary>
    public RetentionAnonymizeBuilder<T> ThenAnonymize<TMember>(Expression<Func<T, TMember>> member, RetentionStrategy strategy)
    {
        ClaimTerminal(RetentionTerminal.AnonymizeKeepRow);
        var builder = new RetentionAnonymizeBuilder<T>(_declaration);
        return builder.ThenAnonymize(member, strategy);
    }

    private void ClaimTerminal(RetentionTerminal terminal)
    {
        if (_declaration.Terminal is not null)
        {
            throw new RetentionConfigurationException($"The retention rule for {typeof(T).Name} already has a terminal; a rule has exactly one terminal.");
        }

        _declaration.Terminal = terminal;
    }
}
