using System.Net.Http.Headers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Cli;
using LiveMaker.Cli.Commands;
using LiveMaker.Core.Control;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

public sealed class AgentControlEndToEndTests
{
    [Fact]
    public async Task HiddenPlayerSupportsCliMcpHttpSafetyAndScreenshotLoop()
    {
        if (Environment.GetEnvironmentVariable("LM_AGENT_E2E") != "1") Assert.Skip("Set LM_AGENT_E2E=1 for the hidden Player Agent control E2E test.");
        string? game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (string.IsNullOrWhiteSpace(game) || !Directory.Exists(game)) Assert.Skip("Set LM_SAMPLE_GAME for the Agent control E2E test.");
        string root = Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("LM_TEST_OUTPUT") ?? Path.Combine("tmp", "feat-agent-control"), "agent-e2e-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(root);
        string? previousData = Environment.GetEnvironmentVariable("LM_DATA_DIR"); Environment.SetEnvironmentVariable("LM_DATA_DIR", root);
        var queue = new DebugCommandQueue { Locale = new(true) };
        var options = new GameOptions(game) { Hidden = true, VirtualTime = true, NoAudio = true, ExitMs = 0, Frames = int.MaxValue, ControlEnabled = true, DebugCommands = queue, SaveDirectory = Path.Combine(root, "saves") };
        Task<GameRunResult> run = Task.Run(() => GameApplication.Execute(options));
        try
        {
            ControlInstance instance = await WaitInstance(TestContext.Current.CancellationToken);
            var client = new ControlIpcClient(instance);
            var status = client.Request("status", cancellationToken: TestContext.Current.CancellationToken); Assert.Null(status.Error);
            var scene = client.Request("scene", cancellationToken: TestContext.Current.CancellationToken); Assert.Null(scene.Error);
            Assert.Throws<ControlProtocolException>(() => new ControlIpcClient(instance, "mcp-stdio").Request("status", cancellationToken: TestContext.Current.CancellationToken));

            Assert.True((await queue.Submit("agent mcp on")).Success);
            instance = await WaitInstance(TestContext.Current.CancellationToken, mcp: true);
            var mcpClient = new ControlIpcClient(instance, "mcp-stdio"); Assert.Null(mcpClient.Request("status", cancellationToken: TestContext.Current.CancellationToken).Error);
            Assert.True((await queue.Submit("agent http on 0")).Success);
            instance = await WaitInstance(TestContext.Current.CancellationToken, http: true);

            using var http = new HttpClient(); using var request = new HttpRequestMessage(HttpMethod.Post, instance.HttpUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", instance.Token);
            request.Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\",\"params\":{}}", Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request, TestContext.Current.CancellationToken); string httpBody = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken); Assert.True(response.IsSuccessStatusCode, httpBody);
            Assert.Contains("lm_screenshot", httpBody, StringComparison.Ordinal);
            using var utf8Request = new HttpRequestMessage(HttpMethod.Post, instance.HttpUrl);
            utf8Request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", instance.Token); utf8Request.Headers.Add("Origin", "http://localhost:43123");
            utf8Request.Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"lm_observe\",\"arguments\":{\"view\":\"scene\",\"note\":\"中文\"}}}", Encoding.UTF8, "application/json");
            using var utf8Response = await http.SendAsync(utf8Request, TestContext.Current.CancellationToken); Assert.True(utf8Response.IsSuccessStatusCode, await utf8Response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

            var cliOutput = new StringWriter(); Assert.Equal(0, new CtlCommand().Execute(new CommandContext(cliOutput, new StringWriter(), new Dictionary<string, ICliCommand>()), ["status", "--pid", instance.Pid.ToString(CultureInfo.InvariantCulture), "--json"])); Assert.Contains("state", cliOutput.ToString(), StringComparison.OrdinalIgnoreCase);
            string mcpInput = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\",\"params\":{}}\n";
            var mcpOutput = new StringWriter(); Assert.Equal(0, new McpCommand().Execute(new CommandContext(mcpOutput, new StringWriter(), new Dictionary<string, ICliCommand>(), new StringReader(mcpInput)), [])); Assert.Contains("lm_screenshot", mcpOutput.ToString(), StringComparison.Ordinal);

            var wait = mcpClient.Request("wait", new JsonObject { ["ms"] = 20, ["timeoutMs"] = 2000 }, TestContext.Current.CancellationToken); Assert.Null(wait.Error);
            var shot = mcpClient.Request("screenshot", new JsonObject { ["maxWidth"] = 100 }, TestContext.Current.CancellationToken); Assert.Null(shot.Error);
            byte[] png = Convert.FromBase64String(shot.Result!.Value.GetProperty("base64").GetString()!); Assert.True(StandardImageCodec.Decode(png).Width > 0);
            Assert.InRange(shot.Result.Value.GetProperty("width").GetInt32(), 1, 100);
            Assert.True(mcpClient.Request("logs", new JsonObject { ["limit"] = 10 }, TestContext.Current.CancellationToken).Result!.Value.TryGetProperty("entries", out _));
            Assert.True(mcpClient.Request("slots", new JsonObject { ["maxSlot"] = 8 }, TestContext.Current.CancellationToken).Result!.Value.TryGetProperty("slots", out _));
            Assert.True(mcpClient.Request("vars_locks", cancellationToken: TestContext.Current.CancellationToken).Result!.Value.TryGetProperty("locks", out _));
            Assert.True(mcpClient.Request("snapshots_list", cancellationToken: TestContext.Current.CancellationToken).Result!.Value.TryGetProperty("snapshots", out _));
            var timedOut = mcpClient.Request("wait", new JsonObject { ["text"] = "__agent_control_text_that_does_not_exist__", ["timeoutMs"] = 0 }, TestContext.Current.CancellationToken);
            Assert.Null(timedOut.Error); Assert.True(timedOut.Result!.Value.GetProperty("timedOut").GetBoolean()); Assert.True(timedOut.Result.Value.TryGetProperty("state", out _));
            var readOnly = await queue.Submit("agent readonly on"); Assert.True(readOnly.Success); Assert.Equal("read_only", mcpClient.Request("click", new JsonObject { ["x"] = 1, ["y"] = 1 }, TestContext.Current.CancellationToken).Error?.Code);
            await queue.Submit("agent readonly off"); Assert.Null(mcpClient.Request("pause", cancellationToken: TestContext.Current.CancellationToken).Error); Assert.Equal("paused", mcpClient.Request("click", new JsonObject { ["x"] = 1, ["y"] = 1 }, TestContext.Current.CancellationToken).Error?.Code);
            Assert.Null(mcpClient.Request("step", new JsonObject { ["frames"] = 1 }, TestContext.Current.CancellationToken).Error);
            await Task.Delay(30, TestContext.Current.CancellationToken);
            var stepped = mcpClient.Request("status", cancellationToken: TestContext.Current.CancellationToken); Assert.Null(stepped.Error); Assert.True(stepped.Result!.Value.GetProperty("paused").GetBoolean());
            Assert.Null(mcpClient.Request("resume", cancellationToken: TestContext.Current.CancellationToken).Error);
            Assert.Null(mcpClient.Request("quit", cancellationToken: TestContext.Current.CancellationToken).Error);
            await run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
        finally
        {
            if (!run.IsCompleted) { try { await queue.Submit("agent mcp on"); } catch (Exception) { } try { await queue.Submit("agent readonly off"); } catch (Exception) { } }
            Environment.SetEnvironmentVariable("LM_DATA_DIR", previousData); try { Directory.Delete(root, true); } catch (IOException) { }
        }

        async Task<ControlInstance> WaitInstance(CancellationToken cancellationToken, bool mcp = false, bool http = false)
        {
            long deadline = Environment.TickCount64 + 10000;
            while (Environment.TickCount64 < deadline)
            {
                if (ControlInstanceRegistry.Read(Environment.ProcessId) is { } value && (!mcp || value.McpEnabled) && (!http || value.HttpEnabled)) return value;
                await Task.Delay(20, cancellationToken);
            }
            throw new TimeoutException("The Player did not publish its Agent control instance.");
        }
    }
}
