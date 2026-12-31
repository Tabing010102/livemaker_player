using LiveMaker.Core.Archive;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Presentation;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class PlayerUxTests
{
    [Fact]
    public void ScriptFaultDisplaysTheLoggedLocationDetailAndActualFile()
    {
        string path = Path.Combine(TestArtifacts.DirectoryFor("fault-dialog"), "自定义.log");
        var error = new VmTraceEntry(51, "exception", "Array index out of range.", new(@"test\イベント.lsb", 4, 17));
        string message;
        using (var writer = File.CreateText(path))
        {
            var log = new PlayerLog(writer);
            log.VmEntry(error);
            message = GameApplication.FormatScriptFault(error, log.FilePath);
        }
        Assert.Contains("脚本位置 / Script: test\\イベント.lsb:17 [pc=4]", message, StringComparison.Ordinal);
        Assert.Contains(error.Detail, message, StringComparison.Ordinal);
        Assert.Contains(path, message, StringComparison.Ordinal);
        Assert.Contains($"{error.Detail} at {error.Location}", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalizedHelpCoversEveryPlayerShortcutAndRejectsBadCommands()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var port = new DebugCommandQueue();
        var log = new PlayerLog(); using var session = new DebugSession(vm, port, log);
        Task<DebugReply> Run(string command) { var task = port.Submit(command); session.RunPending(); return task; }
        (string Command, string Key)[] keys = [("console", "F3"), ("perf", "F4"), ("overlay", "F6"), ("language", "F7"), ("font", "F8 / Shift+F8"),
            ("reload", "F9"), ("layout", "F10"), ("full", "F11 / Alt+Enter"), ("scale", "Ctrl+= / Ctrl+-"), ("shot", "F12"), ("quit", "Alt+F4"), ("mute", "Ctrl+M"), ("restart", "Ctrl+Shift+R")];
        foreach (bool chinese in new[] { true, false })
        {
            var change = await Run(chinese ? "lang zh" : "lang en"); Assert.True(change.Success);
            Assert.Contains(chinese ? "控制台语言" : "Console language", change.Text, StringComparison.Ordinal);
            var summary = (await Run("HELP")).Text; Assert.Contains(chinese ? "本地化:" : "Translation:", summary, StringComparison.Ordinal);
            foreach (var (command, key) in keys)
            {
                Assert.Contains($"{command} [{key}]", summary, StringComparison.Ordinal);
                var reply = await Run("help " + command); Assert.True(reply.Success);
                Assert.Contains((chinese ? "用法: " : "Usage: ") + command, reply.Text, StringComparison.Ordinal);
                Assert.Contains((chinese ? "快捷键: " : "Shortcut: ") + key, reply.Text, StringComparison.Ordinal);
            }
            foreach (var name in new[] { "help", "lang", "level", "filelevel", "raylevel", "trace", "filter", "vars", "set", "get", "find", "fps", "vsync", "speed" })
                Assert.Contains(chinese ? "示例:" : "Example:", (await Run("help " + name)).Text, StringComparison.Ordinal);
            var invalid = await Run("level 3"); Assert.False(invalid.Success); Assert.Contains("trace|debug|info|warn|error", invalid.Text, StringComparison.Ordinal);
            Assert.Contains(chinese ? "未知变量" : "Unknown variable", (await Run("get missing")).Text, StringComparison.Ordinal);
            Assert.Contains(chinese ? "双引号" : "quote", (await Run("font \"missing")).Text, StringComparison.Ordinal);
            Assert.False((await Run("help undocumented")).Success); Assert.False((await Run("fps 20 30")).Success);
            Assert.False((await Run("speed 2")).Success); // Headless command port cannot retime automation.
            Assert.Contains("volume [0..100|+N|-N|reset|edit]", (await Run("help volume")).Text, StringComparison.Ordinal);
            Assert.False((await Run("volume edit")).Success);
        }
    }

    [Fact]
    public void ClockCarriesFractionsAcrossRateFocusAndFrameCapChanges()
    {
        var clock = new PlaybackClock(); var ui = new ConsoleLocale(false);
        int cap = -1; bool sync = false; (int Cap, bool Sync, double Speed) title = default;
        var tuning = new PlaybackTuning(clock, v => cap = v, v => sync = v, (f, v, s) => title = (f, v, s));
        string Run(string cmd, string? arg) => tuning.Execute(ConsoleHelp.Lookup(cmd, ui), arg, ui);
        Assert.Equal(10, clock.Update(10, false)); Run("speed", "0.25");
        for (int i = 11; i <= 13; i++) Assert.Equal(10, clock.Update(i, false));
        Run("speed", "0.5"); Assert.Equal(11, clock.Update(14, false)); // 0.75 + 0.5, 0.25 carried
        Assert.Equal(11, clock.Update(20, true)); Run("speed", "4"); Assert.Equal(11, clock.Update(2000, false));
        Assert.Equal(19, clock.Update(2002, false)); Run("speed", "0.25"); Assert.Equal(20, clock.Update(2005, false));
        Run("fps", "30"); Run("vsync", "on"); Assert.Equal(30, cap); Assert.True(sync); Assert.Equal((30, true, .25), title);
        Run("fps", "unlimited"); Assert.Equal(0, cap); Assert.Equal(.25, clock.Speed);
        foreach (var value in new[] { "0", "-1", "NaN", "Infinity", "101", "0,5" }) Assert.Throws<FormatException>(() => Run("speed", value));
        Assert.Throws<FormatException>(() => Run("fps", "0")); Assert.Throws<FormatException>(() => Run("fps", "361")); Assert.Throws<FormatException>(() => Run("vsync", "auto"));
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Update(0, false));
    }

    [Fact]
    public async Task LogDestinationsHaveIndependentLiveThresholdsAndStartupOverrides()
    {
        string? oldFile = Environment.GetEnvironmentVariable("LM_FILE_LOG_LEVEL"), oldRay = Environment.GetEnvironmentVariable("LM_RAYLIB_LOG_LEVEL");
        try
        {
            Environment.SetEnvironmentVariable("LM_FILE_LOG_LEVEL", null); Environment.SetEnvironmentVariable("LM_RAYLIB_LOG_LEVEL", null);
            var defaults = new GameOptions("game");
            Assert.Equal((LogLevel.Info, LogLevel.Info, LogLevel.Info), (defaults.ConsoleLevel, defaults.FileLevel, defaults.RaylibLevel));
            Assert.Equal(LogLevel.Info, PerformanceSettingsTests.Load(PerformanceSettingsTests.Scratch()).FileLevel.Value);
            Environment.SetEnvironmentVariable("LM_FILE_LOG_LEVEL", "warn"); Environment.SetEnvironmentVariable("LM_RAYLIB_LOG_LEVEL", "debug");
            var options = PlayerCommandLine.Parse(["game", "--log-level", "trace"]);
            Assert.Equal((LogLevel.Warn, LogLevel.Debug), (options.FileLevel, options.RaylibLevel));
            var explicitOptions = PlayerCommandLine.Parse(["game", "--file-log-level", "info", "--raylib-log-level", "error"]);
            Assert.Equal((LogLevel.Info, LogLevel.Error), (explicitOptions.FileLevel, explicitOptions.RaylibLevel));
            Assert.Equal(TraceLogLevel.Warning, RaylibLog.NativeLevel(LogLevel.Warn));
            Assert.Equal(TraceLogLevel.Trace, RaylibLog.NativeLevel(LogLevel.Trace));
            using var vm = new LmVm(new MemoryScriptSource()); using var file = new StringWriter();
            var port = new DebugCommandQueue(); var log = new PlayerLog(file) { FileMinimum = options.FileLevel, View = new(options.ConsoleLevel) };
            using var session = new DebugSession(vm, port, log);
            log.Write(LogLevel.Debug, LogSource.Audio, "screen only"); log.Write(LogLevel.Warn, LogSource.Save, "warning kept");
            var change = port.Submit("filelevel trace"); session.RunPending(); Assert.True((await change).Success);
            log.View = new(LogLevel.Error); log.Write(LogLevel.Debug, LogSource.Audio, "file only");
            Assert.DoesNotContain("screen only", file.ToString(), StringComparison.Ordinal); Assert.Contains("warning kept", file.ToString(), StringComparison.Ordinal); Assert.Contains("file only", file.ToString(), StringComparison.Ordinal);
            long cursor = 0; LogView? previous = null;
            Assert.All(log.Read(ref cursor, ref previous, out _), entry => Assert.Equal(LogSource.Console, entry.Source));
            log.View = new(LogLevel.Trace); Assert.Contains(log.Read(ref cursor, ref previous, out _), e => e.Message == "screen only");
        }
        finally { Environment.SetEnvironmentVariable("LM_FILE_LOG_LEVEL", oldFile); Environment.SetEnvironmentVariable("LM_RAYLIB_LOG_LEVEL", oldRay); }
    }

    [Fact]
    public void FontPickerCommitsOnEnterOrClickAndCancelsWithoutReflow()
    {
        var catalog = SystemFontCatalog.ScanSystem(); if (!catalog.Faces.Any()) Assert.Skip("Requires a system font.");
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("ux-picker-empty")); using var fonts = new FontProvider(catalog);
        using var vm = new LmVm(new MemoryScriptSource()); var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        var ui = new ConsoleLocale(false);
        var overlay = new LocalizationOverlay(new TranslationSession(files, new(files, new()), new()), files, vm, fonts, text, catalog) { PickerLocale = ui };
        var presenter = new ScenePresenter(vm, media, text, fonts);
        PlayerInput Key(KeyboardKey key, params int[] held) => overlay.Update(LocalizationOverlay.EmptyInput with { PressedKeys = [(int)key], DownKeys = held }, 0);
        string first = overlay.FontChoices()[1]!;
        Assert.Empty(Key(KeyboardKey.F8).PressedKeys); Assert.True(overlay.BlocksGameInput); Key(KeyboardKey.Down);
        Key(KeyboardKey.Escape); Assert.Null(text.FontOverride); Assert.Empty(overlay.Changes);
        Key(KeyboardKey.F8); Key(KeyboardKey.Down); Assert.Empty(Key(KeyboardKey.Enter).PressedKeys); Assert.Equal(first, text.FontOverride);
        Key(KeyboardKey.F8); var rows = overlay.Compose(new([]), presenter).Items.OfType<TextItem>().ToArray();
        static string Text(TextItem item) => string.Concat(item.Layout.Elements.Select(e => e.Text));
        Assert.Contains(rows, r => Text(r).Contains('✓', StringComparison.Ordinal) && Text(r).EndsWith(first, StringComparison.Ordinal));
        ui.Chinese = true;
        var translated = overlay.Compose(new([]), presenter).Items.OfType<TextItem>().ToArray();
        Assert.Contains(translated, r => Text(r) == "选择字体");
        var scriptDefault = Assert.Single(translated, r => Text(r).Contains("脚本默认", StringComparison.Ordinal));
        var click = overlay.Update(LocalizationOverlay.EmptyInput with { MouseInside = true, LeftPressed = true, Mouse = scriptDefault.Position + new System.Numerics.Vector2(1, 1) }, 0);
        Assert.False(click.LeftPressed); Assert.Null(text.FontOverride);
        Key(KeyboardKey.F8, (int)KeyboardKey.LeftShift); Assert.Equal(first, text.FontOverride);
    }
}
