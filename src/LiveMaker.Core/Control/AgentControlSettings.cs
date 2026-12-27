using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiveMaker.Core.Control;

/// <summary>Persisted preference for the local Agent control endpoints.</summary>
public sealed record AgentControlSettings(bool CliEnabled, bool McpEnabled, bool HttpEnabled, int HttpPort, bool ReadOnly)
{
    public static AgentControlSettings InteractiveDefault { get; } = new(true, false, false, 0, false);
    public static AgentControlSettings HeadlessDefault { get; } = new(false, false, false, 0, false);
}

public static class AgentControlSettingsStore
{
    public static string PathFor(string root) => Path.Combine(root, "settings.json");

    public static AgentControlSettings Load(string root)
    {
        try
        {
            if (!File.Exists(PathFor(root))) return AgentControlSettings.InteractiveDefault;
            var document = JsonNode.Parse(File.ReadAllBytes(PathFor(root))) as JsonObject;
            var node = document?["agentControl"] as JsonObject;
            if (node is null) return AgentControlSettings.InteractiveDefault;
            return new(Read(node, "cliEnabled", true), Read(node, "mcpEnabled", false), Read(node, "httpEnabled", false),
                Math.Clamp(Read(node, "httpPort", 0), 0, 65535), Read(node, "readOnly", false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return AgentControlSettings.InteractiveDefault;
        }
    }

    public static void Save(string root, AgentControlSettings settings)
    {
        Directory.CreateDirectory(root);
        string path = PathFor(root), temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        JsonObject document;
        try { document = File.Exists(path) ? JsonNode.Parse(File.ReadAllBytes(path)) as JsonObject ?? new() : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { document = new(); }
        document["agentControl"] = new JsonObject
        {
            ["cliEnabled"] = settings.CliEnabled,
            ["mcpEnabled"] = settings.McpEnabled,
            ["httpEnabled"] = settings.HttpEnabled,
            ["httpPort"] = settings.HttpPort,
            ["readOnly"] = settings.ReadOnly
        };
        File.WriteAllText(temporary, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new System.Text.UTF8Encoding(false));
        File.Move(temporary, path, true);
    }

    private static bool Read(JsonObject node, string name, bool fallback) => node[name] is JsonValue value && value.TryGetValue<bool>(out bool result) ? result : fallback;
    private static int Read(JsonObject node, string name, int fallback) => node[name] is JsonValue value && value.TryGetValue<int>(out int result) ? result : fallback;
}
