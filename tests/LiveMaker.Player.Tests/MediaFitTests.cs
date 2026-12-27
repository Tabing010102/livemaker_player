using LiveMaker.Core.Archive;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Tests;

public sealed class MediaFitTests
{
    [Fact]
    public void AssetPackOptionPreservesDeclaredPriorityOrder()
    {
        var options = PlayerCommandLine.Parse(["game", "--asset-pack", "first", "--asset-pack", "second"]);
        Assert.Equal([Path.GetFullPath("first"), Path.GetFullPath("second")], options.AssetPacks);
    }

    [Fact]
    public void AssetPacksPersistWithPerGamePlayerSettings()
    {
        string root = TestArtifacts.DirectoryFor("asset-settings");
        string pack = Directory.CreateDirectory(Path.Combine(root, "pack")).FullName;
        var options = new GameOptions("game");
        var settings = PlayerFontSettings.ForGame(options, root, _ => { }, _ => { }, ConsoleLocale.Create("en"));
        Assert.NotNull(settings);
        settings!.RememberAssetPacks([pack]);
        var restored = PlayerFontSettings.ForGame(options, root, _ => { }, _ => { }, ConsoleLocale.Create("en"));
        Assert.Equal([pack], restored!.RestoreAssetPacks());
    }

    [Fact]
    public void ContainCentersWithoutChangingAspectRatio()
    {
        var result = MediaFit.Compute(new RectF(10, 20, 400, 300), 1600, 600, MediaFitMode.Contain);
        Assert.Equal(400, result.Destination.Width);
        Assert.Equal(150, result.Destination.Height);
        Assert.Equal(10, result.Destination.X);
        Assert.Equal(95, result.Destination.Y);
        Assert.InRange(result.Destination.X, 10, 410 - result.Destination.Width);
        Assert.InRange(result.Destination.Y, 20, 320 - result.Destination.Height);
    }

    [Fact]
    public void CoverUsesCenteredSourceCrop()
    {
        var result = MediaFit.Compute(new RectF(0, 0, 400, 300), 1600, 600, MediaFitMode.Cover);
        Assert.Equal(new RectF(0, 0, 400, 300), result.Destination);
        Assert.Equal(800, result.Source.Width);
        Assert.Equal(600, result.Source.Height);
        Assert.Equal(400, result.Source.X);
        Assert.Equal(0, result.Source.Y);
    }

    [Fact]
    public void NativeUsesReplacementDimensions()
    {
        var result = MediaFit.Compute(new RectF(4, 6, 100, 80), 1600, 900, MediaFitMode.Native);
        Assert.Equal(new RectF(4, 6, 1600, 900), result.Destination);
        Assert.Equal(new RectF(0, 0, 1600, 900), result.Source);
    }
}
