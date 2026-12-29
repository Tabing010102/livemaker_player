using System.Globalization;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private nint console, levelLabel, level, sourceLabel, source, separator1, findBox, findUp, findDown, findCount, separator2, clear, scrollCheck, wrapCheck;
    private nint output, hintLabel, prompt, input, send, consoleStatus;
    private nint consoleFont, consoleMono, consoleBold, consoleSmall;
    private uint consoleDpi = 96;
    private int ConsoleScale(int pixels) => (int)Math.Round(pixels * consoleDpi / 96.0);

    private void CreateConsoleControls()
    {
        var controls = new CControls { Size = sizeof(CControls), Classes = 4 }; // ICC_BAR_CLASSES
        InitCommonControlsEx(ref controls);
        consoleDpi = GetDpiForWindow(console);
        SetWindowPos(console, 0, 0, 0, ConsoleScale(960), ConsoleScale(600), CNoMove | CNoZOrder | CNoActivate);
        // Creation order also supplies the dialog manager's tab and label mnemonic order.
        nint Label(int id) => Control(console, id, "STATIC", "", 0x200); // SS_CENTERIMAGE
        nint Button(int id, string title = "", bool check = false) => Control(console, id, "BUTTON", title, TabStop | (check ? 3u : 0));
        levelLabel = Label(104); level = Control(console, 105, "COMBOBOX", "", TabStop | VScroll | 3);
        sourceLabel = Label(106); source = Control(console, 107, "COMBOBOX", "", TabStop | VScroll | 3);
        separator1 = Label(108); findBox = Control(console, 109, "EDIT", "", TabStop | 0x80, border: true);
        findUp = Button(110, "↑"); findDown = Button(111, "↓"); findCount = Label(112); separator2 = Label(113);
        clear = Button(114); scrollCheck = Button(115, check: true); wrapCheck = Button(116, check: true);
        output = Control(console, 101, "RICHEDIT50W", "", TabStop | VScroll | 0x100000 | 4 | 0x40 | 0x80 | 0x100 | 0x800 | 0x2000, border: true); // ES_NOHIDESEL, READONLY, DISABLENOSCROLL
        hintLabel = Control(console, 117, "STATIC", "", 0x200 | 0x80 | 0x4000); // SS_CENTERIMAGE | SS_NOPREFIX | SS_ENDELLIPSIS
        prompt = Control(console, 118, "STATIC", "›", 0x200);
        input = Control(console, 102, "EDIT", "", TabStop | 0x80, border: true); send = Button(103);
        consoleStatus = Control(console, 119, "msctls_statusbar32", "");
        SetWindowSubclass(output, &ConsoleOutputProc, 1, 0);
        SendMessageW(output, 0x443, 0, Rgb(23, 29, 40)); SendMessageW(output, 0x435, 0, 4_000_000);
        SendMessageW(output, 0x478, 0, SendMessageW(output, 0x479, 0, 0) | 2); // Keep IMF_AUTOFONT for mixed CJK runs.
        foreach (var name in Enum.GetNames<LogLevel>()) SendText(level, ComboAdd, 0, name.ToLowerInvariant());
        CreateConsoleFonts(); CreateConsoleAccelerators(); TranslateConsole(); ApplyLogOptions();
        completionCache = new(commands.Candidates);
    }

    private void TranslateConsole()
    {
        SetWindowTextW(console, Ui[UiText.ConsoleTitle]); SetWindowTextW(levelLabel, Ui[UiText.CLevelLabel]); SetWindowTextW(sourceLabel, Ui[UiText.CSourceLabel]);
        SetWindowTextW(send, Ui[UiText.CRunButton]); SetWindowTextW(clear, Ui[UiText.CClearButton]); SetWindowTextW(scrollCheck, Ui[UiText.CScroll]); SetWindowTextW(wrapCheck, Ui[UiText.CWrapButton]);
        SendText(input, 0x1501, 1, Ui[UiText.EnterCommand]); SendText(findBox, 0x1501, 1, Ui[UiText.CFindCue]);
        SendMessageW(source, 0x14b, 0, 0); SendText(source, ComboAdd, 0, Ui[UiText.CAll]); // CB_RESETCONTENT
        foreach (var name in Enum.GetNames<LogSource>()) SendText(source, ComboAdd, 0, name);
        SyncFilters(); SetConsoleMenu(); LayoutConsole(); UpdateConsoleHint(); ShowFindCount(); UpdateStatusBar();
    }
    private void SyncFilters()
    {
        var view = log.View;
        int src = view.Source is { } s ? (int)s + 1 : 0;
        if (SendMessageW(level, ComboSelection, 0, 0) != (int)view.Minimum) SendMessageW(level, ComboSelect, (int)view.Minimum, 0);
        if (SendMessageW(source, ComboSelection, 0, 0) != src) SendMessageW(source, ComboSelect, src, 0);
    }

    private void CreateConsoleFonts()
    {
        nint Make(string face, int px, int weight = 400) => Checked(CreateFontW(-ConsoleScale(px), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, face));
        var old = (consoleFont, consoleMono, consoleBold, consoleSmall);
        consoleFont = Make("Microsoft YaHei UI", 14); consoleSmall = Make("Microsoft YaHei UI", 13); consoleBold = Make("Microsoft YaHei UI", 14, 700);
        consoleMono = Make("Cascadia Mono", 14);
        var dc = GetDC(console); var save = SelectObject(dc, consoleMono); char* face = stackalloc char[32];
        bool found = GetTextFaceW(dc, 32, face) > 0 && new string(face).Equals("Cascadia Mono", StringComparison.OrdinalIgnoreCase);
        if (!found) { SelectObject(dc, save); DeleteObject(consoleMono); consoleMono = Make("Consolas", 14); SelectObject(dc, consoleMono); }
        int cellHeight = GetTextExtentPoint32W(dc, "Mg", 2, out var extent) ? extent.B : ConsoleScale(14);
        SelectObject(dc, save); ReleaseDC(console, dc);
        foreach (var handle in new[] { levelLabel, level, sourceLabel, source, findBox, findUp, findDown, findCount, clear, scrollCheck, wrapCheck, input, send, consoleStatus })
            SendMessageW(handle, SetFont, consoleFont, 1);
        SendMessageW(output, SetFont, consoleMono, 1); SendMessageW(prompt, SetFont, consoleBold, 1); SendMessageW(hintLabel, SetFont, consoleSmall, 1);
        // Quantize to physical pixels first so every baseline lands on the same pixel grid.
        SetLogLineSpacing((int)Math.Round(Math.Round(cellHeight * 1.3) * 1440 / consoleDpi));
        DeleteFonts(old);
    }
    private static void DeleteFonts((nint Normal, nint Mono, nint Bold, nint Small) f)
    {
        foreach (var h in new[] { f.Normal, f.Mono, f.Bold, f.Small }) if (h != 0) DeleteObject(h);
    }

    private void LayoutConsole()
    {
        if (consoleStatus == 0) return;
        GetClientRect(console, out var r); SendMessageW(consoleStatus, Size, 0, 0); GetClientRect(consoleStatus, out var bar);
        int* parts = stackalloc int[4] { r.Right * 40 / 100, r.Right * 60 / 100, r.Right * 85 / 100, -1 };
        SendMessageW(consoleStatus, 0x404, 4, (nint)parts); // SB_SETPARTS
        int pad = ConsoleScale(10), gap = ConsoleScale(6), h = ConsoleScale(26), y = pad, x = pad, available = r.Right - 2 * pad;
        int line = Math.Max(1, ConsoleScale(1)), side = ConsoleScale(8), arrow = ConsoleScale(28);
        var dc = GetDC(console); var old = SelectObject(dc, consoleFont);
        int Measure(string s) { s = s.Replace("&", "", StringComparison.Ordinal); GetTextExtentPoint32W(dc, s, s.Length, out var size); return size.A; }
        int levelText = Measure(Ui[UiText.CLevelLabel]) + line, sourceText = Measure(Ui[UiText.CSourceLabel]) + line;
        int button = Math.Max(ConsoleScale(80), Measure(Ui[UiText.CClearButton]) + ConsoleScale(24)), runWidth = Math.Max(ConsoleScale(80), Measure(Ui[UiText.CRunButton]) + ConsoleScale(24));
        int scrollWidth = Measure(Ui[UiText.CScroll]) + ConsoleScale(22), wrapWidth = Measure(Ui[UiText.CWrapButton]) + ConsoleScale(22);
        int countWidth = Math.Max(Measure("888 / 888"), Measure(Ui[UiText.CNoMatch])) + line;
        SelectObject(dc, old); ReleaseDC(console, dc);
        void Put(nint control, int width, int height = 0) { Move(control, x, y, width, height == 0 ? h : height); x += width + gap; }
        void Divider(nint control) { x += side - gap; Move(control, x, y + (h - ConsoleScale(18)) / 2, line, ConsoleScale(18)); x += line + side; }
        int div = 2 * side + line, first = levelText + sourceText + ConsoleScale(200) + 3 * gap + div;
        int arrows = 2 * (arrow + gap), tools = button + scrollWidth + wrapWidth + 2 * gap;
        int room = available - first - arrows - div - tools;
        bool showCount = room - gap - countWidth >= ConsoleScale(120), twoRows = room < ConsoleScale(120);
        int findWidth = Math.Clamp(twoRows ? available - first - arrows : room - (showCount ? gap + countWidth : 0), ConsoleScale(120), ConsoleScale(220));
        foreach (var combo in new[] { level, source }) SendMessageW(combo, 0x153, -1, h - ConsoleScale(6)); // CB_SETITEMHEIGHT (selection)
        Put(levelLabel, levelText); Put(level, ConsoleScale(90), h * 7); Put(sourceLabel, sourceText); Put(source, ConsoleScale(110), h * 10); Divider(separator1);
        Put(findBox, findWidth); Put(findUp, arrow); Put(findDown, arrow);
        ShowWindow(findCount, !twoRows && showCount ? 4 : 0); if (!twoRows && showCount) Put(findCount, countWidth);
        ShowWindow(separator2, twoRows ? 0 : 4);
        if (twoRows)
        {
            y += h + gap; x = pad;
        }
        else Divider(separator2);
        Put(clear, button); Put(scrollCheck, scrollWidth); Put(wrapCheck, wrapWidth);
        if (twoRows)
        {
            int secondRoom = r.Right - pad - x;
            if (secondRoom >= countWidth)
            {
                Move(findCount, r.Right - pad - countWidth, y, countWidth, h); ShowWindow(findCount, 4);
            }
            else ShowWindow(findCount, 0);
        }
        int top = y + h + gap, commandY = r.Bottom - bar.Bottom - pad - h, hintY = commandY - gap - ConsoleScale(20), editX = pad + ConsoleScale(16) + gap;
        Move(output, pad, top, available, hintY - gap - top); Move(hintLabel, editX, hintY, r.Right - pad - editX, ConsoleScale(20));
        Move(prompt, pad, commandY, ConsoleScale(16), h); Move(input, editX, commandY, r.Right - pad - runWidth - gap - editX, h); Move(send, r.Right - pad - runWidth, commandY, runWidth, h);
    }
    private void UpdateStatusBar()
    {
        var s = snapshot; var p = s?.Player;
        string state = s is null ? "—" : Ui[s.State switch { VmState.Ready => UiText.CReady, VmState.Waiting => s.WaitingForInput ? UiText.CWaitingInput : UiText.CWaiting,
            VmState.Completed => UiText.CCompleted, VmState.Faulted => UiText.CFault, VmState.Terminated => UiText.CTerminated, _ => UiText.CRunning }];
        if (s?.Location is { } l)
        {
            var leaf = l.Script.AsSpan(l.Script.AsSpan().LastIndexOfAny('\\', '/') + 1);
            state += l.Line > 0 ? string.Create(CultureInfo.InvariantCulture, $" · {leaf}:{l.Line}") : string.Create(CultureInfo.InvariantCulture, $" · {leaf}:pc{l.Instruction}");
        }
        SendText(consoleStatus, 0x40b, 0, state); // SB_SETTEXTW
        SendText(consoleStatus, 0x40b, 1, p is null ? "—" : FormattableString.Invariant($"{p.ActualFps} FPS · {WindowCaption.SpeedLabel(p.Speed, p.SpeedIsMax, p.ActualSpeed, p.SpeedStationary)}"));
        SendText(consoleStatus, 0x40b, 2, p is null ? "—" : (p.LanguageName ?? p.Language ?? Ui[UiText.COriginal]) + " · " + (p.Font ?? Ui[UiText.DefaultFont]));
        SendText(consoleStatus, 0x40b, 3, Ui.Format(UiText.CLines, lineLengths.Count));
    }
}
