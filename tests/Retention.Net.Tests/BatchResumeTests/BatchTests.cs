using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.BatchResumeTests;

public class BatchTests
{
    private static readonly DateTimeOffset Old = Fixed.AsOf - TimeSpan.FromDays(120);

    private static void DeclareBlobDelete(RetentionModelBuilder b) =>
        b.Retain<AuditBlob>().Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete();

    private static ExecuteOptions Confirmed(int? batchSize = null, int? maxBatches = null) =>
        new() { Confirm = true, BatchSize = batchSize, MaxBatches = maxBatches };

    private static async Task<RetentionReceipt> Run(Harness h, ExecuteOptions options) =>
        await h.Sweeper.ExecuteAsync(await h.Sweeper.PlanAsync(), options);

    private static Task<int> ExpiredLeft(Harness h) =>
        h.Db.Set<AuditBlob>().CountAsync(b => b.CreatedAt <= Fixed.Cutoff90);

    [Fact]
    public async Task Batch_Sweeps_All_In_Multiple_Commits()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.ExpiredBlobs(250));

        RetentionReceipt receipt = await Run(h, Confirmed(batchSize: 100));

        Assert.Equal(0, await ExpiredLeft(h));
        Assert.Equal(3, h.Commits.Commits);
        Assert.Equal(0, h.Commits.Rollbacks);
        Assert.Equal(250, receipt.Rules[0].RowsAffected);
        Assert.Equal(3, h.Commands.Mutations.Count());
    }

    [Fact]
    public async Task Batch_MaxBatches_Caps_Work()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.ExpiredBlobs(250));

        RetentionReceipt receipt = await Run(h, Confirmed(batchSize: 100, maxBatches: 2));

        Assert.Equal(50, await ExpiredLeft(h));
        Assert.Equal(200, receipt.Rules[0].RowsAffected);
        Assert.Equal(RetentionOutcome.Swept, receipt.Outcome);
        Assert.Equal(2, h.Commits.Commits);
        Assert.Equal(Enumerable.Range(201, 50).ToArray(), (await h.Db.Set<AuditBlob>().Select(b => b.Id).ToListAsync()).Order().ToArray());
    }

    [Theory]
    [InlineData(2, 2, 3)]
    [InlineData(3, 0, 3)]
    [InlineData(100, 0, 0)]
    public async Task Batch_MaxBatches_Is_Global_Across_Rules(int maxBatches, int linesLeft, int invoicesLeft)
    {
        using Harness h = Harness.Create(
            b =>
            {
                b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenDelete();
                b.Retain<InvoiceLine>().Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete();
            },
            seed: Seed.All(
                Seed.Invoices(Seed.Invoice(1, Old), Seed.Invoice(2, Old), Seed.Invoice(3, Old)),
                db =>
                {
                    for (int i = 1; i <= 6; i++)
                    {
                        db.Add(new InvoiceLine { Id = i, InvoiceId = (i + 1) / 2, CreatedAt = Old });
                    }

                    db.SaveChanges();
                }));

        RetentionReceipt receipt = await Run(h, Confirmed(batchSize: 2, maxBatches: maxBatches));

        Assert.Equal(linesLeft, await h.Db.Set<InvoiceLine>().CountAsync());
        Assert.Equal(invoicesLeft, await h.Db.Set<Invoice>().CountAsync());
        Assert.Equal(RetentionOutcome.Swept, receipt.Outcome);
        Assert.Equal(0, h.Commits.Rollbacks);
        if (maxBatches < 100)
        {
            Assert.Equal("InvoiceLine", Assert.Single(receipt.Rules).EntityName);
        }
    }

    [Fact]
    public async Task Batch_KeysetCursor_Visits_Each_Page_Once()
    {
        using Harness h = Harness.Create(DeclareBlobDelete, seed: Seed.ExpiredBlobs(250));
        h.Commands.Commands.Clear();

        await h.Sweeper.ExecuteAsync(await h.Sweeper.PlanAsync(), Confirmed(batchSize: 100));

        List<CapturedCommand> pages = h.Commands.SelectionPages.ToList();
        Assert.Equal(3, pages.Count);
        IReadOnlyList<object?> cursors = h.Commands.CursorValues();
        Assert.Null(cursors[0]);
        Assert.Equal(new long[] { 100, 200 }, cursors.Skip(1).Select(c => Convert.ToInt64(c)).ToArray());
        Assert.DoesNotContain("LastKey", pages[0].Text, StringComparison.Ordinal);
        Assert.Contains("LastKey", pages[1].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("OFFSET", pages[2].Text, StringComparison.OrdinalIgnoreCase);
        Assert.True(cursors.Skip(1).Zip(cursors.Skip(2), (a, b) => Convert.ToInt64(a) < Convert.ToInt64(b)).All(x => x));
        Assert.Equal(0, await h.Db.Set<AuditBlob>().CountAsync());
    }
}
