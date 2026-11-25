using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Formats.SaveDat;

/// <summary>Native Status103 and game snapshot v138/v200/v202 codecs.</summary>
public static class SaveDataCodec
{
    /// <summary>Creates schema-complete v200 records with empty collections and zero/default fields.</summary>
    public static SaveRecord CreateGame() => new SaveStreamReader(default, new(), create: true).ReadGame();
    public static SaveRecord CreateStatus() => new SaveStreamReader(default, new(), create: true).ReadStatus();
    public static SaveRecord CreateComponent(byte type, int version = 200, bool tagged = true) =>
        new SaveStreamReader(default, new(), create: true).NewComponent(type, version, tagged);
    public static SaveRecord CreateFrame() => new SaveStreamReader(default, new(), create: true).NewFrame();
    public static SaveRecord CreateHistory(int version = 200) => new SaveStreamReader(default, new(), create: true).NewHistory(version);
    public static SaveRecord ReadStatus(ReadOnlyMemory<byte> data, SaveReadOptions? options = null) =>
        new SaveStreamReader(data, options ?? new()).ReadStatus();

    public static SaveRecord ReadGame(ReadOnlyMemory<byte> data, SaveReadOptions? options = null) =>
        new SaveStreamReader(data, options ?? new()).ReadGame();

    public static SaveRecord ReadCommandState(ReadOnlyMemory<byte> data, SaveCommandKind kind, SaveReadOptions? options = null)
    {
        var reader = new SaveStreamReader(data, options ?? new());
        var state = reader.CommandState(kind);
        reader.End();
        return state;
    }

    public static byte[] Write(SaveRecord record)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        WriteRecord(writer, record, 0);
        return stream.ToArray();
    }

    private static void WriteRecord(BinaryWriter writer, SaveRecord record, int depth)
    {
        if (depth > 256) throw new InvalidDataException("Save record nesting is too deep or cyclic.");
        foreach (var field in record.Fields)
        {
            switch (field.Storage)
            {
                case SaveStorage.Byte: writer.Write((byte)field.Value); break;
                case SaveStorage.Int32: writer.Write((int)field.Value); break;
                case SaveStorage.Extended80: writer.Write(((Extended80)field.Value).RawBytes.Span); break;
                case SaveStorage.String: ((LsbString)field.Value).Write(writer); break;
                case SaveStorage.FixedBytes:
                    var bytes = (byte[])field.Value;
                    if (bytes.Length != field.FixedLength)
                        throw new InvalidDataException($"Field {field.Name} must contain {field.FixedLength} bytes.");
                    writer.Write(bytes);
                    break;
                case SaveStorage.CountedBytes:
                    var counted = (byte[])field.Value;
                    writer.Write(counted.Length);
                    writer.Write(counted);
                    break;
                case SaveStorage.Record: WriteRecord(writer, (SaveRecord)field.Value, depth + 1); break;
                case SaveStorage.Records:
                    var records = (List<SaveRecord>)field.Value;
                    writer.Write(records.Count);
                    foreach (var child in records) WriteRecord(writer, child, depth + 1);
                    break;
                case SaveStorage.SizedRecord:
                    using (var buffer = new MemoryStream())
                    {
                        using var nested = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
                        WriteRecord(nested, (SaveRecord)field.Value, depth + 1);
                        writer.Write(checked((int)buffer.Length));
                        writer.Write(buffer.GetBuffer(), 0, (int)buffer.Length);
                    }
                    break;
                case SaveStorage.Parser: ((LiveParser)field.Value).Write(writer); break;
                default: throw new InvalidDataException($"Unknown save storage {field.Storage}.");
            }
        }
    }
}

internal sealed partial class SaveStreamReader(ReadOnlyMemory<byte> data, SaveReadOptions options, bool create = false)
{
    private int position;
    private int version;
    private int depth;

    private ReadOnlyMemory<byte> Take(int count)
    {
        if (count < 0 || count > data.Length - position)
            throw new InvalidDataException($"Truncated save at 0x{position:X}: need {count} bytes.");
        var result = data.Slice(position, count);
        position += count;
        return result;
    }

    private int Count(int minimumSize = 1)
    {
        var count = BinaryPrimitives.ReadInt32LittleEndian(Take(4).Span);
        if (count < 0 || count > 1_000_000 || count > (data.Length - position) / minimumSize)
            throw new InvalidDataException($"Invalid save count {count} at 0x{position - 4:X}.");
        return count;
    }

