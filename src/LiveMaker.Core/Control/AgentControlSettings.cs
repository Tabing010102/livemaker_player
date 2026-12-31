using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Host;

namespace LiveMaker.Core.Control;

/// <summary>Persisted preference for the local Agent control endpoints.</summary>
public sealed record AgentControlSettings(bool CliEnabled, bool McpEnabled, bool HttpEnabled, int HttpPort, bool ReadOnly)
{
    public static AgentControlSettings InteractiveDefault { get; } = new(true, false, false, 0, false);
    public static AgentControlSettings HeadlessDefault { get; } = new(false, false, false, 0, false);
}

public static class AgentControlSettingsStore
{
    public static string PathFor(string root) => GlobalSettingsStore.PathFor(root);

    public static AgentControlSettings Load(string root) => Load(root, AgentControlSettings.InteractiveDefault);

    internal static AgentControlSettings Load(string root, AgentControlSettings whenMissing)
    {
        try
        {
            var document = GlobalSettingsStore.Read(root);
            if (document.Count == 0) return whenMissing;
            if (document["agentControl"] is not JsonObject node) return AgentControlSettings.InteractiveDefault;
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
        try
        {
            GlobalSettingsStore.Update(root, document =>
            {
                var node = document["agentControl"] as JsonObject ?? new();
                node["cliEnabled"] = settings.CliEnabled;
                node["mcpEnabled"] = settings.McpEnabled;
                node["httpEnabled"] = settings.HttpEnabled;
                node["httpPort"] = settings.HttpPort;
                node["readOnly"] = settings.ReadOnly;
                document["agentControl"] = node;
            });
        }
        catch (JsonException e) { throw new InvalidDataException("Could not read player settings.", e); }
    }

    private static bool Read(JsonObject node, string name, bool fallback) => node[name] is JsonValue value && value.TryGetValue<bool>(out bool result) ? result : fallback;
    private static int Read(JsonObject node, string name, int fallback) => node[name] is JsonValue value && value.TryGetValue<int>(out int result) ? result : fallback;
}
