using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.ExecuteTests;

public class ExecuteTests
{
    private static readonly ExecuteOptions Confirmed = new() { Confirm = true };
    private static readonly DateTimeOffset Old = Fixed.AsOf - TimeSpan.FromDays(120);
    private static readonly DateTimeOffset Recent = Fixed.AsOf - TimeSpan.FromDays(10);

    private static void DeclareBlobDelete(RetentionModelBuilder b) =>
        b.Retain<AuditBlob>().Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete();

    private static async Task<string> Snapshot(Harness h) => JsonSerializer.Serialize(new object[]
    {
        await h.Db.Set<Invoice>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
        await h.Db.Set<InvoiceLine>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
        await h.Db.Set<AuditBlob>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
    });

    [Fact]
    public async Task Execute_Without_Confirm_Throws_And_Mutates_Nothing()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        string before = await Snapshot(h);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => h.Sweeper.ExecuteAsync(plan, new ExecuteOptions()));

        Assert.Contains("Confirm", ex.Message, StringComparison.Ordinal);
        Assert.Equal(before, await Snapshot(h));
        Assert.Empty(h.Sink.Receipts);
        Assert.Empty(h.Commands.Mutations);
    }

    public static IEnumerable<object[]> PreflightOrders() =>
    [
        [false, true, false, false, typeof(InvalidOperationException), "Confirm"],
        [true, true, false, false, typeof(OrderingConflictException), "injected"],
        [true, true, true, true, typeof(OrderingConflictException), "injected"],
        [true, false, true, true, typeof(InvalidOperationException), "schema version"],
        [true, false, false, true, typeof(InvalidOperationException), "ambient"],
    ];

    [Theory]
    [MemberData(nameof(PreflightOrders))]
    public async Task Execute_Preflight_Checks_Run_In_The_Specified_Order(bool confirm, bool injectConflict, bool forgeSchema, bool ambient, Type expected, string fragment)
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        var recordingLock = new RecordingSweepLock();
        h.SweepLock = recordingLock;
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        if (injectConflict)
        {
            plan = plan with { OrderingConflicts = ["injected"] };
        }

        if (forgeSchema)
        {
            plan = plan with { SchemaVersion = "9.9" };
        }

        await using var transaction = ambient ? await h.Db.Database.BeginTransactionAsync() : null;
        string before = await Snapshot(h);

        Exception ex = await Assert.ThrowsAsync(expected, () => h.Sweeper.ExecuteAsync(plan, new ExecuteOptions { Confirm = confirm }));

        Assert.Contains(fragment, ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, recordingLock.Acquires);
        Assert.Equal(before, await Snapshot(h));
    }

    [Fact]
    public async Task Execute_Refuses_Ambient_Transaction()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        string before = await Snapshot(h);
        await using var transaction = await h.Db.Database.BeginTransactionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Sweeper.ExecuteAsync(plan, Confirmed));

        Assert.Equal(before, await Snapshot(h));
        Assert.Empty(h.Commands.Mutations);
        Assert.Empty(h.Sink.Receipts);
    }

    [Fact]
    public async Task Execute_Refuses_Pending_Changes()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        string before = await Snapshot(h);
        h.Db.Add(new AuditBlob { Id = 99, CreatedAt = Old });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => h.Sweeper.ExecuteAsync(plan, Confirmed));

        Assert.Contains("pending", ex.Message, StringComparison.OrdinalIgnoreCase);
        h.Db.ChangeTracker.Clear();
        Assert.Equal(before, await Snapshot(h));
        Assert.Empty(h.Commands.Mutations);
    }

    [Fact]
    public async Task Execute_Refuses_Forged_Plan_AsOf_Or_SchemaVersion()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.Blobs((1, Recent)));
        var recordingLock = new RecordingSweepLock();
        h.SweepLock = recordingLock;
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        string before = await Snapshot(h);

        var future = await Assert.ThrowsAsync<InvalidOperationException>(() => h.Sweeper.ExecuteAsync(plan with { AsOf = Fixed.AsOf.AddDays(30) }, Confirmed));
        var schema = await Assert.ThrowsAsync<InvalidOperationException>(() => h.Sweeper.ExecuteAsync(plan with { SchemaVersion = "0.9" }, Confirmed));

        Assert.Contains("AsOf", future.Message, StringComparison.Ordinal);
        Assert.Contains("schema version", schema.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((0, before), (recordingLock.Acquires, await Snapshot(h)));
        RetentionReceipt past = await h.Sweeper.ExecuteAsync(plan with { AsOf = Fixed.AsOf.AddDays(-30) }, Confirmed);
        Assert.Equal(Fixed.AsOf.AddDays(-30), past.AsOf);
    }

    public static IEnumerable<object[]> NonCascading() =>
    [
        [DeleteBehavior.Restrict, true],
        [DeleteBehavior.NoAction, true],
        [DeleteBehavior.ClientNoAction, true],
        [DeleteBehavior.ClientCascade, true],
        [DeleteBehavior.Cascade, false],
    ];

    [Theory]
    [MemberData(nameof(NonCascading))]
    public async Task Soundness_DeleteOrdering_RequiredInboundFk_FromUncovered_Is_Conflict(DeleteBehavior behavior, bool conflicts)
    {
        using Harness h = Harness.Create(
            b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenDelete(),
            StandardModel.With(behavior),
            Seed.All(Seed.Invoices(Seed.Invoice(1, Old)), db =>
            {
                db.Add(new InvoiceLine { Id = 1, InvoiceId = 1, CreatedAt = Old });
                db.SaveChanges();
            }));
        string before = await Snapshot(h);

        RetentionPlan plan = await h.Sweeper.PlanAsync();

        Assert.Equal(conflicts, plan.OrderingConflicts.Count > 0);
        if (conflicts)
        {
            string conflict = Assert.Single(plan.OrderingConflicts);
            Assert.Contains("InvoiceLine.InvoiceId", conflict, StringComparison.Ordinal);
            Assert.Contains(behavior.ToString(), conflict, StringComparison.Ordinal);
            var ex = await Assert.ThrowsAsync<OrderingConflictException>(() => h.Sweeper.ExecuteAsync(plan, Confirmed));
            Assert.Equal(plan.OrderingConflicts, ex.Conflicts);
            Assert.Equal(before, await Snapshot(h));
            Assert.Empty(h.Commands.Mutations);
        }
    }

    [Fact]
    public async Task Delete_NonExpired_Child_Of_Expired_Parent_Blocks()
    {
        using Harness h = Harness.Create(
            b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenDelete(),
            seed: Seed.All(Seed.Invoices(Seed.Invoice(1, Old)), db =>
            {
                db.Add(new InvoiceLine { Id = 1, InvoiceId = 1, CreatedAt = Recent });
                db.SaveChanges();
            }));
        RetentionPlan plan = await h.Sweeper.PlanAsync();

        Assert.NotEmpty(plan.OrderingConflicts);
        await Assert.ThrowsAsync<OrderingConflictException>(() => h.Sweeper.ExecuteAsync(plan, Confirmed));

        Assert.Equal(1, await h.Db.Set<Invoice>().CountAsync());
        Assert.Equal(1, await h.Db.Set<InvoiceLine>().CountAsync());
    }

    [Fact]
    public async Task CustomLock_NotAcquired_Skips_Sweep()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        h.SweepLock = new RecordingSweepLock { ReturnNull = true };
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        string before = await Snapshot(h);

        RetentionReceipt receipt = await h.Sweeper.ExecuteAsync(plan, Confirmed);

        Assert.Equal(RetentionOutcome.SkippedByLock, receipt.Outcome);
        Assert.Empty(receipt.Rules);
        Assert.Equal(before, await Snapshot(h));
        Assert.Empty(h.Commands.Mutations);
        Assert.Same(receipt, Assert.Single(h.Sink.Receipts));
        Assert.Equal(RetentionOutcome.SkippedByLock, h.Sink.Receipts[0].Outcome);
    }

    [Fact]
    public async Task Lock_Handle_Disposed_After_Sweep()
    {
        using Harness normal = Harness.Create(DeclareBlobDelete);
        var normalLock = new RecordingSweepLock();
        normal.SweepLock = normalLock;
        await normal.Sweeper.ExecuteAsync(await normal.Sweeper.PlanAsync(), Confirmed);

        using Harness failing = Harness.Create(DeclareBlobDelete);
        var failingLock = new RecordingSweepLock();
        failing.SweepLock = failingLock;
        failing.Sink.ThrowOnRecord = true;
        RetentionPlan plan = await failing.Sweeper.PlanAsync();
        await Assert.ThrowsAsync<IOException>(() => failing.Sweeper.ExecuteAsync(plan, Confirmed));

        Assert.Equal((1, 1), (normalLock.Acquires, normalLock.Disposes));
        Assert.Equal((1, 1), (failingLock.Acquires, failingLock.Disposes));
    }

    [Fact]
    public async Task NullSweepLock_Warns_Once_Per_Instance()
    {
        using Harness h = Harness.Create(DeclareBlobDelete);
        RetentionPlan plan = await h.Sweeper.PlanAsync();

        await h.Sweeper.ExecuteAsync(plan, Confirmed);
        await h.Sweeper.ExecuteAsync(plan, Confirmed);

        Assert.Equal(new[] { RetentionConstants.NoDistributedLockWarning }, h.Warnings.ToArray());
    }

    [Fact]
    public async Task Receipt_Schema_Version_Pinned()
    {
        using Harness h = Harness.Create(DeclareBlobDelete);
        h.Clock.Now = Fixed.AsOf.AddHours(1);
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        h.Clock.Now = Fixed.AsOf.AddHours(2);

        RetentionReceipt receipt = await h.Sweeper.ExecuteAsync(plan, Confirmed);

        Assert.Equal(("1.0", Fixed.AsOf.AddHours(1), Fixed.AsOf.AddHours(2)), (receipt.SchemaVersion, receipt.AsOf, receipt.At));
        Assert.NotEqual(receipt.At, receipt.AsOf);
        Assert.Same(receipt, Assert.Single(h.Sink.Receipts));
    }

    [Fact]
    public async Task Receipt_Outcome_NothingToSweep_When_No_Expired()
    {
        using Harness h = Harness.Create(
            b =>
            {
                b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenAnonymize(x => x.Note, RetentionStrategy.Redact).KeepRow();
                DeclareBlobDelete(b);
            },
            seed: Seed.All(Seed.Invoices(Seed.Invoice(1, Recent)), Seed.Blobs((1, Recent))));

        RetentionReceipt receipt = await h.Sweeper.ExecuteAsync(await h.Sweeper.PlanAsync(), Confirmed);

        Assert.Equal(RetentionOutcome.NothingToSweep, receipt.Outcome);
        Assert.Equal(new[] { "Invoice", "AuditBlob" }, receipt.Rules.Select(r => r.EntityName).ToArray());
        Assert.Equal(new[] { 0, 0 }, receipt.Rules.Select(r => r.RowsAffected).ToArray());
        Assert.Empty(h.Commands.Mutations);
    }
}
