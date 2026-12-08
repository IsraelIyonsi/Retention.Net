using Anonymization;
using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.IdempotencyTests;

public class IdempotencyTests
{
    private static readonly ExecuteOptions Confirmed = new() { Confirm = true };
    private static readonly DateTimeOffset Old = Fixed.AsOf - TimeSpan.FromDays(120);

    private static void DeclareNull(RetentionModelBuilder b) =>
        b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenAnonymize(x => x.CustomerEmail, RetentionStrategy.AnonymizeNull).KeepRow();

    [Fact]
    public async Task ReSweep_Anonymize_Is_NoOp_Via_Marker()
    {
        using Harness h = Harness.Create(DeclareNull, seed: Seed.Invoices(Seed.Invoice(1, Old), Seed.Invoice(2, Old)));
        RetentionReceipt first = await h.Sweeper.ExecuteAsync(await h.Sweeper.PlanAsync(), Confirmed);
        h.Clock.Now = Fixed.AsOf.AddDays(10);
        h.Commands.Commands.Clear();

        RetentionReceipt second = await h.Sweeper.ExecuteAsync(await h.Sweeper.PlanAsync(), Confirmed);

        Assert.Equal((RetentionOutcome.Swept, 2), (first.Outcome, first.Rules[0].RowsAffected));
        Assert.Equal((RetentionOutcome.NothingToSweep, 0), (second.Outcome, second.Rules[0].RowsAffected));
        Assert.Empty(h.Commands.Mutations);
        List<Invoice> rows = await h.Db.Set<Invoice>().AsNoTracking().ToListAsync();
        Assert.All(rows, r => Assert.Equal((DateTimeOffset?)Fixed.AsOf, r.AnonymizedAt));
        Assert.NotEqual(second.AsOf, rows[0].AnonymizedAt);
    }

    [Fact]
    public async Task Sweep_Not_Driven_By_Ciphertext_Shape()
    {
        var store = new InMemoryCryptoShredKeyStore();
        string cipherShaped = (string)(await new CryptoShredStrategy(store).ApplyAsync("plain", new AnonymizationContext("subject", "Invoice.CustomerEmail")))!;
        Assert.StartsWith("cs1:", cipherShaped, StringComparison.Ordinal);
        using Harness h = Harness.Create(DeclareNull, seed: Seed.Invoices(Seed.Invoice(1, Old, email: cipherShaped)));

        RetentionPlan plan = await h.Sweeper.PlanAsync();
        RetentionReceipt receipt = await h.Sweeper.ExecuteAsync(plan, Confirmed);

        Assert.Equal(1, plan.Rules[0].EstimatedRows);
        Assert.Equal(1, receipt.Rules[0].RowsAffected);
        Invoice row = await h.Db.Set<Invoice>().AsNoTracking().SingleAsync();
        Assert.Equal((null, (DateTimeOffset?)Fixed.AsOf), (row.CustomerEmail, row.AnonymizedAt));
    }
}
