namespace Retention;

internal sealed class HashActionExecutor : PerRowActionExecutor
{
    public override ScrubAction Action => ScrubAction.Hash;
}
