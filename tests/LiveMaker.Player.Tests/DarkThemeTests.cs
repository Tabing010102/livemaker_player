using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;
using static LiveMaker.Player.Tests.UiSnapshotConsoleTests;

namespace LiveMaker.Player.Tests;

// The probe overrides, application mode and data root are process-wide.
internal sealed class ThemeScope : IDisposable
{
    private readonly UiThemeMode previous = UiTheme.Mode;
    private readonly Func<bool>? dark = UiTheme.SystemDarkProbeOverride, contrast = UiTheme.HighContrastOverride;
    internal bool SystemDark, HighContrast;
    internal ThemeScope(UiThemeMode initial = UiThemeMode.Auto)
    {
        UiTheme.SystemDarkProbeOverride = () => SystemDark;
        UiTheme.HighContrastOverride = () => HighContrast;
        UiTheme.Set(initial);
    }
    public void Dispose()
    {
        UiTheme.SystemDarkProbeOverride = dark; UiTheme.HighContrastOverride = contrast;
        UiTheme.Set(previous);
        if (OperatingSystem.IsWindows()) Win32Theme.Prepare();
    }
}

[Collection("Player paths")]
public sealed class DarkThemeTests
{
    [Fact]
    public void NamesAndProbesPublishOnlyChangesAndRespectHighContrast()
    {
        using var scope = new ThemeScope();
        Assert.Equal(UiThemeMode.Auto, UiTheme.Parse("Auto")); Assert.Equal(UiThemeMode.Light, UiTheme.Parse("LIGHT"));
        Assert.Equal(UiThemeMode.Dark, UiTheme.Parse("dArk")); Assert.Null(UiTheme.Parse("2")); Assert.Null(UiTheme.Parse(null));
        Assert.False(UiTheme.IsDark);
        long start = UiTheme.Version; int changes = 0;
        void Changed() => changes++;
        UiTheme.Changed += Changed;
        try
        {
            UiTheme.Refresh(); Assert.Equal(start, UiTheme.Version);
            scope.SystemDark = true; UiTheme.Refresh(); Assert.True(UiTheme.IsDark);
            UiTheme.Set(UiThemeMode.Dark); Assert.True(UiTheme.IsDark);
            UiTheme.Set(UiThemeMode.Dark); Assert.Equal(start + 2, UiTheme.Version);
            scope.HighContrast = true; UiTheme.Refresh(); Assert.False(UiTheme.IsDark);
            UiTheme.Set(UiThemeMode.Auto); Assert.False(UiTheme.IsDark);
            scope.HighContrast = false; UiTheme.Refresh(); Assert.True(UiTheme.IsDark);
            UiTheme.Set(UiThemeMode.Light); Assert.False(UiTheme.IsDark);
            scope.SystemDark = false; UiTheme.Refresh(); Assert.False(UiTheme.IsDark);
            Assert.Equal(7, changes); Assert.Equal(start + 7, UiTheme.Version);
        }
        finally { UiTheme.Changed -= Changed; }
    }

    [Fact]
    public void LauncherEditsOnlyThemeAndLaunchOverrideDoesNotLeakIntoOtherWrites()
    {
        var root = PerformanceSettingsTests.Scratch(); string path = Path.Combine(root, "settings.json");
        Assert.Equal(UiThemeMode.Auto, PerformanceSettings.ReadTheme(root)); Assert.False(File.Exists(path));
        PerformanceSettings.SaveTheme(UiThemeMode.Light, root);
        Assert.Equal(1, (int)Read()["version"]!);
        File.WriteAllText(path, """{"version":1,"frameCap":120,"cache":{"future":[true,2]},"other":"keep","theme":"unknown"}""");
        Assert.Equal(UiThemeMode.Auto, PerformanceSettings.ReadTheme(root));
        JsonObject Read() => JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        PerformanceSettings.SaveTheme(UiThemeMode.Dark, root);
        Assert.Equal("dark", (string?)Read()["theme"]); Assert.Equal(UiThemeMode.Dark, PerformanceSettings.ReadTheme(root));
        foreach (string option in new[] { "auto", "LIGHT", "Dark" })
        {
            var options = PlayerCommandLine.Parse(["game", "--theme", option]);
            var settings = PerformanceSettingsTests.Load(root, options);
            Assert.Equal(UiTheme.Parse(option), settings.Theme.Value); Assert.Equal(UiText.PsCli, settings.Theme.Source);
            settings.Muted.Set(true); settings.SaveGlobal(); Assert.Equal("dark", (string?)Read()["theme"]);
        }
        Assert.Throws<ArgumentException>(() => PlayerCommandLine.Parse(["game", "--theme", "1"]));
        PerformanceSettings.SaveTheme(UiThemeMode.Light, root); Assert.Equal(UiThemeMode.Light, PerformanceSettingsTests.Load(root).Theme.Value);
        PerformanceSettings.SaveTheme(UiThemeMode.Auto, root);
        var json = Read(); Assert.False(json.ContainsKey("theme")); Assert.Equal(120, (int)json["frameCap"]!);
        Assert.Equal("keep", (string?)json["other"]); Assert.True((bool)json["muted"]!);
        Assert.Equal("[true,2]", json["cache"]!["future"]!.ToJsonString()); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }

