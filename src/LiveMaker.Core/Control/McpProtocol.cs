using System.Text.Json;

namespace LiveMaker.Core.Control;

public sealed record McpJsonRpcRequest(string Jsonrpc, JsonElement Id, string Method, JsonElement Params);

public sealed record McpJsonRpcResponse(string Jsonrpc, JsonElement Id, JsonElement? Result = null, McpError? Error = null);

public sealed record McpError(int Code, string Message, JsonElement? Data = null);

public sealed record McpTool(string Name, string Description, JsonElement InputSchema);

public sealed record McpContentBlock(string Type, string? Text = null, string? Data = null, string? MimeType = null);

/// <summary>The single tool catalogue shared by stdio and the Player HTTP endpoint.</summary>
public static class McpToolCatalog
{
    private static readonly McpTool[] tools =
    [
        Tool("lm_instances", "List running LiveMaker Player instances.", "{}"),
        Tool("lm_launch", "Launch a Player instance for a game.", "{\"type\":\"object\",\"properties\":{\"game\":{\"type\":\"string\"},\"hidden\":{\"type\":\"boolean\"}}}"),
        Tool("lm_observe", "Read the current Player status, scene, targets, variables, history and logs.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"view\":{\"type\":\"string\"}}}"),
        Tool("lm_screenshot", "Capture the current Player frame as a PNG image.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"path\":{\"type\":\"string\"},\"maxWidth\":{\"type\":\"integer\"}}}"),
        Tool("lm_input", "Click, move, drag, press a key, enter text, or advance dialogue.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"action\":{\"type\":\"string\"},\"target\":{\"type\":\"string\"},\"index\":{\"type\":\"integer\"},\"prefix\":{\"type\":\"string\"},\"x\":{\"type\":\"number\"},\"y\":{\"type\":\"number\"},\"toX\":{\"type\":\"number\"},\"toY\":{\"type\":\"number\"},\"fraction\":{\"type\":\"number\"},\"button\":{\"type\":\"string\"},\"key\":{\"type\":\"string\"},\"text\":{\"type\":\"string\"}},\"required\":[\"action\"]}"),
        Tool("lm_wait", "Wait for text, a target, menu, page, input, flip, or a duration; supplied conditions are combined.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"text\":{\"type\":\"string\"},\"target\":{\"type\":\"string\"},\"menu\":{},\"page\":{\"type\":\"integer\"},\"waitingForInput\":{\"type\":\"boolean\"},\"idle\":{\"type\":\"boolean\"},\"flipDone\":{\"type\":\"boolean\"},\"ms\":{\"type\":\"integer\"},\"timeoutMs\":{\"type\":\"integer\"}}}"),
        Tool("lm_flow", "Pause, resume, or step the Player.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"action\":{\"type\":\"string\"},\"frames\":{\"type\":\"integer\"}}}"),
        Tool("lm_vars", "Find, read, set, lock or unlock VM variables.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"action\":{\"type\":\"string\"},\"address\":{\"type\":\"string\"},\"value\":{}}}"),
        Tool("lm_snapshot", "List, save, restore or delete session snapshots.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"action\":{\"type\":\"string\"},\"id\":{\"type\":\"string\"}}}"),
        Tool("lm_command", "Run a supported F3 console command in the Player.", "{\"type\":\"object\",\"properties\":{\"pid\":{\"type\":\"integer\"},\"command\":{\"type\":\"string\"}},\"required\":[\"command\"]}")
    ];

    public static IReadOnlyList<McpTool> Tools => tools;

    public static McpTool? Find(string name) => tools.FirstOrDefault(t => t.Name.Equals(name, StringComparison.Ordinal));

    private static McpTool Tool(string name, string description, string schema) =>
        new(name, description, JsonDocument.Parse(schema).RootElement.Clone());
}
