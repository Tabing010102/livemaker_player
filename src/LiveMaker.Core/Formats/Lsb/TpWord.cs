using System.Globalization;
using System.Text;

namespace LiveMaker.Core.Formats.Lsb;

public enum GlyphType : byte { Character = 1, Div = 2, Return = 3, Indent = 4, Undent = 5, Event = 6, Variable = 7, Image = 9, HistChar = 10 }
public enum TextBreak : byte { Line, Page, Pause, Clear }

internal sealed class DeferredWord(ReadOnlyMemory<byte> block, Encoding encoding, bool unicode) : Lazy<TpWord>(() => TpWord.Read(block, encoding, unicode))
{
    // A read-only export needs every word, but never needs to keep all their trees alive together.
    internal TpWord ReadForScan() => TpWord.Read(block, encoding, unicode);
    // Literal role checks still need event names from the current game, even with a stale sidecar.
    internal IEnumerable<string> EventNames() => TpWord.ReadEventNames(block, encoding, unicode);
}

public abstract class Glyph(GlyphType type)
{
    public GlyphType Type { get; } = type;
    /// <summary>Original ordinal and byte offset inside the TpWord block; -1 for newly created glyphs.</summary>
    public int Index { get; internal set; } = -1;
    public int Offset { get; internal set; } = -1;
    public int Condition { get; set; } = -1;
}

public abstract class RealGlyph(GlyphType type) : Glyph(type)
{
    public LsbString? LinkName { get; set; }
    public int Link { get; set; } = -1;
    public uint TextSpeed { get; set; }
}

public sealed class CharacterGlyph(LsbString character) : RealGlyph(GlyphType.Character)
{
    public LsbString Character { get; set; } = character;
    public int Decorator { get; set; }
}

public sealed class DivGlyph : Glyph
{
    public DivGlyph() : base(GlyphType.Div) { }
    public byte Alignment { get; set; }
    public int PaddingLeft { get; set; }
    public int PaddingRight { get; set; }
    public byte NoHeight { get; set; }
}

public sealed class ReturnGlyph(TextBreak kind) : Glyph(GlyphType.Return)
{
    public TextBreak Kind { get; set; } = kind;
}

public sealed class IndentGlyph() : Glyph(GlyphType.Indent);
public sealed class UndentGlyph() : Glyph(GlyphType.Undent);

public sealed class EventGlyph : Glyph
{
    public EventGlyph(LsbString serializedValue) : base(GlyphType.Event)
    {
        EndBatch = serializedValue.Text.StartsWith('\x01');
        OriginalBytes = serializedValue.OriginalBytes;
        if (!EndBatch) Payload = serializedValue;
        else if (serializedValue.IsUnmodified)
            Payload = LsbString.FromBytes(serializedValue.OriginalBytes.Span[serializedValue.Encoding.GetByteCount("\x01")..], serializedValue.Encoding);
        else Payload = LsbString.FromText(serializedValue.Text[1..], serializedValue.Encoding);
    }

    /// <summary>Event text without the on-disk END prefix. END controls batching, not event dispatch type.</summary>
    public LsbString Payload { get; set; }
    public bool EndBatch { get; set; }
    public ReadOnlyMemory<byte> OriginalBytes { get; }
    public bool IsBatchBoundaryOnly => EndBatch && Payload.Text.Length == 0;
    public IReadOnlyList<string> Parameters => SplitParameters(Payload.Text);
    public string Name => GetParameter(0);
    public IReadOnlyList<string> Arguments => Parameters.Skip(1).ToArray();
    public string GetParameter(int index)
    {
        var parameters = Parameters;
        return index >= 0 && index < parameters.Count ? parameters[index] : "";
    }

    /// <summary>Delphi TStrings.SetTextStr: CRLF/CR/LF, no extra terminal item, NUL terminates the payload.</summary>
    public static IReadOnlyList<string> SplitParameters(string payload)
    {
        var parts = new List<string>();
        var p = 0;
        while (p < payload.Length && payload[p] != '\0')
        {
            var start = p;
            while (p < payload.Length && payload[p] is not ('\r' or '\n' or '\0')) p++;
            parts.Add(payload[start..p]);
            if (p < payload.Length && payload[p] == '\r') p++;
            if (p < payload.Length && payload[p] == '\n') p++;
        }
        return parts;
    }

    internal void Write(BinaryWriter writer)
    {
        var encoding = writer is LsbBinaryWriter { Unicode: true } ? LsbExtendedFormat.Utf8 : Payload.Encoding;
        var prefix = EndBatch ? encoding.GetBytes("\x01") : [];
        var bytes = Payload.GetBytes(writer);
        writer.Write((uint)(prefix.Length + bytes.Length));
        writer.Write(prefix);
        writer.Write(bytes);
    }
}

