using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.LegalHoldTests;

public class LegalHoldTests
{
    private static readonly ExecuteOptions Confirmed = new() { Confirm = true };
    private static readonly DateTimeOffset Old = Fixed.AsOf - TimeSpan.FromDays(120);

    private static void DeclareBlobDelete(RetentionModelBuilder b) =>
        b.Retain<AuditBlob>().Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete();

    private static async Task<int[]> BlobIds(Harness h) => (await h.Db.Set<AuditBlob>().AsNoTracking().Select(x => x.Id).ToListAsync()).Order().ToArray();

    private static async Task<RetentionReceipt> Run(Harness h, ExecuteOptions? options = null) =>
        await h.Sweeper.ExecuteAsync(await h.Sweeper.PlanAsync(), options ?? Confirmed);

    private static async Task<RetentionReceipt> RunAfterPlan(Harness h, StubHold hold, ExecuteOptions? options = null)
    {
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        hold.Calls.Clear();
        h.Commands.Commands.Clear();
        return await h.Sweeper.ExecuteAsync(plan, options ?? Confirmed);
    }

    [Fact]
    public async Task LegalHold_Excludes_Held_Keys_From_Sweep()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        h.Hold = StubHold.Set(1);

        RetentionReceipt receipt = await Run(h);

        Assert.Equal(new[] { 1, 3, 4 }, await BlobIds(h));
        Assert.Equal(1, receipt.Rules[0].RowsAffected);
    }

    [Fact]
    public async Task LegalHold_Checked_Before_Any_Mutation()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.ExpiredBlobs(250));
        var hold = new StubHold(sequencer: h.Sequence);
        h.Hold = hold;

        await RunAfterPlan(h, hold, new ExecuteOptions { Confirm = true, BatchSize = 100 });

        List<CapturedCommand> deletes = h.Commands.Mutations.ToList();
        Assert.Equal(3, hold.Calls.Count);
        Assert.Equal(3, deletes.Count);
        for (int i = 0; i < 3; i++)
        {
            Assert.True(hold.Calls[i].Sequence < deletes[i].Sequence);
            if (i < 2)
            {
                Assert.True(deletes[i].Sequence < hold.Calls[i + 1].Sequence);
            }
        }
    }

    [Fact]
    public async Task Plan_Reports_HeldRows_Count()
    {
        using Harness held = Harness.Create(DeclareBlobDelete, seed: Seed.ExpiredBlobs(600));
        held.Hold = StubHold.Range(1, 500);
        using Harness plain = Harness.Create(DeclareBlobDelete, seed: Seed.ExpiredBlobs(600));
        plain.Commands.Commands.Clear();

        PlannedRetentionRule withHold = (await held.Sweeper.PlanAsync()).Rules[0];
        PlannedRetentionRule withoutHold = (await plain.Sweeper.PlanAsync()).Rules[0];

        Assert.Equal((600, 500), (withHold.EstimatedRows, withHold.HeldRows));
        Assert.Equal((600, 0), (withoutHold.EstimatedRows, withoutHold.HeldRows));
        Assert.Empty(plain.Commands.SelectionPages);
        Assert.Single(plain.Commands.Counts);
        Assert.Empty(held.Commands.Mutations);
    }

    [Fact]
    public async Task LegalHold_Released_Row_Swept_On_Next_Run()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        h.Hold = StubHold.Set(1);
        await Run(h);
        Assert.Equal(new[] { 1, 3, 4 }, await BlobIds(h));

        h.Hold = new StubHold();
        RetentionReceipt second = await Run(h);

        Assert.Equal(new[] { 3, 4 }, await BlobIds(h));
        Assert.Equal(1, second.Rules[0].RowsAffected);
    }

    [Fact]
    public async Task LegalHold_Throws_Fails_Closed_Skips_Page()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.ExpiredBlobs(250));
        var hold = StubHold.ThrowingFirst(1);
        h.Hold = hold;

        RetentionReceipt receipt = await RunAfterPlan(h, hold, new ExecuteOptions { Confirm = true, BatchSize = 100 });

        Assert.Equal(Enumerable.Range(1, 100).ToArray(), await BlobIds(h));
        Assert.Equal(150, receipt.Rules[0].RowsAffected);
        Assert.Equal(new long?[] { null, 100, 200 }, h.Commands.CursorValues().Select(c => c is null ? (long?)null : Convert.ToInt64(c)).ToArray());
    }

    [Fact]
    public async Task LegalHold_FullPage_Hold_Still_Terminates_And_Sweeps_Behind()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.ExpiredBlobs(600));
        h.Hold = StubHold.Range(1, 500);
        RetentionPlan plan = await TimeoutGuard.RunAsync(ct => h.Sweeper.PlanAsync(ct), TimeSpan.FromSeconds(10));
        h.Commands.Commands.Clear();

        RetentionReceipt receipt = await TimeoutGuard.RunAsync(ct => h.Sweeper.ExecuteAsync(plan, Confirmed, ct));

        Assert.Equal(Enumerable.Range(1, 500).ToArray(), await BlobIds(h));
        Assert.Equal(100, receipt.Rules[0].RowsAffected);
        Assert.Equal(2, h.Commands.SelectionPages.Count());
        Assert.Equal(RetentionConstants.DefaultBatchSize, 500);
    }

    [Fact]
    public async Task LegalHold_ThrowingHold_FullPage_Still_Terminates_And_Sweeps_Behind()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.ExpiredBlobs(600));
        var hold = StubHold.ThrowingFirst(1);
        h.Hold = hold;
        RetentionPlan plan = await TimeoutGuard.RunAsync(ct => h.Sweeper.PlanAsync(ct), TimeSpan.FromSeconds(10));
        hold.Calls.Clear();
        h.Commands.Commands.Clear();

        RetentionReceipt receipt = await TimeoutGuard.RunAsync(ct => h.Sweeper.ExecuteAsync(plan, Confirmed, ct));

        Assert.Equal(Enumerable.Range(1, 500).ToArray(), await BlobIds(h));
        Assert.Equal(100, receipt.Rules[0].RowsAffected);
        Assert.Equal(new long?[] { null, 500 }, h.Commands.CursorValues().Select(c => c is null ? (long?)null : Convert.ToInt64(c)).ToArray());
    }

    [Fact]
    public async Task Batch_Pages_Are_Disjoint_And_Complete()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.ExpiredBlobs(250));
        var hold = new StubHold();
        h.Hold = hold;

        await RunAfterPlan(h, hold, new ExecuteOptions { Confirm = true, BatchSize = 100 });

        Assert.Equal(new[] { 100, 100, 50 }, hold.Calls.Select(c => c.KeyCount).ToArray());
        Assert.Equal(new object[] { 1, 101, 201 }, hold.Calls.Select(c => c.First).ToArray());
        Assert.Equal(new object[] { 100, 200, 250 }, hold.Calls.Select(c => c.Last).ToArray());
    }

    [Fact]
    public async Task LegalHold_KeyType_Coerced_Else_FailClosed()
    {
        using Harness coerced = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        coerced.Hold = new StubHold((_, keys) => keys.Where(k => (int)k == 1).Select(k => (object)Convert.ToInt64(k)).ToList());
        using Harness garbage = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        garbage.Hold = new StubHold((_, _) => new object[] { "not-a-number" });
        using Harness nulled = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        nulled.Hold = new StubHold((_, _) => null!);

        await Run(coerced);
        RetentionReceipt garbageReceipt = await Run(garbage);
        RetentionReceipt nullReceipt = await Run(nulled);

        Assert.Equal(new[] { 1, 3, 4 }, await BlobIds(coerced));
        Assert.Equal(new[] { 1, 2, 3, 4 }, await BlobIds(garbage));
        Assert.Equal(new[] { 1, 2, 3, 4 }, await BlobIds(nulled));
        Assert.Equal((0, 0), (garbageReceipt.Rules[0].RowsAffected, nullReceipt.Rules[0].RowsAffected));
    }

    [Fact]
    public async Task LegalHold_Cancellation_Propagates_But_SelfTimeout_FailsClosed()
    {
        using Harness own = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        own.Hold = new StubHold((_, _) => throw new OperationCanceledException("hold timed out on its own token"));
        using Harness caller = Harness.Create(DeclareBlobDelete, seed: Seed.CanaryBlobs());
        using var cts = new CancellationTokenSource();
        bool armed = false;
        caller.Hold = new StubHold((_, _) =>
        {
            if (!armed)
            {
                return [];
            }

            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        RetentionReceipt receipt = await Run(own);
        RetentionPlan plan = await caller.Sweeper.PlanAsync();
        armed = true;

        Assert.Equal(0, receipt.Rules[0].RowsAffected);
        Assert.Equal(new[] { 1, 2, 3, 4 }, await BlobIds(own));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => caller.Sweeper.ExecuteAsync(plan, Confirmed, cts.Token));
        Assert.Equal(new[] { 1, 2, 3, 4 }, await BlobIds(caller));
    }

    [Fact]
    public async Task Delete_HeldChild_Under_ExpiredParent_FkFault_RollsBack_Clean()
    {
        using Harness h = Harness.Create(
            b =>
            {
                b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenDelete();
                b.Retain<InvoiceLine>().Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete();
            },
            seed: Seed.All(Seed.Invoices(Seed.Invoice(1, Old)), db =>
            {
                db.Add(new InvoiceLine { Id = 1, InvoiceId = 1, CreatedAt = Old });
                db.SaveChanges();
            }));
        h.Hold = new StubHold((_, keys) => keys.ToList());
        var hold = (StubHold)h.Hold;
        hold.Behavior = (index, keys) => index == 0 ? keys.ToList() : [];
        var recordingLock = new RecordingSweepLock();
        h.SweepLock = recordingLock;
        RetentionPlan plan = await h.Sweeper.PlanAsync();
        hold.Calls.Clear();

        await Assert.ThrowsAnyAsync<Exception>(() => h.Sweeper.ExecuteAsync(plan, Confirmed));

        Assert.Equal((1, 1), (await h.Db.Set<Invoice>().CountAsync(), await h.Db.Set<InvoiceLine>().CountAsync()));
        Assert.Equal((1, 1), (recordingLock.Acquires, recordingLock.Disposes));
        Assert.Empty(h.Sink.Receipts);
        Assert.Equal(0, h.Commits.Commits);
    }
}
