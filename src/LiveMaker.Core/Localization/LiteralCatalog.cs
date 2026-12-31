using System.Text.Json.Serialization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Localization;

public sealed record LiteralPosition(string Script, int CommandIndex, uint LineNumber, string Slot, int OperationIndex, int OperandIndex, string Role)
{
    // Explicit negative exception for faithfully porting a partial legacy translation. Never grants permission to replace.
    public bool? KeepOriginal { get; init; }
}
public sealed record LiteralAnchor(string Original, string OriginalHash, List<LiteralPosition> Occurrences);
public sealed class LiteralMetadata
{
    [JsonRequired] public int Version { get; init; } = 1;
    public required List<LiteralAnchor> Entries { get; init; }
    public List<string> ObjectNames { get; init; } = [];
    public List<string> EventSymbols { get; init; } = [];
}
public sealed record LiteralRejection(string Original, LiteralPosition Position, string Reason);

/// <summary>A single ordinal (case/whitespace sensitive) dictionary across all scripts in the game.</summary>
public sealed class LiteralCatalog
{
    internal const string DataFile = "literals.json", MetaFile = "literals.vntt.meta.json";
    private readonly Dictionary<string, string> messages = new(StringComparer.Ordinal);
    private readonly HashSet<string> objectNames;
    private readonly HashSet<string> eventSymbols;
    private readonly HashSet<string> menuValues;
    private readonly Dictionary<string, string> localComparisons = new(StringComparer.Ordinal);
    private readonly HashSet<(string Original, LiteralPosition Position)> keepOriginal = [];
    public LiteralMetadata Metadata { get; }
    public List<VnttEntry> Entries { get; }
    public bool HasChanges { get; }
    internal LiteralCatalog(LiteralMetadata metadata, List<VnttEntry> entries)
    {
        if (metadata.Version != 1 || metadata.Entries is null || metadata.Entries.Count != entries.Count || metadata.ObjectNames is null || metadata.EventSymbols is null)
            throw new InvalidDataException("Unsupported literal metadata or ambiguous ordinal alignment.");
        for (int i = 0; i < entries.Count; i++)
        {
            var anchor = metadata.Entries[i]; var entry = entries[i];
            if (anchor?.Original is null || anchor.OriginalHash != TranslationHash.Text(anchor.Original) || anchor.Occurrences is null
                || anchor.Occurrences.Any(p => p?.Script is null || p.Slot is null || p.OperationIndex < 0 || p.OperandIndex < 0 || p.CommandIndex < 0 || p.Role is null)
                || entry?.Message is null || entry.Name is not null || entry.Names is not null || !messages.TryAdd(anchor.Original, VnttEntry.RestoreLineEndings(anchor.Original, entry.Message)))
                throw new InvalidDataException($"Invalid or duplicate literal at entry {i}.");
            foreach (var p in anchor.Occurrences.Where(p => p.KeepOriginal == true))
                keepOriginal.Add((anchor.Original, p with { Script = ScriptLocalization.NormalizePath(p.Script).ToUpperInvariant(), KeepOriginal = null }));
            // Only a script-local case token with no independent text/parameter producer qualifies.
            // Otherwise keeping just the comparison could split it from a translated caller.
            if (anchor.Occurrences.FirstOrDefault() is { } first && anchor.Occurrences.All(p => p.Script == first.Script && p.Role is "assign" or "compare"))
                localComparisons.Add(anchor.Original, first.Script);
            if (messages[anchor.Original] != anchor.Original) HasChanges = true;
        }
        Metadata = metadata; Entries = entries; objectNames = metadata.ObjectNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        eventSymbols = metadata.EventSymbols.ToHashSet(StringComparer.Ordinal);
        menuValues = metadata.Entries.Where(a => a.Occurrences.Any(p => p.Role == "menu")).Select(a => a.Original).ToHashSet(StringComparer.Ordinal);
    }

