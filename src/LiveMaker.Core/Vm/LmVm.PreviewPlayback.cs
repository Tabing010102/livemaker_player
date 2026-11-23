using System.Globalization;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed record PreviewClip(string Source, IReadOnlyList<int> FrameDelays)
{
    internal SceneObject? Animation { get; init; }
    public SceneCinema? Cinema => Animation?.Cinema;
    public bool Finished(long elapsed) => Cinema?.Clock.IsComplete ?? elapsed >= FrameDelays.Sum(d => (long)d);
    public int FrameAt(long elapsed)
    {
        for (int i = 0; i < FrameDelays.Count; i++) { elapsed -= FrameDelays[i]; if (elapsed < 0) return i; }
        return Math.Max(0, FrameDelays.Count - 1);
    }
}

public sealed record PreviewSelection(int Index, PreviewClip? Image, PreviewClip? Overlay)
{
    public long ElapsedMs { get; internal set; }
    internal long LastUpdate { get; set; }
    public bool Complete { get; internal set; }
}

public sealed partial class LmVm
{
    public void PressPreviewItem(SceneObject menu, int index)
    {
        if (menu.PreviewSelection is not { Complete: false } prior || menu.Get(PropertyType.PR_AUTOSCRAP).AsBool()
            || (uint)index >= menu.MenuItems.Count || !menu.MenuItems[index].Enabled || !menu.MenuItems[index].ImageVisible) return;
        StopPreviewSounds(prior);
        FinishPreviewSelection(menu, prior); // original dispatches the interrupted item's end before down on the new item
        SetActiveMenuItem(menu, index);
    }
    private void StartPreviewSelection(SceneObject menu, int index, bool restoring = false)
    {
        var button = menu.PreviewMenu?.Buttons.ElementAtOrDefault(index);
        var state = menu.MenuItems[index];
        var image = Clip(state.Group == 0 ? button?.SelectedImage : null, button?.Left ?? 0, button?.Top ?? 0, "image");
        var overlay = Clip(state.Group == 0 ? button?.SelectedPreview : null, button?.PreviewLeft ?? 0, button?.PreviewTop ?? 0, "preview");
        menu.PreviewSelection = new(index, image, overlay) { LastUpdate = Now };
        if (restoring) return;
        // Empty SettleImagePath leaves the current image AND its clock alone. A separate
        // SettlePrevPath can still delay completion without replacing the button image.
        if (image is not null)
        {
            state.ImagePhase = PreviewImagePhase.Settle;
            if (state.Animation.MotionOwner is { } old) StopCinemaSounds(old);
            state.Animation.MotionOwner = null; state.Animation.Restart(Now);
        }
        if (image is null && overlay is null) FinishPreviewSelection(menu, menu.PreviewSelection);

        PreviewClip? Clip(string? path, int x, int y, string role)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string source = ControlVisual.Relative(menu.Get(PropertyType.PR_SOURCE).AsString(), path);
            if ((source.EndsWith(".lmt", StringComparison.OrdinalIgnoreCase) || source.EndsWith(".lcm", StringComparison.OrdinalIgnoreCase)) && Files?.Exists(source) == true)
            {
                var animation = new SceneObject(menu.Name + "\0selection:" + role, SceneObjectKind.Button, -menu.Order - 1);
                animation.Set(PropertyType.PR_LEFT, x); animation.Set(PropertyType.PR_TOP, y);
                LoadCinema(animation, source, Files.ReadAllBytes(source));
                return new(source, []) { Animation = animation };
            }
            var info = CinemaImageMetadata(source);
            return new(source, info?.Frames.Select(f => Math.Max(1, f.DelayMilliseconds)).ToArray() ?? [1]);
        }
    }

    private void UpdatePreviewSelection(SceneObject menu)
    {
        if (menu.PreviewSelection is not { Complete: false } selection) return;
        bool paused = CinemaPaused(menu);
        if (!paused) selection.ElapsedMs += Now - selection.LastUpdate;
        selection.LastUpdate = Now;
        bool imageDone = Advance(selection.Image), overlayDone = Advance(selection.Overlay);
        if (imageDone) EndSettleImage(menu.MenuItems[selection.Index]);
        if (imageDone && overlayDone) FinishPreviewSelection(menu, selection);

        bool Advance(PreviewClip? clip)
        {
            if (clip?.Animation is { } animation) { animation.Set(PropertyType.PR_PAUSED, paused); UpdateCinema(animation); }
            return clip?.Finished(selection.ElapsedMs) != false;
        }
    }
    private void StopPreviewSounds(PreviewSelection? selection)
    {
        if (selection?.Image?.Animation is { } image) StopCinemaSounds(image);
        if (selection?.Overlay?.Animation is { } overlay) StopCinemaSounds(overlay);
    }
    private static void EndSettleImage(MenuItem state)
    {
        if (state.ImagePhase == PreviewImagePhase.Settle)
            state.ImagePhase = state.Visible ? PreviewImagePhase.PlaybackEnd : PreviewImagePhase.Hidden;
    }
    private void FinishPreviewSelection(SceneObject menu, PreviewSelection selection)
    {
        selection.Complete = true;
        EndSettleImage(menu.MenuItems[selection.Index]);
        if (menu.Get(PropertyType.PR_AUTOSCRAP).AsBool()) CloseMenu(menu.Name);
        else QueueObjectEvent(menu, PropertyType.PR_ONPLAYEND,
            [menu.MenuItems[selection.Index].Name, selection.Index.ToString(CultureInfo.InvariantCulture)]);
    }
}
