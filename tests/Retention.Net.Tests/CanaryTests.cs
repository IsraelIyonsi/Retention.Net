using Microsoft.EntityFrameworkCore;
using Retention.Engine;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests;

public class CanaryTests
{
    private static void NoRules(RetentionModelBuilder b)
    {
    }

    [Fact]
    public async Task C0_Sqlite_ForeignKeys_Are_Enforced()
    {
        using Harness h = Harness.Create(NoRules, seed: db =>
        {
            db.Add(new Invoice { Id = 1, IssuedAt = Fixed.AsOf });
            db.Add(new InvoiceLine { Id = 1, InvoiceId = 1, CreatedAt = Fixed.AsOf });
            db.SaveChanges();
        });

        await Assert.ThrowsAnyAsync<Exception>(() => h.Db.Set<Invoice>().ExecuteDeleteAsync());

        Assert.Equal(1, await h.Db.Set<Invoice>().CountAsync());
    }

    [Fact]
    public async Task C1_Sqlite_DateTimeOffset_Comparison_Is_Tick_Exact()
    {
        using Harness h = Harness.Create(NoRules, seed: Seed.CanaryBlobs());
        DateTimeOffset cutoff = new(2026, 3, 3, 0, 0, 0, TimeSpan.Zero);

        List<int> ids = await h.Db.Set<AuditBlob>().Where(b => b.CreatedAt <= cutoff).OrderBy(b => b.Id).Select(b => b.Id).ToListAsync();

        Assert.Equal(new[] { 1, 2 }, ids.ToArray());
    }

    [Fact]
    public async Task C2_Cursor_Value_Is_A_DbParameter_Not_A_Literal()
    {
        using Harness h = Harness.Create(NoRules, seed: Seed.ExpiredBlobs(5));

        List<object> keys = await h.Db.Set<AuditBlob>()
            .Where(Predicates.KeyGreaterThan<AuditBlob>("Id", typeof(int), 3))
            .Select(Predicates.Boxed<AuditBlob>("Id", typeof(int)))
            .ToListAsync();

        Assert.Equal(new object[] { 4, 5 }, keys.OrderBy(k => (int)k).ToArray());
        CapturedCommand command = Assert.Single(h.Commands.Commands.Where(c => c.Text.Contains("SELECT", StringComparison.Ordinal)));
        Assert.Contains(command.Parameters, p => p.Name.Contains("LastKey", StringComparison.Ordinal) && Convert.ToInt32(p.Value) == 3);
        Assert.DoesNotContain("> 3", command.Text, StringComparison.Ordinal);
    }

    private static readonly Guid G1 = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid G2 = new("00000000-0000-0000-0000-000000000002");
    private static readonly Guid G3 = new("00000000-0000-0000-0000-000000000003");

    [Fact]
    public Task C3_Key_Greater_Than_Int() => KeysAfter(new IntKeyed { Id = 1 }, new IntKeyed { Id = 2 }, new IntKeyed { Id = 3 }, 1, new object[] { 2, 3 });

    [Fact]
    public Task C3_Key_Greater_Than_Long() => KeysAfter(new LongKeyed { Id = 1 }, new LongKeyed { Id = 2 }, new LongKeyed { Id = 3 }, 1L, new object[] { 2L, 3L });

    [Fact]
    public Task C3_Key_Greater_Than_String() => KeysAfter(new StringKeyed { Id = "a" }, new StringKeyed { Id = "b" }, new StringKeyed { Id = "c" }, "a", new object[] { "b", "c" });

    [Fact]
    public Task C3_Key_Greater_Than_Guid() => KeysAfter(new GuidKeyed { Id = G1 }, new GuidKeyed { Id = G2 }, new GuidKeyed { Id = G3 }, G1, new object[] { G2, G3 });

    private static async Task KeysAfter<TEntity>(TEntity one, TEntity two, TEntity three, object after, object[] expected)
        where TEntity : class
    {
        using ScenarioContext db = ScenarioContext.Create(mb =>
        {
            mb.Entity<IntKeyed>();
            mb.Entity<LongKeyed>();
            mb.Entity<StringKeyed>();
            mb.Entity<GuidKeyed>();
        });
        db.AddRange(one, two, three);
        await db.SaveChangesAsync();

        List<object> keys = await db.Set<TEntity>()
            .Where(Predicates.KeyGreaterThan<TEntity>("Id", after.GetType(), after))
            .Select(Predicates.Boxed<TEntity>("Id", after.GetType()))
            .ToListAsync();

        Assert.Equal(expected, keys.OrderBy(k => k.ToString(), StringComparer.Ordinal).ToArray());
    }
}

public class IntKeyed
{
    public int Id { get; set; }
}

public class LongKeyed
{
    public long Id { get; set; }
}

public class StringKeyed
{
    public string Id { get; set; } = string.Empty;
}

public class GuidKeyed
{
    public Guid Id { get; set; }
}
