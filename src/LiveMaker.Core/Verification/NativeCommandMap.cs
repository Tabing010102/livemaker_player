using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Verification;

/// <summary>Sidecar for native LiveLog source-line numbers; never changes the archived scripts.</summary>
public static class NativeCommandMap
{
    public static void Write(string output, IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        using var stream = File.Create(output);
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject(); writer.WriteNumber("schema", 1); writer.WriteStartObject("scripts");
        foreach (var (name, bytes) in files.Where(p => p.Key.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var script = LsbScript.Read(bytes, LmEncoding.Cp932);
            writer.WriteStartArray(GamePath.Normalize(name));
            foreach (var command in script.Commands)
            {
                writer.WriteStartObject(); writer.WriteNumber("line", command.LineNumber); writer.WriteNumber("index", command.Index);
                writer.WriteString("type", command.Type.ToString()); writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        writer.WriteEndObject(); writer.WriteEndObject();
    }

    public static void WriteFromGame(string output, string game)
    {
        using var archive = VfArchive.Open(game);
        Write(output, archive.ActiveEntries.Where(e => e.Name.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase))
            .Select(e => KeyValuePair.Create(e.Name, archive.Read(e, verifyChecksum: true))));
    }
}
