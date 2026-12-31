using LiveMaker.Core.Control;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Control;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class AgentControlLifecycleTests
{
    [Fact]
    public void FailedSettingsSaveWarnsAndKeepsTheSessionRunning()
    {
        using var scope = new DataScope();
        string path = AgentControlSettingsStore.PathFor(scope.Directory);
        const string original = """{"version":2,"agentControl":{"readOnly":true}}""";
        File.WriteAllText(path, original);
        var log = new PlayerLog();
        var options = new GameOptions("synthetic") { ControlEnabled = false, McpEnabled = false };
        using var host = new AgentControlHost(options, "synthetic/Game.exe", "Synthetic", scope.Directory, log);
        Assert.False(host.Settings.ReadOnly);
        host.SetReadOnly(true);
        Assert.True(host.Settings.ReadOnly);
        Assert.Single(log.Recent(), line => line.Level == LogLevel.Warn);
        Assert.Equal(original, File.ReadAllText(path));
    }

    [Fact]
    public void DisabledEndpointsCanBeEnabledAndRemovedWithoutRestartingTheHost()
    {
        using var scope = new DataScope();
        var options = new GameOptions("synthetic") { Hidden = true, ControlEnabled = false, McpEnabled = false, McpHttpEnabled = false };
        using var host = new AgentControlHost(options, "synthetic/Game.exe", "Synthetic", scope.Directory, new PlayerLog(new StringWriter()));
        ControlInstanceRegistry.Remove(Environment.ProcessId);

        host.SetCli(true);
        ControlInstance cli = ControlInstanceRegistry.Read(Environment.ProcessId) ?? throw new Xunit.Sdk.XunitException("CLI endpoint was not published.");
        Assert.True(cli.CliEnabled); Assert.False(cli.McpEnabled);

        host.SetMcp(true);
        ControlInstance both = ControlInstanceRegistry.Read(Environment.ProcessId) ?? throw new Xunit.Sdk.XunitException("MCP endpoint was not published.");
        Assert.True(both.CliEnabled); Assert.True(both.McpEnabled);

        host.SetCli(false); host.SetMcp(false);
        Assert.Null(ControlInstanceRegistry.Read(Environment.ProcessId));
    }

    [Fact]
    public void FirstDebuggerTogglePreservesTheHeadlessSessionAndAgentControl()
    {
        using var scope = new DataScope();
        using var vm = new LmVm(new MemoryScriptSource());
        var log = new PlayerLog(new StringWriter());
        using var rayLog = new RaylibLog(log);
        var queue = new DebugCommandQueue { Locale = new(false) };
        var options = new GameOptions("synthetic") { Hidden = true, ControlEnabled = false };
        var windows = new StubDebugWindows();
        using var debugger = new GameDebugger(options, vm, log, null, null, rayLog, new(false), offscreenConsole: queue,
            windowFactory: (_, _, _) => windows);
        using var host = new AgentControlHost(options, "synthetic/Game.exe", "Synthetic", scope.Directory, log);
        debugger.AttachAgentControl(host);
        var session = debugger.Session!; var variables = session.Variables;
        debugger.Toggle();
        Assert.Same(variables, debugger.Session!.Variables);
        Assert.Same(host, debugger.Session.AgentControl);
        Assert.Same(host, windows.AttachedHost);
        Assert.Equal("Opened Agent Control.", host.ExecuteConsole([], new(false))); Assert.Same(host, windows.OpenedHost);
    }

    [Fact]
    public void RebindUpdatesTheAgentVariableProviderToTheNewSession()
    {
        using var scope = new DataScope();
        using var oldVm = new LmVm(new MemoryScriptSource()); oldVm.Expressions.Variables.Declare("Old", LiveMaker.Core.Formats.Lsb.OperandType.Integer, VariableScope.Global, () => 1);
        using var newVm = new LmVm(new MemoryScriptSource()); newVm.Expressions.Variables.Declare("New", LiveMaker.Core.Formats.Lsb.OperandType.Boolean, VariableScope.Status, () => true);
        var log = new PlayerLog(new StringWriter()); var queue = new DebugCommandQueue { Locale = new(false) }; using var session = new DebugSession(oldVm, queue, log);
        var options = new GameOptions("synthetic") { Hidden = true, ControlEnabled = false };
        using var host = new AgentControlHost(options, "synthetic/Game.exe", "Synthetic", scope.Directory, log); host.AttachSession(session, null);
        var replacement = new VariableInspector(newVm, new(false)); session.Rebind(newVm, replacement);
        Assert.Equal("status:New", host.InspectVariableForTesting("status:New").Address);
        Assert.Throws<FormatException>(() => host.InspectVariableForTesting("global:Old"));
    }

    [Fact]
    public void AgentConsoleUsesTheSelectedLocaleForStatusAndValidation()
    {
        using var scope = new DataScope();
        var log = new PlayerLog(new StringWriter());
        using var host = new AgentControlHost(new GameOptions("synthetic") { Hidden = true }, "synthetic/Game.exe", "Synthetic", scope.Directory, log);
        host.SetSnapshotForTesting(new(Environment.ProcessId, "endpoint", null, true, false, false, 0, false, false, []));
        var zh = new ConsoleLocale(true);
        Assert.Contains("CLI 已启用", host.ExecuteConsole(["status"], zh), StringComparison.Ordinal);
        host.SetSnapshotForTesting(host.Snapshot() with { ReadOnly = true });
        Assert.Contains("只读: 开", host.ExecuteConsole(["status"], zh), StringComparison.Ordinal);
        var expected = Assert.Throws<FormatException>(() => host.ExecuteConsole(["cli", "maybe"], zh));
        Assert.Equal("参数须为 on 或 off。", expected.Message);
        var mcp = Assert.Throws<InvalidOperationException>(() => host.ExecuteConsole(["http", "on", "0"], zh));
        Assert.Equal("请先允许 MCP 连接，再启用 HTTP。", mcp.Message);
        var port = Assert.Throws<FormatException>(() => host.ExecuteConsole(["http", "on", "1"], zh));
        Assert.Equal("端口须为 0（自动）或 1024–65535。", port.Message);
        var unknown = Assert.Throws<FormatException>(() => host.ExecuteConsole(["wat", "on"], zh));
        Assert.Equal("未知的 agent 设置：wat", unknown.Message);
    }

    internal sealed class StubDebugWindows : IDebugWindows
    {
        internal AgentControlHost? AttachedHost { get; private set; }
        internal AgentControlHost? OpenedHost { get; private set; }
        public bool ConsoleVisible => false;
        public void ToggleConsole() { }
        public void OpenInspector() { }
        public void OpenCache(CacheDialogSnapshot snapshot) { }
        public void OpenSpeedDialog(SpeedDialogSnapshot snapshot) { }
        public void OpenAudioDialog(AudioDialogSnapshot snapshot) { }
        public Task OpenSnapshots(string directory, string reply) => Task.CompletedTask;
        public void OpenSaveLocation(SaveLocationUiSnapshot snapshot) { }
        public void AttachAgentControl(AgentControlHost host) => AttachedHost = host;
        public void OpenAgentControl(AgentControlHost host) => OpenedHost = host;
        public void Dispose() { }
    }

    private sealed class DataScope : IDisposable
    {
        private readonly string? previousData = Environment.GetEnvironmentVariable("LM_DATA_DIR");
        internal string Directory { get; } = Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("LM_TEST_OUTPUT") ?? Path.Combine("tmp", "agent-control-lifecycle"), "lifecycle-" + Guid.NewGuid().ToString("N")));
        internal DataScope() { System.IO.Directory.CreateDirectory(Directory); Environment.SetEnvironmentVariable("LM_DATA_DIR", Directory); }
        public void Dispose() { Environment.SetEnvironmentVariable("LM_DATA_DIR", previousData); try { System.IO.Directory.Delete(Directory, true); } catch (IOException) { } }
    }
}
