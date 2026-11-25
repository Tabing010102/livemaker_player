using System.Security.Cryptography;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;
using LiveMaker.Tests.Cinema;

namespace LiveMaker.Player.Tests;

public sealed class EffectsPresentationTests
{
    [Fact]
    public void FadeStartsFromTheScriptFrontEvenWhenItWasNeverPresented()
    {
        RequireGpu(); using var window = new PlayerWindow(64, 64, 64, 64, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(64, 64, 64, 64, fonts);
        PresentationList Color(byte r, byte g, byte b) => new([new SolidItem(new(0, 0, 64, 64), new(r, g, b))]);
        renderer.SetScene(Color(0, 255, 0)); renderer.Render(TimeSpan.Zero, false);
        renderer.TransitionTo(Color(240, 0, 0), new TransitionSettings(FlipEffect.Fade), TimeSpan.FromMilliseconds(500), TimeSpan.Zero, Color(0, 0, 240));
        renderer.Render(TimeSpan.Zero, false); Assert.Equal(new byte[] { 0, 0, 240, 255 }, Pixel(renderer.Capture(), 32, 32));
        renderer.Render(TimeSpan.FromMilliseconds(250), false); Assert.Equal(new byte[] { 120, 0, 120, 255 }, Pixel(renderer.Capture(), 32, 32));
    }

    [Theory]
    [InlineData(FlipEffect.BlurWhite)]
    [InlineData(FlipEffect.BlurBlack)]
    public void ScreenBlurUsesOneSideAtATimeAndFlashesTheWholeCanvas(FlipEffect effect)
    {
        RequireGpu(); using var window = new PlayerWindow(80, 60, 80, 80, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(80, 60, 80, 80, fonts);
        PresentationList Stripes(int x) => new([new SolidItem(new(0, 0, 80, 60), new(30, 80, 190)),
            new SolidItem(new(x, 0, 7, 60), new(240, 220, 50))]);
        renderer.SetScene(Stripes(12)); renderer.Render(TimeSpan.Zero, false);
        renderer.TransitionTo(Stripes(58), new TransitionSettings(effect, DifferenceOnly: true), TimeSpan.FromMilliseconds(639), TimeSpan.Zero);
        renderer.SetScene(Stripes(32)); // even before the first presented frame, only the sharp destination can change
        RgbaImage At(int ms) { renderer.Render(TimeSpan.FromMilliseconds(ms), false); return renderer.Capture(); }

        var front = At(255); // radius 3: the pixel just outside the left stripe includes 3 stripe and 4 background texels
        Assert.Equal(new byte[] { 119, 139, 129, 255 }, Pixel(front, 11, 40)); // 32-bit blend: (120,140,130) * 255 >> 8
        Assert.Equal(new byte[] { 30, 80, 190, 255 }, Pixel(front, 60, 40)); // no silhouette of the next stripe
        var pulse = At(276); // additive/subtractive grey 80, even where both sharp images are identical
        Assert.Equal(effect == FlipEffect.BlurWhite ? new byte[] { 110, 160, 255, 255 } : new byte[] { 0, 0, 110, 255 }, Pixel(pulse, 35, 40));
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, Pixel(pulse, 35, 5)); // letterbox isn't part of the surface

        var rear = At(383);
        Assert.Equal(new byte[] { 120, 140, 130, 255 }, Pixel(rear, 57, 40));
        Assert.Equal(new byte[] { 30, 80, 190, 255 }, Pixel(rear, 34, 40));
        Assert.Equal(new byte[] { 240, 220, 50, 255 }, Pixel(At(639), 34, 40));
    }

    [Theory]
    [InlineData(FlipEffect.White)]
    [InlineData(FlipEffect.Black)]
    public void ScreenWhiteAndBlackApplySaturatedRgbToEachSide(FlipEffect effect)
    {
        RequireGpu(); using var window = new PlayerWindow(64, 64, 64, 64, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(64, 64, 64, 64, fonts);
        PresentationList old = new([new SolidItem(new(0, 0, 64, 64), new(20, 100, 240))]);
        PresentationList next = new([..old.Items, new SolidItem(new(32, 0, 32, 64), new(245, 180, 10))]);
        renderer.SetScene(old); renderer.Render(TimeSpan.Zero, false);
        renderer.TransitionTo(next, new TransitionSettings(effect, DifferenceOnly: true), TimeSpan.FromMilliseconds(511), TimeSpan.Zero);
        renderer.Render(TimeSpan.FromMilliseconds(64), false);
        Assert.Equal(effect == FlipEffect.White ? new byte[] { 84, 164, 255, 255 } : new byte[] { 0, 36, 176, 255 }, Pixel(renderer.Capture(), 16, 32));
        renderer.Render(TimeSpan.FromMilliseconds(447), false);
        Assert.Equal(effect == FlipEffect.White ? new byte[] { 255, 244, 74, 255 } : new byte[] { 181, 116, 0, 255 }, Pixel(renderer.Capture(), 48, 32));
    }

    [Fact]
    public void SameFlipUsesTheDisplayedFrameInPlayAndThePreparedFrontInALoadCallback()
    {
        RequireGpu();
        var root = TestArtifacts.DirectoryFor("flip-source");
        var game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        File.WriteAllText(Path.Combine(game, "live.lpr"), "[Setting]\nScrSizeX=64\nScrSizeY=64\nStartPage=main.lsc\n");
        void Page(string name, string commands) => File.WriteAllText(Path.Combine(game, name + ".lsc"),
            "<Page><Version>200</Version><Command>" + commands + "</Command></Page>");
        const string callFade = """<Item Command="Call"><Page>fade.lsc</Page><Calc>TRUE</Calc></Item>""";
        Page("main", """
            <Item Command="BoxNew" NotUpdate="1"><Name>"panel"</Name><PR_WIDTH>64</PR_WIDTH><PR_HEIGHT>64</PR_HEIGHT><PR_COLOR>$00FF00</PR_COLOR></Item>
            <Item Command="Wait"><Calc>TRUE</Calc><Time>64</Time></Item>
            """ + callFade + """<Item Command="Wait"><Calc>TRUE</Calc><Time>1000</Time></Item>""");
        Page("after", callFade); // The command runs in a callee, not in the marked AfterLoad frame itself.
        Page("fade", """
            <Item Command="Calc" NotUpdate="1"><Calc>SetProp("panel",PR_COLOR,$FF0000)</Calc></Item>
            <Item Command="Flip"><Wipe>1</Wipe><Time>64</Time><Act>1</Act><Delete>TRUE</Delete></Item>
            """);
        var firstFrames = new List<byte[]>(); bool saved = false, loaded = false;
        var result = GameApplication.Execute(new(game)
        {
            Hidden = true, VirtualTime = true, NoAudio = true, Frames = 60, SaveDirectory = Path.Combine(root, "saves-" + Guid.NewGuid().ToString("N")),
            FrameDriver = f =>
            {
                var vm = f.Vm;
                if (!saved && vm.Scene.Find("panel") is not null) saved = vm.SaveGame(0, "green", "after.lsb");
                if (vm.Flip is not { } flip) return;
                if (vm.Now == flip.StartMs)
                {
                    var image = ((RendererScreenCapture)vm.ScreenCapture).Renderer!.Capture();
                    firstFrames.Add(Pixel(image, image.Width / 2, image.Height / 2));
                    if (loaded) f.Stop = true;
                }
                if (!loaded && vm.Now >= flip.StartMs + flip.DurationMs) loaded = vm.LoadGame(0);
            }
        });
        Assert.Empty(result.Errors);
        Assert.Collection(firstFrames, ordinary => Assert.Equal(new byte[] { 0, 255, 0, 255 }, ordinary),
            afterLoad => Assert.Equal(new byte[] { 0, 0, 255, 255 }, afterLoad));
    }

    [Fact]
    public void StableTextRevealAndGlyphOpacityParticipateInBrightnessAndTransitions()
    {
        RequireGpu(); using var window = new PlayerWindow(320, 180, 320, 180, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(320, 180, 320, 180, fonts);
        var layout = new TextLayout(fonts).Layout([new TextRun("日本語", new() { FontFamily = "MS Gothic", Size = 28, Color = TextColor.White }) { Ruby = "にほんご" }], new(300));
        var text = new TextItem(layout, new(10, 10)) { Opacities = [1, .5f, 0] };
        renderer.SetScene(new([text])); renderer.Render(TimeSpan.Zero, false); var full = renderer.Capture();
        var dimScene = new PresentationList([text with { Brightness = 128 / 255f }]);
        renderer.SetScene(dimScene); renderer.Render(TimeSpan.Zero, false); var dim = renderer.Capture();
        Assert.True(full.Pixels.Where((v, i) => i % 4 != 3 && v > 100).Count() > 50);
        for (int i = 0; i < full.Pixels.Length; i++)
            if (i % 4 != 3) Assert.InRange((int)dim.Pixels[i], Math.Max(0, full.Pixels[i] * 128 / 255 - 1), full.Pixels[i] * 128 / 255 + 1);
        renderer.SetScene(new([])); renderer.Render(TimeSpan.Zero, false);
        renderer.TransitionTo(dimScene, FlipEffect.Fade, TimeSpan.FromSeconds(1), TimeSpan.Zero); renderer.Render(TimeSpan.FromMilliseconds(500), false);
        var middle = renderer.Capture();
        for (int i = 0; i < dim.Pixels.Length; i++)
            if (i % 4 != 3) Assert.InRange((int)middle.Pixels[i], Math.Max(0, dim.Pixels[i] / 2 - 1), dim.Pixels[i] / 2 + 1);
        renderer.SavePng(Path.Combine(TestArtifacts.DirectoryFor("effects-text"), "ruby-reveal-brightness-fade.png"));
        renderer.Render(TimeSpan.FromSeconds(1), false); Assert.Equal(dim.Pixels, renderer.Capture().Pixels);
    }

    [Fact]
    public void AllNativeWipesHaveStableEndpointsAndVisibleIntermediateFrames()
    {
        RequireGpu();
        using var window = new PlayerWindow(128, 96, 256, 224, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(128, 96, 256, 224, fonts);
        var old = Checker(false); var next = Checker(true);
        renderer.SetScene(old); renderer.Render(TimeSpan.Zero, false); var oldPixels = renderer.Capture().Pixels;
        renderer.SetScene(next); renderer.Render(TimeSpan.Zero, false); var nextPixels = renderer.Capture().Pixels;
        foreach (var effect in Enum.GetValues<FlipEffect>())
        {
            foreach (bool reverse in new[] { false, true })
            {
                renderer.SetScene(old); renderer.Render(TimeSpan.Zero, false);
                var settings = new TransitionSettings(effect, reverse, effect is FlipEffect.Small or FlipEffect.Big ? 64 : 16, 1);
                renderer.TransitionTo(next, settings, TimeSpan.FromSeconds(1), TimeSpan.Zero);
                renderer.Render(TimeSpan.Zero, false);
                var first = renderer.Capture();
                if (effect is not (FlipEffect.None or FlipEffect.Flash)) Assert.Equal(oldPixels, first.Pixels);
                var hashes = new HashSet<string>();
                foreach (int time in new[] { 250, 500, 750 })
                {
                    renderer.Render(TimeSpan.FromMilliseconds(time), false); var image = renderer.Capture();
                    hashes.Add(Convert.ToHexString(SHA256.HashData(image.Pixels)));
                    Assert.Equal(new byte[] { 0, 0, 0, 255 }, Pixel(image, 128, 4));
                    renderer.SavePng(Path.Combine(TestArtifacts.DirectoryFor("effects-grid"), $"{(int)effect:D2}-{effect}-{reverse}-{time}.png"));
                }
                if (effect != FlipEffect.None) Assert.True(hashes.Count > 1, $"{effect}/{reverse} never changed.");
                renderer.Render(TimeSpan.FromSeconds(1), false); Assert.Equal(nextPixels, renderer.Capture().Pixels);
            }
        }
    }

    [Fact]
    public void DifferenceOnlyMaskTilingOffsetAndTransparentCinemaUseTheSameCompositor()
    {
        RequireGpu(); using var window = new PlayerWindow(128, 96, 128, 96, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(128, 96, 128, 96, fonts);
        PresentationList old = new([new SolidItem(new(0, 0, 128, 96), new(200, 0, 0))]);
        PresentationList next = new([new SolidItem(new(0, 0, 128, 96), new(200, 0, 0)), new SolidItem(new(40, 30, 40, 30), new(0, 0, 200))]);
        renderer.SetScene(old); renderer.Render(TimeSpan.Zero, false);
        renderer.TransitionTo(next, new TransitionSettings(FlipEffect.MaskWhite, true, DifferenceOnly: true), TimeSpan.FromSeconds(1), TimeSpan.Zero);
        renderer.Render(TimeSpan.FromMilliseconds(500), false);
        Assert.Equal(new byte[] { 200, 0, 0, 255 }, Pixel(renderer.Capture(), 10, 10));
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, Pixel(renderer.Capture(), 50, 40));
        renderer.Render(TimeSpan.FromSeconds(1), false);

        PresentationList blue = new([new SolidItem(new(0, 0, 128, 96), new(0, 0, 200))]);
        var mask = new RgbaImage(2, 2, [255,255,255,255, 0,0,0,255, 255,255,255,255, 0,0,0,255]);
        renderer.SetScene(old); renderer.Render(TimeSpan.Zero, false);
        renderer.TransitionTo(blue, new TransitionSettings(FlipEffect.MaskFade, Mask: mask), TimeSpan.FromSeconds(1), TimeSpan.Zero);
        renderer.Render(TimeSpan.FromMilliseconds(500), false);
        Assert.Equal(Pixel(renderer.Capture(), 10, 10), Pixel(renderer.Capture(), 12, 10));
        Assert.NotEqual(Pixel(renderer.Capture(), 10, 10), Pixel(renderer.Capture(), 11, 10));
        renderer.Render(TimeSpan.FromSeconds(1), false);

        renderer.SetScene(old); renderer.Render(TimeSpan.Zero, false);
        renderer.TransitionTo(blue, new TransitionSettings(FlipEffect.Fade, Parameter0: 128), TimeSpan.FromSeconds(1), TimeSpan.Zero);
        renderer.Render(TimeSpan.FromMilliseconds(500), false);
        Assert.Equal(0, Pixel(renderer.Capture(), 10, 10)[2]); Assert.InRange(Pixel(renderer.Capture(), 100, 10)[2], 99, 101);
        renderer.Render(TimeSpan.FromSeconds(1), false);

        PresentationList empty = new([]);
        var cinema = new CinemaTransitionItem(old, empty, new(0, 0, 128, 96), 1, .5f, "", 0, 0, false) { Brightness = .5f };
        renderer.SetScene(new([new SolidItem(new(0, 0, 128, 96), new(0, 100, 0)), cinema])); renderer.Render(TimeSpan.Zero, false);
        var color = Pixel(renderer.Capture(), 50, 40);
        Assert.InRange(color[0], 49, 51); Assert.InRange(color[1], 49, 51);
    }

    [Fact]
    public void NativeBrightnessIsMultiplicativeOnComponentsCinemaAndMotionSources()
    {
        RequireGpu(); using var window = new PlayerWindow(128, 96, 128, 96, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(128, 96, 128, 96, fonts);
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("effects-brightness-game"));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", new());
        using var vm = new LmVm(scripts) { Files = files }; vm.Start("main.lsb");
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        var presenter = new ScenePresenter(vm, media, text, fonts);
        var box = vm.Scene.Create("box", SceneObjectKind.Box);
        box.Set(PropertyType.PR_WIDTH, 128); box.Set(PropertyType.PR_HEIGHT, 96); box.Set(PropertyType.PR_COLOR, 0x3264c8);
        foreach (int brightness in new[] { -1, 0, 128, 255, 999 })
        {
            vm.SetProperty("box", PropertyType.PR_BRIGHTNESS, brightness); renderer.SetScene(presenter.Build()); renderer.Render(TimeSpan.Zero, false);
            Assert.InRange(Pixel(renderer.Capture(), 50, 40)[0], Math.Max(0, Math.Clamp(brightness, 0, 255) * 200 / 255 - 1), Math.Clamp(brightness, 0, 255) * 200 / 255 + 1);
        }
        vm.Scene.Clear(); files.WriteAllBytes("mem:movie.lcm", CinemaFixture.Document(new CinemaFixture.Track(CinemaFixture.Box())).OriginalBytes.Span);
        vm.Scene.Create("movie", SceneObjectKind.Cinema); vm.SetProperty("movie", PropertyType.PR_SOURCE, "mem:movie.lcm");
        vm.SetProperty("movie", PropertyType.PR_BRIGHTNESS, 128); renderer.SetScene(presenter.Build()); renderer.Render(TimeSpan.Zero, false);
        Assert.InRange(Pixel(renderer.Capture(), 3, 4)[0], 127, 129);
        files.WriteAllBytes("mem:motion.lmt", CinemaFixture.Document(111, true, 0, default, true, new CinemaFixture.Track(CinemaFixture.Box())).OriginalBytes.Span);
        vm.SetProperty("movie", PropertyType.PR_SOURCE, "mem:motion.lmt"); Assert.Equal(255, vm.GetProperty("movie", PropertyType.PR_BRIGHTNESS).AsInt());
        vm.SetProperty("movie", PropertyType.PR_BRIGHTNESS, 0);
        Assert.All(presenter.Build().Items, item => Assert.Equal(1, item.Brightness));
        vm.Scene.Clear(); vm.Scene.Create("button", SceneObjectKind.Button);
        vm.SetProperty("button", PropertyType.PR_SOURCE, "mem:movie.lcm"); vm.SetProperty("button", PropertyType.PR_BRIGHTNESS, 128); vm.Update(0);
        Assert.NotNull(vm.Scene.Find("button")!.Control.Animation.Cinema);
        renderer.SetScene(presenter.Build()); renderer.Render(TimeSpan.Zero, false);
        Assert.InRange(Pixel(renderer.Capture(), 3, 4)[0], 127, 129);
        vm.SetProperty("button", PropertyType.PR_SOURCE, "mem:motion.lmt"); vm.SetProperty("button", PropertyType.PR_BRIGHTNESS, 0); vm.Update(0);
        vm.SetProperty("button", PropertyType.PR_PLUSX, 20);
        var motionScene = presenter.Build(); Assert.NotEmpty(motionScene.Items);
        Assert.All(motionScene.Items, item => Assert.Equal(1, item.Brightness));
        renderer.SetScene(motionScene); renderer.Render(TimeSpan.Zero, false);
        Assert.Equal(0, Pixel(renderer.Capture(), 3, 4)[0]); Assert.Equal(255, Pixel(renderer.Capture(), 23, 4)[0]);
    }

    private static PresentationList Checker(bool next) => new(Enumerable.Range(0, 48).Select(i => (PresentationItem)new SolidItem(
        new((i % 8) * 16, (i / 8) * 16, 16, 16), next ? (i % 2 == i / 8 % 2 ? new(0, 0, 180) : new(230, 230, 230)) :
        (i % 2 == i / 8 % 2 ? new(180, 0, 0) : new(0, 180, 0)))).ToArray());
    private static byte[] Pixel(RgbaImage image, int x, int y) => image.Pixels.AsSpan((y * image.Width + x) * 4, 4).ToArray();
    private static void RequireGpu() { if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for effect pixel tests."); }
}
