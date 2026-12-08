using Anonymization;
using Microsoft.EntityFrameworkCore;

namespace Retention.Net.Tests.TestModel;

public class Invoice : IAnonymizable
{
    public int Id { get; set; }

    public decimal Total { get; set; }

    public string? CustomerEmail { get; set; }

    public string? CustomerPhone { get; set; }

    public string? CustomerName { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset IssuedAt { get; set; }

    public DateTimeOffset? AnonymizedAt { get; set; }
}

public class InvoiceLine
{
    public int Id { get; set; }

    public int InvoiceId { get; set; }

    public string? Sku { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public class AuditBlob
{
    public int Id { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string? Payload { get; set; }
}

internal static class StandardModel
{
    public static void Configure(ModelBuilder mb) => Configure(mb, DeleteBehavior.Restrict);

    public static Action<ModelBuilder> With(DeleteBehavior behavior) => mb => Configure(mb, behavior);

    public static void Configure(ModelBuilder mb, DeleteBehavior behavior)
    {
        mb.Entity<Invoice>();
        mb.Entity<AuditBlob>();
        mb.Entity<InvoiceLine>().HasOne<Invoice>().WithMany().HasForeignKey(l => l.InvoiceId).OnDelete(behavior);
    }
}
