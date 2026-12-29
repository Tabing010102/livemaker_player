using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiveMaker.Core.Control;

public sealed record McpJsonRpcRequest(string Jsonrpc, JsonElement Id, string Method, JsonElement Params);

public sealed record McpJsonRpcResponse(string Jsonrpc, JsonElement Id, JsonElement? Result = null, McpError? Error = null);

public sealed record McpError(int Code, string Message, JsonElement? Data = null);

public sealed record McpTool(string Name, string Description, JsonElement InputSchema);

public sealed record McpContentBlock(string Type, string? Text = null, string? Data = null, string? MimeType = null);

/// <summary>Runtime adapters used by the shared MCP router.</summary>
public sealed record McpRouteHandlers(
    Func<Task<JsonObject>> Instances,
    Func<JsonElement, Task<JsonObject>> Launch,
    Func<string, JsonElement, Task<ControlIpcResponse>> Control);

/// <summary>The single tool catalogue shared by stdio and the Player HTTP endpoint.</summary>
public static class McpToolCatalog
{
    private static readonly McpTool[] tools =
    [
        Tool("lm_instances", "List running LiveMaker Player instances.", "{\"type\":\"object\",\"properties\":{}}"),
        Tool("lm_launch", "Launch a Player for an existing game file or directory.", "{\"type\":\"object\",\"properties\":{\"game\":{\"type\":\"string\",\"description\":\"Existing game file or directory.\"},\"hidden\":{\"type\":\"boolean\"},\"readonly\":{\"type\":\"boolean\"},\"mcpHttp\":{\"type\":\"boolean\"},\"mcpHttpPort\":{\"type\":\"integer\"},\"timeoutMs\":{\"type\":\"integer\"}},\"required\":[\"game\"]}"),
        Tool("lm_observe", "Observe status, scene text and targets, variables, locks, history, slots, or logs. view defaults to status; vars maps to vars_find.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"view\":{\"type\":\"string\",\"enum\":[\"status\",\"scene\",\"targets\",\"text\",\"vars\",\"locks\",\"history\",\"slots\",\"logs\"]},\"search\":{\"type\":\"string\"},\"category\":{\"type\":\"string\"},\"scope\":{\"type\":\"string\"},\"type\":{\"type\":\"string\"},\"match\":{\"type\":\"string\"},\"parent\":{\"type\":\"string\"},\"offset\":{\"type\":\"integer\"},\"limit\":{\"type\":\"integer\"},\"level\":{\"type\":\"string\"},\"source\":{\"type\":\"string\"},\"maxSlot\":{\"type\":\"integer\"}}}"),
        Tool("lm_screenshot", "Capture the current Player frame as a PNG image; optional path saves a copy.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"path\":{\"type\":\"string\"},\"maxWidth\":{\"type\":\"integer\"}}}"),
        Tool("lm_input", "Click, move, drag, press a named or numeric key, enter text, or advance dialogue.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"action\":{\"type\":\"string\",\"enum\":[\"click\",\"move\",\"drag\",\"key\",\"text\",\"advance\"]},\"target\":{\"type\":\"string\"},\"index\":{\"type\":\"integer\"},\"prefix\":{\"type\":\"string\"},\"x\":{\"type\":\"number\"},\"y\":{\"type\":\"number\"},\"toX\":{\"type\":\"number\"},\"toY\":{\"type\":\"number\"},\"fraction\":{\"type\":\"number\"},\"button\":{\"type\":\"string\",\"enum\":[\"left\",\"right\"]},\"key\":{\"type\":\"string\",\"description\":\"ENTER, SPACE, ESC, TAB, UP, DOWN, LEFT, RIGHT, CTRL+S, A, a Raylib key code, or a numeric string.\"},\"text\":{\"type\":\"string\"}},\"required\":[\"action\"]}"),
        Tool("lm_wait", "Wait for text, target, menu, page, input, idle, flip completion, or a duration; conditions are combined.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"text\":{\"type\":\"string\"},\"target\":{\"type\":\"string\"},\"menu\":{},\"page\":{\"type\":\"integer\"},\"waitingForInput\":{\"type\":\"boolean\"},\"idle\":{\"type\":\"boolean\"},\"flipDone\":{\"type\":\"boolean\"},\"ms\":{\"type\":\"integer\"},\"timeoutMs\":{\"type\":\"integer\"}}}"),
        Tool("lm_flow", "Read flow status, pause, resume, step frames, or quit the Player.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"action\":{\"type\":\"string\",\"enum\":[\"status\",\"pause\",\"resume\",\"step\",\"quit\"]},\"frames\":{\"type\":\"integer\"}}}"),
        Tool("lm_vars", "Find or read variables, set values, lock/unlock addresses, or list locks. Addresses support global:, status:, local:<depth>:, auto:<depth>:, system:, frame:<depth>:, table:, and [i]/[r,c].", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"action\":{\"type\":\"string\",\"enum\":[\"find\",\"vars_find\",\"get\",\"vars_get\",\"set\",\"var_set\",\"lock\",\"var_lock\",\"unlock\",\"var_unlock\",\"locks\",\"vars_locks\"]},\"address\":{\"type\":\"string\"},\"value\":{},\"search\":{\"type\":\"string\"},\"category\":{\"type\":\"string\"},\"scope\":{\"type\":\"string\"},\"type\":{\"type\":\"string\"},\"match\":{\"type\":\"string\"},\"parent\":{\"type\":\"string\"},\"offset\":{\"type\":\"integer\"},\"limit\":{\"type\":\"integer\"}},\"required\":[]}"),
        Tool("lm_snapshot", "List, save, restore, or delete session snapshots.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"action\":{\"type\":\"string\",\"enum\":[\"list\",\"save\",\"restore\",\"delete\"]},\"id\":{\"type\":\"string\"}}}"),
        Tool("lm_command", "Run a supported F3 console command in the Player.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"command\":{\"type\":\"string\"}},\"required\":[\"command\"]}")
    ];

