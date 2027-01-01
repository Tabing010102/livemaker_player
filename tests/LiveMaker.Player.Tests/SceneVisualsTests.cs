using System.Numerics;
using LiveMaker.Core.Imaging;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Tests;

public sealed class SceneVisualsTests
{
    private static readonly RectF Box = new(0, 1, 2, 3), Other = new(1, 2, 3, 4);
    private static RgbaImage Image() => new(1, 1, [10, 20, 30, 255]);
    private static TextLayoutResult Layout() => new([], [], [], 1, Vector2.One);
    private static void Changes(PresentationItem original, params PresentationItem[] different)
    {
        var scene = new PresentationList([original]);
        Assert.True(SceneVisuals.Equal(scene, new([original with { }])));
        foreach (var item in different) Assert.False(SceneVisuals.Equal(scene, new([item])));
    }

    [Fact]
    public void ComparesBackgroundOrderCommonPropertiesAndExactFloatBits()
    {
        var solid = new SolidItem(Box, TextColor.White);
        var changed = solid with { Color = TextColor.Black };
        var scene = new PresentationList([solid, changed]);
        Assert.False(SceneVisuals.Equal(scene, scene with { Background = TextColor.White }));
        Assert.False(SceneVisuals.Equal(scene, new([solid])));
        Assert.False(SceneVisuals.Equal(scene, new([changed, solid])));
        Changes(solid, changed, solid with { Destination = Other }, solid with { Alpha = 511 }, solid with { Clip = Box },
            solid with { Transform = Matrix3x2.CreateTranslation(0, 1) }, solid with { Brightness = MathF.BitDecrement(1) },
            solid with { Destination = Box with { X = -0f } }, new SpriteItem(Image(), Box));
        Changes(solid with { Brightness = float.NaN }, solid with { Brightness = BitConverter.Int32BitsToSingle(0x7fc00001) });
    }

    [Fact]
    public void ComparesTileRunsVersionedSpritesAndEveryParticle()
    {
        var image = Image();
        var run = new TileRunItem(image, Box, Vector2.One, new(20, 30));
        Changes(run, run with { Image = Image() }, run with { First = Other }, run with { Step = new(1, 2) }, run with { End = new(21, 30) });
        var sprite = new SpriteItem(image, Box) { TextureRevision = 1 };
        Changes(sprite, sprite with { Image = Image() }, sprite with { Destination = Other }, sprite with { Source = Box },
            sprite with { Rotation = .1f }, sprite with { RotationOrigin = Vector2.One }, sprite with { TextureRevision = 2 }, sprite with { TextureRevision = null });
        var p = new ParticleSprite(image, Box, 1);
        var batch = new ParticleBatchItem([p, p]);
        Assert.True(SceneVisuals.Equal(new([batch]), new([new ParticleBatchItem([p, p])])));
        Changes(batch, new ParticleBatchItem([p]), new ParticleBatchItem([p, p with { Image = Image() }]),
            new ParticleBatchItem([p, p with { Destination = Other }]), new ParticleBatchItem([p, p with { Rotation = 2 }]));
    }

    [Fact]
    public void ComparesLinksOpacityAndNestedWaveAndCinemaLayers()
    {
        float[] opacity = [0, .5f];
        var text = new TextItem(Layout(), Vector2.One) { Opacities = opacity };
        Changes(text, text with { Layout = Layout() }, text with { Position = default }, text with { RevealProgress = 0 }, text with { HoverLink = "a" },
            text with { PressedLink = "a" }, text with { LinkColor = TextColor.White }, text with { HoverLinkColor = TextColor.Black },
            text with { Opacities = null }, text with { Opacities = [0] }, text with { Opacities = [0, .6f] });
        var wave = new WaveItem(new([text]), Box, 2, 3, 4);
        Changes(wave, wave with { Bounds = Other }, wave with { Amplitude = 1 }, wave with { Wavelength = 1 }, wave with { Phase = 1 }, wave with { Children = new([]) });
        var cinema = new CinemaTransitionItem(new([]), new([wave]), Box, 3, .2f, "a", 1, 2, true) { Mask = Image(), DurationMs = 100 };
        Changes(cinema, cinema with { Bounds = Other }, cinema with { NativeType = 2 }, cinema with { Progress = .3f }, cinema with { Source = "b" },
            cinema with { Parameter0 = 2 }, cinema with { Parameter1 = 1 }, cinema with { Reverse = false }, cinema with { Mask = Image() },
            cinema with { DurationMs = 101 }, cinema with { From = new([wave]) }, cinema with { To = new([]) });
        var scene = new PresentationList([cinema]); bool hasText = false;
        var saved = SceneVisuals.Snapshot(scene, ref hasText);
        Assert.True(hasText);
        var equivalent = text with { FromMessage = true, Opacities = [0, .5f] };
        Assert.True(SceneVisuals.Equal(saved, new([cinema with { To = new([wave with { Children = new([equivalent]) }]) }])));
        opacity[1] = 0;
        Assert.False(SceneVisuals.Equal(saved, scene));
    }
}
