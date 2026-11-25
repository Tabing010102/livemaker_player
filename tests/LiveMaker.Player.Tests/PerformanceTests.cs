using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Presentation;
using System.Text.Json;

namespace LiveMaker.Player.Tests;

public sealed class PerformanceTests
{
    [Fact]
    public void ZeroBudgetRechecksOnGrowthAndBoundsTheDelayAfterPinsDisappear()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for real window/GPU tests.");
        using var window = new PlayerWindow(8, 8, 32, 32, hidden: true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(8, 8, 32, 32, fonts) { TextureBudgetBytes = 0 };
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("pinned-tiling"));
        var media = new GameMediaCache(files, LmEncoding.Cp932, 0) { ImageInvalidated = renderer.Invalidate };
        var graph = new SceneGraph(); var hidden = graph.Create("hidden", SceneObjectKind.Image, SceneGraph.BackSurface);
        byte[] payload = GalEncoder.Encode(new RgbaImage(1, 1, [1, 2, 3, 255]));
        files.WriteAllBytes("mem:hidden.gal", payload); files.WriteAllBytes("mem:shown.gal", payload);
        hidden.Set(PropertyType.PR_SOURCE, "mem:hidden.gal"); _ = media.Image("mem:hidden.gal");
        var shown = media.Image("mem:shown.gal")!;
        renderer.SetScene(new([new TileRunItem(shown, new(0, 0, 1, 1), new(1, 1), new(8, 8))])); renderer.Render(TimeSpan.Zero, false);
        bool Trim(int frame) => SceneResources.TrimIfNeeded(frame, graph, media, renderer);
        Assert.True(Trim(0)); Assert.Equal(8, media.Statistics.PinnedBytes); Assert.Equal(4, renderer.TextureStatistics.PinnedBytes);
        Assert.False(Trim(1)); Assert.Same(shown, media.Image("mem:shown.gal")); Assert.False(Trim(2));
        files.WriteAllBytes("mem:orphan.gal", payload); _ = media.Image("mem:orphan.gal");
        Assert.True(Trim(3)); Assert.Equal(8, media.Statistics.Bytes); Assert.False(Trim(4));
        graph.Delete("hidden"); renderer.SetScene(new([])); // Both kinds of pins disappear, with no new cache entry.
        Assert.True(Trim(SceneResources.PinnedRecheckFrames)); Assert.Equal(0, media.Statistics.Bytes); Assert.Equal(0, renderer.TextureStatistics.Bytes);
    }

    [Fact]
    public void FrameStatisticsUseNearestRankAndTrackLongFrames()
    {
        var stats = PerformanceLog.Distribution(Enumerable.Range(1, 100).Select(i => (double)i));
        Assert.Equal(50.5, stats.AverageMs); Assert.Equal(95, stats.P95Ms); Assert.Equal(99, stats.P99Ms); Assert.Equal(50, stats.Stalls);
    }

    [Fact]
    public void HiddenTextureBudgetProtectsActiveImagesAndReuploadsEvictedTextures()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for real window/GPU tests.");
        using var window = new PlayerWindow(64, 64, 64, 64, hidden: true);
        using var cache = new TextureCache(4);
        var a = new RgbaImage(1, 1, [255, 0, 0, 255]); var b = new RgbaImage(1, 1, [0, 255, 0, 255]);
        var first = cache.Get(a); cache.Get(b);
        cache.Trim(new HashSet<RgbaImage>([a], ReferenceEqualityComparer.Instance));
        Assert.Equal(4, cache.Statistics.Bytes); Assert.Equal(1, cache.Statistics.Evictions); Assert.Equal(first.Id, cache.Get(a).Id);
        cache.Get(b); Assert.Equal(3, cache.Statistics.Misses);
        cache.BudgetBytes = 0;
        cache.Trim(new HashSet<RgbaImage>([a, b], ReferenceEqualityComparer.Instance)); Assert.Equal(8, cache.Statistics.PinnedBytes);
        cache.Trim(new HashSet<RgbaImage>()); Assert.Equal(0, cache.Statistics.Bytes);
    }

    [Fact]
    public void AtlasRecyclingPreservesPixelsAndDoesNotThrashSingleFrameWorkingSet()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for real window/GPU tests.");
        using var window = new PlayerWindow(320, 120, 320, 120, hidden: true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(320, 120, 320, 120, fonts) { FontAtlasBudgetBytes = 0 };
        var layout = new TextLayout(fonts).Layout([new TextRun("日本語 中文 ABC", new() { FontFamily = "MS Gothic", Size = 24, OutlineWidth = 1 })], new(300));
        renderer.SetScene(new([new TextItem(layout, new(4, 4))]));
        byte[]? expected = null;
        for (int frame = 0; frame < 5; frame++)
        {
            renderer.BeginFrame(); renderer.Render(TimeSpan.Zero, false);
            var pixels = renderer.Capture().Pixels;
            if (expected is null) expected = pixels; else Assert.Equal(expected, pixels);
            renderer.EndFrame();
        }
        Assert.True(renderer.FontAtlasStatistics.Evictions > 0);
        Assert.Equal(renderer.FontAtlasStatistics.Entries, renderer.FontAtlasStatistics.Evictions);
    }

    [Fact]
    public void VirtualIdleCensusHasReproducibleFrameAndInvalidatesEvenARecentlyUsedTexture()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for hidden GPU tests.");
        using var window = new PlayerWindow(8, 8, 32, 32, hidden: true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("idle-texture")); files.WriteAllBytes("mem:idle.gal", GalEncoder.Encode(new(1, 1, [37, 0, 0, 255])));
        int Run()
        {
            var clock = new CacheLifetime { FrameMilliseconds = 0, IdleSeconds = 5 };
            using var renderer = new PresentationRenderer(8, 8, 32, 32, fonts, clock);
            var media = new GameMediaCache(files, LmEncoding.Cp932, lifetime: clock) { ImageInvalidated = renderer.Invalidate };
            var image = media.Image("mem:idle.gal")!; var graph = new SceneGraph();
            for (int frame = 0; frame < 400; frame++)
            {
                clock.FrameMilliseconds = frame * 20L;
                if (frame == 240) // GPU used at 4.8s, but neither the drawn scene nor the source is retained at census.
                {
                    renderer.SetScene(new([new TileRunItem(image, new(0, 0, 1, 1), new(1, 1), new(8, 8))])); renderer.Render(TimeSpan.Zero, false);
                    Assert.Equal(1, renderer.TextureStatistics.Entries); renderer.SetScene(new([]));
                }
                if (!SceneResources.TrimIfNeeded(frame, graph, media, renderer) || media.Statistics.Entries != 0) continue;
                Assert.Equal(1, media.Statistics.Evictions); Assert.Equal(0, renderer.TextureStatistics.Entries);
                Assert.Equal(0, renderer.TextureStatistics.Evictions); // Removed by the image callback, too young to expire itself.
                Assert.Equal(image.Pixels, media.Image("mem:idle.gal")!.Pixels); return frame;
            }
            return -1;
        }
        Assert.Equal(300, Run()); Assert.Equal(300, Run()); // deadline at frame 250, first periodic trim at 300
    }

    [Fact]
    public void EntireIdleAtlasIsReleasedAndTheNextDrawRebuildsIdenticalPixels()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for hidden GPU tests.");
        var time = new CacheLifetime { FrameMilliseconds = 0, IdleSeconds = 5 };
        using var window = new PlayerWindow(320, 120, 320, 120, hidden: true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(320, 120, 320, 120, fonts, time);
        Assert.Equal(16 * CacheBudgets.MiB, renderer.FontAtlasBudgetBytes);
        var layout = new TextLayout(fonts).Layout([new TextRun("日本語 中文 ABC", new() { FontFamily = "MS Gothic", Size = 24 })], new(300));
        var page = new PresentationList([new TextItem(layout, new(4, 4))]);
        void Draw(PresentationList scene) { renderer.BeginFrame(); renderer.SetScene(scene); renderer.Render(TimeSpan.Zero, false); renderer.EndFrame(); }
        Draw(page); var pixels = renderer.Capture().Pixels; int pages = renderer.FontAtlasStatistics.Entries; Assert.True(pages > 0);
        time.FrameMilliseconds = 4900; Draw(page); time.FrameMilliseconds = 5000; Draw(new([])); renderer.TrimIdleAtlases();
        Assert.Equal(pages, renderer.FontAtlasStatistics.Entries);
        time.FrameMilliseconds = 9900; renderer.TrimIdleAtlases(); Assert.Equal(0, renderer.FontAtlasStatistics.Entries); Assert.Equal(pages, renderer.FontAtlasStatistics.Evictions);
        Draw(page); Assert.Equal(pixels, renderer.Capture().Pixels);
    }

    [Fact]
    public void HiddenFrameLoopUsesVirtualSecondsAndRedrawsTheSameImageWithEvictionOnOrOff()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for hidden GPU tests.");
        string root = TestArtifacts.DirectoryFor("idle-frame-clock"), game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        var script = new LsbScript(); var wait = new LsbCommand { Type = CommandType.Wait, NotUpdate = 1 };
        wait.Arguments["Time"] = ExpressionParser.Parse("60000"); wait.Arguments["Calc"] = ExpressionParser.Parse("TRUE"); wait.Arguments["StopEvent"] = ExpressionParser.Parse("FALSE");
        script.Commands.Add(wait); File.WriteAllBytes(Path.Combine(game, "ゲームメイン.lsb"), script.Write());
        File.WriteAllBytes(Path.Combine(game, "test.gal"), GalEncoder.Encode(new(1, 1, [192, 77, 11, 255])));
        byte[]? expected = null;
        foreach (int idle in new[] { 0, 5 })
        {
            string work = Path.Combine(root, idle == 0 ? "off" : "on"), perf = Path.Combine(work, "perf.jsonl");
            var result = GameApplication.Execute(new(game)
            {
                Hidden = true, VirtualTime = true, FrameMs = 100, Frames = 122, NoAudio = true, MidiBank = "none", Width = 64, Height = 64,
                PerfLog = perf, CacheIdleSeconds = idle, SaveDirectory = Path.Combine(work, "saves"), ScreenshotDirectory = work,
                FrameDriver = f =>
                {
                    if (f.Now is 0 or 12100)
                    {
                        var sprite = f.Vm.Scene.Create("sprite", SceneObjectKind.Image);
                        sprite.Set(PropertyType.PR_SOURCE, "test.gal"); sprite.Set(PropertyType.PR_WIDTH, 800); sprite.Set(PropertyType.PR_HEIGHT, 600);
                        if (f.Now != 0) f.CaptureName = "restored";
                    }
                    if (f.Now == 100) f.Vm.Scene.Delete("sprite"); // Unpinned at frame 60, eligible at frame 120.
                }
            });
            Assert.Empty(result.Errors); var capture = Assert.Single(result.Captures); Assert.Equal(12100, capture.TimeMs);
            var pixels = LiveMaker.Core.Formats.Image.StandardImageCodec.Decode(File.ReadAllBytes(capture.Path)).Pixels;
            Assert.Contains((byte)192, pixels); if (expected is null) expected = pixels; else Assert.Equal(expected, pixels);
            var cache = JsonSerializer.Deserialize(File.ReadLines(perf).Last(), PerformanceJsonContext.Default.PerformanceRecord)!.Caches!["images"];
            Assert.Equal(idle == 0 ? 0 : 1, cache.Evictions); Assert.Equal(idle == 0 ? 1 : 2, cache.Misses);
        }
    }
}