    private SaveRecord Build(string kind, Action<SaveRecord> read)
    {
        if (++depth > options.MaximumDepth) throw new InvalidDataException("Save nesting limit exceeded.");
        var record = new SaveRecord(kind) { Offset = position };
        read(record);
        record.Length = position - record.Offset;
        depth--;
        return record;
    }

    private static void Add(SaveRecord record, string name, SaveStorage storage, object value, int length = 0) =>
        record.Fields.Add(new SaveField(name, storage, value, length));

    private int I(SaveRecord r, string name)
    {
        var value = create ? name == "Version" ? r.Kind == "Game" ? 200 : 100 : 0 : BinaryPrimitives.ReadInt32LittleEndian(Take(4).Span);
        Add(r, name, SaveStorage.Int32, value);
        return value;
    }

    private byte B(SaveRecord r, string name)
    {
        var value = create ? (byte)0 : Take(1).Span[0];
        Add(r, name, SaveStorage.Byte, value);
        return value;
    }

    private LsbString S(SaveRecord r, string name)
    {
        var value = create ? LsbString.FromText("", options.Encoding) : LsbString.FromSaveBytes(Take(Count()).Span, options.Encoding);
        Add(r, name, SaveStorage.String, value);
        return value;
    }

    private void X(SaveRecord r, string name, int count) => Add(r, name, SaveStorage.FixedBytes, create ? new byte[count] : Take(count).ToArray(), count);
    private void Blob(SaveRecord r, string name) => Add(r, name, SaveStorage.CountedBytes, create ? Array.Empty<byte>() : Take(Count()).ToArray());
    private void E(SaveRecord r, string name) => Add(r, name, SaveStorage.Extended80, create ? Extended80.FromDouble(0) : new Extended80(Take(10).Span));
    private static void R(SaveRecord r, string name, SaveRecord child) => Add(r, name, SaveStorage.Record, child);

    private List<SaveRecord> List(SaveRecord r, string name, Func<SaveRecord> read, int minimumSize = 1)
    {
        var count = create ? 0 : Count(minimumSize);
        var list = new List<SaveRecord>();
        for (var i = 0; i < count; i++) list.Add(read());
        Add(r, name, SaveStorage.Records, list);
        return list;
    }

    private void Strings(SaveRecord r, string name) => List(r, name, () => Build("String", x => S(x, "Value")), 4);
    private void Ints(SaveRecord r, string name) => List(r, name, () => Build("Int32", x => I(x, "Value")), 4);

    // The pattern is deliberately a wire schema: no field is silently skipped.
    private void Fields(SaveRecord r, string pattern, string names)
    {
        var labels = names.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (labels.Length != pattern.Length) throw new InvalidOperationException("Invalid save schema.");
        for (var i = 0; i < pattern.Length; i++)
            switch (pattern[i])
            {
                case 'i': I(r, labels[i]); break;
                case 'b': B(r, labels[i]); break;
                case 's': S(r, labels[i]); break;
                case 'e': E(r, labels[i]); break;
                default: throw new InvalidOperationException("Invalid save schema field.");
            }
    }

    private void Magic(SaveRecord r, string name, ReadOnlySpan<byte> expected)
    {
        var actual = create ? expected.ToArray().AsMemory() : Take(expected.Length);
        if (!actual.Span.SequenceEqual(expected)) throw new InvalidDataException($"Missing {name} at 0x{position - expected.Length:X}.");
        Add(r, name, SaveStorage.FixedBytes, actual.ToArray(), expected.Length);
    }

    internal void End()
    {
        if (position != data.Length) throw new InvalidDataException($"Unconsumed save bytes at 0x{position:X} of 0x{data.Length:X}.");
    }

    internal SaveRecord NewFrame() => Stack();
    internal SaveRecord NewHistory(int targetVersion) { version = targetVersion; return History(); }

    internal SaveRecord ReadStatus()
    {
        var result = Build("Status", r =>
        {
            Magic(r, "Signature", "Status103"u8);
            Variables(r);
            List(r, "ReadMarks", () => Build("ReadMarks", x =>
            {
                S(x, "Script");
                var count = Count(8);
                // Both arrays share one count and are stored column-major.
                Add(x, "Count", SaveStorage.Int32, count);
                X(x, "CommandIndices", checked(count * 4));
                X(x, "PageIndices", checked(count * 4));
            }));
            Fields(r, "siis", "ReadScript ReadCommand ReadPage ReadMessageBox");
            B(r, "MediaStatusFlag");
            R(r, "Database", Database(status: true));
        });
        End();
        return result;
    }

