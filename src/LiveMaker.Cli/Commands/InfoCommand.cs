using System.Globalization;
using LiveMaker.Core.Archive;

namespace LiveMaker.Cli.Commands;

public sealed class InfoCommand : ICliCommand
{
    public string Name => "info";
    public string Description => "Show VF archive metadata and compression statistics.";
    public string Usage => "lmplayer info <exe|dat|ext|game-dir> [--encoding cp932|gbk|932] [--sizes] [--volume-size bytes]";

    public int Execute(CommandContext context, string[] arguments) => ArchiveCommandOptions.Execute(context, arguments, Name,
        (archive, options) =>
        {
            if (options.DecodeSizes)
            {
                foreach (var entry in archive.Entries)
                {
                    archive.Read(entry);
                }
            }
            context.Output.WriteLine($"Source: {archive.Path}");
            context.Output.WriteLine($"Type: {archive.SourceKind}");
            context.Output.WriteLine(FormattableString.Invariant($"Version: {archive.Version}"));
            context.Output.WriteLine(FormattableString.Invariant($"Archive offset: {archive.ArchiveOffset}"));
            context.Output.WriteLine(FormattableString.Invariant($"Directory bytes: {archive.DirectorySize}"));
            context.Output.WriteLine(FormattableString.Invariant($"Volumes: {archive.VolumePaths.Count}"));
            context.Output.WriteLine(FormattableString.Invariant($"Entries: {archive.Entries.Count}"));
            foreach (var method in Enum.GetValues<VfCompressionMethod>())
            {
                context.Output.WriteLine(FormattableString.Invariant($"  {method}: {archive.Entries.Count(entry => entry.CompressionMethod == method)}"));
            }
            context.Output.WriteLine(FormattableString.Invariant($"Stored bytes: {archive.TotalStoredSize}"));
            context.Output.WriteLine(FormattableString.Invariant($"Payload bytes: {archive.Entries.Sum(entry => entry.PayloadSize)}"));
            var unknown = archive.Entries.Count(entry => !entry.UncompressedSize.HasValue);
            var knownBytes = archive.Entries.Sum(entry => entry.UncompressedSize ?? 0);
            context.Output.WriteLine(unknown == 0
                ? $"Decoded bytes: {knownBytes.ToString(CultureInfo.InvariantCulture)}"
                : FormattableString.Invariant($"Decoded bytes: {knownBytes} known; {unknown} zlib entries unknown (use --sizes)"));
        });
}
