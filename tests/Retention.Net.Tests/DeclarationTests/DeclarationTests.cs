using Anonymization;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.DeclarationTests;

public class Address
{
    public string? City { get; set; }
}

public class Residence
{
    public int Id { get; set; }

    public DateTimeOffset Stamp { get; set; }

    public Address Address { get; set; } = new();
}

public class DeclarationTests
{
    public static IEnumerable<object[]> IncompleteRules() =>
    [
        [(Action<RetentionModelBuilder>)(b => b.Retain<AuditBlob>().Anchor(x => x.CreatedAt).For(1.Days())), "terminal"],
        [(Action<RetentionModelBuilder>)(b => b.Retain<AuditBlob>().Anchor(x => x.CreatedAt).For(1.Days()).ThenAnonymize(x => x.Payload, RetentionStrategy.Redact)), "KeepRow"],
        [(Action<RetentionModelBuilder>)(b => b.Retain<AuditBlob>().Citing(StatuteCatalog.GdprStorageLimitation)), "anchor"],
    ];

    [Theory]
    [MemberData(nameof(IncompleteRules))]
    public void Builder_NoTerminal_Or_UnclosedAnonymize_Throws(Action<RetentionModelBuilder> declare, string fragment)
    {
        var builder = new RetentionModelBuilder();
        declare(builder);

        var ex = Assert.Throws<RetentionConfigurationException>(() => builder.Build());

        Assert.Contains(fragment, ex.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(AuditBlob), ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Builder_Complete_Rules_Build_Without_Throwing()
    {
        var builder = new RetentionModelBuilder();
        builder.Retain<AuditBlob>().Anchor(x => x.CreatedAt).For(1.Days()).ThenDelete();
        builder.Retain<Invoice>().Anchor(x => x.IssuedAt).For(2.Days()).ThenAnonymize(x => x.Note, RetentionStrategy.Redact).KeepRow();

        RetentionModel model = builder.Build();

        Assert.Equal(2, model.Declarations.Count);
    }

    [Fact]
    public void Builder_TwoTerminals_Throws()
    {
        var builder = new RetentionModelBuilder();
        RetentionTerminalBuilder<Invoice> terminal = builder.Retain<Invoice>().Anchor(x => x.IssuedAt).For(1.Days());
        terminal.ThenDelete();

        var ex = Assert.Throws<RetentionConfigurationException>(() => terminal.ThenAnonymize(x => x.Note, RetentionStrategy.Redact));

        Assert.Contains("terminal", ex.Message, StringComparison.Ordinal);
        Assert.Throws<RetentionConfigurationException>(() => terminal.ThenDelete());
    }

    public static IEnumerable<object[]> InvalidDeclarations() =>
    [
        [(Action<RetentionModelBuilder>)(b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(1.Days())
            .ThenAnonymize(x => x.Note, RetentionStrategy.Redact).ThenAnonymize(x => x.Note, RetentionStrategy.AnonymizeNull)), typeof(RetentionConfigurationException)],
        [(Action<RetentionModelBuilder>)(b => b.Retain<Residence>().Anchor(x => x.Stamp).For(1.Days())
            .ThenAnonymize(x => x.Address.City, RetentionStrategy.Redact)), typeof(RetentionConfigurationException)],
        [(Action<RetentionModelBuilder>)(b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(TimeSpan.Zero)), typeof(ArgumentOutOfRangeException)],
        [(Action<RetentionModelBuilder>)(b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(TimeSpan.FromDays(-1))), typeof(ArgumentOutOfRangeException)],
        [(Action<RetentionModelBuilder>)(b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(1.Days())
            .ThenAnonymize(x => x.Total, RetentionStrategy.AnonymizeNull)), typeof(RetentionConfigurationException)],
        [(Action<RetentionModelBuilder>)(b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(1.Days())
            .ThenAnonymize(x => x.Total, RetentionStrategy.Redact)), typeof(RetentionConfigurationException)],
    ];

    [Theory]
    [MemberData(nameof(InvalidDeclarations))]
    public void Builder_Invalid_Declarations_Throw(Action<RetentionModelBuilder> declare, Type expected)
    {
        Exception ex = Assert.ThrowsAny<Exception>(() => declare(new RetentionModelBuilder()));

        Assert.IsType(expected, ex);
    }

    [Fact]
    public void Builder_RetainTwice_Accumulates_One_Rule()
    {
        var builder = new RetentionModelBuilder();
        RetentionRuleBuilder<AuditBlob> first = builder.Retain<AuditBlob>();
        RetentionRuleBuilder<AuditBlob> second = builder.Retain<AuditBlob>();
        first.Citing(StatuteCatalog.GdprStorageLimitation);
        second.Citing(StatuteCatalog.NdpaStorageLimitation);
        second.Anchor(x => x.CreatedAt).For(1.Days()).ThenDelete();

        RetentionModel model = builder.Build();

        RuleDeclaration declaration = Assert.Single(model.Declarations);
        Assert.Equal(new[] { StatuteCatalog.GdprStorageLimitation, StatuteCatalog.NdpaStorageLimitation }, declaration.Citations.ToArray());
        Assert.Equal(typeof(AuditBlob), declaration.EntityType);
    }

    public static IEnumerable<object[]> StrategyMap() =>
    [
        [RetentionStrategy.AnonymizeNull, typeof(NullStrategy), AnonymizationGuarantee.Irreversible, null!],
        [RetentionStrategy.Redact, typeof(RedactStrategy), AnonymizationGuarantee.Irreversible, "[redacted]"],
        [RetentionStrategy.Mask(2, 2), typeof(MaskStrategy), AnonymizationGuarantee.Irreversible, "08*******67"],
        [RetentionStrategy.Hash, typeof(HashStrategy), AnonymizationGuarantee.Pseudonymized, "h1:"],
    ];

    [Theory]
    [MemberData(nameof(StrategyMap))]
    public void StrategyFactory_Maps_Each_ScrubAction(RetentionStrategy strategy, Type expectedType, AnonymizationGuarantee guarantee, string? expectedOutput)
    {
        var hash = new HashStrategy(Harness.HashKey, Harness.HashSalt);
        var factory = new RetentionStrategyFactory(hash);

        IAnonymizationStrategy created = factory.Create(strategy);

        Assert.IsType(expectedType, created);
        Assert.Equal(guarantee, created.Guarantee);
        Assert.Equal(guarantee, factory.GuaranteeOf(strategy));
        object? output = ((SynchronousStrategy)created).Apply("08031234567", default);
        if (expectedOutput is null)
        {
            Assert.Null(output);
        }
        else if (expectedOutput == "h1:")
        {
            Assert.StartsWith("h1:", (string)output!, StringComparison.Ordinal);
            Assert.Same(hash, created);
        }
        else if (expectedOutput == "[redacted]")
        {
            Assert.Equal(new RedactStrategy().Apply("x", default), output);
        }
        else
        {
            Assert.Equal(expectedOutput, output);
        }
    }

    [Fact]
    public void StrategyFactory_Rejects_Negative_Mask_And_Missing_Hash()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RetentionStrategy.Mask(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => RetentionStrategy.Mask(0, -1));

        var ex = Assert.Throws<InvalidOperationException>(() => new RetentionStrategyFactory().Create(RetentionStrategy.Hash));
        Assert.Contains("AddRetentionHash", ex.Message, StringComparison.Ordinal);
        Assert.Equal(AnonymizationGuarantee.Pseudonymized, new RetentionStrategyFactory().GuaranteeOf(RetentionStrategy.Hash));
    }

    [Fact]
    public void Strategy_Selector_Carries_Action_And_Mask_Parameters()
    {
        Assert.Equal(ScrubAction.AnonymizeNull, RetentionStrategy.AnonymizeNull.Action);
        Assert.Equal(ScrubAction.Redact, RetentionStrategy.Redact.Action);
        Assert.Equal(ScrubAction.Hash, RetentionStrategy.Hash.Action);
        RetentionStrategy mask = RetentionStrategy.Mask(3, 1);
        Assert.Equal((ScrubAction.Mask, 3, 1), (mask.Action, mask.MaskKeepFirst, mask.MaskKeepLast));
    }

    [Fact]
    public void RetentionWindows_Helpers_Exact()
    {
        Assert.Equal(TimeSpan.FromDays(90), 90.Days());
        Assert.Equal(TimeSpan.FromHours(36), 36.Hours());
        Assert.Equal(TimeSpan.FromMinutes(5), 5.Minutes());
        Assert.NotEqual(TimeSpan.FromDays(91), 90.Days());
        Assert.NotEqual(90.Days(), 90.Hours());
    }
}
