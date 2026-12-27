using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using static LiveMaker.Core.Vm.NativeSaveMapper;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    // Only named, verified native fields belong here. Other properties stay in the companion map.
    private static readonly (string Field, PropertyType Property)[] NativeProperties =
    [
        ("Source", PropertyType.PR_SOURCE), ("Text", PropertyType.PR_TEXT), ("FontName", PropertyType.PR_FONTNAME),
        ("Index", PropertyType.PR_INDEX), ("Opacity", PropertyType.PR_ALPHA),
        ("ZoomX", PropertyType.PR_FLOATZOOMX), ("ZoomY", PropertyType.PR_FLOATZOOMY), ("Rotation", PropertyType.PR_FLOATANGLE),
        ("OnNotify", PropertyType.PR_ONNOTIFY), ("Native_010", PropertyType.PR_PRIORITY), ("Native_00C", PropertyType.PR_TAG),
        ("Native_018", PropertyType.PR_LEFT), ("Native_01C", PropertyType.PR_TOP), ("Native_020", PropertyType.PR_WIDTH),
        ("Native_024", PropertyType.PR_HEIGHT), ("Native_028", PropertyType.PR_OFFSETX), ("Native_02C", PropertyType.PR_OFFSETY),
        ("Native_030", PropertyType.PR_VISIBLE)
    ];
    private static bool NonVisual(SceneObject o) => o.Kind is SceneObjectKind.Sound or SceneObjectKind.Timer || (int)o.Kind is 7 or 26;
    private static bool MapsProperty(SceneObject item, string field) => !NonVisual(item) || field is not
        ("Native_018" or "Native_01C" or "Native_020" or "Native_024" or "Native_028" or "Native_02C" or "Native_030");
    // The two physical roots retain their names; +44h selects the logical front after a Flip.
    private static (SaveRecord Front, SaveRecord Back) NativeSurfaces(SaveRecord scene) => scene.Get<int>("Native_044") switch
    {
        0 => (scene.Record("Base0"), scene.Record("Base1")),
        1 => (scene.Record("Base1"), scene.Record("Base0")),
        var n => throw new InvalidDataException($"Invalid active scene surface: {n}")
    };
    private static IEnumerable<SaveRecord> NativeComponents(SaveRecord scene)
    {
        foreach (var root in new[] { scene.Record("Base0"), scene.Record("Base1") }.Concat(scene.Records("NonVisualComponents")))
            foreach (var item in Walk(root)) yield return item;
        static IEnumerable<SaveRecord> Walk(SaveRecord item)
        {
            yield return item;
            if (item.Fields.FirstOrDefault(f => f.Name == "Children")?.Value is List<SaveRecord> children)
                foreach (var child in children) foreach (var nested in Walk(child)) yield return nested;
        }
    }
    private SaveRecord CaptureScene(SaveRecord template, int version)
    {
        var m = Mapper; var scene = CopyFields(template);
        scene["Base0"].Value = CloneComponent(template.Record("Base0"));
        scene["Base1"].Value = CloneComponent(template.Record("Base1"));
        m.Set(scene, "Width", Width); m.Set(scene, "Height", Height);
        var originals = NativeComponents(template).Where(r => r.Fields.Any(f => f.Name == "Type"))
            .GroupBy(r => r.Text("Name"), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        SaveRecord Capture(SceneObject item)
        {
            var old = originals.GetValueOrDefault(item.Name);
            if (old is not null && (old.Get<byte>("Type") & 0x7f) != (int)item.Kind) old = null;
            var r = old is null ? SaveDataCodec.CreateComponent((byte)item.Kind, version) : CloneComponent(old);
            // Native message creation enables height-based page breaks (12F1EA). This is
            // an internal layout switch, not a script property. Preserve it on native imports.
            if (item.Kind == SceneObjectKind.Message && old is null)
                m.Set(r.Record("TextPlayback"), "Native_038", true);
            m.Set(r, "Name", item.Name);
            foreach (var (field, property) in NativePropertyMap(item))
                if (item.Properties.TryGetValue(property, out var stored))
                {
                    if (property is PropertyType.PR_IGNOREMOUSE or PropertyType.PR_PARTMOTION or PropertyType.PR_FONTSTYLE) r[field].Value = checked((byte)stored.AsInt());
                    else m.Set(r, field, version < 200 && field is "ZoomX" or "ZoomY" ? stored.AsFloat() * 256 : stored);
                }
            if (item.Kind == SceneObjectKind.Timer)
            {
                m.Set(r, "Script", item.Get(PropertyType.PR_ONNOTIFY)); m.Set(r, "Interval", item.Get(PropertyType.PR_DELAY));
            }
            if (item.Kind == SceneObjectKind.Sound) CaptureNativeSound(item, r);
            if (item.Kind == SceneObjectKind.Movie)
            {
                m.Set(r, "Index", (int)MediaHost(item).GetPlayback(item.Name).PositionMs);
                m.Set(r, "PlayState", MediaHost(item).GetPlayback(item.Name).Playing);
            }
            if (item.Kind == SceneObjectKind.Cinema && item.Cinema is { } cinema) m.Set(r, "Index", (int)cinema.Frame);
            CaptureNativeCinemaTracks(item, r);
            if (item.PropertyMotion is { } motion) CaptureNativePropertyMotion(r, item, motion);
            CaptureNativeVisual(item, r);
            if (r.Fields.Any(f => f.Name == "Children"))
                r["Children"].Value = Scene.Children(item.Name).Where(o => !NonVisual(o)).Select(Capture).ToList();
            if (item.Kind == SceneObjectKind.Menu)
            {
                // The native length is derived from Text, not from a separate count field.
                var length = EventGlyph.SplitParameters(r.Text("Text")).Count;
                var index = r.Fields.FindIndex(f => f.Name == "ItemFlags");
                var flags = new byte[length]; var oldFlags = (byte[])r.Fields[index].Value;
                oldFlags.AsSpan(0, Math.Min(length, oldFlags.Length)).CopyTo(flags);
                r.Fields[index] = new("ItemFlags", SaveStorage.FixedBytes, flags, length);
            }
            if (item.Kind == SceneObjectKind.PreviewMenu && item.MenuItems.Count > 0)
            {
                r["EnabledItems"].Value = item.MenuItems.Select(i => (byte)(i.Enabled ? 1 : 0)).ToArray();
                r["VisibleItems"].Value = item.MenuItems.Select(i => (byte)(i.Visible ? 1 : 0)).ToArray();
                r["CheckedItems"].Value = item.MenuItems.Select(i => (byte)(i.Selected ? 1 : 0)).ToArray();
            }
            if (item.Kind == SceneObjectKind.Message) CaptureNativeMessage(item, r);
            return r;
        }
        foreach (var (root, name) in new[] { (scene.Record("Base0"), "\x01" + "BASE0"), (scene.Record("Base1"), "\x01" + "BASE1") })
        {
            m.Set(root, "Name", name); m.Set(root, "Native_020", Width); m.Set(root, "Native_024", Height); m.Set(root, "Native_030", true);
        }
        var cabinets = Scene.Objects.Where(o => o.Kind == SceneObjectKind.Cabinet && o.Parent.Length > 0 && o.Parent != SceneGraph.BackSurface && Scene.Find(o.Parent) is null);
        var (front, back) = NativeSurfaces(scene);
        front["Children"].Value = Scene.Children("").Where(o => !NonVisual(o)).Concat(cabinets).Select(Capture).ToList();
        back["Children"].Value = Scene.Children(SceneGraph.BackSurface).Where(o => !NonVisual(o)).Select(Capture).ToList();
        scene["NonVisualComponents"].Value = Scene.Objects.Where(o => NonVisual(o) || o.Kind != SceneObjectKind.Cabinet && o.Parent.Length > 0 && o.Parent != SceneGraph.BackSurface && Scene.Find(o.Parent) is null)
            .OrderBy(o => o.Order).Select(Capture).ToList();
        scene["PendingEvents"].Value = events.Select(e => m.Record("Event", m.S("Script", e.Script), m.S("Sender", e.Sender),
            new("EventType", SaveStorage.Byte, checked((byte)((int)e.Kind - 1))), I("CallDepth", 0), L("Parameters", m.StringList(e.Parameters)))).ToList();
        m.Set(scene, "FocusedComponent", FocusedControl?.Name ?? "");
        return scene;
    }
    private void RestoreScene(SaveRecord scene, VmSaveSupplement? extra, Dictionary<string, TextPlayback>? texts)
    {
        restoredMemorySources.Clear();
        systemValues["@ActiveCompo"] = scene.Text("FocusedComponent");
        var records = new List<(SaveRecord Record, string Parent)>();
        void Walk(SaveRecord r, string parent)
        {
            records.Add((r, parent));
            if (r.Fields.FirstOrDefault(f => f.Name == "Children")?.Value is List<SaveRecord> children)
                foreach (var child in children) Walk(child, r.Text("Name"));
        }
        var (front, back) = NativeSurfaces(scene);
        foreach (var r in front.Records("Children")) Walk(r, "");
        foreach (var r in back.Records("Children")) Walk(r, SceneGraph.BackSurface);
        foreach (var r in scene.Records("NonVisualComponents")) Walk(r, "\x03");
        var details = extra?.Objects.ToDictionary(o => o.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var (r, parent) in records.OrderBy(p => details?.GetValueOrDefault(p.Record.Text("Name"))?.Order ?? 0))
        {
            var detail = details?.GetValueOrDefault(r.Text("Name"));
            var item = Scene.Create(r.Text("Name"), (SceneObjectKind)(r.Get<byte>("Type") & 0x7f), detail?.Parent ?? parent);
            foreach (var (field, property) in NativePropertyMap(item))
                if (r.Fields.FirstOrDefault(f => f.Name == field) is { } value)
                    item.Set(property, property is PropertyType.PR_IGNOREMOUSE or PropertyType.PR_PARTMOTION or PropertyType.PR_FONTSTYLE ? (int)(byte)value.Value :
                        value.Storage == SaveStorage.Int32 && field is "ZoomX" or "ZoomY" ? Value(value).AsFloat() / 256 : Value(value));
            if (item.Kind == SceneObjectKind.Timer)
            {
                item.Set(PropertyType.PR_ONNOTIFY, r.Text("Script")); item.Set(PropertyType.PR_DELAY, r.Get<int>("Interval"));
            }
            if (item.Kind == SceneObjectKind.Message) ReadNativeMessage(item, r);
            item.TextPlayback = texts?.GetValueOrDefault(item.Name);
            if (detail is not null)
            {
                var restoredProperties = detail.Properties.ToDictionary(p => p.Key, p => p.Value.Value());
                if (extra?.BrightnessModel is null && restoredProperties.TryGetValue(PropertyType.PR_BRIGHTNESS, out var oldBrightness))
                    restoredProperties[PropertyType.PR_BRIGHTNESS] = (int)Math.Clamp(255L + oldBrightness.AsInt(), 0, 255);
                item.RestoreProperties(restoredProperties);
                Scene.RestoreOrder(item, detail.Order); item.Origin = detail.Origin;
            }
            var properties = item.Properties.ToArray();
            if (r.Fields.FirstOrDefault(f => f.Name == "AnimationExpression")?.Value is LiveParser animationExpression)
                item.ImageDelayExpression = animationExpression;
            LoadObjectSource(item, item.Get(PropertyType.PR_SOURCE).AsString(), restoredSource: true, previewNames: detail?.PreviewChildNames);
            foreach (var (key, value) in properties) item.Set(key, value);
            if (detail is not null)
            {
                item.MenuItems.Clear();
                item.MenuItems.AddRange(detail.Menu.Select((i, index) =>
                {
                    var entry = new MenuItem(i.Name, i.Group, i.OriginalIndex < 0 ? index : i.OriginalIndex)
                    {
                        Enabled = i.Enabled, Visible = i.Visible, Selected = i.Selected, Checked = i.Checked, Settled = i.Settled, Leaving = i.Leaving,
                        ChildVisible = i.ChildVisible, ImagePhase = RestoredImagePhase(item, detail, i, index)
                    };
                    RestoreControlAnimation(item, entry.Animation, i.Animation, index); return entry;
                }));
                RestoreControl(item, detail.Control);
                item.TextPlayback = texts?.GetValueOrDefault(item.Name);
                item.NextTimerTick = Now + detail.TimerRemaining; item.MediaWasPlaying = detail.MediaWasPlaying;
                item.SuspendedAt = detail.Suspended ? Now : null;
                if (detail.Audio is { } audio)
                {
                    var host = MediaHost(item);
                    ApplyMediaVolume(item);
                    host.SetRepeat(item.Name, item.Get(PropertyType.PR_REPEAT).AsBool(), audio.RepeatPositionMs);
                    if (audio.Playing || audio.Paused) host.Play(item.Name, item.Get(PropertyType.PR_REPEAT).AsBool(), Now);
                    host.Seek(item.Name, audio.PositionMs, Now);
                    host.SetPaused(item.Name, audio.Paused || detail.Suspended, Now);
                }
            }
            else
            {
                item.NextTimerTick = Now + item.Get(PropertyType.PR_DELAY).AsInt();
                if (item.Kind == SceneObjectKind.Sound) RestoreNativeSound(item, r);
                RestoreNativeMovie(item, r);
                if (item.Kind == SceneObjectKind.Menu) item.MenuItems.AddRange(EventGlyph.SplitParameters(item.Get(PropertyType.PR_TEXT).AsString()).Select((n, index) => new MenuItem(n, originalIndex: index)));
                if (item.Kind == SceneObjectKind.PreviewMenu) RestoreNativePreviewItems(item, r);
            }
            if (detail is null) RestoreNativeCinemaTracks(item, r);
            RestoreCinema(item, detail?.Cinema);
            RestorePropertyMotion(item, r, detail?.PropertyMotion);
            RestoreVisual(item, r, detail?.Visual);
            RestoreImageAnimation(item, detail?.ImageAnimation);
            if (detail?.PreviewSelection is { } selection && (uint)selection.Index < item.MenuItems.Count)
            {
                StartPreviewSelection(item, selection.Index, restoring: true);
                if (item.PreviewSelection is { } restoredSelection)
                {
                    restoredSelection.ElapsedMs = selection.ElapsedMs; restoredSelection.Complete = selection.Complete;
                    if (restoredSelection.Image?.Animation is { } animation) RestoreCinema(animation, selection.Cinema);
                    if (restoredSelection.Overlay?.Animation is { } overlay) RestoreCinema(overlay, selection.Overlay);
                }
            }
        }
        foreach (var item in Scene.Objects)
        {
            if (item.PropertyMotion is { Initialized: true } motion)
            {
                var target = Scene.Find(motion.TargetName);
                var order = details?.GetValueOrDefault(item.Name)?.PropertyMotion?.TargetOrder;
                motion.Target = order is null || target?.Order == order ? target : null;
            }
            if (Scene.InCabinet(item)) item.SuspendedAt = Now;
            RefreshCinemaPause(item);
        }
        focusedControl = Scene.Find(scene.Text("FocusedComponent"));
        Input.Reset();
    }
}