    public static IReadOnlyList<McpTool> Tools => tools;

    public static McpTool? Find(string name) => tools.FirstOrDefault(t => t.Name.Equals(name, StringComparison.Ordinal));

    private static McpTool Tool(string name, string description, string schema) =>
        new(name, description, JsonDocument.Parse(schema).RootElement.Clone());
}

/// <summary>Validates MCP tool arguments and maps every tool to the one IPC method vocabulary.</summary>
public static class McpRouter
{
    private static readonly string[] ObserveViews = ["status", "scene", "targets", "text", "vars", "locks", "history", "slots", "logs"];
    private static readonly string[] VarActions = ["find", "vars_find", "get", "vars_get", "set", "var_set", "lock", "var_lock", "unlock", "var_unlock", "locks", "vars_locks"];
    private static readonly string[] FlowActions = ["status", "pause", "resume", "step", "quit"];
    private static readonly string[] InputActions = ["click", "move", "drag", "key", "text", "advance"];
    private static readonly string[] SnapshotActions = ["list", "save", "restore", "delete"];

    public static async Task<McpJsonRpcResponse?> RouteAsync(McpJsonRpcRequest request, McpRouteHandlers handlers)
    {
        if (request.Method.StartsWith("notifications/", StringComparison.Ordinal)) return null;
        if (request.Method == "initialize") return Ok(request, ControlJson.McpInitialize());
        if (request.Method == "ping") return Ok(request, ControlJson.Empty());
        if (request.Method == "tools/list") return Ok(request, ControlJson.McpTools(McpToolCatalog.Tools));
        if (request.Method != "tools/call") return Error(request, -32601, "Unknown MCP method.");

        if (request.Params.ValueKind != JsonValueKind.Object) return Error(request, -32602, "tools/call params must be an object.");
        string name = String(request.Params, "name") ?? "";
        if (McpToolCatalog.Find(name) is null) return Error(request, -32602, "Unknown MCP tool: " + name);
        JsonElement args = request.Params.TryGetProperty("arguments", out var supplied) && supplied.ValueKind != JsonValueKind.Null
            ? supplied : EmptyObject();
        if (args.ValueKind != JsonValueKind.Object) return Error(request, -32602, "Tool arguments must be an object.");

        try
        {
            if (name == "lm_instances") return Text(request, await handlers.Instances().ConfigureAwait(false));
            if (name == "lm_launch")
            {
                string game = RequiredString(args, "game", "lm_launch requires game.");
                if (!File.Exists(game) && !Directory.Exists(game)) throw new McpParameterException($"Game path does not exist: {game}");
                return Text(request, await handlers.Launch(args).ConfigureAwait(false));
            }

            string method = Map(name, args);
            ControlIpcResponse reply = await handlers.Control(method, args).ConfigureAwait(false);
            if (reply.Error is { } error) return Error(request, error.Code.Equals("invalid_params", StringComparison.OrdinalIgnoreCase) ? -32602 : -32000, error.Message);
            if (name == "lm_screenshot" && reply.Result is { } image && image.ValueKind == JsonValueKind.Object && image.TryGetProperty("base64", out var data))
            {
                var blocks = new List<McpContentBlock>();
                blocks.Add(new("image", Data: data.GetString(), MimeType: "image/png"));
                string size = image.TryGetProperty("width", out var width) && image.TryGetProperty("height", out var height)
                    ? $"{width.GetInt32()}x{height.GetInt32()}" : "PNG";
                string path = image.TryGetProperty("path", out var saved) ? saved.GetString() ?? "" : "";
                blocks.Add(new("text", $"Screenshot {size}" + (path.Length == 0 ? "" : $" saved to {path}")));
                return Ok(request, ControlJson.McpContent(blocks.ToArray()));
            }
            return TextRaw(request, reply.Result?.GetRawText() ?? "null");
        }
        catch (McpParameterException e) { return Error(request, -32602, e.Message); }
        catch (Exception e) { return Error(request, -32000, e.Message); }
    }

