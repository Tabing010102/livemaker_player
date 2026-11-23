using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    // Native offsets are verified through the property dispatcher and class getters,
    // independently of the stream schema (COMP-SAVEFLOW-03).
    private static readonly (string Field, PropertyType Property)[] NativeControlProperties =
    [
        ("Native_050", PropertyType.PR_ONMOUSEMOVE), ("Native_054", PropertyType.PR_ONMOUSEIN),
        ("Native_058", PropertyType.PR_ONMOUSEOUT), ("Native_05C", PropertyType.PR_ONLBTNDOWN),
        ("Native_060", PropertyType.PR_ONLBTNUP), ("Native_064", PropertyType.PR_ONRBTNDOWN),
        ("Native_068", PropertyType.PR_ONRBTNUP), ("Native_06C", PropertyType.PR_ONWHEELDOWN),
        ("Native_070", PropertyType.PR_ONWHEELUP), ("Native_074", PropertyType.PR_IGNOREMOUSE),
        ("Native_078", PropertyType.PR_CURSOR), ("Native_0A1", PropertyType.PR_HANDLEKEY),
        ("Native_080", PropertyType.PR_CLIPLEFT), ("Native_084", PropertyType.PR_CLIPTOP),
        ("Native_088", PropertyType.PR_CLIPWIDTH), ("Native_08C", PropertyType.PR_CLIPHEIGHT),
        ("Native_0A4", PropertyType.PR_ONKEYDOWN), ("Native_0A8", PropertyType.PR_ONKEYUP),
        ("Native_0AC", PropertyType.PR_ONKEYREPEAT), ("Native_0B0", PropertyType.PR_ONFOCUSIN),
        ("Native_0B4", PropertyType.PR_ONFOCUSOUT)
    ];
    private static readonly (string Field, PropertyType Property)[] NativePreviewProperties =
    [
        ("Native_0C4", PropertyType.PR_PAUSED), ("Native_0C5", PropertyType.PR_AUTOSCRAP),
        ("Native_0C6", PropertyType.PR_RCLICKSCRAP), ("Native_0C8", PropertyType.PR_ONSELECT),
        ("Native_0CC", PropertyType.PR_ONIDLE), ("Native_0D0", PropertyType.PR_ONMAPIN),
        ("Native_0D4", PropertyType.PR_ONMAPOUT), ("Native_0D8", PropertyType.PR_ONPLAYEND)
    ];
    private static readonly (string Field, PropertyType Property)[] NativeCinemaProperties =
    [
        ("Native_0D0", PropertyType.PR_REPEAT), ("Native_0D1", PropertyType.PR_PAUSED), ("Native_0D2", PropertyType.PR_AUTOSCRAP),
        ("Native_0E4", PropertyType.PR_VOLUME), ("Native_0E8", PropertyType.PR_REWINDONLOAD), ("Native_0E9", PropertyType.PR_MUTEONLOAD)
    ];
    private static readonly (string Field, PropertyType Property)[] NativeSoundProperties =
    [
        ("Native_024", PropertyType.PR_REPEAT), ("Native_044", PropertyType.PR_AUTOSCRAP), ("Native_02C", PropertyType.PR_PAUSED),
        ("Native_030", PropertyType.PR_VOLUME), ("Native_034", PropertyType.PR_BALANCE), ("Native_028", PropertyType.PR_REPEATPOS),
        ("Native_048", PropertyType.PR_ONPLAYEND), ("Native_04E", PropertyType.PR_REWINDONLOAD), ("Native_04F", PropertyType.PR_MUTEONLOAD)
    ];
    // Component 8 is TLiveImages: VMT+74/+78 read/write its Idle page at +180h.
    // Derived classes such as TLiveButton override the accessor with a different field.
    private static readonly (string Field, PropertyType Property)[] NativeImageProperties = [("Native_180", PropertyType.PR_ONIDLE)];
    private static IEnumerable<(string Field, PropertyType Property)> NativePropertyMap(SceneObject item) => NativeProperties.Where(p => MapsProperty(item, p.Field))
        .Concat(NonVisual(item) ? [] : NativeControlProperties)
        .Concat(item.Kind is SceneObjectKind.Edit or SceneObjectKind.Memo ? [("Native_3DC", PropertyType.PR_PAUSED), ("Native_28C", PropertyType.PR_READONLY)] : [])
        .Concat(item.Kind == SceneObjectKind.PreviewMenu ? NativePreviewProperties : [])
        .Concat(item.Kind == SceneObjectKind.Image ? NativeImageProperties : [])
        .Concat(item.Kind == SceneObjectKind.Sound ? NativeSoundProperties : item.Kind == SceneObjectKind.Cinema ? NativeCinemaProperties : [])
        .Concat(NativeVisualProperties(item.Kind));

    private static void RestoreNativePreviewItems(SceneObject item, SaveRecord record)
    {
        var enabled = record.Get<byte[]>("EnabledItems"); var visible = record.Get<byte[]>("VisibleItems"); var selected = record.Get<byte[]>("CheckedItems");
        for (int i = 0; i < item.MenuItems.Count; i++)
        {
            if (i < enabled.Length) item.MenuItems[i].Enabled = enabled[i] != 0;
            if (i < visible.Length) item.MenuItems[i].Visible = visible[i] != 0;
            if (i < selected.Length) item.MenuItems[i].Selected = selected[i] != 0;
            var state = item.MenuItems[i];
            state.ImagePhase = !state.Visible ? PreviewImagePhase.Hidden : state.Selected ? PreviewImagePhase.GroupChange : PreviewImagePhase.Base;
        }
    }
}
