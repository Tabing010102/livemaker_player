using LiveMaker.Core.Db;
using LiveMaker.Core.Expressions;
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
}
