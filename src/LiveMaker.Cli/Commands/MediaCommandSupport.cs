using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Text;
using LiveMaker.Media.Video;

namespace LiveMaker.Cli.Commands;

internal static class MediaCommandSupport
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    internal static readonly string[] ImageExtensions = [".gal", ".png", ".jpg", ".jpeg", ".bmp", ".cur", ".webp", ".gif", ".tga", ".tif", ".tiff"];
    internal static bool IsInside(string root, string path)
    {
        string fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string fullPath = Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(fullRoot, fullPath, comparison) || fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison);
    }
    internal static MediaCategory? Category(string path) => Path.GetExtension(path).Equals(".cur", StringComparison.OrdinalIgnoreCase)
        ? MediaCategory.Image : MediaOverrideIndex.Category(Path.GetExtension(path));
    internal static string Stem(string path)
    {
        string normalized = GamePath.Normalize(path);
        string directory = Path.GetDirectoryName(normalized)?.Replace('/', '\\') ?? "";
        string stem = Path.GetFileNameWithoutExtension(normalized);
        return string.IsNullOrEmpty(directory) ? stem : directory + "\\" + stem;
    }
    internal static (int Width, int Height, int Count, int[] Delays, double DurationMs) Probe(byte[] bytes, string path, FfmpegBackend ffmpeg, Encoding encoding)
    {
        if (bytes.AsSpan().StartsWith("Gale"u8))
        {
            var metadata = GalDecoder.ReadMetadata(bytes, encoding);
            return (metadata.Width, metadata.Height, metadata.Frames.Count, metadata.Frames.Select(f => Math.Max(1, f.DelayMilliseconds)).ToArray(), 0);
        }
        if (Category(path) == MediaCategory.Image)
        {
            try
            {
                var image = StandardImageCodec.Decode(bytes);
                return (image.Width, image.Height, 1, [0], 0);
            }
            catch (InvalidDataException) { }
        }
        if (ffmpeg.Prepare(bytes) is { } asset)
            return (asset.Info.Width, asset.Info.Height, 1, [0], asset.Info.DurationMs);
        return (0, 0, 1, [0], 0);
    }
    internal static (int Width, int Height, int Count, int[] Delays) ProbeSequence(string directory)
    {
        var sequence = FrameSequenceFormat.Read(directory);
        return (sequence.Width, sequence.Height, sequence.Frames.Count, sequence.Frames.Select(f => Math.Max(1, f.DelayMs)).ToArray());
    }
    internal static void WriteJson(string path, object value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(value, Json));
    }
}

internal sealed record ExportedMediaItem(string Source, string Category, string OriginalFormat, string ExportedPath,
    int Width, int Height, int FrameCount, int[] FrameDelaysMs, long SizeBytes);
internal sealed record MediaExportManifest(DateTimeOffset ExportedAt, string Game, IReadOnlyList<ExportedMediaItem> Items);
internal sealed record ImportedMediaItem(string Source, string Replacement, string Category, int OriginalWidth, int OriginalHeight,
    int ReplacementWidth, int ReplacementHeight, int OriginalFrameCount, int ReplacementFrameCount, string Fit);
internal sealed record MediaImportReport(DateTimeOffset ImportedAt, string Game, string MediaDirectory, string TargetPack,
    string DefaultFit, int Matched, IReadOnlyList<ImportedMediaItem> Overrides, IReadOnlyList<string> Unmatched, IReadOnlyList<string> Warnings);
