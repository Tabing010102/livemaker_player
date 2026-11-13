using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lpm;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

/// <summary>State resource selection shared by headless animation and the presentation adapter.</summary>
public static class ControlVisual
{
    public static string ButtonSource(SceneObject item)
    {
        string Get(PropertyType property) => item.Get(property).AsString();
        var state = item.Control;
        return First(state.Clicked ? Get(PropertyType.PR_CLICKEDSOURCE) : "",
            state.Pressed && state.Hovered || item.Get(PropertyType.PR_SELECTED).AsBool() ? Get(PropertyType.PR_PRESSEDSOURCE) : "",
            state.Hovered ? Get(PropertyType.PR_HOVERSOURCE) : "", Get(PropertyType.PR_SOURCE));
    }
    public static string ItemSource(LpmButton button, MenuItem state, bool active)
    {
        if (!state.Enabled) return First(active ? button.Get("DisInImagePath") : state.Leaving ? button.Get("DisOutImagePath") : "", button.DisabledImage, button.Source);
        if (state.Settled) return First(button.SelectedImage, state.Selected ? button.Get("DownImagePath") : "", active ? button.HoverImage : "", button.Source);
        if (state.Selected) return First(active ? button.Get("DownInImagePath") : state.Leaving ? button.Get("DownOutImagePath") : "", button.Get("DownImagePath"), button.Source);
        return First(active ? button.HoverImage : state.Leaving ? button.LeaveImage : "", button.Source);
    }
    public static string PreviewSource(LpmButton button, MenuItem state, bool active) => !state.Enabled
        ? button.Get(active ? "DisInPrevPath" : "DisOutPrevPath")
        : state.Settled ? First(button.Get(state.Selected ? "DownOnPrevPath" : "DownOffPrevPath"), button.SelectedPreview)
        : state.Selected ? button.Get(active ? "DownInPrevPath" : "DownOutPrevPath") : active ? button.HoverPreview : button.LeavePreview;
    public static string Relative(string owner, string resource)
    {
        if (resource.Length == 0) return "";
        if (resource.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || resource.StartsWith("save:", StringComparison.OrdinalIgnoreCase)) return resource;
        var slash = owner.Replace('/', '\\').LastIndexOf('\\');
        return GamePath.Normalize((slash < 0 ? "" : owner[..(slash + 1)]) + resource);
    }
    private static string First(params string[] sources) => sources.FirstOrDefault(s => s.Length > 0) ?? "";
}