public sealed class VariableGlyph(bool isHistory = false) : Glyph(isHistory ? GlyphType.HistChar : GlyphType.Variable)
{
    public bool IsHistory => Type == GlyphType.HistChar;
    public int Decorator { get; set; }
    public uint Unknown3 { get; set; }
    public LsbString? LinkName { get; set; }
    public int Link { get; set; } = -1;
    public LiveParser? CompiledExpression { get; set; }
    public LsbString? Expression { get; set; }
}

public sealed class ImageGlyph(LsbString source) : RealGlyph(GlyphType.Image)
{
    public LsbString Source { get; set; } = source;
    public byte Alignment { get; set; }
    public LsbString? HoverSource { get; set; }
    public int MarginLeft { get; set; }
    public int MarginRight { get; set; }
    public int MarginTop { get; set; }
    public int MarginBottom { get; set; }
    public LsbString? DownSource { get; set; }
}

/// <summary>Unrecognized glyph IDs occupy one byte, following the reference reader.</summary>
public sealed class UnknownGlyph(byte id) : Glyph((GlyphType)id);

public sealed class TextDecorator
{
    public uint Count { get; set; }
    public uint Unknown2 { get; set; }
    public uint Unknown3 { get; set; }
    public uint Unknown4 { get; set; }
    public byte Unknown5 { get; set; }
    public byte Unknown6 { get; set; }
    public uint Unknown7 { get; set; }
    public required LsbString Unknown8 { get; set; }
    public required LsbString Ruby { get; set; }
    public uint Unknown10 { get; set; }
    public uint Unknown11 { get; set; }
}

public sealed record TextCondition(uint Count, LsbString Target)
{
    // <IF TARGET> names the destination message boxes (text.html), not a Calc expression.
    public bool Matches(string messageBox)
    {
        string names = Target.Text;
        if (names.Length == 0) return true;
        bool exclude = names[0] == '!';
        return EventGlyph.SplitParameters(exclude ? names[1..] : names).Contains(messageBox, StringComparer.OrdinalIgnoreCase) != exclude;
    }
}
public sealed record TextLink(uint Count, LsbString Event, LsbString Unknown3);

/// <summary>Rich text with explicit per-glyph style, speed, link and condition information.</summary>
public sealed class TpWord
{
    public bool UnicodeCharacters { get; set; }
    public int Version { get; set; } = 102;
    public List<TextDecorator> Decorators { get; } = [];
    public List<TextCondition> Conditions { get; } = [];
    public List<TextLink> Links { get; } = [];
    public List<Glyph> Glyphs { get; } = [];
    public int CharacterCount => Glyphs.Count(g => g is CharacterGlyph);

    public static TpWord Read(ReadOnlyMemory<byte> data, Encoding encoding, bool unicodeCharacters = false)
    {
        var reader = new LsbBinaryReader(data, unicodeCharacters ? LsbExtendedFormat.Utf8 : encoding, unicodeCharacters);
        var word = ReadHeader(reader);
        int count = reader.Count();
        for (var i = 0; i < count; i++)
        {
            var offset = reader.Position;
            var glyph = ReadGlyph(reader, word.Version, eventsOnly: false)!;
            glyph.Index = i;
            glyph.Offset = offset;
            word.Glyphs.Add(glyph);
        }
        reader.RequireEnd();
        if (unicodeCharacters) ValidateUnicodeCharacters(word.Glyphs);
        return word;
    }

    internal static IEnumerable<string> ReadEventNames(ReadOnlyMemory<byte> data, Encoding encoding, bool unicode)
    {
        var reader = new LsbBinaryReader(data, encoding, unicode);
        int version = ReadHeader(reader).Version, count = reader.Count();
        for (int i = 0; i < count; i++)
            if (ReadGlyph(reader, version, eventsOnly: true) is EventGlyph e && e.Name is { Length: > 0 } name) yield return name;
        reader.RequireEnd();
    }

