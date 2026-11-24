using System.Globalization;
using System.IO.Enumeration;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Text;

namespace LiveMaker.Cli.Commands;

internal sealed record ArchiveCommandOptions(string Source, string? Destination, LmEncoding Encoding,
    long VolumeSize, string? Filter, bool ShowCompression, bool DecodeSizes, bool Overwrite)
{
    public static int Execute(CommandContext context, string[] arguments, string command,
        Action<VfArchive, ArchiveCommandOptions> action)
    {
        ArchiveCommandOptions options;
        try
        {
            options = Parse(arguments, command);
        }
        catch (ArgumentException exception)
        {
            context.Error.WriteLine(exception.Message);
            context.Error.WriteLine(context.Commands[command].Usage);
            return 2;
        }
        try
        {
            using var archive = VfArchive.Open(options.Source, options.Encoding.GameEncoding, options.VolumeSize);
            action(archive, options);
            return 0;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            context.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    public IEnumerable<VfEntry> SelectEntries(VfArchive archive)
    {
        var pattern = Filter?.Replace('\\', '/'); // Backslash escapes the next character in MatchesSimpleExpression.
        return pattern is null ? archive.ActiveEntries : archive.ActiveEntries.Where(entry =>
            FileSystemName.MatchesSimpleExpression(pattern, entry.Name.Replace('\\', '/'), ignoreCase: true));
    }

    private static ArchiveCommandOptions Parse(string[] arguments, string command)
    {
        var positional = new List<string>();
        var encoding = new LmEncoding();
        var volumeSize = VfArchive.DefaultVolumeSize;
        string? filter = null;
        var showCompression = false;
        var decodeSizes = false;
        var overwrite = false;
        for (var i = 0; i < arguments.Length; i++)
        {
            var argument = arguments[i];
            switch (argument)
            {
                case "--encoding":
                    var value = Next(arguments, ref i);
                    encoding = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var codePage)
                        ? new LmEncoding(codePage) : new LmEncoding(value);
                    break;
                case "--volume-size":
                    if (!long.TryParse(Next(arguments, ref i), NumberStyles.None, CultureInfo.InvariantCulture, out volumeSize) || volumeSize <= 0)
                    {
                        throw new ArgumentException("--volume-size must be a positive number of bytes.");
                    }
                    break;
                case "--filter" when command is "list" or "extract":
                    filter = Next(arguments, ref i);
                    break;
                case "--compression" or "--long" when command == "list":
                    showCompression = true;
                    break;
                case "--sizes" when command is "info" or "list":
                    decodeSizes = true;
                    break;
                case "--overwrite" when command == "extract":
                    overwrite = true;
                    break;
                case "--":
                    positional.AddRange(arguments[(i + 1)..]);
                    i = arguments.Length;
                    break;
                default:
                    if (argument.StartsWith('-'))
                    {
                        throw new ArgumentException($"Unknown option: {argument}");
                    }
                    positional.Add(argument);
                    break;
            }
        }
        var required = command == "extract" ? 2 : 1;
        if (positional.Count != required)
        {
            throw new ArgumentException(command == "extract" ? "Expected an archive source and output directory." : "Expected one archive source.");
        }
        return new ArchiveCommandOptions(positional[0], required == 2 ? positional[1] : null, encoding,
            volumeSize, filter, showCompression, decodeSizes, overwrite);
    }

    private static string Next(string[] arguments, ref int index)
    {
        if (index + 1 >= arguments.Length)
        {
            throw new ArgumentException($"Missing value for {arguments[index]}.");
        }
        return arguments[++index];
    }
}
