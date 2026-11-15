using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Formats.Lns;

/// <summary>Native TextIns markup compiler. LPR brace macros are expanded before rich-text tags.</summary>
public sealed class LnsCompiler
{
    private sealed record Style(uint Color = uint.MaxValue, uint BorderColor = uint.MaxValue, uint Size = 0,
        byte FontStyle = 0, uint ShadowColor = uint.MaxValue, string Font = "", string Ruby = "",
        uint Border = uint.MaxValue, uint Shadow = uint.MaxValue);
    private readonly TpWord word = new() { Version = 102, UnicodeCharacters = true };
    private readonly IReadOnlyDictionary<string, string> macros;
    private readonly Dictionary<Style, int> styles = [];
    private readonly List<(string Tag, Style Style)> styleStack = [];
    private readonly Stack<int> conditions = new();
    private readonly Stack<int> links = new();
    private readonly Stack<uint> speeds = new();
    private Style style = new();
    private uint speed = 50;
    private int condition = -1;
    private int link = -1;

    private LnsCompiler(IReadOnlyDictionary<string, string>? macros) => this.macros = macros ?? new Dictionary<string, string>();

    public static TpWord Compile(string source, IReadOnlyDictionary<string, string>? macros = null)
    {
        var compiler = new LnsCompiler(macros); compiler.Feed(source, 0);
        compiler.FinalizeTables();
        return compiler.word;
    }

    private void FinalizeTables()
    {
        // Old native readers (1587E4) read decorators followed immediately by glyph count.
        // Emit the oldest lossless layout; an empty v104/v105 table is not backwards compatible.
        if (word.Glyphs.OfType<ImageGlyph>().Any(g => g.HoverSource?.Text.Length > 0)) word.Version = 103;
        if (word.Conditions.Count > 0) word.Version = 104;
        if (word.Links.Count > 0 || word.Glyphs.OfType<DivGlyph>().Any(g => g.PaddingLeft != -1 || g.PaddingRight != -1 || g.NoHeight != 0)
            || word.Glyphs.OfType<ImageGlyph>().Any(g => g.MarginLeft != 0 || g.MarginRight != 0 || g.MarginTop != 0 || g.MarginBottom != 0 || g.DownSource?.Text.Length > 0)) word.Version = 105;
        if (word.Version >= 104)
        {
            // Modern native 15C580 calls TList.Get(index), including the unconditional case.
            // -1 is our IR sentinel, not a valid serialized table index. TRUE is explicit and
            // also preserves semantics for consumers that evaluate the condition expression.
            word.Conditions.Insert(0, new((uint)word.Glyphs.Count(g => g.Condition < 0), Text("TRUE")));
            foreach (var glyph in word.Glyphs) glyph.Condition++;
        }
        if (word.Version >= 105)
        {
            word.Links.Insert(0, new(0, Text(""), Text("")));
            uint count = 0;
            foreach (var glyph in word.Glyphs)
            {
                if (glyph is RealGlyph real) { if (real.Link < 0) count++; real.Link++; }
                else if (glyph is VariableGlyph variable) { if (variable.Link < 0) count++; variable.Link++; }
            }
            word.Links[0] = word.Links[0] with { Count = count };
        }
    }

    private void Feed(string source, int depth)
    {
        if (depth > 32) throw new InvalidDataException("Text macro expansion limit exceeded.");
        for (var i = 0; i < source.Length;)
        {
            var c = source[i++];
            if (c == '\\' && i < source.Length && source[i] is '\\' or '{' or '}' or '<' or '>' or '"') { Character(source[i++]); continue; }
            if (c is '\r' or '\n') continue;
            if (c is not ('<' or '{')) { Character(c); continue; }
            var end = FindEnd(source, i, c == '<' ? '>' : '}');
            var content = source[i..end]; i = end + 1;
            if (c == '{')
            {
                var args = Words(content);
                if (args.Count == 0) { Add(new EventGlyph(Text("")) { EndBatch = true }); continue; }
                if (!macros.TryGetValue(args[0], out var expansion)) throw new InvalidDataException($"Unknown LPR text macro '{args[0]}'.");
                expansion = Regex.Replace(expansion, @"%(\d+)", m =>
                {
                    var index = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    return index > 0 && index < args.Count ? args[index] : "";
                }, RegexOptions.CultureInvariant);
                Feed(expansion, depth + 1);
            }
            else Tag(content);
        }
    }

