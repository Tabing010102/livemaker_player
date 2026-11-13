using System.Diagnostics;

namespace LiveMaker.Cli.Commands;

public sealed class ExtractCommand : ICliCommand
{
    public string Name => "extract";
    public string Description => "Extract all or filtered VF entries to a separate directory.";
    public string Usage => "lmplayer extract <exe|dat|ext|game-dir> <output-dir> [--filter glob] [--overwrite] [--encoding name|codepage] [--volume-size bytes]";

    public int Execute(CommandContext context, string[] arguments) => ArchiveCommandOptions.Execute(context, arguments, Name,
        (archive, options) =>
        {
            var destination = Path.GetFullPath(options.Destination!);
            var gameDirectory = Path.GetDirectoryName(archive.Path)!;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (string.Equals(destination, gameDirectory, comparison) || destination.StartsWith(gameDirectory + Path.DirectorySeparatorChar, comparison))
            {
                throw new ArgumentException("Extract to a directory outside the source game directory.");
            }
            var watch = Stopwatch.StartNew();
            var count = 0;
            long bytes = 0;
            foreach (var entry in options.SelectEntries(archive))
            {
                archive.Extract(entry, destination, options.Overwrite);
                count++;
                bytes += entry.UncompressedSize ?? 0;
            }
            context.Output.WriteLine(FormattableString.Invariant($"Extracted {count} files ({bytes} bytes) to {destination} in {watch.Elapsed.TotalSeconds:F3} s."));
        });
}
