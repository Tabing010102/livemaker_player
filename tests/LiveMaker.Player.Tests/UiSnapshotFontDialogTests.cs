using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

[SupportedOSPlatform("windows")]
public sealed class UiSnapshotFontDialogTests
{
    [Fact]
    public void CaptureOffscreenUnicodeFontDialogAndExerciseItsMessageQueue()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows native font dialog.");
        var dir = SnapshotDirectory(); var catalog = SystemFontCatalog.ScanSystem();
        var current = new[] { "SimHei", "Microsoft YaHei", "MS Gothic" }.FirstOrDefault(n => catalog.Find(n) != null);
        if (current is null) Assert.Skip("Install a CJK font to capture the font dialog.");
        var package = new[] { "Noto Sans SC", "Source Han Sans SC", "Microsoft YaHei" }.Where(n => catalog.Find(n) != null).Take(2).ToArray();
        var events = new ConcurrentQueue<FontDialogEvent>();
        using var dialog = new Win32FontDialog(0, events, activate: false);
        var hwnd = dialog.Handle; var list = GetDlgItem(hwnd, Win32FontDialog.ListId); var edit = GetDlgItem(hwnd, Win32FontDialog.SearchId);
        var filter = GetDlgItem(hwnd, Win32FontDialog.FilterId);
        var ja = Model(1, true, null, [], current); Show(ja); Capture(hwnd, dir, "font-zh-ja");
        if (GetDpiForWindow(hwnd) == 144) Capture(hwnd, dir, "font-dpi144");
        SetWindowTextW(edit, "hei"); WaitCount(ja, "hei", true); Capture(hwnd, dir, "font-search-hei");
        SetWindowTextW(edit, "no-such-font-000000"); WaitCount(ja, "no-such-font-000000", true); Capture(hwnd, dir, "font-empty");
        SetWindowTextW(edit, ""); WaitCount(ja, "", true);
        SendMessageW(filter, 0xf1, 0, 0); PostMessageW(hwnd, 0x111, Win32FontDialog.FilterId, filter);
        var all = WaitCount(ja, "", false);
        int icon = Array.FindIndex(all, i => ja.Rows[i].Symbol && ja.Rows[i].Missing);
        Assert.True(icon >= 0, "Requires a Windows symbol font.");
        SendMessageW(list, 0x197, Math.Max(0, icon - 2), 0); Capture(hwnd, dir, "font-filter-off");
        PostMessageW(edit, 0x100, 0x77, 0); // F8 from the search control is Cancel
        Until(() => events.Any(e => e is { Session: 1, Action: FontDialogAction.Cancel }) && !IsWindowVisible(hwnd));

        var zh = Model(2, true, "zh-Hans", package, null); Show(zh); Capture(hwnd, dir, "font-zh-zhhans");
        PostMessageW(list, 0x100, 0x28, 0); // From Default, Down skips the next group header.
        Until(() => events.Any(e => e is { Session: 2, Action: FontDialogAction.Preview, Value: not null }));
        PostMessageW(list, 0x100, 13, 0); Until(() => events.Any(e => e is { Session: 2, Action: FontDialogAction.Commit, Value: not null }) && !IsWindowVisible(hwnd));
        var en = Model(3, false, null, [], current); Show(en); Capture(hwnd, dir, "font-en");
        Assert.NotEqual(hwnd, GetForegroundWindow()); Assert.DoesNotContain(events, e => e.Action == FontDialogAction.Failed);

        var sizeEdit = GetDlgItem(hwnd, Win32FontDialog.ScaleId);
        SetWindowTextW(sizeEdit, "110"); Until(() => events.Any(e => e is { Session: 3, Action: FontDialogAction.Preview, Scale: 110 }));
        Capture(hwnd, dir, "font-scale-en"); dialog.Relabel(Model(3, true, null, [], current));
        Until(() => WindowText(hwnd) == new ConsoleLocale(true)[UiText.ChooseFont]); Capture(hwnd, dir, "font-scale-zh");
        PostMessageW(sizeEdit, 0x20a, 120 << 16, 0); Until(() => WindowText(sizeEdit) == "115");
        // Directed buddy messages exercise the actual comctl32 NMUPDOWN, including x64 NMHDR padding.
        PostMessageW(sizeEdit, 0x100, 0x26, 1); PostMessageW(sizeEdit, 0x101, 0x26, 1); Until(() => WindowText(sizeEdit) == "120");
        PostMessageW(sizeEdit, 0x100, 0x28, 1); PostMessageW(sizeEdit, 0x101, 0x28, 1); Until(() => WindowText(sizeEdit) == "115");
        SetWindowTextW(sizeEdit, "9999"); Until(() => WindowText(sizeEdit) == "200");
        SetWindowTextW(sizeEdit, ""); Until(() => WindowText(sizeEdit) == "200");
        SetWindowTextW(sizeEdit, "42"); PostMessageW(sizeEdit, 0x100, 13, 0);
        Until(() => events.Any(e => e is { Session: 3, Action: FontDialogAction.Commit, Scale: 50 }) && !IsWindowVisible(hwnd));

