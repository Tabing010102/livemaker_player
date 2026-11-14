namespace LiveMaker.Player.Input;

public sealed partial class SceneInput
{
    /// <summary>Releases capture without firing game callbacks, preserving focus and edit selection.</summary>
    public void Suspend()
    {
        if (leftCapture is { } capture) vm.ReleaseControl(capture.Owner, notify: false);
        if (previous is { } hover) vm.HoverControl(hover.Owner, -1, false);
        leftCapture = rightCapture = previous = null;
        presenter.Hover = null; presenter.Pressed = false;
        vm.Input.Reset(); vm.SetEditComposition("", 0);
    }
}
