using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private static bool IsEmissionExpression(PropertyType p) => p is PropertyType.PR_DELAY or PropertyType.PR_APPEARX or PropertyType.PR_APPEARY;
    private void InitializeVisual(SceneObject item)
    {
        if (item.Visual is not null || item.Kind is not (SceneObjectKind.Particle or SceneObjectKind.Fire or SceneObjectKind.Wave or SceneObjectKind.MapImage)
            && item.Get(PropertyType.PR_BLURSPAN).AsInt() <= 0) return;
        var visual = item.Visual = new(Expressions.Functions.RandomState ^ unchecked((uint)item.Order * 2654435761U), Now);
        if (item.Kind == SceneObjectKind.Particle) visual.Particles = new(visual.Seed);
        if (item.Kind == SceneObjectKind.Fire) visual.Fire = new(visual.Seed);
    }
    private void SetVisualProperty(SceneObject item, PropertyType property, LmValue value)
    {
        InitializeVisual(item);
        if (item.Kind == SceneObjectKind.MapImage && property == PropertyType.PR_MAPSOURCE) LoadImageMap(item);
        if (item.Visual is not { } visual) return;
        if (IsEmissionExpression(property)) visual.Expressions.Remove(property);
        if (property == PropertyType.PR_SOURCE)
        { visual.ParticleMotionSource = null; if (visual.Particles is not null) { visual.Particles = new(visual.Seed); visual.ElapsedMs = 0; visual.Initialized = false; } }
        if (property is PropertyType.PR_PAUSED or PropertyType.PR_ANIPAUSED) visual.LastUpdate = Now;
        if (property == PropertyType.PR_POWER && item.Kind == SceneObjectKind.Fire) item.Set(property, Math.Clamp(value.AsInt(), 0, 255));
    }
    private void UpdateVisual(SceneObject item)
    {
        InitializeVisual(item);
        if (item.Visual is not { } v) return;
        long delta = Math.Max(0, Now - v.LastUpdate); v.LastUpdate = Now;
        if (CinemaPaused(item)) return;
        if (!v.Initialized)
        {
            v.Initialized = true;
            if (item.Kind == SceneObjectKind.Particle) v.ElapsedMs = Math.Max(0, item.Get(PropertyType.PR_INDEX).AsInt());
        }
        v.ElapsedMs += delta;
        int N(PropertyType p) => item.Get(p).AsInt();
        if (v.Particles is { } particles)
        {
            var parameters = new ParticleParameters(N(PropertyType.PR_WIDTH), N(PropertyType.PR_HEIGHT), (ParticleMotion)N(PropertyType.PR_PARTMOTION),
                item.Get(PropertyType.PR_PARAM).AsFloat(), item.Get(PropertyType.PR_PARAM2).AsFloat(), item.Get(PropertyType.PR_PARAM3).AsFloat(),
                N(PropertyType.PR_DURATION), Math.Max(1, N(PropertyType.PR_ORIGWIDTH)), Math.Max(1, N(PropertyType.PR_ORIGHEIGHT)),
                N(PropertyType.PR_COUNT) > 1 && v.ParticleMotionSource is null ? VisualFrameDurations(item.Get(PropertyType.PR_SOURCE).AsString()).Sum(d => (long)d) : 0);
            LmValue Value(PropertyType p) => v.Expressions.TryGetValue(p, out var expression) ? Expressions.Evaluator.Evaluate(expression) : item.Get(p);
            particles.Advance(v.ElapsedMs, parameters, () =>
            {
                int delay = Value(PropertyType.PR_DELAY).AsInt();
                return new(delay, Value(PropertyType.PR_APPEARX).AsFloat(), Value(PropertyType.PR_APPEARY).AsFloat());
            });
            if (particles.Drained(parameters)) { Scene.Delete(item.Name); return; }
        }
        v.Fire?.Advance(v.ElapsedMs, N(PropertyType.PR_ORIGWIDTH), N(PropertyType.PR_ORIGHEIGHT), N(PropertyType.PR_POWER));
        if (item.Kind == SceneObjectKind.MapImage)
        {
            var durations = VisualFrameDurations(item.Get(PropertyType.PR_SOURCE).AsString());
            long position = v.ElapsedMs % Math.Max(1, durations.Sum(d => (long)d));
            int frame = 0;
            while (frame < durations.Length - 1 && position >= durations[frame]) position -= durations[frame++];
            item.Set(PropertyType.PR_INDEX, frame);
        }
        if (N(PropertyType.PR_BLURSPAN) > 0 && N(PropertyType.PR_BLURDELAY) > 0
            && (v.Trail.Count == 0 || v.ElapsedMs - v.Trail[^1].AtMs >= N(PropertyType.PR_BLURSPAN)))
        {
            v.Trail.Add(new(v.ElapsedMs, N(PropertyType.PR_LEFT), N(PropertyType.PR_TOP), item.Get(PropertyType.PR_FLOATZOOMX).AsFloat(),
                item.Get(PropertyType.PR_FLOATZOOMY).AsFloat(), item.Get(PropertyType.PR_FLOATANGLE).AsFloat(), N(PropertyType.PR_ALPHA), N(PropertyType.PR_INDEX)));
            v.Trail.RemoveAll(s => v.ElapsedMs - s.AtMs >= N(PropertyType.PR_BLURDELAY));
            if (v.Trail.Count > 128) v.Trail.RemoveRange(0, v.Trail.Count - 128);
        }
    }
    private void LoadImageMap(SceneObject item)
    {
        string path = item.Get(PropertyType.PR_MAPSOURCE).AsString();
        item.ImageMap = null; item.MenuItems.Clear(); item.Control.ActiveIndex = -1;
        if (path.Length == 0) return;
        if (Files?.Exists(path) != true) { ReportMissingResource(path); return; }
        item.ImageMap = ImageMap.Read(Files.ReadAllBytes(path), Expressions.Encoding.GameEncoding);
        item.MenuItems.AddRange(item.ImageMap.Regions.Select((r, i) => new MenuItem(r.Name, originalIndex: i)));
    }
    private int[] VisualFrameDurations(string source)
    {
        CheckMediaRevisions();
        if (controlFrameDurations.TryGetValue(source, out var durations)) return durations;
        if (MediaFrameInfoProvider?.Invoke(source) is { } supplied)
        {
            durations = supplied.DelaysMs.Count == supplied.Count ? supplied.DelaysMs.ToArray() : Enumerable.Repeat(100, supplied.Count).ToArray();
            controlFrameDurations[source] = durations; return durations;
        }
        durations = [1];
        if (source.Length > 0 && Files?.Exists(source) == true)
        {
            var bytes = Files.ReadAllBytes(source);
            if (bytes.AsSpan().StartsWith("Gale"u8)) durations = LiveMaker.Core.Formats.Gal.GalDecoder.ReadMetadata(bytes, Expressions.Encoding.GameEncoding)
                .Frames.Select(f => Math.Max(1, f.DelayMilliseconds)).ToArray();
        }
        controlFrameDurations[source] = durations; return durations;
    }
    public int VisualFrameIndex(string source, long elapsedMs)
    {
        var durations = VisualFrameDurations(source);
        long time = Math.Max(0, elapsedMs) % Math.Max(1, durations.Sum(d => (long)d));
        for (int i = 0; i < durations.Length; i++) { time -= durations[i]; if (time < 0) return i; }
        return 0;
    }
    public Cinema.CinemaTimeline? ParticleMotionTimeline(string source)
    {
        if (!source.EndsWith(".lmt", StringComparison.OrdinalIgnoreCase)) return null;
        if (cinemaTimelines.TryGetValue(source, out var timeline)) return timeline;
        if (Files?.Exists(source) != true) { ReportMissingResource(source); return null; }
        timeline = new(LiveMaker.Core.Formats.Lmt.LmtReader.Read(Files.ReadAllBytes(source), Expressions.Encoding.GameEncoding),
            path => CinemaImageMetadata(SceneCinema.ResolveResource(source, path)));
        cinemaTimelines[source] = timeline; return timeline;
    }
}
