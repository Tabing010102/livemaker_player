using LiveMaker.Core.Imaging;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Tests;

public sealed class RenderCacheTests
{
    private static void RequireGpu()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for hidden GPU tests.");
    }

    [Fact]
    public void DirectDrawMatchesThePassThroughShaderAndRetainsFinalAcrossCacheHits()
    {
        RequireGpu();
        using var window = new PlayerWindow(40, 24, 80, 56, true);
        using var fonts = new FontProvider(new());
        using var renderer = new PresentationRenderer(40, 24, 80, 56, fonts);
        var image = new RgbaImage(2, 1, [210, 17, 60, 255, 16, 211, 38, 190]);
        var bounds = new RectF(0, 0, 40, 24);
        PresentationList Scene() => new([new SolidItem(bounds, new(25, 32, 41)),
            new TileRunItem(image, new(.5f, 0, 6, 4), new(5, 4), new(40, 24)) { Alpha = 146, Brightness = .54f },
            new SpriteItem(image, new(7, 6, 21, 12)) { Rotation = .2f, Clip = new(9, 5, 18, 12) }]);
        // An opaque, full-viewport Cinema layer still takes the original ComposeTransition path.
        var reference = renderer.CaptureScene(new([new CinemaTransitionItem(new([]), Scene(), bounds, 0, 1, "", 0, 0, false)]));
        renderer.SetScene(Scene()); renderer.Render(default, false);
        Assert.True(renderer.LastRenderUpdatedFinal);
        Assert.Equal(reference.Pixels, renderer.Capture().Pixels);
        long count = renderer.DrawnSceneCount;
        renderer.Resize(80, 56); renderer.SetScene(Scene()); renderer.Render(default, false);
        Assert.False(renderer.LastRenderUpdatedFinal); Assert.Equal(count, renderer.DrawnSceneCount);
        Assert.Equal(reference.Pixels, renderer.Capture().Pixels);
        var blank = renderer.CaptureScene(new([]));
        renderer.RestoreDisplayedFrame(blank); Assert.Equal(blank.Pixels, renderer.Capture().Pixels);
        renderer.Render(default, false); Assert.True(renderer.LastRenderUpdatedFinal); Assert.Equal(reference.Pixels, renderer.Capture().Pixels);
        renderer.TransitionTo(Scene(), FlipEffect.None, default, default); renderer.Render(default, false); Assert.True(renderer.LastRenderUpdatedFinal);
        renderer.TransitionTo(new([]), FlipEffect.Fade, TimeSpan.FromSeconds(1), default);
        var frozen = renderer.CaptureTransition()!;
        renderer.Render(default, false); Assert.Equal(reference.Pixels, renderer.Capture().Pixels);
        renderer.Render(TimeSpan.FromSeconds(1), false); Assert.True(renderer.LastRenderUpdatedFinal); Assert.Equal(blank.Pixels, renderer.Capture().Pixels);
        renderer.Render(TimeSpan.FromSeconds(2), false); Assert.False(renderer.LastRenderUpdatedFinal);
        renderer.RestoreTransition(frozen); renderer.Render(default, false); Assert.Equal(reference.Pixels, renderer.Capture().Pixels);
        renderer.Render(TimeSpan.FromSeconds(1), false); Assert.Equal(blank.Pixels, renderer.Capture().Pixels);
        renderer.Resize(81, 57); renderer.Render(default, false); Assert.True(renderer.LastRenderUpdatedFinal); Assert.Equal(81, renderer.Capture().Width);
    }

    [Fact]
    public void ImageChangesEvictionAndGameLayerExchangePreserveIndependentHistory()
    {
        RequireGpu();
        using var window = new PlayerWindow(16, 16, 32, 32, true);
        using var fonts = new FontProvider(new());
        using var renderer = new PresentationRenderer(16, 16, 32, 32, fonts) { TextureBudgetBytes = 0 };
        var image = new RgbaImage(1, 1, [12, 0, 0, 255]);
        var sprite = new SpriteItem(image, new(0, 0, 16, 16)) { TextureRevision = 1 };
        PresentationItem[] items = [sprite];
        var game = new PresentationList(items);
        var overlay = new PresentationList([]) { Background = TextColor.White };
        void Draw(bool main, bool layer)
        {
            long count = renderer.DrawnSceneCount;
            renderer.SetGameLayer(game, true, null, default, default, null); renderer.SetScene(overlay);
            renderer.Render(default, false); renderer.RenderGameLayer(default, true);
            Assert.Equal(main, renderer.LastRenderUpdatedFinal);
            Assert.Equal(count + (main ? 1 : 0) + (layer ? 1 : 0), renderer.DrawnSceneCount);
            Assert.Equal(image.Pixels[0], renderer.CaptureGameLayer().Pixels[0]); Assert.Equal(255, renderer.Capture().Pixels[0]);
        }
        Draw(true, true); Draw(false, false);
        image.Pixels[0] = 42; items[0] = sprite with { TextureRevision = 2 }; Draw(false, true);
        image.Pixels[0] = 77; renderer.Invalidate(image); Draw(true, true);
        renderer.TrimTextures(new(ReferenceEqualityComparer.Instance)); Draw(false, false);
        renderer.CaptureScene(new([sprite with { Image = new(1, 1, [4, 5, 6, 255]) }]));
        renderer.TrimTextures(new(ReferenceEqualityComparer.Instance)); Assert.Equal(1, renderer.TextureStatistics.Evictions);
        Draw(true, true); Draw(false, false);
        renderer.RenderGameLayer(default, false); renderer.SetScene(game); renderer.Render(default, false);
        Assert.True(renderer.LastRenderUpdatedFinal); Assert.Equal(77, renderer.Capture().Pixels[0]);
    }

    [Fact]
    public void NestedTextKeepsAtlasAliveAndRedrawsAfterBudgetAndIdleResets()
    {
        RequireGpu();
        var clock = new CacheLifetime { FrameMilliseconds = 0, IdleSeconds = 5 };
        using var window = new PlayerWindow(160, 60, 160, 60, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(160, 60, 160, 60, fonts, clock) { FontAtlasBudgetBytes = 0 };
        var layout = new TextLayout(fonts).Layout([new TextRun("ABC", new() { FontFamily = "MS Gothic", Size = 24 })], new(150));
        var bounds = new RectF(0, 0, 160, 60);
        var wave = new WaveItem(new([new TextItem(layout, new(5, 5))]), bounds, 1, 20, .2f);
        renderer.SetScene(new([new CinemaTransitionItem(new([wave]), new([]), bounds, 1, 0, "", 0, 0, false)]));
        void Draw(bool changed)
        {
            renderer.BeginFrame(); renderer.Render(default, false); renderer.EndFrame();
            Assert.Equal(changed, renderer.LastRenderUpdatedFinal);
        }
        Draw(true); var pixels = renderer.Capture().Pixels; long uploads = renderer.FontAtlasStatistics.Misses;
        Draw(true); Assert.True(renderer.FontAtlasStatistics.Misses > uploads); Assert.Equal(pixels, renderer.Capture().Pixels);
        clock.FrameMilliseconds = 4900; Draw(false);
        clock.FrameMilliseconds = 5000; renderer.TrimIdleAtlases(); Assert.True(renderer.FontAtlasStatistics.Entries > 0);
        clock.FrameMilliseconds = 9900; renderer.TrimIdleAtlases(); Assert.Equal(0, renderer.FontAtlasStatistics.Entries);
        Draw(true); Assert.Equal(pixels, renderer.Capture().Pixels);
    }
}
