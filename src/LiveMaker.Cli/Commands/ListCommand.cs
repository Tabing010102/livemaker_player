using System.Globalization;

namespace LiveMaker.Cli.Commands;

public sealed class ListCommand : ICliCommand
{
    public string Name => "list";
    public string Description => "List Unicode VF filenames, optionally filtered by a wildcard pattern.";
    public string Usage => "lmplayer list <exe|dat|ext|game-dir> [--filter glob] [--compression] [--sizes] [--encoding name|codepage] [--volume-size bytes]";

    public int Execute(CommandContext context, string[] arguments) => ArchiveCommandOptions.Execute(context, arguments, Name,
        (archive, options) =>
        {
            if (options.ShowCompression || options.DecodeSizes)
            {
                context.Output.WriteLine("Stored\tPayload\tDecoded\tCompression\tEncrypted\tCRC32\tFlags\tName");
            }
            foreach (var entry in options.SelectEntries(archive))
            {
                if (options.DecodeSizes)
                {
                    archive.Read(entry);
                }
                context.Output.WriteLine(options.ShowCompression || options.DecodeSizes
                    ? FormattableString.Invariant($"{entry.StoredSize}\t{entry.PayloadSize}\t{entry.UncompressedSize?.ToString(CultureInfo.InvariantCulture) ?? "?"}\t{entry.CompressionMethod}\t{entry.IsEncrypted}\t{entry.Checksum:X8}\t{entry.EncryptionFlag:X2}\t{entry.Name}")
                    : entry.Name);
            }
        });
}
