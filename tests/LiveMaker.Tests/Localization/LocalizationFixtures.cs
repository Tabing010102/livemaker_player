using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;

namespace LiveMaker.Tests.Localization;

internal static class LocalizationFixtures
{
    internal static readonly System.Text.Encoding Encoding = new LmEncoding().GameEncoding;
    internal static LsbString S(string text) => LsbString.FromText(text, Encoding);
    internal static LiveParser Literal(Operand operand)
    {
        var expression = new LiveParser();
        var operation = new ParserOperation { Operator = OperatorType.Assign, Result = S("____result") };
        operation.Operands.Add(operand);
        expression.Operations.Add(operation);
        return expression;
    }

    internal static LsbScript Script()
    {
        var script = new LsbScript();
        for (var i = 0; i < 64; i++) script.CommandParameterMasks.Add([]);
        var word = new TpWord { Version = 105 };
        word.Decorators.Add(new() { Unknown8 = S("font"), Ruby = S(""), Unknown2 = 21, Count = 5 });
        word.Decorators.Add(new() { Unknown8 = S("font2"), Ruby = S("よみ"), Unknown2 = 22, Count = 2 });
        word.Conditions.Add(new(2, S("TRUE")));
        word.Links.Add(new(3, S("CLICK"), S("")));
        word.Glyphs.Add(new EventGlyph(S("\x01NAMELABEL\r\ndir\\hero")));
        word.Glyphs.Add(new VariableGlyph(true) { Expression = S("DBDirectGetStr(\"DB名前代替\",\"画像\",\"dir\\hero.gal\",FALSE,FALSE,\"文字列\",\"\")") });
        word.Glyphs.Add(Char('A'));
        word.Glyphs.Add(Char('B'));
        word.Glyphs.Add(new EventGlyph(S("\x01WAIT\r\n5")) { Condition = 0 });
        word.Glyphs.Add(Char('C', 1));
        word.Glyphs.Add(new ReturnGlyph(TextBreak.Line) { Condition = 0 });
        word.Glyphs.Add(Char('D', 1));
        word.Glyphs.Add(new VariableGlyph { Expression = S("Score"), Decorator = 0 });
        word.Glyphs.Add(new ImageGlyph(S("image.gal")) { DownSource = S("down.gal"), HoverSource = S("hover.gal"), MarginLeft = 3 });
        word.Glyphs.Add(Char('Z'));
        word.Glyphs.Add(new ReturnGlyph(TextBreak.Pause));
        word.Glyphs.Add(new EventGlyph(S("\x01")));
        word.Glyphs.Add(new ReturnGlyph(TextBreak.Page));
        word.Glyphs.Add(Char('O'));
        word.Glyphs.Add(Char('K'));
        word.Glyphs.Add(new ReturnGlyph(TextBreak.Clear));
        word.Glyphs.Add(new EventGlyph(S("MESEND")));
        var command = new LsbCommand { Type = CommandType.TextIns, LineNumber = 42 };
        command.Arguments.Add("Text", word);
        foreach (var name in new[] { "Target", "Hist", "Wait", "StopEvent" }) command.Arguments.Add(name, new LiveParser());
        script.Commands.Add(command);
        return LsbScript.Read(script.Write(), Encoding);
    }

    internal static CharacterGlyph Char(char c, int decorator = 0) => new(S(c.ToString()))
    { Decorator = decorator, TextSpeed = decorator == 0 ? 7U : 17U, Condition = decorator == 0 ? -1 : 0, Link = decorator == 0 ? -1 : 0 };

    internal static NameTable Names() => NameTable.Parse("画像\t文字列\tExtra\r\ndir\\hero.gal\t勇者\\n\tkeep\r\nunused.gal\t未使用\\n\tmore\r\n");
}

internal sealed class LocalizationTemporaryDirectory : IDisposable
{
    // Keep all generated files inside this worktree, including tests run from the output directory.
    public string Path { get; } = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory,
        "../../../../../tmp/l10n-tests", Guid.NewGuid().ToString("N")));
    public LocalizationTemporaryDirectory() => Directory.CreateDirectory(Path);
    public void Dispose() => Directory.Delete(Path, recursive: true);
}
