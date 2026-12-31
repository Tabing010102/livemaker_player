using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiveMaker.Core.Host;

/// <summary>Serializes edits to the settings shared by the launcher and the running player.</summary>
public static class GlobalSettingsStore
{
    public const int CurrentVersion = 1;
    private static readonly Lock Gate = new();

    public static string PathFor(string root) => Path.Combine(root, "settings.json");

    public static JsonObject Read(string root)
    {
        lock (Gate) return ReadLocked(PathFor(root));
    }

    private static JsonObject ReadLocked(string path)
    {
        if (!File.Exists(path)) return new();
        if (JsonNode.Parse(File.ReadAllBytes(path), documentOptions: new() { AllowDuplicateProperties = false }) is not JsonObject document ||
            document["version"] is not JsonValue value || !value.TryGetValue<int>(out int version) || version != CurrentVersion)
            throw new JsonException($"Expected a settings object with integer version {CurrentVersion}.");
        return document;
    }

    /// <returns>True if the edit was written. A no-op reset need not create a settings file.</returns>
    public static bool Update(string root, Action<JsonObject> edit, bool skipUnchanged = false)
    {
        lock (Gate)
        {
            string path = PathFor(root);
            var current = ReadLocked(path);
            var document = skipUnchanged ? (JsonObject)current.DeepClone() : current;
            edit(document);
            document["version"] = CurrentVersion;
            if (skipUnchanged && (current.Count == 0 ? document.Count == 1 : JsonNode.DeepEquals(current, document))) return false;

            Directory.CreateDirectory(root);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
                    document.WriteTo(writer);
                File.Move(temporary, path, overwrite: true);
                return true;
            }
            finally { try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
    }
}
