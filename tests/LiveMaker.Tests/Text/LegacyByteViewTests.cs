using LiveMaker.Core.Text;

namespace LiveMaker.Tests.Text;

public sealed class LegacyByteViewTests
{
    private readonly LegacyByteView view = new();
    private const string Lead = "\uFDD0";
    private const string Trail = "\uFDD1";

    [Theory]
    [InlineData("あ", 2, 1)]
    [InlineData("abc", 3, 3)]
    [InlineData("ｶﾀｶﾅ", 4, 4)]
    [InlineData("汉𠀀😀", 6, 3)]
    [InlineData("Aあｶ汉𠀀", 8, 5)]
    [InlineData("\uE000", 2, 1)]
    [InlineData(Lead + Trail, 2, 2)]
    public void CountsLegacyBytesAndUnicodeScalars(string value, int bytes, int characters)
    {
        Assert.Equal(bytes, view.Length(value));
        Assert.Equal(characters, LegacyByteView.JLength(value));
    }

    [Fact]
    public void SlicesRepresentPartialDoubleByteCharacters()
    {
        Assert.Equal("A" + Lead, view.Copy("AあB", 1, 2));
        Assert.Equal(Lead, view.Copy("あ", 1, 1));
        Assert.Equal(Trail, view.Copy("あ", 2, 1));
        Assert.Equal(Trail + "B", view.Copy("AあB", 3));
        Assert.Equal("あ", view.Copy("AあB", 2, 2));
        Assert.Equal(Lead, view.Copy("𠀀", 1, 1));
        Assert.Equal("A", LegacyByteView.FixStr(view.Copy("AあB", 1, 2)));
        Assert.Equal(Trail, LegacyByteView.FixStr(Trail));
        Assert.Equal(Lead + "B", LegacyByteView.FixStr(Lead + "B"));
        Assert.Equal(1, view.Length(view.Copy("あ", 1, 1)));
    }

    [Fact]
    public void EditingAndPositionsUseOneBasedByteIndices()
    {
        Assert.Equal("あB", view.Delete("AあB", 1, 1));
        Assert.Equal("A" + Trail + "B", view.Delete("AあB", 2, 1));
        Assert.Equal("A" + Lead + "B", view.Delete("AあB", 3, 1));
        Assert.Equal("A", view.Delete("AあB", 2));
        Assert.Equal("A" + Lead + "X" + Trail + "B", view.Insert("X", "AあB", 3));
        Assert.Equal("XAあB", view.Insert("X", "AあB", 0));
        Assert.Equal("AあBX", view.Insert("X", "AあB", int.MaxValue));
        Assert.Equal(4, view.Pos("B", "AあB"));
        Assert.Equal(0, view.Pos("", "AあB"));
        Assert.Equal(0, view.Pos("Q", "AあB"));
        Assert.Equal(string.Empty, view.Copy("AあB", 0));
        Assert.Equal(string.Empty, view.Copy("AあB", int.MaxValue, int.MaxValue));
        Assert.Equal("AあB", view.Delete("AあB", -1, int.MaxValue));
        Assert.Equal("AあB", view.Delete("AあB", 1, -1));
        Assert.Equal("A", view.Delete("AあB", 2, int.MaxValue));
    }

    [Fact]
    public void CharacterVariantsDoNotSplitSurrogatePairs()
    {
        Assert.Equal("あ𠀀", LegacyByteView.JCopy("Aあ𠀀B", 2, 2));
        Assert.Equal("A𠀀B", LegacyByteView.JDelete("Aあ𠀀B", 2, 1));
        Assert.Equal("AあX𠀀B", LegacyByteView.JInsert("X", "Aあ𠀀B", 3));
        Assert.Equal(4, LegacyByteView.JPos("B", "Aあ𠀀B"));
        Assert.Equal("A", LegacyByteView.JDelete("Aあ𠀀B", 2));
    }

    [Fact]
    public void AlternateEncodingChangesRepresentableWidths()
    {
        var gbk = new LegacyByteView(new LmEncoding("gbk").GameEncoding);
        Assert.Equal(2, gbk.Length("汉"));
        var utf8 = new LegacyByteView(new LmEncoding("utf-8").GameEncoding);
        Assert.Equal(3, utf8.Length("あ"));
        Assert.Equal(4, utf8.Length("𠀀"));
        Assert.Equal(Lead + Lead, utf8.Copy("あ", 1, 2));
    }

    [Fact]
    public void OfficialManualExamplesUseByteIndices()
    {
        Assert.Equal("い", view.Copy("あいうえお", 3, 2));
        Assert.Equal("あうえお", view.Delete("あいうえお", 3, 2));
        Assert.Equal("あかきいうえお", view.Insert("かき", "あいうえお", 3));
        Assert.Equal(5, view.Pos("うえ", "あいうえお"));
        Assert.Equal(3, LegacyByteView.JPos("うえ", "あいうえお"));
        Assert.Equal("あ", LegacyByteView.FixStr(view.Copy("あい", 1, 3)));
    }
}
