using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Cli;
using LiveMaker.Cli.Commands;
using LiveMaker.Core.Control;

namespace LiveMaker.Tests.Control;

public sealed class CtlCommandTests
{
    [Fact]
    public async Task GlobalOptionsWorkBeforeAndAfterSubcommandAndVariableFlagsKeepTheirValues()
    {
        using var scope = new DataScope();
        var requests = new List<ControlIpcRequest>();
        await using var server = Start(requests);
        string pid = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var status = Execute("--pid", pid, "status", "--json");
        Assert.Equal(0, status.Code); Assert.Contains("state", status.Output, StringComparison.Ordinal);
        var vars = Execute("vars", "--pid", pid, "--limit", "10", "--offset", "5");
        Assert.Equal(0, vars.Code);
        var variableRequest = Assert.Single(requests, r => r.Method == "vars_find");
        Assert.Equal(10, variableRequest.Params.GetProperty("limit").GetInt32()); Assert.Equal(5, variableRequest.Params.GetProperty("offset").GetInt32());

        var set = Execute("var-set", "global:HP", "--pid", pid, "--value", "90"); Assert.Equal(0, set.Code);
        Assert.Equal("90", requests.Last(r => r.Method == "var_set").Params.GetProperty("value").GetString());
        Assert.Equal(0, Execute("var-lock", "status:Flag", "--pid", pid, "--value", "true").Code);
        Assert.Equal("true", requests.Last(r => r.Method == "var_lock").Params.GetProperty("value").GetString());
        Assert.Equal(0, Execute("var-unlock", "all", "--pid", pid).Code);
        Assert.Equal("all", requests.Last(r => r.Method == "var_unlock").Params.GetProperty("address").GetString());
    }

