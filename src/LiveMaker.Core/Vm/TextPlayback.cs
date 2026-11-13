using System.Globalization;
using System.Text;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed record PlayedGlyph(int SourceIndex, Glyph Glyph, string? Value = null)
{
    public int LayoutIndex { get; init; }
}
public sealed record TextPage(int Start, int End);

/// <summary>Resolved text and stable page ranges; revealing text never changes its layout.</summary>
public sealed class TextPlayback
{
    private readonly List<TextPage> pages = [];
    private readonly List<PlayedGlyph> prepared = [];
    private readonly StringBuilder visible = new();
    private readonly StringBuilder history = new();
    private readonly List<PlayedGlyph> played = [];
    private bool pageReported;
    private bool revealPage;
    internal TextPlayback(TpWord text, ScriptLocation origin, bool history, long now)
    { Text = text; Origin = origin; RecordHistory = history; NextGlyphAt = now; }
    public TpWord Text { get; }
    public ScriptLocation Origin { get; }
    /// <summary>Cursor in the resolved token stream, not a UTF-16 or source glyph offset.</summary>
    public int GlyphIndex { get; private set; }
    public int PageIndex { get; private set; }
    public int PageCount => pages.Count;
    public IReadOnlyList<TextPage> Pages => pages;
    public IReadOnlyList<PlayedGlyph> PreparedGlyphs => prepared;
    public IEnumerable<PlayedGlyph> PageGlyphs => pages.Count == 0 || Finished ? [] : prepared.Skip(pages[PageIndex].Start).Take(pages[PageIndex].End - pages[PageIndex].Start);
    public string VisibleText => visible.ToString();
    public string HistoryText => history.ToString();
    public IReadOnlyList<PlayedGlyph> PlayedGlyphs => played;
    public long Revision { get; private set; }
    public long LayoutRevision { get; private set; }
    public bool Playing { get; private set; } = true;
    public bool AtPageBoundary { get; private set; }
    /// <summary>True only when cleared/deleted. TextIns.Wait also waits at the final page.</summary>
    public bool Finished { get; private set; }
    public bool RecordHistory { get; }
    public bool DisplayOnly { get; private set; }
    public int ScrollY { get; private set; }
    public int ViewHeight { get; private set; }
    public double NextGlyphAt { get; private set; }
    internal void Prepare(LmVm vm, SceneObject owner)
    {
        if (pages.Count > 0) return;
        for (var i = 0; i < Text.Glyphs.Count; i++)
        {
            var glyph = Text.Glyphs[i];
            if (glyph.Condition >= 0 && glyph.Condition < Text.Conditions.Count && !vm.Expressions.Evaluator.Evaluate(Text.Conditions[glyph.Condition].Target.Text).AsBool()) continue;
            if (glyph is VariableGlyph variable)
            {
                var value = variable.CompiledExpression is { } compiled ? vm.Expressions.Evaluator.Evaluate(compiled).AsString()
                    : vm.Expressions.Evaluator.Evaluate(variable.Expression?.Text ?? "").AsString();
                if (variable.IsHistory) Add(i, glyph, value);
                else
                {
                    var enumerator = StringInfo.GetTextElementEnumerator(value);
                    while (enumerator.MoveNext()) Add(i, glyph, enumerator.GetTextElement());
                }
            }
            else Add(i, glyph);
        }
        BuildPages(vm, owner);
        void Add(int source, Glyph glyph, string? value = null) => prepared.Add(new(source, glyph, value) { LayoutIndex = prepared.Count });
    }
    internal void BuildPages(LmVm vm, SceneObject owner)
    {
        pages.Clear(); int start = 0;
        for (var i = 0; i <= prepared.Count; i++)
        {
            if (i != prepared.Count && prepared[i].Glyph is not ReturnGlyph { Kind: TextBreak.Page or TextBreak.Clear }) continue;
            var end = i < prepared.Count ? i + 1 : i;
            foreach (var boundary in vm.TextMeasurer.PageBreaks(new(Text, prepared, owner, start, end)))
            { if (boundary > start && boundary < end) { pages.Add(new(start, boundary)); start = boundary; } }
            pages.Add(new(start, end)); start = end;
        }
        LayoutRevision++;
    }
    internal static TextPlayback Display(LmVm vm, SceneObject owner, TpWord text, int scrollY = 0, int viewHeight = 0)
    {
        var result = new TextPlayback(text, new("", 0, 0), false, vm.Now);
        result.Prepare(vm, owner); result.pages.Clear(); result.pages.Add(new(0, result.prepared.Count));
        result.DisplayOnly = true; result.Playing = false; result.ScrollY = scrollY; result.ViewHeight = viewHeight;
        result.GlyphIndex = result.prepared.Count;
        foreach (var token in result.prepared)
        {
            result.played.Add(token);
            result.visible.Append(token.Glyph switch { CharacterGlyph c => c.Character.Text, VariableGlyph => token.Value,
                ReturnGlyph { Kind: TextBreak.Line } => "\n", ImageGlyph => "\uFFFC", _ => "" });
        }
        return result;
    }
    internal TpWord HistoryWord()
    {
        var result = new TpWord { Version = Text.Version, UnicodeCharacters = true };
        result.Decorators.AddRange(Text.Decorators); result.Links.AddRange(Text.Links);
        foreach (var token in played)
        {
            if (token.Glyph is VariableGlyph variable)
            {
                foreach (var c in token.Value ?? "")
                    if (c != '\r') result.Glyphs.Add(c == '\n' ? new ReturnGlyph(TextBreak.Line) : new CharacterGlyph(LsbString.FromText(c.ToString(), LsbExtendedFormat.Utf8))
                        { Decorator = variable.Decorator, Link = variable.Link, LinkName = variable.LinkName });
            }
            else if (token.Glyph is not EventGlyph && token.Glyph is not ReturnGlyph { Kind: not TextBreak.Line }) result.Glyphs.Add(token.Glyph);
        }
        return result;
    }
    public void SetPage(int index, long now)
    {
        if ((uint)index >= pages.Count) return;
        PageIndex = index; GlyphIndex = pages[index].Start; ClearVisible(); Playing = true; AtPageBoundary = false;
        Finished = false; pageReported = false; revealPage = false; NextGlyphAt = now; LayoutRevision++;
    }
    public void ClearVisible() { visible.Clear(); history.Clear(); played.Clear(); Revision++; }
    public void RevealPage(long now) { revealPage = true; NextGlyphAt = now; }
    internal SavedText Save(long now) => new(Text.Write(unicodeCharacters: true), Origin, RecordHistory, GlyphIndex, PageIndex,
        Playing, AtPageBoundary, Finished, pageReported, NextGlyphAt - now, VisibleText, HistoryText,
        played.Select(p => new SavedPlayedGlyph(p.SourceIndex, p.Value) { LayoutIndex = p.LayoutIndex }).ToArray())
        { Prepared = prepared.Select(p => new SavedPlayedGlyph(p.SourceIndex, p.Value) { LayoutIndex = p.LayoutIndex }).ToArray(), Pages = pages.ToArray(), RevealPage = revealPage,
            DisplayOnly = DisplayOnly, ScrollY = ScrollY, ViewHeight = ViewHeight };
    internal static TextPlayback Restore(SavedText state, long now)
    {
        var result = new TextPlayback(TpWord.Read(state.Text, LsbExtendedFormat.Utf8, unicodeCharacters: true), state.Origin, state.RecordHistory, now)
        {
            GlyphIndex = state.GlyphIndex, PageIndex = state.PageIndex, Playing = state.Playing, AtPageBoundary = state.Boundary,
            Finished = state.Finished, pageReported = state.Reported, NextGlyphAt = now + state.Remaining, revealPage = state.RevealPage,
            DisplayOnly = state.DisplayOnly, ScrollY = state.ScrollY, ViewHeight = state.ViewHeight
        };
        foreach (var glyph in state.Prepared) result.prepared.Add(RestoreGlyph(glyph));
        result.pages.AddRange(state.Pages);
        if (result.pages.Count == 0) throw new InvalidDataException("Saved text has no stable page ranges.");
        if ((uint)state.GlyphIndex > result.prepared.Count || (uint)state.PageIndex >= result.pages.Count)
            throw new InvalidDataException("Saved text cursor is outside the resolved text.");
        result.visible.Append(state.Visible); result.history.Append(state.History);
        foreach (var glyph in state.Played) result.played.Add(RestoreGlyph(glyph));
        return result;
        PlayedGlyph RestoreGlyph(SavedPlayedGlyph glyph) => new(glyph.Index, result.Text.Glyphs[glyph.Index], glyph.Value) { LayoutIndex = glyph.LayoutIndex };
    }
    internal void ShiftClock(long elapsed) => NextGlyphAt += elapsed;
    public void Finish() { ClearVisible(); Playing = false; Finished = true; AtPageBoundary = false; LayoutRevision++; }
    internal void Advance(LmVm vm, SceneObject owner)
    {
        if (!Playing || owner.Get(PropertyType.PR_PAUSED).AsBool() || owner.Get(PropertyType.PR_TEXTPAUSED).AsBool() || vm.Now < NextGlyphAt) return;
        var added = new StringBuilder();
        var end = pages[PageIndex].End;
        while (GlyphIndex < end && vm.Now >= NextGlyphAt)
        {
            var token = prepared[GlyphIndex++]; var glyph = token.Glyph;
            if (glyph is EventGlyph)
            {
                FlushAdded(); var batch = new List<EventGlyph>();
                while (true)
                {
                    var evt = (EventGlyph)prepared[GlyphIndex - 1].Glyph; batch.Add(evt);
                    if (evt.EndBatch || GlyphIndex >= end || prepared[GlyphIndex].Glyph is not EventGlyph) break;
                    GlyphIndex++;
                }
                vm.DispatchTextBatch(owner, batch, Origin); return;
            }
            switch (glyph)
            {
                case CharacterGlyph character: Append(character.Character.Text); break;
                case VariableGlyph { IsHistory: true }: history.Append(token.Value); break;
                case VariableGlyph: Append(token.Value ?? ""); break;
                case ImageGlyph: Append("\uFFFC"); break;
                case ReturnGlyph { Kind: TextBreak.Line }: Append("\n"); break;
                case ReturnGlyph { Kind: TextBreak.Clear }:
                    FlushAdded(); ReportPage(); vm.StartTextPage(owner, PageIndex + 1); return;
                case ReturnGlyph { Kind: TextBreak.Page }: FinishPage(); return;
                case ReturnGlyph { Kind: TextBreak.Pause }:
                    FlushAdded(); owner.Set(PropertyType.PR_TEXTPAUSED, true); return;
                case UnknownGlyph unknown: vm.ReportUnimplemented("glyph", ((byte)unknown.Type).ToString(CultureInfo.InvariantCulture)); break;
            }
            played.Add(token); Revision++;
            if (!vm.Options.InstantText && !revealPage && glyph is RealGlyph real)
            {
                var rate = owner.Get(PropertyType.PR_TEXTDELAY).AsInt(); var speed = unchecked((int)real.TextSpeed);
                NextGlyphAt += speed < 0 ? (rate < 0 ? 0 : -(double)speed) : speed * Math.Max(0, rate) / 256.0;
            }
        }
        FlushAdded();
        if (GlyphIndex >= end) FinishPage();
        void Append(string value) { visible.Append(value); history.Append(value); added.Append(value); }
        void FlushAdded() { if (added.Length > 0) { vm.QueueObjectEvent(owner, PropertyType.PR_ONPLAYING, [added.ToString()]); added.Clear(); } }
        void ReportPage() { if (!pageReported) { pageReported = true; vm.ReportPage(owner, this); } }
        void FinishPage() { FlushAdded(); ReportPage(); Playing = false; AtPageBoundary = true; vm.QueueObjectEvent(owner, PropertyType.PR_ONPLAYEND); }
    }
}
