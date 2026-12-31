using System.Globalization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

public sealed class ConsoleInteractionTests
{
    private static CompletionWord End(string text) => CompletionWord.At(text, text.Length);

    [Fact]
    public void CompletionUsesTheWordAtTheCaretAndCyclesQuotedArgumentsInBothDirections()
    {
        Assert.Equal(["font", "fontscale"], End("FoN").Candidates()); Assert.Equal(["speed"], End("help spe").Candidates());
        Assert.Equal(["Media"], End("filter m").Candidates()); Assert.Equal(["next", "off", "1", "2", "3", "record"], End("perf ").Candidates());
        Assert.Equal(["0.25", "0.5", "1", "2", "4", "8", "max", "edit"], End("speed ").Candidates()); Assert.Equal(["unlimited"], End("fps ").Candidates());
        Assert.Equal(["edit"], End("volume E").Candidates());
        Assert.Empty(End("shot ").Candidates()); Assert.Empty(End("get global:hp ").Candidates());
        Assert.Equal(["zh-Hans"], End("language zh").Candidates(["en", "zh-Hans"]));
        var font = CompletionWord.At("font \"MiX\" tail", 8);
        var cycle = new CompletionCycle(font, font.Candidates(["Microsoft YaHei", "Mincho", "SimHei"]));
        Assert.Equal(("font Mincho tail", 11), cycle.Step(-1)); Assert.Equal(("font \"Microsoft YaHei\" tail", 22), cycle.Step(-1));
        Assert.Equal(("font Mincho tail", 11), cycle.Step(1)); Assert.Equal("Microsoft Y", End("font \"Microsoft Y").Prefix);
        Assert.Equal("help", End("not-a-command").Candidates().Single(n => n == "help"));
    }

    [Fact]
    public void DynamicCandidateCacheSharesRequestsIncludingPendingTabsAndExpiresAfterTwoSeconds()
    {
        var clock = new TestClock(); int requests = 0; var reply = new TaskCompletionSource<string[]>();
        var cache = new CompletionCache((_, _) => { requests++; return reply.Task; }, clock);
        Assert.Same(cache.Get(End("font Mi")), cache.Get(End("font mi"))); Assert.Equal(1, requests);
        reply.SetResult(["Microsoft YaHei"]); clock.Ms = 1999; cache.Get(End("font MI")); Assert.Equal(1, requests);
        clock.Ms = 2000; cache.Get(End("font mi")); cache.Get(End("language mi")); Assert.Equal(3, requests);
    }
    private sealed class TestClock : TimeProvider { public long Ms; public override long TimestampFrequency => 1000; public override long GetTimestamp() => Ms; }

