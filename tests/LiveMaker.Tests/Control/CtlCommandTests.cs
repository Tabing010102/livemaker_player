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

    private static (int Code, string Output, string Error) Execute(params string[] arguments)
    {
        var output = new StringWriter(); var error = new StringWriter();
        int code = new CtlCommand().Execute(new CommandContext(output, error, new Dictionary<string, ICliCommand>()), arguments);
        return (code, output.ToString(), error.ToString());
    }

    private static ControlIpcServer Start(List<ControlIpcRequest> requests, JsonObject? result = null)
    {
        string endpoint = ControlInstanceRegistry.EndpointFor(Environment.ProcessId);
        var server = new ControlIpcServer(endpoint, "ctl-test-token", (request, _) =>
        {
            requests.Add(request);
            return Task.FromResult(new ControlIpcResponse(request.Jsonrpc, request.Id, ControlJson.ToElement(result ?? new JsonObject { ["state"] = "Running" })));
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
