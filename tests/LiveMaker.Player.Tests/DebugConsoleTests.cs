using System.Text;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Input;

namespace LiveMaker.Player.Tests;

public sealed class DebugConsoleTests
{
    [Fact]
    public void LevelAndSourceFilterOnlyTheScreenAndEveryPhysicalFileLineIsLabelled()
    {
        string path = Path.Combine(TestArtifacts.DirectoryFor("debug-console"), "utf8.log");
        using var stream = new StreamWriter(path, false, new UTF8Encoding(false));
        using var terminal = new StringWriter(); using var errors = new StringWriter();
        var log = new PlayerLog(stream, terminal, errors) { View = new(LogLevel.Warn, LogSource.Save) };
        Assert.Equal(LogLevel.Info, log.FileMinimum);
        var stdout = log.Writer(LogLevel.Info, LogSource.Player); var stderr = log.Writer(LogLevel.Error, LogSource.Player);
        stdout.Write('日'); stdout.Write("本\r"); stdout.Write("\n中文"); stdout.Flush(); stderr.WriteLine("failure");
        var location = new ScriptLocation("日本語.lsb", 4, 17);
        log.VmEntry(new(0, "warning", "Ignored VM save supplement key=abc", location) { Source = "Save" });
        log.VmEntry(new(1, "resource:empty-save-thumbnail", "save:test", location));
        log.VmEntry(new(2, "unimpl:audio", "fade-out")); log.VmEntry(new(3, "exception", "bad\nline", location));
        log.VmEntry(new(4, "cmd", "Calc", location)); log.Write(LogLevel.Debug, LogSource.Media, "texture");
        log.Write(LogLevel.Info, LogSource.Console, "reply");
        long cursor = 0; LogView? previous = null;
        Assert.Equal([LogSource.Save, LogSource.Console], log.Read(ref cursor, ref previous, out bool reset).Select(l => l.Source)); Assert.True(reset);
        Assert.Empty(log.Read(ref cursor, ref previous, out reset)); Assert.False(reset);
        log.View = new(LogLevel.Trace, LogSource.Script);
        Assert.Equal([LogLevel.Trace, LogLevel.Info], log.Read(ref cursor, ref previous, out reset).Select(l => l.Level)); Assert.True(reset);
        stream.Close();
        var lines = File.ReadAllLines(path, new UTF8Encoding(false, true));
        Assert.Equal(9, lines.Length); Assert.All(lines, line => Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} [+-]\d\d:\d\d \[(ERROR|WARN|INFO)\] \[\w+\] ", line));
        Assert.EndsWith("[INFO] [Player] 日本", lines[0], StringComparison.Ordinal); Assert.EndsWith("[INFO] [Player] 中文", lines[1], StringComparison.Ordinal);
        Assert.Contains("[WARN] [Save] Warning: Ignored VM save supplement key=abc at 日本語.lsb:17 [pc=4]", lines[3], StringComparison.Ordinal);
        Assert.Contains("[WARN] [Audio] unimpl:audio", lines[5], StringComparison.Ordinal); Assert.Contains("[ERROR] [VM] line at", lines[7], StringComparison.Ordinal);
        Assert.Contains("failure", errors.ToString(), StringComparison.Ordinal); Assert.DoesNotContain("failure", terminal.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandsParseQuotesAndTypesWithoutExecutingExpressions()
    {
        using var vm = new LmVm(new MemoryScriptSource()); var queue = new DebugCommandQueue(); var log = new PlayerLog();
        int opened = 0; using var session = new DebugSession(vm, queue, log, () => opened++);
        var store = vm.Expressions.Variables;
        store.Declare("台 詞", OperandType.String, VariableScope.Global, () => "");
        store.Declare("speed", OperandType.Float, VariableScope.Global, () => 0.5);
        store.Declare("on", OperandType.Boolean, VariableScope.Global, () => false);
        Task<DebugReply> Run(string s) { var answer = queue.Submit(s); session.RunPending(); return answer; }
        Assert.Contains("vars", (await Run("help")).Text, StringComparison.Ordinal);
        Assert.True((await Run("set \"台 詞\" \"日 本\\\"語\\\" C:\\名\"")).Success);
        Assert.Equal("日 本\"語\" C:\\名", store.Find("台 詞")!.Variable.Get().AsString());
        Assert.True((await Run("set \"台 詞\" \"\"")).Success); Assert.Equal("", store.Find("台 詞")!.Variable.Get().AsString());
        var snapshot = queue.Inspect(new("台 詞")); session.RunPending();
        var multiline = queue.Set(Assert.Single((await snapshot).Rows), "中文\r\n日本語"); session.RunPending();
        Assert.Equal("global:台 詞: \"\" → \"中文\\r\\n日本語\"", (await multiline).Text);
        Assert.False((await Run("set speed \"2")).Success); Assert.False((await Run("set speed NaN")).Success);
        Assert.False((await Run("set speed 1,5")).Success); Assert.True((await Run("set speed -1.25e2")).Success);
        Assert.Equal(-125, store.Find("speed")!.Variable.Get().AsFloat()); Assert.True((await Run("set on TRUE")).Success);
        Assert.False((await Run("set on 2")).Success); Assert.True(store.Find("on")!.Variable.Get().AsBool());
        Assert.False((await Run("set @ScrWidth 12")).Success); Assert.False((await Run("get @Nonexistent")).Success);
        Assert.Empty(vm.Diagnostics.Unimplemented); Assert.Contains("global:台 詞", (await Run("find 台")).Text, StringComparison.Ordinal);
        Assert.True((await Run("trace on")).Success); Assert.True(vm.Options.TraceInstructions); await Run("trace off"); Assert.False(vm.Options.TraceInstructions);
        await Run("level debug"); await Run("filter audio"); Assert.Equal(new(LogLevel.Debug, LogSource.Audio), log.View);
        Assert.False((await Run("level 99")).Success); Assert.True((await Run("vars")).Success); Assert.Equal(1, opened);
    }

    [Fact]
    public async Task InspectAndEditScopedArraysAndTableCellsAndRebindCompatibleFrameSelection()
    {
        var scripts = new MemoryScriptSource(); var main = new LsbScript(); var sub = new LsbScript();
        using var vm = new LmVm(scripts); LsbString S(string text) => LsbString.FromText(text, vm.Expressions.Encoding.GameEncoding);
        main.Commands.Add(new() { Type = CommandType.Call, Arguments = { ["Page"] = new LabelReference(S("sub.lsb"), 0), ["Params"] = new List<LiveParser>(), ["Result"] = S("") } });
        sub.Commands.Add(new() { Type = CommandType.Wait }); scripts.Add("main.lsb", main); scripts.Add("sub.lsb", sub);
        var store = vm.Expressions.Variables; vm.Start("main.lsb", ["日本語"]);
        store.Declare("x", OperandType.Integer, VariableScope.Global, () => 1);
        var outer = store.Declare("x", OperandType.Integer, VariableScope.Local, () => 2);
        vm.Update(0); Assert.Equal(1, vm.StackDepth);
        var inner = store.Declare("x", OperandType.Integer, VariableScope.Local, () => 3); inner.Resize(3, 100);
        store.Declare("xAuto", OperandType.String, VariableScope.AutoDestroy, () => "temporary");
        var db = vm.Expressions.Database; db.Create("得点", true); var table = db.Active!;
        table.AddField("点", OperandType.Integer, 4); table.AddField("字", OperandType.String, 2); table.Insert([5, "字"], vm.Expressions.Bytes);
        var port = new DebugCommandQueue(); using var game = new DebugSession(vm, port, new());
        Task<VariablePage> Inspect(VariableQuery q) { var reply = port.Inspect(q); game.RunPending(); return reply; }
        Task<DebugReply> Run(string s) { var reply = port.Submit(s); game.RunPending(); return reply; }
        var scopes = await Inspect(new("x")); Assert.Contains(scopes.Rows, r => r.Address == "local:0:x" && r.Context == "main.lsb");
        Assert.Contains(scopes.Rows, r => r.Address == "auto:1:xAuto"); Assert.Contains(scopes.Rows, r => r.Address == "local:1:x" && r.Context == "sub.lsb" && r.Expandable);
        var slice = await Inspect(new(Parent: "local:1:x", Offset: 198)); Assert.Equal(300, slice.Total); Assert.Equal(VariablePage.Size, slice.Rows.Length);
        var cell = slice.Rows[1]; Assert.Equal("local:1:x[1,99]", cell.Address);
        var edit = port.Set(cell, "81"); game.RunPending(); Assert.True((await edit).Success); Assert.Equal(81, inner.Get(199).AsInt());
        Assert.True((await Run("set local:0:x 42")).Success); Assert.Equal(42, outer.Get().AsInt());
        var args = await Inspect(new(Parent: "frame:0:@ParamStr")); Assert.Equal("日本語", Assert.Single(args.Rows).Value);
        Assert.False((await Run("set frame:0:@ParamStr[0] overwrite")).Success);
        Assert.False((await Run("set x[999] 6")).Success); Assert.False((await Run("set x[1,99] 2147483648")).Success);
        var cols = await Inspect(new("字", "table:得点")); Assert.Equal("字", Assert.Single(cols.Rows).Context);
        Assert.False((await Run("set table:得点[0,1] 日本")).Success); Assert.True((await Run("set table:得点[0,0] 10")).Success);
        Assert.Equal(10, table.Get("点")!.Value.AsInt());
        store.ReturnFrom(1); var replacement = store.Declare("x", OperandType.Integer, VariableScope.Local, () => 0); replacement.Resize(3, 100);
        edit = port.Set(cell, "42"); game.RunPending(); Assert.True((await edit).Success); Assert.Equal(42, replacement.Get(199).AsInt());
    }

    [Fact]
    public async Task WorkerCannotTouchVmBeforeGameThreadSafePointAndStatusFlushIsExplicit()
    {
        var dir = TestArtifacts.DirectoryFor("debug-console/" + Guid.NewGuid().ToString("N"));
        using var vm = new LmVm(new MemoryScriptSource()); vm.AttachSaves(new(vm.Expressions.Encoding, dir));
        var n = vm.Expressions.Variables.Declare("恒久", OperandType.Integer, VariableScope.Status, () => 3);
        vm.SaveStatus(); var original = File.ReadAllBytes(vm.Saves!.Path!);
        using var text = new StringWriter(); var port = new DebugCommandQueue(); using var game = new DebugSession(vm, port, new(text));
        Task<DebugReply>? change = null; Exception? rejection = null;
        var worker = new Thread(() => { change = port.Submit("set status:恒久 9"); rejection = Record.Exception(game.RunPending); });
        worker.Start(); worker.Join();
        Assert.IsType<InvalidOperationException>(rejection); Assert.False(change!.IsCompleted); Assert.Equal(3, n.Get().AsInt());
        game.RunPending(); Assert.True((await change).Success); Assert.Equal(9, n.Get().AsInt());
        Assert.Contains("[INFO] [Console] status:恒久: 3 → 9", text.ToString(), StringComparison.Ordinal); Assert.Equal(original, File.ReadAllBytes(vm.Saves.Path!));
        vm.SaveStatus(); using var restored = new LmVm(new MemoryScriptSource()); restored.AttachSaves(new(vm.Expressions.Encoding, dir));
        Assert.Equal(9, restored.Expressions.Variables.Find("恒久")!.Variable.Get().AsInt());
        var pending = port.Submit("help"); game.Dispose(); Assert.True(pending.IsCanceled);
    }

    [Fact]
    public void F3TapsToggleOncePerPressEvenBetweenFramesWithoutLeakingToTheGame()
    {
        var shortcut = new Win32ConsoleShortcut();
        var forwarded = new List<(uint Message, int Key)>();
        void Key(uint message, int key, int flags = 0)
        {
            if (!shortcut.Consume(message, (nuint)key, flags)) forwarded.Add((message, key));
        }
        const int f3 = 0x72, ctrl = 0x11, repeat = 1 << 30;
        // A complete tap before the next frame, then a chord whose Ctrl is released first.
        Key(0x100, f3); Key(0x101, f3);
        Key(0x100, ctrl); Key(0x100, f3); Key(0x101, ctrl); Key(0x100, f3, repeat); Key(0x101, f3);
        Assert.True(shortcut.TakePress()); Assert.True(shortcut.TakePress()); Assert.False(shortcut.TakePress());
        Assert.Equal([(0x100u, ctrl), (0x101u, ctrl)], forwarded);

        // An editor may receive only the held/release portion after focus changes. Alt uses SYSKEY messages.
        Key(0x104, f3, repeat); Key(0x105, f3); Assert.False(shortcut.TakePress());
        Key(0x104, f3); Assert.True(shortcut.TakePress());
        Key(0x105, f3); Assert.False(shortcut.TakePress()); Assert.Equal(2, forwarded.Count);
        Assert.False(shortcut.Consume(0x102, 'r', 0)); // WM_CHAR 'r' is also numerically 0x72.
    }

    [Fact]
    public void NoninteractiveFlagsSuppressDeveloperWindowsAndFaultDialogs()
    {
        var normal = PlayerCommandLine.Parse(["game", "--debug-console", "--log-level", "WARN"]);
        Assert.True(normal.AllowsDeveloperWindows); Assert.True(normal.AllowsFaultDialog); Assert.True(normal.DebugConsole); Assert.Equal(LogLevel.Warn, normal.ConsoleLevel);
        Assert.False((normal with { ExitMs = 60000 }).AllowsFaultDialog);
        var recording = PlayerCommandLine.Parse(["game", "--perf-log", "perf.jsonl"]);
        Assert.True(recording.AllowsDeveloperWindows); Assert.Equal(0, recording.ExitMs);
        Assert.Equal(OperatingSystem.IsWindows(), Win32ConsoleShortcut.ForGame(recording) is not null);
        GameOptions[] automated = [normal with { Hidden = true }, normal with { Scenario = "a" }, normal with { VirtualTime = true },
            normal with { AutoClick = true }, normal with { CollectCoverage = true }, normal with { Frames = 4 }, normal with { ExitAfterPages = 2 },
            normal with { ScreenshotDirectory = "a" }, normal with { CaptureTimesMs = [5] }, normal with { ScreenshotMs = 1 },
            normal with { WallTimeoutMs = 10 }, normal with { ExitMs = 100 }, recording with { Hidden = true }, normal with { Report = "report" },
            normal with { FrameDriver = _ => { } }, normal with { FrameObserver = _ => { } }, normal with { DebugCommands = new() },
            normal with { LocalizationActions = [new(0, "reload")] }];
        Assert.Equal(OperatingSystem.IsWindows(), Win32ConsoleShortcut.ForGame(normal) is not null);
        Assert.All(automated, options =>
        {
            Assert.False(options.AllowsDeveloperWindows);
            Assert.False(options.AllowsFaultDialog);
            Assert.Null(Win32ConsoleShortcut.ForGame(options)); // No interception; even F3 follows the normal game input path.
        });
    }

    [Fact]
    public async Task HiddenSampleConsumesDebugCommandAndTheGameSeesTheChangedValue()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for the hidden Player.");
        string? sample = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME"); if (string.IsNullOrEmpty(sample)) Assert.Skip("Set LM_SAMPLE_GAME.");
        var port = new DebugCommandQueue(); Task<DebugReply>? edit = null; int observed = 0;
        var options = new GameOptions(sample) { Hidden = true, VirtualTime = true, Frames = 4, DebugConsole = true, DebugCommands = port,
            SaveDirectory = TestArtifacts.DirectoryFor("debug-sample/" + Guid.NewGuid().ToString("N")), FrameObserver = frame =>
            {
                if (edit is null) edit = port.Submit("set @HistoryMaxCount 271");
                else observed = frame.Vm.GetHistoryMaxCount();
            } };
        var result = GameApplication.Execute(options);
        Assert.Empty(result.Errors); Assert.True(result.Instructions > 0); Assert.True((await edit!).Success); Assert.Equal(271, observed);
    }
}
