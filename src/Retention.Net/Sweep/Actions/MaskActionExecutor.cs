namespace Retention;

internal sealed class MaskActionExecutor : PerRowActionExecutor
{
    public override ScrubAction Action => ScrubAction.Mask;
}
