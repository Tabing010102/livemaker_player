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
        ("OnNotify", PropertyType.PR_ONNOTIFY)
    ];
    private static bool NonVisual(SceneObject o) => o.Kind is SceneObjectKind.Sound or SceneObjectKind.Timer || (int)o.Kind is 7 or 26;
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
        var m = Mapper; var scene = Clone(template);
        m.Set(scene, "Width", Width); m.Set(scene, "Height", Height);
        var originals = NativeComponents(template).Where(r => r.Fields.Any(f => f.Name == "Type"))
            .GroupBy(r => r.Text("Name"), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        SaveRecord Capture(SceneObject item)
        {
            var r = originals.TryGetValue(item.Name, out var old) && (old.Get<byte>("Type") & 0x7f) == (int)item.Kind
                ? Clone(old) : SaveDataCodec.CreateComponent((byte)item.Kind, version);
            m.Set(r, "Name", item.Name);
            foreach (var (field, property) in NativeProperties)
                if (item.Properties.ContainsKey(property)) m.Set(r, field, item.Get(property));
            if (item.Kind == SceneObjectKind.Timer)
            {
                m.Set(r, "Script", item.Get(PropertyType.PR_ONNOTIFY)); m.Set(r, "Interval", item.Get(PropertyType.PR_DELAY));
            }
            if (item.Kind == SceneObjectKind.Sound)
            {
                m.Set(r, "Index", (int)Audio.GetPlayback(item.Name).PositionMs);
                m.Set(r, "PlayState", Audio.GetPlayback(item.Name).Playing);
            }
            if (r.Fields.Any(f => f.Name == "Children"))
                r["Children"].Value = Scene.Children(item.Name).Where(o => !NonVisual(o)).Select(Capture).ToList();
            if (item.Kind == SceneObjectKind.Menu)
            {
                // The native length is derived from Text, not from a separate count field.
                var length = EventGlyph.SplitParameters(r.Text("Text")).Count;
                var index = r.Fields.FindIndex(f => f.Name == "ItemFlags");
                r.Fields[index] = new("ItemFlags", SaveStorage.FixedBytes, new byte[length], length);
            }
            if (item.Kind == SceneObjectKind.PreviewMenu)
            {
                r["EnabledItems"].Value = item.MenuItems.Select(i => (byte)(i.Enabled ? 1 : 0)).ToArray();
                r["VisibleItems"].Value = item.MenuItems.Select(i => (byte)(i.Visible ? 1 : 0)).ToArray();
                r["CheckedItems"].Value = item.MenuItems.Select(i => (byte)(i.Checked ? 1 : 0)).ToArray();
            }
            if (item.TextPlayback is { } text) m.Set(r, "PageIndex", text.PageIndex);
            return r;
        }
        scene.Record("Base0")["Children"].Value = Scene.Children("").Where(o => !NonVisual(o)).Select(Capture).ToList();
        scene.Record("Base1")["Children"].Value = Scene.Children(SceneGraph.BackSurface).Where(o => !NonVisual(o)).Select(Capture).ToList();
        scene["NonVisualComponents"].Value = Scene.Objects.Where(o => NonVisual(o) || o.Parent.Length > 0 && o.Parent != SceneGraph.BackSurface && Scene.Find(o.Parent) is null)
            .OrderBy(o => o.Order).Select(Capture).ToList();
        scene["PendingEvents"].Value = events.Select(e => m.Record("Event", m.S("Script", e.Script), m.S("Sender", e.Sender),
            new("EventType", SaveStorage.Byte, checked((byte)e.Kind)), I("CallDepth", StackDepth), L("Parameters", m.StringList(e.Parameters)))).ToList();
        m.Set(scene, "FocusedComponent", systemValues.GetValueOrDefault("@ActiveCompo", LmValue.Empty));
        return scene;
    }
    private void RestoreScene(SaveRecord scene, VmSaveSupplement? extra, Dictionary<string, TextPlayback>? texts)
    {
        var records = new List<(SaveRecord Record, string Parent)>();
        void Walk(SaveRecord r, string parent)
        {
            records.Add((r, parent));
            if (r.Fields.FirstOrDefault(f => f.Name == "Children")?.Value is List<SaveRecord> children)
                foreach (var child in children) Walk(child, r.Text("Name"));
        }
        foreach (var r in scene.Record("Base0").Records("Children")) Walk(r, "");
        foreach (var r in scene.Record("Base1").Records("Children")) Walk(r, SceneGraph.BackSurface);
        foreach (var r in scene.Records("NonVisualComponents")) Walk(r, "\x03");
        var details = extra?.Objects.ToDictionary(o => o.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var (r, parent) in records.OrderBy(p => details?.GetValueOrDefault(p.Record.Text("Name"))?.Order ?? 0))
        {
            var detail = details?.GetValueOrDefault(r.Text("Name"));
            var item = Scene.Create(r.Text("Name"), (SceneObjectKind)(r.Get<byte>("Type") & 0x7f), detail?.Parent ?? parent);
            foreach (var (field, property) in NativeProperties)
                if (r.Fields.FirstOrDefault(f => f.Name == field) is { } value) item.Set(property, Value(value));
            if (item.Kind == SceneObjectKind.Timer)
            {
                item.Set(PropertyType.PR_ONNOTIFY, r.Text("Script")); item.Set(PropertyType.PR_DELAY, r.Get<int>("Interval"));
            }
            if (detail is not null)
            {
                item.RestoreProperties(detail.Properties.ToDictionary(p => p.Key, p => p.Value.Value()));
                Scene.RestoreOrder(item, detail.Order); item.Origin = detail.Origin;
            }
            var properties = item.Properties.ToArray();
            LoadObjectSource(item, item.Get(PropertyType.PR_SOURCE).AsString());
            foreach (var (key, value) in properties) item.Set(key, value);
            if (detail is not null)
            {
                item.MenuItems.Clear();
                item.MenuItems.AddRange(detail.Menu.Select(i => new MenuItem(i.Name, i.Group) { Enabled = i.Enabled, Visible = i.Visible, Selected = i.Selected, Checked = i.Checked }));
                item.TextPlayback = texts?.GetValueOrDefault(item.Name);
                item.NextTimerTick = Now + detail.TimerRemaining; item.MediaWasPlaying = detail.MediaWasPlaying;
                item.SuspendedAt = detail.Suspended ? Now : null;
                if (detail.Audio is { } audio)
                {
                    Audio.SetVolume(item.Name, item.Get(PropertyType.PR_VOLUME).AsFloat() / 1000, item.Get(PropertyType.PR_BALANCE).AsFloat() / 10000);
                    Audio.SetRepeat(item.Name, item.Get(PropertyType.PR_REPEAT).AsBool(), audio.RepeatPositionMs);
                    if (audio.Playing) Audio.Play(item.Name, item.Get(PropertyType.PR_REPEAT).AsBool(), Now);
                    Audio.Seek(item.Name, audio.PositionMs, Now);
                    Audio.SetPaused(item.Name, audio.Paused || detail.Suspended, Now);
                }
            }
            else
            {
                item.NextTimerTick = Now + item.Get(PropertyType.PR_DELAY).AsInt();
                if (item.Kind == SceneObjectKind.Menu) item.MenuItems.AddRange(EventGlyph.SplitParameters(item.Get(PropertyType.PR_TEXT).AsString()).Select(n => new MenuItem(n)));
            }
        }
        foreach (var item in Scene.Objects)
            if (Scene.InCabinet(item)) item.SuspendedAt = Now;
    }
}