    [Fact]
    public void CommandsPersistReportAndResetToSystemThroughTheGameThread()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Null(ConsoleHelp.Find("theme")); return; }
        using var scope = new ThemeScope(UiThemeMode.Light) { SystemDark = true };
        string root = PerformanceSettingsTests.Scratch();
        var settings = PerformanceSettingsTests.Load(root, new("game") { ThemeOverride = UiThemeMode.Light });
        using var recorder = new PerformanceRecording(root, () => "test", () => default, () => [], TimeProvider.System);
        var perf = new PerformanceCommands(settings, recorder, () => [], _ => { }, () => 1, false, () => { });
        var queue = new DebugCommandQueue { Locale = new(false) };
        using var vm = new LmVm(new MemoryScriptSource());
        using var session = new DebugSession(vm, queue, new()) { Settings = settings, Player = new PerformanceSettingsTests.Host(root, perf) };
        string Run(string text)
        {
            var reply = queue.Submit(text); session.RunPending(); var result = reply.GetAwaiter().GetResult();
            Assert.True(result.Success, result.Text); return result.Text;
        }
        Assert.Contains("Interface theme: light (command line)", Run("settings"), StringComparison.Ordinal);
        Assert.Contains("theme [auto|light|dark]", Run("help theme"), StringComparison.Ordinal);
        Assert.Equal("Interface theme: light", Run("theme")); Assert.False(File.Exists(settings.GlobalPath));
        Assert.Equal("Interface theme: dark", Run("theme DARK")); Assert.Equal(UiThemeMode.Dark, session.Status().Theme);
        Assert.Equal(UiThemeMode.Dark, PerformanceSettings.ReadTheme(root));
        Assert.False(session.Command("theme black").Success); Assert.False(session.Command("theme dark light").Success);
        Run("lang zh"); Assert.Contains("界面主题：深色（已保存）", Run("settings"), StringComparison.Ordinal);
        Assert.Contains("界面主题：跟随系统（默认）", Run("settings reset"), StringComparison.Ordinal);
        Assert.Equal(UiThemeMode.Auto, UiTheme.Mode); Assert.True(UiTheme.IsDark);
        Assert.Equal("界面主题：跟随系统（当前：深色）", Run("theme"));
        Run("lang en"); Assert.Equal("Interface theme: auto (active: dark)", Run("theme"));
        Run("theme light"); Assert.False(UiTheme.IsDark); Assert.Equal(UiThemeMode.Light, PerformanceSettings.ReadTheme(root));
        Run("theme auto"); Assert.False(JsonNode.Parse(File.ReadAllText(settings.GlobalPath))!.AsObject().ContainsKey("theme"));
    }

    [Fact]
    public void HelpMenuFollowsStatusAndHasDistinctAccessKeysInBothLanguages()
    {
        if (!OperatingSystem.IsWindows())
        {
            var help = ConsoleMenu.Build(new(false), null, true, false)[^1].Items!;
            Assert.DoesNotContain(help, item => item.Id == nameof(UiText.ThemeMenu));
            return;
        }
        Assert.Equal(["auto", "light", "dark"], CompletionWord.At("theme ", 6).Candidates());
        Assert.Equal(["dark"], CompletionWord.At("theme D", 7).Candidates());
        foreach (var ui in new[] { new ConsoleLocale(true), new ConsoleLocale(false) })
        {
            var labels = new[] { UiText.ThemeAuto, UiText.ThemeLight, UiText.ThemeDark }.Select(id => ui[id]).ToArray();
            Assert.Equal(['A', 'L', 'D'], labels.Select(label => label[label.IndexOf('&', StringComparison.Ordinal) + 1]));
            foreach (var mode in Enum.GetValues<UiThemeMode>())
            {
                var state = new DebugStatus(VmState.Running, null, null, new(LogLevel.Info), LogLevel.Info, null, false, ui.Code, true, null, Theme: mode);
                var menu = ConsoleMenu.Build(ui, state, true, false);
                var help = Assert.Single(menu, item => item.Id == nameof(UiText.CHelp)).Items!;
                Assert.Equal(nameof(UiText.CUiLanguage), help[^2].Id); Assert.Equal(ui[UiText.ThemeMenu], help[^1].Text);
                var choices = help[^1].Items!;
                Assert.Equal(["theme auto", "theme light", "theme dark"], choices.Select(item => item.Command));
                Assert.All(choices, item => Assert.True(item.Radio && item.Enabled));
                Assert.Same(choices[(int)mode], Assert.Single(choices, item => item.Checked));
                var audio = menu[1].Items!.Single(i => i.Id == nameof(UiText.AudioMenu)).Items!;
                Assert.Equal([ui.Chinese ? 'V' : 'A', 'M'], audio.Where(i => i.Text.Contains('&', StringComparison.Ordinal))
                    .Select(i => i.Text[i.Text.IndexOf('&', StringComparison.Ordinal) + 1]));
                CheckAccessKeys(menu);
            }
        }
        static void CheckAccessKeys(ConsoleMenuItem[] level)
        {
            var used = new HashSet<char>();
            foreach (var item in level)
            {
                string label = item.Text.Replace("&&", "", StringComparison.Ordinal);
                int i = label.IndexOf('&', StringComparison.Ordinal);
                if (i >= 0) Assert.True(used.Add(char.ToUpperInvariant(label[i + 1])), label);
                if (item.Items is { } children) CheckAccessKeys(children);
            }
        }
    }

    [Fact, SupportedOSPlatform("windows")]
    public void LauncherFollowsSystemMessagesReappliesAfterLanguageSwitchAndRestoresListColors()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows launcher controls");
        using var scope = new ThemeScope();
        string root = PathTests.Scratch(); using var data = new PathTests.IsolateData(root); data.Enter();
        var launcher = new Win32Launcher(new(Assert.Fail), new(true), Path.Combine(root, "launcher.log"), Assert.Fail, UiThemeMode.Auto);
        launcher.Choose(false, hwnd =>
        {
            try
            {
                nint button = GetDlgItem(hwnd, Win32Launcher.ThemeId);
                nint ListColor(uint message) => SendMessageW(GetDlgItem(hwnd, Win32Launcher.ListId), message, 0, 0);
                Assert.Equal("自动 ▾", Text(button)); Assert.False(File.Exists(Path.Combine(root, "settings.json")));
                scope.SystemDark = true;
                SendSetting(hwnd, 0x1a, 0, "Other"); Assert.False(UiTheme.IsDark);
                SendSetting(hwnd, 0x1a, 0, "immersiveCOLORset"); SendMessageW(hwnd, Win32Theme.RefreshMessage, 0, 0);
                Assert.Equal(0x191919, ListColor(0x1000));
                scope.HighContrast = true; SendMessageW(hwnd, 0x31a, 0, 0); Assert.False(UiTheme.IsDark);
                scope.HighContrast = false; launcher.SelectTheme(UiThemeMode.Dark);
                Assert.Equal("深色 ▾", Text(button)); Assert.Equal(UiThemeMode.Dark, PerformanceSettings.ReadTheme(root));
                SendMessageW(hwnd, 0x111, 104, GetDlgItem(hwnd, 104)); Assert.Equal("Dark ▾", Text(button));
                Assert.Equal(0x191919, ListColor(0x1000)); Assert.Equal(0x191919, ListColor(0x1025)); Assert.Equal(0xf0f0f0, ListColor(0x1023));
                launcher.SelectTheme(UiThemeMode.Light); Assert.Equal("Light ▾", Text(button));
                Assert.Equal((nint)GetSysColor(5), ListColor(0x1000)); Assert.Equal((nint)GetSysColor(5), ListColor(0x1025));
                Assert.Equal((nint)GetSysColor(8), ListColor(0x1023));
            }
            finally { PathNative.PostMessageW(hwnd, 0x10, 0, 0); }
        });
    }

    [DllImport("user32")] internal static extern nint SendMessageW(nint hwnd, uint message, nint w, nint l);
    [DllImport("user32", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)] private static extern nint SendSetting(nint hwnd, uint message, nint w, string setting);
    [DllImport("user32")] private static extern uint GetSysColor(int index);
}
