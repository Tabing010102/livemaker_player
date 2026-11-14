using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;

namespace LiveMaker.Core.Vm;

public sealed record CoverageDimension(Dictionary<string, long> Available, Dictionary<string, long> Executed,
    string[] Missing, string[] OutsideSurvey)
{
    public int Covered => Available.Count - Missing.Length;
    public int Total => Available.Count;
}
public sealed record CoverageHotspot(ScriptLocation Location, long Count);
public sealed record VmCoverageReport(CoverageDimension Commands, CoverageDimension CompiledFunctions,
    CoverageDimension SourceFunctions, CoverageDimension TextEvents, CoverageDimension Scripts, CoverageDimension PageSegments,
    Dictionary<string, long> ObjectEvents, CoverageHotspot[] HotInstructions, CoverageHotspot[] WaitFrames,
    long Updates, long TextCacheHits, long TextParses)
{
    public Dictionary<string, string[]> MissingCommandSites { get; init; } = [];
    public Dictionary<string, string[]> MissingFunctionSites { get; init; } = [];
}

/// <summary>Opt-in execution counters; observing a script never counts as executing it.</summary>
public sealed class VmCoverage
{
    private readonly Dictionary<string, long> commands = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> compiled = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> source = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> textEvents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> objectEvents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> scripts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> pages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ScriptLocation, long> instructions = [];
    private readonly Dictionary<ScriptLocation, long> waits = [];
    private readonly Dictionary<TpWord, IReadOnlyList<TextPageSegment>> segments = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<CommandType, string> CommandNames = Enum.GetValues<CommandType>().ToDictionary(v => v, v => v.ToString());
    private static readonly Dictionary<CalcFunction, string> FunctionNames = Enum.GetValues<CalcFunction>().ToDictionary(v => v, v => v.ToString());
    public long Updates { get; internal set; }
    public CoverageCounts Counts => new(commands.Count, compiled.Count, source.Count, textEvents.Count, scripts.Count, pages.Count);
    public void MergeFrom(VmCoverage other)
    {
        foreach (var (target, input) in new[] { (commands, other.commands), (compiled, other.compiled), (source, other.source),
            (textEvents, other.textEvents), (objectEvents, other.objectEvents), (scripts, other.scripts), (pages, other.pages) })
            foreach (var (key, count) in input) target[key] = target.GetValueOrDefault(key) + count;
        foreach (var (key, count) in other.instructions) instructions[key] = instructions.GetValueOrDefault(key) + count;
        foreach (var (key, count) in other.waits) waits[key] = waits.GetValueOrDefault(key) + count;
        Updates += other.Updates;
    }
    internal void Command(ScriptLocation location, CommandType type)
    {
        Add(commands, CommandNames[type]); Add(scripts, location.Script);
        instructions[location] = instructions.GetValueOrDefault(location) + 1;
    }
    internal void Function(CalcFunction function, bool fromSource) => Add(fromSource ? source : compiled, FunctionNames.GetValueOrDefault(function) ?? function.ToString());
    internal void Dispatch(PropertyType kind, IReadOnlyList<string> parameters)
    {
        Add(objectEvents, kind.ToString());
        if (kind == PropertyType.PR_ONNOTIFY && parameters.Count > 0 && parameters[0].Length > 0) Add(textEvents, parameters[0]);
    }
    internal void FallbackEvent(string name) { if (name.Length > 0) Add(textEvents, name); }
    internal void Wait(ScriptLocation location) => waits[location] = waits.GetValueOrDefault(location) + 1;
    internal void Page(TextPlayback playback)
    {
        if (!segments.TryGetValue(playback.Text, out var split)) segments[playback.Text] = split = TextPageSegmenter.Split(playback.Text);
        var shown = playback.PlayedGlyphs.Where(p => p.Glyph is CharacterGlyph).Select(p => p.SourceIndex).ToHashSet();
        foreach (var segment in split)
            if (segment.ShouldExport && shown.Any(i => i >= segment.Range.Start && i < segment.Range.End))
                Add(pages, PageKey(playback.Origin.Script, playback.Origin.Instruction, segment.Index));
    }
    public VmCoverageReport Report(IEnumerable<(string Path, LsbScript Script)> corpus, long textCacheHits = 0, long textParses = 0)
    {
        var all = corpus.ToArray(); var survey = GameSurvey.AnalyzeScripts(all);
        var allEvents = new Dictionary<string, long>(survey.PrefixedEvents, StringComparer.Ordinal);
        foreach (var (name, count) in survey.UnprefixedEvents) allEvents[name] = allEvents.GetValueOrDefault(name) + count;
        allEvents.Remove(""); // Empty END is a batching boundary, not a dispatched event.
        var allPages = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, script) in all)
            for (int pc = 0; pc < script.Commands.Count; pc++)
                if (script.Commands[pc].Text is { } text)
                    foreach (var page in TextPageSegmenter.Split(text).Where(p => p.ShouldExport)) allPages[PageKey(path, pc, page.Index)] = 1;
        var result = new VmCoverageReport(Dimension(survey.CommandCounts, commands), Dimension(survey.CompiledFunctions, compiled),
            Dimension(survey.SourceFunctions, source), Dimension(allEvents, textEvents),
            Dimension(all.ToDictionary(s => Canonical(s.Path), s => (long)s.Script.Commands.Count, StringComparer.OrdinalIgnoreCase), scripts),
            Dimension(allPages, pages), Ordered(objectEvents), Hot(instructions), Hot(waits), Updates, textCacheHits, textParses);
        var sites = all.SelectMany(s => s.Script.Commands.Select((c, pc) => (Command: c, Location: new ScriptLocation(s.Path, pc, c.LineNumber).ToString()))).ToArray();
        return result with
        {
            MissingCommandSites = result.Commands.Missing.ToDictionary(n => n, n => sites.Where(s => s.Command.Type.ToString() == n).Select(s => s.Location).Distinct().Take(5).ToArray()),
            MissingFunctionSites = result.CompiledFunctions.Missing.ToDictionary(n => n, n => sites.Where(s => s.Command.Expressions()
                .Any(e => e.Operations.Any(o => o.Operator == OperatorType.Function && o.Function?.ToString() == n))).Select(s => s.Location).Distinct().Take(5).ToArray())
        };
    }
    private static CoverageHotspot[] Hot(Dictionary<ScriptLocation, long> values) => values.OrderByDescending(p => p.Value)
        .ThenBy(p => p.Key.Script, StringComparer.Ordinal).ThenBy(p => p.Key.Instruction).Take(30).Select(p => new CoverageHotspot(p.Key, p.Value)).ToArray();
    private static CoverageDimension Dimension(Dictionary<string, long> all, Dictionary<string, long> hit) => new(Ordered(all), Ordered(hit),
        all.Keys.Except(hit.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray(),
        hit.Keys.Except(all.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray());
    private static Dictionary<string, long> Ordered(Dictionary<string, long> values) => values.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value);
    private static void Add(Dictionary<string, long> values, string key) => values[key] = values.GetValueOrDefault(key) + 1;
    private static string Canonical(string path) => GamePath.ParseReference(path).Path;
    private static string PageKey(string path, int pc, int page) => $"{Canonical(path)}@{pc}:{page}";
}

public sealed record CoverageCounts(int Commands, int CompiledFunctions, int SourceFunctions, int TextEvents, int Scripts, int PageSegments)
{
    public long Score => 100L * Scripts + 10L * PageSegments + 50L * (Commands + CompiledFunctions + SourceFunctions + TextEvents);
}
