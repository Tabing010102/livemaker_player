using System.Numerics;
using System.Runtime.InteropServices;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
using LiveMaker.Media.Audio;
using LiveMaker.Media.Text;
using LiveMaker.Player.Audio;
using LiveMaker.Player.Presentation;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

public sealed class PresentationTests
{
    [Fact]
    public void TileRunMatchesIndividualFilteredQuadsIncludingOverlapsAndNestedSurfaces()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for real window/GPU tests.");
        using var window = new PlayerWindow(40, 24, 65, 41, hidden: true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(40, 24, 65, 41, fonts);
        var image = new RgbaImage(2, 2, [210, 15, 60, 255, 10, 210, 30, 190, 0, 55, 220, 140, 120, 100, 60, 40]);
        var run = new TileRunItem(image, new(-2.5f, .25f, 6, 3), new(4.25f, 4), new(36, 21))
        { Clip = new(1.5f, 3, 31, 13), Alpha = 141, Brightness = .62f, Transform = Matrix3x2.CreateTranslation(.75f, 1) };
        foreach (var batch in new[] { run, run with { Alpha = 388 } })
        {
            var sprites = new List<PresentationItem>();
            for (float y = .25f; y < 21; y += 4)
                for (float x = -2.5f; x < 36; x += 4.25f)
                    sprites.Add(new SpriteItem(image, new(x, y, 6, 3)) { Clip = batch.Clip, Alpha = batch.Alpha, Brightness = batch.Brightness, Transform = batch.Transform });
            PresentationList Nested(List<PresentationItem> tiles) => new([
                new SolidItem(new(0, 0, 40, 24), new(25, 31, 48)),
                new WaveItem(new(tiles), new(0, 0, 40, 24), 1.25f, 12, .2f),
                new SolidItem(new(7, 5, 9, 4), new(68, 55, 26)) { Alpha = 170 }]);
            var expected = renderer.CaptureScene(Nested(sprites));
            var scene = Nested([batch]);
            var pinned = new HashSet<RgbaImage>(ReferenceEqualityComparer.Instance);
            SceneResources.Images(scene, pinned); Assert.Same(image, Assert.Single(pinned));
            var actual = renderer.CaptureScene(scene);
            Assert.Equal(expected.Pixels, actual.Pixels);
            Assert.False(actual.Pixels.AsSpan().SequenceEqual(renderer.CaptureScene(Nested([])).Pixels));
        }
    }

    [Fact]
    public void LetterboxingMapsInputWithoutClampingBlackBars()
    {
        var viewport = Viewport.Fit(320, 180, 640, 480);
        Assert.Equal(2, viewport.Scale); Assert.Equal(60, viewport.Y);
        Assert.Equal(new Vector2(10, 20), viewport.ToLogical(new(20, 100)));
        Assert.False(viewport.Contains(new(320, 20)));
        Assert.Equal(new Vector2(20, 100), viewport.ToOutput(new(10, 20)));
    }

