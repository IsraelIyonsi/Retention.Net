using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace Retention.Engine;

internal interface IEntityWorker
{
    Task<int> CountExpiredAsync(RetentionRule rule, DateTimeOffset cutoff, CancellationToken ct);

    Task<List<object>> CandidateKeysPageAsync(RetentionRule rule, DateTimeOffset cutoff, KeysetCursor cursor, int batchSize, CancellationToken ct);

    Task<int> DeleteAsync(RetentionRule rule, IReadOnlyCollection<object> keys, CancellationToken ct);

    Task<int> SetValueByKeysAsync(RetentionRule rule, IReadOnlyCollection<object> keys, string property, Type propertyClr, object? value, CancellationToken ct);

    Task<int> SetMarkerAsync(RetentionRule rule, IReadOnlyCollection<object> keys, DateTimeOffset when, CancellationToken ct);

    Task<List<object>> LoadTrackedAsync(RetentionRule rule, IReadOnlyCollection<object> keys, CancellationToken ct);
}

/// <summary>The single seam to the database. Every query ignores global filters so soft-deleted rows still expire.</summary>
internal sealed class EntityWorker<TEntity> : IEntityWorker
    where TEntity : class
{
    private readonly DbContext _context;

    public EntityWorker(DbContext context) => _context = context;

    private static readonly MethodInfo SetValueMethod = typeof(EntityWorker<TEntity>)
        .GetMethod(nameof(SetValueAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo PageMethod = typeof(EntityWorker<TEntity>)
        .GetMethod(nameof(PageAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private IQueryable<TEntity> Query => _context.Set<TEntity>().IgnoreQueryFilters();

    public Task<int> CountExpiredAsync(RetentionRule rule, DateTimeOffset cutoff, CancellationToken ct) =>
        Expired(Query.AsNoTracking().TagWith(RetentionConstants.CountQueryTag), rule, cutoff).CountAsync(ct);

    public Task<List<object>> CandidateKeysPageAsync(RetentionRule rule, DateTimeOffset cutoff, KeysetCursor cursor, int batchSize, CancellationToken ct) =>
        (Task<List<object>>)PageMethod.MakeGenericMethod(rule.KeyClrType!).Invoke(this, [rule, cutoff, cursor, batchSize, ct])!;

    private async Task<List<object>> PageAsync<TKey>(RetentionRule rule, DateTimeOffset cutoff, KeysetCursor cursor, int batchSize, CancellationToken ct)
    {
        IQueryable<TEntity> source = Expired(Query.AsNoTracking().TagWith(RetentionConstants.CandidateQueryTag), rule, cutoff);
        if (cursor.HasValue)
        {
            source = source.Where(Predicates.KeyGreaterThan<TEntity>(rule.KeyProperty!, rule.KeyClrType!, cursor.LastKey!));
        }

        Expression<Func<TEntity, TKey>> key = Predicates.Typed<TEntity, TKey>(rule.KeyProperty!);
        List<TKey> keys = await source.OrderBy(key).Select(key).Take(batchSize).ToListAsync(ct);
        return keys.Select(k => (object)k!).ToList();
    }

    public Task<int> DeleteAsync(RetentionRule rule, IReadOnlyCollection<object> keys, CancellationToken ct) =>
        keys.Count == 0 ? Task.FromResult(0) : ByKeys(rule, keys).ExecuteDeleteAsync(ct);

    public Task<int> SetValueByKeysAsync(RetentionRule rule, IReadOnlyCollection<object> keys, string property, Type propertyClr, object? value, CancellationToken ct) =>
        keys.Count == 0 ? Task.FromResult(0) : InvokeSet(ByKeys(rule, keys), property, propertyClr, value, ct);

    public Task<int> SetMarkerAsync(RetentionRule rule, IReadOnlyCollection<object> keys, DateTimeOffset when, CancellationToken ct) =>
        keys.Count == 0 ? Task.FromResult(0) : InvokeSet(ByKeys(rule, keys), rule.MarkerProperty!, typeof(DateTimeOffset?), when, ct);

    public async Task<List<object>> LoadTrackedAsync(RetentionRule rule, IReadOnlyCollection<object> keys, CancellationToken ct)
    {
        if (keys.Count == 0)
        {
            return [];
        }

        List<TEntity> rows = await ByKeys(rule, keys).AsTracking().ToListAsync(ct);
        return rows.Cast<object>().ToList();
    }

    private Task<int> InvokeSet(IQueryable<TEntity> source, string property, Type propertyClr, object? value, CancellationToken ct) =>
        (Task<int>)SetValueMethod.MakeGenericMethod(propertyClr).Invoke(this, [source, property, value, ct])!;

    private Task<int> SetValueAsync<TProperty>(IQueryable<TEntity> source, string property, TProperty? value, CancellationToken ct) =>
        source.ExecuteUpdateAsync(s => s.SetProperty(e => EF.Property<TProperty>(e, property), value!), ct);

    private IQueryable<TEntity> ByKeys(RetentionRule rule, IReadOnlyCollection<object> keys) =>
        Query.Where(Predicates.In<TEntity>(rule.KeyProperty!, rule.KeyClrType!, keys));

    private static IQueryable<TEntity> Expired(IQueryable<TEntity> source, RetentionRule rule, DateTimeOffset cutoff)
    {
        source = source.Where(Predicates.AnchorAtOrBefore<TEntity>(rule.Anchor.Property.Name, rule.Anchor.ClrType, cutoff));
        return rule.Terminal == RetentionTerminal.AnonymizeKeepRow
            ? source.Where(Predicates.IsNull<TEntity>(rule.MarkerProperty!, typeof(DateTimeOffset?)))
            : source;
    }
}

internal static class EntityWorkers
{
    public static IEntityWorker ForType(DbContext context, Type clr) =>
        (IEntityWorker)Activator.CreateInstance(typeof(EntityWorker<>).MakeGenericType(clr), context)!;
}
