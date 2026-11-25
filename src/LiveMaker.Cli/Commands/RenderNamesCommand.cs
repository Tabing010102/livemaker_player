using System.Globalization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Media;
using LiveMaker.Media.Text;

namespace LiveMaker.Cli.Commands;

public sealed class RenderNamesCommand : ICliCommand
{
    public string Name => "render-names";
    public string Description => "Render translated name-table entries as framed PNG overrides using a Unicode font (no window).";
    public string Usage => "lmplayer render-names <game.exe|directory> <translations/lang> [--font NAME] [--size N] [--padding-x N] [--padding-y N] [--outline N] [--color RRGGBB] [--outline-color RRGGBB] [--encoding NAME] [--overwrite]";
    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            if (arguments.Length < 2) throw new ArgumentException("A game and language directory are required.");
            string game = arguments[0], directory = Path.GetFullPath(arguments[1]);
            var options = new NameplateOptions(); var encoding = new LmEncoding(); bool overwrite = false, explicitFont = false;
            for (int i = 2; i < arguments.Length; i++)
            {
                string Next() => ++i < arguments.Length ? arguments[i] : throw new ArgumentException("Missing option value.");
                int Number() => int.Parse(Next(), CultureInfo.InvariantCulture);
                TextColor Color() { int rgb = int.Parse(Next().TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture); return new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); }
                switch (arguments[i])
                {
                    case "--font": options = options with { Font = Next() }; explicitFont = true; break;
                    case "--size": options = options with { Size = Number() }; break;
                    case "--padding-x": options = options with { PaddingX = Number() }; break;
                    case "--padding-y": options = options with { PaddingY = Number() }; break;
                    case "--outline": options = options with { Outline = Number() }; break;
                    case "--color": options = options with { Color = Color() }; break;
                    case "--outline-color": options = options with { OutlineColor = Color() }; break;
                    case "--encoding": encoding = new(Next()); break;
                    case "--overwrite": overwrite = true; break;
                    default: throw new ArgumentException("Unknown option: " + arguments[i]);
                }
            }
            using var source = GameSurveyFileSource.Open(game, encoding.GameEncoding);
            LocalizationCommandOptions.ValidateDestination(game, directory);
            var package = TranslationPackage.Load(directory, source, encoding.GameEncoding); var report = new LocalizationReport();
            report.Diagnostics.AddRange(package.LoadReport.Diagnostics);
            if (!explicitFont && package.Manifest.Fonts.FirstOrDefault() is { } preferred) options = options with { Font = preferred };
            var tablePath = GamePath.GetContainedPath(directory, "files/" + package.Manifest.NameTablePath);
            byte[] data = File.Exists(tablePath) ? File.ReadAllBytes(tablePath) : package.CreateNameTableOverride(source, encoding.GameEncoding, report)
                ?? throw new InvalidDataException("The game has no name table.");
            using var tableStream = new MemoryStream(data);
            var table = NameTable.Parse(encoding.ReadText(tableStream), package.Manifest.NameTablePath);
            var catalog = SystemFontCatalog.ScanSystem();
            if (catalog.Find(options.Font) is null) throw new ArgumentException("Font was not found: " + options.Font);
            using var fonts = new FontProvider(catalog, package.Manifest.Fonts);
            using var files = GameFileSystem.Open(game, encoding: encoding.GameEncoding);
            var media = new GameMediaCache(files, encoding.GameEncoding); var renderer = new NameplateRenderer(fonts);
            var parent = package.Manifest.NameTablePath.Replace('\\', '/'); parent = parent[..(parent.LastIndexOf('/') + 1)];
            int count = 0;
            foreach (var (image, name) in table.Items)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                var original = files.Exists(parent + image) ? media.Image(parent + image) : null;
                if (original is null) { context.Error.WriteLine("Name image missing: " + image); continue; }
                var output = GamePath.GetContainedPath(directory, "files/" + parent + Path.ChangeExtension(image, ".png"));
                if (File.Exists(output) && !overwrite) throw new IOException("Output exists; use --overwrite: " + output);
                var rendered = renderer.Render(name, original, options);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                using var stream = File.Create(output); StandardImageCodec.WritePng(rendered, stream); count++;
            }
            foreach (var diagnostic in report.Diagnostics.Distinct()) context.Error.WriteLine(diagnostic);
            context.Output.WriteLine($"Rendered {count} nameplates using {options.Font}; rejected entries: {report.Rejected}.");
            return report.Rejected == 0 && package.LoadReport.Diagnostics.Count == 0 ? 0 : 1;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException) { context.Error.WriteLine($"{ex.Message}\nUsage: {Usage}"); return 2; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException) { context.Error.WriteLine(ex.Message); return 1; }
    }
}
