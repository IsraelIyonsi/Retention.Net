using Anonymization;

namespace Retention;

/// <summary>
/// Named statute citations. NOT LEGAL ADVICE. The GDPR entry is the published article number; the NDPA 2023 and GAID 2025
/// section numbers are DRAFT metadata that MUST be verified by a qualified Nigerian data-protection practitioner before
/// any public compliance claim. All values live in this single file for the reviewer.
/// </summary>
public static class StatuteCatalog
{
    public const string GdprRegime = "GDPR";
    public const string NdpaRegime = "NDPA";
    public const string GaidRegime = "GAID";

    public static StatuteCitation GdprStorageLimitation { get; } = new(GdprRegime, "Art.5(1)(e)", "Storage limitation principle");

    public static StatuteCitation NdpaStorageLimitation { get; } = new(NdpaRegime, "s.24", "DRAFT: retention / storage limitation; verify section number with qualified counsel");

    public static StatuteCitation GaidRetention { get; } = new(GaidRegime, "Art.26", "DRAFT: retention schedule implementation; verify clause with qualified counsel");
}
