using System.Globalization;
using System.Text;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32FontDialog
{
    private nint uiFont, uiBold, uiName, uiPreview;
    private readonly Dictionary<(string Family, int Size), (nint Font, long Used)> faceFonts = [];
    private readonly Dictionary<string, bool> privateFonts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Family, string Label), bool> nameCoverage = [];
    private readonly Dictionary<string, string> symbolSamples = new(StringComparer.OrdinalIgnoreCase);
    private long use;

    private void RecreateFonts()
    {
        DropFonts(); uiFont = Checked(Font("Microsoft YaHei UI", 14)); uiBold = Checked(Font("Microsoft YaHei UI", 14, 700));
        uiName = Checked(Font("Microsoft YaHei UI", 20)); uiPreview = Checked(Font("Microsoft YaHei UI", 24));
        SetControlFont(uiFont);
    }
    private void SetControlFont(nint font)
    {
        foreach (var h in new[] { search, filter, count, list, previewLabel, live, sizeLabel, sizeEdit, spin, percent, restore, ok, cancel })
            if (h != 0) SendMessageW(h, WmSetFont, font, 0);
    }
    private void DropFonts()
    {
        if (uiFont != 0) SetControlFont(0);
        foreach (nint h in new[] { uiFont, uiBold, uiName, uiPreview }) if (h != 0) DeleteObject(h);
        uiFont = uiBold = uiName = uiPreview = 0;
        foreach (var (font, _) in faceFonts.Values) if (font != 0) DeleteObject(font);
        faceFonts.Clear(); nameCoverage.Clear(); symbolSamples.Clear();
        foreach (var (path, added) in privateFonts) if (added) RemoveFontResourceExW(path, 0x10, 0);
        privateFonts.Clear();
    }
    private nint Font(string name, int size, int weight = 400) => CreateFontW(-Scale(size), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, name);

    private nint FaceFont(nint dc, DialogFace? face, int size, out bool unavailable)
    {
        nint fallback = size switch { 24 => uiPreview, 20 => uiName, _ => uiFont };
        unavailable = false; if (face is null) return fallback;
        var key = (face.Family, size);
        if (!faceFonts.TryGetValue(key, out var entry))
        {
            if (faceFonts.Count >= 128)
            {
                var oldest = faceFonts.MinBy(p => p.Value.Used); faceFonts.Remove(oldest.Key);
                if (oldest.Value.Font != 0) DeleteObject(oldest.Value.Font);
            }
            var font = Verified();
            if (font == 0 && face.Path.Length > 0 && !privateFonts.ContainsKey(face.Path))
            {
                bool added = AddFontResourceExW(face.Path, 0x10, 0) != 0; privateFonts.Add(face.Path, added);
                if (added) font = Verified();
            }
            entry.Font = font;
        }
        faceFonts[key] = (entry.Font, ++use);
        unavailable = entry.Font == 0; return unavailable ? fallback : entry.Font;

        nint Verified()
        {
            nint font = Font(face.Family, size);
            if (font == 0) return 0;
            nint old = SelectObject(dc, font); char* name = stackalloc char[64];
            int n = GetTextFaceW(dc, 64, name); SelectObject(dc, old);
            string mapped = n > 0 ? new string(name, 0, n).TrimEnd('\0') : "";
            if (mapped.Equals(face.Family, StringComparison.OrdinalIgnoreCase) || face.FamilyNames.Contains(mapped, StringComparer.OrdinalIgnoreCase)) return font;
            DeleteObject(font); return 0;
        }
    }

    private static int Width(nint dc, nint font, string text)
    {
        nint old = SelectObject(dc, font); GetTextExtentPoint32W(dc, text, text.Length, out var extent); SelectObject(dc, old); return extent.X;
    }
    // The language filter's eight probes say nothing about the characters of an arbitrary family name.
    // Check the verified GDI face directly; a space or formatting mark does not make a label legible.
    internal static bool HasNameGlyph(nint dc, nint font, string text)
    {
        Span<ushort> indices = text.Length <= 128 ? stackalloc ushort[text.Length] : new ushort[text.Length];
        nint old = SelectObject(dc, font);
        try
        {
            bool mapped; fixed (ushort* p = indices) mapped = GetGlyphIndicesW(dc, text, text.Length, p, 1) == text.Length; // GGI_MARK_NONEXISTING_GLYPHS
            int i = 0; bool supplementary = false;
            foreach (var rune in text.EnumerateRunes())
            {
                if (IsLabelCharacter(rune))
                {
                    if (!rune.IsBmp) supplementary = true;
                    else if (mapped && indices[i] is not (0 or ushort.MaxValue)) return true;
                }
                i += rune.Utf16SequenceLength;
            }
            // GetGlyphIndicesW maps UTF-16 code units, not surrogate pairs. Check the selected face's UCS-4 cmap.
            if (supplementary && SelectedCmap(dc) is { } cmap)
                foreach (var rune in text.EnumerateRunes())
                    if (!rune.IsBmp && IsLabelCharacter(rune) && TtcSplitter.HasUnicodeGlyph(cmap, rune)) return true;
            return false;
        }
        catch (Exception e) when (e is InvalidDataException or OverflowException) { return false; }
        finally { SelectObject(dc, old); }
        static bool IsLabelCharacter(Rune rune) => !Rune.IsWhiteSpace(rune) && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format);
    }

    private static byte[]? SelectedCmap(nint dc)
    {
        const uint cmapTag = 0x70616d63; // GetFontData wants the sfnt tag in little-endian order.
        uint bytes = GetFontData(dc, cmapTag, 0, null, 0);
        if (bytes is < 4 or > 4 * 1024 * 1024) return null;
        var table = new byte[bytes];
        fixed (byte* p = table) return GetFontData(dc, cmapTag, 0, p, bytes) == bytes ? table : null;
    }

    private static string SymbolSample(nint dc, nint font)
    {
        nint old = SelectObject(dc, font);
        try
        {
            if (SelectedCmap(dc) is not { } table) return "";
            var identity = new Mat2 { M11 = 1 << 16, M22 = 1 << 16 }; Span<char> sample = stackalloc char[4]; int count = 0;
            foreach (char c in TtcSplitter.SymbolCharacters(table))
            {
                if (char.IsControl(c) || char.IsWhiteSpace(c) || char.IsSurrogate(c)) continue;
                uint outline = GetGlyphOutlineW(dc, c, 2, out var metrics, 0, 0, ref identity); // GGO_NATIVE: skip even mapped, blank glyphs.
                if (outline is 0 or uint.MaxValue || metrics.Width == 0 || metrics.Height == 0) continue;
                sample[count++] = c; if (count == sample.Length) break;
            }
            return new(sample[..count]);
        }
        catch (Exception e) when (e is InvalidDataException or OverflowException) { return ""; }
        finally { SelectObject(dc, old); }
    }
    private static void Write(nint dc, nint font, string text, Rect rect, uint color, uint align = 0)
    {
        if (rect.Right <= rect.Left || text.Length == 0) return;
        nint old = SelectObject(dc, font); SetTextColor(dc, color);
        DrawTextW(dc, text, text.Length, ref rect, 0x800 | 0x8000 | 0x20 | 4 | align); // NOPREFIX, END_ELLIPSIS, SINGLELINE, VCENTER
        SelectObject(dc, old);
    }
    private void Draw(DrawItem d)
    {
        int saved = SaveDC(d.Dc);
        try
        {
            SetBkMode(d.Dc, 1); // transparent
            if (d.Id == ListId)
            {
                if (d.Index == uint.MaxValue || d.Data >= (nuint)model!.Rows.Length) return;
                var row = model.Rows[(int)d.Data];
                bool selected = !row.Header && (d.State & 1) != 0;
                FillRect(d.Dc, ref d.Bounds, selected ? Win32Theme.BrushSelection : Win32Theme.BrushSurface);
                if (row.Header)
                {
                    var r = d.Bounds; r.Left += Scale(10); r.Right -= Scale(10);
                    Write(d.Dc, uiBold, row.Primary, r, Win32Theme.MutedText);
                    r.Left += Width(d.Dc, uiBold, row.Primary) + Scale(6); r.Top = (r.Top + r.Bottom) / 2; r.Bottom = r.Top + 1;
                    FillRect(d.Dc, ref r, Win32Theme.BrushBorder);
                }
                else DrawRow(d, row, selected);
            }
            else if (d.Id == PreviewId)
            {
                FillRect(d.Dc, ref d.Bounds, Win32Theme.BrushSurface); FrameRect(d.Dc, ref d.Bounds, Win32Theme.BrushBorder);
                var row = model!.Rows[selection]; var font = FaceFont(d.Dc, row.Value is null ? model.DefaultPreview : row.Face, 24, out _);
                var old = SelectObject(d.Dc, font); GetTextExtentPoint32W(d.Dc, "Ag", 2, out var extent); SelectObject(d.Dc, old);
                var r = d.Bounds; r.Left += Scale(10); r.Right -= Scale(10); r.Top += Scale(10);
                foreach (var line in model.PreviewText.Split('\n').Take(2))
                { r.Bottom = r.Top + Math.Min(extent.Y, (d.Bounds.Bottom - 2 * Scale(10)) / 2); Write(d.Dc, font, line, r, Win32Theme.Text); r.Top = r.Bottom; }
            }
        }
        finally { RestoreDC(d.Dc, saved); }
    }
    private void DrawRow(DrawItem d, FontDialogRow row, bool selected)
    {
        var mapped = FaceFont(d.Dc, row.Face, row.Symbol ? 16 : 20, out bool unavailable);
        bool ownName = false; string sample = "";
        if (!unavailable && row.Face is { } face)
        {
            if (row.Symbol)
            {
                sample = symbolSamples.TryGetValue(face.Family, out var cached) ? cached : symbolSamples[face.Family] = SymbolSample(d.Dc, mapped);
            }
            else if (!nameCoverage.TryGetValue((face.Family, row.Primary), out ownName))
                ownName = nameCoverage[(face.Family, row.Primary)] = HasNameGlyph(d.Dc, mapped, row.Primary);
        }
        var mainFont = ownName ? mapped : uiName;
        var secondFont = ownName && row.Secondary.Length > 0 ? FaceFont(d.Dc, row.Face, 14, out _) : uiFont;
        uint main = selected ? Win32Theme.SelectionText : Win32Theme.Text, gray = selected ? Win32Theme.SelectionText : Win32Theme.MutedText;
        var r = d.Bounds; r.Left += Scale(22); r.Right -= Scale(10);
        // Allocate tags from right to left to leave the text its own clipping rectangle.
        if (unavailable) Tag(UiText.FontUnavailable, gray);
        if (row.Symbol) Tag(UiText.FontSymbol, gray);
        if (!IsChecked(filter) && row.Missing) Tag(UiText.FontMissingGlyphs, gray);
        if (row.Group == UiText.FontGroupPackage) Tag(UiText.FontRecommended, main);
        if ((int)d.Data == model!.Current) Tag(UiText.FontCurrent, selected ? main : Win32Theme.Locked);
        Write(d.Dc, mainFont, row.Primary, r, main);
        if (row.Secondary.Length > 0 || sample.Length > 0)
        {
            r.Left += Width(d.Dc, mainFont, row.Primary) + Scale(12);
            if (row.Secondary.Length > 0)
            {
                Write(d.Dc, secondFont, row.Secondary, r, gray);
                r.Left += Width(d.Dc, secondFont, row.Secondary) + Scale(12);
            }
            if (sample.Length > 0 && r.Right - r.Left >= Width(d.Dc, mapped, sample)) Write(d.Dc, mapped, sample, r, gray);
        }
        if (selected && GetFocus() == list) DrawFocusRect(d.Dc, ref d.Bounds);
        void Tag(UiText key, uint color)
        {
            string label = ui[key]; int width = Width(d.Dc, uiFont, label);
            Write(d.Dc, uiFont, label, new(r.Right - width, r.Top, r.Right, r.Bottom), color, 2);
            r.Right -= width + Scale(8);
        }
    }
}
