using System.Buffers.Binary;
using System.Text;
using LiveMaker.Media.Text;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Fonts;

public sealed class FontMetadataTests
{
    [Fact]
    public void WindowsCmapsProbeGlyphsRatherThanJustSegmentsOrUnicodeRanges()
    {
        var bytes = Sfnt(400);
        var face = Assert.Single(TtcSplitter.Faces(bytes));
        Assert.Equal(FontCoverage.Hiragana | FontCoverage.Latin | FontCoverage.Hangul, face.Coverage);
        Assert.False(face.Symbol); Assert.Equal(400, face.Weight);
        Assert.Contains(new FontFamilyName(0x804, 1, "合成"), face.FamilyNames);
        Assert.Contains(new FontFamilyName(0x409, 16, "Synthetic extended"), face.FamilyNames);
        Assert.Contains("SyntheticPS", face.Names); Assert.DoesNotContain(face.FamilyNames, n => n.NameId == 6);
        var symbol = Assert.Single(TtcSplitter.Faces(Sfnt(700, true, out var symbolCmap)));
        Assert.True(symbol.Symbol); Assert.Equal(FontCoverage.None, symbol.Coverage);
        Assert.Equal(new[] { 'A', 'あ' }, TtcSplitter.SymbolCharacters(symbolCmap)); // Ignore .notdef holes within the second segment.
        _ = Sfnt(400, false, out var regularCmap); Assert.Empty(TtcSplitter.SymbolCharacters(regularCmap));
        BinaryPrimitives.WriteUInt16BigEndian(regularCmap.AsSpan(14), 0); // Point the symbol record at the format 12 subtable.
        Assert.Equal(new[] { '가' }, TtcSplitter.SymbolCharacters(regularCmap));
    }

    [Fact]
    public void FindPrefersTheRegularFaceClosestToBookWeightWithoutLosingStyleOrAliasLookup()
    {
        var catalog = new SystemFontCatalog(); var dir = TestArtifacts.DirectoryFor("font-weight/" + Guid.NewGuid().ToString("N"));
        foreach (var weight in new[] { 300, 700, 400 })
        { string path = Path.Combine(dir, weight + ".ttf"); File.WriteAllBytes(path, Sfnt(weight)); catalog.AddFile(path); }
        Assert.Empty(catalog.Diagnostics);
        Assert.Equal(400, catalog.Find("Synthetic")!.Face.Weight); Assert.Equal(400, catalog.Find("合成")!.Face.Weight);
        Assert.Equal(700, catalog.Find("SyntheticPS", bold: true)!.Face.Weight);
    }

    [Fact]
    public void InstalledSimHeiHasBothTraditionalFamilyNamesAndCjkCoverage()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "simhei.ttf");
        if (!File.Exists(path)) Assert.Skip("SimHei is not installed.");
        using var file = File.OpenRead(path); var face = Assert.Single(TtcSplitter.Faces(file));
        Assert.Contains(new FontFamilyName(0x409, 1, "SimHei"), face.FamilyNames);
        Assert.Contains(new FontFamilyName(0x804, 1, "黑体"), face.FamilyNames);
        Assert.True(face.Coverage.HasFlag(FontCoverage.SimplifiedHan | FontCoverage.Zi)); Assert.False(face.Symbol);
    }

    private static byte[] Sfnt(int weight) => Sfnt(weight, false, out _);
    private static byte[] Sfnt(int weight, bool symbol, out byte[] cmap)
    {
        (int Lang, int Id, string Name)[] names = [(0x409, 1, "Synthetic"), (0x804, 1, "合成"), (0x409, 16, "Synthetic extended"), (0x409, 6, "SyntheticPS")];
        int start = 6 + names.Length * 12, offset = 0; var nameTable = new byte[start + names.Sum(n => n.Name.Length * 2)];
        W(nameTable, 2, names.Length); W(nameTable, 4, start);
        for (int i = 0; i < names.Length; i++)
        {
            int p = 6 + 12 * i; var (lang, id, name) = names[i]; byte[] text = Encoding.BigEndianUnicode.GetBytes(name);
            W(nameTable, p, 3); W(nameTable, p + 2, 1); W(nameTable, p + 4, lang); W(nameTable, p + 6, id);
            W(nameTable, p + 8, text.Length); W(nameTable, p + 10, offset); text.CopyTo(nameTable, start + offset); offset += text.Length;
        }
        var os = new byte[64]; W(os, 4, weight); W(os, 62, weight > 600 ? 32 : 0);
        // Three segments: A by delta, あ by glyph index (ア in the same segment maps to zero), sentinel.
        var bmp = new byte[40 + 2 * (0x30a2 - 0x3042 + 1)]; W(bmp, 0, 4); W(bmp, 2, bmp.Length); W(bmp, 6, 6);
        W(bmp, 14, 0x41); W(bmp, 16, 0x30a2); W(bmp, 18, 65535);
        W(bmp, 22, 0x41); W(bmp, 24, 0x3042); W(bmp, 26, 65535); W(bmp, 28, 1); W(bmp, 30, 2); W(bmp, 32, 1);
        W(bmp, 36, 4); W(bmp, 40, 7);
        var ucs = new byte[40]; W(ucs, 0, 12); D(ucs, 4, ucs.Length); D(ucs, 12, 2);
        D(ucs, 16, 0x5b57); D(ucs, 20, 0x5b57); D(ucs, 24, 0); // explicitly .notdef
        D(ucs, 28, 0xac00); D(ucs, 32, 0xac00); D(ucs, 36, 13);
        int tables = symbol ? 1 : 2, h = 4 + tables * 8;
        cmap = new byte[h + bmp.Length + ucs.Length]; W(cmap, 2, tables); W(cmap, 4, 3); W(cmap, 6, symbol ? 0 : 1); D(cmap, 8, h);
        if (!symbol) { W(cmap, 12, 3); W(cmap, 14, 10); D(cmap, 16, h + bmp.Length); }
        bmp.CopyTo(cmap, h); ucs.CopyTo(cmap, h + bmp.Length);
        (string Tag, byte[] Data)[] sections = [("OS/2", os), ("cmap", cmap), ("name", nameTable)];
        int body = 12 + sections.Length * 16; var font = new byte[body + sections.Sum(s => s.Data.Length)];
        D(font, 0, 65536); W(font, 4, sections.Length);
        for (int i = 0; i < sections.Length; i++)
        {
            int p = 12 + i * 16; var (tag, data) = sections[i]; Encoding.ASCII.GetBytes(tag).CopyTo(font, p);
            D(font, p + 8, body); D(font, p + 12, data.Length); data.CopyTo(font, body); body += data.Length;
        }
        return font;
        static void W(byte[] b, int p, int n) => BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(p), (ushort)n);
        static void D(byte[] b, int p, int n) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(p), (uint)n);
    }
}
