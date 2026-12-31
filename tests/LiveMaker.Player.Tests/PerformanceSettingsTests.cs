using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Control;
using LiveMaker.Core.Host;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class PerformanceSettingsTests
{
    private const long MiB = CacheBudgets.MiB;
    internal static string Scratch() => TestArtifacts.DirectoryFor("perf-settings/" + Guid.NewGuid().ToString("N"));
    private static readonly ConsoleLocale En = new(false);
    internal static PerformanceSettings Load(string root, GameOptions? options = null, Action<string>? warn = null, Action<string>? info = null)
    {
        options ??= new("game"); warn ??= Assert.Fail; info ??= Assert.Fail;
        return new(options, root, PlayerFontSettings.ForGame(options, root, warn, info), warn, info, root);
    }
    private static JsonObject Json(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    [Fact]
    public void SaveAndResetMergeTheLatestSaveLocationAndAgentSettingsInTheSameSession()
    {
        string root = Scratch();
        using var data = new PathTests.IsolateData(root); data.Enter();
        var settings = Load(root);
        int writes = 0; settings.GlobalSaved += () => writes++;
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        var controller = new SaveLocationController(SaveLocationResolver.Resolve(game, playerRoot: root, writable: _ => true));
        controller.Execute("mode", "player-data", En);
        controller.Execute("game", Path.Combine(game, "custom"), En);
        var agent = new AgentControlSettings(false, true, true, 18745, true);
        AgentControlSettingsStore.Save(root, agent);
        PerformanceSettings.SaveTheme(UiThemeMode.Dark, root);
        var before = Json(settings.GlobalPath);
        settings.FrameCap.Set(120); settings.SaveGlobal();
        var saved = Json(settings.GlobalPath);
        Assert.Equal(120, (int)saved["frameCap"]!);
        Assert.Equal("dark", (string?)saved["theme"]);
        Assert.True(JsonNode.DeepEquals(before["saveLocation"], saved["saveLocation"]));
        Assert.True(JsonNode.DeepEquals(before["agentControl"], saved["agentControl"]));

        controller.Execute("game", "game-native", En);
        AgentControlSettingsStore.Save(root, agent with { HttpPort = 23456 });
        before = Json(settings.GlobalPath);
        settings.Reset();
        var reset = Json(settings.GlobalPath);
        Assert.False(reset.ContainsKey("frameCap"));
        Assert.True(JsonNode.DeepEquals(before["saveLocation"], reset["saveLocation"]));
        Assert.True(JsonNode.DeepEquals(before["agentControl"], reset["agentControl"]));
        Assert.Equal(SaveLocationMode.GameNative, controller.Snapshot().GameMode);
        Assert.Equal(agent with { HttpPort = 23456 }, AgentControlSettingsStore.Load(root));
        settings.Reset(); Assert.Equal(2, writes);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"frameCap":120,"theme":"dark","memorySaver":true}""")]
    [InlineData("""{"version":2,"frameCap":120,"theme":"dark","memorySaver":true}""")]
    [InlineData("""{"version":"1","frameCap":120,"theme":"dark","memorySaver":true}""")]
    public void InvalidGlobalDocumentFallsBackAndCannotBeOverwritten(string original)
    {
        string root = Scratch();
        var active = Load(root, warn: _ => { });
        File.WriteAllText(active.GlobalPath, original);
        List<string> warnings = [];
        var settings = Load(root, warn: warnings.Add);
        Assert.Contains(settings.GlobalPath, Assert.Single(warnings), StringComparison.Ordinal);
        Assert.Equal((60, UiThemeMode.Auto, false), (settings.FrameCap.Value, settings.Theme.Value, settings.MemorySaver.Value));
        Assert.Equal(UiThemeMode.Auto, PerformanceSettings.ReadTheme(root));
        Assert.False(PerformanceSettings.ReadMemorySaver(root));
        Assert.ThrowsAny<JsonException>(() => PerformanceSettings.SaveTheme(UiThemeMode.Light, root));
        active.FrameCap.Set(30); active.SaveGlobal();
        settings.Reset(); Assert.Equal(2, warnings.Count);
        Assert.Equal(original, File.ReadAllText(settings.GlobalPath));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }

    [Fact]
    public void OptionalFieldsValidateIndependentlyAndBothFilesPreserveExtensionsOnAtomicReplacement()
    {
        var root = Scratch(); var defaults = Load(root);
        Assert.Equal((60, false, false, CacheBudgets.Default, 30, 1d), (defaults.FrameCap.Value, defaults.Vsync.Value, defaults.Minimized.Value, defaults.Budgets, defaults.IdleSeconds.Value, defaults.Scale.Value));
        Assert.False(File.Exists(defaults.GlobalPath)); Assert.False(File.Exists(defaults.GamePath));
        const string original = """{"version":1,"frameCap":361,"vsync":1,"minimizedCap":true,"cache":{"imageMb":-1,"textureMb":4097,"audioMb":0,"atlasMb":"16","future":true},"log":{"file":"0","raylib":"debug","future":[1,2]},"future":{"v":3}}""";
        File.WriteAllText(defaults.GlobalPath, original);
        File.WriteAllText(defaults.GamePath, """{"version":1,"fonts":{"":"Original"},"windowScale":"1.5","future":{"g":4}}""");
        List<string> info = [], warnings = []; var s = Load(root, warn: warnings.Add, info: info.Add);
        Assert.Equal(7, info.Count);
        Assert.Equal((60, false, true, 128 * MiB, 128 * MiB, 0L, 16 * MiB, LogLevel.Debug, 1d),
            (s.FrameCap.Value, s.Vsync.Value, s.Minimized.Value, s.Image.Value, s.Texture.Value, s.Audio.Value, s.Atlas.Value, s.RayLevel.Value, s.Scale.Value));
        s.FrameCap.Set(30);
        if (OperatingSystem.IsWindows())
        {
            // Refuse replacement after staging the new file: the old document must remain complete.
            using (File.Open(s.GlobalPath, FileMode.Open, FileAccess.Read, FileShare.Read)) s.SaveGlobal();
            Assert.Equal(original, File.ReadAllText(s.GlobalPath)); Assert.Single(warnings); Assert.Empty(Directory.GetFiles(root, "*.tmp")); warnings.Clear();
        }
        s.SaveGlobal(); Assert.Empty(warnings); Assert.Equal(30, (int)Json(s.GlobalPath)["frameCap"]!);
        s.RememberScale(1.5); Assert.Equal(1.5, Load(root).Scale.Value); s.Reset();
        var g = Json(s.GlobalPath); Assert.Equal(1, (int)g["version"]!); Assert.Equal(3, (int)g["future"]!["v"]!); Assert.True((bool)g["cache"]!["future"]!);
        Assert.Equal("[1,2]", g["log"]!["future"]!.ToJsonString()); Assert.Equal(["future"], g["cache"]!.AsObject().Select(k => k.Key));
        Assert.Equal(["future"], g["log"]!.AsObject().Select(k => k.Key)); Assert.False(g.ContainsKey("frameCap")); Assert.False(g.ContainsKey("minimizedCap"));
        var game = Json(s.GamePath); Assert.Equal("Original", (string?)game["fonts"]![""]); Assert.Equal(4, (int)game["future"]!["g"]!); Assert.False(game.ContainsKey("windowScale"));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));

        File.Delete(s.GlobalPath); Directory.CreateDirectory(s.GlobalPath);
        s = Load(root, warn: warnings.Add); s.FrameCap.Set(45); s.SaveGlobal(); // An unwritable destination must not stop play or leak a temp file.
        Assert.Equal(45, s.FrameCap.Value); Assert.Contains(s.GlobalPath, Assert.Single(warnings), StringComparison.Ordinal); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }

    [Fact]
    public void ExplicitEvenDefaultValuedArgumentsAreTemporaryAndResetReinstatesThem()
    {
        string root = Scratch(); var paths = Load(root);
        File.WriteAllText(paths.GlobalPath, """{"version":1,"cache":{"imageMb":192,"textureMb":64},"log":{"file":"debug","raylib":"warn"}}""");
        File.WriteAllText(paths.GamePath, """{"version":1,"fonts":{},"windowScale":1.5}""");
        byte[] before = File.ReadAllBytes(paths.GlobalPath), gameBefore = File.ReadAllBytes(paths.GamePath);
        var cli = PlayerCommandLine.Parse(["game", "--scale", "1", "--image-cache-mb", "256", "--file-log-level", "trace"]);
        var s = Load(root, cli); string text = s.Describe(En, s.Scale.Value, false);
        Assert.Contains("Image: 256 MiB (command line)", text, StringComparison.Ordinal); Assert.Contains("Texture: 64 MiB (saved)", text, StringComparison.Ordinal);
        Assert.Contains("Frame rate cap: 60 (default)", text, StringComparison.Ordinal); Assert.Contains("Window size: 1× (command line)", text, StringComparison.Ordinal);
        Assert.Contains(s.GlobalPath, text, StringComparison.Ordinal); Assert.Contains(s.GamePath, text, StringComparison.Ordinal);
        Assert.Equal((LogLevel.Trace, UiText.PsCli, LogLevel.Warn), (s.FileLevel.Value, s.FileLevel.Source, s.RayLevel.Value));
        Assert.Equal(before, File.ReadAllBytes(s.GlobalPath)); Assert.Equal(gameBefore, File.ReadAllBytes(s.GamePath));
        s.Vsync.Set(true); s.SaveGlobal(); Assert.Equal(192, (int)Json(s.GlobalPath)["cache"]!["imageMb"]!); Assert.Equal("debug", (string?)Json(s.GlobalPath)["log"]!["file"]);
        s.Image.Set(8 * MiB); s.SaveGlobal(); s.RememberScale(.5); Assert.Equal(8 * MiB, s.Image.Value); Assert.Equal(.5, Load(root).Scale.Value);
        s.Reset(); Assert.Equal((256 * MiB, UiText.PsCli, 1d, UiText.PsCli), (s.Image.Value, s.Image.Source, s.Scale.Value, s.Scale.Source));
        Assert.Equal(["version"], Json(s.GlobalPath).Select(k => k.Key)); Assert.False(Json(s.GamePath).ContainsKey("windowScale"));
    }

    [Fact]
    public void AutomationNeitherReadsNorRewritesEitherPreferenceFile()
    {
        string root = Scratch(); var s = Load(root); const string bad = "this is deliberately not JSON";
        File.WriteAllText(s.GlobalPath, bad); File.WriteAllText(s.GamePath, bad);
        GameOptions o = new("game");
        foreach (var a in new[] { o with { Hidden = true }, o with { VirtualTime = true }, o with { Scenario = "route" }, o with { AutoClick = true }, o with { DebugCommands = new() }, o with { Frames = 3 } })
        {
            s = Load(root, a); Assert.Equal((false, 60, 1d), (s.Minimized.Value, s.FrameCap.Value, s.Scale.Value));
            Assert.Equal(30, s.IdleSeconds.Value); s.RememberScale(2); s.FrameCap.Set(144); s.IdleSeconds.Set(0); s.SaveGlobal(); s.Reset();
        }
        Assert.Equal(bad, File.ReadAllText(s.GlobalPath)); Assert.Equal(bad, File.ReadAllText(s.GamePath));
    }

    [Fact]
    public void MinimizeAppliesOnlyTheTemporaryTargetAndRestoresEvenUnlimited()
    {
        var settings = Load(Scratch()); settings.FrameCap.Set(144); settings.Minimized.Set(true);
        int cap = -1; var tuning = new PlaybackTuning(new(), n => cap = n, _ => { }, (_, _, _) => { }, settings);
        tuning.Restore(); Assert.Equal(144, cap); tuning.WindowMinimized(false); Assert.Equal(144, cap);
        tuning.WindowMinimized(true); Assert.Equal(10, cap); Assert.Equal(144, tuning.FrameCap);
        tuning.Execute(ConsoleHelp.Lookup("fps", En), "unlimited", En); Assert.Equal(10, cap);
        tuning.WindowMinimized(false); Assert.Equal(0, cap); tuning.WindowMinimized(true); Assert.Equal(10, cap);
        tuning.Execute(ConsoleHelp.Lookup("minimized", En), "off", En); Assert.Equal(0, cap);
        settings.Minimized.Set(true); settings.SaveGlobal(); var hidden = Load(Path.GetDirectoryName(settings.GlobalPath)!, new("game") { Hidden = true });
        var untouched = new PlaybackTuning(new(), n => cap = n, _ => { }, (_, _, _) => { }, hidden); untouched.Restore(); untouched.WindowMinimized(true); Assert.Equal(60, cap);
    }

    [Fact]
    public void WindowSizingFitsTheLargestPresetAndOnlyExplicitSelectionsAreRemembered()
    {
        Assert.Equal(1, WindowSizing.Fit(800, 600, 2, 1.5, 1600, 1200)); Assert.Equal(.75, WindowSizing.Fit(800, 600, .75, 1, 1920, 1080));
        Assert.Equal(.5, WindowSizing.Fit(800, 600, 2, 2, 600, 400));
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for hidden window resize verification.");
        var s = Load(Scratch()); s.RememberScale(2); byte[] before = File.ReadAllBytes(s.GamePath);
        using var window = new PlayerWindow(3200, 2400, 80, 60, hidden: true) { ScaleSelected = s.RememberScale };
        window.RestoreSize(new("game"), s.Scale, initial: true);
        Assert.Equal(WindowSizing.FitSaved(3200, 2400, 2, window.Handle, window.Dpi.X), window.SelectedScale);
        Raylib.SetWindowSize(600, 460); Raylib.PollInputEvents(); // The same framebuffer change as a border drag.
        Assert.Equal(before, File.ReadAllBytes(s.GamePath));
        window.SetScale(1); Assert.False(Json(s.GamePath).ContainsKey("windowScale"));
        window.ApplyShortcuts(LocalizationOverlay.EmptyInput with { DownKeys = [341], PressedKeys = [45] }); Assert.Equal(.75, Load(Path.GetDirectoryName(s.GamePath)!).Scale.Value);
    }

    internal sealed class Host(string root, PerformanceCommands commands) : IDebugPlayer
    {
        public DebugPlayerStatus Status() => ConsoleInteractionTests.ExamplePlayer(root) with { MemorySaver = commands.MemorySaver, Budgets = commands.Budgets, IdleSeconds = commands.IdleSeconds, RecordingLeft = commands.RecordingLeft };
        public CacheDialogSnapshot CacheSnapshot() => commands.Snapshot();
        public IEnumerable<string> Candidates(string command) => [];
        public string Execute(CommandSpec c, string? a, ConsoleLocale ui, string? operand = null) => commands.Execute(c, a?.ToLowerInvariant(), operand, ui);
    }
    internal static Dictionary<string, CacheStatistics> Example(CacheBudgets b) => new()
    {
        ["images"] = new(18, 12478054, 12672, 0, 0, b.Image, 6186600), ["textures"] = new(16, 12478054, 111456, 0, 0, b.Texture, 6186600),
        ["audio"] = new(4, 903700, 31, 4, 0, b.Audio, 903700), ["fontAtlases"] = new(1, 4 * MiB, 6624, 1, 0, b.Atlas),
        ["fontFaces"] = new(2, MiB, 0, 2, 0) { FontStorage = new(2, 28 * MiB, MiB / 2, MiB) }
    };

    [Fact]
    public async Task CacheEditsAreQueuedWithLiveTrimmingAndOnlyInspectionConsumesCounterDeltas()
    {
        string root = Scratch(); var s = Load(root); var b = s.Budgets;
        var lru = new BudgetCache<string, int>(b.Image); lru.Set("pinned", 1, 8 * MiB); lru.Set("cold", 2, MiB); lru.TryGet("cold", out _);
        Dictionary<string, CacheStatistics> Stats() { var snapshot = Example(b); snapshot["images"] = lru.Statistics; return snapshot; }
        using var recording = new PerformanceRecording(root, () => "test", () => default, Stats, TimeProvider.System);
        var perf = new PerformanceCommands(s, recording, Stats, value => { b = value; lru.BudgetBytes = value.Image; lru.Trim((key, _) => key == "pinned"); }, () => 1, false, () => { });
        using var vm = new LmVm(new MemoryScriptSource()); var q = new DebugCommandQueue { Locale = new(false) }; using var session = new DebugSession(vm, q, new()) { Player = new Host(root, perf) };
        DebugReply Run(string cmd) { var t = q.Submit(cmd); session.RunPending(); return t.GetAwaiter().GetResult(); }
        var table = Run("cache").Text; Assert.Contains("1 / 0 / 0", table, StringComparison.Ordinal);
        Assert.Contains("28.0 MiB mapped (0.5 MiB resident), 1.0 MiB managed", table, StringComparison.Ordinal);
        var edit = q.Submit("cache image 0"); Assert.False(edit.IsCompleted); Assert.Equal(9 * MiB, lru.Statistics.Bytes);
        session.RunPending(); Assert.Equal("Preset: Custom", (await edit).Text); Assert.Equal(8 * MiB, lru.Statistics.PinnedBytes); Assert.Equal(MiB * 8, lru.Statistics.Bytes);
        var peek = q.CacheSnapshot(); session.RunPending(); Assert.Equal(1, (await peek).Usage[0].Evictions); // Must not consume the console delta.
        var row = Run("cache").Text.Split('\n')[1]; Assert.Contains("8.0 MiB", row, StringComparison.Ordinal); Assert.EndsWith("0 / 0 / 1", row, StringComparison.Ordinal);
        Assert.Equal("Evict when idle: off", Run("cache idle off").Text);
        Assert.Equal("Preset: 64 MiB", Run("cache 64").Text); Assert.Equal(CacheBudgets.ForTier(64), b); Assert.Equal(0, s.IdleSeconds.Value);
        Assert.Contains("Preset: 64 MiB · Evict when idle: off", Run("cache").Text, StringComparison.Ordinal);
        Assert.Equal("Evict when idle: 60 s", Run("cache idle 60").Text);
        Assert.Equal("Preset: 128 MiB", Run("cache default").Text); Assert.Equal(CacheBudgets.Default, b); Assert.Equal(30, s.IdleSeconds.Value);
        foreach (string bad in new[] { "cache standard", "cache low", "cache 96", "cache 256 3", "cache idle 4", "cache idle 3601", "cache idle", "cache idle 1.5", "cache edit 2", "cache atlas -1", "cache audio 4097", "cache texture 2.5", "cache image", "cache images 0", "settings defaults", "perf record 4", "perf record 601", "perf record stop" }) Assert.False(Run(bad).Success, bad);
        Assert.Equal("Unavailable in this run: cache edit.", Run("cache edit").Text);
        Assert.Contains("cache [32|64|128|256|512|default|image|texture|audio|atlas N|idle N|off|edit]", Run("cache standard").Text, StringComparison.Ordinal);
        Assert.Contains("Example: cache idle 60", Run("help cache").Text, StringComparison.Ordinal);
        Assert.True(Run("cache texture 4096").Success); Assert.Equal(4096 * MiB, b.Texture);
        var menu = ConsoleMenu.Build(En, session.Status(), true, false)[1].Items!;
        Assert.Contains(menu.Single(i => i.Id == nameof(UiText.PsCache)).Items!, i => i.Checked && !i.Enabled && i.Text.Contains("texture 4096", StringComparison.Ordinal));
        Run("cache 512"); Assert.DoesNotContain(ConsoleMenu.Build(En, session.Status(), true, false)[1].Items!.Single(i => i.Id == nameof(UiText.PsCache)).Items!, i => i.Id == "custom-cache");
        Assert.Equal(["32", "64", "128", "256", "512", "default", "image", "texture", "audio", "atlas", "idle", "edit"], CompletionWord.At("cache ", 6).Candidates());
        Assert.Contains("off", CompletionWord.At("cache idle ", 11).Candidates()); Assert.Equal("Evict when idle: off", Run("cache idle 0").Text);
        foreach (var (text, expected) in new[] { ("perf rec", "record"), ("perf record st", "stop"), ("cache te", "texture"), ("minimized of", "off"), ("settings re", "reset") })
            Assert.Contains(expected, CompletionWord.At(text, text.Length).Candidates());
        Assert.True(Run("perf record").Success); var menuStatus = session.Status(); Assert.InRange(menuStatus.Player!.RecordingLeft!.Value, 29, 30);
        var perfMenu = ConsoleMenu.Build(En, menuStatus with { Player = menuStatus.Player with { RecordingLeft = 12 } }, true, false)[1].Items!.Single(i => i.Id == nameof(UiText.CPerf));
        Assert.Contains(perfMenu.Items!, i => i.Text == "Stop recording (12 s left)\tperf record stop" && i.Command == "perf record stop");
        Assert.True(Run("perf record stop").Success);
    }

    private sealed class Clock : TimeProvider
    {
        public int Ms; public override long TimestampFrequency => 1000; public override long GetTimestamp() => Ms;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddMilliseconds(Ms);
    }
    [Fact]
    public async Task ManualGcRunsAtTheGameThreadSafePointAndReportsBothSnapshots()
    {
        string root = Scratch(); var settings = Load(root);
        Dictionary<string, CacheStatistics> Stats() => Example(settings.Budgets);
        using var recorder = new PerformanceRecording(root, () => "test", () => default, Stats, TimeProvider.System);
        var commands = new PerformanceCommands(settings, recorder, Stats, _ => Assert.Fail(), () => 1, false, () => Assert.Fail());
        using var vm = new LmVm(new MemoryScriptSource()); var queue = new DebugCommandQueue { Locale = new(false) };
        using var session = new DebugSession(vm, queue, new()) { Player = new Host(root, commands) };
        Assert.False(session.Command("gc now").Success);
        var pending = queue.Submit("GC"); Assert.False(pending.IsCompleted);
        int gen2 = GC.CollectionCount(GC.MaxGeneration);
        session.RunPending(); Assert.True(GC.CollectionCount(GC.MaxGeneration) > gen2);
        var reply = await pending; Assert.True(reply.Success);
        Assert.Matches(@"Full GC: [\d.]+ ms \(before → after, MiB\)\nHeap: [\d.]+ → [\d.]+ · GC committed: [\d.]+ → [\d.]+\nWS: [\d.]+ → [\d.]+ · Private: [\d.]+ → [\d.]+", reply.Text);
        Assert.Contains("full compacting GC", session.Command("help gc").Text, StringComparison.Ordinal);
        session.Command("lang zh"); Assert.Contains("执行一次完整压缩 GC", session.Command("help gc").Text, StringComparison.Ordinal);
    }
    [Fact]
    public void RecorderSamplesWallTimeAndComputesOneSummaryForExpiryAndEarlyStop()
    {
        string root = Scratch(); var time = new Clock(); var log = new PlayerLog();
        using var recorder = new PerformanceRecording(root, () => "作:品/＜A＞?", () => new(time.Ms, 42, 3, "p"), () => Example(CacheBudgets.Default), time);
        var path = recorder.Start(5, En).Split(": ", 2)[1]; Assert.EndsWith("perf-作_品_＜A＞_-19700101-000000.jsonl", path, StringComparison.Ordinal);
        time.Ms = 300; Assert.Equal("Already recording (5 s left).", recorder.Start(30, En));
        for (time.Ms = 10; time.Ms <= 5000; time.Ms += 10) { recorder.Presented(); recorder.Update(En, log); }
        Assert.Null(recorder.Remaining); Assert.Throws<FormatException>(() => recorder.Stop(En));
        var records = File.ReadLines(path).Select(s => JsonSerializer.Deserialize(s, PerformanceJsonContext.Default.PerformanceRecord)!).ToArray();
        Assert.Equal(["start", "sample", "sample", "sample", "sample", "final"], records.Select(r => r.Kind));
        Assert.Equal(499, records.Sum(r => r.Frames!.Count)); Assert.All(records, r => Assert.Equal(42, r.Instructions));
        Assert.All(records, r => { Assert.NotNull(r.Generations); Assert.Equal(5, r.Generations.Length); Assert.True(r.GcCommittedBytes >= 0); });
        long cursor = 0; LogView? view = null; string summary = string.Join('\n', log.Read(ref cursor, ref view, out _).Select(l => l.Message));
        var start = records[0]; var end = records[^1];
        Assert.Contains("Average FPS: 100.0 · p95 frame time: 10.0 ms", summary, StringComparison.Ordinal);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"Alloc: {(end.AllocatedBytes - start.AllocatedBytes) / (5d * MiB):F1} MiB/s"), summary, StringComparison.Ordinal);
        Assert.Contains("GC 0/1/2: " + string.Join('/', end.Collections.Zip(start.Collections, (a, b) => a - b)), summary, StringComparison.Ordinal);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"Peak working set: {records.Max(r => r.WorkingSetBytes) / (double)MiB:F1} MiB"), summary, StringComparison.Ordinal);
        Assert.EndsWith(path, summary, StringComparison.Ordinal);
        recorder.Start(30, En); Assert.Equal(30, recorder.Remaining); time.Ms += 1500;
        var filename = recorder.Stop(new(true)).Split('\n')[^1]; Assert.Equal(2, File.ReadAllLines(filename).Length);
        string again = recorder.Start(5, En); Assert.Contains("Recording performance:", again, StringComparison.Ordinal); Assert.Equal(3, Directory.GetFiles(root, "*.jsonl").Length);
    }
}
