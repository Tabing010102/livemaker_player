using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Shell;
using static LiveMaker.Player.Tests.DarkThemeTests;
using static LiveMaker.Player.Tests.UiSnapshotConsoleTests;

namespace LiveMaker.Player.Tests;

/// <summary>Use the same Win32 controls, samples and PrintWindow path as the individual UI tests.
/// Each test owns the process theme for the lifetime of all its off-monitor windows.</summary>
[Collection("Player paths"), SupportedOSPlatform("windows")]
public sealed class UiSnapshotDarkThemeTests
{
    private static string Destination()
    {
        string? dir = Environment.GetEnvironmentVariable("LM_UI_SNAPSHOT_DIR");
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(dir)) Assert.Skip("Set LM_UI_SNAPSHOT_DIR on Windows for the theme snapshots.");
        return Directory.CreateDirectory(dir).FullName;
    }

    private static void Shot(nint hwnd, string dir, string name)
    {
        Assert.True(SpinWait.SpinUntil(() => IsWindowVisible(hwnd), TimeSpan.FromSeconds(5)), name);
        Assert.True(PathNative.GetWindowRect(hwnd, out var r) && r.Right < 0, name);
        Assert.NotEqual(GetForegroundWindow(), hwnd);
        UiSnapshotFontDialogTests.Capture(hwnd, dir, "dark-" + name);
        if (UiTheme.IsDark) CheckDark(dir, name);
    }

    // Check the saved pixels as well as the HWND state. A native white edit/list surface
    // or an inactive light selection occupies several consecutive rows, unlike a glyph.
    private static void CheckDark(string dir, string name)
    {
        var png = StandardImageCodec.Decode(File.ReadAllBytes(Path.Combine(dir, "dark-" + name + ".png")));
        int background = 0, selection = 0, brightRows = 0;
        for (int y = 0; y < png.Height; y++)
        {
            int run = 0, widest = 0;
            for (int x = 0; x < png.Width; x++)
            {
                int i = (y * png.Width + x) * 4;
                int r = png.Pixels[i], g = png.Pixels[i + 1], b = png.Pixels[i + 2];
                if (r == 32 && g == 32 && b == 32) background++;
                if (r == 38 && g == 79 && b == 120) selection++;
                run = r > 225 && g > 225 && b > 225 ? run + 1 : 0;
                widest = Math.Max(widest, run);
            }
            brightRows = widest >= 32 ? brightRows + 1 : 0;
            if (brightRows >= 6) Assert.Fail($"{name}: light block at row {y}");
        }
        Assert.True(background > 1000, name + ": missing dark background");
        if (name is "launcher-zh" or "launcher-en" or "vars-zh" or "vars-en" or "snapshot-zh" or "snapshot-en" or "font-zh")
            Assert.True(selection > 1000, name + ": missing selection background");
    }

    [Fact]
    public void LauncherEmptyPopulatedRelabeledAndSwitchedBackInPlace()
    {
        string dir = Destination(), root = PathTests.Scratch();
        using var scope = new ThemeScope(UiThemeMode.Dark);
        using var data = new PathTests.IsolateData(root); data.Enter();
        var recent = new RecentGames(Assert.Fail);
        void Open(bool empty)
        {
            var launcher = new Win32Launcher(recent, new(true), Path.Combine(root, "launcher.log"), Assert.Fail, UiThemeMode.Dark);
            launcher.Choose(false, hwnd =>
            {
                try
                {
                    nint H(int id) => GetDlgItem(hwnd, id);
                    void ToggleLanguage() => SendMessageW(hwnd, 0x111, 104, H(104));
                    Assert.Equal("深色 ▾", Text(H(Win32Launcher.ThemeId)));
                    Assert.Equal(empty ? 0 : 3, SendMessageW(H(Win32Launcher.ListId), 0x1004, 0, 0));
                    if (empty) { Shot(hwnd, dir, "launcher-empty"); return; }
                    Shot(hwnd, dir, "launcher-zh"); ToggleLanguage();
                    Assert.Equal("Dark ▾", Text(H(Win32Launcher.ThemeId))); Shot(hwnd, dir, "launcher-en");
                    ToggleLanguage(); var list = H(Win32Launcher.ListId);
                    Assert.Equal(0x191919, SendMessageW(list, 0x1000, 0, 0));
                    launcher.SelectTheme(UiThemeMode.Light);
                    Assert.Equal(list, H(Win32Launcher.ListId)); Assert.Equal("浅色 ▾", Text(H(Win32Launcher.ThemeId)));
                    DwmFlush(); // Wait for the compositor's next frame after changing the existing caption.
                    Shot(hwnd, dir, "to-light-launcher-zh");
                }
                finally { PathNative.PostMessageW(hwnd, 0x10, 0, 0); }
            });
        }
        Open(true);
        var today = new DateTimeOffset(DateTime.Today.AddHours(14).AddMinutes(25));
        foreach (var (title, days) in new[] { ("風の図書館", 3), ("星の便り", 1), ("海辺の町", 0) })
        {
            string path = Path.Combine(root, title, "Game.exe");
            if (days != 0) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "fixture"); }
            recent.Started(path, title, days == 1 ? "简体中文" : null, today.AddDays(-days));
        }
        Open(false);
    }

    [Fact]
    public void ConsoleAndNativeMenusInBothLanguages()
    {
        string dir = Destination(); using var scope = new ThemeScope(UiThemeMode.Dark);
        UiSnapshotConsoleTests.Capture(dir, darkPairOnly: true);
        CheckDark(dir, "console-zh"); CheckDark(dir, "console-en");
    }

    [Fact]
    public void InspectorAndBatchRetainTheirOwnThemeAndSelection()
    {
        string dir = Destination(); using var scope = new ThemeScope(UiThemeMode.Dark);
        using var f = new UiSnapshotVarsTests.InspectorFixture();
        f.Add("HP", OperandType.Integer, 90); f.Add("MaxHP", OperandType.Integer, 190); f.Add("MP", OperandType.Integer, 30);
        f.Add("BGM", OperandType.Boolean, true); f.Add("Name", OperandType.String, "旅人"); f.Add("Location", OperandType.String, "神殿の入口");
        f.Add("MapScale", OperandType.Float, 1.25); f.Add("PartyHP", OperandType.Integer, 0).Replace([90, 60, 45]);
        Assert.True(f.Session.Command("lock MP 30").Success);
        var rows = new VariableInspector(f.Vm, new(true)).Browse(new(new(), 0, 0, true)).Rows;
        f.Open(); f.Row(rows.Locations["global:HP"]); f.Wait(() => f.Label(218).StartsWith("global:HP ·", StringComparison.Ordinal));
        Shot(f.Window, dir, "vars-zh");
        f.Session.Command("lang en"); f.Wait(() => f.Label(218).EndsWith("Global variable", StringComparison.Ordinal));
        Shot(f.Window, dir, "vars-en");
        f.Session.Command("lang zh"); f.Wait(() => f.Label(218).EndsWith("全局变量", StringComparison.Ordinal));
        f.State(rows.Locations["global:MaxHP"], 2, 2); f.Wait(() => f.Label(218).Contains("已选 2 项", StringComparison.Ordinal));
        f.Cmd(236); nint B(int id) => GetDlgItem(f.Windows.BatchHandle, id);
        f.Wait(() => f.Windows.BatchHandle != 0 && Text(B(609)).Length != 0);
        SendMessageW(B(603), 0x14e, 1, 0); SendMessageW(f.Windows.BatchHandle, 0x111, 0x10000 | 603, B(603));
        SetWindowTextW(B(605), "10"); f.Wait(() => Text(B(609)).StartsWith("将修改 2 项", StringComparison.Ordinal));
        // Exercise both open list views while their owner is disabled by the batch dialog.
        void Switch(UiThemeMode mode)
        {
            UiTheme.Set(mode);
            foreach (nint list in new[] { f.H(217), B(608) }) f.Wait(() => (nint)Win32Theme.SurfaceBg == SendMessageW(list, 0x1000, 0, 0));
        }
        Switch(UiThemeMode.Light); Switch(UiThemeMode.Dark); Assert.Equal("10", Text(B(605)));
        Shot(f.Windows.BatchHandle, dir, "vars-batch-zh");
    }

    [Fact]
    public void FontPickerWithPreviewAndLiveChecks()
    {
        string dir = Destination(); using var scope = new ThemeScope(UiThemeMode.Dark);
        var catalog = SystemFontCatalog.ScanSystem();
        var model = FontDialogModel.Build(1, true, "zh-Hans", catalog.Faces, ["Microsoft YaHei"], null, null);
        using var dialog = new Win32FontDialog(0, new(), activate: false);
        dialog.Show(model);
        nint list = GetDlgItem(dialog.Handle, Win32FontDialog.ListId);
        int count = model.Filter("", true, out _).Length;
        Assert.True(SpinWait.SpinUntil(() => SendMessageW(list, 0x18b, 0, 0) == count, TimeSpan.FromSeconds(5)));
        Shot(dialog.Handle, dir, "font-zh");
    }

    [Fact]
    public void CacheSaveLocationAndSpeed()
    {
        string dir = Destination(); using var scope = new ThemeScope(UiThemeMode.Dark);
        var port = new DebugCommandQueue { Locale = new(true) };
        using var windows = new Win32DebugWindows(port, new());
        var stats = PerformanceSettingsTests.Example(CacheBudgets.Default);
        windows.OpenCache(new(CacheBudgets.Default, 30, [stats["images"], stats["textures"], stats["audio"], stats["fontAtlases"]]), activate: false);
        Shot(windows.CacheHandle, dir, "cache-zh");
        windows.OpenSaveLocation(new(SaveLocationMode.GameData, SaveLocationMode.GameNative, null, @"D:\Games\海辺の町",
            @"D:\Games\海辺の町\lmplayer_data\save", false), activate: false);
        Shot(windows.SaveLocationHandle, dir, "save-location-zh");
        windows.OpenSpeedDialog(new(8, false), activate: false);
        Shot(windows.SpeedHandle, dir, "speed-zh");
    }

    [Fact]
    public void PopulatedSnapshotsWithPreviewAndDamagedRecord()
    {
        string dir = Destination(); using var scope = new ThemeScope(UiThemeMode.Dark);
        UiSnapshotSessionTests.Capture(dir, darkPreviewOnly: true);
        CheckDark(dir, "snapshot-zh"); CheckDark(dir, "snapshot-en");
    }

    [Fact]
    public void AgentControlWithBothEndpointsAndRequestLog()
    {
        string dir = Destination(); using var scope = new ThemeScope(UiThemeMode.Dark);
        UiSnapshotAgentControlTests.Capture(dir, true, true, "dark-agent-control-zh");
        UiSnapshotAgentControlTests.Capture(dir, false, true, "dark-agent-control-en");
        CheckDark(dir, "agent-control-zh"); CheckDark(dir, "agent-control-en");
    }

    [DllImport("dwmapi")] private static extern int DwmFlush();
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string text);
}
