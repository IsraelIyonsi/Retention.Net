namespace Retention.Metadata;

/// <summary>Single-column key CLR types proven to translate the keyset "key greater than cursor" predicate (canary C3).</summary>
internal static class SupportedKeyTypes
{
    public static readonly IReadOnlyList<Type> All = [typeof(int), typeof(long), typeof(string), typeof(Guid)];

    public static bool IsSupported(Type clr) => All.Contains(clr);

    public static string Describe() => string.Join(", ", All.Select(t => t.Name));
}
