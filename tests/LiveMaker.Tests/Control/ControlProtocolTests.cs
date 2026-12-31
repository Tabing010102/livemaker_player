using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Control;

namespace LiveMaker.Tests.Control;

public sealed class ControlProtocolTests
{
    [Fact]
    public void RegistryRoundTripsAndRemovesStaleProcesses()
    {
        using var scope = new DataScope();
        var instance = ControlInstanceRegistry.Create("game/Game.exe", "Test game", true, false, false, null, false, Environment.ProcessId, "test-pipe", "token");
        ControlInstanceRegistry.Publish(instance);
        Assert.Equal(instance, ControlInstanceRegistry.Read(Environment.ProcessId));
        string stale = ControlInstanceRegistry.PathFor(int.MaxValue);
        Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
        File.WriteAllText(stale, JsonSerializer.Serialize(instance with { Pid = int.MaxValue }, ControlJsonContext.Default.ControlInstance));
        Assert.DoesNotContain(ControlInstanceRegistry.List(), i => i.Pid == int.MaxValue);
        Assert.False(File.Exists(stale));
        ControlInstanceRegistry.Remove(Environment.ProcessId);
        Assert.Null(ControlInstanceRegistry.Read(Environment.ProcessId));
    }

    [Fact]
    public async Task AuthenticatedNdjsonClientRoundTripsAndRejectsWrongToken()
    {
        using var scope = new DataScope();
        string endpoint = ControlInstanceRegistry.EndpointFor(Environment.ProcessId);
        using var gate = new ManualResetEventSlim();
        await using var server = new ControlIpcServer(endpoint, "good-token", (request, _) =>
        {
            gate.Set();
            return Task.FromResult(new ControlIpcResponse(request.Jsonrpc, request.Id, ControlJson.ToElement(new JsonObject { ["method"] = request.Method })));
        });
        server.Start();
        var record = ControlInstanceRegistry.Create("game/Game.exe", null, true, true, false, null, false, Environment.ProcessId, endpoint, "good-token");
        var client = new ControlIpcClient(record);
        var reply = client.Request("status", new JsonObject { ["query"] = "test" }, TestContext.Current.CancellationToken);
        Assert.Null(reply.Error); Assert.Equal("status", reply.Result!.Value.GetProperty("method").GetString()); Assert.True(gate.Wait(1000, TestContext.Current.CancellationToken));
        var bad = new ControlIpcClient(record with { Token = "bad-token" });
        Assert.Equal("unauthorized", bad.Request("status", cancellationToken: TestContext.Current.CancellationToken).Error?.Code);
        await Task.CompletedTask;
    }

    [Fact]
    public void AgentSettingsPreserveUnknownGlobalFields()
    {
        using var scope = new DataScope();
        string path = AgentControlSettingsStore.PathFor(scope.Directory);
        File.WriteAllText(path, """{"version":1,"future":{"keep":true},"agentControl":{"cliEnabled":false,"httpPort":18745,"future":7}}""");
        Assert.Equal(new AgentControlSettings(false, false, false, 18745, false), AgentControlSettingsStore.Load(scope.Directory));
        AgentControlSettingsStore.Save(scope.Directory, new(true, true, true, 20000, true));
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
        Assert.True(document.RootElement.GetProperty("future").GetProperty("keep").GetBoolean());
        Assert.Equal(7, document.RootElement.GetProperty("agentControl").GetProperty("future").GetInt32());
        Assert.Equal(20000, document.RootElement.GetProperty("agentControl").GetProperty("httpPort").GetInt32());
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"agentControl":{"cliEnabled":false}}""")]
    [InlineData("""{"version":2,"agentControl":{"cliEnabled":false}}""")]
    [InlineData("""{"version":"1","agentControl":{"cliEnabled":false}}""")]
    public void InvalidSettingsUseDefaultsAndRefuseAgentEdits(string original)
    {
        using var scope = new DataScope();
        string path = AgentControlSettingsStore.PathFor(scope.Directory);
        File.WriteAllText(path, original);
        Assert.Equal(AgentControlSettings.InteractiveDefault, AgentControlSettingsStore.Load(scope.Directory));
        Assert.Throws<InvalidDataException>(() => AgentControlSettingsStore.Save(scope.Directory, AgentControlSettings.HeadlessDefault));
        Assert.Equal(original, File.ReadAllText(path));
    }

    private sealed class DataScope : IDisposable
    {
        private readonly string? previous = Environment.GetEnvironmentVariable("LM_DATA_DIR");
        private readonly string directory = Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("LM_TEST_OUTPUT") ?? Path.Combine("tmp", "feat-agent-control"), "core-" + Guid.NewGuid().ToString("N")));
        public DataScope() { System.IO.Directory.CreateDirectory(directory); Environment.SetEnvironmentVariable("LM_DATA_DIR", directory); }
        public string Directory => directory;
        public void Dispose() { Environment.SetEnvironmentVariable("LM_DATA_DIR", previous); try { System.IO.Directory.Delete(directory, true); } catch (IOException) { } }
    }
}
