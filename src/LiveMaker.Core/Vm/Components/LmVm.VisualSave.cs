using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using System.Text;

namespace LiveMaker.Core.Vm;

internal sealed record SavedVisual(uint Seed, long ElapsedMs, SavedParticles? Particles, SavedFire? Fire,
    Dictionary<PropertyType, byte[]> Expressions, VisualTrailSample[] Trail, bool Initialized = true);

public sealed partial class LmVm
{
    private static SavedImageAnimation? CaptureImageAnimation(ImageAnimationState? animation) => animation is null ? null
        : new(animation.Source, animation.ElapsedMs, animation.Frame, animation.Finished, animation.EndRaised,
            animation.RepeatDelayMs, animation.RepeatDelayEvaluated,
            animation.DelayExpression is { } expression ? ParserBytes(expression) : null);
    private void RestoreImageAnimation(SceneObject item, SavedImageAnimation? saved)
    {
        if (item.ImageAnimation is not { } animation || saved is null || !string.Equals(animation.Source, saved.Source, StringComparison.OrdinalIgnoreCase)) return;
        animation.ElapsedMs = Math.Max(0, saved.ElapsedMs); animation.LastUpdate = Now; animation.Frame = saved.Frame;
        animation.Finished = saved.Finished; animation.EndRaised = saved.EndRaised;
        animation.RepeatDelayMs = Math.Max(0, saved.RepeatDelayMs); animation.RepeatDelayEvaluated = saved.RepeatDelayEvaluated;
        animation.DelayExpression = saved.DelayExpression is { Length: > 0 } bytes ? LiveParser.Read(new(bytes, Encoding.UTF8)) : animation.DelayExpression;
        item.ImageDelayExpression = animation.DelayExpression;
        item.Set(PropertyType.PR_INDEX, Math.Clamp(saved.Frame, 0, Math.Max(0, item.Get(PropertyType.PR_COUNT).AsInt() - 1)));
    }
    private static SavedVisual? CaptureVisual(SceneVisual? v) => v is null ? null : new(v.Seed, v.ElapsedMs,
        v.Particles?.Capture(), v.Fire?.Capture(), v.Expressions.ToDictionary(p => p.Key, p => ParserBytes(p.Value)), v.Trail.ToArray(), v.Initialized);
    private static byte[] ParserBytes(LiveParser parser)
    {
        using var stream = new MemoryStream(); using var writer = new LsbBinaryWriter(stream, true);
        parser.Write(writer); return stream.ToArray();
    }
    private void RestoreVisual(SceneObject item, SaveRecord native, SavedVisual? saved)
    {
        InitializeVisual(item);
        if (item.Kind == SceneObjectKind.MapImage)
        {
            var entries = item.MenuItems.ToArray(); int active = item.Control.ActiveIndex;
            LoadImageMap(item);
            if (entries.Length == item.MenuItems.Count) { item.MenuItems.Clear(); item.MenuItems.AddRange(entries); }
            item.Control.ActiveIndex = active;
        }
        if (saved is null)
        {
            if (item.Visual is { } visual && item.Kind == SceneObjectKind.Particle)
                foreach (var (field, prop) in ParticleParserFields)
                    if (native.Fields.FirstOrDefault(f => f.Name == field)?.Value is LiveParser { Operations.Count: > 0 } parser) visual.Expressions[prop] = parser;
            return;
        }
        var motion = item.Visual?.ParticleMotionSource;
        var v = item.Visual = new(saved.Seed, Now) { ElapsedMs = saved.ElapsedMs, Initialized = saved.Initialized, ParticleMotionSource = motion };
        if (saved.Particles is { } particles) { v.Particles = new(v.Seed); v.Particles.Restore(particles); }
        if (saved.Fire is { } fire) { v.Fire = new(v.Seed); v.Fire.Restore(fire); }
        foreach (var (key, bytes) in saved.Expressions) v.Expressions[key] = LiveParser.Read(new(bytes, Encoding.UTF8));
        v.Trail.AddRange(saved.Trail);
    }
    private static readonly (string Field, PropertyType Property)[] ParticleParserFields =
        [("Expression_0C4", PropertyType.PR_APPEARX), ("Expression_0C8", PropertyType.PR_APPEARY), ("Expression_0CC", PropertyType.PR_DELAY)];
    private static void CaptureNativeVisual(SceneObject item, SaveRecord record)
    {
        if (item.Kind != SceneObjectKind.Particle || item.Visual is not { } v) return;
        foreach (var (field, property) in ParticleParserFields)
            if (v.Expressions.TryGetValue(property, out var expression)) record[field].Value = expression;
    }
    private static IEnumerable<(string Field, PropertyType Property)> NativeVisualProperties(SceneObjectKind kind) => kind switch
    {
        SceneObjectKind.Particle => [("Native_0E0", PropertyType.PR_PARTMOTION), ("Native_0E8", PropertyType.PR_PARAM),
            ("Native_0F2", PropertyType.PR_PARAM2), ("Native_0FC", PropertyType.PR_PARAM3), ("Native_108", PropertyType.PR_ALPHA),
            ("Native_114", PropertyType.PR_INDEX), ("Native_118", PropertyType.PR_ONIDLE), ("Native_11C", PropertyType.PR_ANIPAUSED), ("Native_120", PropertyType.PR_DURATION)],
        SceneObjectKind.Fire => [("Native_404", PropertyType.PR_POWER), ("Native_0C4", PropertyType.PR_ORIGWIDTH),
            ("Native_0C8", PropertyType.PR_ORIGHEIGHT), ("Native_60C", PropertyType.PR_ONIDLE), ("Native_610", PropertyType.PR_ANIPAUSED)],
        SceneObjectKind.Wave => [("Native_0C4", PropertyType.PR_AMP), ("Native_0C8", PropertyType.PR_WAVELEN),
            ("Native_0D4", PropertyType.PR_DELAY), ("Native_0D8", PropertyType.PR_ONIDLE), ("Native_0DC", PropertyType.PR_ANIPAUSED)],
        SceneObjectKind.MapImage => [("Native_354", PropertyType.PR_MAPSOURCE), ("InImage", PropertyType.PR_HOVERSOURCE),
            ("Native_0E0", PropertyType.PR_ONMAPIN), ("Native_0E4", PropertyType.PR_ONMAPOUT), ("Native_0DC", PropertyType.PR_AUTOSCRAP),
            ("Native_0DD", PropertyType.PR_RCLICKSCRAP), ("Native_0E8", PropertyType.PR_ONSELECT), ("Native_10C", PropertyType.PR_ONIDLE)],
        SceneObjectKind.Memo => [("FontSize", PropertyType.PR_FONTHEIGHT), ("FontStyle", PropertyType.PR_FONTSTYLE),
            ("FontColor", PropertyType.PR_FONTCOLOR), ("Native_0C4", PropertyType.PR_ONNOTIFY), ("Native_2A4", PropertyType.PR_IMEMODE)],
        _ => []
    };
}
