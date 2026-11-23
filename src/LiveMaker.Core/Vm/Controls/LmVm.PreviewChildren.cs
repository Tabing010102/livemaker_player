using System.Globalization;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    // The native LPM builder registers #1 + menu creation name + #1 + first free decimal
    // suffix globally. Renaming/reparenting the menu does not rename the existing images.
    // Project the images already owned by the menu; adding duplicate scene sprites would
    // paint them twice and incorrectly include implementation objects in saved Children.
    private readonly Dictionary<string, (SceneObject Owner, int Index)> previewChildren = new(StringComparer.OrdinalIgnoreCase);

    private void BindPreviewChildren(SceneObject menu, string[]? restoredNames)
    {
        string prefix = "\x01" + menu.Name + "\x01";
        var names = menu.PreviewChildNames = new string[menu.MenuItems.Count];
        int suffix = 0;
        for (int i = 0; i < names.Length; i++)
        {
            string name;
            if (restoredNames is not null && i < restoredNames.Length && !string.IsNullOrEmpty(restoredNames[i]) && !Occupied(restoredNames[i]))
                name = restoredNames[i];
            else
                do { name = prefix + (suffix++).ToString(CultureInfo.InvariantCulture); } while (Occupied(name));
            names[i] = name; previewChildren.Add(name, (menu, i));
        }
        bool Occupied(string name) => previewChildren.ContainsKey(name) || Scene.Find(name) is not null;
    }

    private void UnbindPreviewChildren(SceneObject menu)
    {
        foreach (var name in menu.PreviewChildNames) previewChildren.Remove(name);
        menu.PreviewChildNames = [];
    }

    private SceneObject? OwnerOfComponent(string name) => Scene.Find(name) ??
        (previewChildren.TryGetValue(name, out var child) ? child.Owner : null);

    private LmValue PreviewChildProperty(string name, PropertyType property)
    {
        if (!previewChildren.TryGetValue(name, out var child) || child.Owner.PreviewMenu is not { } lpm || (uint)child.Index >= child.Owner.MenuItems.Count) return PropertyDefaults.Value(property);
        var (owner, i) = child; var b = lpm.Buttons[i]; var state = owner.MenuItems[i];
        switch (property)
        {
            case PropertyType.PR_NAME: return name;
            case PropertyType.PR_PARENT: return owner.Name;
            case PropertyType.PR_LEFT: return b.Left;
            case PropertyType.PR_TOP: return b.Top;
            case PropertyType.PR_VISIBLE: return state.ImageVisible;
            case PropertyType.PR_SOURCE: case PropertyType.PR_ORIGWIDTH: case PropertyType.PR_ORIGHEIGHT:
            case PropertyType.PR_WIDTH: case PropertyType.PR_HEIGHT:
                var source = ControlVisual.Relative(owner.Get(PropertyType.PR_SOURCE).AsString(), ControlVisual.ItemSource(b, state, owner.Control.ActiveIndex == i));
                if (property == PropertyType.PR_SOURCE) return source;
                // GAL child geometry is queried by the sample's current-location indicator.
                if (!source.EndsWith(".gal", StringComparison.OrdinalIgnoreCase) || CinemaImageMetadata(source) is not { Frames.Count: > 0 } image) return 0;
                int index = state.PlayingSettleImage && owner.PreviewSelection is { Image: { } clip } s ? clip.FrameAt(s.ElapsedMs) : state.Animation.Frame;
                var frame = image.Frames[Math.Clamp(index, 0, image.Frames.Count - 1)];
                return property is PropertyType.PR_WIDTH or PropertyType.PR_ORIGWIDTH ? frame.Width : frame.Height;
            default: return PropertyDefaults.Value(property);
        }
    }
}
