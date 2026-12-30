using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

[SupportedOSPlatform("windows")]
internal sealed unsafe partial class Win32Launcher(RecentGames store, ConsoleLocale ui, string logPath, Action<string> log, UiThemeMode? initialTheme = null)
{
    private const uint Style = 0xcf0000, Lv = 0x1000;
    private const int OpenId = 101, RemoveId = 102, PlayId = 1, LanguageId = 104;
    internal const int ShortcutHintId = 105;
    internal const int ThemeId = 106;
    internal const int ListId = 103;
    private readonly string className = "LiveMaker.Launcher." + Guid.NewGuid().ToString("N");
    [ThreadStatic] private static Win32Launcher? current;
    private readonly DialogSlot slot = new();
    private nint hwnd, instance, heading, list, pathLine, shortcutHint, open, remove, play, langSwitch, font, bold, shortcutFont, largeIcon, smallIcon;
    private uint dpi = 96;
    private nint themeSwitch;
    private long themeVersion;
    private string ThemeLabel => ui[UiTheme.Mode switch
    {
        UiThemeMode.Dark => UiText.ThemeBtnDark, UiThemeMode.Light => UiText.ThemeBtnLight, _ => UiText.ThemeBtnAuto
    }];
    private RecentGame[] games = [];
    private bool[] available = [];
    private bool rebuilding;
    private string? result;

