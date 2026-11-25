using System.Text.Json.Serialization;
using LiveMaker.Core.Archive;

namespace LiveMaker.Core.Localization;

[JsonConverter(typeof(JsonStringEnumConverter<VariableNameKind>))]
public enum VariableNameKind
{
    [JsonStringEnumMemberName("variable")] Variable,
    [JsonStringEnumMemberName("table")] Table,
    [JsonStringEnumMemberName("field")] Field
}

public sealed record VariableDeclaration(string Source, int? CommandIndex, uint? LineNumber, string Scope, string Type);
public sealed record VariableNameAnchor(VariableNameKind Kind, string? Table, string Original, string OriginalHash, List<VariableDeclaration> Declarations);
public sealed class VariableNameMetadata
{
    public int FormatVersion { get; init; } = 1;
    public required List<VariableNameAnchor> Entries { get; init; }
}

// Variables, tables and per-table fields have separate namespaces. All three VM lookups are ordinal-ignore-case.
internal readonly record struct VariableNameKey(VariableNameKind Kind, string? Table, string Original)
{
    public bool Equals(VariableNameKey other) => Kind == other.Kind && StringComparer.OrdinalIgnoreCase.Equals(Table, other.Table)
        && StringComparer.OrdinalIgnoreCase.Equals(Original, other.Original);
    public override int GetHashCode() => HashCode.Combine(Kind, Table is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(Table), StringComparer.OrdinalIgnoreCase.GetHashCode(Original));
}

/// <summary>Display aliases only. The VM, saves and console continue to address the original identifiers.</summary>
public sealed class VariableNameCatalog
{
    internal const string DataFile = "variables.json", MetaFile = "variables.vntt.meta.json";
    private readonly Dictionary<VariableNameKey, string> translations = [];
    public VariableNameMetadata Metadata { get; }
    public List<VnttEntry> Entries { get; }
    public bool HasRootTranslations { get; }
    public string? Find(VariableNameKind kind, string? table, string original) => translations.GetValueOrDefault(new(kind, table, original));

    internal VariableNameCatalog(VariableNameMetadata metadata, List<VnttEntry> entries, LocalizationReport report)
    {
        if (metadata.FormatVersion != 1 || metadata.Entries is null || entries.Count != metadata.Entries.Count)
            throw new InvalidDataException("Unsupported variable-name metadata or ambiguous ordinal alignment.");
        Metadata = metadata; Entries = entries;
        var seen = new HashSet<VariableNameKey>();
        for (int i = 0; i < entries.Count; i++)
        {
            var a = metadata.Entries[i]; var entry = entries[i];
            if (a is null || string.IsNullOrEmpty(a.Original) || !Enum.IsDefined(a.Kind) || (a.Kind == VariableNameKind.Field ? string.IsNullOrEmpty(a.Table) : a.Table is not null)
                || a.Declarations is not { Count: > 0 } || a.Declarations.Any(d => d is null || string.IsNullOrEmpty(d.Source) || d.Scope is null || d.Type is null)
                || a.OriginalHash != TranslationHash.Text(a.Original) || entry?.Message is null || entry.Name is not null || entry.Names is not null || entry.Message.IndexOfAny(['\t', '\r', '\n']) >= 0)
            { Reject("Invalid name, declaration, original hash or translated name."); continue; }
            var key = new VariableNameKey(a.Kind, a.Table, a.Original);
            if (!seen.Add(key)) { translations.Remove(key); Reject("Duplicate variable-name key; no alias used."); continue; }
            if (entry.Message.Length > 0 && entry.Message != a.Original) translations.Add(key, entry.Message);

            void Reject(string reason) { report.Rejected++; report.Warn("variable-name-rejected", DataFile, i, reason); }
        }
        HasRootTranslations = translations.Keys.Any(k => k.Kind != VariableNameKind.Field);
    }

    internal static VariableNameCatalog? Load(string root, LocalizationReport report)
    {
        var data = GamePath.GetContainedPath(root, DataFile);
        if (!File.Exists(data)) return null;
        return new(LocalizationJson.Read(GamePath.GetContainedPath(root, MetaFile), LocalizationJson.Context.VariableNameMetadata),
            LocalizationJson.Read(data, LocalizationJson.Context.ListVnttEntry), report);
    }
    internal void Write(string root)
    {
        LocalizationJson.Write(GamePath.GetContainedPath(root, DataFile), Entries, LocalizationJson.Context.ListVnttEntry);
        LocalizationJson.Write(GamePath.GetContainedPath(root, MetaFile), Metadata, LocalizationJson.Context.VariableNameMetadata);
    }
}
