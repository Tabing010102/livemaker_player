using System.Runtime.Versioning;
using LiveMaker.Core.Control;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Control;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

public sealed class AgentControlLifecycleTests
{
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
    [SupportedOSPlatform("windows")]
    public void FirstDebuggerTogglePreservesTheHeadlessSessionAndAgentControl()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("The Win32 debug window is only available on Windows.");
        using var scope = new DataScope();
        using var vm = new LmVm(new MemoryScriptSource());
        var log = new PlayerLog(new StringWriter());
        using var rayLog = new RaylibLog(log);
        var queue = new DebugCommandQueue { Locale = new(false) };
        var options = new GameOptions("synthetic") { Hidden = true, ControlEnabled = false };
        using var debugger = new GameDebugger(options, vm, log, null, null, rayLog, new(false), offscreenConsole: queue);
        using var host = new AgentControlHost(options, "synthetic/Game.exe", "Synthetic", scope.Directory, log);
        debugger.AttachAgentControl(host);
        var session = debugger.Session!; var variables = session.Variables;
        debugger.Toggle();
        Assert.Same(variables, debugger.Session!.Variables);
        Assert.Same(host, debugger.Session.AgentControl);
    }

    private sealed class DataScope : IDisposable
    {
        private readonly string? previousData = Environment.GetEnvironmentVariable("LM_DATA_DIR");
        internal string Directory { get; } = Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("LM_TEST_OUTPUT") ?? Path.Combine("tmp", "agent-control-lifecycle"), "lifecycle-" + Guid.NewGuid().ToString("N")));
        internal DataScope() { System.IO.Directory.CreateDirectory(Directory); Environment.SetEnvironmentVariable("LM_DATA_DIR", Directory); }
        public void Dispose() { Environment.SetEnvironmentVariable("LM_DATA_DIR", previousData); try { System.IO.Directory.Delete(Directory, true); } catch (IOException) { } }
    }
}
