using System.Text;
using System.Text.Json;
using LiveMaker.Core.Host;
using LiveMaker.Player.Diagnostics;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class PerformanceSettingsIntegrationTests
{
    private sealed class SummarySignal : TextWriter
    {
        public readonly TaskCompletionSource Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override Encoding Encoding => Encoding.UTF8;
        public override void WriteLine(string? s) { if (s?.StartsWith("Average FPS:", StringComparison.Ordinal) == true) Finished.TrySetResult(); }
    }

    [Fact]
    public async Task OffscreenInteractivePlayerRestoresActualResourcesAndMakesAFiveSecondRecording()
    {
        var game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME"); var evidence = Environment.GetEnvironmentVariable("LM_PERF_SETTINGS_RUN_DIR");
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1" || game is null || string.IsNullOrWhiteSpace(evidence))
            Assert.Skip("Set LM_PERF_SETTINGS_RUN_DIR for the offscreen interactive acceptance run, with Windows, LM_GPU_TESTS=1 and LM_SAMPLE_GAME.");
        string root = Directory.CreateDirectory(Path.Combine(evidence, Guid.NewGuid().ToString("N"))).FullName;
        using var isolate = new PathTests.IsolateLocal(Path.Combine(root, "profile")); isolate.Enter();
        var saves = Directory.CreateDirectory(Path.Combine(root, "saves")); Directory.CreateDirectory(PlayerDataPaths.Root);
        var global = Path.Combine(PlayerDataPaths.Root, "settings.json"); var local = Path.Combine(saves.FullName, "player-settings.json");
        File.WriteAllText(global, """{"version":1,"frameCap":30,"minimizedCap":true,"cache":{"imageMb":192,"textureMb":160,"audioMb":48,"atlasMb":16},"log":{"file":"debug","raylib":"warn"}}""");
        File.WriteAllText(local, """{"version":2,"fonts":{},"windowScale":0.75}""");
        var initialGlobal = File.ReadAllBytes(global); var initialGame = File.ReadAllBytes(local);
        string file = Path.Combine(root, "logs", "player.log"); Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var options = PlayerCommandLine.Parse([game, "--inactive", "continue", "--no-audio", "--no-splash", "--save-dir", saves.FullName, "--midi-bank", "none", "--log", file,
            "--texture-cache-mb", "96", "--perf-log", Path.Combine(root, "launch.jsonl"), "--perf-title", "2", "--console-lang", "en"]);
        var port = new DebugCommandQueue(); using var writer = File.CreateText(file); using var signal = new SummarySignal(); var log = new PlayerLog(writer, stdout: signal);
        var status = port.Status(); var all = port.Submit("settings"); var cache = port.Submit("cache"); var start = port.Submit("perf record 5");
        bool hidden = false; (int Width, int Height) client = default;
        var token = TestContext.Current.CancellationToken;
        var gameTask = Task.Run(() => GameApplication.Execute(options, log, () =>
        { hidden = Raylib.IsWindowHidden(); client = (Raylib.GetScreenWidth(), Raylib.GetScreenHeight()); }, port), token);
        GameRunResult result;
        try
        {
            var snapshot = await status.WaitAsync(TimeSpan.FromSeconds(30), token); Assert.True(hidden);
            Assert.Equal((30, true, PerformancePage.Vm, LogLevel.Debug, LogLevel.Warn), (snapshot.Player!.FrameCap, snapshot.Player.MinimizedCap, snapshot.Player.Perf, snapshot.FileLevel, snapshot.RayLevel));
            string reply = (await all).Text; Assert.Contains("Window size: 0.75× (saved)", reply, StringComparison.Ordinal); Assert.Contains("Texture: 96 MiB (command line)", reply, StringComparison.Ordinal);
            Assert.Contains("192 MiB", (await cache).Text, StringComparison.Ordinal); Assert.True((await start).Success);
            await signal.Finished.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
            Assert.Equal(initialGlobal, File.ReadAllBytes(global)); Assert.Equal(initialGame, File.ReadAllBytes(local));
            Assert.True((await port.Submit("cache image 0")).Success); var shrunk = (await port.Submit("cache")).Text.Split('\n')[1];
            Assert.Matches(@"^Image +[\d.]+ MiB +[\d.]+ MiB +0 MiB", shrunk);
            var reset = await port.Submit("settings reset"); Assert.Contains("Texture: 96 MiB (command line)", reset.Text, StringComparison.Ordinal);
            Assert.Contains("Frame rate cap: 60 (default)", reset.Text, StringComparison.Ordinal);
            Assert.Equal(60, (await port.Status()).Player!.FrameCap);
        }
        finally { _ = port.Submit("quit"); result = await gameTask.WaitAsync(TimeSpan.FromSeconds(30), token); }
        writer.Close(); Assert.Empty(result.Errors); Assert.True(result.Instructions > 0); Assert.Equal(WindowSizing.Size(result.Width, result.Height, .75, result.DpiScale), client);
        var path = Assert.Single(Directory.GetFiles(Path.Combine(root, "logs", "perf"), "*.jsonl"));
        var rows = File.ReadLines(path).Select(l => JsonSerializer.Deserialize(l, PerformanceJsonContext.Default.PerformanceRecord)!).ToArray();
        Assert.Equal("start", rows[0].Kind); Assert.Equal("final", rows[^1].Kind); Assert.True(rows[^1].ElapsedMs >= 5000); Assert.Contains(rows, r => r.Kind == "sample");
        Assert.All(rows, r => { Assert.Equal(96 * CacheBudgets.MiB, r.Caches!["textures"].BudgetBytes); Assert.Equal(192 * CacheBudgets.MiB, r.Caches["images"].BudgetBytes); });
        string text = File.ReadAllText(file); Assert.Contains("p95 frame time:", text, StringComparison.Ordinal); Assert.Contains("Peak working set:", text, StringComparison.Ordinal); Assert.Contains(path, text, StringComparison.Ordinal);
        Assert.Equal("final", JsonSerializer.Deserialize(File.ReadLines(options.PerfLog!).Last(), PerformanceJsonContext.Default.PerformanceRecord)!.Kind);
    }
}