    [Fact]
    public void HiddenWindowCompositesTransitionsTextInputAndAudio()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for real window/GPU tests.");
        using var window = new PlayerWindow(320, 180, 640, 480, hidden: true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(320, 180, 640, 480, fonts);
        Assert.True(Raylib.IsWindowHidden());
        var sprite = new RgbaImage(4, 4, Enumerable.Range(0, 16).SelectMany(i =>
            i % 4 >= 2 && i / 4 >= 2 ? new byte[] { 255, 255, 255, 255 } : new byte[] { 255, 0, 0, 255 }).ToArray());
        var scene = new PresentationList([
            new SolidItem(new(20, 20, 100, 60), new(200, 100, 50)) { Alpha = 128, Brightness = .5f },
            new SolidItem(new(180, 20, 100, 60), new(20, 30, 40)),
            new SolidItem(new(180, 20, 100, 60), new(40, 50, 60)) { Alpha = 511 },
            new SolidItem(new(20, 120, 40, 40), new(0, 228, 48)),
            new SpriteItem(new(1, 1, [200, 100, 50, 128]), new(65, 120, 25, 40)),
            new SpriteItem(sprite, new(100, 120, 40, 40), new(2, 2, 2, 2)) { Clip = new(100, 120, 20, 40) }
        ]) { Background = new(40, 60, 80) };
        renderer.SetScene(scene); renderer.Render(TimeSpan.Zero);
        var image = renderer.Capture();
        Pixel(image, 320, 20, 0, 0, 0); Pixel(image, 300, 260, 40, 60, 80);
        Pixel(image, 80, 140, 70, 55, 53); Pixel(image, 440, 140, 60, 80, 100);
        Pixel(image, 80, 340, 0, 228, 48);
        Pixel(image, 150, 340, 120, 80, 65);
        Pixel(image, 220, 340, 255, 255, 255); Pixel(image, 260, 340, 40, 60, 80);
        string png = Path.Combine(TestArtifacts.DirectoryFor("presentation"), "hidden-presentation.png"); renderer.SavePng(png);
        Assert.Equal(image.Pixels, StandardImageCodec.Decode(File.ReadAllBytes(png)).Pixels);

        var blue = new PresentationList([]) { Background = new(0, 0, 200) };
        var red = new PresentationList([]) { Background = new(200, 0, 0) };
        foreach (var effect in new[] { FlipEffect.None, FlipEffect.Fade, FlipEffect.White, FlipEffect.Black, FlipEffect.Flash })
        {
            renderer.SetScene(red); renderer.Render(TimeSpan.Zero, false);
            renderer.TransitionTo(blue, effect, TimeSpan.FromSeconds(1), TimeSpan.Zero);
            renderer.Render(TimeSpan.FromSeconds(.5), false);
            var middle = renderer.Capture();
            switch (effect)
            {
                case FlipEffect.Fade: Pixel(middle, 320, 240, 100, 0, 100); break;
                case FlipEffect.White: Pixel(middle, 320, 240, 255, 255, 255); break;
                case FlipEffect.Black: Pixel(middle, 320, 240, 0, 0, 0); break;
                case FlipEffect.Flash: Pixel(middle, 320, 240, 128, 128, 228); break;
                default: Pixel(middle, 320, 240, 0, 0, 200); break;
            }
            Pixel(middle, 320, 20, 0, 0, 0);
            renderer.Render(TimeSpan.FromSeconds(1), false); Pixel(renderer.Capture(), 320, 240, 0, 0, 200);
        }

        var layout = new TextLayout(fonts).Layout([
            new TextRun("日本語と中文", new() { FontFamily = "ＭＳ ゴシック", Size = 24, OutlineWidth = 1 }) { Ruby = "にほんご" },
            new TextRun(" 你好世界", new() { FontFamily = "微软雅黑", Size = 24, Color = new(120, 255, 120), ShadowOffset = new(2, 2) })
        ], new(300, OutputScale: 2));
        renderer.SetScene(new([new TextItem(layout, new(10, 10))])); renderer.Render(TimeSpan.Zero);
        var textImage = renderer.Capture();
        Assert.True(textImage.Pixels.Where((_, i) => i % 4 != 3).Count(v => v != 0) > 1000);
        Assert.All(textImage.Pixels.Where((_, i) => i % 4 == 3), a => Assert.Equal(255, a));
        renderer.SavePng(Path.Combine(TestArtifacts.DirectoryFor("presentation"), "hidden-text.png"));

        if (OperatingSystem.IsWindows())
        {
            string expected = new string('中', 32) + "𠀀😀";
            foreach (char ch in expected) SendMessageW(window.Handle, 0x102, ch, 0);
            Assert.Equal(expected, window.ReadInput().Text);
            SendMessageW(window.Handle, 0x102, '\ud840', 0);
            Assert.Empty(window.ReadInput().Text);
            SendMessageW(window.Handle, 0x102, '\udc00', 0);
            Assert.Equal("𠀀", window.ReadInput().Text);
            window.SetTextCaret(new(20, 20), 24);
        }

        var mixer = new AudioMixer(); mixer.Play("silent-clock", AudioClip.Silence(48000, 48000));
        using (var audio = new RaylibAudioOutput(mixer))
        {
            Raylib.SetTargetFPS(60);
            for (int frame = 0; frame < 20; frame++) renderer.Render(TimeSpan.FromSeconds(frame / 60.0));
            Assert.True(mixer.GetState("silent-clock")!.Position > TimeSpan.Zero);
            Assert.Equal(0, RaylibAudioOutput.CallbackFailures);
        }
    }

    private static void Pixel(RgbaImage image, int x, int y, int r, int g, int b)
    {
        int p = (y * image.Width + x) * 4;
        Assert.InRange((int)image.Pixels[p], r - 2, r + 2); Assert.InRange((int)image.Pixels[p + 1], g - 2, g + 2);
        Assert.InRange((int)image.Pixels[p + 2], b - 2, b + 2); Assert.Equal(255, image.Pixels[p + 3]);
    }

    [DllImport("user32.dll")] private static extern nint SendMessageW(nint hwnd, uint message, nuint wParam, nint lParam);
}
