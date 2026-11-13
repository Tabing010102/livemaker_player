using System.Text;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lmt;

namespace LiveMaker.Tests.Media;

public sealed class CinemaStructureTests
{
    [Theory]
    [InlineData(106)]
    [InlineData(108)]
    [InlineData(111)]
    [InlineData(112)]
    public void ReadsTextFontAndFollowingTrackWithoutResynchronization(int version)
    {
        byte[] data = Movie(version, "LiveCinema");
        var movie = LcmReader.Read(data, Encoding.UTF8);
        var text = Assert.IsType<CinemaText>(movie.Tracks[0].Content);
        Assert.Equal("台詞\r\ntext", text.Text); Assert.Equal("思源黑体", text.FontName);
        Assert.Equal(28, text.FontSize); Assert.Equal(73, text.FontParameter); Assert.Equal(3, text.FontStyle);
        Assert.Equal(new CinemaRange<double>(-90, 180), text.Transform.Rotation);
        var image = Assert.IsType<CinemaImage>(movie.Tracks[1].Content);
        Assert.Equal("folder\\image.gal", image.Source);
        Assert.Equal(version <= 106 ? 20 : 10, movie.GetStartFrame(1));
        Assert.Equal(version <= 106 ? 40 : 20, movie.DurationFrames);
        Assert.Equal(data, movie.OriginalBytes.ToArray());
        Assert.Throws<InvalidDataException>(() => LcmReader.Read(data[..^1]));
    }

    [Fact]
    public void MotionSharesTheVersionedTrackLayout()
    {
        var motion = LmtReader.Read(Movie(111, "LiveMotion"), Encoding.UTF8);
        Assert.Equal("LiveMotion", motion.Signature);
        Assert.Equal(2, motion.Tracks.Count);
        Assert.Throws<InvalidDataException>(() => LcmReader.Read(Movie(111, "LiveMotion")));
    }

    private static byte[] Movie(int version, string signature)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        void Text(string text) { byte[] b = Encoding.UTF8.GetBytes(text); w.Write(b.Length); w.Write(b); }
        w.Write(Encoding.ASCII.GetBytes($"{signature}{version}"));
        w.Write(640); w.Write(480); w.Write(-1); w.Write((byte)1); w.Write(3); w.Write(4); w.Write(0); w.Write(2);
        for (int i = 0; i < 2; i++)
        {
            w.Write((byte)(i == 0 ? 1 : 0)); w.Write(i - 1); w.Write(10); w.Write(i); w.Write(0); w.Write(0); w.Write(0);
            w.Write(new byte[] { 0, 0, 1 });
            for (int p = 0; p < 6; p++) w.Write(p);
            w.Write((byte)1); w.Write((byte)2);
            if (version < 110) { w.Write(-90); w.Write(180); } else { w.Write(-90.0); w.Write(180.0); }
            w.Write(1.0); w.Write(2.0); w.Write((byte)0);
            w.Write(1); w.Write(255); w.Write((byte)2);
            for (int p = 0; p < 8; p++) w.Write(p);
            w.Write((byte)0); w.Write((byte)1);
            w.Write(1.0); w.Write(3.0); w.Write((byte)2);
            if (version >= 109) for (int p = 0; p < 4; p++) w.Write(p);
            if (i == 0)
            {
                Text("台詞\r\ntext"); w.Write((byte)2); Text("思源黑体"); w.Write(28); w.Write(73);
                w.Write((byte)3); w.Write(0x112233); w.Write((byte)1);
            }
            else Text("folder\\image.gal");
        }
        return stream.ToArray();
    }
}
