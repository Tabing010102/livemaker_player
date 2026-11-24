using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Presentation;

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
}
