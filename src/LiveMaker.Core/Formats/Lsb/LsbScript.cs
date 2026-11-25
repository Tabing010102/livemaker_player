using System.Text;

namespace LiveMaker.Core.Formats.Lsb;

public sealed record LabelReference(LsbString Page, uint Label);
public sealed record ComponentParameter(PropertyType Property, LiveParser Expression);

public sealed class LsbCommand
{
    public required CommandType Type { get; init; }
    public int Index { get; internal set; } = -1;
    public int Offset { get; internal set; } = -1;
    public uint Indent { get; set; }
    public byte Mute { get; set; }
    public byte NotUpdate { get; set; }
    public uint LineNumber { get; set; }
    /// <summary>Named fields: LsbString, LiveParser, List&lt;LiveParser&gt;, LabelReference, TpWord, byte or uint.</summary>
    public Dictionary<string, object> Arguments { get { if (Type == CommandType.TextIns) _ = Text; return Fields; } }
    internal Dictionary<string, object> Fields { get; } = new(StringComparer.Ordinal);
    public List<ComponentParameter> Components { get; } = [];

    public T Get<T>(string name) => (Type == CommandType.TextIns && name == "Text" ? Text : Fields.GetValueOrDefault(name)) is T typed
        ? typed : throw new InvalidDataException($"{Type} has no {typeof(T).Name} argument '{name}'.");

    public TpWord? Text
    {
        get
        {
            var value = Fields.GetValueOrDefault("Text");
            if (value is Lazy<TpWord> deferred) Fields["Text"] = value = deferred.Value;
            return value as TpWord;
        }
    }

    public IEnumerable<LiveParser> Expressions()
    {
        foreach (var component in Components) yield return component.Expression;
        foreach (var value in Fields.Values)
        {
            if (value is LiveParser parser) yield return parser;
            else if (value is List<LiveParser> parsers)
            {
                foreach (var item in parsers) yield return item;
            }
            else if (value is TpWord text)
            {
                foreach (var variable in text.Glyphs.OfType<VariableGlyph>())
                    if (variable.CompiledExpression is { } compiled) yield return compiled;
            }
        }
    }
}

public sealed class LsbScript
{
    public LsbFileFormat Format { get; set; }
    public uint Version { get; set; } = 117;
    /// <summary>Native page return-value type. New pages default to TParamInt; loaded bytes are preserved.</summary>
    public byte ParamType { get; set; } = 1;
    public uint ParameterStreamSize { get; set; }
    /// <summary>Raw little-bit-order property masks; bit zero is PR_NAME (property ID one).</summary>
    public List<byte[]> CommandParameterMasks { get; } = [];
    public List<LsbCommand> Commands { get; } = [];

    public IEnumerable<PropertyType> ComponentProperties(CommandType type)
    {
        if ((int)type >= CommandParameterMasks.Count) throw new InvalidDataException($"No property mask for {type}.");
        var bytes = CommandParameterMasks[(int)type];
        for (var bit = 0; bit < bytes.Length * 8; bit++)
            if ((bytes[bit / 8] & (1 << (bit % 8))) != 0) yield return (PropertyType)(bit + 1);
    }

    public static LsbScript Read(ReadOnlyMemory<byte> data, Encoding encoding) => Read(data, encoding, deferText: false);