    [Fact]
    public void HelpAndUnknownFlagsAreLocalAndReturnUsageCode()
    {
        var help = Execute("--help"); Assert.Equal(0, help.Code); Assert.Contains("Variables", help.Output, StringComparison.Ordinal);
        var subhelp = Execute("help", "var-set"); Assert.Equal(0, subhelp.Code); Assert.Contains("var-set ADDRESS", subhelp.Output, StringComparison.Ordinal);
        var bad = Execute("status", "--definitely-unknown"); Assert.Equal(2, bad.Code); Assert.Contains("Unknown option", bad.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HumanScreenshotOutputDoesNotWriteBase64()
    {
        using var scope = new DataScope();
        await using var server = Start([],
            new JsonObject { ["mimeType"] = "image/png", ["base64"] = "THIS_MUST_NOT_BE_PRINTED", ["width"] = 10, ["height"] = 8 });
        string pid = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var result = Execute("screenshot", "--pid", pid);
        Assert.Equal(0, result.Code); Assert.Contains("10x8", result.Output, StringComparison.Ordinal); Assert.DoesNotContain("THIS_MUST_NOT_BE_PRINTED", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HumanOutputShowsSnapshotMutationMessagesAndPreservesLongCounters()
    {
        using var scope = new DataScope(); var requests = new List<ControlIpcRequest>();
        await using var server = Start(requests, resultFactory: request => request.Method switch
        {
            "snapshots_save" => new JsonObject { ["success"] = true, ["message"] = "Snapshot saved." },
            "var_unlock" => new JsonObject { ["address"] = "global:HP", ["unlocked"] = true, ["result"] = "Unlocked." },
            "status" => new JsonObject
            {
                ["state"] = "Running", ["location"] = "main:1", ["paused"] = false, ["readOnly"] = false,
                ["waitingForInput"] = false, ["width"] = 800, ["height"] = 600,
                ["gameTimeMs"] = 5_000_000_000L, ["instructionCount"] = 5_000_000_001L
            },
            "vars_locks" => new JsonObject
            {
                ["locks"] = new JsonArray(new JsonObject
                {
                    ["address"] = "global:HP", ["value"] = "90", ["category"] = "global", ["blocked"] = 5_000_000_002L
                })
            },
            _ => new JsonObject { ["ok"] = true }
        });
        string pid = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var snapshot = Execute("snapshot", "save", "--pid", pid);
        Assert.Equal(0, snapshot.Code); Assert.Equal("Snapshot saved.\r\n", snapshot.Output);
        Assert.DoesNotContain("No snapshots.", snapshot.Output, StringComparison.Ordinal);

        var unlock = Execute("var-unlock", "global:HP", "--pid", pid);
        Assert.Equal(0, unlock.Code); Assert.Contains("global:HP: Unlocked.", unlock.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("global:HP:  (", unlock.Output, StringComparison.Ordinal);

        var status = Execute("status", "--pid", pid);
        Assert.Equal(0, status.Code); Assert.Contains("Game time: 5000000000 ms", status.Output, StringComparison.Ordinal);
        Assert.Contains("Instructions: 5000000001", status.Output, StringComparison.Ordinal);

        var locks = Execute("locks", "--pid", pid);
        Assert.Equal(0, locks.Code); Assert.Contains("blocked=5000000002", locks.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PositionalValuesAndRawConsoleArgumentsAreForwarded()
    {
        using var scope = new DataScope(); var requests = new List<ControlIpcRequest>(); await using var server = Start(requests);
        string pid = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(0, Execute("var-set", "global:HP", "90", "--pid", pid).Code);
        Assert.Equal("90", requests.Last(r => r.Method == "var_set").Params.GetProperty("value").GetString());
        Assert.Equal(0, Execute("var-lock", "status:Flag", "true", "--pid", pid).Code);
        Assert.Equal("true", requests.Last(r => r.Method == "var_lock").Params.GetProperty("value").GetString());
        Assert.Equal(0, Execute("cmd", "set", "global:Text", "a\nb", "--escaped", "--pid", pid).Code);
        Assert.Contains("--escaped", requests.Last(r => r.Method == "cmd").Params.GetProperty("command").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, Execute("quit", "--pid", pid).Code); Assert.Equal("quit", requests.Last().Method);
    }

    [Fact]
    public async Task WaitMenuAndLocalHelpValidateWithoutSendingGarbage()
    {
        using var scope = new DataScope(); var requests = new List<ControlIpcRequest>(); await using var server = Start(requests);
        string pid = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(0, Execute("wait", "--menu", "--pid", pid).Code);
        Assert.True(requests.Last(r => r.Method == "wait").Params.GetProperty("menu").GetBoolean());
        int before = requests.Count; var extra = Execute("wait", "--menu", "--idle", "true", "unexpected", "--pid", pid);
        Assert.Equal(2, extra.Code); Assert.Equal(before, requests.Count);
        var help = Execute("click", "--help"); Assert.Equal(0, help.Code); Assert.Contains("click [TARGET]", help.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HumanAndJsonOutputUseDifferentStableRepresentations()
    {
        using var scope = new DataScope(); var requests = new List<ControlIpcRequest>();
        await using var server = Start(requests, resultFactory: request => request.Method switch
        {
            "status" => new JsonObject { ["state"] = "Running", ["location"] = "main:1", ["paused"] = false, ["readOnly"] = false, ["waitingForInput"] = true, ["width"] = 800, ["height"] = 600 },
            "vars_get" => new JsonObject { ["address"] = "global:HP", ["category"] = "global", ["type"] = "integer", ["value"] = "90", ["writable"] = true, ["expandable"] = false, ["locked"] = false },
            "vars_locks" => new JsonObject { ["locks"] = new JsonArray(new JsonObject { ["address"] = "global:HP", ["category"] = "global", ["value"] = "90", ["blocked"] = 0 }) },
            _ => new JsonObject { ["ok"] = true }
        });
        string pid = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var status = Execute("status", "--pid", pid); Assert.Contains("State: Running", status.Output, StringComparison.Ordinal); Assert.DoesNotContain("{\"state\"", status.Output, StringComparison.Ordinal);
        var get = Execute("var-get", "global:HP", "--pid", pid); Assert.Contains("global:HP", get.Output, StringComparison.Ordinal); Assert.DoesNotContain("{\"address\"", get.Output, StringComparison.Ordinal);
        var locks = Execute("locks", "--pid", pid); Assert.Contains("global:HP", locks.Output, StringComparison.Ordinal); Assert.DoesNotContain("{\"locks\"", locks.Output, StringComparison.Ordinal);
        var json = Execute("status", "--pid", pid, "--json"); Assert.StartsWith("{\"state\"", json.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void FindPlayerUsesThePublishedToolsLayout()
    {
        string root = Path.Combine(Environment.GetEnvironmentVariable("LM_TEST_OUTPUT") ?? Path.Combine("tmp", "ctl-tests"), "find-player-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "tools"));
        string expected = Path.Combine(root, "LiveMaker.Player.exe"); File.WriteAllBytes(expected, []);
        try { Assert.Equal(Path.GetFullPath(expected), CtlCommand.FindPlayer(Path.Combine(root, "tools"))); }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    private static (int Code, string Output, string Error) Execute(params string[] arguments)
    {
        var output = new StringWriter(); var error = new StringWriter();
        int code = new CtlCommand().Execute(new CommandContext(output, error, new Dictionary<string, ICliCommand>()), arguments);
        return (code, output.ToString(), error.ToString());
    }

    private static ControlIpcServer Start(List<ControlIpcRequest> requests, JsonObject? result = null, Func<ControlIpcRequest, JsonObject>? resultFactory = null)
    {
        string endpoint = ControlInstanceRegistry.EndpointFor(Environment.ProcessId);
        var server = new ControlIpcServer(endpoint, "ctl-test-token", (request, _) =>
        {
            requests.Add(request);
            JsonObject payload = resultFactory?.Invoke(request) ?? result ?? new JsonObject { ["state"] = "Running" };
            return Task.FromResult(new ControlIpcResponse(request.Jsonrpc, request.Id, ControlJson.ToElement(payload)));
        });
        server.Start();
        ControlInstanceRegistry.Publish(ControlInstanceRegistry.Create("game/Game.exe", "Test", true, true, false, null, false,
            Environment.ProcessId, endpoint, "ctl-test-token"));
        return server;
    }

    private sealed class DataScope : IDisposable
    {
        private readonly string? previous = Environment.GetEnvironmentVariable("LM_DATA_DIR");
        internal string Directory { get; } = Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("LM_TEST_OUTPUT") ?? Path.Combine("tmp", "ctl-tests"), "ctl-" + Guid.NewGuid().ToString("N")));
        internal DataScope() { System.IO.Directory.CreateDirectory(Directory); Environment.SetEnvironmentVariable("LM_DATA_DIR", Directory); }
        public void Dispose() { Environment.SetEnvironmentVariable("LM_DATA_DIR", previous); try { System.IO.Directory.Delete(Directory, true); } catch (IOException) { } }
    }
}
