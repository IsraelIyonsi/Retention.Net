namespace Retention.Engine;

/// <summary>
/// The ONLY try/catch around the legal-hold seam. A throwing, null-returning or self-timing-out hold holds the WHOLE page;
/// the caller then falls through to the cursor advance, so a broken hold can never livelock the sweep or degrade to "sweep anyway".
/// </summary>
internal sealed class FailClosedHold
{
    private readonly IRetentionLegalHold _hold;

    public FailClosedHold(IRetentionLegalHold hold) => _hold = hold;

    public bool HoldsNothing => _hold is IHoldsNothing;

    public async ValueTask<IReadOnlySet<object>> HeldAmongAsync(RetentionRule rule, IReadOnlyList<object> page, CancellationToken ct)
    {
        try
        {
            IReadOnlyCollection<object>? raw = await _hold.FilterHeldAsync(rule.EntityType, page, ct);
            if (raw is null)
            {
                return AllHeld(page);
            }

            var held = new HashSet<object>();
            foreach (object key in raw)
            {
                held.Add(Predicates.Coerce(key, rule.KeyClrType!)!);
            }

            return held;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return AllHeld(page);
        }
    }

    private static HashSet<object> AllHeld(IReadOnlyList<object> page) => new(page);
}
