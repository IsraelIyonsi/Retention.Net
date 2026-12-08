using Anonymization;
using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.AnonymizeTests;

public class ValueDependentTests
{
    private static readonly ExecuteOptions Confirmed = new() { Confirm = true };
    private static readonly DateTimeOffset Old = Fixed.AsOf - TimeSpan.FromDays(120);
    private static readonly DateTimeOffset Recent = Fixed.AsOf - TimeSpan.FromDays(10);

    private static async Task<RetentionReceipt> Run(Harness h, ExecuteOptions? options = null) =>
        await h.Sweeper.ExecuteAsync(await h.Sweeper.PlanAsync(), options ?? Confirmed);

    private static async Task<List<Invoice>> Rows(Harness h) => await h.Db.Set<Invoice>().AsNoTracking().OrderBy(i => i.Id).ToListAsync();

    private static void DeclareMask(RetentionModelBuilder b) =>
        b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenAnonymize(x => x.CustomerPhone, RetentionStrategy.Mask(2, 2)).KeepRow();

    [Fact]
    public async Task Anonymize_Mask_Produces_Exact_Masked_Value()
    {
        using Harness h = Harness.Create(DeclareMask, seed: Seed.Invoices(Seed.Invoice(1, Old, phone: "08031234567"), Seed.Invoice(2, Recent, phone: "08031234567")));

        await Run(h);

        List<Invoice> rows = await Rows(h);
        Assert.Equal("08*******67", rows[0].CustomerPhone);
        Assert.Equal(11, rows[0].CustomerPhone!.Length);
        Assert.Equal("08031234567", rows[1].CustomerPhone);
        Assert.Equal(((DateTimeOffset?)Fixed.AsOf, (DateTimeOffset?)null), (rows[0].AnonymizedAt, rows[1].AnonymizedAt));
    }

    [Fact]
    public async Task Anonymize_Mask_MultiRow_Differing_Values_Each_Computed_Per_Row()
    {
        using Harness h = Harness.Create(
            DeclareMask,
            seed: Seed.Invoices(
                Seed.Invoice(1, Old, phone: "08031234567"),
                Seed.Invoice(2, Old, phone: "departed@x.io"),
                Seed.Invoice(3, Old, phone: "Olufunmilayo")));

        await Run(h);

        string?[] phones = (await Rows(h)).Select(r => r.CustomerPhone).ToArray();
        Assert.Equal(new[] { "08*******67", "de*********io", "Ol********yo" }, phones);
        Assert.Equal(3, phones.Distinct().Count());
    }

    [Fact]
    public async Task Anonymize_Hash_MultiRow_Each_Computed_Per_Row()
    {
        string[] emails = ["ada@x.io", "bayo@x.io", "chi@x.io"];
        using Harness h = Harness.Create(
            b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenAnonymize(x => x.CustomerEmail, RetentionStrategy.Hash).KeepRow(),
            seed: Seed.Invoices(Seed.Invoice(1, Old, email: emails[0]), Seed.Invoice(2, Old, email: emails[1]), Seed.Invoice(3, Old, email: emails[2])));

        RetentionReceipt receipt = await Run(h);

        string?[] hashed = (await Rows(h)).Select(r => r.CustomerEmail).ToArray();
        string[] expected = emails.Select(e => (string)h.Hash.Apply(e, default)!).ToArray();
        Assert.Equal(expected, hashed);
        Assert.All(hashed, v => Assert.Equal(67, v!.Length));
        Assert.All(hashed, v => Assert.StartsWith("h1:", v, StringComparison.Ordinal));
        Assert.Equal(3, hashed.Distinct().Count());
        Assert.True(receipt.Rules[0].IsPseudonymizationWarning);
    }

    [Fact]
    public async Task Anonymize_MultipleMembers_OneRow_AllScrubbed_MarkerOnce()
    {
        using Harness h = Harness.Create(
            b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety)
                .ThenAnonymize(x => x.CustomerEmail, RetentionStrategy.Hash)
                .ThenAnonymize(x => x.CustomerPhone, RetentionStrategy.Mask(2, 2))
                .ThenAnonymize(x => x.CustomerName, RetentionStrategy.AnonymizeNull)
                .KeepRow(),
            seed: Seed.Invoices(Seed.Invoice(1, Old)));

        await Run(h);

