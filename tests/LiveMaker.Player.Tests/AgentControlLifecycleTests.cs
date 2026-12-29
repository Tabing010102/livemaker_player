using LiveMaker.Core.Control;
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

    private sealed class DataScope : IDisposable
    {
        private readonly string? previousData = Environment.GetEnvironmentVariable("LM_DATA_DIR");
        internal string Directory { get; } = Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("LM_TEST_OUTPUT") ?? Path.Combine("tmp", "agent-control-lifecycle"), "lifecycle-" + Guid.NewGuid().ToString("N")));
        internal DataScope() { System.IO.Directory.CreateDirectory(Directory); Environment.SetEnvironmentVariable("LM_DATA_DIR", Directory); }
        public void Dispose() { Environment.SetEnvironmentVariable("LM_DATA_DIR", previousData); try { System.IO.Directory.Delete(Directory, true); } catch (IOException) { } }
    }
}
