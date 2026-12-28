using System.Globalization;
using System.Text.Json.Nodes;
using LiveMaker.Core.Control;

namespace LiveMaker.Player.Control;

/// <summary>Trim-safe JSON payload builders shared by the control host and its UI.</summary>
internal static class AgentControlJson
{
    internal static string StdioConfiguration(string command, int pid)
    {
        JsonObject value = new()
        {
            ["mcpServers"] = new JsonObject
            {
                ["livemaker"] = new JsonObject
                {
                    ["command"] = command,
                    ["args"] = new JsonArray(JsonValue.Create("mcp"), JsonValue.Create("--pid"),
                        JsonValue.Create(pid.ToString(CultureInfo.InvariantCulture)))
                }
            }
        };
        return ControlJson.Serialize(value);
    }

    internal static string HttpConfiguration(string url, string token)
    {
        JsonObject value = new()
        {
            ["mcpServers"] = new JsonObject
            {
                ["livemaker"] = new JsonObject
                {
                    ["type"] = "streamable-http",
                    ["url"] = url,
                    ["headers"] = new JsonObject { ["Authorization"] = "Bearer " + token }
                }
            }
        };
        return ControlJson.Serialize(value);
    }
}