    internal sealed class Builder(LiteralResources resources)
    {
        private readonly SortedDictionary<string, List<LiteralPosition>> occurrences = new(StringComparer.Ordinal);
        private readonly HashSet<string> symbols = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> events = new(StringComparer.Ordinal);
        internal void Add(LsbScript script, string path)
        {
            symbols.UnionWith(LiteralScanner.ObjectNames(script).Where(s => s.Length > 0));
            events.UnionWith(LiteralScanner.EventSymbols(script));
            foreach (var site in LiteralScanner.Scan(script, path, resources))
            {
                if (!site.Role.Allowed()) continue;
                if (!occurrences.TryGetValue(site.Value.Text, out var positions)) occurrences[site.Value.Text] = positions = [];
                positions.Add(site.Position);
            }
        }
        internal LiteralCatalog Build(LocalizationReport report)
        {
            var metadata = new LiteralMetadata { Entries = [], ObjectNames = symbols.Order(StringComparer.Ordinal).ToList(), EventSymbols = events.Order(StringComparer.Ordinal).ToList() };
            foreach (var (original, positions) in occurrences)
            {
                if (symbols.Contains(original) || events.Contains(original)) positions.RemoveAll(p => !ExplicitText(p.Role));
                if (resources.IsScriptStem(original) && !positions.Any(p => p.Role == "menu")) positions.RemoveAll(p => p.Role == "compare");
                if (positions.Count == 0) continue;
                foreach (var p in positions) LocalizationReport.Count(report.LiteralRoles, p.Role);
                metadata.Entries.Add(new(original, TranslationHash.Text(original), positions));
            }
            return new(metadata, metadata.Entries.Select(a => new VnttEntry { Message = a.Original }).ToList());
        }
    }

    internal void Write(TranslationLayout layout)
    {
        LocalizationJson.Write(layout.Data(DataFile), Entries, LocalizationJson.Context.ListVnttEntry);
        LocalizationJson.Write(layout.Meta(MetaFile), Metadata, LocalizationJson.Context.LiteralMetadata);
    }

    internal void InitializeReport(LocalizationReport report)
    {
        foreach (var key in messages.Keys) report.LiteralHits.TryAdd(key, 0);
    }

    // Prepare against original operands, before the independently anchored page/property edits. Never cascade A→B→C.
    internal List<(LsbString Value, string Message)> Prepare(LsbScript script, string path, LiteralResources resources, LocalizationReport report)
        => Replacements(script, path, resources, report).Select(r => (r.Site.Value, r.Message)).ToList();

    /// <summary>Pairs accepted on the original, using the same role and exception checks as Apply. For a
    /// physical override only report pairs whose translated operand is actually present at the approved site.</summary>
    public IEnumerable<(string Original, string Translation)> AppliedPairs(LsbScript script, string path, LiteralResources resources, LsbScript? physicalOverride = null)
    {
        if (!HasChanges) yield break;
        path = ScriptLocalization.NormalizePath(GamePath.ParseReference(path).Path);
        var changes = Replacements(script, path, resources, null);
        if (physicalOverride is null)
        {
            foreach (var (site, message) in changes) yield return (site.Value.Text, message);
            yield break;
        }
        // Translating the operand itself may change its classification (e.g. a filename in the target language).
        var expected = changes.ToDictionary(r => Key(r.Site.Position), r => (Original: r.Site.Value.Text, Translation: r.Message));
        if (expected.Count == 0) yield break;
        foreach (var site in LiteralScanner.Scan(physicalOverride, path, resources))
            if (expected.TryGetValue(Key(site.Position), out var pair) && site.Value.Text == pair.Translation) yield return pair;
        static (int, uint, string, int, int) Key(LiteralPosition p) => (p.CommandIndex, p.LineNumber, p.Slot, p.OperationIndex, p.OperandIndex);
    }

