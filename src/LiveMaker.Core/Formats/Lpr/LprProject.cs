using System.Globalization;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsc;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Formats.Lpr;

/// <summary>Editor project INI. Build history sections are retained but are not active definitions.</summary>
public sealed class LprProject
{
    public Dictionary<string, Dictionary<string, string>> Sections { get; } = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, string> Constants => NamedValues("Const").Where(p => p.Value.Length != 0)
        .ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, string> Tags => NamedValues("Tag");
    public string Get(string section, string key, string fallback = "") => Sections.GetValueOrDefault(section)?.GetValueOrDefault(key) ?? fallback;

    public static LprProject Read(ReadOnlySpan<byte> data, LmEncoding? encoding = null)
    {
        var result = new LprProject();
        Dictionary<string, string>? section = null;
        using var reader = new StringReader((encoding ?? new()).DecodeText(data));
        while (reader.ReadLine() is { } raw)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == ';') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                var name = line[1..^1];
                if (!result.Sections.TryGetValue(name, out section)) result.Sections[name] = section = new(StringComparer.OrdinalIgnoreCase);
            }
            else if (line.IndexOf('=', StringComparison.Ordinal) is var equals && equals >= 0 && section is not null)
                section[line[..equals].Trim()] = line[(equals + 1)..];
            else throw new InvalidDataException($"Invalid LPR line: {line}");
        }
        return result;
    }

    public LpbProject ToProject()
    {
        var compiler = new LscExpressionCompiler(Constants);
        LsbString Text(string text) => LsbString.FromText(text, System.Text.Encoding.UTF8);
        int Number(string key, int fallback = 0) => int.Parse(Get("Setting", key, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
        var project = new LpbProject
        {
            Version = 117, ProjectName = Text(Get("Setting", "Title")),
            Width = Number("ScrSizeX"), Height = Number("ScrSizeY"),
            SecondaryWidth = Number("FullScrSizeX", Number("ScrSizeX")), SecondaryHeight = Number("FullScrSizeY", Number("ScrSizeY")),
            InitialScript = Text(Get("Setting", "StartPage")), ExitScript = Text(Get("Setting", "EndPage")),
            ProjectDirectory = Text(Get("Setting", "Registry")), Unknown3 = unchecked((uint)Number("PassCode")),
            Flag1 = (byte)Number("StatusSaved"), Flag2 = (byte)Number("AppType"),
            AudioFormats = Text(Get("Setting", "IgnoreCheckDiskExts")),
            InsertDiskPrompt = Text(Get("Message", "CHANGEMEDIA")), ExitPrompt = Text(Get("Message", "EXIT"))
        };
        if (project.Width <= 0 || project.Height <= 0 || project.InitialScript.Text.Length == 0)
            throw new InvalidDataException("LPR requires positive ScrSizeX/ScrSizeY and a StartPage.");
        foreach (var pair in IndexedNames("StatusVar"))
        {
            var type = (OperandType)int.Parse(Get("StatusVar", "Type" + pair.Index), CultureInfo.InvariantCulture);
            if (type is < OperandType.Integer or > OperandType.String) throw new InvalidDataException("Invalid LPR status variable type.");
            var value = compiler.EvaluateConstant(Get("StatusVar", "Value" + pair.Index));
            project.SystemSettings.Add(new(Text(pair.Name), LscExpressionCompiler.ToOperand(value.ConvertTo(type))));
        }
        return project;
    }

    private Dictionary<string, string> NamedValues(string section) => IndexedNames(section)
        .ToDictionary(pair => pair.Name, pair => Get(section, "Value" + pair.Index), StringComparer.OrdinalIgnoreCase);

    private IEnumerable<(string Index, string Name)> IndexedNames(string section) => (Sections.GetValueOrDefault(section) ?? [])
        .Where(pair => pair.Key.StartsWith("Name", StringComparison.OrdinalIgnoreCase) && int.TryParse(pair.Key.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out _))
        .OrderBy(pair => int.Parse(pair.Key.AsSpan(4), CultureInfo.InvariantCulture)).Select(pair => (pair.Key[4..], pair.Value));
}
