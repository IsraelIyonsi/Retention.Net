using Anonymization;
using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.SoundnessTests;

public class Ghost : IAnonymizable
{
    public int Id { get; set; }

    public DateTimeOffset Created { get; set; }

    public string? Secret { get; set; }

    public string? Visible { get; set; }

    public DateTimeOffset Stamp { get; set; }

    public DateTimeOffset? AnonymizedAt { get; set; }
}

public class Labelled
{
    public int Id { get; set; }

    public string? Label { get; set; }

    public DateTimeOffset At { get; set; }
}

public class NoMarker
{
    public int Id { get; set; }

    public string? Email { get; set; }

    public DateTimeOffset At { get; set; }
}

public class Pair
{
    public int A { get; set; }

    public int B { get; set; }

    public DateTimeOffset At { get; set; }
}

public class Animal
{
    public int Id { get; set; }

    public DateTimeOffset Born { get; set; }
}

public class Dog : Animal
{
    public string? Name { get; set; }
}

public class SoundnessTests
{
    private static void Model(ModelBuilder mb)
    {
        mb.Entity<Ghost>().Ignore(g => g.Created).Ignore(g => g.Secret);
        mb.Entity<Labelled>();
        mb.Entity<NoMarker>();
        mb.Entity<Pair>().HasKey(p => new { p.A, p.B });
        mb.Entity<Animal>();
        mb.Entity<Dog>();
    }

    private static Harness Create(Action<RetentionModelBuilder> declare, AnalyzerOptions? analyzer = null) =>
        Harness.Create(declare, Model, analyzer: analyzer);

    [Fact]
    public void Soundness_AnchorNotTemporal_Is_Error()
    {
        using Harness bad = Create(b => b.Retain<Labelled>().AnchorAny(x => x.Label).For(1.Days()).ThenDelete());

        SoundnessGap gap = Assert.Single(bad.Models.GetReport().All);

        Assert.Equal(("Labelled", "Label", SoundnessGapKind.AnchorNotTemporal, SoundnessGapSeverity.Error), (gap.EntityName, gap.Detail, gap.GapKind, gap.Severity));
        using Harness good = Create(b => b.Retain<Labelled>().Anchor(x => x.At).For(1.Days()).ThenDelete());
        Assert.Empty(good.Models.GetReport().All);
    }

    [Fact]
    public void Soundness_ScrubMemberNotPersisted_Is_Error()
    {
        using Harness h = Create(b => b.Retain<Ghost>().Anchor(x => x.Stamp).For(1.Days())
            .ThenAnonymize(x => x.Secret, RetentionStrategy.Redact).ThenAnonymize(x => x.Visible, RetentionStrategy.Redact).KeepRow());

        SoundnessGap gap = Assert.Single(h.Models.GetReport().All);

        Assert.Equal(("Ghost", "Secret", SoundnessGapKind.ScrubMemberNotPersisted, SoundnessGapSeverity.Error), (gap.EntityName, gap.Detail, gap.GapKind, gap.Severity));
    }

    [Fact]
    public void Soundness_AnonymizeWithoutMarker_Is_Error()
    {
        using Harness h = Create(b => b.Retain<NoMarker>().Anchor(x => x.At).For(1.Days()).ThenAnonymize(x => x.Email, RetentionStrategy.Redact).KeepRow());

        SoundnessGap gap = Assert.Single(h.Models.GetReport().All);

        Assert.Equal(("NoMarker", RetentionConstants.AnonymizedAtProperty, SoundnessGapKind.MissingAnonymizedMarker), (gap.EntityName, gap.Detail, gap.GapKind));
        using Harness delete = Create(b => b.Retain<NoMarker>().Anchor(x => x.At).For(1.Days()).ThenDelete());
        Assert.Empty(delete.Models.GetReport().All);
    }

    [Fact]
    public void Soundness_CompositeKey_Is_Error()
    {
        using Harness h = Create(b => b.Retain<Pair>().Anchor(x => x.At).For(1.Days()).ThenDelete());

        SoundnessGap gap = Assert.Single(h.Models.GetReport().All);

        Assert.Equal(("Pair", "A+B", SoundnessGapKind.CompositePrimaryKey), (gap.EntityName, gap.Detail, gap.GapKind));
    }

