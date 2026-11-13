using System.Globalization;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed record PreviewSelection(int Index, string Source, IReadOnlyList<int> FrameDelays)
{
    internal SceneObject? Animation { get; init; }
    public SceneCinema? Cinema => Animation?.Cinema;
    public long ElapsedMs { get; internal set; }
    internal long LastUpdate { get; set; }
    internal bool Complete { get; set; }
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
    private void StartPreviewSelection(SceneObject menu, int index)
    {
        var button = menu.PreviewMenu?.Buttons.ElementAtOrDefault(index);
        string source = button?.SelectedImage ?? "";
        if (source.Length == 0) source = button?.Source ?? "";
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
            animation.Set(PropertyType.PR_PAUSED, menu.Get(PropertyType.PR_PAUSED).AsBool() || Scene.InCabinet(menu));
            UpdateCinema(animation);
        }
        if (!menu.Get(PropertyType.PR_PAUSED).AsBool() && !Scene.InCabinet(menu)) selection.ElapsedMs += Now - selection.LastUpdate;
        selection.LastUpdate = Now;
        if (selection.Cinema is { } cinema ? !cinema.Clock.IsComplete : selection.ElapsedMs < selection.FrameDelays.Sum(d => (long)d)) return;
        selection.Complete = true;
        if (menu.Get(PropertyType.PR_AUTOSCRAP).AsBool()) CloseMenu(menu.Name);
        else QueueObjectEvent(menu, PropertyType.PR_ONPLAYEND,
            [menu.MenuItems[selection.Index].Name, selection.Index.ToString(CultureInfo.InvariantCulture)]);
    }
}
