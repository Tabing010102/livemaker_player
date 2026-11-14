using System.Globalization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;

namespace LiveMaker.Cli.Commands;

/// <summary>Static evidence for route research; dynamic references remain explicitly unresolved.</summary>
public sealed class ScriptMapCommand : ICliCommand
{
    public string Name => "script-map";
    public string Description => "Write compact script listings and a static call/jump graph for a game, including LSC projects.";
    public string Usage => "lmplayer script-map <game> <output-directory> [--show-text]";
    public int Execute(CommandContext context, string[] arguments)
    {
        if (arguments.Length is < 2 or > 3 || arguments.Length == 3 && arguments[2] != "--show-text")
        { context.Error.WriteLine(Usage); return 2; }
        try
        {
            var encoding = new LmEncoding();
            using var files = GameFileSystem.Open(arguments[0]);
            var source = new VfsScriptSource(files, encoding);
            string directory = Path.GetFullPath(arguments[1]);
            Directory.CreateDirectory(directory);
            using var graph = File.CreateText(Path.Combine(directory, "graph.tsv"));
            graph.WriteLine("script\tpc\tkind\ttarget\tcondition\tmute");
            int count = 0;
            foreach (string path in VfsScriptSource.EnumeratePaths(files))
            {
                var script = source.Load(path);
                string output = Path.Combine(directory, path.Replace('\\', Path.DirectorySeparatorChar) + ".txt");
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                using var writer = File.CreateText(output);
                writer.WriteLine($"{path} v{script.Version} commands={script.Commands.Count}");
                foreach (var command in script.Commands)
                {
                    writer.WriteLine($"[{command.Index:D5}] line={command.LineNumber} indent={command.Indent} mute={command.Mute} notUpdate={command.NotUpdate} {command.Type} " +
                        string.Join("; ", command.Arguments.Where(p => p.Value is not TpWord).Select(p => p.Key + "=" + Render(p.Value))) +
                        string.Join("; ", command.Components.Select(p => p.Property + "=" + p.Expression.Render(arguments.Length == 3))));
                    if (command.Type is CommandType.Call or CommandType.Jump)
                        graph.WriteLine($"{path}\t{command.Index}\t{command.Type}\t{Render(command.Arguments.GetValueOrDefault("Page") ?? "<dynamic>")}\t{Render(command.Arguments.GetValueOrDefault("Calc") ?? "")}\t{command.Mute}");
                    if (arguments.Length == 3 && command.Text is { } text)
                        foreach (var page in TextPageSegmenter.Split(text))
                        {
                            var glyphs = text.Glyphs.Skip(page.Range.Start).Take(page.Range.Length).ToArray();
                            writer.WriteLine($"  page {path}@{command.Index}:{page.Index}: " + string.Concat(glyphs.Select(g => g switch
                            { CharacterGlyph c => c.Character.Text, ReturnGlyph => " / ", VariableGlyph { IsHistory: false } v => "{" + v.Expression?.Text + "}", _ => "" })));
                            writer.WriteLine("  events: " + string.Join(" | ", glyphs.OfType<EventGlyph>().Select(e => Operand.Escape(e.Payload.Text))));
                        }
                }
                count++;
            }
            context.Output.WriteLine($"Mapped {count} scripts to {directory}. Dynamic references and muted commands require inspection.");
            return 0;
            string Render(object value) => value switch
            {
                LsbString s => arguments.Length == 3 ? Operand.Escape(s.Text) : $"<string:{s.Text.Length}>",
                LiveParser p => p.Render(arguments.Length == 3),
                List<LiveParser> p => "[" + string.Join(", ", p.Select(e => e.Render(arguments.Length == 3))) + "]",
                LabelReference l => Operand.Escape(l.Page.Text) + ":" + l.Label.ToString(CultureInfo.InvariantCulture),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? ""
            };
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidDataException)
        { context.Error.WriteLine(ex.Message); return 1; }
    }
}