    public static McpJsonRpcResponse? Route(McpJsonRpcRequest request, McpRouteHandlers handlers) =>
        RouteAsync(request, handlers).GetAwaiter().GetResult();

    private static string Map(string name, JsonElement args) => name switch
    {
        "lm_observe" => Observe(args),
        "lm_screenshot" => "screenshot",
        "lm_input" => RequiredChoice(args, "action", InputActions),
        "lm_wait" => "wait",
        "lm_flow" => Flow(args),
        "lm_vars" => Variables(args),
        "lm_snapshot" => "snapshots_" + RequiredChoice(args, "action", SnapshotActions, "list"),
        "lm_command" => RequiredString(args, "command", "lm_command requires command.") is null ? "cmd" : "cmd",
        _ => throw new McpParameterException("Unsupported MCP tool: " + name)
    };

    private static string Observe(JsonElement args)
    {
        string view = String(args, "view") ?? "status";
        if (!ObserveViews.Contains(view, StringComparer.OrdinalIgnoreCase)) throw ChoiceError("view", view, ObserveViews);
        return view.ToLowerInvariant() switch
        {
            "scene" or "targets" or "text" => "scene", "vars" => "vars_find", "locks" => "vars_locks",
            "history" => "history", "slots" => "slots", "logs" => "logs", _ => "status"
        };
    }

    private static string Flow(JsonElement args) => RequiredChoice(args, "action", FlowActions, "status").ToLowerInvariant();

    private static string Variables(JsonElement args)
    {
        string action = RequiredChoice(args, "action", VarActions, "find").ToLowerInvariant();
        return action switch
        {
            "find" or "vars_find" => "vars_find", "get" or "vars_get" => "vars_get", "set" or "var_set" => "var_set",
            "lock" or "var_lock" => "var_lock", "unlock" or "var_unlock" => "var_unlock", "locks" or "vars_locks" => "vars_locks",
            _ => throw new McpParameterException("Unknown variable action.")
        };
    }

    private static string RequiredChoice(JsonElement args, string name, IReadOnlyList<string> choices, string? fallback = null)
    {
        string value = String(args, name) ?? fallback ?? throw new McpParameterException($"Missing required parameter '{name}'.");
        if (!choices.Contains(value, StringComparer.OrdinalIgnoreCase)) throw ChoiceError(name, value, choices);
        return value;
    }

    private static string RequiredString(JsonElement args, string name, string message)
    {
        string? value = String(args, name);
        return string.IsNullOrWhiteSpace(value) ? throw new McpParameterException(message) : value;
    }

    private static string? String(JsonElement value, string name) => value.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.String ? node.GetString() : null;
    private static McpParameterException ChoiceError(string name, string value, IReadOnlyList<string> choices) =>
        new($"Invalid {name} '{value}'. Expected one of: {string.Join(", ", choices)}.");
    private static JsonElement EmptyObject() => JsonDocument.Parse("{}").RootElement.Clone();
    private static McpJsonRpcResponse Ok(McpJsonRpcRequest request, JsonObject result) => new("2.0", request.Id, ControlJson.ToElement(result));
    private static McpJsonRpcResponse Error(McpJsonRpcRequest request, int code, string message) => new("2.0", request.Id, Error: new(code, message));
    private static McpJsonRpcResponse Text(McpJsonRpcRequest request, JsonObject value) =>
        Ok(request, ControlJson.McpContent(new McpContentBlock("text", ControlJson.Serialize(value))));
    private static McpJsonRpcResponse TextRaw(McpJsonRpcRequest request, string value) =>
        Ok(request, ControlJson.McpContent(new McpContentBlock("text", value)));
    private sealed class McpParameterException(string message) : FormatException(message);
}
