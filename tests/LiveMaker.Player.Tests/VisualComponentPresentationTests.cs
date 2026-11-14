using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Verification;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.Cinema;

namespace LiveMaker.Player.Tests;

public sealed class VisualComponentPresentationTests
{
    [Fact]
    public void WaveHitsUseTheSameScanlineDisplacementAsTheirVisibleChildren()
    {
        var graph = new SceneGraph(); var owner = graph.Create("child", SceneObjectKind.Button);
        var hit = new SceneHit(owner, new(10, 100, 8, 80), new(0, 100, 100, 80)) { Waves = [new(100, 20, 80, 0)] };
        Assert.True(hit.Contains(new(34, 120))); Assert.False(hit.Contains(new(14, 120)));
        Assert.True(hit.Contains(new(-6, 160))); Assert.False(hit.Contains(new(34, 80)));
    }
    [Fact]
    public void HiddenSyntheticComponentsAndCinemaProduceChangingFrames()
    {
        RequireGpu();
        string root = TestArtifacts.DirectoryFor("visual-synthetic-" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(root, "game"); Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "live.lpr"), "[Setting]\nScrSizeX=640\nScrSizeY=480\nStartPage=main.lsc\n", Encoding.UTF8);
        var pixels = new byte[8 * 8 * 4];
        for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = 255; pixels[i + 1] = 240; pixels[i + 2] = 200; pixels[i + 3] = 255; }
        using (var image = File.Create(Path.Combine(game, "dot.png"))) StandardImageCodec.WritePng(new(8, 8, pixels), image);
        var cinema = CinemaFixture.Document(new(CinemaFixture.Particle(), 180), new(CinemaFixture.Fire(), 180));
        File.WriteAllBytes(Path.Combine(game, "movie.lcm"), cinema.OriginalBytes.ToArray());
        using (var stream = File.Create(Path.Combine(game, "regions.map")))
        using (var writer = new BinaryWriter(stream))
        { writer.Write(1); writer.Write(3); writer.Write("dot"u8); writer.Write((byte)1); foreach (int n in new[] { 0, 0, 7, 7 }) writer.Write(n); }
        File.WriteAllText(Path.Combine(game, "main.lsc"), "<?xml version=\"1.0\" encoding=\"utf-8\"?><Page><Version>200</Version><Command>" + """
            <Item Command="ParticleNew" NotUpdate="1"><Name>"snow"</Name><PR_SOURCE>"dot.png"</PR_SOURCE><PR_WIDTH>250</PR_WIDTH><PR_HEIGHT>240</PR_HEIGHT><PR_DELAY>20</PR_DELAY><PR_APPEARX>Random(250)</PR_APPEARX><PR_PARTMOTION>1</PR_PARTMOTION><PR_PARAM>1.5</PR_PARAM><PR_PARAM2>2.0</PR_PARAM2></Item>
            <Item Command="FireNew" NotUpdate="1"><Name>"fire"</Name><PR_LEFT>300</PR_LEFT><PR_TOP>20</PR_TOP><PR_ORIGWIDTH>96</PR_ORIGWIDTH><PR_ORIGHEIGHT>128</PR_ORIGHEIGHT><PR_ZOOMX>512</PR_ZOOMX><PR_ZOOMY>512</PR_ZOOMY><PR_POWER>80</PR_POWER></Item>
            <Item Command="MemoNew" NotUpdate="1"><Name>"memo"</Name><PR_LEFT>20</PR_LEFT><PR_TOP>280</PR_TOP><PR_WIDTH>260</PR_WIDTH><PR_HEIGHT>120</PR_HEIGHT><PR_COLOR>$303030</PR_COLOR><PR_FONTCOLOR>$FFFFFF</PR_FONTCOLOR><PR_TEXT>"Memo\nsecond line"</PR_TEXT></Item>
            <Item Command="MapImgNew" NotUpdate="1"><Name>"map"</Name><PR_SOURCE>"dot.png"</PR_SOURCE><PR_MAPSOURCE>"regions.map"</PR_MAPSOURCE><PR_LEFT>550</PR_LEFT><PR_TOP>200</PR_TOP></Item>
            <Item Command="WaveNew" NotUpdate="1"><Name>"wave"</Name><PR_LEFT>300</PR_LEFT><PR_TOP>300</PR_TOP><PR_WIDTH>300</PR_WIDTH><PR_HEIGHT>120</PR_HEIGHT><PR_AMP>15</PR_AMP><PR_WAVELEN>80</PR_WAVELEN><PR_DELAY>1000</PR_DELAY></Item>
            <Item Command="BoxNew" NotUpdate="1"><Name>"stripe"</Name><PR_PARENT>"wave"</PR_PARENT><PR_LEFT>100</PR_LEFT><PR_WIDTH>20</PR_WIDTH><PR_HEIGHT>120</PR_HEIGHT><PR_COLOR>$00FFFF</PR_COLOR></Item>
            <Item Command="Cinema" NotUpdate="1"><Name>"movie"</Name><PR_SOURCE>"movie.lcm"</PR_SOURCE><PR_LEFT>540</PR_LEFT><PR_TOP>20</PR_TOP></Item>
            <Item Command="ImgNew" NotUpdate="1"><Name>"trail"</Name><PR_SOURCE>"dot.png"</PR_SOURCE><PR_TOP>450</PR_TOP><PR_BLURSPAN>8</PR_BLURSPAN><PR_BLURDELAY>200</PR_BLURDELAY></Item>
            <Item Command="PropMotion" NotUpdate="1"><Name>"motion"</Name><ObjName>"trail"</ObjName><ObjProp>PR_LEFT</ObjProp><Value>600</Value><Time>1500</Time><MoveType>0</MoveType></Item>
            <Item Command="Wait"><Calc>TRUE</Calc><Time>10000</Time></Item>
            """ + "</Command></Page>", Encoding.UTF8);
        bool checkedMap = false;
        var result = GameApplication.Execute(new(game)
        {
            Hidden = true, VirtualTime = true, NoAudio = true, ExitMs = 1200, WallTimeoutMs = 30000,
            CaptureTimesMs = [250, 500, 1000], ScreenshotDirectory = Path.Combine(root, "captures"), SaveDirectory = Path.Combine(root, "saves"),
            FrameDriver = frame =>
            {
                if (checkedMap || frame.Vm.Scene.Find("map")?.ImageMap is not { } map) return;
                Assert.True(map.Regions[0].Contains(4, 4)); Assert.True(frame.Vm.ActivateMenuItem("map", 0)); checkedMap = true;
            }
        });
        Assert.Empty(result.Errors); Assert.Empty(result.Missing); Assert.True(checkedMap);
        var captures = result.Captures.Where(c => c.Kind == "timeline").ToArray(); Assert.Equal(3, captures.Length);
        Assert.Equal(3, captures.Select(c => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(c.Path)))).Distinct().Count());
        var final = StandardImageCodec.Decode(File.ReadAllBytes(captures[^1].Path));
        Assert.True(NonBlack(final, 0, 0, 250, 240) > 100); Assert.True(NonBlack(final, 300, 20, 192, 256) > 200);
        Assert.True(NonBlack(final, 300, 300, 300, 120) > 100); Assert.True(NonBlack(final, 0, 440, 640, 30) > 64);
    }

    [Fact]
    public void GeneratedKitEffectsSlotHasParticlesFireAndTrailsWithoutGaps()
    {
        RequireGpu(); string? sample = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (string.IsNullOrEmpty(sample)) Assert.Skip("Set LM_SAMPLE_GAME.");
        string root = TestArtifacts.DirectoryFor("visual-kit-" + Guid.NewGuid().ToString("N"));
        string prefix = Path.Combine(root, "runtime.bin");
        using (var input = File.OpenRead(Path.Combine(sample, "Game.exe")))
        { byte[] bytes = new byte[1977856]; input.ReadExactly(bytes); File.WriteAllBytes(prefix, bytes); }
        string kit = Path.Combine(root, "kit"); VerificationKitBuilder.Build(new(kit, prefix, sample));
        bool selected = false, saved = false;
        long started = -1; int captureIndex = 0; int[] captureTimes = [250, 500, 1000];
        var result = GameApplication.Execute(new(Path.Combine(kit, "loose"))
        {
            Hidden = true, VirtualTime = true, NoAudio = true, ExitMs = 8000, WallTimeoutMs = 30000,
            ScreenshotDirectory = Path.Combine(root, "captures"), SaveDirectory = Path.Combine(root, "saves"),
            FrameDriver = frame =>
            {
                if (!selected && frame.Vm.Scene.Find("menu") is { } menu)
                {
                    int index = menu.MenuItems.FindIndex(i => i.Name.Contains("Particle", StringComparison.OrdinalIgnoreCase));
                    Assert.True(index >= 0); Assert.True(frame.Vm.SelectMenu("menu", index)); selected = true;
                }
                if (started < 0 && frame.Vm.Scene.Find("particles") is not null) started = frame.Now;
                if (started >= 0 && captureIndex < captureTimes.Length && frame.Now - started >= captureTimes[captureIndex])
                    frame.CaptureName = "effects-" + captureTimes[captureIndex++].ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
                if (frame.Vm.GetSaveCaption(15) == "effects") { saved = true; frame.Stop = true; }
            }
        });
        Assert.Empty(result.Errors); Assert.Empty(result.Missing); Assert.True(saved);
        Assert.Equal(3, captureIndex); Assert.True(result.Captures.Count >= 3);
    }
    private static int NonBlack(RgbaImage image, int x, int y, int w, int h)
    {
        int count = 0;
        for (int row = y; row < y + h; row++) for (int col = x; col < x + w; col++)
        { int i = (row * image.Width + col) * 4; if (image.Pixels[i] + image.Pixels[i + 1] + image.Pixels[i + 2] > 40) count++; }
        return count;
    }
    private static void RequireGpu() { if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1."); }
}
