using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;

namespace LiveMaker.Core.Vm;

public sealed record VmHistoryFormat(int FontHeight, int Border, int Shadow, int Width, int Height, int LineSpace, int MaxPages)
{
    public bool Formatted => Width > 0 && Height > 0 && FontHeight != 0;
    internal void Apply(SceneObject owner)
    {
        owner.Set(PropertyType.PR_FONTHEIGHT, FontHeight); owner.Set(PropertyType.PR_FONTBORDER, Border);
        owner.Set(PropertyType.PR_FONTSHADOW, Shadow); owner.Set(PropertyType.PR_WIDTH, Width);
        owner.Set(PropertyType.PR_HEIGHT, Height); owner.Set(PropertyType.PR_LINESPACE, LineSpace);
    }
}

public sealed partial class LmVm
{
    private readonly Dictionary<string, VmHistoryFormat> historyFormats = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, VmHistoryFormat> HistoryFormats => historyFormats;
    public void RegisterHistory(string message, string name = "")
    {
        var owner = Scene.Find(message);
        int P(PropertyType property) => owner?.Get(property).AsInt() ?? 0;
        historyFormats[name] = new(P(PropertyType.PR_FONTHEIGHT), P(PropertyType.PR_FONTBORDER), P(PropertyType.PR_FONTSHADOW),
            P(PropertyType.PR_WIDTH), P(PropertyType.PR_HEIGHT), P(PropertyType.PR_LINESPACE), GetHistoryMaxCount(name));
    }
    public int GetHistoryCount(string name = "") => historyFormats.GetValueOrDefault(name)?.Formatted == true
        ? historyEntries.Where(h => h.Group.Equals(name, StringComparison.OrdinalIgnoreCase)).Sum(h => ViewHeight(h, historyFormats[name]))
        : historyEntries.Count(h => h.Group.Equals(name, StringComparison.OrdinalIgnoreCase));
    public int GetHistoryMaxCount(string name = "") => historyFormats.GetValueOrDefault(name)?.MaxPages ?? systemValues["@HistoryMaxCount"].AsInt();
    public void SetHistoryMaxCount(string name, int maximum)
    {
        maximum = Math.Max(0, maximum);
        if (name.Length == 0) systemValues["@HistoryMaxCount"] = maximum;
        historyFormats[name] = historyFormats.GetValueOrDefault(name, new(0, 0, 0, 0, 0, 0, maximum)) with { MaxPages = maximum };
        TrimHistory(name);
    }
    private void ClearHistory() => historyEntries.Clear();
    private void TrimHistory(string name)
    {
        var entries = historyEntries.Where(h => h.Group.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        int count = entries.Sum(h => h.LayoutPages), limit = GetHistoryMaxCount(name);
        foreach (var entry in entries)
        {
            if (count <= limit) break;
            historyEntries.Remove(entry); count -= entry.LayoutPages;
        }
    }
    private void RecordHistory(SceneObject owner, TextPlayback playback)
    {
        var rich = playback.HistoryWord();
        foreach (var name in historyFormats.Keys.Append("").Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
        {
            var format = historyFormats.GetValueOrDefault(name);
            var measure = new SceneObject("", SceneObjectKind.Message, 0);
            measure.RestoreProperties(owner.Properties);
            format?.Apply(measure);
            var display = TextPlayback.Display(this, measure, rich);
            measure.TextPlayback = display;
            int height = TextMeasurer.Measure(new(display.VisibleText, measure.Get(PropertyType.PR_FONTNAME).AsString(), measure.Get(PropertyType.PR_FONTHEIGHT).AsInt(),
                measure.Get(PropertyType.PR_WIDTH).AsInt(), measure.Get(PropertyType.PR_LINESPACE).AsInt()) { Owner = measure }).Height;
            int count = format?.Formatted == true ? 1 + TextMeasurer.PageBreaks(new(rich, display.PreparedGlyphs, measure, 0, display.PreparedGlyphs.Count)).Count : 1;
            historyEntries.Add(new(name, playback.HistoryText, playback.Origin.Script, playback.Origin.Instruction, playback.PageIndex, Options.CalendarEpoch.AddMilliseconds(Now).ToOADate())
            {
                RichText = rich.Write(true), Height = height + (int)MathF.Ceiling(Math.Max(0, TextMeasurer.LineSpace(measure))), LayoutPages = count,
                MeasuredScale = TextMeasurer.FontScale == 100 ? 0 : TextMeasurer.FontScale,
                MeasuredFont = measure.Get(PropertyType.PR_FONTNAME).AsString() is { Length: > 0 } family ? family : null,
                Proportional = !measure.Get(PropertyType.PR_FONTCHANGEABLED).AsBool(),
                SourceStart = playback.PageGlyphs.FirstOrDefault()?.SourceIndex ?? 0,
                SourceEnd = playback.PageGlyphs.LastOrDefault()?.SourceIndex ?? 0
            });
            TrimHistory(name);
        }
    }
    private sealed record HistoryHeight(int Scale, VmHistoryFormat Format, int Height);
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<VmHistoryEntry, HistoryHeight> viewHeights = new();
    // Keep stored native heights, source ranges and capacity intact. A scaled view may wrap onto
    // more lines; multiplying an old pixel offset would make the last entries unreachable.
    private int ViewHeight(VmHistoryEntry entry, VmHistoryFormat format)
    {
        int scale = TextMeasurer.FontScale;
        if (scale == (entry.MeasuredScale == 0 ? 100 : entry.MeasuredScale)) return entry.Height;
        if (viewHeights.TryGetValue(entry, out var old) && old.Scale == scale && old.Format == format) return old.Height;
        var owner = new SceneObject("", SceneObjectKind.Message, 0); format.Apply(owner);
        if (entry.MeasuredFont is { } family) owner.Set(PropertyType.PR_FONTNAME, family);
        owner.Set(PropertyType.PR_FONTCHANGEABLED, !entry.Proportional);
        var word = new TpWord { Version = 105, UnicodeCharacters = true };
        AppendHistoryWord(word, entry.NativeExpansion is null ? entry : ExpandNativeHistory(entry, frozenOnly: true));
        owner.TextPlayback = TextPlayback.Display(this, owner, word);
        int height = TextMeasurer.Measure(new("", "", format.FontHeight, format.Width, format.LineSpace) { Owner = owner }).Height
            + (int)MathF.Ceiling(Math.Max(0, TextMeasurer.LineSpace(owner)));
        viewHeights.AddOrUpdate(entry, new(scale, format, height)); return height;
    }
    public void ShowHistory(string target, int index, int count, bool cutBreak = false, string formatName = "")
    {
        if (Scene.Find(target) is not { } owner) return;
        index = Math.Max(0, index);
        var format = historyFormats.GetValueOrDefault(formatName);
        bool pixels = format?.Formatted == true;
        var entries = historyEntries.Where(h => h.Group.Equals(formatName, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (count < 0) count = pixels ? owner.Get(PropertyType.PR_HEIGHT).AsInt() : entries.Length;
        var text = new TpWord { Version = 105, UnicodeCharacters = true };
        int top = 0, scroll = 0;
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            int height = pixels ? ViewHeight(entry, format!) : entry.Height;
            bool include = pixels ? top + height > index && top < (long)index + count : i >= index && i < (long)index + count;
            if (include)
            {
                if (text.Glyphs.Count == 0) scroll = pixels ? index - top : 0;
                else { text.Glyphs.Add(new ReturnGlyph(TextBreak.Line)); if (!pixels && !cutBreak) text.Glyphs.Add(new ReturnGlyph(TextBreak.Line)); }
                AppendHistoryWord(text, entry.NativeExpansion is null ? entry : ExpandNativeHistory(entry));
            }
            top += height;
        }
        if (pixels) { int height = owner.Get(PropertyType.PR_HEIGHT).AsInt(); format!.Apply(owner); owner.Set(PropertyType.PR_HEIGHT, height); }
        owner.TextPlayback = TextPlayback.Display(this, owner, text, scroll, pixels ? count : 0);
    }
    private static void AppendHistoryWord(TpWord text, VmHistoryEntry entry)
    {
        if (entry.RichText is null)
        {
            foreach (var c in entry.Text)
                if (c != '\r') text.Glyphs.Add(c == '\n' ? new ReturnGlyph(TextBreak.Line) : new CharacterGlyph(LsbString.FromText(c.ToString(), LsbExtendedFormat.Utf8)) { Decorator = -1 });
            return;
        }
        var source = TpWord.Read(entry.RichText, LsbExtendedFormat.Utf8, true);
        int decorators = text.Decorators.Count, links = text.Links.Count;
        text.Decorators.AddRange(source.Decorators); text.Links.AddRange(source.Links);
        foreach (var glyph in source.Glyphs)
        {
            glyph.Condition = -1;
            if (glyph is CharacterGlyph c && c.Decorator >= 0) c.Decorator += decorators;
            if (glyph is RealGlyph r && r.Link >= 0) r.Link += links;
            else if (glyph is RealGlyph { LinkName.Text.Length: > 0 } named)
            {
                named.Link = text.Links.Count;
                text.Links.Add(new(0, named.LinkName!, LsbString.FromText("", LsbExtendedFormat.Utf8)));
            }
            text.Glyphs.Add(glyph);
        }
    }
    private void RestoreNativeHistoryFormats(SaveRecord group)
    {
        string path = "";
        foreach (var format in group.Records("Formats"))
            foreach (var range in format.Records("Entries"))
            {
                if (range.Text("Name").Length > 0) path = range.Text("Name");
                if (path.Length == 0) continue;
                int command = range.Get<int>("Native_008"), start = range.Get<int>("Native_00C"), end = range.Get<int>("Native_010");
                historyEntries.Add(new(group.Text("Name"), "", path, command, 0, 0)
                { NativeExpansion = range.Text("Extra"), SourceStart = start, SourceEnd = end, Height = range.Get<int>("Native_014") });
            }
    }
    private VmHistoryEntry ExpandNativeHistory(VmHistoryEntry entry, bool frozenOnly = false)
    {
        var script = scripts.Load(entry.Script);
        if ((uint)entry.Command >= script.Commands.Count || script.Commands[entry.Command].Text is not { } source) return entry;
        int start = entry.SourceStart, end = entry.SourceEnd < 0 ? source.Glyphs.Count - 1 : entry.SourceEnd;
        if (start < 0 || end >= source.Glyphs.Count || end < start) throw new InvalidDataException("Native history range is outside its source.");
        var word = new TpWord { Version = source.Version, UnicodeCharacters = source.UnicodeCharacters };
        word.Decorators.AddRange(source.Decorators); word.Conditions.AddRange(source.Conditions); word.Links.AddRange(source.Links);
        word.Glyphs.AddRange(source.Glyphs.Skip(start).Take(end - start + 1).Where(g => g is not EventGlyph && g is not ReturnGlyph { Kind: not TextBreak.Line }));
        var owner = new SceneObject("", SceneObjectKind.Message, 0); historyFormats[entry.Group].Apply(owner);
        var display = TextPlayback.Display(this, owner, word, nativeExpansion: entry.NativeExpansion, frozenOnly: frozenOnly);
        return entry with { RichText = display.HistoryWord().Write(true) };
    }
}