    private static TpWord ReadHeader(LsbBinaryReader reader)
    {
        if (!reader.Take(6).Span.SequenceEqual("TpWord"u8)) throw new InvalidDataException("Missing TpWord signature.");
        var versionBytes = reader.Take(3).Span;
        if (versionBytes.ContainsAnyExceptInRange((byte)'0', (byte)'9')) throw new InvalidDataException("Invalid TpWord version.");
        var word = new TpWord { UnicodeCharacters = reader.UnicodeCharacters, Version = (versionBytes[0] - '0') * 100 + (versionBytes[1] - '0') * 10 + versionBytes[2] - '0' };
        if (word.Version > 105) throw new InvalidDataException($"Unsupported TpWord version {word.Version}.");
        var version = word.Version;
        var count = reader.Count(27);
        for (var i = 0; i < count; i++)
        {
            word.Decorators.Add(new TextDecorator
            {
                Count = reader.UInt32(), Unknown2 = reader.UInt32(), Unknown3 = reader.UInt32(), Unknown4 = reader.UInt32(),
                Unknown5 = reader.Byte(), Unknown6 = reader.Byte(), Unknown7 = version < 100 ? reader.Byte() : reader.UInt32(),
                Unknown8 = reader.String(), Ruby = reader.String(),
                Unknown10 = version >= 100 ? reader.UInt32() : 0, Unknown11 = version >= 100 ? reader.UInt32() : 0
            });
        }
        if (version >= 104)
        {
            count = reader.Count(8);
            for (var i = 0; i < count; i++) word.Conditions.Add(new(reader.UInt32(), reader.String()));
        }
        if (version >= 105)
        {
            count = reader.Count(12);
            for (var i = 0; i < count; i++) word.Links.Add(new(reader.UInt32(), reader.String(), reader.String()));
        }
        return word;
    }

    public byte[] Write() => Write(UnicodeCharacters);

    public byte[] Write(bool unicodeCharacters) => Write(unicodeCharacters, null);

    internal byte[] Write(bool unicodeCharacters, Encoding? legacyEncoding)
    {
        if (Version is < 0 or > 105) throw new InvalidDataException($"Unsupported TpWord version {Version}.");
        if (unicodeCharacters) ValidateUnicodeCharacters(Glyphs);
        using var stream = new MemoryStream();
        using var writer = new LsbBinaryWriter(stream, unicodeCharacters, legacyEncoding);
        writer.Write("TpWord"u8);
        writer.Write(Encoding.ASCII.GetBytes(Version.ToString("D3", CultureInfo.InvariantCulture)));
        writer.Write((uint)Decorators.Count);
        foreach (var d in Decorators)
        {
            writer.Write(d.Count); writer.Write(d.Unknown2); writer.Write(d.Unknown3); writer.Write(d.Unknown4);
            writer.Write(d.Unknown5); writer.Write(d.Unknown6);
            if (Version < 100) writer.Write(checked((byte)d.Unknown7)); else writer.Write(d.Unknown7);
            d.Unknown8.Write(writer); d.Ruby.Write(writer);
            if (Version >= 100) { writer.Write(d.Unknown10); writer.Write(d.Unknown11); }
        }
        if (Version >= 104)
        {
            writer.Write((uint)Conditions.Count);
            foreach (var c in Conditions) { writer.Write(c.Count); c.Target.Write(writer); }
        }
        if (Version >= 105)
        {
            writer.Write((uint)Links.Count);
            foreach (var l in Links) { writer.Write(l.Count); l.Event.Write(writer); l.Unknown3.Write(writer); }
        }
        writer.Write((uint)Glyphs.Count);
        foreach (var glyph in Glyphs) WriteGlyph(writer, glyph, Version);
        return stream.ToArray();
    }

    private static Glyph? ReadGlyph(LsbBinaryReader r, int v, bool eventsOnly)
    {
        var type = (GlyphType)r.Byte();
        if (!Enum.IsDefined(type)) return new UnknownGlyph((byte)type);
        var condition = v >= 104 ? r.Int32() : -1;
        LsbString? linkName = null;
        var link = -1;
        uint speed = 0;
        if (type is GlyphType.Character or GlyphType.Image)
        {
            if (v >= 105) link = r.Int32();
            else if (eventsOnly) r.Take(r.Count());
            else linkName = r.String();
            speed = r.UInt32();
        }
        Glyph glyph;
        switch (type)
        {
            case GlyphType.Character:
                var code = r.UInt16();
                var decorator = r.Int32();
                if (eventsOnly) return null;
                glyph = new CharacterGlyph(r.UnicodeCharacters ? LsbString.FromText(((char)code).ToString(), r.Encoding)
                    : LsbString.FromBytes(code < 256 ? [(byte)code] : [(byte)(code >> 8), (byte)code], r.Encoding))
                { Decorator = decorator };
                break;
            case GlyphType.Div:
                glyph = new DivGlyph
                {
                    Alignment = r.Byte(), PaddingLeft = v >= 105 ? r.Int32() : 0,
                    PaddingRight = v >= 105 ? r.Int32() : 0, NoHeight = v >= 105 ? r.Byte() : (byte)0
                };
                break;
            case GlyphType.Return: glyph = new ReturnGlyph((TextBreak)r.Byte()); break;
            case GlyphType.Indent: glyph = new IndentGlyph(); break;
            case GlyphType.Undent: glyph = new UndentGlyph(); break;
            case GlyphType.Event: glyph = new EventGlyph(r.String()); break;
            case GlyphType.Variable:
            case GlyphType.HistChar:
                glyph = new VariableGlyph(type == GlyphType.HistChar)
                {
                    Decorator = r.Int32(), Unknown3 = v > 100 ? r.UInt32() : 0,
                    LinkName = v is > 100 and < 105 ? r.String() : null, Link = v >= 105 ? r.Int32() : -1,
                    CompiledExpression = v < 102 ? LiveParser.Read(r) : null, Expression = v >= 102 ? r.String() : null
                };
                break;
            case GlyphType.Image:
                glyph = new ImageGlyph(r.String())
                {
                    Alignment = r.Byte(), HoverSource = v >= 103 ? r.String() : null,
                    MarginLeft = v >= 105 ? r.Int32() : 0, MarginRight = v >= 105 ? r.Int32() : 0,
                    MarginTop = v >= 105 ? r.Int32() : 0, MarginBottom = v >= 105 ? r.Int32() : 0,
                    DownSource = v >= 105 ? r.String() : null
                };
                break;
            default: throw new InvalidDataException($"Unknown glyph {type}.");
        }
        glyph.Condition = condition;
        if (glyph is RealGlyph real) { real.LinkName = linkName; real.Link = link; real.TextSpeed = speed; }
        return glyph;
    }