    internal string? Choose(bool activate = true, Action<nint>? shown = null)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { Run(activate, shown); } catch (Exception e) { failure = e; } }) { Name = "LiveMaker launcher", IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) throw new InvalidOperationException("Launcher: " + failure.Message, failure);
        return result;
    }
    private void Run(bool activate, Action<nint>? shown)
    {
        current = this; PathNative.SetThreadDpiAwarenessContext(-4); instance = GetModuleHandleW(null);
        UiTheme.Set(initialTheme ?? PerformanceSettings.ReadTheme()); Win32Theme.Prepare();
        var init = new PathNative.Point { X = 8, Y = 1 }; InitCommonControlsEx(ref init);
        try
        {
            if (Environment.ProcessPath is { } exe) ExtractIconExW(exe, 0, out largeIcon, out smallIcon, 1);
            fixed (char* name = className)
            {
                var cls = new WindowClass { Name = name, Instance = instance, Proc = &Proc, Cursor = LoadCursorW(0, 32512), Icon = largeIcon != 0 ? largeIcon : LoadIconW(0, 32512), Brush = GetSysColorBrush(15) };
                if (RegisterClassW(ref cls) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            SystemParametersInfoW(0x30, 0, out var work, 0); // SPI_GETWORKAREA (primary monitor)
            hwnd = Check(PathNative.CreateWindowExW(0, className, "LiveMaker Player", Style, activate ? work.Left : -20000, work.Top, 1, 1, 0, 0, instance, 0));
            if (smallIcon != 0) SendMessageW(hwnd, 0x80, 0, smallIcon);
            dpi = GetDpiForWindow(hwnd); var size = Outer(640, 424);
            PathNative.SetWindowPos(hwnd, 0, activate ? (work.Left + work.Right - size.X) / 2 : -20000, (work.Top + work.Bottom - size.Y) / 2, size.X, size.Y, 0x14);
            heading = Control("STATIC", ui[UiText.PathRecent], 0x200); CreateListControl();
            pathLine = Control("STATIC", "", 0x8000 | 0x200 | 0x80); // SS_PATHELLIPSIS | CENTERIMAGE | NOPREFIX
            shortcutHint = Control("STATIC", ui[UiText.LauncherShortcuts], 0x4280, ShortcutHintId); // SS_ENDELLIPSIS | SS_CENTERIMAGE | SS_NOPREFIX
            open = Control("BUTTON", ui[UiText.PathOpen], 0x10000, OpenId); remove = Control("BUTTON", ui[UiText.PathRemoveRecent], 0x10000, RemoveId);
            play = Control("BUTTON", ui[UiText.PathPlay], 0x10001, PlayId);
            themeSwitch = Control("BUTTON", ThemeLabel, 0x10000, ThemeId); langSwitch = Control("BUTTON", ui.Select("中文", "EN"), 0x10000, LanguageId);
            using var watch = new Win32Theme.Watch(hwnd);
            SetHeaders(insert: true); Refont(); Refresh(0); DragAcceptFiles(hwnd, true);
            themeVersion = UiTheme.Version; Win32Theme.ApplyWindow(hwnd);
            ShowWindow(hwnd, activate ? 5 : 4);
            if (activate) { PathNative.SetForegroundWindow(hwnd); SetFocus(list); }
            if (shown != null) PathNative.PostMessageW(hwnd, 0x8159, 0, 0);
            while (PathNative.GetMessageW(out var m, 0, 0, 0) > 0)
            {
                if (m.Window == hwnd && m.Id == 0x8159) { shown?.Invoke(hwnd); continue; }
                bool ime = m.Id is 0x100 or 0x104 && m.W is 9 or 13 or 27 or >= 0x21 and <= 0x28 && Composing(m.Window);
                if (!ime && (Key(m) || IsDialogMessageW(hwnd, ref m))) continue;
                PathNative.TranslateMessage(ref m); PathNative.DispatchMessageW(ref m);
            }
        }
        finally
        {
            if (hwnd != 0) { Win32Theme.ReleaseClassBrush(hwnd); PathNative.DestroyWindow(hwnd); }
            UnregisterClassW(className, instance);
            if (font != 0) DeleteObject(font); if (bold != 0) DeleteObject(bold); if (shortcutFont != 0) DeleteObject(shortcutFont);
            if (largeIcon != 0) DestroyIcon(largeIcon); if (smallIcon != 0) DestroyIcon(smallIcon); current = null;
        }
    }
    private static nint Check(nint h) => h != 0 ? h : throw new Win32Exception(Marshal.GetLastWin32Error());
    private nint Control(string cls, string text, uint style, int id = 0, uint ex = 0) => Check(PathNative.CreateWindowExW(ex, cls, text, 0x50000000 | style, 0, 0, 1, 1, hwnd, id, instance, 0));
    private int S(int n) => (int)Math.Round(n * dpi / 96d);
    private PathNative.Point Outer(int width, int height)
    {
        var r = new PathNative.Rect { Right = S(width), Bottom = S(height) }; AdjustWindowRectExForDpi(ref r, Style, false, 0, dpi);
        return new() { X = r.Right - r.Left, Y = r.Bottom - r.Top };
    }
    private void Refont()
    {
        var old = (font, bold, shortcutFont);
        nint Make(int weight, int height = 14) => CreateFontW(-S(height), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, "Microsoft YaHei UI");
        font = Make(400); bold = Make(700); shortcutFont = Make(400, 12);
        foreach (var h in new[] { list, SendMessageW(list, Lv + 31, 0, 0), heading, pathLine, shortcutHint, open, remove, play, themeSwitch, langSwitch })
            SendMessageW(h, 0x30, h == heading ? bold : h == shortcutHint ? shortcutFont : font, 1);
        if (old.font != 0) DeleteObject(old.font); if (old.bold != 0) DeleteObject(old.bold); if (old.shortcutFont != 0) DeleteObject(old.shortcutFont);
    }
    private void Layout()
    {
        if (play == 0) return;
        GetClientRect(hwnd, out var r); int pad = S(10), gap = S(6), width = r.Right - 2 * pad;
        int shortcutHintY = r.Bottom - pad - S(18), buttons = shortcutHintY - gap - S(26), path = buttons - gap - S(20), listH = path - gap - S(36);
        void Place(nint h, int x, int y, int w, int height) => PathNative.SetWindowPos(h, 0, x, y, Math.Max(1, w), Math.Max(1, height), 0x14);
        int languageWidth = S(48), languageX = r.Right - pad - languageWidth;
        Place(langSwitch, languageX, pad, languageWidth, S(22));
        Place(list, pad, S(36), width, listH); Place(pathLine, pad, path, width, S(20)); Place(shortcutHint, pad, shortcutHintY, width, S(18));
        GetClientRect(list, out var lc); int c = S(136), rest = Math.Max(S(380), lc.Right - c); int a = Math.Max(S(240), rest * 62 / 100), b = Math.Max(S(140), rest - a);
        SendMessageW(list, Lv + 30, 0, a); SendMessageW(list, Lv + 30, 1, b); SendMessageW(list, Lv + 30, 2, c);
        nint dc = GetDC(hwnd), old = SelectObject(dc, font);
        int W(UiText id) { string text = ui[id].Replace("&", "", StringComparison.Ordinal); GetTextExtentPoint32W(dc, text, text.Length, out var size); return Math.Max(S(80), size.X + S(24)); }
        try
        {
            string label = ThemeLabel; GetTextExtentPoint32W(dc, label, label.Length, out var size);
            int themeWidth = Math.Max(S(68), size.X + S(20)), themeX = languageX - gap - themeWidth;
            Place(themeSwitch, themeX, pad, themeWidth, S(22)); Place(heading, pad, pad, themeX - gap - pad, S(22));
            int ow = W(UiText.PathOpen), pw = W(UiText.PathPlay); Place(open, pad, buttons, ow, S(26)); Place(remove, pad + ow + gap, buttons, W(UiText.PathRemoveRecent), S(26)); Place(play, r.Right - pad - pw, buttons, pw, S(26));
        }
        finally { SelectObject(dc, old); ReleaseDC(hwnd, dc); }
    }
    private int Selected => (int)SendMessageW(list, Lv + 12, -1, 2);
    private void Refresh(int select)
    {
        rebuilding = true; games = store.Read(); available = games.Select(g => g.Exists).ToArray(); SendMessageW(list, Lv + 9, 0, 0);
        for (int i = 0; i < games.Length; i++)
        {
            var g = games[i]; string[] cells = [g.Title, g.Translation ?? ui[UiText.COriginal], g.TimeLabel(ui, DateTime.Today)];
            for (int j = 0; j < cells.Length; j++) fixed (char* s = cells[j])
            { var item = new Item { Mask = 1, Row = i, Sub = j, Text = s }; SendMessageW(list, Lv + (j == 0 ? 77u : 116u), i, (nint)(&item)); }
        }
        if (games.Length > 0) { var item = new Item { State = 3, StateMask = 3 }; SendMessageW(list, Lv + 43, Math.Min(select, games.Length - 1), (nint)(&item)); }
        rebuilding = false; Layout(); Selection();
    }
    private void Selection()
    {
        int i = Selected; var g = (uint)i < games.Length ? games[i] : null;
        bool exists = g != null && (available[i] = g.Exists); string text = g is null ? "" : exists ? g.Path : ui.Format(UiText.PathMissingGame, g.Path);
        SetWindowTextW(pathLine, text); EnableWindow(remove, g != null); EnableWindow(play, exists);
    }
    private void SetHeaders(bool insert)
    {
        if (!insert)
        {
            for (int i = 2; i >= 0; i--) SendMessageW(list, Lv + 28, i, 0); // LVM_DELETECOLUMN
            insert = true;
        }
        foreach (var (id, i) in new[] { UiText.PathGame, UiText.PathTranslation, UiText.PathLastPlayed }.Select((v, i) => (v, i)))
            fixed (char* p = ui[id])
            {
                var c = new Column { Mask = 4, Text = p }; SendMessageW(list, Lv + (insert ? 97u : 96u), i, (nint)(&c));
                var header = SendMessageW(list, Lv + 31, 0, 0); var item = new HeaderItem { Mask = 2, Text = p, Capacity = 256 };
                SendMessageW(header, 0x120c, i, (nint)(&item)); // HDM_SETITEMW keeps relabeling explicit.
            }
    }
    private void CreateListControl()
    {
        list = Control("SysListView32", "", 0x10000 | 1 | 4 | 8, ListId, 0x200);
        SendMessageW(list, Lv + 54, 0, 0x10020); SetWindowTheme(list, "Explorer", null);
    }
    private void Relabel()
    {
        SetWindowTextW(heading, ui[UiText.PathRecent]); SetWindowTextW(open, ui[UiText.PathOpen]); SetWindowTextW(shortcutHint, ui[UiText.LauncherShortcuts]);
        SetWindowTextW(remove, ui[UiText.PathRemoveRecent]); SetWindowTextW(play, ui[UiText.PathPlay]); SetWindowTextW(langSwitch, ui.Select("中文", "EN"));
        SetWindowTextW(themeSwitch, ThemeLabel);
        PathNative.DestroyWindow(list); CreateListControl(); PathNative.SetWindowPos(list, heading, 0, 0, 0, 0, 0x13); SetHeaders(insert: true); Refont();
        Win32Theme.ApplyWindow(hwnd);
    }
    private static bool Composing(nint h)
    { nint im = ImmGetContext(h); if (im == 0) return false; try { return ImmGetCompositionStringW(im, 8, 0, 0) > 0; } finally { ImmReleaseContext(h, im); } }
    private bool Key(PathNative.Message m)
    {
        if (m.Id != 0x100) return false;
        switch (m.W)
        {
            case 27: PostQuitMessage(0); return true;
            case 13 when m.Window == list || m.Window == hwnd: Play(); return true;
            case 0x2e: Remove(); return true;
            case 'O' when GetKeyState(0x11) < 0: Browse(); return true;
            default: return false;
        }
    }
    private void Remove() { int i = Selected; if ((uint)i < games.Length) { store.Remove(games[i].Path); Refresh(i); } }
    private void Play() { int i = Selected; if ((uint)i < games.Length) { Selection(); if (available[i]) Start(games[i].Path); } }
    private void Browse() { if (Win32PathDialogs.Modal(hwnd, new(PathPurpose.Game, ui.Chinese), slot) is { } path) Start(path); }
    private void Start(string path, bool drop = false)
    {
        try
        {
            if (drop && !GameOpening.GameExtension(path) && !Directory.Exists(path)) { NotGame(); return; }
            GameOpening.Probe(path); result = Path.GetFullPath(path); PostQuitMessage(0);
        }
        catch (Exception e)
        {
            log($"{path}: {e}");
            if (drop && Directory.Exists(path) && e is FileNotFoundException) { NotGame(); return; }
            GameOpening.Fault(new(path) { ConsoleLanguage = ui.Code }, e, logPath, (title, text) => PathNative.MessageBoxW(hwnd, text, title, 0x10));
        }
        void NotGame() => PathNative.MessageBoxW(hwnd, ui.Format(UiText.PathNotGame, Path.GetFileName(path)), "LiveMaker Player", 0x10);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Proc(nint h, uint msg, nuint w, nint l)
    {
        if (current is { } app && h == app.hwnd)
        {
            try { if (app.Handle(msg, w, l) is { } r) return r; }
            catch (Exception e) { app.Failure(e); }
        }
        return DefWindowProcW(h, msg, w, l);
    }
    private void Failure(Exception e) { log(e.ToString()); PathNative.MessageBoxW(hwnd, ui.Format(UiText.Failure, e.Message), "LiveMaker Player", 0x10); }
    private nint? Handle(uint msg, nuint w, nint l)
    {
        switch (msg)
        {
            case 0x10: PostQuitMessage(0); return 0;
            case 5: Layout(); return 0;
            case 0x24: ((MinMax*)l)->MinTrack = Outer(520, 344); return 0;
            case 0x2e0:
                dpi = (uint)(w & 0xffff); var r = *(PathNative.Rect*)l; if (play != 0) Refont();
                PathNative.SetWindowPos(hwnd, 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x14); Layout(); return 0;
            case 0x111:
                switch ((int)(w & 0xffff)) { case OpenId: Browse(); break; case RemoveId: Remove(); break; case PlayId: Play(); break; case LanguageId: ToggleLanguage(); break; case ThemeId: ThemeMenu(); break; case 2: PostQuitMessage(0); break; } return 0;
            case Win32Theme.RefreshMessage: RefreshTheme(); return 0;
            case 0x7b when (nint)w == list:
                ShowContextMenu(l); return 0;
            case 0x138 when l == pathLine || l == shortcutHint:
                int selected = Selected;
                bool missing = l == pathLine && (uint)selected < available.Length && !available[selected];
                return Win32Theme.StaticColor((nint)w, missing ? Win32Theme.Error : Win32Theme.MutedText);
            case 0x4e when ((Header*)l)->Window == list:
                switch (((Header*)l)->Code)
                {
                    case -101 when !rebuilding: Selection(); break;
                    case -3: Play(); break;
                    case -12:
                        var draw = (ListDraw*)l; if (draw->Stage == 1) return games.Length == 0 ? 0x10 : 0x20;
                        if (draw->Stage == 2 && games.Length == 0)
                        {
                            string cue = ui[UiText.PathEmptyRecent] + "\r\n" + ui[UiText.PathEmptyHelp];
                            var dc = draw->Dc; var old = SelectObject(dc, font); GetClientRect(list, out var box); var size = box;
                            uint flags = 1 | 0x10 | 0x800; DrawTextW(dc, cue, -1, ref size, flags | 0x400); // CENTER, WORDBREAK, NOPREFIX, CALCRECT
                            box.Top = (box.Bottom - size.Bottom) / 2; SetTextColor(dc, Win32Theme.MutedText); SetBkColor(dc, Win32Theme.SurfaceBg);
                            DrawTextW(dc, cue, -1, ref box, flags); SelectObject(dc, old);
                        }
                        if (draw->Stage == 0x10001 && draw->Item < (nuint)available.Length)
                        {
                            bool picked = Win32Theme.ListSelection(list, draw->Item, ref draw->State, ref draw->Color, ref draw->Background);
                            if (!available[(int)draw->Item]) draw->Color = Win32Theme.MutedText;
                            if (picked) return 2; // CDRF_NEWFONT
                        }
                        return 0;
                }
                break;
            case 0x233:
                try { int n = (int)DragQueryFileW(w, 0, null, 0); if (n > 0) { var buf = new char[n + 1]; fixed (char* p = buf) DragQueryFileW(w, 0, p, (uint)buf.Length); Start(new(buf, 0, n), drop: true); } }
                finally { DragFinish(w); } return 0;
        }
        return Win32Theme.HandleWindowMessage(hwnd, msg, w, l);
    }
    private void RefreshTheme()
    {
        if (themeVersion == UiTheme.Version) return;
        SetWindowTextW(themeSwitch, ThemeLabel); Layout();
        Win32Theme.RefreshIfChanged(hwnd, ref themeVersion);
    }
    private void ThemeMenu()
    {
        nint menu = Check(CreatePopupMenu());
        try
        {
            AppendMenuW(menu, 0, 1, ui[UiText.ThemeAuto]); AppendMenuW(menu, 0, 2, ui[UiText.ThemeLight]); AppendMenuW(menu, 0, 3, ui[UiText.ThemeDark]);
            CheckMenuRadioItem(menu, 1, 3, (uint)UiTheme.Mode + 1, 0);
            GetClientRect(themeSwitch, out var rect);
            var point = new PathNative.Point { Y = rect.Bottom }; ClientToScreen(themeSwitch, ref point);
            int choice = TrackPopupMenuEx(menu, 0x102, point.X, point.Y, hwnd, 0);
            if (choice is >= 1 and <= 3) SelectTheme((UiThemeMode)(choice - 1));
        }
        finally { DestroyMenu(menu); }
    }
    internal void SelectTheme(UiThemeMode mode)
    {
        UiTheme.Set(mode); RefreshTheme(); PerformanceSettings.SaveTheme(mode);
    }
    private void ToggleLanguage()
    {
        int selected = Math.Max(0, Selected); ui.Chinese = !ui.Chinese; Relabel(); Refresh(selected);
    }
    private int ContextSelection(nint messagePoint)
    {
        if (messagePoint != -1)
        {
            var point = new PathNative.Point { X = (short)(long)messagePoint, Y = (short)((long)messagePoint >> 16) };
            ScreenToClient(list, ref point);
            var hit = new HitInfo { Point = point }; int index = (int)SendMessageW(list, Lv + 57, 0, (nint)(&hit));
            if (index < 0 || index >= games.Length) return -1;
            var state = new Item { State = 3, StateMask = 3 }; SendMessageW(list, Lv + 43, index, (nint)(&state)); Selection(); return index;
        }
        return GetFocus() == list || IsChild(hwnd, GetFocus()) ? Selected : -1;
    }
    private void ShowContextMenu(nint messagePoint)
    {
        int index = ContextSelection(messagePoint); if ((uint)index >= games.Length) return;
        var game = games[index]; bool exists = game.Exists; bool folder = File.Exists(game.Path) || Directory.Exists(game.Path);
        nint menu = CreatePopupMenu();
        try
        {
            AppendMenuW(menu, exists ? 0u : 1u, 1, ui[UiText.PathPlay]);
            AppendMenuW(menu, folder ? 0u : 1u, 2, ui[UiText.PathOpenFolder]);
            AppendMenuW(menu, 0, 3, ui[UiText.PathCopyPath]); AppendMenuW(menu, 0x800u, 0, null);
            AppendMenuW(menu, 0, 4, ui[UiText.PathRemoveRecent]);
            var point = new PathNative.Point { X = (short)(long)messagePoint, Y = (short)((long)messagePoint >> 16) };
            if (messagePoint == -1)
            {
                var rect = new PathNative.Rect(); SendMessageW(list, Lv + 14, Selected, (nint)(&rect));
                point = new() { X = rect.Left, Y = rect.Bottom }; ClientToScreen(list, ref point);
            }
            int picked = TrackPopupMenuEx(menu, 0x102, point.X, point.Y, hwnd, 0);
            switch (picked) { case 1: Play(); break; case 2: OpenFolder(game.Path); break; case 3: CopyPath(game.Path); break; case 4: Remove(); break; }
        }
        finally { DestroyMenu(menu); }
    }
    private void OpenFolder(string path)
    {
        string? folder = Directory.Exists(path) ? path : File.Exists(path) ? Path.GetDirectoryName(path) : null;
        if (string.IsNullOrEmpty(folder)) return;
        try { Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { log(e.ToString()); }
    }
    private static unsafe void CopyPath(string value)
    {
        if (!OpenClipboard(0)) return;
        nint memory = 0;
        try
        {
            memory = GlobalAlloc(0x42, (nuint)((value.Length + 1) * sizeof(char))); if (memory == 0) return;
            char* destination = (char*)GlobalLock(memory); if (destination == null) return;
            value.AsSpan().CopyTo(new Span<char>(destination, value.Length)); destination[value.Length] = '\0'; GlobalUnlock(memory);
            if (EmptyClipboard() && SetClipboardData(13, memory) != 0) memory = 0;
        }
        finally { if (memory != 0) GlobalFree(memory); CloseClipboard(); }
    }
}
