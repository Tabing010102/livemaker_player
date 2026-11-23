using System.Text;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

/// <summary>The debug console window: log view, level filter and command input.</summary>
internal sealed unsafe partial class Win32DebugWindows
{
    private nint console, output, input, send, levelLabel, level;
    private Task<DebugReply>? changingLevel;
    private long cursor;
    private LogView? previous;

    private void CreateConsoleControls()
    {
        output = Control(console, 101, "RICHEDIT50W", "", VScroll | 4 | 0x40 | 0x800, border: true); // multiline, autoscroll, read-only
        SendMessageW(output, 0x443, 0, Rgb(23, 29, 40)); // EM_SETBKGNDCOLOR
        SendMessageW(output, 0x435, 0, 4_000_000); // EM_EXLIMITTEXT
        input = Control(console, 102, "EDIT", "", TabStop | 0x80, border: true);
        send = Control(console, 103, "BUTTON", Ui[UiText.Run], TabStop);
        levelLabel = Control(console, 104, "STATIC", Ui[UiText.Level]);
        level = Control(console, 105, "COMBOBOX", "", TabStop | VScroll | 3); // CBS_DROPDOWNLIST
        foreach (var name in Enum.GetNames<LogLevel>()) SendText(level, ComboAdd, 0, name.ToLowerInvariant());
        LayoutConsole();
    }

    /// <summary>Console-window messages after the shared ones; null falls through to DefWindowProc.</summary>
    private nint? ConsoleMessage(uint msg, nuint w, nint l)
    {
        switch (msg)
        {
            case Size: LayoutConsole(); return 0;
            case Command:
                if (l == send && w >> 16 == 0) Submit();
                else if (l == level && w >> 16 == 1) SelectLevel(); // CBN_SELCHANGE
                return 0;
        }
        return null;
    }

    /// <summary>Enter in the command box runs it, unless an IME composition owns the key.</summary>
    private bool ConsolePreTranslate(ref Message msg)
    {
        if (msg.Id != KeyDown || msg.W != 13 || msg.Window != input) return false;
        if (Composing(input)) DispatchNormally(ref msg); else Submit();
        return true;
    }

    private void LayoutConsole()
    {
        var (pad, line, gap, width, height) = Metrics(console);
        int button = Scale(78), combo = Scale(96), labelWidth = Scale(54), bottom = height - pad - line;
        Move(output, pad, pad, width, bottom - gap - pad);
        Move(levelLabel, pad, bottom + Scale(4), labelWidth, line); Move(level, pad + labelWidth, bottom, combo, line * 7);
        int left = labelWidth + combo + gap;
        Move(input, pad + left, bottom, width - left - gap - button, line); Move(send, pad + width - button, bottom, button, line);
    }
    private void ChangeVisibility()
    {
        if (IsWindowVisible(console)) ShowWindow(console, 0);
        else { ShowWindow(console, 5); SetForegroundWindow(console); SetFocus(input); Tick(); }
    }
    private void Submit()
    {
        var command = Text(input);
        if (string.IsNullOrWhiteSpace(command)) return;
        SendMessageW(output, 0x115, 7, 0); // Follow the reply (WM_VSCROLL, SB_BOTTOM).
        var task = commands.Submit(command);
        if (task.IsFaulted) log.Write(LogLevel.Error, LogSource.Console, task.Exception!.GetBaseException().Message);
        SetWindowTextW(input, ""); SetFocus(input);
    }
    private void ConsoleTick(bool languageChanged)
    {
        if (languageChanged)
        {
            SetWindowTextW(console, Ui[UiText.ConsoleTitle]); SetWindowTextW(send, Ui[UiText.Run]); SetWindowTextW(levelLabel, Ui[UiText.Level]);
            SendText(input, 0x1501, 1, Ui[UiText.EnterCommand]); // EM_SETCUEBANNER
        }
        if (!IsWindowVisible(console)) return;
        AppendLog();
        if (changingLevel is not { IsCompleted: false })
        {
            if (changingLevel?.IsFaulted == true) log.Write(LogLevel.Error, LogSource.Console, changingLevel.Exception!.GetBaseException().Message);
            changingLevel = null;
            int minimum = (int)log.View.Minimum;
            if ((int)SendMessageW(level, ComboSelection, 0, 0) != minimum) SendMessageW(level, ComboSelect, minimum, 0);
        }
    }
    private void SelectLevel()
    {
        int index = (int)SendMessageW(level, ComboSelection, 0, 0);
        if (Enum.IsDefined((LogLevel)index)) changingLevel = commands.Submit("level " + (LogLevel)index);
    }
    private static int Rgb(int r, int g, int b) => r | g << 8 | b << 16;
    private void AppendLog()
    {
        var lines = log.Read(ref cursor, ref previous, out bool reset);
        if (reset) SetWindowTextW(output, "");
        if (lines.Length == 0) return;
        var scroll = new ScrollInfo { Size = (uint)sizeof(ScrollInfo), Mask = 7 };
        var selection = new Pair(); var position = new Pair();
        SendMessageW(output, 0x434, 0, (nint)(&selection)); // EM_EXGETSEL
        bool follow = reset || selection.A == selection.B && (!GetScrollInfo(output, 1, ref scroll) || scroll.Position + scroll.Page + 1 >= scroll.Max);
        if (!follow) SendMessageW(output, 0x4dd, 0, (nint)(&position)); // EM_GETSCROLLPOS
        SendMessageW(output, SetRedraw, 0, 0);
        if (GetWindowTextLengthW(output) > 180_000)
        {
            SendMessageW(output, EditSel, 0, 60_000); SendText(output, ReplaceSel, 0, "");
            selection.A = Math.Max(0, selection.A - 60_000); selection.B = Math.Max(0, selection.B - 60_000);
        }
        SendMessageW(output, EditSel, int.MaxValue, int.MaxValue);
        // Batch consecutive lines of the same colour, especially with instruction tracing enabled.
        for (int i = 0; i < lines.Length;)
        {
            var level = lines[i].Level; var text = new StringBuilder();
            do { text.Append(lines[i++]).Append('\r'); } while (i < lines.Length && lines[i].Level == level);
            int color = level switch { LogLevel.Error => Rgb(255, 133, 128), LogLevel.Warn => Rgb(255, 210, 110),
                LogLevel.Info => Rgb(223, 233, 240), LogLevel.Debug => Rgb(119, 214, 240), _ => Rgb(176, 174, 197) };
            var format = new CharFormat { Size = (uint)sizeof(CharFormat), Mask = 0x40000000, Color = (uint)color };
            SendMessageW(output, 0x444, 1, (nint)(&format)); // EM_SETCHARFORMAT, SCF_SELECTION
            SendText(output, ReplaceSel, 0, text.ToString());
        }
        SendMessageW(output, SetRedraw, 1, 0);
        if (follow) SendMessageW(output, 0x115, 7, 0);
        else
        {
            SendMessageW(output, 0x437, 0, (nint)(&selection)); // EM_EXSETSEL
            SendMessageW(output, 0x4de, 0, (nint)(&position)); // EM_SETSCROLLPOS
        }
        InvalidateRect(output, 0, false);
    }
}
