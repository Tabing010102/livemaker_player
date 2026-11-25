using System.Globalization;
using System.Numerics;
using LiveMaker.Core.Host;
using LiveMaker.Media.Diagnostics;

namespace LiveMaker.Media.Text;

public sealed partial class VmTextMeasurer
{
    // Charge at least one label slot, and also bound the total retained text/positioned glyphs.
    private const int RunBudget = 512 * 64;
    private readonly record struct RunKey(string Value, TextStyle Style, TextLayoutOptions Options, bool Intrinsic = false, TextAlignment? MemoAlignment = null);
    private sealed record MeasuredRun(TextLayoutResult Layout, TextMetrics Metrics);
    private readonly BudgetCache<RunKey, MeasuredRun> runs = new(RunBudget);
    private (long Fonts, long Translation) layoutGeneration;

    private void ClearLayouts() { cache.Clear(); runs.Clear(); }
    private void CheckLayoutGeneration()
    {
        var current = (fonts.MetricsRevision, media.TranslationRevision);
        if (layoutGeneration != current) { ClearLayouts(); layoutGeneration = current; }
    }

    public TextLayoutResult ControlLayout(string value, TextStyle style, TextLayoutOptions options, bool intrinsicWidth = false)
        => GetRun(new(value, style, options, intrinsicWidth)).Layout;

    // A naturally sized menu measures and paints the very same unwrapped rows.
    public TextLayoutOptions NaturalMenuOptions(TextStyle style) => new(int.MaxValue, OutputScale: OutputScale)
        { Wrap = false, EmptyLineHeight = fonts.EmptyRowHeight(style) };

    public TextLayoutResult MemoLayout(string value, TextStyle style, float width, int alignment)
        => GetRun(new(value, style, new(width, OutputScale: OutputScale) { EmptyLineHeight = fonts.EmptyRowHeight(style) },
            MemoAlignment: (TextAlignment)Math.Clamp(alignment, 0, 2))).Layout;

    private MeasuredRun GetRun(RunKey key)
    {
        CheckLayoutGeneration();
        if (runs.TryGet(key, out var run)) return run;
        var layout = key.MemoAlignment is { } align ? LayOutMemo(key, align)
            : new TextLayout(fonts).Layout([new TextRun(key.Value, key.Style)], key.Options);
        float width = layout.Lines.Count == 0 ? 0 : layout.Lines.Max(l => l.Width);
        if (key.Intrinsic) layout = new(layout.Elements, layout.Lines, layout.Carets, layout.OutputScale, new(width, layout.Size.Y));
        var caret = layout.Carets[^1];
        run = new(layout, new((int)MathF.Round(caret.X), (int)MathF.Round(caret.Y), (int)MathF.Ceiling(layout.Lines.LastOrDefault()?.Height ?? 0),
            (int)MathF.Ceiling(layout.Size.Y)) { Width = (int)MathF.Ceiling(width) });
        if (key.Value.Length <= RunBudget)
        {
            runs.Set(key, run, Math.Max(64, key.Value.Length));
            if (runs.NeedsTrim(false)) runs.Trim();
        }
        return run;
    }

    private TextLayoutResult LayOutMemo(RunKey key, TextAlignment alignment)
    {
        var layout = new TextLayout(fonts).Layout([new ControlFragment(TextControl.Paragraph) { Alignment = alignment },
            new TextRun(key.Value, key.Style) { SourceIndices = Enumerable.Range(0, key.Value.Length).ToArray() }], key.Options);
        var carets = new List<Vector2>(); int element = 0, line = 0;
        Vector2 point = Vector2.Zero;
        foreach (int offset in StringInfo.ParseCombiningCharacters(key.Value).Append(key.Value.Length))
        {
            if (element < layout.Elements.Count && layout.Elements[element].Fragment.SourceIndex == offset)
            {
                while (layout.Lines[line].EndIndex <= element) line++; // soft wrap
                var glyph = layout.Elements[element++]; carets.Add(glyph.Position);
                point = glyph.Position + new Vector2(glyph.Size.X, 0); continue;
            }
            carets.Add(point);
            if (offset < key.Value.Length) // A hard break (including CRLF) is one grapheme without a glyph.
            {
                var row = layout.Lines[line++]; point = new(0, row.Y + row.Height);
            }
        }
        return new(layout.Elements, layout.Lines, carets, layout.OutputScale, layout.Size);
    }
}
