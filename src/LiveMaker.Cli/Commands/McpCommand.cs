using System.Text.Json;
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
            int? pid = null;
            for (int i = 0; i < arguments.Length; i++)
            {
                if (arguments[i] != "--pid" || ++i >= arguments.Length || !int.TryParse(arguments[i], out int value)) { context.Error.WriteLine("Usage: lmplayer mcp [--pid PID]"); return 2; }
                pid = value;
            }
            while (true)
            {
                string? line = context.Input?.ReadLine();
                if (line is null) break;
                var request = JsonSerializer.Deserialize(line, ControlJsonContext.Default.McpJsonRpcRequest);
                if (request is null) { context.Error.WriteLine("Invalid MCP request."); continue; }
                var response = Handle(request, pid, context);
                if (response is not null) context.Output.WriteLine(JsonSerializer.Serialize(response, ControlJsonContext.Default.McpJsonRpcResponse));
            }
            return 0;
        }
        catch (Exception e) { context.Error.WriteLine(e.Message); return 1; }
    }

    private static McpJsonRpcResponse? Handle(McpJsonRpcRequest request, int? pid, CommandContext context)
    {
        if (request.Method.StartsWith("notifications/", StringComparison.Ordinal)) return null;
        if (request.Method == "initialize") return Ok(request, new { protocolVersion = "2025-03-26", capabilities = new { tools = new { } }, serverInfo = new { name = "lmplayer", version = "0.1.3-dev" } });
        if (request.Method == "ping") return Ok(request, new { });
        if (request.Method == "tools/list") return Ok(request, new { tools = McpToolCatalog.Tools });
        if (request.Method != "tools/call") return Error(request, -32601, "Unknown MCP method.");
        string name = request.Params.TryGetProperty("name", out var nameValue) ? nameValue.GetString() ?? "" : "";
        if (McpToolCatalog.Find(name) is null) return Error(request, -32602, "Unknown MCP tool: " + name);
        JsonElement toolArguments = request.Params.TryGetProperty("arguments", out var args) ? args : JsonDocument.Parse("{}").RootElement.Clone();
        try
        {
            if (name == "lm_instances") return Ok(request, new { content = new[] { Text(JsonSerializer.Serialize(ControlInstanceRegistry.List(), ControlJsonContext.Default.ControlInstanceArray)) } });
            if (name == "lm_launch")
            {
                string game = toolArguments.GetProperty("game").GetString() ?? throw new InvalidOperationException("lm_launch requires game.");
                bool hidden = toolArguments.TryGetProperty("hidden", out var hiddenNode) && hiddenNode.ValueKind == JsonValueKind.True;
                var launched = CtlCommand.LaunchInstance(game, hidden, false, true, false, 0, 10000);
                return Ok(request, new { content = new[] { Text(JsonSerializer.Serialize(launched, ControlJsonContext.Default.ControlInstance)) } });
            }
            ControlInstance instance = Select(toolArguments, pid);
            var client = new ControlIpcClient(instance, "mcp-stdio");
            string method = name switch
            {
                "lm_observe" => toolArguments.TryGetProperty("view", out var view) ? view.GetString() switch { "scene" or "targets" => "scene", "vars" => "vars_find", "logs" => "logs", _ => "status" } : "status",
                "lm_screenshot" => "screenshot", "lm_input" => toolArguments.GetProperty("action").GetString() ?? "click",
                "lm_wait" => "wait", "lm_flow" => toolArguments.GetProperty("action").GetString() ?? "status", "lm_vars" => toolArguments.GetProperty("action").GetString() ?? "vars_find",
                "lm_snapshot" => "snapshots_" + (toolArguments.TryGetProperty("action", out var action) ? action.GetString() : "list"),
                "lm_command" => "cmd", _ => name
            };
            var response = client.Request(method, toolArguments);
            if (response.Error is { } error) return Error(request, -32000, error.Message);
            if (name == "lm_screenshot" && response.Result is { } image && image.TryGetProperty("base64", out var data))
                return Ok(request, new { content = new[] { new McpContentBlock("image", Data: data.GetString(), MimeType: "image/png") } });
            return Ok(request, new { content = new[] { Text(response.Result?.GetRawText() ?? "null") } });
        }
        catch (Exception e) { return Error(request, -32000, e.Message); }
    }

    private static ControlInstance Select(JsonElement arguments, int? pid)
    {
        int? requested = pid;
        if (arguments.TryGetProperty("pid", out var value) && value.TryGetInt32(out int explicitPid)) requested = explicitPid;
        if (requested is int id) return ControlInstanceRegistry.Read(id) ?? throw new InvalidOperationException($"No running Player instance with PID {id}.");
        var instances = ControlInstanceRegistry.List();
        return instances.Length == 1 ? instances[0] : throw new InvalidOperationException(instances.Length == 0 ? "No running Player instances." : "More than one Player is running; specify pid.");
    }

    private static McpContentBlock Text(string text) => new("text", Text: text);
    private static McpJsonRpcResponse Ok(McpJsonRpcRequest request, object result) => new("2.0", request.Id, JsonSerializer.SerializeToElement(result));
    private static McpJsonRpcResponse Error(McpJsonRpcRequest request, int code, string message) => new("2.0", request.Id, Error: new McpError(code, message));
}
