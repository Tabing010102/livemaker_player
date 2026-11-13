using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lmt;
using LiveMaker.Core.Formats.Lpm;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Media;

public sealed class CinemaAndMenuTests(ITestOutputHelper output)
{
    [Fact]
    public void ParsesAllSampleContainers() => ParseDirectory(TestResources.SampleExtractDirectory, 12, 27, 2);

    [Fact]
    public void ParsesAllOfficialContainers() => ParseDirectory(TestResources.OfficialDirectory, 15, 4, 6);

    private void ParseDirectory(string directory, int expectedLcm, int expectedLpm, int expectedLmt)
    {
        int lcm = 0, lpm = 0, lmt = 0;
        var failures = new List<string>();
        var kinds = new Dictionary<CinemaTrackKind, int>();
        foreach (string path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            try
            {
                CinemaDocument? cinema = null;
                switch (Path.GetExtension(path).ToLowerInvariant())
                {
                    case ".lcm": cinema = LcmReader.Read(File.ReadAllBytes(path)); lcm++; break;
                    case ".lmt": cinema = LmtReader.Read(File.ReadAllBytes(path)); lmt++; break;
                    case ".lpm": Assert.NotEmpty(LpmReader.Read(File.ReadAllBytes(path)).Buttons); lpm++; break;
                }
                if (cinema is not null)
                {
                    Assert.Equal(cinema.OriginalBytes.Length, cinema.Tracks[^1].Offset + cinema.Tracks[^1].ByteLength);
                    foreach (var track in cinema.Tracks) kinds[track.Kind] = kinds.GetValueOrDefault(track.Kind) + 1;
                    output.WriteLine($"{Path.GetFileName(path)} v{cinema.Version}: {cinema.Tracks.Count} tracks, {cinema.DurationFrames} frames");
                }
            }
            catch (Exception exception) { failures.Add($"{path}: {exception.Message}"); }
        }
        output.WriteLine(string.Join(", ", kinds.Select(k => $"{k.Key}={k.Value}")));
        Assert.True(failures.Count == 0, string.Join('\n', failures));
        Assert.Equal(expectedLcm, lcm); Assert.Equal(expectedLpm, lpm); Assert.Equal(expectedLmt, lmt);
    }

    [Fact]
    public void MenuXmlHonorsEncodingAndKeepsScriptFields()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <PrevMenu><Version>200</Version><Width>800</Width><Height>600</Height><Button><Item>
            <Left>-2</Left><Top>4</Top><Name>中文 &amp; 日本語</Name><Path>画像.png</Path>
            <Group>-1</Group><OnClick>script.lsc:開始</OnClick></Item></Button></PrevMenu>
            """;
        var menu = LpmReader.Read(System.Text.Encoding.UTF8.GetBytes(xml));
        var button = Assert.Single(menu.Buttons);
        Assert.Equal(-2, button.Left); Assert.Equal(-1, button.Group);
        Assert.Equal("中文 & 日本語", button.Name); Assert.Equal("script.lsc:開始", button.Get("OnClick"));
    }

    [Fact]
    public void MenuXmlWithoutEncodingDeclarationUsesGameEncoding()
    {
        var encoding = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(932)!;
        byte[] bytes = encoding.GetBytes("<?xml version=\"1.0\"?><PrevMenu><Version>200</Version><Button><Item><Name>日本語</Name></Item></Button></PrevMenu>");
        Assert.Equal("日本語", Assert.Single(LpmReader.Read(bytes).Buttons).Name);
    }

    [Fact]
    public void BinaryMenuMapsHoverLeaveSelectedAndDisabledImagesSeparately()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        void Text(string text)
        {
            byte[] bytes = System.Text.Encoding.ASCII.GetBytes(text); writer.Write(bytes.Length); writer.Write(bytes);
        }
        writer.Write("LivePrevMenu106"u8); writer.Write(640); writer.Write(480); writer.Write(1);
        writer.Write(-2); writer.Write(3); Text("base.gal"); writer.Write((byte)1); Text("button");
        foreach (string text in new[] { "hover.gal", "leave.gal", "selected.gal", "disabled.gal", "dis-in.gal", "dis-out.gal",
            "in.lsc", "out.lsc", "settle.lsc", "dis-in.lsc", "dis-out.lsc" }) Text(text);
        writer.Write(4); writer.Write(5); Text("pointer.cur");
        foreach (string text in new[] { "down.gal", "down-in.gal", "down-out.gal", "down-in.lsc", "down-out.lsc" }) Text(text);
        writer.Write(-1); Text("down-on.lsc"); Text("down-off.lsc");
        var menu = LpmReader.Read(stream.ToArray()); var button = Assert.Single(menu.Buttons);
        Assert.Equal(640, menu.Width); Assert.Equal(-2, button.Left); Assert.Equal(4, button.PreviewLeft);
        Assert.Equal("hover.gal", button.HoverImage); Assert.Equal("leave.gal", button.LeaveImage);
        Assert.Equal("selected.gal", button.SelectedImage); Assert.Equal("disabled.gal", button.DisabledImage);
        Assert.Equal("settle.lsc", button.SelectedPreview); Assert.Equal("down-off.lsc", button.Get("DownOffPrevPath"));
        Assert.Equal(-1, button.Group);
    }
}
