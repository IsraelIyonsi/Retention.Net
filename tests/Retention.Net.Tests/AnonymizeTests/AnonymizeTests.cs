using Anonymization;
using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.AnonymizeTests;

public class AnonymizeTests
{
    private static readonly ExecuteOptions Confirmed = new() { Confirm = true };
    private static readonly DateTimeOffset Old = Fixed.AsOf - TimeSpan.FromDays(120);
    private static readonly DateTimeOffset Recent = Fixed.AsOf - TimeSpan.FromDays(10);

    private static async Task<RetentionReceipt> Run(Harness h) => await h.Sweeper.ExecuteAsync(await h.Sweeper.PlanAsync(), Confirmed);

    private static Task<Invoice> Row(Harness h, int id) => h.Db.Set<Invoice>().AsNoTracking().SingleAsync(i => i.Id == id);

    [Fact]
    public async Task Anonymize_Null_Scrubs_Member_Keeps_Row_Sets_Marker()
    {
        using Harness h = Harness.Create(
            b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenAnonymize(x => x.CustomerEmail, RetentionStrategy.AnonymizeNull).KeepRow(),
            seed: Seed.Invoices(Seed.Invoice(1, Old), Seed.Invoice(2, Recent)));

        RetentionReceipt receipt = await Run(h);

        Invoice swept = await Row(h, 1);
        Assert.Equal((null, (DateTimeOffset?)Fixed.AsOf, 101m, "note", "Ada Obi", "08031234567"), (swept.CustomerEmail, swept.AnonymizedAt, swept.Total, swept.Note, swept.CustomerName, swept.CustomerPhone));
        Invoice untouched = await Row(h, 2);
        Assert.Equal(("ada@x.io", (DateTimeOffset?)null), (untouched.CustomerEmail, untouched.AnonymizedAt));
        Assert.Equal(1, receipt.Rules[0].RowsAffected);
        Assert.Equal(2, await h.Db.Set<Invoice>().CountAsync());
    }

    [Fact]
    public async Task Anonymize_Redact_Uses_Core_Derived_Placeholder()
    {
        using Harness h = Harness.Create(
            b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenAnonymize(x => x.Note, RetentionStrategy.Redact).KeepRow(),
            seed: Seed.Invoices(Seed.Invoice(1, Old, note: "secret one"), Seed.Invoice(2, Old, note: "secret two"), Seed.Invoice(3, Old, note: "secret three"), Seed.Invoice(4, Recent, note: "keep")));
        object? expected = new RedactStrategy().Apply(RetentionConstants.RedactProbe, default(AnonymizationContext));

        await Run(h);

        string?[] notes = (await h.Db.Set<Invoice>().AsNoTracking().OrderBy(i => i.Id).ToListAsync()).Select(i => i.Note).ToArray();
        Assert.Equal(new[] { (string?)expected, (string?)expected, (string?)expected, "keep" }, notes);
        List<CapturedCommand> updates = h.Commands.Mutations.ToList();
        Assert.Equal(2, updates.Count);
        Assert.Single(updates, u => u.Text.Contains("\"Note\"", StringComparison.Ordinal) && !u.Text.Contains("AnonymizedAt", StringComparison.Ordinal));
        Assert.Single(updates, u => u.Text.Contains("AnonymizedAt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Anonymize_Redact_Follows_The_Factory_Strategy_Not_A_Hardcoded_Literal()
    {
        using Harness h = Harness.Create(
            b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenAnonymize(x => x.Note, RetentionStrategy.Redact).KeepRow(),
            seed: Seed.Invoices(Seed.Invoice(1, Old, note: "secret")));
        h.Strategies = new RetentionStrategyFactory(h.Hash, () => new RedactStrategy("<<custom>>"));

        await Run(h);

        Assert.Equal("<<custom>>", (await Row(h, 1)).Note);
    }
}
