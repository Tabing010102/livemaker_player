using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Overlay;

internal enum FontDialogAction { Preview, RevertPreview, Commit, Cancel, NextLanguage, Reload, Failed }
internal sealed record FontDialogEvent(int Session, FontDialogAction Action, string? Value = null, int Scale = 100);
internal interface IFontDialog : IDisposable
{
    void Poll() { }
    void Show(FontDialogModel model);
    void Relabel(FontDialogModel model);
    void Raise();
    void Hide();
}

internal sealed record DialogFace(string Family, string Path, string[] FamilyNames);
internal sealed record FontDialogRow(UiText Group, string? Value, string Primary, string Secondary, DialogFace? Face,
    string[] SearchNames, bool Missing = false, bool Symbol = false, bool Header = false);

/// <summary>Only detached strings, numbers and flags cross the STA boundary. A list box item stores an index into Rows.</summary>
internal sealed record FontDialogModel(int Session, bool Chinese, UiText FilterLabel, FontDialogRow[] Rows, int Current,
    string PreviewText, DialogFace? DefaultPreview)
{
    internal int Scale { get; init; } = 100;
    private static readonly string[] Common = ["Microsoft YaHei", "SimHei", "SimSun", "KaiTi", "FangSong", "Microsoft JhengHei",
        "MS Gothic", "MS Mincho", "Yu Gothic", "Meiryo", "Noto Sans CJK SC", "Noto Sans CJK JP", "Source Han Sans SC", "Source Han Serif SC"];
    // Some Windows icon faces expose Unicode PUA code points rather than a Windows symbol cmap.
    private static readonly HashSet<string> IconFamilies = new(StringComparer.OrdinalIgnoreCase)
        { "Wingdings", "Wingdings 2", "Wingdings 3", "Webdings", "Marlett", "Symbol", "Segoe MDL2 Assets", "Segoe Fluent Icons" };
    private sealed record Family(string English, SystemFontFace Regular, string[] Aliases)
    {
        public bool Symbol => Regular.Face.Symbol || IconFamilies.Contains(English);
    }

    internal static FontDialogModel Build(int session, bool chinese, string? language, IEnumerable<SystemFontFace> faces,
        IReadOnlyList<string> package, string? current, string? visiblePage, string? scriptFamily = null)
    {
        var ui = new ConsoleLocale(chinese);
        var (filter, required, sample, gameNameLanguage) = LanguageProfile(language);
        var families = faces.Where(f => f.Face.Names.Count != 0).GroupBy(f => Traditional(f.Face), StringComparer.OrdinalIgnoreCase)
            .Where(g => !g.Key.StartsWith('@')).Select(g => new Family(g.Key,
                g.OrderBy(f => (f.Face.Bold ? 2 : 0) + (f.Face.Italic ? 1 : 0)).ThenBy(f => Math.Abs(f.Face.Weight - 400)).First(),
                g.SelectMany(f => f.Face.Names).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()))
            .OrderBy(f => f.English, StringComparer.OrdinalIgnoreCase).ToArray();
        var names = new Dictionary<string, Family>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in families) names[SearchKey(f.English)] = f;
        foreach (var f in families) foreach (var name in f.Aliases) names.TryAdd(SearchKey(name), f);
        Family? Find(string? name) => name is null ? null : names.GetValueOrDefault(SearchKey(name.TrimStart('@')));
        var rows = new List<FontDialogRow>(); var used = new HashSet<Family>();
        var defaultFont = package.FirstOrDefault(); var packageFamily = Find(defaultFont);
        var chosen = Find(current); int currentIndex = 1;
        AddHeader(UiText.PickerDefault);
        var defaultName = defaultFont is null ? ui[UiText.FontDefaultScript] : ui.Format(UiText.FontDefaultPackage, defaultFont);
        var defaultFace = DrawingFace(packageFamily) ?? (defaultFont is null ? null : new DialogFace(defaultFont, "", []));
        rows.Add(new(UiText.PickerDefault, null, defaultName, "", defaultFace, [SearchKey(defaultName)], Symbol: packageFamily?.Symbol == true));
        AddGroup(UiText.FontGroupPackage, package.Select(Find).OfType<Family>());
        AddGroup(UiText.FontGroupCommon, Common.Select(Find).OfType<Family>());
        AddGroup(UiText.FontGroupAll, families);
        var preview = string.Join('\n', (visiblePage ?? "").Trim().ReplaceLineEndings("\n").Split('\n', 3).Take(2)).Trim();
        if (preview.Length > 0)
        {
            var elements = StringInfo.ParseCombiningCharacters(preview);
            if (elements.Length > 60) preview = preview[..elements[60]];
        }
        return new(session, chinese, filter, rows.ToArray(), currentIndex, preview.Length == 0 ? ui[sample] : preview,
            DrawingFace(package.Select(Find).FirstOrDefault(f => f is not null) ?? Find(scriptFamily)));

        void AddHeader(UiText group) => rows.Add(new(group, null, ui[group], "", null, [], Header: true));
        void AddGroup(UiText group, IEnumerable<Family> entries)
        {
            bool first = true;
            foreach (var f in entries.Where(used.Add))
            {
                if (first) { AddHeader(group); first = false; }
                if (f == chosen) currentIndex = rows.Count;
                var face = f.Regular.Face;
                var localized = new[] { 0x0804, 0x0404, 0x0c04, 0x1004, 0x1404, gameNameLanguage }.Where(l => l != 0).Distinct()
                    .SelectMany(l => face.FamilyNames.Where(n => n.Language == l).OrderBy(n => n.NameId)).Select(n => n.Value);
                string primary = chinese ? localized.FirstOrDefault() ?? f.English : f.English;
                string secondary = chinese ? f.English : localized.Concat(face.FamilyNames.Where(n => n.Language != 0x409).Select(n => n.Value))
                    .FirstOrDefault(n => !n.Equals(f.English, StringComparison.OrdinalIgnoreCase)) ?? "";
                if (secondary.Equals(primary, StringComparison.OrdinalIgnoreCase)) secondary = "";
                rows.Add(new(group, f.English, primary, secondary, DrawingFace(f), f.Aliases.Select(SearchKey).ToArray(),
                    (face.Coverage & required) != required, f.Symbol));
            }
        }
    }

    private static DialogFace? DrawingFace(Family? f) => f is null ? null : new(f.English, f.Regular.Path,
        f.Regular.Face.FamilyNames.Where(n => n.NameId == 1).Select(n => n.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    private static string Traditional(FontFaceInfo face) => face.FamilyNames.FirstOrDefault(n => n is { Language: 0x409, NameId: 1 })?.Value
        ?? face.FamilyNames.FirstOrDefault(n => n.NameId == 1)?.Value ?? face.FamilyNames.FirstOrDefault()?.Value ?? face.Names[0];

    public int[] Filter(string search, bool coverageOnly, out bool noMatches)
    {
        string term = SearchKey(search); var result = new List<int>(); bool anyMatch = false;
        int header = 0; bool addedHeader = false;
        for (int i = 0; i < Rows.Length; i++)
        {
            var r = Rows[i];
            if (r.Header) { header = i; addedHeader = false; continue; }
            bool eligible = !coverageOnly || r.Group is UiText.PickerDefault or UiText.FontGroupPackage || !r.Symbol && !r.Missing;
            bool match = eligible && (term.Length == 0 || r.SearchNames.Any(n => n.Contains(term, StringComparison.OrdinalIgnoreCase)));
            anyMatch |= match;
            if (!match && i != Current) continue;
            if (!addedHeader) { result.Add(header); addedHeader = true; }
            result.Add(i);
        }
        noMatches = !anyMatch;
        return result.ToArray();
    }

    private static (UiText Filter, FontCoverage Required, UiText Sample, int LanguageId) LanguageProfile(string? language)
    {
        var tags = (language ?? "ja").ToLowerInvariant().Split('-');
        return tags[0] switch
        {
            "ja" or "" => (UiText.FontFilterJa, FontCoverage.Hiragana | FontCoverage.Katakana | FontCoverage.Han, UiText.FontSampleJa, 0x411),
            "zh" when tags.Any(t => t is "hant" or "tw" or "hk" or "mo") => (UiText.FontFilterHant, FontCoverage.Han | FontCoverage.TraditionalTi, UiText.FontSampleHant, 0x404),
            "zh" => (UiText.FontFilterHans, FontCoverage.SimplifiedHan | FontCoverage.Zi, UiText.FontSampleHans, 0x804),
            "ko" => (UiText.FontFilterKo, FontCoverage.Hangul, UiText.FontSampleOther, 0x412),
            _ => (UiText.FontFilterOther, 0, UiText.FontSampleOther, 0)
        };
    }

    // String.Normalize is a no-op in the invariant-globalization Player. Use Windows' NFKC in that build.
    private static readonly bool ManagedNfkc = "Ｍ".Normalize(NormalizationForm.FormKC) == "M";
    internal static string SearchKey(string name)
    {
        if (!Ascii.IsValid(name))
        {
            if (!ManagedNfkc && OperatingSystem.IsWindows())
            {
                int n = NormalizeString(5, name, name.Length, null, 0);
                if (n > 0)
                {
                    char[] buffer = new char[n]; n = NormalizeString(5, name, name.Length, buffer, buffer.Length);
                    if (n > 0) name = new(buffer, 0, n);
                }
            }
            else try { name = name.Normalize(NormalizationForm.FormKC); } catch (ArgumentException) { /* incomplete UTF-16 during editing */ }
        }
        return string.Concat(name.Where(c => !char.IsWhiteSpace(c)));
    }
    [DllImport("Normaliz", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int NormalizeString(int form, string source, int length, [Out] char[]? dest, int capacity);
}
