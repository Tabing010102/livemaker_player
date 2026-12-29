using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Control;

namespace LiveMaker.Tests.Control;

public sealed class McpRouterTests
{
    [Fact]
    public void ToolCatalogContainsCompleteObjectSchemas()
    {
        Assert.Equal(10, McpToolCatalog.Tools.Count);
        foreach (var tool in McpToolCatalog.Tools)
        {
            Assert.Equal(JsonValueKind.Object, tool.InputSchema.ValueKind);
            Assert.Equal("object", tool.InputSchema.GetProperty("type").GetString());
            Assert.True(tool.InputSchema.TryGetProperty("properties", out _));
            Assert.False(string.IsNullOrWhiteSpace(tool.Description));
        }
        Assert.Contains("game", McpToolCatalog.Find("lm_launch")!.InputSchema.GetProperty("required").EnumerateArray().Select(v => v.GetString()));
        Assert.Contains("action", McpToolCatalog.Find("lm_input")!.InputSchema.GetProperty("required").EnumerateArray().Select(v => v.GetString()));
        Assert.Contains("command", McpToolCatalog.Find("lm_command")!.InputSchema.GetProperty("required").EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public void ObserveViewsAndVariableAliasesShareOneIpcVocabulary()
    {
        string? method = null;
        var router = new McpRouteHandlers(
            () => Task.FromResult(new JsonObject()),
            _ => Task.FromResult(new JsonObject()),
            (mapped, _) => { method = mapped; return Task.FromResult(Reply()); });

        foreach (string view in new[] { "status", "scene", "targets", "text", "vars", "locks", "history", "slots", "logs" })
        {
            var response = McpRouter.Route(Request("lm_observe", new JsonObject { ["view"] = view }), router);
            Assert.Null(response!.Error);
            Assert.Equal(view switch { "scene" or "targets" or "text" => "scene", "vars" => "vars_find", "locks" => "vars_locks", _ => view }, method);
        }

        foreach ((string action, string expected) in new[] { ("find", "vars_find"), ("vars_find", "vars_find"), ("get", "vars_get"), ("vars_get", "vars_get"), ("set", "var_set"), ("var_set", "var_set"), ("lock", "var_lock"), ("var_lock", "var_lock"), ("unlock", "var_unlock"), ("var_unlock", "var_unlock"), ("locks", "vars_locks"), ("vars_locks", "vars_locks") })
        {
            var response = McpRouter.Route(Request("lm_vars", new JsonObject { ["action"] = action, ["address"] = "global:HP", ["value"] = 1 }), router);
            Assert.Null(response!.Error); Assert.Equal(expected, method);
        }
    }

    [Fact]
    public void FlowInputSnapshotAndInvalidArgumentsAreValidated()
    {
        string? method = null;
        var router = new McpRouteHandlers(() => Task.FromResult(new JsonObject()), _ => Task.FromResult(new JsonObject()),
            (mapped, _) => { method = mapped; return Task.FromResult(Reply()); });
        Assert.Null(McpRouter.Route(Request("lm_flow", new JsonObject { ["action"] = "step" }), router)!.Error); Assert.Equal("step", method);
        Assert.Null(McpRouter.Route(Request("lm_input", new JsonObject { ["action"] = "key", ["key"] = "ENTER" }), router)!.Error); Assert.Equal("key", method);
        Assert.Null(McpRouter.Route(Request("lm_snapshot", new JsonObject()), router)!.Error); Assert.Equal("snapshots_list", method);
        var invalidView = McpRouter.Route(Request("lm_observe", new JsonObject { ["view"] = "unknown" }), router);
        Assert.Equal(-32602, invalidView!.Error!.Code); Assert.Contains("view", invalidView.Error.Message, StringComparison.Ordinal);
        var missingKey = McpRouter.Route(Request("lm_input", new JsonObject()), router);
        Assert.Equal(-32602, missingKey!.Error!.Code);
    }

    [Fact]
    public void ScreenshotReturnsImageAndDimensionTextBlocks()
    {
        var response = McpRouter.Route(Request("lm_screenshot", new JsonObject()), new(
            () => Task.FromResult(new JsonObject()), _ => Task.FromResult(new JsonObject()),
            (method, _) => Task.FromResult(new ControlIpcResponse("2.0", 1, ControlJson.ToElement(new JsonObject
            {
                ["base64"] = "AQI=", ["width"] = 32, ["height"] = 18, ["path"] = "frame.png"
            })))));
        var content = response!.Result!.Value.GetProperty("content");
        Assert.Equal("image", content[0].GetProperty("type").GetString());
        Assert.Equal("image/png", content[0].GetProperty("mimeType").GetString());
        Assert.Contains("32x18", content[1].GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Contains("frame.png", content[1].GetProperty("text").GetString(), StringComparison.Ordinal);
    }

    private static McpJsonRpcRequest Request(string tool, JsonObject arguments) =>
        new("2.0", JsonDocument.Parse("1").RootElement.Clone(), "tools/call", ControlJson.ToElement(new JsonObject
        {
            ["name"] = tool, ["arguments"] = arguments
        }));
    private static ControlIpcResponse Reply() => new("2.0", 1, ControlJson.ToElement(new JsonObject { ["ok"] = true }));
}