    internal static LsbScript Read(ReadOnlyMemory<byte> data, Encoding encoding, bool deferText)
    {
        var unicode = data.Span.StartsWith(LsbExtendedFormat.Magic);
        var reader = new LsbBinaryReader(data, unicode ? LsbExtendedFormat.Utf8 : encoding, unicode);
        if (unicode) reader.Take(4);
        var script = new LsbScript { Format = unicode ? LsbFileFormat.Utf8 : LsbFileFormat.Legacy, Version = reader.UInt32(), ParamType = reader.Byte() };
        ValidateVersion(script.Version);
        var commandTypes = reader.Count();
        script.ParameterStreamSize = reader.UInt32();
        if (script.ParameterStreamSize > int.MaxValue || (long)commandTypes * script.ParameterStreamSize > reader.Remaining)
            throw new InvalidDataException("Invalid LSB parameter mask dimensions.");
        for (var i = 0; i < commandTypes; i++) script.CommandParameterMasks.Add(reader.Take((int)script.ParameterStreamSize).ToArray());
        var count = reader.Count(11);
        for (var i = 0; i < count; i++)
        {
            var offset = reader.Position;
            var command = new LsbCommand
            {
                Type = (CommandType)reader.Byte(), Index = i, Offset = offset,
                Indent = reader.UInt32(), Mute = reader.Byte(), NotUpdate = reader.Byte(), LineNumber = reader.UInt32()
            };
            try
            {
                foreach (var field in CommandSchema.Fields(command.Type, script.Version))
                {
                    if (field.Kind == FieldKind.Components)
                    {
                        foreach (var property in script.ComponentProperties(command.Type)) command.Components.Add(new(property, LiveParser.Read(reader)));
                    }
                    else command.Fields.Add(field.Name, ReadField(reader, field, deferText));
                }
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"Command {i}, line {command.LineNumber}, {command.Type}, byte {offset}: {ex.Message}", ex);
            }
            script.Commands.Add(command);
        }
        reader.RequireEnd();
        return script;
    }

    public byte[] Write()
    {
        // Deferred page translations can promote a runtime script to UTF-8 on first use.
        foreach (var command in Commands) if (command.Type == CommandType.TextIns) _ = command.Text;
        return Write(Format);
    }

    public byte[] Write(LsbFileFormat format) => Write(format, null);

    /// <summary>Explicitly transcodes source-compiled strings and TWdChar to a native game encoding.</summary>
    public byte[] Write(LsbFileFormat format, Encoding? legacyEncoding)
    {
        if (!Enum.IsDefined(format)) throw new ArgumentOutOfRangeException(nameof(format));
        ValidateVersion(Version);
        using var stream = new MemoryStream();
        if (format == LsbFileFormat.Utf8 && legacyEncoding is not null) throw new ArgumentException("Legacy encoding applies only to native LSB output.", nameof(legacyEncoding));
        using var writer = new LsbBinaryWriter(stream, format == LsbFileFormat.Utf8, legacyEncoding);
        if (writer.Unicode) writer.Write(LsbExtendedFormat.Magic);
        writer.Write(Version); writer.Write(ParamType); writer.Write((uint)CommandParameterMasks.Count); writer.Write(ParameterStreamSize);
        foreach (var mask in CommandParameterMasks)
        {
            if (mask.Length != ParameterStreamSize) throw new InvalidDataException("Inconsistent parameter mask width.");
            writer.Write(mask);
        }
        writer.Write((uint)Commands.Count);
        foreach (var command in Commands)
        {
            writer.Write((byte)command.Type); writer.Write(command.Indent); writer.Write(command.Mute);
            writer.Write(command.NotUpdate); writer.Write(command.LineNumber);
            foreach (var field in CommandSchema.Fields(command.Type, Version))
            {
                if (field.Kind == FieldKind.Components)
                {
                    var properties = ComponentProperties(command.Type).ToArray();
                    if (!properties.SequenceEqual(command.Components.Select(c => c.Property)))
                        throw new InvalidDataException($"{command.Type} component properties do not match the header mask.");
                    foreach (var component in command.Components) component.Expression.Write(writer);
                }
                else WriteField(writer, field, command.Arguments[field.Name]);
            }
        }
        return stream.ToArray();
    }

    internal static void ValidateVersion(uint version)
    {
        if (version is < 103 or > 117) throw new InvalidDataException($"Unsupported LSB/LPB version {version} (supported: 103–117).");
    }

    private static object ReadField(LsbBinaryReader r, CommandField field, bool deferText)
    {
        switch (field.Kind)
        {
            case FieldKind.String: return r.String();
            case FieldKind.Byte: return r.Byte();
            case FieldKind.UInt32: return r.UInt32();
            case FieldKind.Label: return new LabelReference(r.String(), r.UInt32());
            case FieldKind.Expression: return LiveParser.Read(r);
            case FieldKind.Text:
                var block = r.Take(r.Count());
                // 102+ stores variable-glyph expressions as text: there are no embedded LiveParsers
                // for command/literal scanners to visit before the TextIns actually executes.
                if (deferText && block.Length >= 9 && block.Span[..8].SequenceEqual("TpWord10"u8) && block.Span[8] is >= (byte)'2' and <= (byte)'5')
                    return DeferredWord(block, r.Encoding, r.UnicodeCharacters);
                return TpWord.Read(block, r.Encoding, r.UnicodeCharacters);
            case FieldKind.Expressions:
            case FieldKind.Pair:
                var count = field.Kind == FieldKind.Pair ? 2 : r.Count(4);
                var list = new List<LiveParser>();
                for (var i = 0; i < count; i++) list.Add(LiveParser.Read(r));
                return list;
            default: throw new InvalidDataException($"Unsupported field {field}.");
        }
    }

    private static Lazy<TpWord> DeferredWord(ReadOnlyMemory<byte> block, Encoding encoding, bool unicodeCharacters) =>
        new(() => TpWord.Read(block, encoding, unicodeCharacters));

    private static void WriteField(BinaryWriter w, CommandField field, object value)
    {
        switch (field.Kind)
        {
            case FieldKind.String: ((LsbString)value).Write(w); break;
            case FieldKind.Byte: w.Write((byte)value); break;
            case FieldKind.UInt32: w.Write((uint)value); break;
            case FieldKind.Label:
                var label = (LabelReference)value; label.Page.Write(w); w.Write(label.Label); break;
            case FieldKind.Expression: ((LiveParser)value).Write(w); break;
            case FieldKind.Text:
                var bytes = ((TpWord)value).Write(w is LsbBinaryWriter { Unicode: true }, (w as LsbBinaryWriter)?.LegacyEncoding); w.Write((uint)bytes.Length); w.Write(bytes); break;
            case FieldKind.Expressions:
            case FieldKind.Pair:
                var list = (List<LiveParser>)value;
                if (field.Kind == FieldKind.Expressions) w.Write((uint)list.Count);
                else if (list.Count != 2) throw new InvalidDataException("Flip.Param requires two expressions.");
                foreach (var item in list) item.Write(w);
                break;
        }
    }
}
