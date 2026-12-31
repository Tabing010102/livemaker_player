using System.Text.Json.Nodes;
using LiveMaker.Core.Host;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class MemorySaverTests
{
    [Fact]
    public void StartupReadsUserSettingsOnlyWhenThePreferredRootIsUnwritable()
    {
        string root = Path.GetFullPath(PerformanceSettingsTests.Scratch());
        string data = Path.Combine(root, "data"), local = Path.Combine(root, "local"), blocked = Path.Combine(root, "blocked");
        string user = Directory.CreateDirectory(Path.Combine(local, "LiveMakerPlayer")).FullName;
        File.WriteAllText(Path.Combine(user, "settings.json"), """{"version":1,"memorySaver":true}""");
        File.WriteAllText(blocked, "occupied");
        string? oldData = Environment.GetEnvironmentVariable("LM_DATA_DIR"), oldLocal = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", local);
            Environment.SetEnvironmentVariable("LM_DATA_DIR", data);
            Assert.False(PerformanceSettings.ReadMemorySaver());
            Assert.Equal(data, PlayerDataPaths.Root);
            Assert.False(File.Exists(Path.Combine(data, "settings.json")));

            Environment.SetEnvironmentVariable("LM_DATA_DIR", blocked);
            Assert.True(PerformanceSettings.ReadMemorySaver());
            Assert.Equal(user, PlayerDataPaths.Root);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LM_DATA_DIR", oldData);
            Environment.SetEnvironmentVariable("LOCALAPPDATA", oldLocal);
        }
    }

    [Fact]
    public void StartupAndGameReadTheSameGlobalBooleanAndOnlyPersistEnabled()
    {
        string root = PerformanceSettingsTests.Scratch();
        var settings = PerformanceSettingsTests.Load(root);
        Assert.False(PerformanceSettings.ReadMemorySaver(root));
        foreach (var old in new[] { "not JSON", "[]", "{}", """{"version":1,"memorySaver":false}""", """{"version":1,"memorySaver":1}""", """{"version":1,"memorySaver":"true"}""" })
        {
            File.WriteAllText(settings.GlobalPath, old);
            Assert.False(PerformanceSettings.ReadMemorySaver(root));
            settings = PerformanceSettingsTests.Load(root, warn: _ => { }, info: _ => { });
            Assert.False(settings.MemorySaver.Value); Assert.Equal(old, File.ReadAllText(settings.GlobalPath));
        }
        File.WriteAllText(settings.GlobalPath, """{"version":1,"future":{"id":7}}""");
        var warnings = new List<string>(); settings = PerformanceSettingsTests.Load(root, warn: warnings.Add);
        settings.SaveGlobal(memorySaver: true);
        Assert.True(PerformanceSettings.ReadMemorySaver(root)); Assert.True(PerformanceSettingsTests.Load(root).MemorySaver.Value);
        if (OperatingSystem.IsWindows())
        {
            using (File.Open(settings.GlobalPath, FileMode.Open, FileAccess.Read, FileShare.Read)) settings.SaveGlobal(memorySaver: false);
            Assert.Single(warnings); Assert.True(settings.MemorySaver.Value); Assert.True(PerformanceSettings.ReadMemorySaver(root));
        }
        var hidden = PerformanceSettingsTests.Load(root, new("game") { Hidden = true });
        Assert.False(hidden.MemorySaver.Value); hidden.Reset(); Assert.True(PerformanceSettings.ReadMemorySaver(root));
        settings.Reset(); var json = JsonNode.Parse(File.ReadAllText(settings.GlobalPath))!.AsObject();
        Assert.Equal(7, (int?)json["future"]!["id"]); Assert.False(json.ContainsKey("memorySaver")); Assert.False(settings.MemorySaver.Value);
    }

    [Fact]
    public void OnlyUnboundedPlayOrTheLauncherWithNoExplicitGcLevelNeedsARelay()
    {
        using var data = new PathTests.IsolateData(PerformanceSettingsTests.Scratch()); data.Enter();
        var path = Path.Combine(Directory.CreateDirectory(PlayerDataPaths.Root).FullName, "settings.json");
        const string modern = "DOTNET_GCConserveMemory", legacy = "COMPlus_GCConserveMemory", config = "System.GC.ConserveMemory";
        var beforeModern = Environment.GetEnvironmentVariable(modern); var beforeLegacy = Environment.GetEnvironmentVariable(legacy);
        var beforeConfig = AppContext.GetData(config);
        try
        {
            Environment.SetEnvironmentVariable(modern, null); Environment.SetEnvironmentVariable(legacy, null); AppContext.SetData(config, null);
            bool Game(params string[] options) => MemorySaverLaunch.ShouldRelaunch(["game", .. options], launcher: false);
            Assert.False(Game()); Assert.False(MemorySaverLaunch.ShouldRelaunch([], launcher: true));
            File.WriteAllText(path, """{"version":1,"memorySaver":true}""");
            bool needsRelay = MemorySaverLaunch.CurrentLevel == 0; // A test runner itself can have a nondefault GC.
            Assert.Equal(needsRelay, Game()); Assert.Equal(needsRelay, Game("--perf-log", "perf.jsonl", "--debug-console", "--timeout-ms", "0"));
            Assert.Equal(needsRelay, Game("--font", "--l10n-actions")); // An option-looking value is still a value.
            Assert.Equal(needsRelay, MemorySaverLaunch.ShouldRelaunch([], launcher: true)); Assert.False(MemorySaverLaunch.ShouldRelaunch([], launcher: false));
            string[][] excluded = [["-h"], ["--help"], ["--demo"], ["--media-probe", "media", "out"], ["game", "-h"], ["game", "--hidden"],
                ["game", "--virtual-time"], ["game", "--auto-click"], ["game", "--scenario", "route", "--report", "result", "--captures", "shots"],
                ["game", "--report", "result"], ["game", "--captures", "shots"], ["game", "--capture-at-ms", "10"], ["game", "--screenshot-ms", "5"],
                ["game", "--timeout-ms", "60000"], ["game", "--exit-ms", "1"], ["game", "--max-frames", "2"], ["game", "--stop-after-pages", "1"],
                ["game", "--wall-timeout-ms", "2"], ["game", "--coverage"], ["game", "--l10n-actions", "unopened.json"], ["game", "--unknown"], ["game", "--frames", "x"]];
            Assert.All(excluded, args => Assert.False(MemorySaverLaunch.ShouldRelaunch(args, launcher: false)));
            foreach (var name in new[] { modern, legacy })
            {
                foreach (var value in new[] { "0", "4", "7", "invalid" })
                {
                    Environment.SetEnvironmentVariable(name, value);
                    Assert.False(Game()); Assert.False(MemorySaverLaunch.ShouldRelaunch([], launcher: true));
                    Assert.Equal(value, Environment.GetEnvironmentVariable(name));
                }
                Environment.SetEnvironmentVariable(name, null);
            }
            foreach (var value in new[] { "0", "8" }) { AppContext.SetData(config, value); Assert.False(Game()); }
        }
        finally
        {
            Environment.SetEnvironmentVariable(modern, beforeModern); Environment.SetEnvironmentVariable(legacy, beforeLegacy);
            AppContext.SetData(config, beforeConfig);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepliesAndMenuUseTheSavedValueAndOnlyFlagADifferenceFromTheRunningGc(bool active)
    {
        string root = PerformanceSettingsTests.Scratch();
        var s = new PerformanceSettings(new("game"), root, null, Assert.Fail, Assert.Fail, root, memorySaverActive: active);
        var ui = new ConsoleLocale(true); var queue = new DebugCommandQueue { Locale = ui };
        using var recording = new PerformanceRecording(root, () => "test", () => default, () => PerformanceSettingsTests.Example(s.Budgets), TimeProvider.System);
        var commands = new PerformanceCommands(s, recording, () => PerformanceSettingsTests.Example(s.Budgets), _ => { }, () => 1, false, () => { });
        using var vm = new LmVm(new MemoryScriptSource()); using var session = new DebugSession(vm, queue, new()) { Player = new PerformanceSettingsTests.Host(root, commands) };
        ConsoleMenuItem Menu(DebugStatus? status)
        {
            var game = ConsoleMenu.Build(ui, status, true, false)[1].Items!;
            int index = Array.FindIndex(game, i => i.Id == nameof(UiText.PsMinimized)) + 1;
            Assert.Equal(nameof(UiText.MemSaverMenu), game[index].Id); return game[index];
        }
        string off = active ? "关，重启 Player 后生效" : "关", on = active ? "开" : "开，重启 Player 后生效";
        Assert.False(Menu(null).Enabled);
        var item = Menu(session.Status()); Assert.True(item.Enabled); Assert.False(item.Checked);
        Assert.Equal("省内存模式（重启播放器后生效）", item.Text); Assert.Equal("memsaver on", item.Command);
        Assert.Equal("省内存模式: " + off, session.Command("MEMSAVER").Text); Assert.False(File.Exists(s.GlobalPath));
        Assert.False(session.Command("memsaver toggle").Success); Assert.False(session.Command("memsaver off now").Success);
        Assert.Equal("省内存模式: " + on, session.Command(item.Command!).Text);
        Assert.Contains("最小化时降到 10 FPS：关（默认）\n省内存模式：" + on + "（已保存）", session.Command("settings").Text, StringComparison.Ordinal);
        item = Menu(session.Status()); Assert.True(item.Checked); Assert.Equal("memsaver off", item.Command);
        Assert.Equal("省内存模式: " + off, session.Command(item.Command!).Text);
        Assert.False(JsonNode.Parse(File.ReadAllText(s.GlobalPath))!.AsObject().ContainsKey("memorySaver"));
        session.Command("memsaver on"); Assert.Contains("省内存模式：" + off + "（默认）", session.Command("settings reset").Text, StringComparison.Ordinal);
        Assert.False(Menu(session.Status()).Checked); Assert.Equal(["on", "off"], CompletionWord.At("memsaver ", 9).Candidates());
        Assert.Contains("查看或切换省内存模式。更改在下次启动 Player 时生效。", session.Command("help memsaver").Text, StringComparison.Ordinal);
        session.Command("lang en"); Assert.Equal("Memory saver (after restarting Player)", Menu(session.Status()).Text);
        Assert.Equal("Memory saver: off" + (active ? ", takes effect after restarting the Player" : ""), session.Command("memsaver").Text);
        Assert.Equal("Usage: memsaver [on|off]\nShow or change memory saver mode. Changes apply the next time the Player starts.\nExample: memsaver on", session.Command("help memsaver").Text);
    }
}
