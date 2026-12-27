using System.Globalization;
using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Text;
using LiveMaker.Media.Video;

namespace LiveMaker.Cli.Commands;

public sealed class ImportMediaCommand : ICliCommand
{
    public string Name => "import-media";
    public string Description => "Match edited media to game resources and create a layered override pack.";
    public string Usage => "lmplayer import-media <game.exe|directory> <media-dir> <target-pack-dir> [--fit contain|cover|native] [--overwrite] [--encoding name|codepage] [--json]";

    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            var options = Parse(arguments); string source = Path.GetFullPath(options.Source), mediaRoot = Path.GetFullPath(options.Media), target = Path.GetFullPath(options.Target);
            string gameRoot = Directory.Exists(source) ? source : Path.GetDirectoryName(source)!;
            if (!Directory.Exists(mediaRoot)) throw new DirectoryNotFoundException(mediaRoot);
            if (MediaCommandSupport.IsInside(gameRoot, target)) throw new ArgumentException("The target pack must be outside the source game directory.");
            using var files = GameFileSystem.Open(source, encoding: options.Encoding.GameEncoding); var ffmpeg = new FfmpegBackend();
            string targetFiles = Path.Combine(target, "files"); Directory.CreateDirectory(targetFiles);
            var originals = files.EnumerateResourcePaths().Where(p => MediaCommandSupport.Category(p) is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var byExact = originals.ToDictionary(GamePath.Normalize, StringComparer.OrdinalIgnoreCase);
            var byStem = originals.GroupBy(MediaCommandSupport.Stem, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Order(StringComparer.OrdinalIgnoreCase).First(), StringComparer.OrdinalIgnoreCase);
            var matched = new List<ImportedMediaItem>(); var unmatched = new List<string>(); var warnings = new List<string>();
            foreach (string item in Candidates(mediaRoot))
            {
                string relative = GamePath.Normalize(Path.GetRelativePath(mediaRoot, item));
                bool sequence = Directory.Exists(item); string basis = sequence ? relative[..^7] : relative;
                string? original = byExact.GetValueOrDefault(basis) ?? byStem.GetValueOrDefault(MediaCommandSupport.Stem(basis));
                if (original is null) { unmatched.Add(relative); continue; }
                string destination = Path.Combine(targetFiles, relative.Replace('\\', Path.DirectorySeparatorChar));
                try
                {
                    Copy(item, destination, options.Overwrite);
                    var originalInfo = ProbeOriginal(files, original, ffmpeg, options.Encoding.GameEncoding);
                    var replacementInfo = sequence ? MediaCommandSupport.ProbeSequence(item) switch { var x => (x.Width, x.Height, x.Count, x.Delays) } :
                        MediaCommandSupport.Probe(File.ReadAllBytes(item), relative, ffmpeg, options.Encoding.GameEncoding) switch { var x => (x.Width, x.Height, x.Count, x.Delays) };
                    matched.Add(new(original, relative.Replace('\\', '/'), MediaCommandSupport.Category(original)!.Value.ToString().ToLowerInvariant(),
                        originalInfo.Width, originalInfo.Height, replacementInfo.Item1, replacementInfo.Item2, originalInfo.Count, replacementInfo.Item3, options.Fit.ToString().ToLowerInvariant()));
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
                { warnings.Add($"{relative}: {e.Message}"); }
            }
            string assetsPath = Path.Combine(target, "assets.json"), reportPath = Path.Combine(target, "import-media-report.json");
            if (!options.Overwrite && (File.Exists(assetsPath) || File.Exists(reportPath))) throw new IOException($"Target metadata already exists: {target}");
            var overrides = options.Fit == MediaFitMode.Contain ? new Dictionary<string, string>() : matched.ToDictionary(m => m.Source, m => m.Fit, StringComparer.OrdinalIgnoreCase);
            MediaCommandSupport.WriteJson(assetsPath, new { formatVersion = 1, defaultFit = options.Fit.ToString().ToLowerInvariant(), overrides });
            var report = new MediaImportReport(DateTimeOffset.UtcNow, source, mediaRoot, target, options.Fit.ToString().ToLowerInvariant(), matched.Count, matched, unmatched, warnings);
            MediaCommandSupport.WriteJson(reportPath, report);
            if (options.Json) context.Output.WriteLine(System.Text.Json.JsonSerializer.Serialize(report, MediaCommandSupport.Json));
            else context.Output.WriteLine(FormattableString.Invariant($"Imported {matched.Count} media overrides; {unmatched.Count} unmatched."));
            return warnings.Count == 0 ? 0 : 1;
        }
        catch (ArgumentException e) { context.Error.WriteLine(e.Message); context.Error.WriteLine(Usage); return 2; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        { context.Error.WriteLine(e.Message); return 1; }
    }

    private static IEnumerable<string> Candidates(string root)
    {
        foreach (string path in Directory.EnumerateFileSystemEntries(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            if (Directory.Exists(path) && Path.GetFileName(path).EndsWith(".frames", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(path, "frames.json"))) { yield return path; continue; }
            if (File.Exists(path) && !IsInsideFrameDirectory(root, path) && !Path.GetFileName(path).Equals("media-manifest.json", StringComparison.OrdinalIgnoreCase)) yield return path;
        }
        static bool IsInsideFrameDirectory(string root, string path)
        {
            string? current = Path.GetDirectoryName(path);
            while (current is not null && !string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
            { if (current.EndsWith(".frames", StringComparison.OrdinalIgnoreCase)) return true; current = Path.GetDirectoryName(current); }
            return false;
        }
    }
    private static void Copy(string source, string target, bool overwrite)
    {
        if (Directory.Exists(source))
        {
            if (Directory.Exists(target) && !overwrite) throw new IOException($"Target already exists: {target}");
            Directory.CreateDirectory(target);
            foreach (string path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                string destination = Path.Combine(target, Path.GetRelativePath(source, path)); Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(path, destination, overwrite);
            }
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!); if (File.Exists(target) && !overwrite) throw new IOException($"Target already exists: {target}"); File.Copy(source, target, overwrite);
        }
    }
    private static (int Width, int Height, int Count, int[] Delays) ProbeOriginal(GameFileSystem files, string path, FfmpegBackend ffmpeg, Encoding encoding)
    {
        var resolved = files.ResolveOriginal(path) ?? files.Resolve(path) ?? throw new FileNotFoundException(path);
        if (resolved.IsFrameSequence) return MediaCommandSupport.ProbeSequence(resolved.PhysicalPath!);
        var info = MediaCommandSupport.Probe(files.ReadAllBytes(resolved), path, ffmpeg, encoding); return (info.Width, info.Height, info.Count, info.Delays);
    }
    private sealed record Options(string Source, string Media, string Target, MediaFitMode Fit, bool Overwrite, LmEncoding Encoding, bool Json);
    private static Options Parse(string[] args)
    {
        var positional = new List<string>(); var fit = MediaFitMode.Contain; bool overwrite = false, json = false; var encoding = new LmEncoding();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--fit": fit = MediaFitModeParser.Parse(Next(args, ref i)); break;
                case "--overwrite": overwrite = true; break;
                case "--encoding": var value = Next(args, ref i); encoding = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int cp) ? new LmEncoding(cp) : new LmEncoding(value); break;
                case "--json": json = true; break;
                default: if (args[i].StartsWith('-')) throw new ArgumentException($"Unknown option: {args[i]}"); positional.Add(args[i]); break;
            }
        }
        if (positional.Count != 3) throw new ArgumentException("Expected a game source, media directory and target pack directory.");
        return new(positional[0], positional[1], positional[2], fit, overwrite, encoding, json);
    }
    private static string Next(string[] args, ref int index) => ++index < args.Length ? args[index] : throw new ArgumentException($"Missing value for {args[index - 1]}.");
}
