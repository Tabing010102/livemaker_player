using System.Globalization;
using System.IO.Enumeration;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Text;
using LiveMaker.Media.Video;

namespace LiveMaker.Cli.Commands;

public sealed class ExportMediaCommand : ICliCommand
{
    public string Name => "export-media";
    public string Description => "Export game images, audio and video while preserving common media formats.";
    public string Usage => "lmplayer export-media <game.exe|directory> <output-dir> [--type all|image|audio|video] [--filter glob] [--image-format png|bmp] [--overwrite] [--encoding name|codepage] [--json]";

    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            var options = Parse(arguments);
            string source = Path.GetFullPath(options.Source), output = Path.GetFullPath(options.Output);
            string gameRoot = Directory.Exists(source) ? source : Path.GetDirectoryName(source)!;
            if (MediaCommandSupport.IsInside(gameRoot, output)) throw new ArgumentException("Export to a directory outside the source game directory.");
            using var files = GameFileSystem.Open(source, encoding: options.Encoding.GameEncoding);
            var ffmpeg = new FfmpegBackend();
            var items = new List<ExportedMediaItem>();
            foreach (string resource in files.EnumerateResourcePaths().Where(p => MediaCommandSupport.Category(p) is not null).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (options.Type is not "all" && !string.Equals(options.Type, MediaCommandSupport.Category(resource)!.Value.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
                if (options.Filter is not null && !FileSystemName.MatchesSimpleExpression(options.Filter.Replace('\\', '/'), resource.Replace('\\', '/'), true)) continue;
                try { Export(files, ffmpeg, resource, output, options, items); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                { context.Error.WriteLine($"{resource}: {e.Message}"); }
            }
            var manifest = new MediaExportManifest(DateTimeOffset.UtcNow, source, items);
            string manifestPath = Path.Combine(output, "media-manifest.json");
            if (File.Exists(manifestPath) && !options.Overwrite) throw new IOException($"Output already exists: {manifestPath}");
            MediaCommandSupport.WriteJson(manifestPath, manifest);
            if (options.Json) context.Output.WriteLine(System.Text.Json.JsonSerializer.Serialize(manifest, MediaCommandSupport.Json));
            else context.Output.WriteLine(FormattableString.Invariant($"Exported {items.Count} media resources to {output}."));
            return 0;
        }
        catch (ArgumentException e) { context.Error.WriteLine(e.Message); context.Error.WriteLine(Usage); return 2; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        { context.Error.WriteLine(e.Message); return 1; }
    }

    private static void Export(GameFileSystem files, FfmpegBackend ffmpeg, string resource, string output, Options options, List<ExportedMediaItem> items)
    {
        var resolved = files.Resolve(resource) ?? throw new FileNotFoundException("Resource is not readable.", resource);
        if (resolved.IsFrameSequence) throw new InvalidDataException("The source game contains an unsupported frame directory.");
        byte[] bytes = files.ReadAllBytes(resolved); var category = MediaCommandSupport.Category(resource)!.Value;
        string relative = GamePath.Normalize(resource); int width = 0, height = 0, count = 1; int[] delays = [0]; string exported;
        if (category == MediaCategory.Image && bytes.AsSpan().StartsWith("Gale"u8))
        {
            var gal = GalDecoder.Decode(bytes, options.Encoding.GameEncoding);
            var metadata = gal.Frames.Select(f => f.DelayMilliseconds).ToArray();
            width = gal.Width; height = gal.Height; count = gal.Frames.Count; delays = metadata;
            if (count == 1)
            {
                exported = Path.ChangeExtension(relative, options.ImageFormat);
                string target = Physical(output, exported); EnsureTarget(target, options.Overwrite);
                using var stream = File.Create(target); WriteImage(gal.Frames[0].Composite, stream, options.ImageFormat);
            }
            else
            {
                exported = relative + ".frames"; string directory = Physical(output, exported); Directory.CreateDirectory(directory);
                for (int i = 0; i < gal.Frames.Count; i++)
                {
                    string file = Path.Combine(directory, $"{i:D4}.png"); EnsureTarget(file, options.Overwrite);
                    using var stream = File.Create(file); StandardImageCodec.WritePng(gal.Frames[i].Composite, stream);
                }
                MediaCommandSupport.WriteJson(Path.Combine(directory, "frames.json"), new { version = 1, source = resource, width, height,
                    frames = gal.Frames.Select((_, i) => new { file = $"{i:D4}.png", delayMs = delays[i] }) });
            }
        }
        else
        {
            var info = MediaCommandSupport.Probe(bytes, resource, ffmpeg, options.Encoding.GameEncoding);
            width = info.Width; height = info.Height; count = info.Count; delays = info.Delays;
            exported = relative; string target = Physical(output, exported); EnsureTarget(target, options.Overwrite);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (resolved.PhysicalPath is { } physical) File.Copy(physical, target, true); else File.WriteAllBytes(target, bytes);
        }
        string exportedPath = exported.Replace('\\', '/'); long size = exported.EndsWith(".frames", StringComparison.OrdinalIgnoreCase)
            ? Directory.EnumerateFiles(Physical(output, exported), "*", SearchOption.AllDirectories).Sum(p => new FileInfo(p).Length) : new FileInfo(Physical(output, exported)).Length;
        items.Add(new(resource, category.ToString().ToLowerInvariant(), Path.GetExtension(resource).TrimStart('.').ToLowerInvariant(), exportedPath,
            width, height, count, delays, size));
    }

    private static string Physical(string root, string relative) => Path.Combine(root, relative.Replace('\\', Path.DirectorySeparatorChar));
    private static void EnsureTarget(string path, bool overwrite)
    { Directory.CreateDirectory(Path.GetDirectoryName(path)!); if (File.Exists(path) && !overwrite) throw new IOException($"Output already exists: {path}"); }
    private static void WriteImage(LiveMaker.Core.Imaging.RgbaImage image, Stream output, string format)
    { if (format == ".bmp") StandardImageCodec.WriteBmp(image, output); else StandardImageCodec.WritePng(image, output); }

    private sealed record Options(string Source, string Output, string Type, string? Filter, string ImageFormat, bool Overwrite, LmEncoding Encoding, bool Json);
    private static Options Parse(string[] args)
    {
        var positional = new List<string>(); string type = "all", format = ".png", filter = null!; bool overwrite = false, json = false; var encoding = new LmEncoding();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--type": type = Next(args, ref i).ToLowerInvariant(); if (type is not ("all" or "image" or "audio" or "video")) throw new ArgumentException("--type expects all, image, audio or video."); break;
                case "--filter": filter = Next(args, ref i); break;
                case "--image-format": format = "." + Next(args, ref i).ToLowerInvariant(); if (format is not (".png" or ".bmp")) throw new ArgumentException("--image-format expects png or bmp."); break;
                case "--overwrite": overwrite = true; break;
                case "--encoding": var value = Next(args, ref i); encoding = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int cp) ? new LmEncoding(cp) : new LmEncoding(value); break;
                case "--json": json = true; break;
                default: if (args[i].StartsWith('-')) throw new ArgumentException($"Unknown option: {args[i]}"); positional.Add(args[i]); break;
            }
        }
        if (positional.Count != 2) throw new ArgumentException("Expected a game source and output directory.");
        return new(positional[0], positional[1], type, filter is null ? null : filter, format, overwrite, encoding, json);
    }
    private static string Next(string[] args, ref int index) => ++index < args.Length ? args[index] : throw new ArgumentException($"Missing value for {args[index - 1]}.");
}
