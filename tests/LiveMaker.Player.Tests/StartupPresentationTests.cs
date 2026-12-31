using LiveMaker.Core.Imaging;
using LiveMaker.Core.Localization;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Presentation;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

public sealed class StartupPresentationTests
{
    [Theory]
    [InlineData(0)] // left click
    [InlineData((int)KeyboardKey.Space)]
    [InlineData((int)KeyboardKey.Enter)]
    [InlineData((int)KeyboardKey.Escape)]
    public void SkipFadesFromCurrentOpacityAndGameKeepsItsOwnEpoch(int key)
    {
        var small = new RgbaImage(16, 8, new byte[512]); var large = new RgbaImage(160, 40, new byte[25600]);
        int starts = 0;
        var show = new StartupPresentation([new("a.gal"), new("b.png", 1)], 80, 60,
            path => path == "a.gal" ? small : large, message => Assert.Fail(message), () => starts++);
        SpriteItem Sprite() => Assert.IsType<SpriteItem>(Assert.Single(show.Scene!.Items));
        Assert.Equal(new RectF(32, 26, 16, 8), Sprite().Destination);
        show.Advance(150); long alpha = Sprite().Alpha;
        show.Input(LocalizationOverlay.EmptyInput with { LeftPressed = key == 0, PressedKeys = key == 0 ? [] : [key] });
        Assert.Equal(alpha, Sprite().Alpha); show.Advance(300); Assert.InRange(Sprite().Alpha, 62, 65);
        show.Advance(450); Assert.Equal(new RectF(0, 20, 80, 20), Sprite().Destination);
        show.Advance(1250); Assert.Equal(255, Sprite().Alpha); Assert.Equal(0, show.GameTime); Assert.Equal(0, starts);
        show.Advance(1552); Assert.Null(show.Scene); Assert.Equal(1, starts); Assert.Equal(0, show.GameTime);
        show.Advance(1568); Assert.Equal(16, show.GameTime);
        Assert.Equal(new SplashResult[] { new("a.gal", 450, true), new("b.png", 1100, false) }, show.Report);
        var manifest = System.Text.Json.JsonSerializer.Deserialize("""{"version":1,"language":"en","displayName":"English","splash":[{"image":"a"},{"image":"b","durationMs":99999}]}""",
            LocalizationJson.Context.TranslationManifest)!;
        Assert.Equal(new[] { 3000, 30000 }, manifest.Splash!.Select(s => s.DurationMs));
    }
}