    [Fact]
    public void Soundness_Inheritance_DefaultTph_Via_BaseType_Is_Error()
    {
        using Harness onBase = Create(b => b.Retain<Animal>().Anchor(x => x.Born).For(1.Days()).ThenDelete());
        using Harness onDerived = Create(b => b.Retain<Dog>().Anchor(x => x.Born).For(1.Days()).ThenDelete());

        string? baseStrategy = onBase.Db.DesignModel.FindEntityType(typeof(Animal))!.GetMappingStrategy();
        string? derivedStrategy = onDerived.Db.DesignModel.FindEntityType(typeof(Dog))!.GetMappingStrategy();
        Assert.Contains(baseStrategy, new string?[] { null, "TPH" });
        string baseLabel = baseStrategy ?? RetentionConstants.TphDefaultLabel;
        string derivedLabel = derivedStrategy ?? RetentionConstants.TphDefaultLabel;
        SoundnessGap baseGap = Assert.Single(onBase.Models.GetReport().All);
        SoundnessGap derivedGap = Assert.Single(onDerived.Models.GetReport().All);

        Assert.Equal(("Animal", baseLabel, SoundnessGapKind.InheritanceHierarchy), (baseGap.EntityName, baseGap.Detail, baseGap.GapKind));
        Assert.Equal(baseLabel, baseGap.Detail);
        Assert.Equal(("Dog", derivedLabel, SoundnessGapKind.InheritanceHierarchy), (derivedGap.EntityName, derivedGap.Detail, derivedGap.GapKind));
    }

    [Fact]
    public void Soundness_FailOpen_Returns_Report_Without_Throwing()
    {
        using Harness h = Create(
            b =>
            {
                b.Retain<Pair>().Anchor(x => x.At).For(1.Days()).ThenDelete();
                b.Retain<NoMarker>().Anchor(x => x.At).For(1.Days()).ThenAnonymize(x => x.Email, RetentionStrategy.Redact).KeepRow();
            },
            new AnalyzerOptions { FailClosedStructural = false });

        SoundnessReport report = h.Models.GetReport();
        h.Models.Validate();

        Assert.Equal(2, report.Errors.Count);
        string expected =
            "Error NoMarker AnonymizedAt: MissingAnonymizedMarker - anonymize rule requires the entity to implement IAnonymizable so the sweep is resumable and idempotent\n"
            + "Error Pair A+B: CompositePrimaryKey - primary key has more than one column; keyset batching needs a single key column";
        Assert.Equal(expected, report.ToString());
    }

    [Fact]
    public void Soundness_FailClosed_Validate_Throws_With_Full_Report()
    {
        using Harness h = Create(b => b.Retain<Pair>().Anchor(x => x.At).For(1.Days()).ThenDelete());

        var ex = Assert.Throws<SoundnessGapException>(() => h.Models.Validate());

        Assert.Single(ex.Report.Errors);
        Assert.Equal(SoundnessGapKind.CompositePrimaryKey, ex.Report.Errors[0].GapKind);
    }

    [Fact]
    public void Introspection_Refuses_Entity_Not_In_Model_And_Unsupported_Key_Type()
    {
        using Harness absent = Harness.Create(b => b.Retain<Labelled>().Anchor(x => x.At).For(1.Days()).ThenDelete(), mb => mb.Entity<Ghost>());
        using Harness shortKey = Harness.Create(b => b.Retain<ShortKeyed>().Anchor(x => x.At).For(1.Days()).ThenDelete(), mb => mb.Entity<ShortKeyed>());

        Assert.Throws<RetentionConfigurationException>(() => absent.Models.GetReport());
        var ex = Assert.Throws<RetentionConfigurationException>(() => shortKey.Models.GetReport());
        Assert.Contains("Int16", ex.Message, StringComparison.Ordinal);
    }
}

public class ShortKeyed
{
    public short Id { get; set; }

    public DateTimeOffset At { get; set; }
}
