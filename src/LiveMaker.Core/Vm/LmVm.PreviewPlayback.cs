using System.Globalization;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed record PreviewSelection(int Index, string Source, IReadOnlyList<int> FrameDelays)
{
    internal SceneObject? Animation { get; init; }
    public SceneCinema? Cinema => Animation?.Cinema;
    public long ElapsedMs { get; internal set; }
    internal long LastUpdate { get; set; }
    public bool Complete { get; internal set; }
    public int FrameIndex
    {
        get
        {
            long remaining = ElapsedMs;
            for (int i = 0; i < FrameDelays.Count; i++) { remaining -= FrameDelays[i]; if (remaining < 0) return i; }
            return Math.Max(0, FrameDelays.Count - 1);
        }
    }
}

public sealed partial class LmVm
{
    public void PressPreviewItem(SceneObject menu, int index)
    {
        if (menu.PreviewSelection is not { Complete: false } prior || menu.Get(PropertyType.PR_AUTOSCRAP).AsBool()
            || (uint)index >= menu.MenuItems.Count || !menu.MenuItems[index].Enabled || !menu.MenuItems[index].Visible) return;
        if (prior.Animation is { } animation) StopCinemaSounds(animation);
        FinishPreviewSelection(menu, prior); // original dispatches the interrupted item's end before down on the new item
        SetActiveMenuItem(menu, index);
    }
    private void StartPreviewSelection(SceneObject menu, int index)
    {
        var button = menu.PreviewMenu?.Buttons.ElementAtOrDefault(index);
        string source = button is null ? "" : ControlVisual.ItemSource(button, menu.MenuItems[index], menu.Control.ActiveIndex == index);
        source = source.Length == 0 ? "" : SceneCinema.ResolveResource(menu.Get(PropertyType.PR_SOURCE).AsString(), source);
        var bytes = source.Length == 0 || Files?.Exists(source) != true ? [] : Files.ReadAllBytes(source);
        if (bytes.AsSpan().StartsWith("LiveMotion"u8) || bytes.AsSpan().StartsWith("LiveCinema"u8))
        {
            var animation = new SceneObject(menu.Name + "\0selection", SceneObjectKind.Button, -menu.Order - 1);
            animation.Set(PropertyType.PR_LEFT, button?.Left ?? 0); animation.Set(PropertyType.PR_TOP, button?.Top ?? 0);
            LoadCinema(animation, source, bytes);
            menu.PreviewSelection = new(index, source, []) { LastUpdate = Now, Animation = animation };
            return;
        }
        var info = source.Length == 0 ? null : CinemaImageMetadata(source);
        menu.PreviewSelection = new(index, source, info?.Frames.Select(f => Math.Max(1, f.DelayMilliseconds)).ToArray() ?? [1]) { LastUpdate = Now };
    }

    private void UpdatePreviewSelection(SceneObject menu)
    {
        if (menu.PreviewSelection is not { Complete: false } selection) return;
        if (selection.Animation is { } animation)
        {
            animation.Set(PropertyType.PR_PAUSED, CinemaPaused(menu));
            UpdateCinema(animation);
        }
        if (!CinemaPaused(menu)) selection.ElapsedMs += Now - selection.LastUpdate;
        selection.LastUpdate = Now;
        if (selection.Cinema is { } cinema ? !cinema.Clock.IsComplete : selection.ElapsedMs < selection.FrameDelays.Sum(d => (long)d)) return;
        FinishPreviewSelection(menu, selection);
    }
    private void FinishPreviewSelection(SceneObject menu, PreviewSelection selection)
    {
        selection.Complete = true;
        if (menu.Get(PropertyType.PR_AUTOSCRAP).AsBool()) CloseMenu(menu.Name);
        else QueueObjectEvent(menu, PropertyType.PR_ONPLAYEND,
            [menu.MenuItems[selection.Index].Name, selection.Index.ToString(CultureInfo.InvariantCulture)]);
    }
}
