using System.Globalization;
using System.Text;

namespace LiveMaker.Core.Vm;

/// <summary>UTF-16 offsets at grapheme boundaries. Preedit never changes the committed text.</summary>
public sealed class EditState
{
    public int Caret { get; private set; }
    public int Anchor { get; private set; }
    public int SelectionStart => Math.Min(Caret, Anchor);
    public int SelectionLength => Math.Abs(Caret - Anchor);
    public string Composition { get; internal set; } = "";
    public int CompositionCursor { get; internal set; }
    public float ScrollX { get; set; }
    private float? scrollY;
    public float ScrollY { get => scrollY ?? 0; set => scrollY = value; }
    public bool HasVerticalViewport => scrollY.HasValue;

    public void Select(string text, int anchor, int caret)
    {
        Anchor = Boundary(text, anchor); Caret = Boundary(text, caret);
    }
    internal void Reset(string text) { Caret = Anchor = text.Length; Composition = ""; ScrollX = 0; }
    public string SelectedText(string text) => text.Substring(Math.Min(SelectionStart, text.Length), Math.Min(SelectionLength, text.Length - Math.Min(SelectionStart, text.Length)));
    internal string Insert(string text, string commit, bool multiline = false)
    {
        Select(text, Anchor, Caret);
        var filtered = new StringBuilder();
        if (multiline) commit = commit.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        foreach (var rune in commit.EnumerateRunes())
            if (multiline && rune.Value == 10) filtered.Append("\r\n");
            else if (!Rune.IsControl(rune) && rune.Value is not (0x2028 or 0x2029)) filtered.Append(rune);
        if (filtered.Length == 0 && commit.Length != 0) return text;
        var value = text[..SelectionStart] + filtered + text[(SelectionStart + SelectionLength)..];
        Caret = Anchor = SelectionStart + filtered.Length;
        return value;
    }
    internal string Key(string text, int key, bool shift, bool control, bool multiline = false)
    {
        Select(text, Anchor, Caret);
        int previous = Previous(text, Caret), next = Next(text, Caret);
        if (control && key == 65) { Anchor = 0; Caret = text.Length; return text; }
        if (multiline && key == 13) return Insert(text, "\n", true);
        if (multiline && (key is 38 or 40 || !control && key is 36 or 35))
        {
            int start = text.LastIndexOf('\n', Math.Max(0, Caret - 1), Math.Min(Caret, text.Length)) + 1;
            int end = text.IndexOf('\r', start); if (end < 0) end = text.Length;
            int column = Caret - start;
            if (key == 36) Caret = start;
            if (key == 35) Caret = end;
            if (key == 38 && start > 0)
            {
                int previousEnd = Math.Max(0, start - 2);
                int previousStart = previousEnd == 0 ? 0 : text.LastIndexOf('\n', previousEnd - 1) + 1;
                Caret = Math.Min(previousEnd, previousStart + column);
            }
            if (key == 40 && end < text.Length) Caret = Math.Min(text.IndexOf('\r', end + 2) is var nextEnd && nextEnd >= 0 ? nextEnd : text.Length, end + 2 + column);
            Caret = Boundary(text, Caret); if (!shift) Anchor = Caret; return text;
        }
        if (key is 37 or 39 or 36 or 35)
        {
            Caret = key switch { 36 => 0, 35 => text.Length, 37 => !shift && SelectionLength > 0 ? SelectionStart : previous,
                _ => !shift && SelectionLength > 0 ? SelectionStart + SelectionLength : next };
            if (!shift) Anchor = Caret;
        }
        else if (key is 8 or 46)
        {
            if (SelectionLength == 0) { if (key == 8) Anchor = previous; else Anchor = next; }
            return Insert(text, "");
        }
        return text;
    }
    private static int Boundary(string text, int value) => value >= text.Length ? text.Length
        : StringInfo.ParseCombiningCharacters(text).LastOrDefault(i => i <= Math.Max(0, value));
    private static int Previous(string text, int value) => StringInfo.ParseCombiningCharacters(text).LastOrDefault(i => i < value);
    private static int Next(string text, int value) => StringInfo.ParseCombiningCharacters(text).FirstOrDefault(i => i > value, text.Length);
}
