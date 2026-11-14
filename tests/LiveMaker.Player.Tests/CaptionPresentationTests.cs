using System.Numerics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Tests;

public sealed class CaptionPresentationTests
{
    [Fact]
    public void HiddenOfficialCgThumbnailsFinishBothAxesAndPageCaptionUsesImageFont()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        var official = Environment.GetEnvironmentVariable("LM_OFFICIAL_DIR");
        if (string.IsNullOrEmpty(official)) Assert.Skip("Set LM_OFFICIAL_DIR.");
        var directory = TestArtifacts.DirectoryFor("caption-official");
        bool checkedScene = false, selected = false;
        long selectedAt = 0;
        var result = GameApplication.Execute(new(Path.Combine(official, "mes-control", "runimage"))
        {
            Hidden = true, VirtualTime = true, NoAudio = true, ExitMs = 20000,
            ScreenshotDirectory = directory, SaveDirectory = Path.Combine(directory, "saves-" + Guid.NewGuid().ToString("N")),
            FrameDriver = frame =>
            {
                if (!selected)
                {
                    var menu = frame.Vm.Scene.Objects.FirstOrDefault(o => o.MenuItems.Any(i => i.Name == "ＣＧモード"));
                    if (menu is not null) { selected = frame.Vm.ActivateMenuItem(menu.Name, menu.MenuItems.FindIndex(i => i.Name == "ＣＧモード")); selectedAt = frame.Now; }
                    return;
                }
                if (frame.Now - selectedAt < 6000 || frame.Vm.Scene.Find("CGサムネイル0") is not { } image) return;
                checkedScene = true;
                Assert.Equal(1, image.Get(PropertyType.PR_FLOATZOOMX).AsFloat());
                Assert.Equal(1, image.Get(PropertyType.PR_FLOATZOOMY).AsFloat());
                var page = frame.Vm.Scene.Find("ページキャプション")!;
                File.WriteAllText(Path.Combine(directory, "caption-properties.json"), System.Text.Json.JsonSerializer.Serialize(
                    frame.Vm.Scene.Objects.Where(o => o.Kind == SceneObjectKind.CgCaption).Select(o => new { o.Name,
                        Props = o.Properties.ToDictionary(p => p.Key.ToString(), p => p.Value.AsString()) }),
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                Assert.Equal("1", page.Get(PropertyType.PR_TEXT).AsString());
                Assert.Equal(page.Get(PropertyType.PR_GLYPHWIDTH).AsInt(), frame.Vm.GetProperty(page.Name, PropertyType.PR_WIDTH).AsInt());
                frame.CaptureName = "cg-mode"; frame.Stop = true;
            }
        });
        Assert.True(checkedScene); Assert.Empty(result.Errors);
    }

    [Fact]
    public void CaptionMeasurementsAndHitsUseUnwrappedTextAndInvalidateOnFontChange()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("caption-empty"));
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        using var vm = new LmVm(new MemoryScriptSource(), textMeasurer: text);
        var caption = vm.Scene.Create("caption", SceneObjectKind.Caption);
        caption.Set(PropertyType.PR_TEXT, "説明を表示します\r\n短文"); caption.Set(PropertyType.PR_HALIGN, 2);
        var layout = text.Layout(caption); Assert.Equal(2, layout.Lines.Count);
        Assert.True(layout.Size.X > 100); Assert.InRange(layout.Size.Y, 20, 100);
        Assert.Equal((int)MathF.Ceiling(layout.Size.X), vm.GetProperty(caption.Name, PropertyType.PR_WIDTH).AsInt());
        Assert.True(layout.Elements[^1].Position.X > layout.Elements[1].Position.X);
        var presenter = new ScenePresenter(vm, media, text, fonts); presenter.Build();
        Assert.Equal(vm.GetProperty(caption.Name, PropertyType.PR_WIDTH).AsInt(), Assert.Single(presenter.Hits).Bounds.Width);
        text.FontOverride = "Microsoft YaHei"; Assert.NotSame(layout, text.Layout(caption));
    }

    [Fact]
    public void HiddenCaptionsDrawAutomaticTextBoundsAndExactRowMajorAtlasCells()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for caption pixels.");
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("caption-empty"));
        using var window = new PlayerWindow(240, 100, 240, 100, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(240, 100, 240, 100, fonts);
        var pixels = new byte[8 * 8 * 4];
        for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
        {
            int cell = y / 4 * 2 + x / 4, offset = (y * 8 + x) * 4;
            pixels[offset + cell % 3] = 255; pixels[offset + 3] = 255;
        }
        files.WriteAllBytes("mem:atlas.gal", GalEncoder.Encode(new RgbaImage(8, 8, pixels)));
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        using var vm = new LmVm(new MemoryScriptSource(), textMeasurer: text) { Files = files };
        var caption = vm.Scene.Create("caption", SceneObjectKind.Caption);
        caption.Set(PropertyType.PR_LEFT, 10); caption.Set(PropertyType.PR_TOP, 10);
        caption.Set(PropertyType.PR_FONTCOLOR, 0xffffff); caption.Set(PropertyType.PR_TEXT, "説明 日本語");
        var cg = vm.Scene.Create("cg", SceneObjectKind.CgCaption);
        vm.SetProperty(cg.Name, PropertyType.PR_SOURCE, "mem:atlas.gal");
        cg.Set(PropertyType.PR_LEFT, 10); cg.Set(PropertyType.PR_TOP, 60);
        cg.Set(PropertyType.PR_GLYPHWIDTH, 4); cg.Set(PropertyType.PR_GLYPHHEIGHT, 4);
        cg.Set(PropertyType.PR_MAPTEXT, "0123"); cg.Set(PropertyType.PR_TEXT, "210");
        var presenter = new ScenePresenter(vm, media, text, fonts);
        renderer.SetScene(presenter.Build()); renderer.Render(TimeSpan.Zero);
        var image = renderer.Capture();
        Assert.True(Enumerable.Range(10, 38).Sum(y => Enumerable.Range(10, 200).Count(x => image.Pixels[(y * 240 + x) * 4] > 0)) > 80);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, image.Pixels.AsSpan((61 * 240 + 11) * 4, 4).ToArray());
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, image.Pixels.AsSpan((61 * 240 + 15) * 4, 4).ToArray());
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, image.Pixels.AsSpan((61 * 240 + 19) * 4, 4).ToArray());
        renderer.SavePng(Path.Combine(TestArtifacts.DirectoryFor("captions"), "caption-and-atlas.png"));
        text.FontOverride = "Microsoft YaHei"; renderer.SetScene(presenter.Build()); renderer.Render(TimeSpan.Zero);
        Assert.Equal(image.Pixels.AsSpan(60 * 240 * 4, 4 * 240 * 4).ToArray(), renderer.Capture().Pixels.AsSpan(60 * 240 * 4, 4 * 240 * 4).ToArray());
    }
}
