using System.Text.Json;
using Anonymization;
using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.ReceiptTests;

public class ReceiptTests
{
    private static readonly ExecuteOptions Confirmed = new() { Confirm = true };
    private static readonly DateTimeOffset Old = Fixed.AsOf - TimeSpan.FromDays(120);

    private static void DeclareMixed(RetentionModelBuilder b)
    {
        b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(Fixed.Ninety)
            .ThenAnonymize(x => x.CustomerEmail, RetentionStrategy.Hash)
            .ThenAnonymize(x => x.CustomerPhone, RetentionStrategy.Mask(2, 2))
            .KeepRow();
        b.Retain<AuditBlob>().Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete();
    }

    private static Action<DbContext> Data() => Seed.All(Seed.Invoices(Seed.Invoice(1, Old, name: "Ada Obi")), Seed.CanaryBlobs());

    private static async Task<RetentionReceipt> Run(Harness h) => await h.Sweeper.ExecuteAsync(await h.Sweeper.PlanAsync(), Confirmed);

    [Fact]
    public async Task Receipt_Contains_No_Member_Values()
    {
        using Harness h = Harness.Create(DeclareMixed, seed: Data());

        RetentionReceipt receipt = await Run(h);

        string json = RetentionJson.Serialize(receipt);
        string[] secrets = ["ada@x.io", "08031234567", "Ada Obi", "08*******67", (string)h.Hash.Apply("ada@x.io", default)!, "note"];
        foreach (string secret in secrets)
        {
            Assert.DoesNotContain(secret, json, StringComparison.Ordinal);
        }

        Assert.Contains("\"Invoice\"", json, StringComparison.Ordinal);
        Assert.Contains("\"AnonymizeKeepRow\"", json, StringComparison.Ordinal);
        Assert.Contains("\"RowsAffected\":1", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Receipt_Records_Pseudonymization_Warning()
    {
        using Harness h = Harness.Create(DeclareMixed, seed: Data());

        RetentionReceipt receipt = await Run(h);

        RuleSweepSummary invoice = receipt.Rules.Single(r => r.EntityName == "Invoice");
        RuleSweepSummary blob = receipt.Rules.Single(r => r.EntityName == "AuditBlob");
        Assert.Equal((AnonymizationGuarantee.Pseudonymized, true), (invoice.Guarantee, invoice.IsPseudonymizationWarning));
        Assert.Equal((AnonymizationGuarantee.Irreversible, false), (blob.Guarantee, blob.IsPseudonymizationWarning));
    }

    [Fact]
    public async Task Receipt_RoundTrips()
    {
        using Harness h = Harness.Create(DeclareMixed, seed: Data());
        RetentionReceipt receipt = await Run(h);

        string json = RetentionJson.Serialize(receipt);
        RetentionReceipt? roundTrip = JsonSerializer.Deserialize<RetentionReceipt>(json, RetentionJson.Options);

        ReceiptAssert.StructurallyEqual(receipt, roundTrip);
        Assert.Contains("\"Delete\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Terminal\":0", json, StringComparison.Ordinal);
        Assert.Equal(2, roundTrip!.Rules.Count);
        Assert.Equal(RetentionTerminal.Delete, roundTrip.Rules.Single(r => r.EntityName == "AuditBlob").Terminal);
    }

    [Fact]
    public async Task Statutes_Aggregated_And_Deduplicated_On_Plan_And_Receipt()
    {
        using Harness h = Harness.Create(
            b =>
            {
                b.Retain<Invoice>().Citing(StatuteCatalog.NdpaStorageLimitation).Citing(StatuteCatalog.GdprStorageLimitation)
                    .Anchor(x => x.IssuedAt).For(Fixed.Ninety).ThenAnonymize(x => x.Note, RetentionStrategy.Redact).KeepRow();
                b.Retain<AuditBlob>().Citing(StatuteCatalog.NdpaStorageLimitation).Anchor(x => x.CreatedAt).For(Fixed.Ninety).ThenDelete();
            },
            seed: Data());
        StatuteCitation[] expected = [StatuteCatalog.GdprStorageLimitation, StatuteCatalog.NdpaStorageLimitation];

        RetentionPlan plan = await h.Sweeper.PlanAsync();
        RetentionReceipt receipt = await h.Sweeper.ExecuteAsync(plan, Confirmed);

        Assert.Equal(expected, plan.Citations.ToArray());
        Assert.Equal(expected, receipt.Citations.ToArray());
        Assert.DoesNotContain(StatuteCatalog.GaidRetention, plan.Citations);
    }
}
