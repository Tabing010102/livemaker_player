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

    public void Select(string text, int anchor, int caret)
    {
        Anchor = Boundary(text, anchor); Caret = Boundary(text, caret);
    }
    internal void Reset(string text) { Caret = Anchor = text.Length; Composition = ""; ScrollX = 0; }
    public string SelectedText(string text) => text.Substring(Math.Min(SelectionStart, text.Length), Math.Min(SelectionLength, text.Length - Math.Min(SelectionStart, text.Length)));
    internal string Insert(string text, string commit)
    {
        Select(text, Anchor, Caret);
        var filtered = new StringBuilder();
        foreach (var rune in commit.EnumerateRunes()) if (!Rune.IsControl(rune) && rune.Value is not (0x2028 or 0x2029)) filtered.Append(rune);
        var value = text[..SelectionStart] + filtered + text[(SelectionStart + SelectionLength)..];
        Caret = Anchor = SelectionStart + filtered.Length;
        return value;
    }
    internal string Key(string text, int key, bool shift, bool control)
    {
        Select(text, Anchor, Caret);
        int previous = Previous(text, Caret), next = Next(text, Caret);
        if (control && key == 65) { Anchor = 0; Caret = text.Length; return text; }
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
