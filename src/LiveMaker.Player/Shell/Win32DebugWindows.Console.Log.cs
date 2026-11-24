using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    // RichEdit 4.1 uses one CR per paragraph in its selection offsets. Keep exactly those units,
    // including the trailing CR, rather than searching WM_GETTEXT's CRLF-expanded copy.
    private readonly StringBuilder display = new();
    private readonly Queue<int> lineLengths = [];
    private long cursor, clearedThrough;
    private LogView? previous;
    private bool autoScroll = true, wordWrap;
    private long findAfter;
    private string needle = "";
    private readonly List<int> hits = [];
    private bool noMatch;

    private void SetLogLineSpacing(int twips)
    {
        var format = new CParaFormat2 { Size = (uint)sizeof(CParaFormat2), Mask = 0x100, LineSpacingRule = 4, LineSpacing = twips }; // PFM_LINESPACING, exact
        var selection = LogSelection(); Pair scroll; SendMessageW(output, CGetScroll, 0, (nint)(&scroll));
        // Set the document default for new/rebuilt paragraphs, and reformat existing rows on DPI changes.
        SendMessageW(output, 0x447, 4, (nint)(&format)); // EM_SETPARAFORMAT, SPF_SETDEFAULT
        SendMessageW(output, EditSel, 0, -1); SendMessageW(output, 0x447, 0, (nint)(&format));
        SendMessageW(output, CExSetSel, 0, (nint)(&selection)); SendMessageW(output, CSetScroll, 0, (nint)(&scroll));
    }

    private Pair LogSelection()
    {
        Pair sel; SendMessageW(output, CExGetSel, 0, (nint)(&sel)); return sel;
    }
    private static int Rgb(int r, int g, int b) => r | g << 8 | b << 16;

    private void AppendLog()
    {
        var lines = log.Read(ref cursor, ref previous, out bool reset, clearedThrough);
        if (!reset && lines.Length == 0) return;
        var scroll = new ScrollInfo { Size = (uint)sizeof(ScrollInfo), Mask = 7 };
        var selection = LogSelection(); Pair position = default;
        // Before the first insertion RichEdit can report nPage=0 and nMax=one line height:
        // an empty buffer is at the tail regardless of this provisional scrollbar range.
        bool follow = autoScroll && selection.A == selection.B && (display.Length == 0 || !GetScrollInfo(output, 1, ref scroll) || scroll.Position + scroll.Page + 1 >= scroll.Max);
        int anchor = -1, anchorY = 0, trim = 0;
        if (!follow)
        {
            SendMessageW(output, CGetScroll, 0, (nint)(&position));
            anchor = (int)SendMessageW(output, 0xbb, SendMessageW(output, 0xce, 0, 0), 0); // EM_LINEINDEX(first visible line)
            if (anchor >= 0) anchorY = LogCharY(anchor);
        }
        SendMessageW(output, SetRedraw, 0, 0);
        if (reset) { SetWindowTextW(output, ""); display.Clear(); lineLengths.Clear(); }
        SendMessageW(output, EditSel, int.MaxValue, int.MaxValue);
        for (int i = 0; i < lines.Length;)
        {
            var severity = lines[i].Level; var batch = new StringBuilder();
            do
            {
                string text = lines[i++].DisplayText(); batch.Append(text).Append('\r'); lineLengths.Enqueue(text.Length + 1);
            } while (i < lines.Length && lines[i].Level == severity);
            display.Append(batch);
            int color = severity switch { LogLevel.Error => Rgb(255, 133, 128), LogLevel.Warn => Rgb(255, 210, 110),
                LogLevel.Info => Rgb(223, 233, 240), LogLevel.Debug => Rgb(119, 214, 240), _ => Rgb(176, 174, 197) };
            var format = new CharFormat { Size = (uint)sizeof(CharFormat), Mask = 0x40000000, Color = (uint)color };
            SendMessageW(output, 0x444, 1, (nint)(&format)); // EM_SETCHARFORMAT, SCF_SELECTION
            SendText(output, ReplaceSel, 0, batch.ToString());
        }
        if (display.Length > 180_000)
        {
            while (display.Length - trim > 120_000) trim += lineLengths.Dequeue();
            display.Remove(0, trim);
            SendMessageW(output, EditSel, 0, trim); SendText(output, ReplaceSel, 0, "");
            selection.A = Math.Max(0, selection.A - trim); selection.B = Math.Max(0, selection.B - trim);
        }
        if (follow) SendMessageW(output, EditSel, int.MaxValue, int.MaxValue);
        else SendMessageW(output, CExSetSel, 0, (nint)(&selection));
        SendMessageW(output, SetRedraw, 1, 0);
        if (follow) SendMessageW(output, 0x115, 7, 0); // WM_VSCROLL, SB_BOTTOM
        else
        {
            if (trim != 0 && !reset)
            {
                Pair now; SendMessageW(output, CGetScroll, 0, (nint)(&now));
                position.B = anchor < trim ? 0 : Math.Max(0, now.B + LogCharY(anchor - trim) - anchorY);
            }
            SendMessageW(output, CSetScroll, 0, (nint)(&position));
        }
        InvalidateRect(output, 0, false);
        if (needle.Length != 0) RecountFind();
    }
    private int LogCharY(int cp) { Pair point; SendMessageW(output, 0x426, (nint)(&point), cp); return point.B; } // EM_POSFROMCHAR (RichEdit)

    private void ClearDisplay()
    {
        clearedThrough = cursor = log.LatestSequence;
        SetWindowTextW(output, ""); display.Clear(); lineLengths.Clear(); RecountFind(); UpdateStatusBar();
    }

    private void ApplyLogOptions(bool applyWrap = true)
    {
        SendMessageW(scrollCheck, 0xf1, autoScroll ? 1 : 0, 0); SendMessageW(wrapCheck, 0xf1, wordWrap ? 1 : 0, 0); // BM_SETCHECK
        if (!applyWrap) return;
        SendMessageW(output, 0x448, 0, wordWrap ? 0 : 1); // EM_SETTARGETDEVICE: window width / no wrap
        SendMessageW(output, 0x460, 0, wordWrap ? 0 : 1); // EM_SHOWSCROLLBAR, SB_HORZ
    }

    private void ScheduleFind()
    {
        findAfter = Environment.TickCount64 + 150; SetTimer(console, CFindTimer, 150, 0);
        if (Text(findBox).Length == 0) FindChanged();
    }
    private void FindChanged(int direction = 0)
    {
        findAfter = 0; KillTimer(console, CFindTimer); needle = Text(findBox);
        RecountFind(); SelectFind(direction);
    }
    private void RecountFind()
    {
        hits.Clear();
        if (needle.Length != 0)
        {
            string text = display.ToString(); int offset = 0;
            while ((offset = text.IndexOf(needle, offset, StringComparison.OrdinalIgnoreCase)) >= 0) { hits.Add(offset); offset += needle.Length; }
        }
        ShowFindCount();
    }
    private void ShowFindCount()
    {
        noMatch = needle.Length != 0 && hits.Count == 0;
        int i = hits.BinarySearch(LogSelection().A);
        string text = noMatch ? Ui[UiText.CNoMatch] : hits.Count == 0 ? "" : FormattableString.Invariant($"{(i >= 0 ? i : ~i % hits.Count) + 1} / {hits.Count}");
        SetWindowTextW(findCount, text); InvalidateRect(findCount, 0, true);
    }
    private void SelectFind(int direction)
    {
        if (findAfter != 0) { FindChanged(direction); return; }
        if (hits.Count == 0) return;
        var sel = LogSelection(); int from = direction == 1 ? sel.B : sel.A;
        int i = hits.BinarySearch(from); i = i < 0 ? ~i : i;
        if (direction == -1) i--; // greatest position strictly before the start
        i = (i + hits.Count) % hits.Count;
        SendMessageW(output, EditSel, hits[i], hits[i] + needle.Length); SendMessageW(output, 0xb7, 0, 0); // EM_SCROLLCARET
        ShowFindCount();
    }
    private void CopyAllLog()
    {
        var sel = LogSelection(); Pair scroll;
        SendMessageW(output, CGetScroll, 0, (nint)(&scroll)); SendMessageW(output, EditSel, 0, -1); SendMessageW(output, 0x301, 0, 0);
        SendMessageW(output, CExSetSel, 0, (nint)(&sel)); SendMessageW(output, CSetScroll, 0, (nint)(&scroll));
    }
    private void FindSelection()
    {
        var sel = LogSelection(); if (sel.A == sel.B) return;
        int start = Math.Clamp(sel.A, 0, display.Length);
        string text = display.ToString(start, Math.Clamp(sel.B, start, display.Length) - start);
        SetWindowTextW(findBox, text); SetFocus(findBox); FindChanged();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint ConsoleOutputProc(nint hwnd, uint msg, nuint w, nint l, nuint id, nuint data)
    {
        if (msg == 0x7b && current is { } ui) return SendMessageW(ui.console, msg, hwnd, l); // WM_CONTEXTMENU
        return DefSubclassProc(hwnd, msg, w, l);
    }
}
