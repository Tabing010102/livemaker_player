using System.Text;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed record PlayedGlyph(int SourceIndex, Glyph Glyph, string? Value = null);

/// <summary>One TextIns playback, with page position and a separate character/event clock.</summary>
public sealed class TextPlayback
{
    private readonly List<int> starts = [0];
    private readonly StringBuilder visible = new();
    private readonly List<PlayedGlyph> played = [];
    private bool pageReported;
    internal TextPlayback(TpWord text, ScriptLocation origin, bool history, long now)
    {
        Text = text; Origin = origin; RecordHistory = history; NextGlyphAt = now;
        for (var i = 0; i < text.Glyphs.Count; i++)
            if (text.Glyphs[i] is ReturnGlyph { Kind: TextBreak.Page or TextBreak.Clear }) starts.Add(i + 1);
    }
    public TpWord Text { get; }
    public ScriptLocation Origin { get; }
    public int GlyphIndex { get; private set; }
    public int PageIndex { get; private set; }
    public int PageCount => starts.Count;
    public string VisibleText => visible.ToString();
    /// <summary>Already evaluated, condition-filtered glyphs on the visible page. Hosts must not evaluate them again.</summary>
    public IReadOnlyList<PlayedGlyph> PlayedGlyphs => played;
    public long Revision { get; private set; }
    public bool Playing { get; private set; } = true;
    public bool AtPageBoundary { get; private set; }
    public bool Finished { get; private set; }
    public bool RecordHistory { get; }
    public double NextGlyphAt { get; private set; }
    public void SetPage(int index, long now)
    {
        if ((uint)index >= starts.Count) return;
        PageIndex = index; GlyphIndex = starts[index]; ClearVisible(); Playing = true; AtPageBoundary = false;
        Finished = false; pageReported = false; NextGlyphAt = now;
    }
    public void ClearVisible() { visible.Clear(); played.Clear(); Revision++; }
    internal void ShiftClock(long elapsed) => NextGlyphAt += elapsed;
    public void Finish() { ClearVisible(); Playing = false; Finished = true; AtPageBoundary = false; }
    internal void Advance(LmVm vm, SceneObject owner)
    {
        if (!Playing || owner.Get(PropertyType.PR_PAUSED).AsBool() || owner.Get(PropertyType.PR_TEXTPAUSED).AsBool() || vm.Now < NextGlyphAt) return;
        var added = new StringBuilder();
        var safety = 0;
        while (GlyphIndex < Text.Glyphs.Count && vm.Now >= NextGlyphAt && safety++ < 10000)
        {
            var glyph = Text.Glyphs[GlyphIndex];
            if (glyph.Condition >= 0 && glyph.Condition < Text.Conditions.Count && !vm.Expressions.Evaluator.Evaluate(Text.Conditions[glyph.Condition].Target.Text).AsBool()) { GlyphIndex++; continue; }
            if (glyph is EventGlyph)
            {
                FlushAdded();
                var batch = new List<EventGlyph>();
                do
                {
                    var evt = (EventGlyph)Text.Glyphs[GlyphIndex++]; batch.Add(evt);
                    if (evt.EndBatch) break;
                } while (GlyphIndex < Text.Glyphs.Count && Text.Glyphs[GlyphIndex] is EventGlyph);
                vm.DispatchTextBatch(owner, batch, Origin);
                return;
            }
            GlyphIndex++;
            string? resolved = null;
            switch (glyph)
            {
                case CharacterGlyph character:
                    visible.Append(character.Character.Text); added.Append(character.Character.Text);
                    var delay = owner.Get(PropertyType.PR_TEXTDELAY).AsInt();
                    if (!vm.Options.InstantText && delay > 0) NextGlyphAt += character.TextSpeed * delay / 256.0;
                    break;
                case VariableGlyph variable:
                    var text = variable.CompiledExpression is { } compiled ? vm.Expressions.Evaluator.Evaluate(compiled).AsString()
                        : vm.Expressions.Evaluator.Evaluate(variable.Expression?.Text ?? "").AsString();
                    if (!variable.IsHistory) { visible.Append(text); added.Append(text); resolved = text; }
                    break;
                case ImageGlyph: visible.Append('\uFFFC'); added.Append('*'); break;
                case ReturnGlyph { Kind: TextBreak.Line }: visible.Append('\n'); added.Append('\n'); break;
                case ReturnGlyph { Kind: TextBreak.Clear }:
                    FlushAdded(); ReportPage(); SetPage(PageIndex + 1, vm.Now); return;
                case ReturnGlyph { Kind: TextBreak.Page }:
                    FlushAdded(); ReportPage(); Playing = false; AtPageBoundary = true;
                    vm.QueueObjectEvent(owner, PropertyType.PR_ONPLAYEND); return;
                case ReturnGlyph { Kind: TextBreak.Pause }:
                    FlushAdded(); owner.Set(PropertyType.PR_TEXTPAUSED, true); return;
                case UnknownGlyph unknown: vm.ReportUnimplemented("glyph", ((byte)unknown.Type).ToString(System.Globalization.CultureInfo.InvariantCulture)); break;
            }
            if (glyph is not VariableGlyph { IsHistory: true }) { played.Add(new(GlyphIndex - 1, glyph, resolved)); Revision++; }
        }
        FlushAdded();
        if (GlyphIndex >= Text.Glyphs.Count)
        {
            ReportPage(); Playing = false; Finished = true;
            vm.QueueObjectEvent(owner, PropertyType.PR_ONPLAYEND);
        }
        void FlushAdded()
        {
            if (added.Length > 0) { vm.QueueObjectEvent(owner, PropertyType.PR_ONPLAYING, [added.ToString()]); added.Clear(); }
        }
        void ReportPage()
        {
            if (pageReported) return;
            pageReported = true;
            vm.ReportPage(owner, this);
        }
    }
}
