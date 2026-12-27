using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lpm;

namespace LiveMaker.Core.Vm;

public enum SceneObjectKind
{
    Box = 2, Button = 3, Cinema = 4, Edit = 5, Fire = 6, Image = 8, Caption = 9, Memo = 11, Menu = 12, Message = 13, Particle = 14,
    Timer = 15, Movie = 16, Sound = 17, MapImage = 18, Wave = 19, Tile = 20, Slider = 21, Scrollbar = 22, Gauge = 23,
    CgCaption = 24, PreviewMenu = 25, PropMotion = 26, Cabinet = 27
}
public sealed class MenuItem(string name, int group = 0, int originalIndex = -1)
{
    public string Name { get; internal set; } = name;
    public int Group { get; } = group;
    public int OriginalIndex { get; } = originalIndex;
    public bool Enabled { get; set; } = true;
    public bool Visible { get; set; } = true;
    public bool Selected { get; set; }
    public bool Checked { get; set; }
    public bool Settled { get; internal set; }
    public bool Leaving { get; internal set; }
    internal PreviewImagePhase ImagePhase { get; set; }
    public bool PlayingSettleImage => ImagePhase == PreviewImagePhase.Settle;
    internal bool? ChildVisible { get; set; }
    public bool ImageVisible => ChildVisible ?? Visible;
    public ControlAnimation Animation { get; } = new();
}

public sealed class SceneObject
{
    internal SceneObject(string name, SceneObjectKind kind, long order)
    {
        Name = name; Kind = kind; Order = order;
        properties[PropertyType.PR_VISIBLE] = true; properties[PropertyType.PR_ALPHA] = 255;
        properties[PropertyType.PR_ZOOMX] = 256; properties[PropertyType.PR_ZOOMY] = 256;
        properties[PropertyType.PR_FLOATZOOMX] = 1.0; properties[PropertyType.PR_FLOATZOOMY] = 1.0;
        properties[PropertyType.PR_FONTHEIGHT] = 24; properties[PropertyType.PR_TEXTDELAY] = 256;
        properties[PropertyType.PR_VOLUME] = 1000; properties[PropertyType.PR_BRIGHTNESS] = 255;
        properties[PropertyType.PR_CAPMASKLEVEL] = 128;
        if (kind == SceneObjectKind.Message)
        {
            properties[PropertyType.PR_ANTIALIAS] = true; properties[PropertyType.PR_FONTCHANGEABLED] = true;
            properties[PropertyType.PR_FONTBORDERCOLOR] = 0x808080;
        }
        if (kind is SceneObjectKind.Slider or SceneObjectKind.Scrollbar or SceneObjectKind.Gauge)
        {
            properties[PropertyType.PR_MAX] = 100; properties[PropertyType.PR_SMALLCHANGE] = 1;
            properties[PropertyType.PR_LARGECHANGE] = 10;
        }
        if (kind is SceneObjectKind.Menu or SceneObjectKind.Slider or SceneObjectKind.Scrollbar)
            properties[PropertyType.PR_HANDLEKEY] = true;
        if (kind is SceneObjectKind.Button or SceneObjectKind.Edit or SceneObjectKind.Memo)
            properties[PropertyType.PR_HANDLEKEY] = false;
        if (kind is SceneObjectKind.Edit or SceneObjectKind.Memo) properties[PropertyType.PR_IMEMODE] = 3;
        if (kind == SceneObjectKind.Fire) { properties[PropertyType.PR_POWER] = 1; properties[PropertyType.PR_ORIGWIDTH] = 8; properties[PropertyType.PR_ORIGHEIGHT] = 8; }
        if (kind == SceneObjectKind.Wave) { properties[PropertyType.PR_AMP] = 10; properties[PropertyType.PR_WAVELEN] = 200; properties[PropertyType.PR_DELAY] = 2000; }
        if (kind == SceneObjectKind.MapImage) properties[PropertyType.PR_REPEAT] = true;
    }
    private readonly Dictionary<PropertyType, LmValue> properties = [];
    private string name = "";
    internal byte[] NameOrderKey { get; private set; } = [];
    internal byte[] SiblingNameOrderKey { get; set; } = [];
    internal Action? PriorityChanged { get; set; }
    public string Name { get => name; internal set { name = value; NameOrderKey = SceneNameOrder.Key(value); } }
    public SceneObjectKind Kind { get; }
    public long Order { get; internal set; }
    public ScriptLocation? Origin { get; internal set; }
    public string Parent { get; internal set; } = "";
    public IReadOnlyDictionary<PropertyType, LmValue> Properties => properties;
    public long Revision { get; private set; }
    public List<MenuItem> MenuItems { get; } = [];
    public ControlState Control { get; } = new();
    public TextPlayback? TextPlayback { get; internal set; }
    public SceneCinema? Cinema { get; internal set; }
    public SceneVisual? Visual { get; internal set; }
    internal ImageAnimationState? ImageAnimation { get; set; }
    internal LiveParser? ImageDelayExpression { get; set; }
    public ImageMap? ImageMap { get; internal set; }
    public PropertyMotion? PropertyMotion { get; internal set; }
    public LpmDocument? PreviewMenu { get; internal set; }
    internal string[] PreviewChildNames { get; set; } = [];
    public PreviewSelection? PreviewSelection { get; internal set; }
    public long NextTimerTick { get; internal set; }
    public bool MediaWasPlaying { get; internal set; }
    internal bool MidiSound { get; set; }
    public long? SuspendedAt { get; internal set; }
    public LmValue Get(PropertyType property) => property switch
    {
        PropertyType.PR_NAME => Name, PropertyType.PR_PARENT => Parent,
        // TLiveEdit/TLiveMemo override the key getter; their serialized base flag can still be zero.
        PropertyType.PR_HANDLEKEY when Kind is SceneObjectKind.Edit or SceneObjectKind.Memo => true,
        _ => properties.TryGetValue(property, out var value) ? value : PropertyDefaults.Value(property)
    };
    public void Set(PropertyType property, LmValue value)
    {
        if (property == PropertyType.PR_BRIGHTNESS) value = Math.Clamp(value.AsInt(), 0, 255);
        if (!properties.TryGetValue(property, out var previous) || !previous.Equals(value))
        {
            properties[property] = value; Revision++;
            if (property == PropertyType.PR_PRIORITY && previous.AsInt() != value.AsInt()) PriorityChanged?.Invoke();
        }
    }
    internal void RestoreProperties(IReadOnlyDictionary<PropertyType, LmValue> restored)
    {
        properties.Clear(); foreach (var (key, value) in restored) Set(key, value); Revision++;
    }
}

