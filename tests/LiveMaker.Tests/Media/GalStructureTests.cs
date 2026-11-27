using System.IO.Compression;
using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;
using LiveMaker.Media;
using LiveMaker.Tests.TestSupport;
using StbImageWriteSharp;

namespace LiveMaker.Tests.Media;

public sealed class GalStructureTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public void ReadsNativePixelsAndPaletteKeys(int bpp)
    {
        byte[] plane = bpp switch
        {
            1 => [0x80], 4 => [0x10], 8 => [1, 0, 0, 0],
            15 or 16 => [0, 124, 0, 0],
            24 => [0, 0, 255, 255, 0, 0, 0, 0],
            _ => [0, 0, 255, 255, 255, 0, 0, 23],
        };
        byte[] bytes = Binary(106, bpp, plane, bpp <= 8 ? 0 : -1);
        var gal = GalDecoder.Decode(bytes); GalTests.AssertMetadata(bytes, gal);
        var frame = Assert.Single(gal.Frames);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, frame.Composite.Pixels[..4]);
        if (bpp <= 8) Assert.Equal(0, frame.Composite.Pixels[7]);
        if (bpp == 32) Assert.Equal(23, frame.Composite.Pixels[7]);
        Assert.Equal(new GalRectangle(1, 2, 3, 4), Assert.Single(frame.Rectangles0));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(102)]
    [InlineData(103)]
    [InlineData(104)]
    [InlineData(105)]
    [InlineData(106)]
    [InlineData(107)]
    public void ReadsVersionedHeadersAndLegacyCompression(int version)
    {
        byte[] pixels = [0, 0, 255, 255, 0, 0, 0, 0];
        var bytes = Binary(version, 24, pixels, -1);
        var gal = GalDecoder.Decode(bytes); GalTests.AssertMetadata(bytes, gal);
        var frame = Assert.Single(gal.Frames);
        Assert.Equal("frame", frame.Name); Assert.Equal(123, frame.DelayMilliseconds);
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 }, frame.Composite.Pixels);
    }

    [Fact]
    public void CrossFrameAndSameLayerBlockReferencesCopyEveryRow()
    {
        const string xml = """
            <Frames Width="4" Height="2" Bpp="24" Count="2" CompType="0" Randomized="0" BlockWidth="2" BlockHeight="2">
            <Frame Delay="41"><Layers Width="4" Height="2" Bpp="24"><Layer Visible="1" AlphaOn="1"/></Layers></Frame>
            <Frame Delay="67"><Layers Width="4" Height="2" Bpp="24"><Layer Visible="1" AlphaOn="1"/></Layers></Frame>
            </Frames>
            """;
        using var bgr = new MemoryStream(); using var w = new BinaryWriter(bgr);
        w.Write(-1); w.Write(0); w.Write(-2); w.Write(0);
        w.Write(new byte[] { 0, 0, 255, 0, 255, 0, 255, 0, 0, 127, 127, 127 });
        using var alpha = new MemoryStream(); using var a = new BinaryWriter(alpha);
        a.Write(-1); a.Write(0); a.Write(-2); a.Write(0); a.Write(new byte[] { 0, 80, 160, 255 });
        using var refs = new MemoryStream(); using var rw = new BinaryWriter(refs);
        rw.Write(0); rw.Write(0); rw.Write(0); rw.Write(0);
        var gal = GalDecoder.Decode(Xml(xml, bgr.ToArray(), alpha.ToArray(), refs.ToArray(), refs.ToArray()));
        Assert.Equal(gal.Frames[0].Composite.Pixels, gal.Frames[1].Composite.Pixels);
        Assert.Equal(new byte[] { 255, 0, 0, 0, 0, 255, 0, 80, 255, 0, 0, 0, 0, 255, 0, 80,
            0, 0, 255, 160, 127, 127, 127, 255, 0, 0, 255, 160, 127, 127, 127, 255 }, gal.Frames[0].Composite.Pixels);
    }

    [Fact]
    public void CompositesVisibleOffsetLayersWithOpacity()
    {
        const string xml = """
            <Frames Width="2" Height="1" Bpp="24" Count="1" CompType="0">
            <Frame Count="0" Count="0"><Layers Width="2" Height="1" Bpp="24">
            <Layer Name="base" Visible="1"/><Layer Name="top" Left="1" Visible="1" Alpha="128"/>
            <Layer Name="hidden" Visible="0"/></Layers></Frame></Frames>
            """;
        var gal = GalDecoder.Decode(Xml(xml, [255, 0, 0, 255, 0, 0, 0, 0], [],
            [0, 0, 255, 0, 0, 255, 0, 0], [], [0, 255, 0, 0, 255, 0, 0, 0], []));
        Assert.Equal(new byte[] { 0, 0, 255, 255, 128, 0, 127, 255 }, gal.Frames[0].Composite.Pixels);
        Assert.Equal("0", gal.Frames[0].Attributes["Count__duplicate1"]);
        Assert.Equal(1, gal.Frames[0].Layers[1].Left);
    }

    [Fact]
    public void MetadataPreservesXmlFrameSizesDelaysAndInheritedPalette()
    {
        const string xml = """
            <Frames Width="8" Height="4" Bpp="4" Count="2" CompType="0">
            <Frame Delay="0" Count="0" Count="0"><Layers Width="2" Height="1" Count="1"><RGB>000000 ff0000</RGB><Layer/></Layers></Frame>
            <Frame Delay="97"><Layers Width="1" Height="2" Count="1"><Layer AlphaOn="1"/></Layers></Frame>
            </Frames>
            """;
        var bytes = Xml(xml, [0x10], [], [0x10, 0], [255, 0, 0, 0, 127, 0, 0, 0]);
        var gal = GalDecoder.Decode(bytes); GalTests.AssertMetadata(bytes, gal);
        var meta = GalDecoder.ReadMetadata(bytes);
        Assert.Equal(8, meta.Width); Assert.Equal(4, meta.Height);
        Assert.Equal([new(2, 1, 4, 0), new(1, 2, 4, 97)], meta.Frames);
    }

    [Fact]
    public void RejectsTruncatedPixelsAndForwardReferences()
    {
        const string xml = "<Frames Width=\"2\" Height=\"1\" Bpp=\"24\" Count=\"1\" CompType=\"0\" BlockWidth=\"2\" BlockHeight=\"1\"><Frame><Layers><Layer/></Layers></Frame></Frames>";
        byte[] forwardReference = Xml(xml, [1, 0, 0, 0, 0, 0, 0, 0], []);
        Assert.Throws<InvalidDataException>(() => GalDecoder.Decode(forwardReference));
        // The plane envelope is complete. Hidden objects can read headers; pixel consumers still fail.
        Assert.Equal(new GalFrameMetadata(2, 1, 24, 0), Assert.Single(GalDecoder.ReadMetadata(forwardReference).Frames));
        byte[] binary = Binary(106, 24, [0, 0, 255, 255, 0, 0, 0, 0], -1);
        Assert.Throws<InvalidDataException>(() => GalDecoder.Decode(binary[..^1]));
        Assert.Throws<InvalidDataException>(() => GalDecoder.ReadMetadata(binary[..^1])); // rectangle table
        Assert.Throws<InvalidDataException>(() => GalDecoder.ReadMetadata(forwardReference[..^1])); // alpha length
        Assert.Throws<InvalidDataException>(() => GalDecoder.ReadMetadata(forwardReference.Concat(new byte[1]).ToArray())); // trailing data
        Array.Fill(forwardReference, (byte)0xff, forwardReference.Length - 4, 4); // negative plane size
        Assert.Throws<InvalidDataException>(() => GalDecoder.ReadMetadata(forwardReference));
    }

    [Fact]
    public void EmptyAlphaPlaneDoesNotInvalidateAnOpaqueLayer()
    {
        const string xml = "<Frames Width=\"2\" Height=\"1\" Bpp=\"24\" Count=\"1\" CompType=\"0\"><Frame><Layers><Layer AlphaOn=\"1\"/></Layers></Frame></Frames>";
        var gal = GalDecoder.Decode(Xml(xml, [0, 0, 255, 255, 0, 0, 0, 0], []));
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 }, gal.Frames[0].Composite.Pixels);
    }

    [Fact]
    public void FrameColorKeyUsesNativeSixteenBitPixelValue()
    {
        byte[] bytes = Binary(106, 16, [0, 124, 0, 0], -1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(11 + 40 + 4 + 5, 4), 0x7C00);
        Assert.Equal(0, GalDecoder.Decode(bytes).Frames[0].Composite.Pixels[3]);
    }

    [Theory]
    [InlineData("bmp")]
    [InlineData("jpg")]
    public void DecodesStandardImages(string format)
    {
        byte[] pixels = Enumerable.Range(0, 9 * 5).SelectMany(_ => new byte[] { 100, 150, 200, 255 }).ToArray();
        using var stream = new MemoryStream();
        var writer = new ImageWriter();
        if (format == "bmp") writer.WriteBmp(pixels, 9, 5, ColorComponents.RedGreenBlueAlpha, stream);
        else writer.WriteJpg(pixels, 9, 5, ColorComponents.RedGreenBlueAlpha, stream, 100);
        var image = StandardImageCodec.Decode(stream.ToArray());
        Assert.Equal(9, image.Width); Assert.Equal(5, image.Height);
        for (int i = 0; i < pixels.Length; i++) Assert.InRange(Math.Abs(pixels[i] - image.Pixels[i]), 0, format == "bmp" ? 0 : 2);
    }

    [Fact]
    public void PlaybackDecodesIndependentJpegFramesOnDemandWithExactAlphaAndLayerComposition()
    {
        const string xml = """
            <Frames Width="3" Height="2" Bpp="24" Count="3" CompType="2">
              <Frame><Layers><Layer AlphaOn="1" Alpha="173"/></Layers></Frame>
              <Frame TransColor="0"><Layers><Layer TransColor="0"/></Layers></Frame>
              <Frame><Layers><Layer/><Layer Left="1" Alpha="81" AlphaOn="1"/></Layers></Frame>
            </Frames>
            """;
        using var jpg = new MemoryStream();
        new ImageWriter().WriteJpg(Enumerable.Range(0, 18).Select(i => (byte)(i * 13)).ToArray(), 3, 2, ColorComponents.RedGreenBlue, jpg, 95);
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write("GaleX200"u8); WriteCompressed(writer, Encoding.UTF8.GetBytes(xml));
        foreach (bool alpha in new[] { true, false, false, true })
        {
            writer.Write((int)jpg.Length); writer.Write(jpg.ToArray());
            if (alpha) WriteCompressed(writer, [0, 42, 255, 0, 113, 0, 240, 0]); else writer.Write(0);
        }
        var bytes = stream.ToArray(); var expected = GalDecoder.Decode(bytes).Frames;
        var frames = GalDecoder.OpenForDisplay(bytes); Assert.Empty(frames.Decoded);
        var layered = frames.GetFrame(2); Assert.Same(layered, frames.GetFrame(20)); Assert.Single(frames.Decoded);
        Assert.Null(frames.DecodedStill); // One decoded frame of an animation is not a still.
        Assert.Equal(bytes.Length + layered.Pixels.Length, frames.ResidentBytes);
        for (int i = 0; i < expected.Count; i++) Assert.Equal(expected[i].Composite.Pixels, frames.GetFrame(i).Pixels);
        Assert.Equal(3 * 3 * 2 * 4, frames.ResidentBytes); // the backing GAL is released after the last frame
    }

    [Fact]
    public void EvictedArchiveStillCanReuseOnlyItsPixelsAfterResolvingTheCurrentMount()
    {
        var root = TestArtifacts.DirectoryFor("archive-still-" + Guid.NewGuid().ToString("N"));
        var archive = Path.Combine(root, "game.dat");
        const string name = "still.gal";
        const string xml = "<Frames Width=\"2048\" Height=\"1024\" Bpp=\"24\" Count=\"1\" CompType=\"2\"><Frame><Layers><Layer/></Layers></Frame></Frames>";
        using (var writer = new VfWriter(archive)) { writer.Add(name, Xml(xml, [], [])); writer.Write(); }
        using var files = GameFileSystem.Open(archive);
        var cache = new GameMediaCache(files, LmEncoding.Cp932, 0) { ReuseReadOnlyArchiveStills = true };
        var first = cache.Image(name)!;
        cache.Trim(new HashSet<string>(), new HashSet<RgbaImage>()); Assert.Equal(0, cache.Statistics.Bytes);
        var reused = cache.Image(name)!; Assert.Same(first.Pixels, reused.Pixels); Assert.NotSame(first, reused);
        Assert.Equal(first.Pixels.Length, cache.Statistics.Bytes); Assert.Equal(1, cache.DecodedImages);
        var loose = Path.Combine(root, name);
        File.WriteAllBytes(loose, GalEncoder.Encode(new(1, 1, [11, 22, 33, 255])));
        Assert.Equal(new byte[] { 11, 22, 33, 255 }, cache.Image(name)!.Pixels);
        File.Delete(loose); cache.Invalidate(name); Assert.NotSame(first.Pixels, cache.Image(name)!.Pixels);
    }

    private static byte[] Binary(int version, int bpp, byte[] plane, int key)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        w.Write(Encoding.ASCII.GetBytes($"Gale{version}"));
        if (version >= 103)
        {
            w.Write(40); w.Write(version); w.Write(2); w.Write(1); w.Write(bpp); w.Write(1);
            w.Write(new byte[] { 0, 0, 0, 0 }); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        }
        else { w.Write(1); w.Write((byte)0); if (version >= 102) w.Write(0); }
        w.Write(5); w.Write("frame"u8); w.Write(-1); w.Write(123); w.Write((byte)2); w.Write(0);
        w.Write(1); w.Write(2); w.Write(1); w.Write(bpp);
        if (bpp <= 8)
            for (int i = 0; i < 1 << bpp; i++) w.Write(i == 1 ? 0xFF0000 : 0);
        w.Write(0); w.Write(0); w.Write((byte)1); w.Write(key); w.Write(255);
        if (version >= 101) w.Write((byte)0);
        w.Write(0); if (version >= 107) w.Write((byte)1);
        WriteCompressed(w, plane); w.Write(0);
        if (version >= 104) { w.Write(1); w.Write(1); w.Write(2); w.Write(3); w.Write(4); w.Write(0); }
        return stream.ToArray();
    }

    private static byte[] Xml(string xml, params byte[][] planes)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write("GaleX200"u8); WriteCompressed(writer, Encoding.UTF8.GetBytes(xml));
        foreach (byte[] plane in planes)
            if (plane.Length == 0) writer.Write(0); else WriteCompressed(writer, plane);
        return stream.ToArray();
    }

    private static void WriteCompressed(BinaryWriter writer, byte[] bytes)
    {
        using var stream = new MemoryStream();
        using (var zlib = new ZLibStream(stream, CompressionLevel.Optimal, true)) zlib.Write(bytes);
        writer.Write((int)stream.Length); writer.Write(stream.ToArray());
    }
}
