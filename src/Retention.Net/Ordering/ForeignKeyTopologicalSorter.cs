using Microsoft.EntityFrameworkCore.Metadata;

namespace Retention;

public sealed record OrderingResult(
    IReadOnlyList<IEntityType> Order,
    IReadOnlyList<IForeignKey> NullifiedForeignKeys,
    IReadOnlyList<string> Conflicts);

/// <summary>
/// Stable topological order over the foreign-key graph of the given entity types (ties broken by ordinal entity name).
/// Cycles whose foreign keys are all optional are reported as foreign keys to nullify first; a cycle containing a required
/// foreign key is reported as a conflict and is never silently ordered.
/// </summary>
public static class ForeignKeyTopologicalSorter
{
    public static OrderingResult Order(IReadOnlyCollection<IEntityType> types, OrderDirection direction)
    {
        ArgumentNullException.ThrowIfNull(types);

        List<IEntityType> nodes = types.Distinct().OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        var inScope = nodes.ToHashSet();
        List<IForeignKey> foreignKeys = nodes
            .SelectMany(t => t.GetForeignKeys())
            .Where(fk => inScope.Contains(fk.PrincipalEntityType))
            .Distinct()
            .ToList();

        var nullified = new List<IForeignKey>();
        var conflicts = new List<string>();

        List<IForeignKey> edges = ResolveSelfReferences(foreignKeys, nullified, conflicts);
        edges = ResolveCycles(nodes, edges, nullified, conflicts);

        return new OrderingResult(
            Kahn(nodes, edges, direction),
            nullified.OrderBy(Describe, StringComparer.Ordinal).ToList(),
            conflicts);
    }

    private static List<IForeignKey> ResolveSelfReferences(List<IForeignKey> foreignKeys, List<IForeignKey> nullified, List<string> conflicts)
    {
        var edges = new List<IForeignKey>();
        foreach (IForeignKey fk in foreignKeys)
        {
            if (fk.DeclaringEntityType != fk.PrincipalEntityType)
            {
                edges.Add(fk);
            }
            else if (fk.IsRequired)
            {
                conflicts.Add($"Self-reference {Describe(fk)} is a required foreign key and cannot be ordered or nullified.");
            }
            else
            {
                nullified.Add(fk);
            }
        }

        return edges;
    }

    private static List<IForeignKey> ResolveCycles(
        List<IEntityType> nodes,
        List<IForeignKey> edges,
        List<IForeignKey> nullified,
        List<string> conflicts)
    {
        var broken = new HashSet<IForeignKey>();
        foreach (List<IEntityType> component in StronglyConnected(nodes, edges).Where(c => c.Count > 1))
        {
            var members = component.ToHashSet();
            List<IForeignKey> cycleEdges = edges
                .Where(fk => members.Contains(fk.DeclaringEntityType) && members.Contains(fk.PrincipalEntityType))
                .ToList();
            List<IForeignKey> required = cycleEdges.Where(fk => fk.IsRequired).ToList();
            if (required.Count > 0)
            {
                string names = string.Join(", ", component.Select(t => t.ClrType.Name).OrderBy(n => n, StringComparer.Ordinal));
                string keys = string.Join(", ", required.Select(Describe).OrderBy(n => n, StringComparer.Ordinal));
                conflicts.Add($"Cycle among {names} contains required foreign key(s) {keys}; it cannot be auto-ordered.");
            }
            else
            {
                nullified.AddRange(cycleEdges);
            }

            broken.UnionWith(cycleEdges);
        }

        return edges.Where(fk => !broken.Contains(fk)).ToList();
    }

    private static List<IEntityType> Kahn(List<IEntityType> nodes, List<IForeignKey> edges, OrderDirection direction)
    {
        var successors = nodes.ToDictionary(n => n, _ => new List<IEntityType>());
        var prerequisites = nodes.ToDictionary(n => n, _ => 0);
        foreach ((IEntityType child, IEntityType parent) in edges.Select(fk => (fk.DeclaringEntityType, fk.PrincipalEntityType)).Distinct())
        {
            (IEntityType first, IEntityType second) = direction == OrderDirection.EraseChildrenFirst ? (child, parent) : (parent, child);
            successors[first].Add(second);
            prerequisites[second]++;
        }

        var ready = new SortedSet<IEntityType>(nodes.Where(n => prerequisites[n] == 0), Comparer<IEntityType>.Create((a, b) =>
            string.CompareOrdinal(a.Name, b.Name)));
        var ordered = new List<IEntityType>(nodes.Count);
        while (ready.Count > 0)
        {
            IEntityType next = ready.Min!;
            ready.Remove(next);
            ordered.Add(next);
            foreach (IEntityType successor in successors[next])
            {
                if (--prerequisites[successor] == 0)
                {
                    ready.Add(successor);
                }
            }
        }

        return ordered;
    }

    private static List<List<IEntityType>> StronglyConnected(List<IEntityType> nodes, List<IForeignKey> edges)
    {
        Dictionary<IEntityType, List<IEntityType>> adjacency = nodes.ToDictionary(n => n, _ => new List<IEntityType>());
        foreach (IForeignKey fk in edges)
        {
            adjacency[fk.DeclaringEntityType].Add(fk.PrincipalEntityType);
        }

        var index = new Dictionary<IEntityType, int>();
        var lowLink = new Dictionary<IEntityType, int>();
        var onStack = new HashSet<IEntityType>();
        var stack = new Stack<IEntityType>();
        var components = new List<List<IEntityType>>();
        int counter = 0;

        void Visit(IEntityType node)
        {
            index[node] = lowLink[node] = counter++;
            stack.Push(node);
            onStack.Add(node);
            foreach (IEntityType next in adjacency[node])
            {
                if (!index.ContainsKey(next))
                {
                    Visit(next);
                    lowLink[node] = Math.Min(lowLink[node], lowLink[next]);
                }
                else if (onStack.Contains(next))
                {
                    lowLink[node] = Math.Min(lowLink[node], index[next]);
                }
            }

            if (lowLink[node] == index[node])
            {
                var component = new List<IEntityType>();
                IEntityType member;
                do
                {
                    member = stack.Pop();
                    onStack.Remove(member);
                    component.Add(member);
                }
                while (member != node);

                components.Add(component);
            }
        }

        foreach (IEntityType node in nodes.Where(n => !index.ContainsKey(n)))
        {
            Visit(node);
        }

        return components;
    }

    private static string Describe(IForeignKey fk) =>
        fk.DeclaringEntityType.ClrType.Name + "." + string.Join("+", fk.Properties.Select(p => p.Name));
}
