using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Db;

public sealed record DatabaseField(string Name, OperandType Type, int ByteLength = 80);
public sealed class MemoryTable(string name, bool status)
{
    public string Name { get; } = name;
    public bool IsStatus { get; } = status;
    public List<DatabaseField> Fields { get; } = [];
    public List<LmValue[]> Records { get; } = [];
    public int RecordNumber { get; set; } = -1;
    public int FieldIndex(string field) => Fields.FindIndex(f => string.Equals(f.Name, field, StringComparison.OrdinalIgnoreCase));
    public LmValue? DirectGet(IReadOnlyList<LmValue> keys, IReadOnlyList<LmValue> values, bool ignoreCase, bool partial, string field)
    {
        var index = FieldIndex(field);
        if (index < 0 || keys.Count != values.Count) return null;
        var columns = keys.Select(k => FieldIndex(k.AsString())).ToArray();
        if (columns.Any(c => c < 0)) return null;
        foreach (var record in Records)
        {
            var matches = true;
            for (var i = 0; i < columns.Length && matches; i++)
            {
                var actual = record[columns[i]]; var wanted = values[i].ConvertTo(Fields[columns[i]].Type);
                var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                matches = actual.Type == OperandType.String
                    ? partial ? actual.AsString().Contains(wanted.AsString(), comparison) : string.Equals(actual.AsString(), wanted.AsString(), comparison)
                    : actual.Equals(wanted);
            }
            if (matches) return record[index];
        }
        return null;
    }
    public void LoadTsv(string text, LegacyByteView bytes)
    {
        var lines = EventGlyph.SplitParameters(text);
        var fields = new List<DatabaseField>();
        var rows = new List<LmValue[]>();
        if (lines.Count > 0)
        {
            foreach (var header in lines[0].Split('\t'))
            {
                var parts = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) throw new InvalidDataException("TSV field name is empty.");
                var type = parts.Length > 1 ? parts[1].ToLowerInvariant() switch
                {
                    "int" => OperandType.Integer, "float" => OperandType.Float, "bool" => OperandType.Boolean,
                    "char" => OperandType.String, _ => throw new InvalidDataException("Unknown TSV field type.")
                } : OperandType.String;
                fields.Add(new(parts[0], type, parts.Length > 2 ? Math.Max(0, LmValue.ParseInt(parts[2], 80)) : 80));
            }
            foreach (var line in lines.Skip(1))
            {
                var cells = UnescapeDataLine(line).Split('\t');
                rows.Add(fields.Select((field, i) => field.Type == OperandType.String
                    ? LmValue.From(LegacyByteView.FixStr(bytes.Copy(i < cells.Length ? cells[i] : "", 1, field.ByteLength)))
                    : LmValue.From(i < cells.Length ? cells[i] : "").ConvertTo(field.Type)).ToArray());
            }
        }
        Fields.Clear(); Fields.AddRange(fields); Records.Clear(); Records.AddRange(rows);
        RecordNumber = rows.Count > 0 ? 0 : -1;
    }

    // Native DB import unescapes data rows before splitting columns; headers are literal.
    private static string UnescapeDataLine(string line)
    {
        var result = new System.Text.StringBuilder();
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '\\' && i + 1 < line.Length)
            {
                if (line[i + 1] == 'n') { result.Append("\r\n"); i++; continue; }
                if (line[i + 1] is '\\' or '"') { result.Append(line[++i]); continue; }
            }
            result.Append(line[i]);
        }
        return result.ToString();
    }
}

public sealed class MemoryDatabase
{
    private readonly List<MemoryTable> tables = [];
    public IReadOnlyList<MemoryTable> Tables => tables;
    public MemoryTable? Active { get; private set; }
    public MemoryTable? Find(string name) => tables.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
    public bool Create(string name, bool status)
    {
        if (Find(name) is not null) return false;
        Active = new(name, status); tables.Add(Active); return true;
    }
    public bool Activate(string name) { var table = Find(name); if (table is null) return false; Active = table; return true; }
    internal void Restore(IEnumerable<MemoryTable> restored, bool status, string? selected)
    {
        tables.RemoveAll(t => t.IsStatus == status);
        tables.AddRange(restored);
        Active = selected is null ? tables.FirstOrDefault() : Find(selected);
    }
    public bool Delete(string? name = null)
    {
        var table = name is null ? Active : Find(name);
        if (table is null) return false;
        tables.Remove(table); if (Active == table) Active = tables.FirstOrDefault(); return true;
    }
}