    internal SaveRecord ReadGame()
    {
        var result = Build("Game", r =>
        {
            version = I(r, "Version");
            if (version is not (138 or 200 or 202))
                throw new NotSupportedException($"Native game snapshot version {version} is not verified (supported: 138, 200, 202).");
            Fields(r, "ssi", "Caption AfterLoadScript AfterLoadLabel");
            R(r, "Scene", Scene());
            List(r, "Histories", History);
            R(r, "Project", Project());
            Variables(r);
            Fields(r, "issis", "HistoryMaxCount SystemString_41C SaveCaption SystemInt_428 SystemString_424");
            if (version >= 139) List(r, "VariableStack", () => Build("PushedVariables", x =>
            {
                List(x, "Variables", () => Build("PushedVariable", variable =>
                {
                    // PushVar buffers are concatenated directly, without a byte-length prefix.
                    var type = I(variable, "Type");
                    if (type is < 1 or > 4) throw new InvalidDataException($"Unknown pushed variable type {type}.");
                    S(variable, "Name");
                    R(variable, "Value", Parameter((byte)type));
                }));
            }), 4);
            R(r, "Database", Database(status: false));
        });
        End();
        return result;
    }

    private void Variables(SaveRecord r) => List(r, "Variables", () => Build("Variable", x =>
    {
        var type = B(x, "Type");
        S(x, "Name");
        R(x, "Value", Parameter(type));
        Fields(x, "bbib", "Persistent Flag24 CallDepth Local");
    }));

    private SaveRecord Parameter(byte type) => Build("Parameter", r =>
    {
        Ints(r, "Dimensions");
        switch (type & 0x7f)
        {
            case 0: Fields(r, "ssbi", "Expression TargetName Flag Index"); break;
            case 1: Ints(r, "Elements"); break;
            case 2: List(r, "Elements", () => Build("Extended80", x => E(x, "Value")), 10); break;
            case 3: List(r, "Elements", () => Build("Boolean", x => B(x, "Value"))); break;
            case 4: Strings(r, "Elements"); break;
            default: throw new InvalidDataException($"Unknown saved parameter type {type}.");
        }
    });

    private SaveRecord Database(bool status) => Build("Database", r =>
    {
        if (I(r, "Version") != 100) throw new NotSupportedException("Unknown native database version.");
        List(r, "Tables", () => Build("Table", table =>
        {
            if (B(table, "Type") != 0) throw new NotSupportedException("Unknown native database table type.");
            Fields(table, "sb", "Name Persistent");
            var columns = List(table, "Columns", () => Build("Column", c => Fields(c, "isb", "Width Name Type")), 9);
            foreach (var column in columns)
                if (column.Get<int>("Width") < 0) throw new InvalidDataException("Negative database field width.");
            List(table, "Rows", () => Build("Row", row =>
            {
                for (var i = 0; i < columns.Count; i++)
                    X(row, i.ToString(CultureInfo.InvariantCulture), columns[i].Get<int>("Width"));
            }));
            I(table, "SelectedRow");
        }));
        if (!status) S(r, "SelectedTable");
    });

    private SaveRecord Project() => Build("Project", r =>
    {
        Fields(r, "sibbis", "Script PC Flag18 Suspended Flag28 Sender");
        Strings(r, "Parameters");
        R(r, "BaseFrame", Stack());
        List(r, "Frames", Stack);
        I(r, "WaitMode");
        if (r.Get<byte>("Suspended") != 0 && r.Text("Script").Length != 0)
        {
            var resolver = options.ResolveCommand ?? throw new InvalidDataException(
                "The active command snapshot has no opcode tag; supply SaveReadOptions.ResolveCommand for Script/PC.");
            R(r, "CommandState", CommandState(resolver(r.Text("Script"), r.Get<int>("PC"))));
        }
    });

    private SaveRecord Stack() => Build("Frame", r =>
    {
        Fields(r, "sibbi", "Script PC Suspended Flag1C Flag10");
        Strings(r, "Parameters");
        S(r, "Sender");
        Blob(r, "CommandStateBytes");
        var type = B(r, "ResultType");
        if (type != 0) R(r, "Result", Parameter(type));
    });

    internal SaveRecord CommandState(SaveCommandKind kind) => Build(kind.ToString(), r =>
    {
        if (kind == SaveCommandKind.None) return;
        Magic(r, "Signature", "live100"u8);
        switch (kind)
        {
            case SaveCommandKind.Wait: Fields(r, "iib", "StartTime Duration StopEvent"); break;
            case SaveCommandKind.Flip: Fields(r, "bb", "Flag0 Flag1"); break;
            case SaveCommandKind.MovieStop:
            case SaveCommandKind.TextIns: Fields(r, "sbb", "Component Flag0 Flag1"); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    });
}
