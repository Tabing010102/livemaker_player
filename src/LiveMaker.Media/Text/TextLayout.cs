using System.Globalization;
using System.Numerics;

namespace LiveMaker.Media.Text;

public sealed class TextLayout(ITextMetrics metrics)
{
    private sealed record Atom(TextFragment Fragment, string Text, TextStyle? Style, float Width, float Height, string? Ruby = null, TextStyle? RubyStyle = null, float RubyWidth = 0, float RubyHeight = 0);

    public TextLayoutResult Layout(IEnumerable<TextFragment> fragments, TextLayoutOptions options)
    {
        if (!(options.Width > 0) || !float.IsFinite(options.Width) || !(options.OutputScale > 0) || !float.IsFinite(options.OutputScale))
            throw new ArgumentOutOfRangeException(nameof(options));
        var elements = new List<PositionedTextElement>();
        var lines = new List<TextLineInfo>();
        var carets = new List<Vector2> { Vector2.Zero };
        var line = new List<Atom>();
        var indents = new Stack<float>();
        float y = 0, left = 0, right = 0, indent = 0, lineIndent = 0, width = 0;
        bool noHeight = false;
        TextAlignment alignment = TextAlignment.Left;
        int reveal = 0;
        int nextRowToken = -1;

        void Flush(bool force = false, int terminator = -1)
        {
            if (line.Count == 0 && !force) return;
            float rubyHeight = line.Count == 0 ? 0 : line.Max(a => a.RubyHeight);
            float height = Math.Max(options.LineHeight, line.Count == 0 ? options.EmptyLineHeight : line.Max(a => a.Height)) + rubyHeight;
            float available = Math.Max(0, options.Width - left - right - lineIndent);
            float x = left + lineIndent + (alignment == TextAlignment.Center ? (available - width) / 2 : alignment == TextAlignment.Right ? available - width : 0);
            int start = reveal;
            foreach (var atom in line)
            {
                float top = y + rubyHeight + (height - rubyHeight - atom.Height);
                if (atom.Fragment is InlineImage image)
                {
                    float inner = height - rubyHeight - atom.Height;
                    top = y + rubyHeight + (image.Alignment == InlineAlignment.Top ? 0 : image.Alignment == InlineAlignment.Center ? inner / 2 : inner);
                    carets[reveal] = new(x, y);
                    elements.Add(new(image, "", null, new(x + image.Margins.Left, top + image.Margins.Top), new(image.Width, image.Height), reveal));
                    reveal++; carets.Add(new(x + atom.Width, y));
                }
                else
                {
                    float textWidth = TextElements(atom.Text).Sum(t => metrics.Measure(t, atom.Style!, options.OutputScale).Advance);
                    float tx = x + (atom.Width - textWidth) / 2;
                    int rubyReveal = reveal;
                    int sourceOffset = 0;
                    foreach (string text in TextElements(atom.Text))
                    {
                        var size = metrics.Measure(text, atom.Style!, options.OutputScale);
                        carets[reveal] = new(tx, top);
                        var fragment = atom.Fragment is TextRun { SourceIndices: { } indices } && sourceOffset < indices.Count
                            ? atom.Fragment with { SourceIndex = indices[sourceOffset], EndSourceIndex = indices[Math.Min(indices.Count - 1, sourceOffset + text.Length - 1)] } : atom.Fragment;
                        elements.Add(new(fragment, text, atom.Style, new(tx, top), new(size.Advance, size.Height), reveal));
                        sourceOffset += text.Length;
                        tx += size.Advance; reveal++; carets.Add(new(tx, top));
                    }
                    if (atom.Ruby is { Length: > 0 } ruby)
                    {
                        float rx = x + (atom.Width - atom.RubyWidth) / 2;
                        var readings = TextElements(ruby).ToArray();
                        for (int i = 0; i < readings.Length; i++)
                        {
                            string text = readings[i];
                            var size = metrics.Measure(text, atom.RubyStyle!, options.OutputScale);
                            if (atom.Style!.FixedPitch.HasValue) rx = x + (i + .5f) * atom.Width / readings.Length - size.Advance / 2;
                            elements.Add(new(atom.Fragment, text, atom.RubyStyle, new(rx, y + rubyHeight - atom.RubyHeight), new(size.Advance, size.Height), rubyReveal, true));
                            rx += size.Advance;
                        }
                    }
                }
                x += atom.Width;
            }
            int first = line.Count == 0 ? terminator : line[0].Fragment.SourceIndex;
            int last = line.Count == 0 ? terminator : line[^1].Fragment is TextRun { SourceIndices.Count: > 0 } r ? r.SourceIndices[^1]
                : Math.Max(line[^1].Fragment.SourceIndex, line[^1].Fragment.EndSourceIndex);
            lines.Add(new(y, height, width, start, reveal) { FirstToken = nextRowToken >= 0 ? nextRowToken : first, LastToken = Math.Max(last, terminator) });
            nextRowToken = terminator < 0 ? -1 : terminator + 1;
            if (!noHeight) y += height + options.LineSpacing;
            line.Clear(); width = 0;
        }

        void Add(Atom atom)
        {
            if (line.Count == 0) lineIndent = indent;
            if (options.Wrap && line.Count > 0 && width + atom.Width > options.Width - left - right - lineIndent)
            {
                bool prohibitedStart = options.Kinsoku && atom.Text.Length > 0 && options.ProhibitedLineStart.Contains(atom.Text[0], StringComparison.Ordinal);
                if (!prohibitedStart)
                {
                    Atom? carry = null;
                    if (options.Kinsoku && line.Count > 1 && line[^1].Text.Length > 0 && options.ProhibitedLineEnd.Contains(line[^1].Text[^1], StringComparison.Ordinal))
                    { carry = line[^1]; line.RemoveAt(line.Count - 1); width -= carry.Width; }
                    Flush();
                    lineIndent = indent;
                    if (carry is not null) { line.Add(carry); width += carry.Width; }
                }
            }
            line.Add(atom); width += atom.Width;
        }

        foreach (var fragment in fragments.Where(f => f.Visible))
        {
            switch (fragment)
            {
                case TextRun run:
                    if (run.Ruby is { Length: > 0 } && !run.Text.Contains('\n', StringComparison.Ordinal) && !run.Text.Contains('\r', StringComparison.Ordinal))
                    {
                        var rubyStyle = run.RubyStyle ?? (run.Style.FixedPitch.HasValue ? run.Style with
                        {
                            Size = Math.Max(1, MathF.Floor(run.Style.Size / run.Style.UserScale / 2)) * run.Style.UserScale,
                            FixedPitch = null, OutlineWidth = Math.Min(run.Style.UserScale, run.Style.OutlineWidth), ShadowOffset = Vector2.Min(new(run.Style.UserScale), run.Style.ShadowOffset)
                        } : run.Style with { Size = run.Style.Size / 2 });
                        var textSizes = TextElements(run.Text).Select(t => metrics.Measure(t, run.Style, options.OutputScale)).ToArray();
                        var rubySizes = TextElements(run.Ruby).Select(t => metrics.Measure(t, rubyStyle, options.OutputScale)).ToArray();
                        float tw = textSizes.Sum(s => s.Advance), rw = rubySizes.Sum(s => s.Advance);
                        if (textSizes.Length > 0) Add(new(run, run.Text, run.Style, run.Style.FixedPitch.HasValue ? tw : Math.Max(tw, rw), textSizes.Max(s => s.Height), run.Ruby, rubyStyle, rw, rubySizes.Max(s => s.Height)));
                    }
                    else
                    {
                        int sourceOffset = 0;
                        foreach (string text in TextElements(run.Text))
                        {
                            var indexedFragment = run.SourceIndices is { } indices && sourceOffset < indices.Count
                                ? run with { SourceIndex = indices[sourceOffset], EndSourceIndex = indices[Math.Min(indices.Count - 1, sourceOffset + text.Length - 1)], SourceIndices = null } : run;
                            sourceOffset += text.Length;
                            if (text is "\r" or "\n" or "\r\n") { Flush(true, indexedFragment.SourceIndex); carets[reveal] = new(left + indent, y); continue; }
                            var size = metrics.Measure(text, run.Style, options.OutputScale);
                            Add(new(indexedFragment, text, run.Style, size.Advance, size.Height));
                        }
                    }
                    break;
                case InlineImage image:
                    if (image.Width < 0 || image.Height < 0) throw new ArgumentOutOfRangeException(nameof(fragments));
                    Add(new(image, "", null, image.Width + image.Margins.Left + image.Margins.Right, image.Height + image.Margins.Top + image.Margins.Bottom));
                    break;
                case ControlFragment control:
                    switch (control.Control)
                    {
                        case TextControl.Line:
                        case TextControl.Page:
                        case TextControl.Clear:
                            Flush(true, control.SourceIndex); carets[reveal] = new(left + indent, y); break;
                        case TextControl.Paragraph:
                            Flush(); left = control.PaddingLeft; right = control.PaddingRight; alignment = control.Alignment; noHeight = control.NoHeight; break;
                        case TextControl.Indent: indents.Push(indent); indent = lineIndent + width; break;
                        case TextControl.Undent: indent = indents.TryPop(out float previous) ? previous : 0; break;
                    }
                    break;
            }
        }
        Flush();
        float totalHeight = lines.Count == 0 ? 0 : lines.Max(l => l.Y + l.Height);
        return new(elements, lines, carets, options.OutputScale, new(options.Width, totalHeight));
    }

    private static IEnumerable<string> TextElements(string text)
    {
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext()) yield return enumerator.GetTextElement();
    }
}