public static class PropertyDefaults
{
    private static readonly LmValue[] Defaults = BuildDefaults();

    // The serialized masks include PR_NONE; expression numeric property constants do not.
    public static PropertyType FromRuntimeId(int id) => (PropertyType)(id + 1);
    public static int ToRuntimeId(PropertyType property) => (int)property - 1;
    public static LmValue Value(PropertyType property) => (uint)property < Defaults.Length ? Defaults[(int)property] : LmValue.Zero;

    private static LmValue[] BuildDefaults()
    {
        var properties = Enum.GetValues<PropertyType>();
        var table = new LmValue[(int)properties.Max() + 1];
        Array.Fill(table, LmValue.Zero);
        foreach (var property in properties)
        {
            string name = property.ToString();
            if (name.StartsWith("PR_ON", StringComparison.Ordinal) || name.Contains("SOURCE", StringComparison.Ordinal)
                || property is PropertyType.PR_NAME or PropertyType.PR_PARENT or PropertyType.PR_TEXT or PropertyType.PR_FONTNAME
                    or PropertyType.PR_TAG or PropertyType.PR_CURSOR or PropertyType.PR_MAPTEXT)
                table[(int)property] = LmValue.Empty;
        }
        return table;
    }
}

public sealed class SceneGraph
{
    public const string FrontSurface = "";
    public const string BackSurface = "\x01";
    private readonly Dictionary<string, SceneObject> objects = new(StringComparer.OrdinalIgnoreCase);
    private long nextOrder;
    internal long NextOrder { get => nextOrder; set => nextOrder = value; }
    public IReadOnlyCollection<SceneObject> Objects => objects.Values;
    public event Action<SceneObject>? Removed;
    public event Action<SceneObject>? Reparented;
    public SceneObject? Find(string name) => objects.GetValueOrDefault(name);
    public SceneObject Create(string name, SceneObjectKind kind, string parent = "")
    {
        MakeNameAvailable(name, kind);
        var item = new SceneObject(name, kind, nextOrder++);
        item.PriorityChanged = () => RefreshSiblingNames(item.Parent);
        objects.Add(name, item); Reparent(item, parent); return item;
    }
    internal void RestoreOrder(SceneObject item, long order) { item.Order = order; nextOrder = Math.Max(nextOrder, order + 1); }
    public void Reparent(SceneObject item, string parent)
    {
        parent = NormalizeRoot(parent);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { item.Name };
        var walk = parent;
        while (Find(walk) is { } ancestor)
        {
            if (!seen.Add(walk)) throw new InvalidOperationException("Scene parent cycle.");
            walk = ancestor.Parent;
        }
        var previous = item.Parent;
        item.Parent = parent;
        if (previous != parent || item.SiblingNameOrderKey.Length == 0) RefreshSiblingNames(parent);
        Reparented?.Invoke(item);
        RemoveEmptyCabinet(previous);
    }
    public bool Delete(string name)
    {
        if (!objects.Remove(name, out var item)) return false;
        foreach (var child in objects.Values.Where(o => string.Equals(o.Parent, name, StringComparison.OrdinalIgnoreCase)).ToArray()) Delete(child.Name);
        Removed?.Invoke(item); RemoveEmptyCabinet(item.Parent); return true;
    }
    public void Rename(SceneObject item, string name)
    {
        if (string.Equals(item.Name, name, StringComparison.Ordinal)) return;
        if (Find(name) != item) MakeNameAvailable(name, item.Kind);
        RenameCore(item, name);
    }
    private void MakeNameAvailable(string name, SceneObjectKind kind)
    {
        if (Find(name) is not { } existing) return;
        if (kind is SceneObjectKind.Timer or SceneObjectKind.Sound or SceneObjectKind.PropMotion or SceneObjectKind.Cabinet)
        { Delete(name); return; }

        // Native visual SetName preserves the old object before evaluating later creation parameters.
        string stem = existing.Name; long suffix = 2;
        for (int i = stem.Length - 1; i > 0; i--)
        {
            if (stem[i] != '_' || !int.TryParse(stem.AsSpan(i + 1), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int number) || number < 2) continue;
            stem = stem[..i]; suffix = number; break;
        }
        string backup;
        do { backup = stem + "_" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture); suffix++; }
        while (objects.ContainsKey(backup));
        RenameCore(existing, backup);
    }
    private void RenameCore(SceneObject item, string name)
    {
        var children = Children(item.Name).ToArray(); objects.Remove(item.Name); item.Name = name; objects[name] = item;
        foreach (var child in children) child.Parent = name;
    }
    public void Clear() { foreach (var name in objects.Keys.ToArray()) Delete(name); }
    private void RemoveEmptyCabinet(string name)
    {
        if (Find(name) is { Kind: SceneObjectKind.Cabinet } && !objects.Values.Any(o => string.Equals(o.Parent, name, StringComparison.OrdinalIgnoreCase))) Delete(name);
    }
    public IEnumerable<SceneObject> Children(string parent) => objects.Values.Where(o => string.Equals(o.Parent, NormalizeRoot(parent), StringComparison.OrdinalIgnoreCase))
        .OrderBy(o => o.Get(PropertyType.PR_PRIORITY).AsInt()).ThenBy(o => o, SceneNameOrder.Objects);
    // Native SetName itself does not sort. Append/reparent and a changed priority sort the
    // parent's whole TList (16C862/16C86F, 16A8FC); preserve the old position until then.
    private void RefreshSiblingNames(string parent)
    {
        foreach (var sibling in objects.Values.Where(o => string.Equals(o.Parent, parent, StringComparison.OrdinalIgnoreCase)))
            sibling.SiblingNameOrderKey = sibling.NameOrderKey;
    }
    public IEnumerable<SceneObject> DrawOrder(string parent = "")
    {
        foreach (var child in Children(parent)) { yield return child; foreach (var nested in DrawOrder(child.Name)) yield return nested; }
    }
    public bool InPrimary(SceneObject item)
    {
        while (Find(item.Parent) is { } parent) item = parent;
        return NormalizeRoot(item.Parent).Length == 0;
    }
    public bool InCabinet(SceneObject item)
    {
        while (true) { if (item.Kind == SceneObjectKind.Cabinet) return true; if (Find(item.Parent) is not { } parent) return false; item = parent; }
    }
    public (int X, int Y) Position(SceneObject item)
    {
        var x = item.Get(PropertyType.PR_LEFT).AsInt() + item.Get(PropertyType.PR_PLUSX).AsInt(); var y = item.Get(PropertyType.PR_TOP).AsInt() + item.Get(PropertyType.PR_PLUSY).AsInt();
        while (Find(item.Parent) is { } parent) { x += parent.Get(PropertyType.PR_LEFT).AsInt() + parent.Get(PropertyType.PR_PLUSX).AsInt(); y += parent.Get(PropertyType.PR_TOP).AsInt() + parent.Get(PropertyType.PR_PLUSY).AsInt(); item = parent; }
        return (x, y);
    }
    public static string NormalizeRoot(string parent) => parent == "FRONTSURFACE" ? FrontSurface : parent is "\x02" or "BACKSURFACE" ? BackSurface : parent;
}
