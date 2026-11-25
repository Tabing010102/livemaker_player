using LiveMaker.Core.Db;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;

namespace LiveMaker.Tests.Db;

public sealed class MemoryDatabaseTests
{
    [Fact]
    public void TypedTsvUnescapesDataRowsOnceBeforeDirectLookup()
    {
        var db = new MemoryDatabase(); Assert.True(db.Create("names", false));
        db.Active!.LoadTsv("画像\t文字列\tAge int\r\nモブ\\301.gal\t名前\\n\t20\r\n", new LegacyByteView());
        Assert.Equal("名前\r\n", db.Active.DirectGet([LmValue.From("画像")], [LmValue.From("モブ\\301.gal")], false, false, "文字列")!.Value.AsString());
        Assert.Equal(20, db.Active.DirectGet([LmValue.From("画像")], [LmValue.From("モブ\\301.GAL")], true, false, "Age")!.Value.AsInt());
        Assert.Null(db.Active.DirectGet([LmValue.From("画像")], [LmValue.From("missing")], false, false, "Age"));
        Assert.True(db.Create("NAMES", true)); Assert.Single(db.Tables); Assert.Single(db.Active!.Records);
        Assert.True(db.Delete()); Assert.Empty(db.Tables);
    }

    [Fact]
    public void EscapesAreLogicalCharactersAndDoNotChangeHeadersOrUnknownSequences()
    {
        var table = new MemoryTable("names", false);
        table.LoadTsv("literal\\n\tvalue\r\nソ表\\\\n\t\\\"a\\\"\\q\\nend\\\r\n", new LegacyByteView());
        Assert.Equal("literal\\n", table.Fields[0].Name);
        Assert.Equal("ソ表\\n", table.Records[0][0].AsString());
        Assert.Equal("\"a\"\\q\r\nend\\", table.Records[0][1].AsString());
    }

    [Fact]
    public void HeaderFollowsNativeSplitTrimAndTypeRules()
    {
        // A trailing TAB adds no column (RJ01017228 skill tables); types are case-sensitive and anything else is char.
        var table = new MemoryTable("skills", false);
        Assert.True(table.LoadTsv("名前\t威力 int\tRate Float\tflag bool\t説明文 char  12 \t\r\n火\t10\t1.5\tTRUE\t熱い\t\r\n\r\n氷\t\t\t\t\textra\r\n", new LegacyByteView()));
        Assert.Equal(["名前", "威力", "Rate", "flag", "説明文"], table.Fields.Select(f => f.Name));
        Assert.Equal([OperandType.String, OperandType.Integer, OperandType.String, OperandType.Boolean, OperandType.String], table.Fields.Select(f => f.Type));
        Assert.Equal([80, 80, 80, 80, 12], table.Fields.Select(f => f.ByteLength));
        Assert.Equal(2, table.Records.Count); Assert.Equal(1, table.RecordNumber);
        Assert.Equal(["火", "10", "1.5", "TRUE", "熱い"], table.Records[0].Select(v => v.AsString()));
        Assert.Equal("氷", table.Records[1][0].AsString()); Assert.Equal(0, table.Records[1][1].AsInt()); Assert.Equal("", table.Records[1][4].AsString());
    }

    [Fact]
    public void EmptyHeaderNameFailsWithAnEmptyTable()
    {
        var table = new MemoryTable("magic", false);
        Assert.True(table.LoadTsv("a\tb\r\n1\t2\r\n", new LegacyByteView()));
        // Adjacent TABs leave an empty item, as in RJ01017228 mahou2.tsv.
        Assert.False(table.LoadTsv("名前\t説明文\t\t\t\r\n火\t熱い\r\n", new LegacyByteView()));
        Assert.Empty(table.Fields); Assert.Empty(table.Records); Assert.Equal(-1, table.RecordNumber);
        Assert.False(table.LoadTsv(" 名前\r\n火\r\n", new LegacyByteView())); Assert.Empty(table.Fields);
        Assert.False(table.LoadTsv("", new LegacyByteView()));
    }

    [Fact]
    public void RepeatedHeaderNameIsSkippedAndLaterCellsShift()
    {
        var table = new MemoryTable("repeat", false);
        Assert.True(table.LoadTsv("a\ta int\tb\r\n1\t2\t3\r\n", new LegacyByteView()));
        Assert.Equal(["a", "b"], table.Fields.Select(f => f.Name));
        Assert.Equal(["1", "2"], table.Records[0].Select(v => v.AsString()));
    }
}
