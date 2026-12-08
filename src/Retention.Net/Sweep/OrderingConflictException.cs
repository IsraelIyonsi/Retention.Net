namespace Retention;

public sealed class OrderingConflictException : Exception
{
    public OrderingConflictException(IReadOnlyList<string> conflicts)
        : base("Retention delete ordering conflicts block execution:\n" + string.Join("\n", conflicts))
    {
        Conflicts = conflicts;
    }

    public IReadOnlyList<string> Conflicts { get; }
}
