using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Db;

public sealed record DatabaseField(string Name, OperandType Type, int ByteLength = 80);
public sealed partial class MemoryTable(string name, bool status)
{
    public string Name { get; } = name;
    public bool IsStatus { get; } = status;
    public List<DatabaseField> Fields { get; } = [];
    public List<LmValue[]> Records { get; } = [];
    public int RecordNumber { get; set; } = -1;
    public int FieldIndex(string field) => Fields.FindIndex(f => string.Equals(f.Name, field, StringComparison.OrdinalIgnoreCase));
    public LmValue? DirectGet(IReadOnlyList<LmValue> keys, IReadOnlyList<LmValue> values, bool ignoreCase, bool partial, string field)
    {
        var column = FieldIndex(field);
        var row = Find(keys, values, ignoreCase, partial);
        return column >= 0 && row >= 0 ? Records[row][column] : (LmValue?)null;
    }
    // Native TDBTable_LoadTsvLines (sample 10B360, modern 10FE48): clear the table, add the header
    // fields, then append and select each non-empty data row. An empty field name clears the
    // fields and fails the load; any type other than int/float/bool is char.
    public bool LoadTsv(string text, LegacyByteView bytes)
    {
        Fields.Clear(); ClearRecords();
        var lines = EventGlyph.SplitParameters(text);
        if (lines.Count == 0) return false;
        foreach (var header in SplitTabs(lines[0]))
        {
            var rest = header;
            var name = NextWord(ref rest);
            if (name.Length == 0) { Fields.Clear(); return false; }
            var type = NextWord(ref rest) switch
            {
                "int" => OperandType.Integer, "float" => OperandType.Float, "bool" => OperandType.Boolean, _ => OperandType.String
            };
            // Native AddField ignores a repeated name; data cells still fill the fields in order, so later columns shift.
            if (FieldIndex(name) < 0) Fields.Add(new(name, type, Math.Max(0, LmValue.ParseInt(rest, 80))));
        }
        foreach (var line in lines.Skip(1))
        {
            if (line.Length == 0) continue;
            var cells = SplitTabs(UnescapeDataLine(line));
            Records.Add(Fields.Select((field, i) => i >= cells.Count ? LmValue.Default(field.Type)
                : field.Type == OperandType.String ? LmValue.From(LegacyByteView.FixStr(bytes.Copy(cells[i], 1, field.ByteLength)))
                : LmValue.From(cells[i]).ConvertTo(field.Type)).ToArray());
        }
        RecordNumber = Records.Count - 1;
        return true;
    }

    // TDelimiterList_Split: every TAB ends an item, even an empty one; the tail is added only when non-empty.
    private static List<string> SplitTabs(string line)
    {
        var items = new List<string>();
        var start = 0;
        for (var i = 0; i < line.Length; i++)
            if (line[i] == '\t') { items.Add(line[start..i]); start = i + 1; }
        if (start < line.Length) items.Add(line[start..]);
        return items;
    }

    // Header words: cut at the first space, then Delphi Trim (characters up to U+0020) both parts.
    private static string NextWord(ref string rest)
    {
        var space = rest.IndexOf(' ', StringComparison.Ordinal);
        var word = space < 0 ? rest : rest[..space];
        rest = space < 0 ? "" : DelphiTrim(rest[(space + 1)..]);
        return DelphiTrim(word);
    }

    private static string DelphiTrim(string value)
    {
        int start = 0, end = value.Length;
        while (start < end && value[start] <= ' ') start++;
        while (end > start && value[end - 1] <= ' ') end--;
        return value[start..end];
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
        if (name.Length == 0) return false;
        if (Find(name) is { } existing)
        {
            Active = existing;
            if (!status) { existing.ClearRecords(); existing.Fields.Clear(); }
            return true;
        }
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
    public void Clear(bool keepStatus = false)
    {
        tables.RemoveAll(t => !keepStatus || !t.IsStatus);
        Active = null;
    }
}
