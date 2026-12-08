using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.DeleteTests;

public class Legacy
{
    public int Id { get; set; }

    public DateTime StampUtc { get; set; }
}

public class Ticket
{
    public int Id { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }
}

public class DeleteTests
{
    private static readonly ExecuteOptions Confirmed = new() { Confirm = true };
    private static readonly DateTimeOffset Old = Fixed.AsOf - TimeSpan.FromDays(120);
    private static readonly DateTimeOffset Recent = Fixed.AsOf - TimeSpan.FromDays(10);

    private static void Model(ModelBuilder mb)
    {
        StandardModel.Configure(mb);
        mb.Entity<Legacy>();
        mb.Entity<Ticket>();
    }

    private static void DeclareBlobDelete(RetentionModelBuilder b) =>
        b.Retain<AuditBlob>().Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete();

    private static async Task<int[]> BlobIds(Harness h) => (await h.Db.Set<AuditBlob>().AsNoTracking().Select(x => x.Id).ToListAsync()).Order().ToArray();

    private static async Task<RetentionReceipt> Run(Harness h)
    {
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        return await h.Sweeper.ExecuteAsync(plan, Confirmed);
    }

    [Fact]
    public async Task Delete_Removes_Expired_Rows()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, Model, Seed.CanaryBlobs());

        RetentionReceipt receipt = await Run(h);

        Assert.Equal(new[] { 3, 4 }, await BlobIds(h));
        RuleSweepSummary summary = Assert.Single(receipt.Rules);
        Assert.Equal(("AuditBlob", RetentionTerminal.Delete, 2, RetentionOutcome.Swept), (summary.EntityName, summary.Terminal, summary.RowsAffected, receipt.Outcome));
    }

    [Fact]
    public async Task Anchor_Boundary_Is_Inclusive()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, Model, Seed.CanaryBlobs());
        RetentionPlan plan = await h.Sweeper.PlanAsync();

        Assert.Equal(2, plan.Rules[0].EstimatedRows);
        await h.Sweeper.ExecuteAsync(plan, Confirmed);

        int[] remaining = await BlobIds(h);
        Assert.Equal(new[] { 3, 4 }, remaining);
        Assert.DoesNotContain(2, remaining);
        Assert.Contains(3, remaining);
    }

    [Fact]
    public async Task Anchor_Invariant_Across_Culture()
    {
        int[] invariant;
        using (Harness plain = Harness.Create(DeclareBlobDelete, Model, Seed.CanaryBlobs()))
        {
            using var scope = new CultureScope("");
            RetentionPlan plan = await plain.Sweeper.PlanAsync();
            await plain.Sweeper.ExecuteAsync(plan, Confirmed);
            invariant = await BlobIds(plain);
            Assert.Equal(2, plan.Rules[0].EstimatedRows);
        }

        using Harness turkish = Harness.Create(DeclareBlobDelete, Model, Seed.CanaryBlobs());
        using var tr = new CultureScope("tr-TR");
        RetentionPlan trPlan = await turkish.Sweeper.PlanAsync();
        RetentionReceipt receipt = await turkish.Sweeper.ExecuteAsync(trPlan, Confirmed);

        Assert.Equal(2, trPlan.Rules[0].EstimatedRows);
        Assert.Equal(2, receipt.Rules[0].RowsAffected);
        Assert.Equal(invariant, await BlobIds(turkish));
        Assert.Equal(new[] { 3, 4 }, invariant);
    }

    [Fact]
    public async Task Anchor_Invariant_Across_StoredOffset()
    {
        using Harness h = Harness.Create(
            DeclareBlobDelete,
            Model,
            Seed.Blobs(
                (1, new DateTimeOffset(2026, 3, 2, 23, 0, 0, TimeSpan.FromHours(-2))),
                (2, new DateTimeOffset(2026, 3, 3, 1, 0, 0, TimeSpan.FromHours(2)))));

        RetentionPlan plan = await h.Sweeper.PlanAsync();
        await h.Sweeper.ExecuteAsync(plan, Confirmed);

        Assert.Equal(1, plan.Rules[0].EstimatedRows);
        Assert.Equal(new[] { 1 }, await BlobIds(h));
    }

    [Fact]
    public async Task Anchor_DateTime_Compares_Against_Cutoff_Utc()
    {
        DateTime cutoff = Fixed.Cutoff90.UtcDateTime;
        using Harness h = Harness.Create(
            b => b.Retain<Legacy>().Anchor(x => x.StampUtc).For(Fixed.Ninety).ThenDelete(),
            Model,
            db =>
            {
                db.AddRange(
                    new Legacy { Id = 1, StampUtc = cutoff.AddDays(-10) },
                    new Legacy { Id = 2, StampUtc = cutoff },
                    new Legacy { Id = 3, StampUtc = cutoff.AddTicks(1) },
                    new Legacy { Id = 4, StampUtc = cutoff.AddDays(10) });
                db.SaveChanges();
            });

        RetentionReceipt receipt = await Run(h);

        Assert.Equal(2, receipt.Rules[0].RowsAffected);
        Assert.Equal(new[] { 3, 4 }, (await h.Db.Set<Legacy>().AsNoTracking().Select(x => x.Id).ToListAsync()).Order().ToArray());
    }

    [Fact]
    public async Task Anchor_NullableAnchor_NullValue_Survives_Sweep()
    {
        using Harness h = Harness.Create(
            b => b.Retain<Ticket>().Anchor(x => x.ClosedAt).For(Fixed.Ninety).ThenDelete(),
            Model,
            db =>
            {
                db.AddRange(new Ticket { Id = 1, ClosedAt = null }, new Ticket { Id = 2, ClosedAt = Old }, new Ticket { Id = 3, ClosedAt = Recent });
                db.SaveChanges();
            });

        RetentionReceipt receipt = await Run(h);

        Assert.Equal(1, receipt.Rules[0].RowsAffected);
        Assert.Equal(new[] { 1, 3 }, (await h.Db.Set<Ticket>().AsNoTracking().Select(x => x.Id).ToListAsync()).Order().ToArray());
    }

    [Fact]
    public async Task Delete_ChildFirst_No_Fk_Violation()
    {
        using Harness h = Harness.Create(
            b =>
            {
                b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenDelete();
                b.Retain<InvoiceLine>().Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete();
            },
            Model,
            Seed.All(
                Seed.Invoices(Seed.Invoice(1, Old), Seed.Invoice(2, Old), Seed.Invoice(3, Recent)),
                db =>
                {
                    db.AddRange(
                        new InvoiceLine { Id = 1, InvoiceId = 1, CreatedAt = Old },
                        new InvoiceLine { Id = 2, InvoiceId = 1, CreatedAt = Old },
                        new InvoiceLine { Id = 3, InvoiceId = 2, CreatedAt = Old },
                        new InvoiceLine { Id = 4, InvoiceId = 2, CreatedAt = Old },
                        new InvoiceLine { Id = 5, InvoiceId = 3, CreatedAt = Recent },
                        new InvoiceLine { Id = 6, InvoiceId = 3, CreatedAt = Recent });
                    db.SaveChanges();
                }));

        RetentionReceipt receipt = await Run(h);

        Assert.Equal(new[] { "InvoiceLine", "Invoice" }, receipt.Rules.Select(r => r.EntityName).ToArray());
        Assert.Equal(new[] { 4, 2 }, receipt.Rules.Select(r => r.RowsAffected).ToArray());
        Assert.Equal(new[] { 3 }, await h.Db.Set<Invoice>().AsNoTracking().Select(x => x.Id).ToArrayAsync());
        Assert.Equal(new[] { 5, 6 }, (await h.Db.Set<InvoiceLine>().AsNoTracking().Select(x => x.Id).ToListAsync()).Order().ToArray());
    }

    [Fact]
    public async Task ReSweep_Delete_Is_NoOp()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, Model, Seed.CanaryBlobs());
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        RetentionReceipt first = await h.Sweeper.ExecuteAsync(plan, Confirmed);
        h.Commands.Commands.Clear();

        RetentionReceipt second = await h.Sweeper.ExecuteAsync(await h.Sweeper.PlanAsync(), Confirmed);

        Assert.Equal((RetentionOutcome.Swept, 2), (first.Outcome, first.Rules[0].RowsAffected));
        Assert.Equal((RetentionOutcome.NothingToSweep, 0), (second.Outcome, second.Rules[0].RowsAffected));
        Assert.Empty(h.Commands.Mutations);
        Assert.Equal(new[] { 3, 4 }, await BlobIds(h));
    }
}
