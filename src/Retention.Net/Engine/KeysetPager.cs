namespace Retention.Engine;

/// <summary>
/// Owns Phase 0 (page query) and Phase 3 (cursor advance) of the batch loop. The cursor moves past the WHOLE previous page,
/// swept or held or skipped, at the start of every call, so no consumer branch can skip the advance and livelock the sweep.
/// The cursor is the last element of the database-ordered page, never a .NET Max().
/// </summary>
internal sealed class KeysetPager
{
    private readonly IEntityWorker _worker;
    private readonly RetentionRule _rule;
    private readonly DateTimeOffset _cutoff;
    private readonly int _batchSize;
    private IReadOnlyList<object>? _previous;
    private bool _done;

    public KeysetPager(IEntityWorker worker, RetentionRule rule, DateTimeOffset cutoff, int batchSize)
    {
        _worker = worker;
        _rule = rule;
        _cutoff = cutoff;
        _batchSize = batchSize;
    }

    public async Task<IReadOnlyList<object>?> NextPageAsync(CancellationToken ct)
    {
        if (_done)
        {
            return null;
        }

        KeysetCursor cursor = _previous is null ? KeysetCursor.Start : KeysetCursor.After(_previous[^1]);
        List<object> page = await _worker.CandidateKeysPageAsync(_rule, _cutoff, cursor, _batchSize, ct);
        if (page.Count == 0)
        {
            _done = true;
            return null;
        }

        _previous = page;
        if (page.Count < _batchSize)
        {
            _done = true;
        }

        return page;
    }
}

/// <summary>One global page budget per ExecuteAsync. Exhaustion stops the whole sweep at a page boundary.</summary>
internal sealed class PageBudget
{
    private readonly int? _max;
    private int _used;

    public PageBudget(int? max) => _max = max;

    public bool Exhausted => _max is not null && _used >= _max;

    public void Consume() => _used++;
}
