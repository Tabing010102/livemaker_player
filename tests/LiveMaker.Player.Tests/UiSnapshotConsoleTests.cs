using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

public sealed class UiSnapshotConsoleTests
{
    [Fact]
    public void CaptureConsoleAndMenusWithoutActivatingAWindow()
    {
        string? root = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(root)) Capture(root);
        else Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for the offscreen F3 snapshots.");
    }

    private sealed class SamplePlayer(string path) : IDebugPlayer
    {
        public DebugPlayerStatus Status() => ConsoleInteractionTests.ExamplePlayer(path) with
        {
            FontScale = 110,
            AssetPacks = [new AssetPackMount("pack&one", Path.Combine(path, "media-pack"), Path.Combine(path, "media-pack"), MediaOverrideManifest.Default)]
        };
        public IEnumerable<string> Candidates(string command) => command == "font" ? ["Microsoft YaHei", "SimHei", "MS Gothic"] : [];
        public string Execute(CommandSpec command, string? argument, ConsoleLocale ui, string? operand = null) => command.Name == "reload" ? throw new FormatException("first line\nsecond line") : command.Name;
    }
    private sealed class LogClock : TimeProvider
    {
        private int line;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 11, 24, 7, 3, 56, TimeSpan.Zero).AddMilliseconds(411 + Interlocked.Increment(ref line) * 17);
    }

    [SupportedOSPlatform("windows")]
    internal static void Capture(string root, bool darkPairOnly = false)
    {
        Directory.CreateDirectory(root);
        using var file = File.CreateText(Path.Combine(darkPairOnly ? TestArtifacts.DirectoryFor("theme-console") : root, "console-snapshot.log"));
        var log = new PlayerLog(file, clock: new LogClock()) { View = new(LogLevel.Trace) };
        var port = new DebugCommandQueue { Locale = new(true) };
        var scripts = new MemoryScriptSource(); var script = new LsbScript(); script.Commands.Add(new() { Type = CommandType.Comment, LineNumber = 42 }); scripts.Add("本編.lsb", script);
        using var vm = new LmVm(scripts); vm.Start("本編.lsb"); vm.Update(0, 1);
        using var ray = new RaylibLog(log);
        using var session = new DebugSession(vm, port, log, () => { }) { Player = new SamplePlayer(root), RayLog = ray };
        log.Write(LogLevel.Info, LogSource.Player, "LiveMaker 3 · Debug session");
        log.Write(LogLevel.Debug, LogSource.Resource, "Archive opened: game.dat");
        log.Write(LogLevel.Trace, LogSource.Script, "Jump 本編.lsb:42");
        log.Write(LogLevel.Info, LogSource.Media, "FBO: [ID 3] Framebuffer object created successfully · 800 × 600 pixels, RGBA8 color attachment and depth renderbuffer");
        log.Write(LogLevel.Info, LogSource.Audio, "Stream initialized · 48000 Hz, stereo");
        log.Write(LogLevel.Debug, LogSource.Script, "page: 風が吹いている。");
        log.Write(LogLevel.Info, LogSource.Resource, "译文包：zh-Hans · 简体中文\n字体：SimHei");
        log.Write(LogLevel.Warn, LogSource.Resource, "Font fallback: Japanese glyphs → MS Gothic");
        log.Write(LogLevel.Trace, LogSource.VM, "dispatch: OnClick → 本編.lsb:42");
        log.Write(LogLevel.Debug, LogSource.Media, "Framebuffer resized: 800 × 600");
        log.Write(LogLevel.Info, LogSource.Save, "Slot 1 · 已保存");
        log.Write(LogLevel.Error, LogSource.VM, "Sample diagnostic: unknown property\n本編.lsb:42 [pc=7]");
        log.Write(LogLevel.Warn, LogSource.Audio, "Sample sound unavailable; continuing");
        log.Write(LogLevel.Trace, LogSource.Script, "TextIns: 本編.lsb:42");
        log.Write(LogLevel.Info, LogSource.Console, port.Locale[UiText.Ready]);
        _ = port.Submit("level trace"); session.RunPending();

        using var windows = new Win32DebugWindows(port, log); nint hwnd = windows.ConsoleHandle;
        var module = new StringBuilder(512); GetModuleFileNameW(GetClassLongPtrW(GetDlgItem(hwnd, 119), -16), module, module.Capacity);
        Assert.True(FileVersionInfo.GetVersionInfo(module.ToString()).FileMajorPart >= 6, "Snapshot must use the Player's common-controls v6 theme: " + module);
         nint edit = GetDlgItem(hwnd, 102), find = GetDlgItem(hwnd, 109), hint = GetDlgItem(hwnd, 117), output = GetDlgItem(hwnd, 101), count = GetDlgItem(hwnd, 112), clear = GetDlgItem(hwnd, 114);
        windows.ShowConsoleOffscreen();
        void Until(Func<bool> done, string stage)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 5000) { session.RunPending(); if (done()) return; Thread.Sleep(10); }
            long cursor = 0; LogView? view = null;
            var tail = log.Read(ref cursor, ref view, out _).TakeLast(5).Select(line => line.DisplayText());
            Assert.Fail($"Console did not reach {stage}: {Text(hint)} / {Text(count)} / {Text(edit)}.\n{string.Join('\n', tail)}");
        }
        Until(() => Text(output).Contains("> level trace", StringComparison.Ordinal) && (GetMenuState(GetMenu(hwnd), 1, 0x400) & 3) == 0, "initial snapshot");
        void Input(string text)
        {
            SetWindowTextW(edit, text); SendMessageW(edit, 0xb1, text.Length, text.Length);
            PostMessageW(edit, 0x100, 0x23, 0); // End: real edit caret + hint update, directed only to our offscreen edit.
        }
        void Image(string name) => SaveWindow(hwnd, Path.Combine(root, (darkPairOnly ? "dark-" : "") + name));
        Input("font pi"); Until(() => Text(hint).Contains("【pick|cancel|list|next|prev|default|NAME】", StringComparison.Ordinal), "Chinese usage hint");
        int pitch = CheckRowPitch(output);
        Image("console-zh.png"); DumpMenus(hwnd, port.Locale, Path.Combine(root, "console-menus-zh.txt"));
        string zhMenus = File.ReadAllText(Path.Combine(root, "console-menus-zh.txt"));
        Assert.Contains("1: pack&&one", zhMenus, StringComparison.Ordinal);
        Assert.Contains("移除此替换包(&R)", zhMenus, StringComparison.Ordinal);
        Assert.Contains("声音（100%）", zhMenus, StringComparison.Ordinal);
        Assert.Contains("静音(&M)\tCtrl+M", zhMenus, StringComparison.Ordinal);
        Assert.Contains("重新启动游戏(&R)…\tCtrl+Shift+R", zhMenus, StringComparison.Ordinal);
        Assert.Contains("省内存模式（重启播放器后生效）", zhMenus, StringComparison.Ordinal);
        var rows = File.ReadAllLines(Path.Combine(root, "console-menus-zh.txt")).SkipWhile(s => !s.Contains("字号（110%）", StringComparison.Ordinal)).Take(4).ToArray();
        Assert.Equal(["字号（110%）", "[ ] 放大 5%", "[ ] 缩小 5%", "[ ] 恢复 100%"], rows.Select(s => s.Trim()));
        if (!darkPairOnly) File.WriteAllLines(Path.Combine(root, "font-scale-menu-zh.txt"), rows);
        var english = port.Submit("lang en"); session.RunPending(); Assert.True(english.IsCompletedSuccessfully);
        Until(() => Text(hwnd).EndsWith("Debug Console", StringComparison.Ordinal) && Text(hint).Contains("Shortcut", StringComparison.Ordinal), "English UI");
        Input("perf 2"); Until(() => Text(hint).StartsWith("perf [【next|off|1|2|3|record】 [5..600|stop]]", StringComparison.Ordinal), "English performance hint");
        Assert.Equal(pitch, CheckRowPitch(output));
        Image("console-en.png");
        // Let the menu read the post-command snapshot (asynchronous and independent of the UI locale).
        Until(() => IsEnglishMenuChecked(hwnd), "English language radio"); DumpMenus(hwnd, port.Locale, Path.Combine(root, "console-menus-en.txt"));
        string enMenus = File.ReadAllText(Path.Combine(root, "console-menus-en.txt"));
        Assert.Contains("1: pack&&one", enMenus, StringComparison.Ordinal);
        Assert.Contains("&Remove this pack", enMenus, StringComparison.Ordinal);
        Assert.Contains("Audio (100%)", enMenus, StringComparison.Ordinal);
        Assert.Contains("&Mute\tCtrl+M", enMenus, StringComparison.Ordinal);
        Assert.Contains("&Restart game…\tCtrl+Shift+R", enMenus, StringComparison.Ordinal);
        Assert.Contains("Memory saver (after restarting Player)", enMenus, StringComparison.Ordinal);
        if (darkPairOnly)
        {
            Assert.Contains("界面主题", zhMenus, StringComparison.Ordinal); Assert.Contains("[x] 深色", zhMenus, StringComparison.Ordinal);
            Assert.Contains("Interface theme", enMenus, StringComparison.Ordinal); Assert.Contains("[x] Dark", enMenus, StringComparison.Ordinal);
            return;
        }
        _ = port.Submit("lang zh"); session.RunPending(); Until(() => Text(hwnd).EndsWith("调试控制台", StringComparison.Ordinal), "Chinese UI");
        Input("font pi"); Until(() => Text(hint).StartsWith("font 【", StringComparison.Ordinal), "font usage");
        SetWindowTextW(find, "本編"); Until(() => Text(count).EndsWith("/ 4", StringComparison.Ordinal), "search count");
        PostMessageW(find, 0x100, 13, 0); Until(() => Text(count) == "2 / 4", "next match");
        var range = Marshal.AllocHGlobal(8);
        try { SendMessageW(output, 0x434, 0, range); Assert.Equal(2, Marshal.ReadInt32(range, 4) - Marshal.ReadInt32(range)); }
        finally { Marshal.FreeHGlobal(range); }
        Image("console-find.png");
        SetWindowTextW(find, ""); Input("font ");
        Until(() => Text(hint).StartsWith("font 【", StringComparison.Ordinal), "font argument");
         for (int i = 0; i < 3; i++) PostMessageW(edit, 0x100, 9, 0);
         Until(() => Text(hint).Contains("[list]", StringComparison.Ordinal) && Text(edit) == "font list", "Tab cycle"); Image("console-completion.png");
         SetWindowTextW(find, "本編"); Until(() => Text(count).EndsWith("/ 4", StringComparison.Ordinal), "restored search count");
         Input("speed 1"); Until(() => Text(hint).StartsWith("speed 【", StringComparison.Ordinal), "speed argument");
         int dpi = (int)GetDpiForWindow(hwnd);
         SetWindowPos(hwnd, 0, -20000, 0, 640 * dpi / 96, 380 * dpi / 96, 0x14); // no activation or z-order change
         Until(() => IsWindowVisible(count) && Text(count).Contains('/', StringComparison.Ordinal), "narrow layout search count"); Image("console-narrow.png");
         Assert.True(GetWindowRect(count, out var countRect)); Assert.True(GetWindowRect(clear, out var clearRect));
         Assert.Equal(clearRect.Top, countRect.Top);
         Assert.True(GetWindowRect(hwnd, out var narrowRect) && countRect.Right <= narrowRect.Right,
             "The narrow two-row toolbar must keep its match count on the second row.");
        Assert.True(GetWindowRect(hwnd, out var rect) && rect.Right < 0);

        // Exercise the real accelerator/command dispatch and the RichEdit's wrapping/clear behavior.
        // Only post to this window; never activate the game, set desktop focus or use the system clipboard.
        PostMessageW(edit, 0x100, 0x7a, 0); Until(() => Text(output).Contains("> full", StringComparison.Ordinal), "F11 accelerator");
        PostMessageW(edit, 0x100, 0x73, 0); Until(() => Text(output).Contains("> perf next", StringComparison.Ordinal), "nested F4 accelerator");
        PostMessageW(edit, 0x100, 0x78, 0); Until(() => Text(hint) == "first line", "command error");
        PostMessageW(edit, 0x100, 0x23, 0); Until(() => Text(hint).StartsWith("speed ", StringComparison.Ordinal), "dismissed error");
        PostMessageW(hwnd, 0x111, 114, GetDlgItem(hwnd, 114)); Until(() => Text(output).Length == 0, "clear");
        _ = port.Submit("filter Media"); session.RunPending();
        log.Write(LogLevel.Info, LogSource.Media, new string('W', 250)); Until(() => Text(output).Contains(new string('W', 250), StringComparison.Ordinal), "filtered rebuild");
        Assert.DoesNotContain("Framebuffer", Text(output), StringComparison.Ordinal); var unwrapped = SendMessageW(output, 0xba, 0, 0);
        PostMessageW(hwnd, 0x111, 116, GetDlgItem(hwnd, 116)); Until(() => SendMessageW(output, 0xba, 0, 0) > unwrapped, "word wrap");
        PostMessageW(hwnd, 0x111, 116, GetDlgItem(hwnd, 116)); Until(() => SendMessageW(output, 0xba, 0, 0) == unwrapped, "horizontal scroll");
        log.Write(LogLevel.Info, LogSource.Media, "ASCII\n本編 · 中文\nASCII\n한글\nend of spacing sample");
        Until(() => Text(output).Contains("end of spacing sample", StringComparison.Ordinal), "mixed-script append after clear and rebuild");
        Assert.Equal(pitch, CheckRowPitch(output));
        File.WriteAllText(Path.Combine(root, "console-line-spacing.txt"), FormattableString.Invariant($"DPI: {dpi}\nLine pitch: {pitch} physical pixels (Chinese UI, English UI, mixed-script append after clear and filter rebuild).\n"));

        PostMessageW(hwnd, 0x111, 114, GetDlgItem(hwnd, 114)); Until(() => Text(output).Length == 0, "empty tail");
        void WriteRows(int start, int end)
        {
            for (int i = start; i <= end; i++) log.Write(LogLevel.Info, LogSource.Media, FormattableString.Invariant($"row {i}"));
            Until(() => Text(output).Contains(FormattableString.Invariant($"row {end}"), StringComparison.Ordinal), "appended rows");
        }
        nint FirstLine() => SendMessageW(output, 0xce, 0, 0);
        WriteRows(1, 130); Assert.True(FirstLine() > 100, "Opening an empty view must follow its first batch to the tail.");
        SendMessageW(output, 0x115, 6, 0); WriteRows(131, 150); Assert.Equal(0, FirstLine()); // SB_TOP: browsing suspends follow.
        SendMessageW(output, 0x115, 7, 0); var tail = FirstLine(); WriteRows(151, 170); Assert.True(FirstLine() > tail);
        PostMessageW(hwnd, 0x111, 115, GetDlgItem(hwnd, 115)); Until(() => SendMessageW(GetDlgItem(hwnd, 115), 0xf0, 0, 0) == 0, "auto-scroll off");
        tail = FirstLine(); WriteRows(171, 195); Assert.Equal(tail, FirstLine());
    }

    private static bool IsEnglishMenuChecked(nint hwnd)
    {
        var help = GetSubMenu(GetMenu(hwnd), 5); SendMessageW(hwnd, 0x117, help, 0);
        var langs = GetSubMenu(help, 1); SendMessageW(hwnd, 0x117, langs, 1);
        return langs != 0 && (GetMenuState(langs, 1, 0x400) & 8) != 0;
    }
    internal static string Text(nint hwnd) { var s = new StringBuilder(GetWindowTextLengthW(hwnd) + 1); GetWindowTextW(hwnd, s, s.Capacity); return s.ToString(); }
    internal static void ResizeOffscreen(nint hwnd, int width, int height)
    {
        int dpi = (int)GetDpiForWindow(hwnd);
        Assert.True(SetWindowPos(hwnd, 0, -20000, 0, width * dpi / 96, height * dpi / 96, 0x14));
    }

    private static int CheckRowPitch(nint output)
    {
        GetClientRect(output, out var client);
        int count = (int)SendMessageW(output, 0xba, 0, 0); var starts = new List<int>();
        var point = Marshal.AllocHGlobal(8);
        try
        {
            for (int line = 0; line < count; line++)
            {
                nint cp = SendMessageW(output, 0xbb, line, 0); // EM_LINEINDEX
                SendMessageW(output, 0x426, point, cp); // EM_POSFROMCHAR in the actual RichEdit layout
                int y = Marshal.ReadInt32(point, 4);
                if (y >= 0 && y < client.Bottom) starts.Add(y);
            }
        }
        finally { Marshal.FreeHGlobal(point); }
        Assert.True(starts.Count >= 4);
        var pitches = starts.Zip(starts.Skip(1), (a, b) => b - a).Distinct().ToArray();
        Assert.True(pitches.Length == 1 && pitches[0] > 0, "RichEdit row pitches (pixels): " + string.Join(", ", pitches));
        return pitches[0];
    }

    internal static void DumpMenus(nint hwnd, ConsoleLocale ui, string path)
    {
        var output = new StringBuilder(MenuText(hwnd)); output.AppendLine().AppendLine(ui.Select("Log context menu", "日志右键菜单"));
        foreach (var item in ConsoleMenu.Context(ui, true, true, false, true)) output.AppendLine(item == ConsoleMenuItem.Separator ? "  ──" : "  " + (item.Checked ? "[x] " : "[ ] ") + item.Text);
        var text = output.ToString();
        foreach (var binding in ConsoleMenu.Keys) Assert.Contains("\t" + binding.Caption, text, StringComparison.Ordinal);
        File.WriteAllText(path, text);
    }

    internal static string MenuText(nint hwnd, int? top = null, int? submenu = null)
    {
        var output = new StringBuilder(); Walk(GetMenu(hwnd), 0, top); return output.ToString();
        void Walk(nint menu, int depth, int? only = null)
        {
            for (int i = only ?? 0; i < (only + 1 ?? GetMenuItemCount(menu)); i++)
            {
                output.Append(' ', 2 * depth); uint state = GetMenuState(menu, (uint)i, 0x400);
                var popup = GetSubMenu(menu, i); // For popups GetMenuState's high byte is the item count (not MF_SEPARATOR).
                if (popup == 0 && (state & 0x800) != 0) { output.AppendLine("──"); continue; }
                var name = new StringBuilder(512); GetMenuStringW(menu, (uint)i, name, name.Capacity, 0x400);
                output.Append(popup == 0 ? (state & 8) != 0 ? "[x] " : "[ ] " : "");
                if ((state & 3) != 0) output.Append("[disabled] "); output.AppendLine(name.ToString());
                if (popup != 0) { SendMessageW(hwnd, 0x117, popup, i); Walk(popup, depth + 1, depth == 0 ? submenu : null); }
            }
        }
    }

    internal static void SaveWindow(nint hwnd, string path)
    {
        Assert.True(GetWindowRect(hwnd, out var r)); Assert.True(r.Right < 0); int w = r.Right - r.Left, h = r.Bottom - r.Top;
        var header = new DibHeader { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };
        nint dc = CreateCompatibleDC(0), dib = CreateDIBSection(dc, ref header, 0, out var data, 0, 0), old = SelectObject(dc, dib);
        try
        {
            Assert.NotEqual(0, data);
            RedrawWindow(hwnd, 0, 0, 0x585); // RDW_INVALIDATE | ERASE | ALLCHILDREN | UPDATENOW | FRAME
            Assert.True(PrintWindow(hwnd, dc, 2));
            byte[] rgba = new byte[checked(w * h * 4)];
            bool Painted()
            {
                GdiFlush(); Marshal.Copy(data, rgba, 0, rgba.Length); int dark = 0;
                for (int i = 0; i < rgba.Length; i += 52) if (rgba[i] == 40 && rgba[i + 1] == 29 && rgba[i + 2] == 23) dark++;
                return dark > 300;
            }
            if (!Painted())
            {
                // DWM may not composite the client of a completely offscreen window. Ask the real
                // HWND and its children to print synchronously into the same DC (never capture the desktop).
                var bar = new BarInfo { Size = (uint)Marshal.SizeOf<BarInfo>() }; Assert.True(GetMenuBarInfo(hwnd, -3, 0, ref bar)); // OBJID_MENU
                Assert.True(GetClientRect(hwnd, out var client)); var origin = new Point(); ClientToScreen(hwnd, ref origin);
                int saved = SaveDC(dc);
                // Keep the real DWM caption/borders from PrintWindow. Only the menu and client need repainting.
                IntersectClipRect(dc, origin.X - r.Left, bar.Bounds.Top - r.Top, origin.X - r.Left + client.Right, origin.Y - r.Top + client.Bottom);
                SendMessageW(hwnd, 0x317, dc, 0x1e); RestoreDC(dc, saved); // WM_PRINT, NONCLIENT | CLIENT | ERASEBKGND | CHILDREN
                Assert.True(Painted(), "PrintWindow did not paint the offscreen RichEdit.");
            }
            for (int i = 0; i < rgba.Length; i += 4) { (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]); rgba[i + 3] = 255; }
            using var file = File.Create(path); StandardImageCodec.WritePng(new(w, h, rgba), file);
        }
        finally { SelectObject(dc, old); DeleteObject(dib); DeleteDC(dc); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct R { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct BarInfo { public uint Size; public R Bounds; public nint Menu, Popup; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct DibHeader { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int X, Y; public uint Colors, Important; }
    [DllImport("user32")] internal static extern nint GetDlgItem(nint hwnd, int id);
    [DllImport("user32")] private static extern nint GetClassLongPtrW(nint hwnd, int index);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern uint GetModuleFileNameW(nint module, StringBuilder path, int max);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string s);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, StringBuilder s, int count);
    [DllImport("user32")] private static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] private static extern nint GetMenu(nint hwnd);
    [DllImport("user32")] private static extern nint GetSubMenu(nint menu, int pos);
    [DllImport("user32")] private static extern uint GetMenuState(nint menu, uint pos, uint flags);
    [DllImport("user32")] private static extern int GetMenuItemCount(nint menu);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetMenuStringW(nint menu, uint pos, StringBuilder text, int count, uint flags);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out R rect);
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out R rect);
    [DllImport("user32")] private static extern bool ClientToScreen(nint hwnd, ref Point point);
    [DllImport("user32")] private static extern bool GetMenuBarInfo(nint hwnd, int obj, int item, ref BarInfo info);
    [DllImport("user32")] private static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    [DllImport("user32")] private static extern bool RedrawWindow(nint hwnd, nint dirty, nint region, uint flags);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern int SaveDC(nint dc);
    [DllImport("gdi32")] private static extern bool RestoreDC(nint dc, int saved);
    [DllImport("gdi32")] private static extern int IntersectClipRect(nint dc, int x, int y, int right, int bottom);
    [DllImport("gdi32")] private static extern nint CreateDIBSection(nint dc, ref DibHeader info, uint usage, out nint data, nint section, uint offset);
    [DllImport("gdi32")] private static extern bool GdiFlush();
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
}
