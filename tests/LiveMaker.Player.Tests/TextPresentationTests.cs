using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Tests;

public sealed class TextPresentationTests
{
    [Fact]
    public void HiddenRubyPagesKeepGeometryDuringRevealAndHistoryShowsTheName()
    {
        RequireGpu();
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("text-empty"));
        using var window = new PlayerWindow(320, 180, 320, 180, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(320, 180, 320, 180, fonts);
        var media = new GameMediaCache(files, LmEncoding.Cp932); var measurer = new VmTextMeasurer(fonts, media);
        var word = new TpWord();
        word.Decorators.Add(new() { Unknown2 = uint.MaxValue, Unknown3 = uint.MaxValue, Unknown4 = 24,
            Unknown8 = Str("MS Gothic"), Ruby = Str("にほんご"), Unknown11 = uint.MaxValue });
        word.Glyphs.Add(new VariableGlyph(true) { Expression = Str("\"名前\\n\""), Decorator = -1 });
        foreach (var c in "日本語") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())) { TextSpeed = 80 });
        foreach (var c in "の表示は途中でも移動しません。長い文章は自動で次のページになります。") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())) { Decorator = -1, TextSpeed = 30 });
        var command = new LsbCommand { Type = CommandType.TextIns, NotUpdate = 1 };
        command.Arguments["Text"] = word; command.Arguments["Target"] = ExpressionParser.Parse("\"message\""); command.Arguments["Wait"] = ExpressionParser.Parse("TRUE");
        var script = new LsbScript(); script.Commands.Add(command); var source = new MemoryScriptSource(); source.Add("main.lsb", script);
        using var vm = new LmVm(source, textMeasurer: measurer);
        var owner = vm.Scene.Create("message", SceneObjectKind.Message); owner.Set(PropertyType.PR_WIDTH, 180); owner.Set(PropertyType.PR_HEIGHT, 70);
        owner.Set(PropertyType.PR_LEFT, 10); owner.Set(PropertyType.PR_TOP, 10); owner.Set(PropertyType.PR_FONTCOLOR, 0xffffff);
        vm.RegisterHistory(owner.Name, "log"); vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        var presenter = new ScenePresenter(vm, media, measurer, fonts); var layout = measurer.Layout(owner);
        Assert.True(owner.TextPlayback!.PageCount > 1);
        Save("ruby-partial.png"); vm.Update(2000); Assert.Same(layout, measurer.Layout(owner)); Save("ruby-page.png");
        vm.AdvanceText(owner); vm.Update(4000); Assert.Equal(1, owner.TextPlayback.PageIndex); Save("automatic-page.png");
        owner.Set(PropertyType.PR_HEIGHT, 160);
        vm.ShowHistory(owner.Name, 0, 160, formatName: "log"); Assert.Contains("名前", owner.TextPlayback.VisibleText, StringComparison.Ordinal); Save("history.png");
        void Save(string name)
        {
            renderer.SetScene(presenter.Build()); renderer.Render(TimeSpan.FromMilliseconds(vm.Now));
            renderer.SavePng(Path.Combine(TestArtifacts.DirectoryFor("text-presentation"), name));
        }
    }
    [Fact]
    public void HiddenOfficialNativeSlotContinuesToTheFollowingText()
    {
        RequireGpu(); string? official = Environment.GetEnvironmentVariable("LM_OFFICIAL_DIR");
        if (string.IsNullOrEmpty(official)) Assert.Skip("Set LM_OFFICIAL_DIR for native-save continuation.");
        var result = GameApplication.Execute(new(Path.Combine(official, "mes-control", "runimage"))
        {
            LoadSlot = 0, Hidden = true, VirtualTime = true, AutoClick = true, AutoClickAfterMs = 1000,
            ExitAfterPages = 1, ExitMs = 15000, CaptureTimesMs = [800],
            ScreenshotDirectory = TestArtifacts.DirectoryFor("official-native"), SaveDirectory = TestArtifacts.DirectoryFor("official-native-saves")
        });
        Assert.Empty(result.Errors); var page = Assert.Single(result.Captures, c => c.Kind == "page");
        Assert.DoesNotContain("resource:mem:__workscr.gal", result.Missing);
        Assert.Contains(result.ResourceNotices, n => n.Kind == "restored-transient-missing" && n.Source == "mem:__workscr.gal");
        Assert.True(page.TextPixels > 50); Assert.NotEmpty(page.Text);
        Assert.All(result.Captures, c => Assert.Equal(640, StandardImageCodec.Decode(File.ReadAllBytes(c.Path)).Width));
    }
    private static LsbString Str(string value) => LsbString.FromText(value, LsbExtendedFormat.Utf8);
    private static void RequireGpu() { if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for text presentation."); }
}