        FontDialogModel Model(int n, bool chinese, string? lang, string[] recommended, string? chosen) =>
            FontDialogModel.Build(n, chinese, lang, catalog.Faces, recommended, chosen, null);
        void Show(FontDialogModel m)
        {
            dialog.Show(m); Until(() => IsWindowVisible(hwnd)); WaitCount(m, "", true);
            Assert.True(GetWindowRect(hwnd, out var r) && r.Right < 0); Assert.NotEqual(hwnd, GetForegroundWindow());
        }
        int[] WaitCount(FontDialogModel m, string term, bool cover)
        {
            var rows = m.Filter(term, cover, out _); Until(() => (int)SendMessageW(list, 0x18b, 0, 0) == rows.Length); return rows;
        }
        void Until(Func<bool> predicate) => Assert.True(SpinWait.SpinUntil(predicate, TimeSpan.FromSeconds(5)),
            "Offscreen font dialog did not reach the requested state: " + string.Join(", ", events));
    }

    [Fact]
    public void CaptureSameSampleDialogueAtTwoLogicalTextSizes()
    {
        var dir = SnapshotDirectory(); var game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (string.IsNullOrWhiteSpace(game)) Assert.Skip("Requires LM_SAMPLE_GAME for the standard message box.");
        var work = TestArtifacts.DirectoryFor("font-scale-game");
        foreach (int n in new[] { 100, 125 })
        {
            var scenario = Path.Combine(work, $"scale-{n}.json");
            File.WriteAllText(scenario, $$"""
                {"name":"font-scale","steps":[{"action":"wait","target":"スタート"},{"action":"click","target":"スタート"},
                {"action":"advance","text":"用意はよろしいですか","timeoutMs":60000},{"action":"wait","ms":1500},
                {"action":"capture","name":"game-scale-{{n}}"}]}
                """);
            var options = PlayerCommandLine.Parse([game, "--font", "SimHei", "--font-scale", n.ToString(System.Globalization.CultureInfo.InvariantCulture), "--scenario", scenario,
                "--save-dir", Path.Combine(work, $"saves-{n}"), "--captures", dir, "--report", Path.Combine(work, $"result-{n}.json")]);
            var result = GameApplication.Execute(options); Assert.Empty(result.Errors); Assert.Equal("passed", result.Scenario?.Status);
        }
    }

    [Fact]
    public void CaptureHiddenPlayerBannerOverTheGameScene()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows native font dialog.");
        var dir = SnapshotDirectory(); var catalog = SystemFontCatalog.ScanSystem();
        string game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME") ?? TestArtifacts.DirectoryFor("font-snapshot/game");
        string saves = TestArtifacts.DirectoryFor("font-snapshot/saves");
        using var files = GameFileSystem.Open(game, saveDirectory: saves);
        using var window = new PlayerWindow(800, 600, 800, 600, true); using var fonts = new FontProvider(catalog);
        using var renderer = new PresentationRenderer(800, 600, 800, 600, fonts);
        var encoding = new LmEncoding(); var media = new GameMediaCache(files, encoding.GameEncoding); var text = new VmTextMeasurer(fonts, media);
        var source = new VfsScriptSource(files, encoding); var session = new TranslationSession(files, source, encoding);
        using var vm = new LmVm(source, new() { InstantText = true }, textMeasurer: text) { Files = files };
        vm.AttachSaves(new(encoding, saves, files.GameDirectory));
        if (VmProjectLoader.Load(files, encoding) is { } project)
        {
            vm.LoadProject(project); vm.Start(project.InitialScript.Text);
            for (int ms = 0; ms <= 1800; ms += 16) vm.Update(ms);
        }
        else
        {
            var box = vm.Scene.Create("Backdrop", SceneObjectKind.Box);
            box.Set(PropertyType.PR_COLOR, 0xb38b66); box.Set(PropertyType.PR_WIDTH, 800); box.Set(PropertyType.PR_HEIGHT, 600);
        }
        var presenter = new ScenePresenter(vm, media, text, fonts);
        using var overlay = new LocalizationOverlay(session, files, vm, fonts, text, catalog, null, null, null, null,
            events => new Win32FontDialog(window.Handle, events, activate: false)) { PickerLocale = new(true) };
        Assert.True(overlay.OpenFontPicker());
        var scene = overlay.Compose(presenter.Build(), presenter); Assert.IsType<TextItem>(scene.Items[^1]);
        renderer.SetScene(scene); renderer.Render(TimeSpan.FromMilliseconds(vm.Now)); renderer.SavePng(Path.Combine(dir, "font-banner.png"));
    }

    private static string SnapshotDirectory()
    {
        string? dir = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (string.IsNullOrEmpty(dir)) Assert.Skip("Set LM_UI_SNAPSHOT_DIR to capture real offscreen UI.");
        return Directory.CreateDirectory(dir).FullName;
    }

    // A top-down DIB avoids screen sampling/occlusion and needs no System.Drawing or desktop focus.
    internal static void Capture(nint hwnd, string directory, string name)
    {
        Assert.True(GetWindowRect(hwnd, out var r)); int width = r.Right - r.Left, height = r.Bottom - r.Top;
        var header = new BitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        nint dc = CreateCompatibleDC(0); Assert.NotEqual(0, dc);
        nint dib = CreateDIBSection(dc, ref header, 0, out var bits, 0, 0); Assert.NotEqual(0, dib);
        nint old = SelectObject(dc, dib);
        try
        {
            RedrawWindow(hwnd, 0, 0, 0x585); Assert.True(PrintWindow(hwnd, dc, 2)); GdiFlush();
            var pixels = new byte[width * height * 4]; Marshal.Copy(bits, pixels, 0, pixels.Length);
            // DWM can omit the entire client surface of a fully off-monitor window. Ask USER to print
            // that same client and its actual HWND children into the DIB, preserving the PrintWindow frame.
            if (!PaintedClient())
            {
                Point origin = default; ClientToScreen(hwnd, ref origin); GetClientRect(hwnd, out var client);
                int x = origin.X - r.Left, y = origin.Y - r.Top;
                var bounds = new Rect { Left = x, Top = y, Right = x + client.Right, Bottom = y + client.Bottom };
                int state = SaveDC(dc); IntersectClipRect(dc, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
                FillRect(dc, ref bounds, Win32Theme.BrushWindow);
                SendMessageW(hwnd, 0x317, dc, 0x14); // WM_PRINT: PRF_CLIENT | PRF_CHILDREN (window-relative DC)
                RestoreDC(dc, state);
                GdiFlush(); Marshal.Copy(bits, pixels, 0, pixels.Length);
            }
            bool painted = PaintedClient();
            for (int i = 0; i < pixels.Length; i += 4) { (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]); pixels[i + 3] = 255; }
            using var output = File.Create(Path.Combine(directory, name + ".png")); StandardImageCodec.WritePng(new(width, height, pixels), output);
            Assert.True(painted, "Offscreen client did not paint its controls: " + name);

            bool PaintedClient()
            {
                var values = new HashSet<uint>();
                for (int y = height / 5; y < height - height / 10; y += 2)
                    for (int x = width / 15; x < width - width / 15; x += 2)
                    {
                        int i = (y * width + x) * 4;
                        values.Add((uint)(pixels[i] | pixels[i + 1] << 8 | pixels[i + 2] << 16));
                    }
                return values.Count > 16;
            }
        }
        finally { SelectObject(dc, old); DeleteObject(dib); DeleteDC(dc); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapHeader
    { public int Size, Width, Height; public short Planes, BitCount; public int Compression, ImageSize, X, Y, Used, Important; }
    [DllImport("user32")] private static extern nint GetDlgItem(nint hwnd, int id);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string value);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, System.Text.StringBuilder value, int length);
    private static string WindowText(nint h) { var s = new System.Text.StringBuilder(128); GetWindowTextW(h, s, s.Capacity); return s.ToString(); }
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] private static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    [DllImport("user32")] private static extern bool RedrawWindow(nint hwnd, nint r, nint region, uint flags);
    [DllImport("user32")] private static extern bool ClientToScreen(nint hwnd, ref Point p);
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern int FillRect(nint dc, ref Rect rect, nint brush);
    [DllImport("user32")] private static extern nint GetSysColorBrush(int index);
    [DllImport("gdi32")] private static extern int SaveDC(nint dc);
    [DllImport("gdi32")] private static extern bool RestoreDC(nint dc, int id);
    [DllImport("gdi32")] private static extern int IntersectClipRect(nint dc, int x, int y, int right, int bottom);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint input);
    [DllImport("gdi32")] private static extern nint CreateDIBSection(nint dc, ref BitmapHeader info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] private static extern bool GdiFlush();
}
