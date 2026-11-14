using System.Globalization;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Cli.Commands;

public sealed class DumpLsbCommand : ICliCommand
{
    public string Name => "dump-lsb";
    public string Description => "Disassemble a compiled script; hide string contents and dialogue by default.";
    public string Usage => "lmplayer dump-lsb <script.lsb> [--encoding <name|codepage>] [--show-text]";

    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            var options = LsbCliOptions.Parse(arguments, dump: true);
            var script = LsbScript.Read(File.ReadAllBytes(options.Path), options.Encoding);
            context.Output.WriteLine($"LSB v{script.Version}, paramType={script.ParamType}, commands={script.Commands.Count}, masks={script.CommandParameterMasks.Count}x{script.ParameterStreamSize}");
            foreach (var command in script.Commands)
            {
                context.Output.WriteLine($"[{command.Index:D5}] @{command.Offset:X8} line={command.LineNumber} indent={command.Indent} mute={command.Mute} notUpdate={command.NotUpdate} {command.Type}");
                foreach (var component in command.Components) context.Output.WriteLine($"  {component.Property}: {component.Expression.Render(options.ShowText)}");
                foreach (var (key, value) in command.Arguments)
                {
                    context.Output.WriteLine($"  {key}: {Render(value, options.ShowText)}");
                    if (options.ShowText && value is TpWord text)
                    {
                        foreach (var glyph in text.Glyphs)
                        {
                            var detail = glyph switch
                            {
                                CharacterGlyph c => $"\"{Operand.Escape(c.Character.Text)}\" decorator={c.Decorator} speed={c.TextSpeed} link={c.Link} linkName={Operand.Escape(c.LinkName?.Text ?? "")}",
                                EventGlyph e => $"endBatch={e.EndBatch} {Operand.Escape(e.Payload.Text)}",
                                VariableGlyph v => $"decorator={v.Decorator} {Operand.Escape(v.Expression?.Text ?? v.CompiledExpression?.Render(true) ?? "")}",
                                ImageGlyph image => Operand.Escape(image.Source.Text),
                                ReturnGlyph r => r.Kind.ToString(),
                                _ => ""
                            };
                            context.Output.WriteLine($"    glyph[{glyph.Index}] @{glyph.Offset:X6} {glyph.Type} condition={glyph.Condition}: {detail}");
                        }
                    }
                }
            }
            return 0;
        }
        catch (ArgumentException ex) { context.Error.WriteLine($"{ex.Message}\nUsage: {Usage}"); return 2; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { context.Error.WriteLine(ex.Message); return 1; }
    }

    private static string Render(object value, bool showText) => value switch
    {
        LsbString s => showText ? $"\"{Operand.Escape(s.Text)}\"" : $"<string:{s.Text.Length}>",
        LiveParser p => p.Render(showText),
        List<LiveParser> parsers => $"[{string.Join(", ", parsers.Select(p => p.Render(showText)))}]",
        LabelReference label => $"{Operand.Escape(label.Page.Text)}:{label.Label}",
        TpWord text => $"TpWord v{text.Version}, glyphs={text.Glyphs.Count}, characters={text.CharacterCount}, decorators={text.Decorators.Count}, conditions={text.Conditions.Count}, links={text.Links.Count}",
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };
}
