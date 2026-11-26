using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Localization;

/// <summary>Lossless exchange view of a page. Control glyphs are referenced, never reconstructed from text.</summary>
internal sealed class PageTextCodec
{
    private sealed record Style(int Index, CharacterGlyph Prototype, string Ruby);
    private readonly TpWord word;
    private readonly TextPageSegment page;
    private readonly List<Style> styles = [];
    private readonly Dictionary<string, Glyph> placeholders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Kind, int Index)> tokens = new(StringComparer.Ordinal);

    public PageTextCodec(TpWord word, TextPageSegment page)
    {
        this.word = word;
        this.page = page;
        foreach (var character in word.Glyphs.Skip(page.Body.Start).Take(page.Body.Length).OfType<CharacterGlyph>())
        {
            if (styles.Count != 0 && SameStyle(styles[^1].Prototype, character)) continue;
            var ruby = character.Decorator >= 0 && character.Decorator < word.Decorators.Count
                ? word.Decorators[character.Decorator].Ruby.Text : "";
            styles.Add(new(styles.Count, character, ruby));
        }
        MarkedStyles = styles.Count > 1 || styles.Any(s => s.Ruby.Length != 0);
        HasRuby = styles.Any(s => s.Ruby.Length != 0);
        var output = new StringBuilder();
        var style = -1;
        for (var i = page.Body.Start; i < page.Body.End; i++)
        {
            switch (word.Glyphs[i])
            {
                case CharacterGlyph c:
                    if (style == -1 || !SameStyle(styles[style].Prototype, c))
                    {
                        if (MarkedStyles && style != -1) output.Append(Token("EndStyle", style));
                        style++;
                        if (MarkedStyles)
                        {
                            output.Append(Token("Style", style));
                            if (styles[style].Ruby.Length != 0)
                                output.Append(Token("Ruby", style)).Append(Escape(styles[style].Ruby)).Append(Token("EndRuby", style));
                        }
                    }
                    output.Append(Escape(c.Character.Text));
                    break;
                case ReturnGlyph { Kind: TextBreak.Line }: output.Append('\n'); break;
                default:
                    var glyph = word.Glyphs[i];
                    var type = glyph is ReturnGlyph r ? r.Kind.ToString()
                        : glyph is UnknownGlyph ? $"Unknown{(byte)glyph.Type}" : glyph.Type.ToString();
                    var token = Token(type, placeholders.Count);
                    placeholders.Add(token, glyph);
                    output.Append(token);
                    break;
            }
        }
        if (MarkedStyles) output.Append(Token("EndStyle", style));
        Message = output.ToString();
    }

    public string Message { get; }
    public bool MarkedStyles { get; }
    public bool HasRuby { get; }

    public string Hash()
    {
        var slice = new TpWord { Version = word.Version };
        slice.Glyphs.AddRange(word.Glyphs.Skip(page.Range.Start).Take(page.Range.Length));
        if (page.SeparatorIndex is { } separator) slice.Glyphs.Add(word.Glyphs[separator]);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var bytes = slice.Write(true);
        writer.Write(bytes.Length); writer.Write(bytes);
        // Only dependencies of this page affect its anchor. Reference counts belong to the whole TextIns.
        Dependencies(slice.Glyphs.Select(g => g is CharacterGlyph c ? c.Decorator : g is VariableGlyph v ? v.Decorator : -1),
            (table, id) => { if (id < word.Decorators.Count) table.Decorators.Add(CloneDecorator(word.Decorators[id], word.Decorators[id].Ruby.Text)); });
        Dependencies(slice.Glyphs.Select(g => g.Condition),
            (table, id) => { if (id < word.Conditions.Count) table.Conditions.Add(word.Conditions[id] with { Count = 0 }); });
        Dependencies(slice.Glyphs.Select(g => g is RealGlyph r ? r.Link : g is VariableGlyph v ? v.Link : -1),
            (table, id) => { if (id < word.Links.Count) table.Links.Add(word.Links[id] with { Count = 0 }); });
        return TranslationHash.Bytes(stream.ToArray());

        void Dependencies(IEnumerable<int> references, Action<TpWord, int> fill)
        {
            var ids = references.Where(i => i >= 0).Distinct().Order().ToArray();
            writer.Write(ids.Length);
            foreach (var id in ids)
            {
                var table = new TpWord { Version = word.Version };
                fill(table, id);
                var data = table.Write(true);
                writer.Write(id); writer.Write(data.Length); writer.Write(data);
            }
        }
    }

    public Action? Prepare(string translated)
    {
        if (string.Equals(Message, translated, StringComparison.Ordinal)) return null;
        // Alternate spelling of an existing line break is an identity edit (keep native glyph bytes).
        if (translated.Contains(@"\n", StringComparison.Ordinal) && Parse(translated).SequenceEqual(Parse(Message))) return null;
        // Validate Unicode before splitting it into individual TWdChar code units.
        _ = LsbExtendedFormat.Utf8.GetByteCount(translated);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var glyphs = new List<Glyph>();
        var characterStyles = new List<(CharacterGlyph Glyph, int Style)>();
        var ruby = new Dictionary<int, string>();
        var rubyText = new StringBuilder();
        var activeStyle = MarkedStyles ? -1 : 0;
        var activeRuby = -1;
        var lineIndex = 0;
        var lines = word.Glyphs.Skip(page.Body.Start).Take(page.Body.Length).OfType<ReturnGlyph>().Where(r => r.Kind == TextBreak.Line).ToArray();
        foreach (var part in Parse(translated))
        {
            if (part.Token is not { } token)
            {
                if (activeRuby >= 0) { rubyText.Append(part.Text); continue; }
                foreach (var unit in part.Text!)
                {
                    if (unit == '\r') throw new InvalidDataException("Page text uses LF newlines, not CR.");
                    if (unit == '\n')
                    {
                        glyphs.Add(lineIndex < lines.Length ? lines[lineIndex++] : new ReturnGlyph(TextBreak.Line)
                        { Condition = styles[Math.Max(0, activeStyle)].Prototype.Condition });
                        continue;
                    }
                    if (activeStyle < 0) throw new InvalidDataException("Text outside a style interval.");
                    var c = CopyCharacter(styles[activeStyle].Prototype, unit);
                    glyphs.Add(c);
                    characterStyles.Add((c, activeStyle));
                }
                continue;
            }
            if (!tokens.TryGetValue(token, out var info)) throw new InvalidDataException($"Unknown placeholder or style marker: {token}");
            if (!seen.Add(token)) throw new InvalidDataException($"Duplicate placeholder or style marker: {token}");
            if (activeRuby >= 0 && info.Kind != "EndRuby") throw new InvalidDataException("Only text is allowed inside a Ruby interval.");
            switch (info.Kind)
            {
                case "Style":
                    if (activeStyle >= 0) throw new InvalidDataException("Style intervals cannot nest.");
                    activeStyle = info.Index;
                    break;
                case "EndStyle":
                    if (activeStyle != info.Index) throw new InvalidDataException("Mismatched style end marker.");
                    activeStyle = -1;
                    break;
                case "Ruby":
                    if (activeStyle != info.Index) throw new InvalidDataException("Ruby must remain inside its style interval.");
                    activeRuby = info.Index;
                    rubyText.Clear();
                    break;
                case "EndRuby":
                    if (activeRuby != info.Index) throw new InvalidDataException("Mismatched Ruby end marker.");
                    ruby.Add(activeRuby, rubyText.ToString());
                    activeRuby = -1;
                    break;
                default: glyphs.Add(placeholders[token]); break;
            }
        }
        if (seen.Count != tokens.Count) throw new InvalidDataException($"Missing placeholders or style markers: {string.Join(", ", tokens.Keys.Where(t => !seen.Contains(t)))}");
        if (activeRuby != -1 || (MarkedStyles && activeStyle != -1)) throw new InvalidDataException("Unclosed style or Ruby interval.");
        // A control token or a style boundary must not split a surrogate pair.
        for (var i = 0; i < glyphs.Count; i++)
        {
            if (glyphs[i] is not CharacterGlyph c || !char.IsSurrogate(c.Character.Text[0])) continue;
            if (!char.IsHighSurrogate(c.Character.Text[0]) || i + 1 == glyphs.Count || glyphs[i + 1] is not CharacterGlyph next
                || !char.IsLowSurrogate(next.Character.Text[0]) || !SameStyle(c, next))
                throw new InvalidDataException("A surrogate pair must use consecutive characters with the same style.");
            i++;
        }
        // All validation above is side-effect free. This action is applied in descending page order.
        return () =>
        {
            foreach (var (style, value) in ruby)
            {
                if (value == styles[style].Ruby) continue;
                var source = word.Decorators[styles[style].Prototype.Decorator];
                var index = word.Decorators.Count;
                word.Decorators.Add(CloneDecorator(source, value));
                foreach (var pair in characterStyles.Where(p => p.Style == style)) pair.Glyph.Decorator = index;
            }
            word.Glyphs.RemoveRange(page.Body.Start, page.Body.Length);
            word.Glyphs.InsertRange(page.Body.Start, glyphs);
            word.UnicodeCharacters = true;
        };
    }

    private string Token(string kind, int index)
    {
        var token = "{{LV:" + kind + ":" + index.ToString(CultureInfo.InvariantCulture) + "}}";
        tokens.Add(token, (kind, index));
        return token;
    }

    internal static string Escape(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("{", "\\{", StringComparison.Ordinal);

    internal static IEnumerable<(string? Text, string? Token)> Parse(string text)
    {
        var plain = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                if (++i == text.Length || text[i] is not ('\\' or '{' or 'n')) throw new InvalidDataException(@"Only \\, \{ and \n are valid page escapes.");
                plain.Append(text[i] == 'n' ? '\n' : text[i]);
            }
            else if (text.AsSpan(i).StartsWith("{{LV:", StringComparison.Ordinal))
            {
                if (plain.Length != 0) { yield return (plain.ToString(), null); plain.Clear(); }
                var end = text.IndexOf("}}", i + 5, StringComparison.Ordinal);
                if (end < 0) throw new InvalidDataException("Unterminated LV marker.");
                yield return (null, text[i..(end + 2)]);
                i = end + 1;
            }
            else plain.Append(text[i]);
        }
        if (plain.Length != 0) yield return (plain.ToString(), null);
    }

    private static bool SameStyle(CharacterGlyph a, CharacterGlyph b) => a.Decorator == b.Decorator && a.Link == b.Link
        && a.LinkName?.Text == b.LinkName?.Text && a.TextSpeed == b.TextSpeed && a.Condition == b.Condition;

    private static CharacterGlyph CopyCharacter(CharacterGlyph source, char unit) => new(LsbString.FromText(unit.ToString(), LsbExtendedFormat.Utf8))
    {
        Decorator = source.Decorator, Link = source.Link, LinkName = source.LinkName,
        TextSpeed = source.TextSpeed, Condition = source.Condition
    };

    private static TextDecorator CloneDecorator(TextDecorator d, string ruby) => new()
    {
        Count = 0, Unknown2 = d.Unknown2, Unknown3 = d.Unknown3, Unknown4 = d.Unknown4, Unknown5 = d.Unknown5,
        Unknown6 = d.Unknown6, Unknown7 = d.Unknown7, Unknown8 = d.Unknown8,
        Ruby = LsbString.FromText(ruby, LsbExtendedFormat.Utf8), Unknown10 = d.Unknown10, Unknown11 = d.Unknown11
    };

    internal static void UpdateReferenceCounts(TpWord word)
    {
        foreach (var d in word.Decorators) d.Count = 0;
        var conditionCounts = new uint[word.Conditions.Count];
        var linkCounts = new uint[word.Links.Count];
        foreach (var glyph in word.Glyphs)
        {
            var decorator = glyph is CharacterGlyph c ? c.Decorator : glyph is VariableGlyph v ? v.Decorator : -1;
            if (decorator >= 0 && decorator < word.Decorators.Count) word.Decorators[decorator].Count++;
            if (glyph.Condition >= 0 && glyph.Condition < conditionCounts.Length) conditionCounts[glyph.Condition]++;
            var link = glyph is RealGlyph real ? real.Link : glyph is VariableGlyph variable ? variable.Link : -1;
            if (link >= 0 && link < linkCounts.Length) linkCounts[link]++;
        }
        for (var i = 0; i < conditionCounts.Length; i++) word.Conditions[i] = word.Conditions[i] with { Count = conditionCounts[i] };
        for (var i = 0; i < linkCounts.Length; i++) word.Links[i] = word.Links[i] with { Count = linkCounts[i] };
    }
}

internal static class TranslationHash
{
    public static string Bytes(ReadOnlySpan<byte> bytes) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static string Text(string text) => Bytes(LsbExtendedFormat.Utf8.GetBytes(text));
}
