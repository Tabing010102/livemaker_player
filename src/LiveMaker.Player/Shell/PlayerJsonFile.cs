using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace LiveMaker.Player.Shell;

internal static class PlayerJsonFile
{
    internal static void Replace<T>(string path, T value, JsonTypeInfo<T> type)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(value, type));
            File.Move(temporary, path, overwrite: true);
        }
        finally { try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
