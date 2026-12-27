using System.Text.Json;
using LiveMaker.Core.Archive;

namespace LiveMaker.Core.Formats.Image;

public sealed record FrameSequenceFrame(string File, int DelayMs);

public sealed record FrameSequenceDocument(int Version, string Source, int Width, int Height,
    IReadOnlyList<FrameSequenceFrame> Frames);

/// <summary>Metadata for the lossless frame directories emitted by export-media.</summary>
public static class FrameSequenceFormat
{
    public static bool IsSequenceDirectory(string path) => Directory.Exists(path) &&
        File.Exists(Path.Combine(path, "frames.json"));

    public static FrameSequenceDocument Read(string directory)
    {
        string root = Path.GetFullPath(directory);
        string json = GamePath.GetContainedPath(root, "frames.json");
        using var document = JsonDocument.Parse(File.ReadAllBytes(json));
        var element = document.RootElement;
        int version = element.TryGetProperty("version", out var v) ? v.GetInt32() : 0;
        if (version != 1) throw new InvalidDataException("Unsupported frame sequence version.");
        string source = element.TryGetProperty("source", out var s) ? s.GetString() ?? "" : "";
        int width = element.GetProperty("width").GetInt32();
        int height = element.GetProperty("height").GetInt32();
        if (width <= 0 || height <= 0) throw new InvalidDataException("Frame sequence has invalid dimensions.");
        var frames = new List<FrameSequenceFrame>();
        foreach (var frame in element.GetProperty("frames").EnumerateArray())
        {
            string file = frame.GetProperty("file").GetString() ?? "";
            if (file.Length == 0) throw new InvalidDataException("Frame sequence contains an empty filename.");
            _ = GamePath.GetContainedPath(root, file);
            int delay = frame.GetProperty("delayMs").GetInt32();
            if (delay < 0) throw new InvalidDataException("Frame sequence contains a negative delay.");
            frames.Add(new(file.Replace('/', '\\'), delay));
        }
        if (frames.Count == 0) throw new InvalidDataException("Frame sequence has no frames.");
        return new(version, source, width, height, frames);
    }

    public static string FramePath(string directory, FrameSequenceFrame frame) =>
        GamePath.GetContainedPath(directory, frame.File);
}
