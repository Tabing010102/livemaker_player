using LiveMaker.Core.Archive;
using LiveMaker.Core.Cinema;
using LiveMaker.Core.Formats.Lcm;

namespace LiveMaker.Core.Vm;

/// <summary>Per-component timeline state. Resource timelines are immutable and may be shared.</summary>
public sealed class SceneCinema
{
    public SceneCinema(string source, CinemaTimeline timeline, long now)
    {
        Source = source; Timeline = timeline; LastUpdate = now;
        if (timeline.Document.Signature == "LiveMotion") Motion = new(timeline);
        Snapshot = timeline.EvaluateFrame(0);
    }
    public string Source { get; }
    public CinemaTimeline Timeline { get; internal set; }
    public CinemaPlayback Clock { get; } = new();
    public MotionSource? Motion { get; internal set; }
    internal Dictionary<(int Track, CinemaProperty Property), Expressions.LmValue> ClipOverrides { get; } = [];
    public CinemaSnapshot Snapshot { get; internal set; }
    public CinemaEffects? Effects { get; internal set; }
    public MotionSourceState? MotionState { get; internal set; }
    public CinemaPoint Anchor { get; internal set; }
    public long Frame { get; internal set; }
    internal long LastUpdate { get; set; }
    internal bool HasLooped { get; set; }
    internal long SoundCursor { get; set; } = -1;
    internal Dictionary<int, string> Sounds { get; } = [];
    public string ResolveResource(string resource) => ResolveResource(Source, resource);
    internal static string ResolveResource(string owner, string resource)
    {
        if (resource.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || resource.StartsWith("save:", StringComparison.OrdinalIgnoreCase)) return resource;
        var source = owner.Replace('/', '\\');
        int slash = source.LastIndexOf('\\');
        string prefix = slash < 0 ? source[..(source.IndexOf(':', StringComparison.Ordinal) + 1)] : source[..(slash + 1)];
        return GamePath.ParseReference(prefix + resource).Path;
    }
}
