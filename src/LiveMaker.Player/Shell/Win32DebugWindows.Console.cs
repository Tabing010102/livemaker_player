using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private DebugStatus? snapshot;
    private Task<DebugStatus>? statusRequest;
    private long statusRequestedAt;
    private readonly ConsoleHistory history = new();
    private readonly List<(Task<DebugReply> Task, long Revision)> consoleReplies = [];
    private CompletionCache completionCache = null!;
    private CompletionCycle? cycle;
    private (Task<string[]> Task, CompletionWord Word, int First, int More)? pendingTab;
    private long inputRevision;
    private string? commandError;
    private ConsoleHint hint;
    private bool settingInput;

    internal nint ConsoleHandle => console;
    internal void ShowConsoleOffscreen() => PostMessageW(console, ConsoleShowOffscreen, 0, 0);

    private nint? ConsoleMessage(uint msg, nuint w, nint l)
    {
        switch (msg)
        {
            case Size: LayoutConsole(); return 0;
            case 0x24: // WM_GETMINMAXINFO
                ((CMinMax*)l)->MinTrack = new() { A = ConsoleScale(640), B = ConsoleScale(380) }; return 0;
            case 0x2e0: // WM_DPICHANGED
                consoleDpi = (uint)w & 0xffff; var r = *(Rect*)l;
                if (consoleStatus != 0) CreateConsoleFonts();
                SetWindowPos(console, 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, CNoZOrder | CNoActivate); LayoutConsole(); return 0;
            case 0x18: // WM_SHOWWINDOW
                if (w != 0) { statusRequestedAt = 0; SetTimer(console, CStatusTimer, 500, 0); } else KillTimer(console, CStatusTimer);
                break;
            case ConsoleShowOffscreen:
                SetWindowPos(console, 0, -20000, 0, ConsoleScale(960), ConsoleScale(600), CNoZOrder | CNoActivate);
                ShowWindow(console, 4); Tick(); return 0; // SW_SHOWNOACTIVATE; leave desktop focus alone
            case 0x117 when (l >> 16) == 0: RefreshPopup((nint)w); return 0; // WM_INITMENUPOPUP (except system menu)
            case 0x211: menuTracking = true; break;
            case 0x212: menuTracking = false; if (rebuildOnMenuExit) { rebuildOnMenuExit = false; SetConsoleMenu(); } break;
            case 0x7b when (nint)w == output: LogContext(l); return 0;
            case 0x138: // WM_CTLCOLORSTATIC
                if (l == separator1 || l == separator2) return Win32Theme.BrushBorder;
                if (l == hintLabel || l == findCount)
                {
                    uint color = l == findCount ? noMatch ? Win32Theme.Error : Win32Theme.Text : hint.Kind switch
                    { ConsoleHintKind.Warning => Win32Theme.Warning, ConsoleHintKind.Error => Win32Theme.Error, _ => Win32Theme.MutedText };
                    return Win32Theme.StaticColor((nint)w, color);
                }
                break;
            case Command:
                if (l == 0) { if (consoleItems.TryGetValue((int)(w & 0xffff), out var item)) RunMenu(item); }
                else ConsoleControlCommand(l, (int)(w >> 16));
                return 0;
            case ConsoleWake: Tick(); return 0;
            case ConsoleHintWake: UpdateConsoleHint(); return 0;
            case 0x82: // WM_NCDESTROY: child controls have released their fonts; Windows owns the attached HMENU.
                DeleteFonts((consoleFont, consoleMono, consoleBold, consoleSmall));
                if (accelerators != 0) DestroyAcceleratorTable(accelerators);
                break;
        }
        return null;
    }
    private void ConsoleControlCommand(nint control, int notification)
    {
        if (notification == 0x300) // EN_CHANGE (also paste, cut, undo and IME commits)
        {
            if (control == findBox) ScheduleFind();
            else if (control == input && !settingInput) { EndInputAction(); UpdateConsoleHint(); }
        }
        else if (control == input && notification == 0x200) { pendingTab = null; cycle = null; UpdateConsoleHint(); } // EN_KILLFOCUS
        else if (notification == 1 && (control == level || control == source))
        {
            int i = (int)SendMessageW(control, ComboSelection, 0, 0);
            if (control == level && Enum.IsDefined((LogLevel)i)) SubmitConsoleCommand("level " + ((LogLevel)i).ToString().ToLowerInvariant());
            else if (control == source && (i == 0 || Enum.IsDefined((LogSource)(i - 1)))) SubmitConsoleCommand("filter " + (i == 0 ? "all" : ((LogSource)(i - 1)).ToString()));
        }
        else if (notification == 0)
        {
            if (control == send) SubmitInput();
            else if (control == clear) ClearDisplay();
            else if (control == scrollCheck) { autoScroll = !autoScroll; ApplyLogOptions(applyWrap: false); }
            else if (control == wrapCheck) { wordWrap = !wordWrap; ApplyLogOptions(); }
            else if (control == findUp || control == findDown) SelectFind(control == findDown ? 1 : -1);
        }
    }

    private bool ConsolePreTranslate(ref Message msg)
    {
        if (GetAncestor(msg.Window, 2) != console) return false;
        if (msg.Id == 0x201 && msg.Window == input) { EndInputAction(); PostMessageW(console, ConsoleHintWake, 0, 0); }
        if (msg.Id is not (KeyDown or 0x104)) return false;
        int key = (int)msg.W;
        if (key is 9 or 13 or 27 or >= 0x25 and <= 0x28 && Composing(msg.Window)) { DispatchNormally(ref msg); return true; }
        bool shift = GetKeyState(16) < 0, ctrl = GetKeyState(17) < 0, alt = GetKeyState(18) < 0;
        if (key is not (9 or 16)) { EndInputAction(); PostMessageW(console, ConsoleHintWake, 0, 0); }
        else { inputRevision++; if (commandError is not null) { commandError = null; UpdateConsoleHint(); } }
        if (msg.Window == input && ctrl && !alt && key is 'C' or 'L') { DispatchNormally(ref msg); return true; }
        if (key == 'R' && ctrl && shift && !alt)
        {
            if (msg.Window == input || msg.Window == findBox || Composing(msg.Window)) { DispatchNormally(ref msg); return true; }
            if ((msg.L & (1 << 30)) != 0) return true;
        }
        if (TranslateAcceleratorW(console, accelerators, ref msg) != 0) return true;
        if (ctrl || alt) return false;
        if (msg.Window == findBox)
        {
            if (key == 13) { SelectFind(shift ? -1 : 1); return true; }
            if (key == 27) { SetWindowTextW(findBox, ""); SetFocus(output); return true; }
        }
        if (msg.Window != input) return false;
        switch (key)
        {
            case 13: SubmitInput(); return true;
            case 27: if (Text(input).Length != 0) SetWindowTextW(input, ""); return true;
            case 0x26: case 0x28: ReplaceInput(history.Browse(Text(input), key == 0x26 ? -1 : 1)); return true;
            case 9: return TabComplete(shift ? -1 : 1);
            default: return false;
        }
    }
    private void ChangeVisibility()
    {
        if (IsWindowVisible(console)) ShowWindow(console, 0);
        else { ShowWindow(console, 5); SetForegroundWindow(console); SetFocus(input); Tick(); }
    }

    private void RequestStatus()
    {
        long now = Environment.TickCount64;
        if (statusRequest is not null || statusRequestedAt != 0 && now - statusRequestedAt < 500) return;
        statusRequestedAt = now; WakeWhenReady(statusRequest = commands.Status());
    }
    private void WakeWhenReady(Task task)
    {
        var hwnd = console;
        task.ConfigureAwait(false).GetAwaiter().OnCompleted(() => { _ = task.Exception; PostMessageW(hwnd, ConsoleWake, 0, 0); });
    }
    private long consoleSession;
    private void ConsoleTick(bool languageChanged)
    {
        if (consoleStatus == 0) return;
        if (consoleSession != commands.SessionGeneration)
        {
            consoleSession = commands.SessionGeneration; cycle = null; pendingTab = null; completionCache = new(commands.Candidates);
            statusRequest = null; statusRequestedAt = 0; snapshot = null; UpdateConsoleHint();
        }
        if (languageChanged) TranslateConsole();
        bool refreshBar = false;
        if (statusRequest is { IsCompleted: true } result)
        {
            statusRequest = null;
            if (result.IsCompletedSuccessfully)
            {
                bool first = snapshot is null; snapshot = result.Result; refreshBar = true;
                if (first) SetConsoleMenu();
            }
        }
        for (int i = 0; i < consoleReplies.Count;)
        {
            var (task, revision) = consoleReplies[i]; if (!task.IsCompleted) { i++; continue; }
            consoleReplies.RemoveAt(i); statusRequestedAt = 0;
            string? error = task.IsFaulted ? task.Exception!.GetBaseException().Message : task.IsCompletedSuccessfully && !task.Result.Success ? task.Result.Text : null;
            if (task.IsFaulted) log.Write(LogLevel.Error, LogSource.Console, error!);
            if (revision == inputRevision && error is not null) { commandError = error; UpdateConsoleHint(); }
        }
        if (pendingTab is { Task.IsCompleted: true } tab)
        {
            pendingTab = null;
            if (Text(input) == tab.Word.Text && CompletionWord.At(tab.Word.Text, InputCaret()) == tab.Word)
                StartCycle(tab.Word, tab.Task.IsCompletedSuccessfully ? tab.Task.Result : [], tab.First, tab.More);
        }
        if (!IsWindowVisible(console)) return;
        AppendLog();
        if (findAfter != 0 && Environment.TickCount64 >= findAfter) FindChanged();
        if (consoleReplies.Count == 0) SyncFilters();
        if (refreshBar) UpdateStatusBar();
        RequestStatus();
    }
    private void SubmitInput()
    {
        string command = Text(input); if (string.IsNullOrWhiteSpace(command)) return;
        ReplaceInput(""); SubmitConsoleCommand(command); SetFocus(input);
    }
    private void SubmitConsoleCommand(string command)
    {
        history.Remember(command); EndInputAction(); UpdateConsoleHint();
        var task = commands.Submit(command); consoleReplies.Add((task, inputRevision)); WakeWhenReady(task);
    }
    private void EndInputAction() { inputRevision++; cycle = null; pendingTab = null; commandError = null; }
    private int InputCaret() { int end; SendMessageW(input, 0xb0, 0, (nint)(&end)); return end; } // EM_GETSEL
    private void ReplaceInput(string text, int? caret = null)
    {
        settingInput = true;
        try { SetWindowTextW(input, text); SendMessageW(input, EditSel, caret ?? text.Length, caret ?? text.Length); }
        finally { settingInput = false; }
        UpdateConsoleHint();
    }
    private bool TabComplete(int direction)
    {
        if (cycle is not null) { ApplyStep(direction); return true; }
        if (pendingTab is { } waiting) { pendingTab = (waiting.Task, waiting.Word, waiting.First, waiting.More + direction); return true; }
        var word = CompletionWord.At(Text(input), InputCaret());
        if (!word.IsDynamic) return StartCycle(word, [], direction);
        var task = completionCache.Get(word);
        if (task.IsCompletedSuccessfully) return StartCycle(word, task.Result, direction);
        pendingTab = (task, word, direction, 0); WakeWhenReady(task); return true;
    }
    private bool StartCycle(CompletionWord word, string[] dynamic, int first, int more = 0)
    {
        var choices = word.Candidates(dynamic); if (choices.Length == 0) return false;
        cycle = new(word, choices);
        if (more == 0) ApplyStep(first); else { cycle.Step(first); ApplyStep(more); }
        return true;
    }
    private void ApplyStep(int direction) { var (text, caret) = cycle!.Step(direction); ReplaceInput(text, caret); }
    private void UpdateConsoleHint()
    {
        if (input == 0) return;
        var change = ConsoleHint.For(Ui, Text(input), InputCaret(), cycle, commandError);
        if (hint == change) return;
        hint = change; SetWindowTextW(hintLabel, hint.Text); InvalidateRect(hintLabel, 0, true);
    }
}