    private static void WriteGlyph(BinaryWriter w, Glyph glyph, int v)
    {
        w.Write((byte)glyph.Type);
        if (glyph is UnknownGlyph) return;
        if (v >= 104) w.Write(glyph.Condition);
        if (glyph is RealGlyph real)
        {
            if (v < 105) WriteString(w, real.LinkName); else w.Write(real.Link);
            w.Write(real.TextSpeed);
        }
        switch (glyph)
        {
            case CharacterGlyph c:
                if (w is LsbBinaryWriter { Unicode: true }) w.Write((ushort)c.Character.Text[0]);
                else
                {
                    var bytes = c.Character.GetBytes(w);
                    if (bytes.Length is < 1 or > 2) throw new InvalidDataException("A legacy TWdChar must encode to one or two bytes.");
                    w.Write(bytes.Length == 1 ? (ushort)bytes[0] : (ushort)((bytes[0] << 8) | bytes[1]));
                }
                w.Write(c.Decorator);
                break;
            case DivGlyph d:
                w.Write(d.Alignment);
                if (v >= 105) { w.Write(d.PaddingLeft); w.Write(d.PaddingRight); w.Write(d.NoHeight); }
                break;
            case ReturnGlyph r: w.Write((byte)r.Kind); break;
            case EventGlyph e: e.Write(w); break;
            case VariableGlyph variable:
                w.Write(variable.Decorator);
                if (v > 100) w.Write(variable.Unknown3);
                if (v is > 100 and < 105) WriteString(w, variable.LinkName);
                if (v >= 105) w.Write(variable.Link);
                if (v < 102) (variable.CompiledExpression ?? throw new InvalidDataException("Missing variable expression.")).Write(w);
                else WriteString(w, variable.Expression);
                break;
            case ImageGlyph image:
                image.Source.Write(w); w.Write(image.Alignment);
                if (v >= 103) WriteString(w, image.HoverSource);
                if (v >= 105)
                {
                    w.Write(image.MarginLeft); w.Write(image.MarginRight); w.Write(image.MarginTop); w.Write(image.MarginBottom);
                    WriteString(w, image.DownSource);
                }
                break;
        }
    }

    private static void WriteString(BinaryWriter writer, LsbString? value)
    {
        if (value is null) writer.Write(0U); else value.Write(writer);
    }

    private static void ValidateUnicodeCharacters(IReadOnlyList<Glyph> glyphs)
    {
        CharacterGlyph? pendingHigh = null;
        foreach (var glyph in glyphs)
        {
            if (glyph is not CharacterGlyph character)
            {
                if (pendingHigh is not null) throw new InvalidDataException("A UTF-16 surrogate pair must occupy consecutive TWdChar glyphs.");
                continue;
            }
            if (character.Character.Text.Length != 1) throw new InvalidDataException("A Unicode TWdChar must contain exactly one UTF-16 code unit.");
            var unit = character.Character.Text[0];
            if ((pendingHigh is not null) != char.IsLowSurrogate(unit)) throw new InvalidDataException("Unpaired UTF-16 surrogate in TWdChar sequence.");
            if (pendingHigh is { } high && (high.Decorator != character.Decorator || high.Link != character.Link
                || high.LinkName?.Text != character.LinkName?.Text || high.Condition != character.Condition || high.TextSpeed != character.TextSpeed))
                throw new InvalidDataException("A UTF-16 surrogate pair must use the same style on both glyphs.");
            pendingHigh = char.IsHighSurrogate(unit) ? character : null;
        }
        if (pendingHigh is not null) throw new InvalidDataException("Unpaired UTF-16 high surrogate at end of TpWord.");
    }
}
