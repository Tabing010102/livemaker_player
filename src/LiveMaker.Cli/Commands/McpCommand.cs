using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Control;

namespace LiveMaker.Cli.Commands;

public sealed class McpCommand : ICliCommand
{
    public string Name => "mcp";
    public string Description => "Run the local MCP stdio bridge for a LiveMaker Player instance.";
    public string Usage => "mcp [--pid PID]";

    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            int? pid = ParseArguments(arguments);
            while (true)
            {
                string? line = context.Input?.ReadLine();
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;
                McpJsonRpcResponse? response;
                try
                {
                    var request = JsonSerializer.Deserialize(line, ControlJsonContext.Default.McpJsonRpcRequest);
                    response = request is null
                        ? null
                        : McpRouter.Route(request, new(
                            Instances: () => Task.FromResult(Instances()),
                            Launch: args => Task.FromResult(Launch(args)),
                            Control: (method, args) => Task.FromResult(Send(pid, method, args))));
                    if (request is null) context.Error.WriteLine("Invalid MCP request.");
                }
                catch (JsonException e)
                {
                    context.Error.WriteLine("Invalid MCP JSON: " + e.Message);
                    continue;
                }
                if (response is not null) context.Output.WriteLine(JsonSerializer.Serialize(response, ControlJsonContext.Default.McpJsonRpcResponse));
            }
            return 0;
        }
        catch (CtlUsageException e) { context.Error.WriteLine(e.Message); return 2; }
        catch (Exception e) { context.Error.WriteLine(e.Message); return 1; }
    }

    private static int? ParseArguments(string[] arguments)
    {
        int? pid = null;
        for (int i = 0; i < arguments.Length; i++)
        {
            if (arguments[i] != "--pid" || ++i >= arguments.Length || !int.TryParse(arguments[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                throw new CtlUsageException("Usage: lmplayer mcp [--pid PID]");
            pid = value;
        }
        return pid;
    }

    private static JsonObject Instances() => new()
    {
        ["instances"] = JsonSerializer.SerializeToNode(ControlInstanceRegistry.List(), ControlJsonContext.Default.ControlInstanceArray)
    };

    private static JsonObject Launch(JsonElement arguments)
    {
        string game = arguments.GetProperty("game").GetString() ?? throw new InvalidOperationException("lm_launch requires game.");
        bool hidden = Bool(arguments, "hidden");
        bool readOnly = Bool(arguments, "readonly");
        bool mcpHttp = Bool(arguments, "mcpHttp");
        int port = Int(arguments, "mcpHttpPort", 0);
        int timeout = Int(arguments, "timeoutMs", 10000);
        ControlInstance launched = CtlCommand.LaunchInstance(game, hidden, readOnly, true, mcpHttp, port, timeout);
        return new() { ["instance"] = JsonSerializer.SerializeToNode(launched, ControlJsonContext.Default.ControlInstance) };
    }

    private static ControlIpcResponse Send(int? pid, string method, JsonElement arguments)
    {
        ControlInstance instance = Select(arguments, pid);
        using var client = new ControlIpcClient(instance, "mcp-stdio");
        return client.Request(method, arguments);
    }

    private static ControlInstance Select(JsonElement arguments, int? pid)
    {
        int? requested = pid;
        if (arguments.TryGetProperty("pid", out var value))
        {
            if (!value.TryGetInt32(out int explicitPid)) throw new CtlUsageException("The MCP pid must be an integer.");
            requested = explicitPid;
        }
        if (requested is int id) return ControlInstanceRegistry.Read(id) ?? throw new InvalidOperationException($"No running Player instance with PID {id}.");
        var instances = ControlInstanceRegistry.List();
        return instances.Length == 1 ? instances[0] : throw new InvalidOperationException(instances.Length == 0
            ? "No running Player instances."
            : "More than one Player is running; specify pid.");
    }

    private static bool Bool(JsonElement value, string name) => value.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.True;
    private static int Int(JsonElement value, string name, int fallback) => value.TryGetProperty(name, out var node) && node.TryGetInt32(out int result) ? result : fallback;
    private sealed class CtlUsageException(string message) : Exception(message);
}
