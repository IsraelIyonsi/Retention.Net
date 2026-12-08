using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.TestModel;

namespace Retention.Net.Tests.TestSupport;

internal static class Seed
{
    public static readonly DateTimeOffset Long = Fixed.AsOf - TimeSpan.FromDays(200);

    public static Action<DbContext> Blobs(params (int Id, DateTimeOffset At)[] rows) => db =>
    {
        db.AddRange(rows.Select(r => new AuditBlob { Id = r.Id, CreatedAt = r.At, Payload = "p" + r.Id }));
        db.SaveChanges();
    };

    public static Action<DbContext> CanaryBlobs() => Blobs(
        (1, new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)),
        (2, new DateTimeOffset(2026, 3, 3, 0, 0, 0, TimeSpan.Zero)),
        (3, new DateTimeOffset(2026, 3, 3, 0, 0, 0, TimeSpan.Zero).AddTicks(1)),
        (4, new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero)));

    public static Action<DbContext> ExpiredBlobs(int count) =>
        Blobs(Enumerable.Range(1, count).Select(i => (i, Long)).ToArray());

    public static Action<DbContext> Invoices(params Invoice[] rows) => db =>
    {
        db.AddRange(rows);
        db.SaveChanges();
    };

    public static Invoice Invoice(int id, DateTimeOffset issuedAt, string? email = "ada@x.io", string? phone = "08031234567", string? name = "Ada Obi", string? note = "note", DateTimeOffset? anonymizedAt = null) =>
        new()
        {
            Id = id,
            Total = 100m + id,
            CustomerEmail = email,
            CustomerPhone = phone,
            CustomerName = name,
            Note = note,
            IssuedAt = issuedAt,
            AnonymizedAt = anonymizedAt,
        };

    public static Action<DbContext> All(params Action<DbContext>[] seeders) => db =>
    {
        foreach (Action<DbContext> seeder in seeders)
        {
            seeder(db);
        }
    };
}
