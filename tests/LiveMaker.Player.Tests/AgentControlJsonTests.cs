using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Control;
using LiveMaker.Player.Control;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

public sealed class AgentControlJsonTests
{
    [Fact]
    public async Task AgentControlHostMcpPayloadsKeepProtocolFieldsInTrimSafeJson()
    {
        using var scope = new DataScope();
        var log = new PlayerLog(new StringWriter());
        using var host = new AgentControlHost(new GameOptions("synthetic") { Hidden = true, ControlEnabled = true, McpEnabled = true },
            "synthetic/Game.exe", "Synthetic", scope.Directory, log);
        JsonElement parameters = ControlJson.ToElement(new JsonObject());

        McpJsonRpcResponse initialize = await host.HandleMcpAsync(new("2.0", Number(1), "initialize", parameters), "test");
        using (JsonDocument initializeDocument = JsonDocument.Parse(initialize.Result!.Value.GetRawText()))
        {
            JsonElement root = initializeDocument.RootElement;
            Assert.Equal("2025-03-26", root.GetProperty("protocolVersion").GetString());
            Assert.True(root.GetProperty("capabilities").GetProperty("tools").ValueKind == JsonValueKind.Object);
            Assert.Equal("lmplayer", root.GetProperty("serverInfo").GetProperty("name").GetString());
        }

        McpJsonRpcResponse tools = await host.HandleMcpAsync(new("2.0", Number(2), "tools/list", parameters), "test");
        using (JsonDocument toolsDocument = JsonDocument.Parse(tools.Result!.Value.GetRawText()))
        {
            JsonElement first = toolsDocument.RootElement.GetProperty("tools")[0];
            Assert.Equal("lm_instances", first.GetProperty("name").GetString());
            Assert.True(first.GetProperty("inputSchema").ValueKind == JsonValueKind.Object);
            Assert.False(first.TryGetProperty("Name", out _));
        }
    }

    [Fact]
    public void AgentControlConfigurationPayloadsKeepNestedFields()
    {
        using (JsonDocument stdio = JsonDocument.Parse(AgentControlJson.StdioConfiguration("lmplayer.exe", 1234)))
        {
            JsonElement server = stdio.RootElement.GetProperty("mcpServers").GetProperty("livemaker");
            Assert.Equal("lmplayer.exe", server.GetProperty("command").GetString());
            Assert.Equal("mcp", server.GetProperty("args")[0].GetString());
            Assert.Equal("--pid", server.GetProperty("args")[1].GetString());
            Assert.Equal("1234", server.GetProperty("args")[2].GetString());
        }

        using (JsonDocument http = JsonDocument.Parse(AgentControlJson.HttpConfiguration("http://127.0.0.1:43123/mcp", "secret")))
        {
            JsonElement server = http.RootElement.GetProperty("mcpServers").GetProperty("livemaker");
            Assert.Equal("streamable-http", server.GetProperty("type").GetString());
            Assert.Equal("http://127.0.0.1:43123/mcp", server.GetProperty("url").GetString());
            Assert.Equal("Bearer secret", server.GetProperty("headers").GetProperty("Authorization").GetString());
        }
    }

    private static JsonElement Number(long value) => JsonDocument.Parse(value.ToString(System.Globalization.CultureInfo.InvariantCulture)).RootElement.Clone();

    private sealed class DataScope : IDisposable
    {
        private readonly string? previousData = Environment.GetEnvironmentVariable("LM_DATA_DIR");
        internal string Directory { get; } = Path.GetFullPath(Path.Combine(
            Environment.GetEnvironmentVariable("LM_TEST_OUTPUT") ?? Path.Combine("tmp", "fix-ci-trim-json"),
            "agent-json-" + Guid.NewGuid().ToString("N")));

        internal DataScope()
        {
            System.IO.Directory.CreateDirectory(Directory);
            Environment.SetEnvironmentVariable("LM_DATA_DIR", Directory);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("LM_DATA_DIR", previousData);
            try { System.IO.Directory.Delete(Directory, true); } catch (IOException) { }
        }
    }
}
