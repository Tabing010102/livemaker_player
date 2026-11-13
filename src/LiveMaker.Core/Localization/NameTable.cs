using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Localization;

/// <summary>Preserves all TSV columns and unreferenced rows; values keep their literal trailing backslash-n.</summary>
public sealed class NameTable
{
    public const string DefaultPath = "グラフィック/名前/名前.TXT";
    private readonly List<string[]> rows = [];
    private readonly Dictionary<string, int> keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly string[] headers;
    private readonly int imageColumn;
    private readonly int textColumn;

    private NameTable(string text, string path)
    {
        Path = path;
        using var reader = new StringReader(text);
        headers = reader.ReadLine()?.Split('\t') ?? [];
        imageColumn = Array.IndexOf(headers, "画像");
        textColumn = Array.IndexOf(headers, "文字列");
        if (imageColumn < 0 || textColumn < 0) throw new InvalidDataException("Name TSV must have 画像 and 文字列 columns.");
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            var cells = line.Split('\t');
            if (cells.Length != headers.Length) throw new InvalidDataException("Name TSV row has the wrong column count.");
            if (!keys.TryAdd(NormalizeKey(cells[imageColumn]), rows.Count)) throw new InvalidDataException("Duplicate name TSV key.");
            rows.Add(cells);
        }
    }

    public string Path { get; }
    public int Count => rows.Count;
    public IEnumerable<(string Image, string Name)> Items => rows.Select(row => (row[imageColumn], StripNewline(row[textColumn])));
    public static NameTable Parse(string text, string path = DefaultPath) => new(text, path);

    public static NameTable? Load(ISurveyFileSource source, Encoding encoding, string path = DefaultPath)
    {
        using var stream = source.TryOpenResource(path);
        return stream is null ? null : Parse(new LmEncoding(encoding).ReadText(stream, leaveOpen: true), path);
    }

    public string? Resolve(string key) => keys.TryGetValue(NormalizeKey(key), out var row) ? StripNewline(rows[row][textColumn]) : null;
    public static string FallbackName(string key)
    {
        var name = key.Replace('\\', '/').Split('/')[^1];
        return name.EndsWith(".gal", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    public string Translate(IReadOnlyDictionary<string, string> names)
    {
        var output = new StringBuilder().AppendJoin('\t', headers).Append("\r\n");
        foreach (var row in rows)
        {
            var cells = (string[])row.Clone();
            var original = StripNewline(cells[textColumn]);
            if (names.TryGetValue(original, out var translated))
            {
                if (translated.AsSpan().ContainsAny('\t', '\r', '\n')) throw new InvalidDataException("A translated name cannot contain TSV delimiters.");
                cells[textColumn] = translated + (cells[textColumn].EndsWith("\\n", StringComparison.Ordinal) ? "\\n" : "");
            }
            output.AppendJoin('\t', cells).Append("\r\n");
        }
        return output.ToString();
    }

    private static string NormalizeKey(string key)
    {
        var normalized = GamePath.Normalize(key);
        return normalized.EndsWith(".gal", StringComparison.OrdinalIgnoreCase) ? normalized[..^4] : normalized;
    }

    private static string StripNewline(string value) => value.EndsWith("\\n", StringComparison.Ordinal) ? value[..^2] : value;
}

public sealed class NameTranslationMap
{
    private readonly Dictionary<string, HashSet<string>> values = new(StringComparer.Ordinal);

    public void Add(string original, string translated)
    {
        if (!values.TryGetValue(original, out var translations)) values.Add(original, translations = new(StringComparer.Ordinal));
        translations.Add(translated);
    }

    public IReadOnlyDictionary<string, string> Resolve(LocalizationReport report)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, translations) in values)
        {
            if (translations.Count == 1) result.Add(name, translations.Single());
            else report.Warn("name-conflict", "", null, $"{name}: {string.Join(" | ", translations.Order(StringComparer.Ordinal))}");
        }
        return result;
    }
}
