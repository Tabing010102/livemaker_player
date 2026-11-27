using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using LiveMaker.Core.Db;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Vm;

/// <summary>Native wire mapping shared by slot and status persistence.</summary>
internal sealed class NativeSaveMapper(Encoding encoding)
{
    // Unicode is retained in the companion entry; native strings use the game's legacy encoding.
    private readonly Encoding legacy = Encoding.GetEncoding(encoding.CodePage, EncoderFallback.ReplacementFallback, DecoderFallback.ExceptionFallback);
    internal LsbString String(string value) => LsbString.FromSaveText(value, legacy);
    internal SaveRecord Record(string kind, params SaveField[] fields) { var r = new SaveRecord(kind); r.Fields.AddRange(fields); return r; }
    internal SaveField S(string name, string value) => new(name, SaveStorage.String, String(value));
    internal static SaveField I(string name, int value) => new(name, SaveStorage.Int32, value);
    internal static SaveField B(string name, bool value) => new(name, SaveStorage.Byte, (byte)(value ? 1 : 0));
    internal static SaveField R(string name, SaveRecord value) => new(name, SaveStorage.Record, value);
    internal static SaveField L(string name, IEnumerable<SaveRecord> value) => new(name, SaveStorage.Records, value.ToList());
    internal SaveRecord Strings(IEnumerable<string> values) => Record("Strings", L("Items", values.Select(s => Record("String", S("Value", s)))));
    internal List<SaveRecord> StringList(IEnumerable<string> values) => Strings(values).Records("Items");
    internal List<SaveRecord> IntList(IEnumerable<int> values) => values.Select(i => Record("Int32", I("Value", i))).ToList();
    internal void Set(SaveRecord r, string name, LmValue value)
    {
        var field = r.Fields.FirstOrDefault(f => f.Name == name);
        if (field is null) return;
        field.Value = field.Storage switch
        {
            SaveStorage.String => field.Value is LsbString old && NativeStringBytes.SameValue(old.Text, value.AsString()) ? old : String(value.AsString()),
            SaveStorage.Byte => (byte)(value.AsBool() ? 1 : 0), SaveStorage.Int32 => value.AsInt(),
            SaveStorage.Extended80 => Extended80.FromDouble(value.AsFloat()), _ => field.Value
        };
    }
    internal static LmValue Value(SaveField f) => f.Storage switch
    {
        SaveStorage.String => ((LsbString)f.Value).Text, SaveStorage.Byte => (byte)f.Value != 0,
        SaveStorage.Extended80 => ((Extended80)f.Value).Value, _ => (int)f.Value
    };
    internal SaveRecord Parameter(LmVariable variable) => Record("Parameter", L("Dimensions", IntList(variable.IsArray ? variable.Dimensions : [])),
        L("Elements", variable.Values.Select(v => Record("Value", Scalar("Value", v)))));
    internal SaveField Scalar(string name, LmValue value) => value.Type switch
    {
        OperandType.String => S(name, value.AsString()), OperandType.Float => new(name, SaveStorage.Extended80, Extended80.FromDouble(value.AsFloat())),
        OperandType.Boolean => B(name, value.AsBool()), _ => I(name, value.AsInt())
    };
    internal SaveRecord Variable(VariableEntry entry) => Record("Variable", new("Type", SaveStorage.Byte, (byte)entry.Variable.Type),
        S("Name", entry.Name), R("Value", Parameter(entry.Variable)), B("Persistent", entry.Scope == VariableScope.Status), B("Flag24", false),
        I("CallDepth", entry.OwnerDepth), B("Local", entry.Scope == VariableScope.Local));
    internal VariableEntry? ReadVariable(SaveRecord r)
    {
        var type = (OperandType)(r.Get<byte>("Type") & 0x7f);
        if (type == OperandType.Variable) return null; // Preserve unresolved native references in the template.
        var parameter = r.Record("Value");
        var values = parameter.Records("Elements").Select(e => Value(e["Value"])).ToArray();
        var variable = new LmVariable(type);
        var dimensions = parameter.Records("Dimensions").Select(d => d.Get<int>("Value")).ToArray();
        if (dimensions.Length > 0 || values.Length != 1) variable.Resize(dimensions.Length == 0 ? [values.Length] : dimensions);
        if (variable.Count != values.Length) throw new InvalidDataException("Saved variable dimensions do not match its elements.");
        for (var i = 0; i < values.Length; i++) variable.Set(values[i], i);
        var depth = r.Get<int>("CallDepth");
        var scope = r.Get<byte>("Persistent") != 0 ? VariableScope.Status : r.Get<byte>("Local") != 0 ? VariableScope.Local : depth >= 0 ? VariableScope.AutoDestroy : VariableScope.Global;
        return new(r.Text("Name"), variable, scope, depth);
    }
    internal SaveRecord Database(MemoryDatabase database, bool status, SaveRecord? template = null)
        => Database(database.Tables.Where(t => t.IsStatus == status), status ? null : database.Active?.Name ?? "", template);
    internal SaveRecord Database(IEnumerable<MemoryTable> tables, string? selected, SaveRecord? template)
    {
        var result = Record("Database", I("Version", 100), L("Tables", tables
            .Select(t => Table(t, template?.Records("Tables").FirstOrDefault(r => r.Text("Name") == t.Name)))));
        if (selected is not null) result.Fields.Add(S("SelectedTable", selected));
        return result;
    }
    private SaveRecord Table(MemoryTable table, SaveRecord? original)
    {
        var sameSchema = original is not null && original.Records("Columns").Count == table.Fields.Count && original.Records("Columns")
            .Select((c, i) => c.Text("Name") == table.Fields[i].Name && c.Get<byte>("Type") == (byte)table.Fields[i].Type
                && (table.Fields[i].Type != OperandType.String || c.Get<int>("Width") == table.Fields[i].ByteLength + 1)).All(b => b);
        var widths = sameSchema ? original!.Records("Columns").Select(c => c.Get<int>("Width")).ToArray()
            : table.Fields.Select(f => f.Type switch { OperandType.Integer => 4, OperandType.Float => 10, OperandType.Boolean => 1, _ => f.ByteLength + 1 }).ToArray();
        var previous = sameSchema ? ReadDatabase(Record("Database", L("Tables", [original!]))).Single() : null;
        var result = Record("Table", new("Type", SaveStorage.Byte, (byte)0), S("Name", table.Name), B("Persistent", table.IsStatus),
            L("Columns", table.Fields.Select((f, i) => Record("Column", I("Width", widths[i]), S("Name", f.Name), new("Type", SaveStorage.Byte, (byte)f.Type)))),
            L("Rows", table.Records.Select((row, rowIndex) => Record("Row", row.Select((value, i) =>
            {
                if (previous is not null && rowIndex < previous.Records.Count && SameScalar(value, previous.Records[rowIndex][i]))
                {
                    var old = original!.Records("Rows")[rowIndex].Fields[i];
                    return new SaveField(old.Name, old.Storage, ((byte[])old.Value).ToArray(), old.FixedLength);
                }
                var bytes = new byte[widths[i]];
                switch (table.Fields[i].Type)
                {
                    case OperandType.Integer: BinaryPrimitives.WriteInt32LittleEndian(bytes, value.AsInt()); break;
                    case OperandType.Float when bytes.Length == 8: BinaryPrimitives.WriteDoubleLittleEndian(bytes, value.AsFloat()); break;
                    case OperandType.Float: Extended80.FromDouble(value.AsFloat()).RawBytes.Span.CopyTo(bytes); break;
                    case OperandType.Boolean: bytes[0] = (byte)(value.AsBool() ? 1 : 0); break;
                    default:
                        var text = value.AsString();
                        var encoded = NativeStringBytes.Original(text, legacy) ?? legacy.GetBytes(text);
                        encoded.AsSpan(0, Math.Min(Math.Max(0, bytes.Length - 1), encoded.Length)).CopyTo(bytes); break;
                }
                return new SaveField(i.ToString(CultureInfo.InvariantCulture), SaveStorage.FixedBytes, bytes, bytes.Length);
            }).ToArray()))), I("SelectedRow", table.RecordNumber));
        if (sameSchema)
        {
            result["Columns"].Value = original!.Records("Columns").Select(Clone).ToList();
            result["Name"].Value = original["Name"].Value;
            result["Persistent"].Value = original["Persistent"].Value;
        }
        return result;
    }
    internal static bool SameScalar(LmValue a, LmValue b) => a.Equals(b) && (a.Type != OperandType.String || NativeStringBytes.SameValue(a.AsString(), b.AsString()));
    internal IEnumerable<MemoryTable> ReadDatabase(SaveRecord database)
    {
        foreach (var r in database.Records("Tables"))
        {
            var table = new MemoryTable(r.Text("Name"), r.Get<byte>("Persistent") != 0) { RecordNumber = r.Get<int>("SelectedRow") };
            foreach (var c in r.Records("Columns")) table.Fields.Add(new(c.Text("Name"), (OperandType)c.Get<byte>("Type"),
                c.Get<int>("Width") - (c.Get<byte>("Type") == (byte)OperandType.String ? 1 : 0)));
            foreach (var row in r.Records("Rows"))
            {
                table.Records.Add(row.Fields.Select((f, i) =>
                {
                    var bytes = (byte[])f.Value;
                    return table.Fields[i].Type switch
                    {
                        OperandType.Integer when bytes.Length >= 4 => LmValue.From(BinaryPrimitives.ReadInt32LittleEndian(bytes)),
                        OperandType.Float when bytes.Length == 10 => LmValue.From(new Extended80(bytes).Value),
                        OperandType.Float when bytes.Length == 8 => LmValue.From(BinaryPrimitives.ReadDoubleLittleEndian(bytes)),
                        OperandType.Boolean when bytes.Length > 0 => LmValue.From(bytes[0] != 0),
                        OperandType.String => LmValue.From(NativeStringBytes.Decode(bytes.AsSpan(0, Array.IndexOf(bytes, (byte)0) is var end && end >= 0 ? end : bytes.Length), legacy)),
                        _ => throw new InvalidDataException("Unsupported saved DB cell width.")
                    };
                }).ToArray());
            }
            yield return table;
        }
    }
    internal static SaveRecord Clone(SaveRecord r)
    {
        var result = new SaveRecord(r.Kind);
        foreach (var f in r.Fields)
            result.Fields.Add(new(f.Name, f.Storage, f.Value switch
            {
                SaveRecord child => Clone(child), List<SaveRecord> list => list.Select(Clone).ToList(), byte[] bytes => bytes.ToArray(), _ => f.Value
            }, f.FixedLength));
        return result;
    }
    internal static SaveRecord CopyFields(SaveRecord source)
    {
        var result = new SaveRecord(source.Kind);
        foreach (var f in source.Fields) result.Fields.Add(new(f.Name, f.Storage, f.Value, f.FixedLength));
        return result;
    }
    // Native component data is mutable, but children are always rebuilt recursively. Deep
    // cloning the old subtree at every ancestor made large nested scenes quadratic to freeze.
    internal static SaveRecord CloneComponent(SaveRecord source)
    {
        var shell = CopyFields(source);
        if (shell.Fields.FirstOrDefault(f => f.Name == "Children") is { } children) children.Value = new List<SaveRecord>();
        return Clone(shell);
    }
    internal static IEnumerable<SaveField> StringFields(SaveRecord r)
    {
        foreach (var f in r.Fields)
        {
            if (f.Storage == SaveStorage.String) yield return f;
            else if (f.Value is SaveRecord child) { foreach (var s in StringFields(child)) yield return s; }
            else if (f.Value is List<SaveRecord> list) foreach (var entry in list) foreach (var s in StringFields(entry)) yield return s;
        }
    }
}
