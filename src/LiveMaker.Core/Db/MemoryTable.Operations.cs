using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Db;

public sealed partial class MemoryTable
{
    public bool AddField(string name, OperandType type, int length)
    {
        if (name.Length == 0 || FieldIndex(name) >= 0 || type is < OperandType.Integer or > OperandType.String || length < 0) return false;
        Fields.Add(new(name, type, type == OperandType.String ? length : type == OperandType.Float ? 10 : type == OperandType.Integer ? 4 : 1));
        for (var i = 0; i < Records.Count; i++) Records[i] = [.. Records[i], LmValue.Default(type)];
        return true;
    }

    public bool Select(int number)
    {
        if (number < 0) { RecordNumber = -1; return true; }
        if ((uint)number >= Records.Count) return false;
        RecordNumber = number; return true;
    }

    public bool Insert(IReadOnlyList<LmValue> values, LegacyByteView bytes)
    {
        // Native inserts first, then assigns supplied values by ordinal. Excess
        // arguments target nonexistent columns and are ignored, not a failed insert.
        Records.Add(Fields.Select((f, i) => Cell(i, i < values.Count ? values[i] : LmValue.Default(f.Type), bytes)).ToArray());
        RecordNumber = Records.Count - 1; return true;
    }

    public bool DeleteRecord()
    {
        if ((uint)RecordNumber >= Records.Count) return false;
        Records.RemoveAt(RecordNumber);
        if (RecordNumber >= Records.Count) RecordNumber = Records.Count - 1;
        return true;
    }

    public void ClearRecords() { Records.Clear(); RecordNumber = -1; }

    public LmValue? Get(string field)
    {
        var column = FieldIndex(field);
        return column >= 0 && (uint)RecordNumber < Records.Count ? Records[RecordNumber][column] : (LmValue?)null;
    }

    public bool Set(string field, LmValue value, LegacyByteView bytes, int? row = null)
    {
        var column = FieldIndex(field); var index = row ?? RecordNumber;
        if (column < 0 || (uint)index >= Records.Count) return false;
        Records[index][column] = Cell(column, value, bytes); return true;
    }

    private LmValue Cell(int column, LmValue value, LegacyByteView bytes)
    {
        var field = Fields[column];
        return field.Type == OperandType.String ? LmValue.From(LegacyByteView.FixStr(bytes.Copy(value.AsString(), 1, field.ByteLength))) : value.ConvertTo(field.Type);
    }

    public int Find(IReadOnlyList<LmValue> keys, IReadOnlyList<LmValue> values, bool ignoreCase, bool partial)
    {
        var matches = MatchingRows(keys, values, ignoreCase, partial);
        return matches?.FirstOrDefault(-1) ?? -1;
    }

    public IReadOnlyList<int>? MatchingRows(IReadOnlyList<LmValue> keys, IReadOnlyList<LmValue> values, bool ignoreCase, bool partial)
    {
        if (keys.Count != values.Count) return null;
        var columns = keys.Select(k => FieldIndex(k.AsString())).ToArray();
        if (columns.Any(c => c < 0)) return null;
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return Enumerable.Range(0, Records.Count).Where(row => columns.Select((column, i) =>
        {
            var wanted = values[i]; var actual = Records[row][column].ConvertTo(wanted.Type);
            return actual.Type == OperandType.String
                ? partial ? actual.AsString().Contains(wanted.AsString(), comparison) : string.Equals(actual.AsString(), wanted.AsString(), comparison)
                : actual.Equals(wanted);
        }).All(b => b)).ToArray();
    }

    public bool CopyRowsTo(MemoryTable destination, IReadOnlyList<int> rows, bool replace, LegacyByteView bytes)
    {
        // Snapshot first: copying or appending a table to itself must be finite.
        var copy = rows.Select(i => Records[i].ToArray()).ToArray();
        var schema = Fields.ToArray();
        if (replace)
        {
            destination.ClearRecords(); destination.Fields.Clear(); destination.Fields.AddRange(schema);
        }
        else if (!schema.SequenceEqual(destination.Fields)) return false;
        foreach (var row in copy) destination.Insert(row, bytes);
        return true;
    }

    public bool Sort(IReadOnlyList<LmValue> names, IReadOnlyList<LmValue> reverse)
    {
        var columns = names.Select(n => FieldIndex(n.AsString())).ToArray();
        if (columns.Any(i => i < 0) || reverse.Count != columns.Length) return false;
        var sorted = Records.Select((row, index) => (row, index)).ToArray();
        Array.Sort(sorted, (a, b) =>
        {
            for (var i = 0; i < columns.Length; i++)
            {
                var column = columns[i]; var x = a.row[column]; var y = b.row[column];
                var order = Fields[column].Type == OperandType.String ? string.Compare(x.AsString(), y.AsString(), StringComparison.Ordinal) : x.AsFloat().CompareTo(y.AsFloat());
                if (order != 0) return reverse[i].AsBool() ? -Math.Sign(order) : Math.Sign(order);
            }
            return a.index.CompareTo(b.index);
        });
        Records.Clear(); Records.AddRange(sorted.Select(x => x.row));
        return true;
    }
}
