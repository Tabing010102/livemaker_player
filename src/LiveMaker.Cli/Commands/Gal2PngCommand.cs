using System.Globalization;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;

namespace LiveMaker.Cli.Commands;

public sealed class Gal2PngCommand : ICliCommand
{
    public string Name => "gal2png";
    public string Description => "Export GAL/GaleX, JPEG, PNG or BMP images to PNG, recursively for directories.";
    public string Usage => "gal2png <input> [output] [--frame <index>] [--layer <index> | --composite] [--all-frames]";

    public int Execute(CommandContext context, string[] arguments)
    {
        int frame = 0;
        int? layer = null;
        bool all = false, explicitFrame = false;
        var positional = new List<string>();
        for (int i = 0; i < arguments.Length; i++)
        {
            string argument = arguments[i];
            if (argument is "--frame" or "--layer")
            {
                if (++i == arguments.Length || !int.TryParse(arguments[i], NumberStyles.None, CultureInfo.InvariantCulture, out int value))
                    return InvalidUsage(context);
                if (argument == "--frame") { frame = value; explicitFrame = true; }
                else layer = value;
            }
            else if (argument == "--all-frames") all = true;
            else if (argument == "--composite") layer = null;
            else if (argument.StartsWith("--", StringComparison.Ordinal)) return InvalidUsage(context);
            else positional.Add(argument);
        }
        if (positional.Count is < 1 or > 2 || (all && explicitFrame)) return InvalidUsage(context);
        string input = Path.GetFullPath(positional[0]);
        bool directory = Directory.Exists(input);
        string destination = positional.Count == 2 ? Path.GetFullPath(positional[1]) : directory ? input + "-png" :
            Path.ChangeExtension(input, input.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? ".converted.png" : ".png");
        var paths = directory ? Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories).Where(Supported).ToArray() : [input];
        int count = 0, failed = 0;
        foreach (string path in paths)
        {
            try
            {
                byte[] data = File.ReadAllBytes(path);
                GalDocument? gal = data.AsSpan().StartsWith("Gale"u8) ? GalDecoder.Decode(data) : null;
                int frames = gal?.Frames.Count ?? 1;
                if (frame >= frames) throw new InvalidDataException($"Frame {frame} is outside 0..{frames - 1}.");
                for (int index = all ? 0 : frame; index < (all ? frames : frame + 1); index++)
                {
                    RgbaImage image;
                    if (gal is not null)
                    {
                        var f = gal.Frames[index];
                        if (layer is { } li && li >= f.Layers.Count) throw new InvalidDataException($"Layer {li} is outside 0..{f.Layers.Count - 1}.");
                        image = layer is { } l ? f.Layers[l].Image : f.Composite;
                    }
                    else
                    {
                        if (layer is > 0) throw new InvalidDataException("Standard images have only layer 0.");
                        image = StandardImageCodec.Decode(data);
                    }
                    // Retain the source extension in batch mode to avoid foo.gal/foo.jpg collisions.
                    string target = directory ? Path.Combine(destination, Path.GetRelativePath(input, path) + ".png") : destination;
                    if (all) target = Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target) +
                        $".frame{index:D4}.png");
                    if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Input and output must be different files.");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using (var output = File.Create(target)) StandardImageCodec.WritePng(image, output);
                    count++;
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException or FormatException or System.Xml.XmlException)
            {
                context.Error.WriteLine($"{path}: {exception.Message}"); failed++;
            }
        }
        context.Output.WriteLine($"Exported {count} PNG image(s); {failed} failed.");
        return failed == 0 ? 0 : 1;
    }

    private int InvalidUsage(CommandContext context)
    {
        context.Error.WriteLine($"Usage: {Usage}");
        return 2;
    }

    private static bool Supported(string path) => Path.GetExtension(path).ToLowerInvariant() is ".gal" or ".galx" or ".jpg" or ".jpeg" or ".png" or ".bmp";
}