    private void Tag(string text)
    {
        var position = 0;
        while (position < text.Length && !char.IsWhiteSpace(text[position])) position++;
        var name = text[..position].ToUpperInvariant();
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (position < text.Length)
        {
            while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
            if (position == text.Length || text[position] == '/') break;
            var start = position;
            while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] != '=') position++;
            var key = text[start..position];
            while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
            var value = "";
            if (position < text.Length && text[position] == '=') { position++; value = ReadWord(text, ref position); }
            attributes.Add(key, Unescape(value));
        }
        string Get(string key, string fallback = "") => attributes.GetValueOrDefault(key) ?? fallback;
        uint Number(string key, uint fallback) => attributes.TryGetValue(key, out var value)
            ? value.Length == 0 ? 1 : unchecked((uint)int.Parse(value, CultureInfo.InvariantCulture)) : fallback;
        uint Color(string key, uint fallback)
        {
            if (!attributes.TryGetValue(key, out var value)) return fallback;
            var rgb = uint.Parse(value.TrimStart('#', '$'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return ((rgb & 255) << 16) | (rgb & 0xff00) | ((rgb >> 16) & 255);
        }
        switch (name)
        {
            case "BR": Add(new ReturnGlyph(TextBreak.Line)); break;
            case "CLEAR": case "PG": Add(new ReturnGlyph(TextBreak.Page)); break;
            case "INDENT": Add(new IndentGlyph()); break;
            case "UNDENT": Add(new UndentGlyph()); break;
            case "EVENT": Add(new EventGlyph(Text(Get("VALUE"))) { EndBatch = attributes.ContainsKey("END") }); break;
            case "WAIT": speeds.Push(speed); speed = Number("VALUE", 50); break;
            case "/WAIT": speed = speeds.TryPop(out var priorSpeed) ? priorSpeed : 50; break;
            case "FONT": case "B": case "I": case "U": case "S": case "RUBY":
                styleStack.Add((name, style));
                style = name switch
                {
                    "FONT" => style with { Color = Color("COLOR", style.Color), BorderColor = Color("BCOLOR", style.BorderColor), ShadowColor = Color("SCOLOR", style.ShadowColor),
                        Size = Number("SIZE", style.Size), Font = Get("NAME", style.Font), Border = Number("BORDER", style.Border), Shadow = Number("SHADOW", style.Shadow) },
                    "RUBY" => style with { Ruby = Get("VALUE") },
                    _ => style with { FontStyle = (byte)(style.FontStyle | (name switch { "B" => 1, "I" => 2, "U" => 4, _ => 8 })) }
                }; break;
            case "/FONT": case "/B": case "/I": case "/U": case "/S": case "/RUBY":
                var index = styleStack.FindLastIndex(s => s.Tag == name[1..]);
                if (index < 0) throw new InvalidDataException($"Unmatched text tag {name}.");
                style = styleStack[index].Style; styleStack.RemoveRange(index, styleStack.Count - index); break;
            case "VAR": case "HISTCHAR":
                Add(new VariableGlyph(name == "HISTCHAR") { Expression = Text(Get(name == "VAR" ? "NAME" : "VALUE")), Decorator = Decorator(), Unknown3 = speed, Link = link }); break;
            case "IMG":
                Add(new ImageGlyph(Text(Get("SRC"))) { HoverSource = Text(Get("HOVERSRC")), DownSource = Text(Get("DOWNSRC")),
                    Alignment = Align(Get("ALIGN", "BOTTOM")), TextSpeed = speed, Link = link,
                    MarginLeft = (int)Number("MGNLEFT", 0), MarginRight = (int)Number("MGNRIGHT", 0), MarginTop = (int)Number("MGNTOP", 0), MarginBottom = (int)Number("MGNBOTTOM", 0) }); break;
            case "DIV": Add(new DivGlyph { Alignment = Align(Get("ALIGN", "LEFT")), PaddingLeft = (int)Number("PADLEFT", uint.MaxValue), PaddingRight = (int)Number("PADRIGHT", uint.MaxValue), NoHeight = attributes.ContainsKey("NOHEIGHT") ? (byte)1 : (byte)0 }); break;
            case "/DIV": Add(new DivGlyph { PaddingLeft = -1, PaddingRight = -1 }); break;
            case "IF": conditions.Push(condition); condition = word.Conditions.Count; word.Conditions.Add(new(0, Text(Get("TARGET")))); break;
            case "/IF": condition = conditions.TryPop(out var previousCondition) ? previousCondition : throw new InvalidDataException("Unmatched /IF."); break;
            case "A": links.Push(link); link = word.Links.Count; word.Links.Add(new(0, Text(Get("HREF")), Text(Get("IFTARGET")))); break;
            case "/A": link = links.TryPop(out var previousLink) ? previousLink : throw new InvalidDataException("Unmatched /A."); break;
            default: throw new InvalidDataException($"Unsupported native text tag '{name}'.");
        }
    }

    private void Character(char value) => Add(new CharacterGlyph(Text(value.ToString())) { Decorator = Decorator(), TextSpeed = speed, Link = link });
    private int Decorator()
    {
        if (!styles.TryGetValue(style, out var index))
        {
            index = word.Decorators.Count; styles.Add(style, index);
            // Native font markup/read offsets were confirmed by P2-INT (COMP-INT-02).
            word.Decorators.Add(new TextDecorator { Unknown2 = style.Color, Unknown3 = style.BorderColor, Unknown4 = style.Size,
                Unknown5 = style.FontStyle, Unknown6 = 0, Unknown7 = style.Border, Unknown8 = Text(style.Font), Ruby = Text(style.Ruby), Unknown10 = style.Shadow, Unknown11 = style.ShadowColor });
        }
        word.Decorators[index].Count++; return index;
    }
    private void Add(Glyph glyph)
    {
        glyph.Index = word.Glyphs.Count; glyph.Condition = condition; word.Glyphs.Add(glyph);
        if (condition >= 0) word.Conditions[condition] = word.Conditions[condition] with { Count = word.Conditions[condition].Count + 1 };
        if (link >= 0 && glyph is RealGlyph or VariableGlyph) word.Links[link] = word.Links[link] with { Count = word.Links[link].Count + 1 };
    }
    private static byte Align(string name) => name.ToUpperInvariant() switch { "LEFT" or "TOP" => 0, "CENTER" => 1, "RIGHT" or "BOTTOM" => 2, _ => throw new InvalidDataException($"Unknown alignment '{name}'.") };
    private static LsbString Text(string value) => LsbString.FromText(value, Encoding.UTF8);
    private static int FindEnd(string text, int start, char end)
    {
        var quote = '\0';
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length) { i++; continue; }
            if (quote != '\0') { if (text[i] == quote) quote = '\0'; }
            else if (text[i] is '\'' or '"') quote = text[i];
            else if (text[i] == end) return i;
        }
        throw new InvalidDataException($"Unterminated text tag at {start - 1}.");
    }
    private static List<string> Words(string text)
    {
        var words = new List<string>(); var position = 0;
        while (position < text.Length)
        {
            while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
            if (position < text.Length) words.Add(ReadWord(text, ref position));
        }
        return words;
    }
    private static string ReadWord(string text, ref int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
        var quote = position < text.Length && text[position] is '\'' or '"' ? text[position++] : '\0';
        var start = position;
        while (position < text.Length && (quote == '\0' ? !char.IsWhiteSpace(text[position]) : text[position] != quote))
        {
            if (text[position] == '\\' && position + 1 < text.Length) position++;
            position++;
        }
        var value = text[start..position];
        if (quote != '\0')
        {
            if (position == text.Length) throw new InvalidDataException("Unterminated quoted text attribute.");
            position++;
        }
        return value;
    }
    private static string Unescape(string text)
    {
        var result = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                if (text[i + 1] == 'n') { result.Append("\r\n"); i++; continue; }
                if (text[i + 1] is '\\' or '"' or '\'' or '<' or '>' or '{' or '}') { result.Append(text[++i]); continue; }
            }
            result.Append(text[i]);
        }
        return result.ToString();
    }
}
