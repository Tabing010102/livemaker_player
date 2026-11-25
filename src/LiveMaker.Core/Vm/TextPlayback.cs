using System.Globalization;
using System.Text;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;

namespace LiveMaker.Core.Vm;

public sealed record PlayedGlyph(int SourceIndex, Glyph Glyph, string? Value = null)
{
    public int LayoutIndex { get; init; }
}
public sealed record TextPage(int Start, int End);

/// <summary>Resolved text and stable page ranges; revealing text never changes its layout.</summary>
public sealed partial class TextPlayback
{
    private readonly List<TextPage> pages = [];
    private readonly List<PlayedGlyph> prepared = [];
    private readonly StringBuilder visible = new();
    private readonly StringBuilder history = new();
    private readonly List<PlayedGlyph> played = [];
    private bool pageReported;
    private bool revealPage;
    private string pendingNativeEvents = "";
    private readonly Dictionary<int, double> revealedAt = [];
    private double fadeUntil;
    private bool negativeWait;
    private long propertyLayoutRevision = -1;
    private IReadOnlyList<int> propertyRows = [];
    internal TextPlayback(TpWord text, ScriptLocation origin, bool history, long now)
    { Text = text; Origin = origin; RecordHistory = history; NextGlyphAt = now; }
    public TpWord Text { get; private set; }
    public ScriptLocation Origin { get; }
    /// <summary>Cursor in the resolved token stream, not a UTF-16 or source glyph offset.</summary>
    public int GlyphIndex { get; private set; }
    public int PageIndex { get; private set; }
    public int PageCount => pages.Count;
    public IReadOnlyList<TextPage> Pages => pages;
    public IReadOnlyList<PlayedGlyph> PreparedGlyphs => prepared;
    public IEnumerable<PlayedGlyph> PageGlyphs => pages.Count == 0 || Finished ? [] : prepared.Skip(pages[PageIndex].Start).Take(pages[PageIndex].End - pages[PageIndex].Start);
    public IEnumerable<PlayedGlyph> LayoutGlyphs
    {
        get
        {
            if (pages.Count == 0 || Finished) return [];
            if (DisplayOnly) return prepared;
            int start = pages[PageIndex].Start, end = pages[PageIndex].End;
            while (start > 0 && prepared[start - 1].Glyph is not ReturnGlyph { Kind: TextBreak.Page or TextBreak.Clear }) start--;
            while (end < prepared.Count && (end == 0 || prepared[end - 1].Glyph is not ReturnGlyph { Kind: TextBreak.Page or TextBreak.Clear })) end++;
            return prepared.Skip(start).Take(end - start);
        }
    }
    public string VisibleText => visible.ToString();
    // The native PR_TEXT getter walks the current page's rows, not the revealed character buffer.
    // Return operators (including page breaks) have constant opacity and contribute CRLF even
    // before playback reaches them. An unrevealed real glyph stops that row's prefix.
    internal string GetPropertyText(LmVm vm, SceneObject owner)
    {
        if (Finished || pages.Count == 0) return "";
        var page = pages[PageIndex];
        if (propertyLayoutRevision != LayoutRevision)
        {
            propertyRows = vm.TextMeasurer.RowStarts(new(Text, prepared, owner, page.Start, page.End));
            propertyLayoutRevision = LayoutRevision;
        }
        var result = new StringBuilder();
        int delay = owner.Get(PropertyType.PR_DELAY).AsInt();
        for (int row = 0; row < propertyRows.Count; row++)
        {
            int end = row + 1 < propertyRows.Count ? propertyRows[row + 1] : page.End;
            for (int i = propertyRows[row]; i < end; i++)
            {
                var token = prepared[i];
                if (token.Glyph is ReturnGlyph || token.Glyph is VariableGlyph { IsHistory: false } && token.Value is "\r\n" or "\r" or "\n")
                    result.Append("\r\n");
                else if (token.Glyph is CharacterGlyph or ImageGlyph or VariableGlyph { IsHistory: false })
                {
                    if (Opacity(i, owner.SuspendedAt ?? vm.Now, delay) <= 0) break;
                    if (token.Glyph is CharacterGlyph c) result.Append(c.Character.Text);
                    else if (token.Glyph is VariableGlyph) result.Append(token.Value);
                }
            }
        }
        return result.ToString();
    }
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
    public float Opacity(int token, long now, int delay) => token >= GlyphIndex ? 0 :
        DisplayOnly || delay <= 0 || !revealedAt.TryGetValue(token, out var time) ? 1 : (float)Math.Clamp((now - time) / delay, 0, 1);
    internal void Prepare(LmVm vm, SceneObject owner, string? nativeExpansion = null, bool frozenOnly = false)
    {
        if (pages.Count > 0) return;
        var included = Text.Conditions.Select(condition => condition.Matches(owner.Name)).ToArray();
        for (var i = 0; i < Text.Glyphs.Count; i++)
        {
            var glyph = Text.Glyphs[i];
            if ((uint)glyph.Condition < included.Length && !included[glyph.Condition]) continue;
            if (glyph is VariableGlyph variable)
            {
                string expression = variable.Expression?.Text ?? "";
                string? value = null;
                if (nativeExpansion is { Length: > 0 } && expression.Length != 0)
                {
                    var prefix = expression + "=";
                    var cached = EventGlyph.SplitParameters(nativeExpansion).FirstOrDefault(s => s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                    if (cached is not null) value = cached[prefix.Length..].Replace('\x01', '\r');
                }
                if (frozenOnly && value is null) continue; // Measuring a native history range must never execute a game expression.
                try { value ??= variable.CompiledExpression is { } compiled ? vm.Expressions.Evaluator.Evaluate(compiled).AsString()
                        : vm.Expressions.Evaluator.Evaluate(expression).AsString(); }
                catch (ExpressionEvaluationException) when (nativeExpansion is not null && variable.Expression is not null)
                { continue; } // TWdOpeVar's source-expression failure emits no characters (15AD70).
                if (variable.IsHistory) Add(i, glyph, value);
                else
                {
                    if (value.Length == 0) Add(i, glyph, "");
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
    internal static TextPlayback Display(LmVm vm, SceneObject owner, TpWord text, int scrollY = 0, int viewHeight = 0, string? nativeExpansion = null, bool frozenOnly = false)
    {
        var result = new TextPlayback(text, new("", 0, 0), false, vm.Now);
        result.Prepare(vm, owner, nativeExpansion, frozenOnly); result.pages.Clear(); result.pages.Add(new(0, result.prepared.Count));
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
    internal static TextPlayback RestoreNativeCompleted(LmVm vm, SceneObject owner, TpWord word, ScriptLocation origin, byte[] bytes, int pageIndex)
    {
        var result = new TextPlayback(word, origin, true, vm.Now);
        result.Prepare(vm, owner);
        var stateCount = result.prepared.Where(p => HasNativeState(p.Glyph)).Select(p => p.SourceIndex).Distinct().Count();
        var native = NativeGlyphState.ReadCompleted(bytes, stateCount, vm.Expressions.Encoding.GameEncoding);
        result.pages.Clear(); int cursor = 0;
        foreach (var page in native)
        {
            int start = cursor, count = 0, previousSource = -1;
            while (cursor < result.prepared.Count)
            {
                var token = result.prepared[cursor];
                if (HasNativeState(token.Glyph) && token.SourceIndex != previousSource)
                {
                    if (count == page.Opacity.Length) break;
                    count++; previousSource = token.SourceIndex;
                }
                cursor++;
                if (token.Glyph is ReturnGlyph { Kind: TextBreak.Page or TextBreak.Clear }) break;
            }
            if (count != page.Opacity.Length) throw new InvalidDataException("Native glyph page crosses a source page boundary.");
            result.pages.Add(new(start, cursor));
        }
        if (cursor != result.prepared.Count || (uint)pageIndex >= result.pages.Count)
            throw new InvalidDataException("Native message page index/source does not match its glyph stream.");
        result.SetPage(pageIndex, vm.Now);
        result.RestoreVisible(result.pages[pageIndex].End);
        result.Playing = false; result.AtPageBoundary = true; result.pageReported = true;
        return result;
    }
    internal static TextPlayback RestoreNative(LmVm vm, SceneObject owner, TpWord word, ScriptLocation origin, byte[] bytes, int pageIndex, VmDiagnostics diagnostics)
    {
        try { return RestoreNativeCompleted(vm, owner, word, origin, bytes, pageIndex); }
        catch (InvalidDataException) { }
        var result = new TextPlayback(word, origin, true, vm.Now); result.Prepare(vm, owner);
        result.SetPage(Math.Clamp(pageIndex, 0, result.pages.Count - 1), vm.Now);
        var page = result.pages[result.PageIndex];
        NativeGlyphPage state;
        int cursor;
        try
        {
            var native = NativeGlyphState.Read(bytes, result.pages.Select(p => result.NativeNodes(p).Count()).ToArray(), vm.Expressions.Encoding.GameEncoding);
            if ((uint)pageIndex >= native.Count) throw new InvalidDataException("Page index outside the rebuilt layout.");
            state = native[pageIndex];
            // TWdPage+48h is the completion flag of THIS page. Future pages need not be complete,
            // and the past-the-last-row cursor belongs to the native runtime's own line breaks.
            cursor = state.Reported ? page.End : ResolveCursor();
        }
        catch (InvalidDataException ex)
        {
            diagnostics.Warn(vm.Now, $"Native glyph layout for '{owner.Name}', saved page {pageIndex}: {ex.Message} Displaying rebuilt page {result.PageIndex} at its boundary.", origin);
            result.RestoreVisible(page.End);
            result.pageReported = result.AtPageBoundary = true; result.Playing = false;
            return result; // Don't replay already-applied text events or duplicate history on load.
        }
        result.RestoreVisible(cursor); result.pageReported = state.Reported; result.Playing = !state.Reported;
        result.AtPageBoundary = state.Reported; result.pendingNativeEvents = state.PendingEvents;
        int delay = Math.Max(0, owner.Get(PropertyType.PR_DELAY).AsInt());
        var nodes = result.NativeNodes(page).ToArray();
        for (var i = 0; i < nodes.Length; i++)
            if (nodes[i].LayoutIndex < cursor && state.Opacity[i] < 255)
            {
                double time = vm.Now - state.Opacity[i] * delay / 255.0;
                foreach (var token in result.prepared.Where(t => t.SourceIndex == nodes[i].SourceIndex)) result.revealedAt[token.LayoutIndex] = time;
                result.fadeUntil = Math.Max(result.fadeUntil, time + delay);
            }
        return result;

        int ResolveCursor()
        {
            var rows = vm.TextMeasurer.RowStarts(new(word, result.prepared, owner, page.Start, page.End));
            if (state.Row > rows.Count) throw new InvalidDataException("Row outside the rebuilt layout.");
            int start = state.Row == rows.Count ? page.End : rows[state.Row];
            int end = state.Row + 1 < rows.Count ? rows[state.Row + 1] : page.End;
            for (int col = 0; col < state.Column; col++)
            {
                if (start == end) throw new InvalidDataException("Column outside the rebuilt row.");
                int source = result.prepared[start++].SourceIndex;
                while (start < end && result.prepared[start].SourceIndex == source) start++;
            }
            return start;
        }
    }
    private IEnumerable<PlayedGlyph> NativeNodes(TextPage page) => prepared.Skip(page.Start).Take(page.End - page.Start)
        .Where(p => HasNativeState(p.Glyph)).DistinctBy(p => p.SourceIndex);
    internal byte[] CaptureNative(LmVm vm, SceneObject owner)
    {
        var native = new List<NativeGlyphPage>();
        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i]; var rows = vm.TextMeasurer.RowStarts(new(Text, prepared, owner, page.Start, page.End));
            int cursor = i < PageIndex ? page.End : i == PageIndex ? GlyphIndex : page.Start;
            int row = cursor == page.End ? rows.Count : Math.Max(0, rows.TakeWhile(r => r <= cursor).Count() - 1);
            int column = row == rows.Count ? 0 : prepared.Skip(rows[row]).Take(cursor - rows[row]).Select(p => p.SourceIndex).Distinct().Count();
            native.Add(new(0, row, column, i < PageIndex || i == PageIndex && pageReported,
                i == PageIndex ? pendingNativeEvents : "", NativeNodes(page).Select(p => p.LayoutIndex < cursor
                    ? i == PageIndex ? (int)(255 * Opacity(p.LayoutIndex, owner.SuspendedAt ?? vm.Now, owner.Get(PropertyType.PR_DELAY).AsInt())) : 255 : 0).ToArray()));
        }
        return NativeGlyphState.Write(native, vm.Expressions.Encoding.GameEncoding);
    }
    private static bool HasNativeState(Glyph glyph) => glyph is CharacterGlyph or VariableGlyph or ImageGlyph;
    private void RestoreVisible(int end)
    {
        foreach (var token in prepared.Skip(pages[PageIndex].Start).Take(end - pages[PageIndex].Start))
        {
            if (token.Glyph is EventGlyph or ReturnGlyph { Kind: not TextBreak.Line }) continue;
            played.Add(token);
            var value = token.Glyph switch { CharacterGlyph c => c.Character.Text, VariableGlyph => token.Value,
                ReturnGlyph { Kind: TextBreak.Line } => "\n", ImageGlyph => "\uFFFC", _ => "" };
            history.Append(value); if (token.Glyph is not VariableGlyph { IsHistory: true }) visible.Append(value);
        }
        GlyphIndex = end; Revision++;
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
        var frozen = TpWord.Read(result.Write(true), LsbExtendedFormat.Utf8, true);
        foreach (var glyph in frozen.Glyphs) glyph.Condition = -1;
        return frozen;
    }
    public void SetPage(int index, long now)
    {
        if ((uint)index >= pages.Count) return;
        PageIndex = index; GlyphIndex = pages[index].Start; ClearVisible(); Playing = true; AtPageBoundary = false;
        Finished = false; pageReported = false; revealPage = false; NextGlyphAt = now; LayoutRevision++;
    }
    public void ClearVisible() { visible.Clear(); history.Clear(); played.Clear(); revealedAt.Clear(); fadeUntil = 0; Revision++; }
    public void RevealPage(long now) { revealPage = true; NextGlyphAt = now; revealedAt.Clear(); fadeUntil = 0; }
    internal void SetDelayRate(int rate, long now) { if (rate < 0 || rate == 0 && !negativeWait) NextGlyphAt = now; }
    internal SavedText Save(long now) => new(Text.Write(unicodeCharacters: true), Origin, RecordHistory, GlyphIndex, PageIndex,
        Playing, AtPageBoundary, Finished, pageReported, NextGlyphAt - now, VisibleText, HistoryText,
        played.Select(p => new SavedPlayedGlyph(p.SourceIndex, p.Value) { LayoutIndex = p.LayoutIndex, RevealedAgo = revealedAt.TryGetValue(p.LayoutIndex, out var at) ? now - at : null }).ToArray())
        { Prepared = prepared.Select(p => new SavedPlayedGlyph(p.SourceIndex, p.Value) { LayoutIndex = p.LayoutIndex }).ToArray(), Pages = pages.ToArray(), RevealPage = revealPage,
            DisplayOnly = DisplayOnly, ScrollY = ScrollY, ViewHeight = ViewHeight, PendingNativeEvents = pendingNativeEvents, FadeRemaining = Math.Max(0, fadeUntil - now), NegativeWait = negativeWait,
            LocalizedConsumedControls = localizedConsumedControls.Order().ToArray() };
    internal static TextPlayback Restore(SavedText state, long now)
    {
        var result = new TextPlayback(TpWord.Read(state.Text, LsbExtendedFormat.Utf8, unicodeCharacters: true), state.Origin, state.RecordHistory, now)
        {
            GlyphIndex = state.GlyphIndex, PageIndex = state.PageIndex, Playing = state.Playing, AtPageBoundary = state.Boundary,
            Finished = state.Finished, pageReported = state.Reported, NextGlyphAt = now + state.Remaining, revealPage = state.RevealPage,
            DisplayOnly = state.DisplayOnly, ScrollY = state.ScrollY, ViewHeight = state.ViewHeight, pendingNativeEvents = state.PendingNativeEvents,
            fadeUntil = now + state.FadeRemaining, negativeWait = state.NegativeWait
        };
        foreach (var glyph in state.Prepared) result.prepared.Add(RestoreGlyph(glyph));
        result.pages.AddRange(state.Pages);
        // .NET 10 source generation can assign null to an omitted init-only property in older supplements.
        result.localizedConsumedControls.UnionWith(state.LocalizedConsumedControls ?? []);
        if (result.pages.Count == 0) throw new InvalidDataException("Saved text has no stable page ranges.");
        if ((uint)state.GlyphIndex > result.prepared.Count || (uint)state.PageIndex >= result.pages.Count)
            throw new InvalidDataException("Saved text cursor is outside the resolved text.");
        result.visible.Append(state.Visible); result.history.Append(state.History);
        foreach (var glyph in state.Played)
        {
            result.played.Add(RestoreGlyph(glyph));
            if (glyph.RevealedAgo is { } ago) result.revealedAt[glyph.LayoutIndex] = now - ago;
        }
        return result;
        PlayedGlyph RestoreGlyph(SavedPlayedGlyph glyph) => new(glyph.Index, result.Text.Glyphs[glyph.Index], glyph.Value) { LayoutIndex = glyph.LayoutIndex };
    }
    internal void ShiftClock(long elapsed)
    {
        NextGlyphAt += elapsed; fadeUntil += elapsed;
        foreach (int key in revealedAt.Keys) revealedAt[key] += elapsed;
    }
    public void Finish() { ClearVisible(); Playing = false; Finished = true; AtPageBoundary = false; LayoutRevision++; }
    internal void Advance(LmVm vm, SceneObject owner)
    {
        if (!Playing || owner.Get(PropertyType.PR_PAUSED).AsBool() || owner.Get(PropertyType.PR_TEXTPAUSED).AsBool() || vm.Now < NextGlyphAt) return;
        if (pendingNativeEvents.Length > 0)
        {
            var batch = pendingNativeEvents.Split('\t').Where(s => s.Length > 0).Select(s => new EventGlyph(LsbString.FromText(s, vm.Expressions.Encoding.GameEncoding))).ToArray();
            pendingNativeEvents = ""; vm.DispatchTextBatch(owner, batch, Origin); return;
        }
        var added = new StringBuilder();
        var end = pages[PageIndex].End;
        while (GlyphIndex < end && vm.Now >= NextGlyphAt)
        {
            var token = prepared[GlyphIndex]; var glyph = token.Glyph;
            if (localizedConsumedControls.Remove(token.SourceIndex)) { GlyphIndex++; continue; }
            if (vm.Now < fadeUntil && (glyph is EventGlyph || glyph is ReturnGlyph { Kind: not TextBreak.Line })) { FlushAdded(); return; }
            GlyphIndex++;
            if (glyph is EventGlyph)
            {
                FlushAdded(); var batch = new List<EventGlyph>();
                while (true)
                {
                    var evt = (EventGlyph)prepared[GlyphIndex - 1].Glyph; batch.Add(evt);
                    if (evt.EndBatch || GlyphIndex >= end || prepared[GlyphIndex].Glyph is not EventGlyph || localizedConsumedControls.Contains(prepared[GlyphIndex].SourceIndex)) break;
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
            if (!vm.Options.InstantText && !revealPage && glyph is CharacterGlyph or ImageGlyph or VariableGlyph { IsHistory: false })
            {
                revealedAt[token.LayoutIndex] = Math.Min(vm.Now, NextGlyphAt);
                fadeUntil = Math.Max(fadeUntil, revealedAt[token.LayoutIndex] + Math.Max(0, owner.Get(PropertyType.PR_DELAY).AsInt()));
            }
            if (!vm.Options.InstantText && !revealPage && glyph is RealGlyph real)
            {
                var rate = owner.Get(PropertyType.PR_TEXTDELAY).AsInt(); var speed = unchecked((int)real.TextSpeed);
                negativeWait = speed < 0;
                NextGlyphAt += speed < 0 ? (rate < 0 ? 0 : -(double)speed) : speed * Math.Max(0, rate) / 256.0;
            }
        }
        FlushAdded();
        if (GlyphIndex >= end && vm.Now >= NextGlyphAt && vm.Now >= fadeUntil) FinishPage();
        void Append(string value) { visible.Append(value); history.Append(value); added.Append(value); }
        void FlushAdded() { if (added.Length > 0) { vm.QueueObjectEvent(owner, PropertyType.PR_ONPLAYING, [added.ToString()]); added.Clear(); } }
        void ReportPage() { if (!pageReported) { pageReported = true; vm.ReportPage(owner, this); } }
        void FinishPage() { FlushAdded(); ReportPage(); Playing = false; AtPageBoundary = true; vm.QueueObjectEvent(owner, PropertyType.PR_ONPLAYEND); }
    }
}