    private IEnumerable<(LiteralSite Site, string Message)> Replacements(LsbScript script, string path, LiteralResources resources, LocalizationReport? report)
    {
        if (report?.LiteralHits.Count == 0) InitializeReport(report);
        bool audit = report?.AuditedLiteralScripts.Add(path) == true;
        var localNames = LiteralScanner.ObjectNames(script).ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string>? localEvents = null;
        var (externalSelectors, tagComparisons) = LiteralScanner.ExternalComparisons(script);
        externalSelectors.RemoveWhere(s => !localComparisons.TryGetValue(s, out var owner) || !ScriptLocalization.SamePath(owner, path));
        var previewKeys = resources.PreviewSelectionKeys(script);
        var filenamePrefixes = LiteralScanner.FilenamePrefixes(script, resources).ToHashSet();
        foreach (var site in LiteralScanner.Scan(script, path, resources))
        {
            string original = site.Value.Text;
            if (!messages.TryGetValue(original, out var message)) continue;
            var role = site.Role;
            if (filenamePrefixes.Contains(site.Value) || role == LiteralRole.Compare && resources.IsScriptStem(original) && !menuValues.Contains(original)) role = LiteralRole.Resource;
            if (role.Allowed() && !ExplicitText(site.Position.Role))
            {
                if (objectNames.Contains(original) || localNames.Contains(original)) role = LiteralRole.ObjectName;
                else if (eventSymbols.Contains(original) || (localEvents ??= LiteralScanner.EventSymbols(script).ToHashSet(StringComparer.Ordinal)).Contains(original)) role = LiteralRole.EventName;
                else if (tagComparisons.Contains(site.Value)) role = LiteralRole.PropertyTag;
                else if (externalSelectors.Contains(original)) role = LiteralRole.ParameterSelector;
                else if (previewKeys.GetValueOrDefault(site.Position.CommandIndex)?.Contains(original) == true) role = LiteralRole.PreviewName;
                else if (original.Contains("\r\n", StringComparison.Ordinal) && original.Split("\r\n", StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } names
                    && names.All(n => objectNames.Contains(n) || localNames.Contains(n))) role = LiteralRole.ObjectName;
            }
            if (!role.Allowed())
            {
                if (audit) report!.LiteralRejections.Add(new(original, site.Position, role.ToString()));
                continue;
            }
            if (keepOriginal.Count != 0 && keepOriginal.Contains((original, site.Position with { Script = path.ToUpperInvariant() })))
            {
                if (audit) report!.LiteralRejections.Add(new(original, site.Position, "KeepOriginal"));
                continue;
            }
            if (audit)
            {
                LocalizationReport.Count(report!.LiteralHits, original);
                if (site.Role == LiteralRole.Compare) report.ComparedLiterals.Add(original);
            }
            if (message != original) yield return (site, message);
        }
    }

    private static bool ExplicitText(string role) => role is "menu" or "property";

    internal void CheckTranslations(NameTable? originalTable, NameTable? targetTable, IReadOnlyDictionary<string, string> generated, LocalizationReport report)
    {
        for (int i = 0; i < Metadata.Entries.Count; i++)
        {
            var source = Metadata.Entries[i].Original; var message = messages[source];
            if (message.Length == 0 || "\t\r\n".Any(c => message.Contains(c, StringComparison.Ordinal) && !source.Contains(c, StringComparison.Ordinal)))
                report.Warn("literal-text", DataFile, i, $"Empty translation or new TAB/CR/LF: {source}");
        }
        if (originalTable is null) return;
        foreach (var (key, original) in originalTable.Items)
        {
            if (!report.ComparedLiterals.Contains(original)) continue;
            string translated = targetTable?.Resolve(key) ?? generated.GetValueOrDefault(original, original);
            if (translated != messages[original]) report.Warn("literal-name", DataFile, null,
                $"Comparison {original}: literal '{messages[original]}' differs from name table '{translated}' ({key}).");
        }
    }
}
