using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lpm;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

internal enum PreviewImagePhase { Base, GroupChange, Enter, Leave, Settle, PlaybackEnd, Hidden }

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
    public static string ItemSource(LpmButton button, MenuItem state, bool active) => ItemImage(button, state, active).Path;

    // A native item owns one image. The action that last assigned SOURCE matters:
    // SetEnabled, SetSelected, pointer transitions and playback end use different tables.
    internal static (string Path, bool Repeat) ItemImage(LpmButton b, MenuItem s, bool active)
    {
        string down = s.Selected ? b.Get("DownImagePath") : "";
        switch (s.ImagePhase)
        {
            case PreviewImagePhase.Hidden: return ("", true);
            case PreviewImagePhase.Base: return (s.Enabled ? b.Source : b.DisabledImage, true);
            case PreviewImagePhase.GroupChange: return (First(down, s.Enabled ? "" : b.DisabledImage, b.Source), true);
            case PreviewImagePhase.Settle: return (b.SelectedImage, false);
            case PreviewImagePhase.PlaybackEnd:
                return (s.Enabled ? First(s.Selected && active ? b.Get("DownInImagePath") : "", down, active ? b.HoverImage : "", b.Source) : b.DisabledImage, true);
            default:
                bool enter = s.ImagePhase == PreviewImagePhase.Enter;
                string disabledEdge = s.Enabled ? "" : b.Get(enter ? "DisInImagePath" : "DisOutImagePath");
                if (s.Selected)
                {
                    string edge = b.Get(enter ? "DownInImagePath" : "DownOutImagePath");
                    if (edge.Length > 0) return (edge, enter);
                    if (down.Length > 0) return (down, true);
                    return disabledEdge.Length > 0 ? (disabledEdge, enter) : (b.Source, true);
                }
                string path = s.Enabled ? enter ? b.HoverImage : b.LeaveImage : disabledEdge;
                return path.Length > 0 ? (path, enter) : (s.Enabled ? b.Source : b.DisabledImage, true);
        }
    }
    public static string PreviewSource(LpmButton button, MenuItem state, bool active)
    {
        if (state.Settled) return state.Group != 0 ? button.Get(state.Selected ? "DownOnPrevPath" : "DownOffPrevPath") : "";
        if (!active && !state.Leaving) return "";
        if (state.Selected) return First(button.Get(active ? "DownInPrevPath" : "DownOutPrevPath"), active ? button.HoverPreview : button.LeavePreview);
        return state.Enabled ? active ? button.HoverPreview : button.LeavePreview : button.Get(active ? "DisInPrevPath" : "DisOutPrevPath");
    }
    public static string Relative(string owner, string resource)
    {
        if (resource.Length == 0) return "";
        return SceneCinema.ResolveResource(owner, resource);
    }
    private static string First(params string[] sources) => sources.FirstOrDefault(s => s.Length > 0) ?? "";
}