        Invoice row = (await Rows(h)).Single();
        Assert.StartsWith("h1:", row.CustomerEmail, StringComparison.Ordinal);
        Assert.Equal(("08*******67", null, (DateTimeOffset?)Fixed.AsOf), (row.CustomerPhone, row.CustomerName, row.AnonymizedAt));
        Assert.Single(h.Commands.Mutations, c => c.Text.Contains("AnonymizedAt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Anonymize_NaiveRefilterPerMember_Would_UnderScrub_Companion()
    {
        using Harness h = Harness.Create(_ => { }, seed: Seed.Invoices(Seed.Invoice(1, Old)));
        DateTimeOffset cutoff = Fixed.Cutoff90;

        int first = await h.Db.Set<Invoice>().Where(i => i.AnonymizedAt == null && i.IssuedAt <= cutoff)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.CustomerName, (string?)null).SetProperty(i => i.AnonymizedAt, (DateTimeOffset?)Fixed.AsOf));
        int second = await h.Db.Set<Invoice>().Where(i => i.AnonymizedAt == null && i.IssuedAt <= cutoff)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.CustomerPhone, (string?)null));

        Assert.Equal((1, 0), (first, second));
        Assert.Equal("08031234567", (await Rows(h)).Single().CustomerPhone);
    }

    [Fact]
    public async Task Resume_After_Partial_Sweep_Converges()
    {
        DateTimeOffset earlier = Fixed.AsOf - TimeSpan.FromDays(30);
        using Harness h = Harness.Create(
            b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenAnonymize(x => x.CustomerEmail, RetentionStrategy.AnonymizeNull).KeepRow(),
            seed: Seed.Invoices(Enumerable.Range(1, 250).Select(i => Seed.Invoice(i, Old, anonymizedAt: i <= 100 ? earlier : null)).ToArray()));

        RetentionReceipt receipt = await Run(h, new ExecuteOptions { Confirm = true, BatchSize = 100 });

        Assert.Equal(150, receipt.Rules[0].RowsAffected);
        List<Invoice> rows = await Rows(h);
        Assert.All(rows.Take(100), r => Assert.Equal(((DateTimeOffset?)earlier, "ada@x.io"), (r.AnonymizedAt, r.CustomerEmail)));
        Assert.All(rows.Skip(100), r => Assert.Equal(((DateTimeOffset?)Fixed.AsOf, (string?)null), (r.AnonymizedAt, r.CustomerEmail)));
        Assert.Equal(0, await h.Db.Set<Invoice>().CountAsync(i => i.IssuedAt <= Fixed.Cutoff90 && i.AnonymizedAt == null));
    }

    [Fact]
    public async Task Batch_ChangeTracker_Stays_Bounded_Across_Batches()
    {
        using Harness h = Harness.Create(DeclareMask, seed: Seed.Invoices(Enumerable.Range(1, 250).Select(i => Seed.Invoice(i, Old)).ToArray()));
        var tracked = new List<int>();
        h.Commits.OnCommitted = db => tracked.Add(db.ChangeTracker.Entries().Count());

        await Run(h, new ExecuteOptions { Confirm = true, BatchSize = 100 });

        Assert.Equal(new[] { 100, 100, 50 }, tracked.ToArray());
        Assert.All(tracked, count => Assert.True(count <= 100));
        Assert.Empty(h.Db.ChangeTracker.Entries());
        Assert.Equal(250, await h.Db.Set<Invoice>().CountAsync(i => i.CustomerPhone == "08*******67"));
    }

    [Fact]
    public async Task Batch_Anonymize_Marker_Failure_RollsBack_Scrubs_And_Rerun_Converges()
    {
        using Harness h = Harness.Create(
            b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety)
                .ThenAnonymize(x => x.CustomerName, RetentionStrategy.AnonymizeNull)
                .ThenAnonymize(x => x.CustomerPhone, RetentionStrategy.Mask(2, 2))
                .KeepRow(),
            seed: Seed.Invoices(Seed.Invoice(1, Old), Seed.Invoice(2, Old)));
        h.Db.Database.ExecuteSqlRaw("CREATE TRIGGER fail_marker BEFORE UPDATE OF AnonymizedAt ON \"Invoice\" BEGIN SELECT RAISE(ABORT, 'injected'); END;");
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        var recordingLock = new RecordingSweepLock();
        h.SweepLock = recordingLock;

        await Assert.ThrowsAnyAsync<Exception>(() => h.Sweeper.ExecuteAsync(plan, Confirmed));

        List<Invoice> untouched = await Rows(h);
        Assert.All(untouched, r => Assert.Equal(("Ada Obi", "08031234567", (DateTimeOffset?)null), (r.CustomerName, r.CustomerPhone, r.AnonymizedAt)));
        Assert.Equal(0, h.Commits.Commits);
        Assert.Empty(h.Sink.Receipts);
        Assert.Equal(1, recordingLock.Disposes);

        h.Db.Database.ExecuteSqlRaw("DROP TRIGGER fail_marker;");
        RetentionReceipt receipt = await h.Sweeper.ExecuteAsync(plan, Confirmed);

        Assert.Equal(2, receipt.Rules[0].RowsAffected);
        Assert.All(await Rows(h), r => Assert.Equal((null, "08*******67", (DateTimeOffset?)Fixed.AsOf), (r.CustomerName, r.CustomerPhone, r.AnonymizedAt)));
    }
}
