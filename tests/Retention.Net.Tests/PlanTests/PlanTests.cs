using System.Text.Json;
using Anonymization;
using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.SoundnessTests;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.PlanTests;

public class Ticket
{
    public int Id { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }
}

public class PlanTests
{
    private static readonly DateTimeOffset Old = Fixed.AsOf - TimeSpan.FromDays(120);
    private static readonly DateTimeOffset Recent = Fixed.AsOf - TimeSpan.FromDays(10);

    private static void Model(ModelBuilder mb)
    {
        StandardModel.Configure(mb);
        mb.Entity<Ghost>().Ignore(g => g.Created).Ignore(g => g.Secret);
        mb.Entity<Ticket>();
    }

    private static Action<DbContext> Standard() => Seed.All(
        Seed.Invoices(
            Seed.Invoice(1, Old),
            Seed.Invoice(2, Old),
            Seed.Invoice(3, Recent),
            Seed.Invoice(4, Old, anonymizedAt: Fixed.AsOf - TimeSpan.FromDays(5))),
        Seed.CanaryBlobs());

    private static void Declare(RetentionModelBuilder b)
    {
        b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety)
            .ThenAnonymize(x => x.CustomerEmail, RetentionStrategy.AnonymizeNull).KeepRow();
        b.Retain<AuditBlob>().Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete();
    }

    [Fact]
    public async Task Soundness_AnchorNotPersisted_Is_Error()
    {
        using Harness h = Harness.Create(b => b.Retain<Ghost>().Anchor(x => x.Created).For(1.Days()).ThenDelete(), Model);

        SoundnessGap gap = Assert.Single(h.Models.GetReport().All);
        var ex = await Assert.ThrowsAsync<SoundnessGapException>(() => h.Sweeper.PlanAsync());

        Assert.Equal(("Ghost", "Created", SoundnessGapKind.AnchorNotPersisted, SoundnessGapSeverity.Error), (gap.EntityName, gap.Detail, gap.GapKind, gap.Severity));
        Assert.Single(ex.Report.Errors);
    }

    [Fact]
    public async Task Anchor_Cutoff_Is_AsOf_Minus_Window()
    {
        using Harness h = Harness.Create(b => b.Retain<AuditBlob>().Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete(), Model, Seed.CanaryBlobs());

        RetentionPlan plan = await h.Sweeper.PlanAsync();

        Assert.Equal(new DateTimeOffset(2026, 3, 3, 0, 0, 0, TimeSpan.Zero), plan.Rules[0].Cutoff);
        Assert.NotEqual(Fixed.AsOf, plan.Rules[0].Cutoff);
        Assert.NotEqual(Fixed.AsOf - TimeSpan.FromDays(1), plan.Rules[0].Cutoff);
        Assert.Equal((Fixed.AsOf, Fixed.Ninety), (plan.AsOf, plan.Rules[0].Window));
    }

    [Fact]
    public async Task Anchor_NullableAnchor_NullValue_NotSwept()
    {
        using Harness h = Harness.Create(
            b => b.Retain<Ticket>().Anchor(x => x.ClosedAt).For(Fixed.Ninety).ThenDelete(),
            Model,
            db =>
            {
                db.AddRange(new Ticket { Id = 1, ClosedAt = null }, new Ticket { Id = 2, ClosedAt = Old }, new Ticket { Id = 3, ClosedAt = Recent });
                db.SaveChanges();
            });

        RetentionPlan plan = await h.Sweeper.PlanAsync();

        Assert.Equal(1, plan.Rules[0].EstimatedRows);
        Assert.Equal(3, await h.Db.Set<Ticket>().CountAsync());
    }

    [Fact]
    public async Task Plan_Lists_Rules_With_Exact_Estimates()
    {
        using Harness h = Harness.Create(Declare, Model, Standard());

        RetentionPlan plan = await h.Sweeper.PlanAsync();

        Assert.Equal(("1.0", Fixed.AsOf), (plan.SchemaVersion, plan.AsOf));
        Assert.Equal(new[] { "Invoice", "AuditBlob" }, plan.Rules.Select(r => r.EntityName).ToArray());
        Assert.Equal(new[] { 2, 2 }, plan.Rules.Select(r => r.EstimatedRows).ToArray());
        Assert.Equal(new[] { RetentionTerminal.AnonymizeKeepRow, RetentionTerminal.Delete }, plan.Rules.Select(r => r.Terminal).ToArray());
        Assert.Equal("Invoice.IssuedAt", plan.Rules[0].AnchorMember);
        Assert.Equal(new[] { "Invoice.CustomerEmail" }, plan.Rules[0].Scrubs.Select(s => s.MemberName).ToArray());
        Assert.Empty(plan.Rules[1].Scrubs);
        Assert.Empty(plan.OrderingConflicts);
    }

    [Fact]
    public async Task Plan_Orders_Delete_Rules_Children_First()
    {
        using Harness h = Harness.Create(
            b =>
            {
                b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenDelete();
                b.Retain<InvoiceLine>().Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete();
            },
            Model);

        RetentionPlan plan = await h.Sweeper.PlanAsync();

        Assert.Equal(new[] { "InvoiceLine", "Invoice" }, plan.Rules.Select(r => r.EntityName).ToArray());
        Assert.Empty(plan.OrderingConflicts);
    }

    [Fact]
    public async Task Plan_Reports_Pseudonymization_Warning_For_Hash()
    {
        using Harness hashed = Harness.Create(
            b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety)
                .ThenAnonymize(x => x.CustomerEmail, RetentionStrategy.Hash).ThenAnonymize(x => x.CustomerName, RetentionStrategy.AnonymizeNull).KeepRow(),
            Model);
        using Harness plain = Harness.Create(
            b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenAnonymize(x => x.CustomerEmail, RetentionStrategy.AnonymizeNull).KeepRow(),
            Model);

        PlannedRetentionRule hashRule = (await hashed.Sweeper.PlanAsync()).Rules[0];
        PlannedRetentionRule plainRule = (await plain.Sweeper.PlanAsync()).Rules[0];

        Assert.Equal((AnonymizationGuarantee.Pseudonymized, true), (hashRule.Guarantee, hashRule.IsPseudonymizationWarning));
        Assert.Equal(
            new[] { AnonymizationGuarantee.Pseudonymized, AnonymizationGuarantee.Irreversible },
            hashRule.Scrubs.Select(s => s.Guarantee).ToArray());
        Assert.Equal((AnonymizationGuarantee.Irreversible, false), (plainRule.Guarantee, plainRule.IsPseudonymizationWarning));
    }

    private static async Task<string> Snapshot(Harness h) => JsonSerializer.Serialize(new object[]
    {
        await h.Db.Set<Invoice>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
        await h.Db.Set<AuditBlob>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
    });

    [Fact]
    public async Task Plan_Does_Not_Mutate()
    {
        using Harness h = Harness.Create(Declare, Model, Standard());
        var recordingLock = new RecordingSweepLock();
        h.SweepLock = recordingLock;
        string before = await Snapshot(h);
        h.Commands.Commands.Clear();

        RetentionPlan plan = await h.Sweeper.PlanAsync();

        Assert.Equal(before, await Snapshot(h));
        Assert.Equal(new[] { 2, 2 }, plan.Rules.Select(r => r.EstimatedRows).ToArray());
        Assert.Equal(2, h.Commands.Counts.Count());
        Assert.Empty(h.Commands.Mutations);
        Assert.Equal(0, h.Commits.Commits);
        Assert.Null(h.Db.Database.CurrentTransaction);
        Assert.Equal(0, recordingLock.Acquires);
        Assert.Empty(h.Sink.Receipts);
        Assert.False(h.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Plan_Surfaces_NoDistributedLock_Warning()
    {
        using Harness h = Harness.Create(Declare, Model, Standard());

        RetentionPlan plan = await h.Sweeper.PlanAsync();

        Assert.Equal(1, plan.SoundnessWarnings.Count(w => w == RetentionConstants.NoDistributedLockWarning));
        Assert.Empty(h.Warnings);

        h.SweepLock = new RecordingSweepLock();
        Assert.DoesNotContain(RetentionConstants.NoDistributedLockWarning, (await h.Sweeper.PlanAsync()).SoundnessWarnings);
    }
}
