using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace LiveMaker.Core.Localization;

/// <summary>The exchange schema is exactly VNTextPatch.Shared/Scripts/JsonScript.cs Entry.</summary>
public sealed record VnttEntry
{
    public string? Name { get; init; }
    public List<string>? Names { get; init; }
    public required string Message { get; init; }

    // Plain strings may be CRLF-delimited data. TpWord pages have their own LF/Return codec.
    public static string RestoreLineEndings(string original, string translation)
    {
        if (!translation.Contains('\n', StringComparison.Ordinal) || translation.Contains('\r', StringComparison.Ordinal) || !original.Contains("\r\n", StringComparison.Ordinal)) return translation;
        for (int i = 0; i < original.Length; i++)
        {
            if (original[i] == '\n') return translation;
            if (original[i] != '\r') continue;
            if (++i == original.Length || original[i] != '\n') return translation;
        }
        return translation.Replace("\n", "\r\n", StringComparison.Ordinal);
    }
}

public sealed record TranslationAnchor
{
    public required string Script { get; init; }
    public required string Kind { get; init; }
    public int CommandIndex { get; init; } = -1;
    public uint LineNumber { get; init; }
    public int PageIndex { get; init; } = -1;
    public string Slot { get; init; } = "";
    public required string OriginalHash { get; init; }
    public List<string> NameKeys { get; init; } = [];
    public List<string> OriginalNames { get; init; } = [];
}

public sealed class TranslationMetadata
{
    [JsonRequired] public int Version { get; init; } = 1;
    public required string Script { get; init; }
    public List<TranslationAnchor> Entries { get; init; } = [];
}

public sealed record TranslationCatalog(List<VnttEntry> Entries, TranslationMetadata Metadata);

public sealed class TranslationManifest
{
    [JsonRequired] public int Version { get; init; } = 1;
    public required string Language { get; init; }
    public required string DisplayName { get; init; }
    public List<string> Fonts { get; init; } = [];
    public string NameTablePath { get; set; } = NameTable.DefaultPath;
    public string? WindowTitle { get; set; }
    public List<TranslationSplash>? Splash { get; init; }
}

public sealed record TranslationSplash(string Image, int DurationMs = 3000)
{
    public int DurationMs { get; } = Math.Clamp(DurationMs, 500, 30000);
}

public sealed record LocalizationDiagnostic(string Code, string Script, int? Entry, string Message);
public sealed record TextResource(string Path, string Kind, List<string>? Fields = null);

public sealed class LocalizationReport
{
    public int Scripts { get; set; }
    public int TextPages { get; set; }
    public int PagesWithoutPlaceholders { get; set; }
    public int NamedPages { get; set; }
    public int MultipleNamePages { get; set; }
    public int PagesWithStyleMarkers { get; set; }
    public int PagesWithMultipleDecorators { get; set; }
    public int PagesWithRuby { get; set; }
    public int CinemaSegments { get; set; }
    public int Accepted { get; set; }
    public int Changed { get; set; }
    public int Rejected { get; set; }
    public Dictionary<string, int> NameKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> FoundNameKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> NameCrossChecks { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> PropertyKinds { get; } = new(StringComparer.Ordinal);
    public List<TextResource> Resources { get; } = [];
    public List<LocalizationDiagnostic> Diagnostics { get; } = [];
    public Dictionary<string, int> LiteralRoles { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> VariableNameKinds { get; } = new(StringComparer.Ordinal);
    public int SkippedTemporaryDeclarations { get; set; }
    public Dictionary<string, int> LiteralHits { get; } = new(StringComparer.Ordinal);
    public List<LiteralRejection> LiteralRejections { get; } = [];
    internal HashSet<string> AuditedLiteralScripts { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<string> ComparedLiterals { get; } = new(StringComparer.Ordinal);

    internal void Warn(string code, string script, int? entry, string message) => Diagnostics.Add(new(code, script, entry, message));
    internal static void Count(Dictionary<string, int> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;
}

public static class LocalizationJson
{
    public static LocalizationJsonContext Context { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    });

    public static void Write<T>(string path, T value, JsonTypeInfo<T> type)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(value, type));
    }

    public static T Read<T>(string path, JsonTypeInfo<T> type) => JsonSerializer.Deserialize(File.ReadAllBytes(path), type)
        ?? throw new InvalidDataException($"Null JSON document: {path}");
}

[JsonSerializable(typeof(List<VnttEntry>))]
[JsonSerializable(typeof(TranslationMetadata))]
[JsonSerializable(typeof(LiteralMetadata))]
[JsonSerializable(typeof(VariableNameMetadata))]
[JsonSerializable(typeof(TranslationManifest))]
[JsonSerializable(typeof(LocalizationReport))]
public partial class LocalizationJsonContext : JsonSerializerContext;