    [Fact]
    public void WindowsFontCandidatesExposeEnglishFamiliesIndependentOfTheUiLocale()
    {
        if (OperatingSystem.IsWindows())
        {
            var names = Win32ConsoleFontNames.EnglishFamilies();
            Assert.NotEmpty(names); Assert.DoesNotContain(names, n => n.StartsWith('@'));
            if (File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msyh.ttc")))
                Assert.Contains("Microsoft YaHei", names, StringComparer.OrdinalIgnoreCase);
        }
        else Assert.Skip("Windows installed font family names.");
    }

    [Fact]
    public void HistoryKeepsTwoHundredEntriesCollapsesAdjacentDuplicatesAndRestoresTheDraft()
    {
        var h = new ConsoleHistory(); for (int i = 0; i <= 200; i++) h.Remember(i.ToString(CultureInfo.InvariantCulture));
        h.Remember("200"); Assert.Equal("200", h.Browse("fo", -1)); Assert.Equal("199", h.Browse("200", -1));
        Assert.Equal("200", h.Browse("199", 1)); Assert.Equal("fo", h.Browse("200", 1));
        for (int i = 0; i < 210; i++) h.Browse("", -1);
        Assert.Equal("1", h.Browse("", -1)); h.Remember("10"); Assert.Equal("10", h.Browse("set x", -1)); Assert.Equal("set x", h.Browse("10", 1));
    }

    [Fact]
    public void HintDistinguishesUsagePartialUnknownCompletionAndLastError()
    {
        var ui = new ConsoleLocale(true);
        Assert.Equal("输入命令后回车执行 · Tab 补全 · ↑↓ 历史 · help 查看全部命令", ConsoleHint.For(ui, "  ", 2).Text);
        Assert.StartsWith("匹配：font", ConsoleHint.For(ui, "fo", 2).Text, StringComparison.Ordinal);
        var unknown = ConsoleHint.For(ui, "xyz", 3); Assert.Equal(ConsoleHintKind.Warning, unknown.Kind); Assert.Equal("未知命令：xyz。按 Tab 查看可用命令。", unknown.Text);
        Assert.Contains("set ADDRESS 【VALUE】 — ", ConsoleHint.For(ui, "set x ", 6).Text, StringComparison.Ordinal);
        Assert.StartsWith("font 【pick|cancel|list|next|prev|default|NAME】 — ", ConsoleHint.For(ui, "font pi", 7).Text, StringComparison.Ordinal);
        Assert.StartsWith("get 【ADDRESS】 [OFFSET] — ", ConsoleHint.For(ui, "get x", 5).Text, StringComparison.Ordinal);
        Assert.StartsWith("find [NAME 【OFFSET】] — ", ConsoleHint.For(ui, "find x ", 7).Text, StringComparison.Ordinal);
        Assert.EndsWith(" · 快捷键 F8 / Shift+F8", ConsoleHint.For(ui, "font", 4).Text, StringComparison.Ordinal);
        var cycle = new CompletionCycle(End("font "), ["pick", "cancel", "list"]); cycle.Step(-1);
        Assert.Equal("补全 3/3：pick  cancel  [list]", ConsoleHint.For(ui, "font list", 9, cycle).Text);
        Assert.Equal(new("first", ConsoleHintKind.Error), ConsoleHint.For(ui, "", 0, error: "first\r\nexample"));
    }

    internal static DebugPlayerStatus ExamplePlayer(string root) => new(true, 1, 1, 90, true, PerformancePage.Vm, true, false, "zh-Hans", "简体中文",
        [new("en", "English"), new("zh-Hans", "简体中文"), new("zh-Hans#2", "简体中文（RJ124341 汉化版）", @"D:\Games\tr_test\translations")], "SimHei", 60, Path.Combine(root, "saves"))
        { Recent = [new(@"D:\Games\Foo Bar\Game.exe", "物語", null, DateTimeOffset.Now)] };

    [Fact]
    public void MenuCommandsAndAcceleratorsExistInBothLanguagesAndUnavailableHostsAreDisabled()
    {
        var s = new DebugStatus(VmState.Running, null, ExamplePlayer("."), new(LogLevel.Info), LogLevel.Trace, LogLevel.Debug, true, "en", true, "player.log");
        using var vm = new LmVm(new MemoryScriptSource()); using var parser = new DebugSession(vm, new(), new());
        static IEnumerable<ConsoleMenuItem> Walk(ConsoleMenuItem[] items) => items.SelectMany(i => i.Items is { } children ? Walk(children).Prepend(i) : [i]);
        foreach (bool zh in new[] { false, true })
        {
            var ui = new ConsoleLocale(zh); var all = Walk(ConsoleMenu.Build(ui, s, true, false)).Where(i => i != ConsoleMenuItem.Separator).ToArray();
            Assert.All(all, item =>
            {
                Assert.False(string.IsNullOrWhiteSpace(item.Text));
                if (item.Command is not { } cmd) return;
                string[] parts = parser.Tokenize(cmd); var spec = ConsoleHelp.Lookup(parts[0], ui); Assert.InRange(parts.Length - 1, spec.Min, spec.Max);
            });
            foreach (var key in ConsoleMenu.Keys) Assert.EndsWith("\t" + key.Caption, ConsoleMenu.Caption(Assert.Single(all, i => i.Id == key.Id)), StringComparison.Ordinal);
            Assert.Contains(all, i => i.Text == (zh ? "游戏(&G)" : "&Game"));
            var audio = Assert.Single(all, i => i.Id == nameof(UiText.AudioMenu)).Items!;
            Assert.Equal(("volume edit", true, zh ? "音量设置(&V)…" : "&Audio settings…"), (audio[0].Command, audio[0].Enabled, audio[0].Text));
            Assert.Equal(zh ? "静音(&M)\tCtrl+M" : "&Mute\tCtrl+M", ConsoleMenu.Caption(audio[1]));
            Assert.False(audio[^1].Enabled);
            Assert.Same(audio[3], Assert.Single(audio, i => i.Checked));
            Assert.Contains(all, i => i.Checked && !i.Enabled && i.Text == (zh ? "自定义（90）" : "Custom (90)"));
            Assert.Contains(all, i => i.Command == "language remove" && !i.Enabled);
            Assert.Contains(all, i => i.Command == "gc" && i.Enabled && i.Text == (zh ? "执行完整 GC" : "Run full GC"));
            var file = ConsoleMenu.Build(ui, s, true, false)[0].Items!;
            int recent = Array.FindIndex(file, i => i.Id == nameof(UiText.PathRecent));
            var restart = file[recent + 1]; Assert.Equal("restart", restart.Command); Assert.True(restart.Enabled);
            Assert.Equal(zh ? "重新启动游戏(&R)…\tCtrl+Shift+R" : "&Restart game…\tCtrl+Shift+R", ConsoleMenu.Caption(restart));
            var snapshots = file[recent + 2]; Assert.Equal("snapshot", snapshots.Command); Assert.True(snapshots.Enabled);
            Assert.Equal(zh ? "会话快照(&N)…\tsnapshot" : "Session s&napshots…\tsnapshot", ConsoleMenu.Caption(snapshots));
            Assert.Equal(ConsoleMenuItem.Separator, file[recent + 3]);
            var offline = s.Player! with { Language = "zh-Hans#2", Languages = [s.Player!.Languages[^1] with { Missing = true }] };
            var offlineMenu = Walk(ConsoleMenu.Build(ui, s with { Player = offline }, true, false)).ToArray();
            Assert.Contains(offlineMenu, i => i.Command == "language zh-Hans#2" && !i.Enabled && i.Text.EndsWith(ui[UiText.PathMissing], StringComparison.Ordinal));
            Assert.Contains(offlineMenu, i => i.Command == "language remove" && i.Enabled);
            Assert.Contains(all, i => i.Command == "language zh-Hans" && i.Checked && i.Radio);
            var standard = Walk(ConsoleMenu.Build(ui, s with { FileLevel = LogLevel.Info, RayLevel = LogLevel.Info }, true, false)).Single(i => i.Id == "log-standard");
            Assert.Equal((true, "filelevel info", "raylevel info"), (standard.Checked, standard.Command, standard.SecondCommand));
            Assert.False(all.Single(i => i.Id == "log-standard").Checked);
            Assert.Contains(all, i => i.Command == "vsync off" && i.Checked); Assert.Contains(all, i => i.Command == "trace off" && i.Checked);
            foreach (int n in new[] { 50, 100, 110, 200 })
            {
                var sizes = Walk(ConsoleMenu.Build(ui, s with { Player = s.Player! with { FontScale = n } }, true, false)).Single(i => i.Id == nameof(UiText.SizeMenu));
                Assert.Equal(ui.Format(UiText.SizeMenu, n), sizes.Text);
                Assert.Equal([n < 200, n > 50, n != 100], sizes.Items!.Select(i => i.Enabled));
            }
        }
        var absent = Walk(ConsoleMenu.Build(new(false), s with { Player = null, RayLevel = null, CanInspect = false }, true, false)).ToArray();
        Assert.All(absent.Where(i => i.Command is "full" or "vars" or "raylevel trace" or "font pick" or "gc" or "snapshot" or "restart"), i => Assert.False(i.Enabled));
        Assert.Contains(absent, i => i.Command == "level error" && i.Enabled);
        Assert.False(absent.Single(i => i.Id == nameof(UiText.SizeMenu)).Enabled);
        Assert.All(absent.Single(i => i.Id == nameof(UiText.AudioMenu)).Items!, i => Assert.False(i.Enabled));
    }

    [Fact]
    public void MountedMediaPacksUseAProtectedTwoLevelMenuInBothLocales()
    {
        var pack = new AssetPackMount("pack&one", @"D:\Media Packs\pack&one", @"D:\Media Packs\pack&one", MediaOverrideManifest.Default);
        var player = ExamplePlayer(".") with { AssetPacks = [pack] };
        var status = new DebugStatus(VmState.Running, null, player, new(LogLevel.Info), LogLevel.Info, LogLevel.Info, false, "en", true, null);
        foreach (bool chinese in new[] { false, true })
        {
            var ui = new ConsoleLocale(chinese);
            var menu = ConsoleMenu.Build(ui, status, true, false).Single(item => item.Id == nameof(UiText.CLocalization)).Items!
                .Single(item => item.Id == nameof(UiText.AssetsMenu));
            var packMenu = Assert.Single(menu.Items!, item => item.Id == "asset:pack&one");
            Assert.Equal("1: pack&&one", packMenu.Text);
            Assert.Equal(2, packMenu.Items!.Length);
            Assert.False(packMenu.Items[0].Enabled);
            Assert.Equal(chinese ? "移除此替换包(&R)" : "&Remove this pack", packMenu.Items[1].Text);
            Assert.Equal("assets remove \"pack&one\"", packMenu.Items[1].Command);
        }
    }

    [Fact]
    public async Task SnapshotsAndAddressCompletionAreConsumedAtTheGameSafePointAndDetached()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var queue = new DebugCommandQueue(); var log = new PlayerLog();
        using var game = new DebugSession(vm, queue, log);
        for (int i = 0; i < 240; i++) vm.Expressions.Variables.Declare(FormattableString.Invariant($"Score{i:000}"), OperandType.Integer, VariableScope.Global, () => 0);
        vm.Expressions.Variables.Declare("other-global:score", OperandType.Integer, VariableScope.Global, () => 1);
        Task<DebugStatus>? status = null; Task<string[]>? addresses = null; Exception? denied = null;
        var worker = new Thread(() => { status = queue.Status(); addresses = queue.Candidates("set", "global:score"); denied = Record.Exception(game.RunPending); });
        worker.Start(); worker.Join(); Assert.IsType<InvalidOperationException>(denied); Assert.False(status!.IsCompleted); Assert.False(addresses!.IsCompleted);
        game.RunPending(); var first = await status; var roots = await addresses; Assert.Equal(200, roots.Length);
        Assert.All(roots, s => Assert.StartsWith("global:Score", s, StringComparison.Ordinal)); Assert.Null(first.Player); Assert.False(first.Trace);
        vm.Options.TraceInstructions = true; log.View = new(LogLevel.Error); var again = queue.Status(); game.RunPending();
        Assert.True((await again).Trace); Assert.Equal(LogLevel.Info, first.View.Minimum); Assert.False(first.Trace);
    }

