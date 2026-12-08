using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Retention.Ordering;

internal sealed record OrderedRules(IReadOnlyList<RetentionRule> Rules, IReadOnlyList<string> Conflicts, IReadOnlyList<string> Warnings);

/// <summary>
/// Anonymize rules first (ordinal by entity name; they keep their rows and impose no FK order), then delete rules children
/// first. Ordering problems are conflicts the plan returns and Execute refuses; they are never thrown soundness gaps.
/// </summary>
internal static class RuleOrdering
{
    private static readonly IReadOnlySet<DeleteBehavior> NonCascading = new HashSet<DeleteBehavior>
    {
        DeleteBehavior.Restrict,
        DeleteBehavior.NoAction,
        DeleteBehavior.ClientNoAction,
        DeleteBehavior.ClientCascade,
    };

    public static OrderedRules Resolve(IModel model, RetentionModel retention)
    {
        List<RetentionRule> anonymize = retention.Rules
            .Where(r => r.Terminal == RetentionTerminal.AnonymizeKeepRow)
            .OrderBy(r => r.EntityName, StringComparer.Ordinal)
            .ToList();
        List<RetentionRule> deletes = retention.Rules.Where(r => r.Terminal == RetentionTerminal.Delete).ToList();
        List<IEntityType> deleteTypes = deletes.Select(r => model.FindEntityType(r.EntityType)!).ToList();

        OrderingResult order = ForeignKeyTopologicalSorter.Order(deleteTypes, OrderDirection.EraseChildrenFirst);
        var conflicts = new List<string>(order.Conflicts);
        conflicts.AddRange(order.NullifiedForeignKeys.Select(fk =>
            $"Optional foreign key {Describe(fk)} sits in a cycle that is only orderable by nullifying it; retention never nullifies, so this blocks execution."));
        var warnings = new List<string>();
        AddInboundFindings(deleteTypes, conflicts, warnings);

        List<RetentionRule> orderedDeletes = order.Order.Select(t => deletes.Single(r => r.EntityType == t.ClrType)).ToList();
        return new OrderedRules(
            [.. anonymize, .. orderedDeletes],
            conflicts.Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList(),
            warnings.Distinct().OrderBy(w => w, StringComparer.Ordinal).ToList());
    }

    private static void AddInboundFindings(List<IEntityType> deleteTypes, List<string> conflicts, List<string> warnings)
    {
        var covered = deleteTypes.ToHashSet();
        foreach (IEntityType principal in deleteTypes)
        {
            foreach (IForeignKey fk in principal.GetReferencingForeignKeys())
            {
                if (covered.Contains(fk.DeclaringEntityType) || !NonCascading.Contains(fk.DeleteBehavior))
                {
                    continue;
                }

                string kind = fk.IsRequired ? "required" : "optional";
                string finding = $"Delete rule on {principal.ClrType.Name}: {kind} foreign key {Describe(fk)} ({fk.DeleteBehavior}) "
                    + $"references it from {fk.DeclaringEntityType.ClrType.Name}, which has no Delete rule.";
                (fk.IsRequired ? conflicts : warnings).Add(finding);
            }
        }
    }

    private static string Describe(IForeignKey fk) =>
        fk.DeclaringEntityType.ClrType.Name + "." + string.Join("+", fk.Properties.Select(p => p.Name));
}