    [Fact]
    public async Task ConsoleFormatsContinuationLinesButKeepsFileLabelsAndDoesNotResurrectClearedLines()
    {
        using var file = new StringWriter(); var log = new PlayerLog(file) { FileMinimum = LogLevel.Info }; using var vm = new LmVm(new MemoryScriptSource());
        var queue = new DebugCommandQueue(); using var session = new DebugSession(vm, queue, log);
        log.Write(LogLevel.Info, LogSource.Media, "one\r\ntwo"); var reply = queue.Submit("level"); session.RunPending(); Assert.True((await reply).Success);
        long cursor = 0; LogView? previous = null; var lines = log.Read(ref cursor, ref previous, out _);
        Assert.Matches(@"^\d\d:\d\d:\d\d\.\d{3}  INFO   Media     one$", lines[0].DisplayText()); Assert.Equal(new string(' ', 31) + "two", lines[1].DisplayText());
        Assert.Contains("[INFO] [Media] two", file.ToString(), StringComparison.Ordinal);
        var echo = Assert.Single(lines, l => l.Message == "> level"); Assert.Equal((LogSource.Console, LogLevel.Info), (echo.Source, echo.Level));
        Assert.Contains("[INFO] [Console] > level", file.ToString(), StringComparison.Ordinal);
        log.View = new(LogLevel.Error, LogSource.Save); Assert.Equal(2, log.Read(ref cursor, ref previous, out _).Length);
        long clearedThrough = log.LatestSequence; log.Write(LogLevel.Debug, LogSource.Media, "new"); log.View = new(LogLevel.Trace, LogSource.Media);
        Assert.Equal("new", Assert.Single(log.Read(ref cursor, ref previous, out bool reset, clearedThrough)).Message); Assert.True(reset);
    }
}
