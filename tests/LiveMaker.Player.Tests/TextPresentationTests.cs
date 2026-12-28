using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Presentation;
using System.Numerics;
using System.Text;

namespace LiveMaker.Player.Tests;

public sealed class TextPresentationTests
{
    [Fact]
    public void ReplacementGlyphsWithAccentsDescendersAndRubyFitTheMessageViewport()
    {
        RequireGpu(); var catalog = SystemFontCatalog.ScanSystem();
        if (catalog.Find("MS Gothic") is null || catalog.Find("SimHei") is null || catalog.Find("Source Han Sans SC") is null)
            Assert.Skip("Requires MS Gothic, SimHei and Source Han Sans SC.");
        using var window = new PlayerWindow(320, 96, 320, 96, true); using var fonts = new FontProvider(catalog);
        using var renderer = new PresentationRenderer(320, 96, 320, 96, fonts);
        foreach (string face in new[] { "SimHei", "Source Han Sans SC" })
        {
            var style = new TextStyle { ScriptFont = "MS Gothic", FontFamily = face, FixedPitch = true, Size = 18 };
            var cjkLayout = new TextLayout(fonts).Layout([new TextRun("漢字", style) { Ruby = "かんじ" }], new(160));
            var cjkItem = new TextItem(cjkLayout, new(16, 16));
            byte[] Draw(TextItem t) { renderer.SetScene(new([t])); renderer.Render(TimeSpan.Zero, false); return renderer.Capture().Pixels; }
            var cjk = Draw(cjkItem); Assert.Contains(cjk.Where((_, i) => i % 4 != 3), channel => channel > 128);
            var cjkFramed = Draw(cjkItem with { Clip = new(16, 16, 160, cjkLayout.Size.Y) });
            Assert.Equal(cjk, cjkFramed);
            if (face == "SimHei")
            {
                var fullLayout = new TextLayout(fonts).Layout([new TextRun("漢字", style) { Ruby = "かんじ" }, new TextRun("ÅÉgyp", style)], new(160));
                var full = Draw(new TextItem(fullLayout, new(16, 16)));
                var fullFramed = Draw(new TextItem(fullLayout, new(16, 16)) with { Clip = new(16, 16, 160, fullLayout.Size.Y) });
                Assert.Equal(full, fullFramed);
            }
        }
    }

    [Fact]
    public void ReplacementGlyphPixelsShareAStableBaseline()
    {
        RequireGpu(); var catalog = SystemFontCatalog.ScanSystem();
        if (catalog.Find("MS Gothic") is null || catalog.Find("SimHei") is null || catalog.Find("Source Han Sans SC") is null)
            Assert.Skip("Requires MS Gothic, SimHei and Source Han Sans SC.");
        using var window = new PlayerWindow(400, 100, 400, 100, true); using var fonts = new FontProvider(catalog);
        using var renderer = new PresentationRenderer(400, 100, 400, 100, fonts);
        var reports = new List<string>();
        string[] cjkFaces = ["SimHei", "Source Han Sans SC", "Sarasa UI SC LiveMaker", "Sarasa UI SC"];
        foreach (string face in cjkFaces.Where(face => catalog.Find(face) is not null))
        {
            var style = new TextStyle { ScriptFont = "MS Gothic", FontFamily = face, FixedPitch = true, Size = 18 };
            string text = "哦为什么要这么做呢";
            var layout = new TextLayout(fonts).Layout([new TextRun(text, style)], new(300));
            var origin = new Vector2(8, 8); renderer.SetScene(new([new TextItem(layout, origin)])); renderer.Render(TimeSpan.Zero, false);
            var image = renderer.Capture();
            var ranges = layout.Elements.Where(e => !e.IsRuby).Select(e => InkBounds(image, e, new(8, 8))).ToArray();
            var baselines = layout.Elements.Where(e => !e.IsRuby).Select((e, index) =>
            {
                Rune rune = e.Text.EnumerateRunes().Single();
                fonts.DrawingFont(e.Text, style, 1, out var offset);
                var metric = fonts.DrawingGlyphMetric(style, 1, rune);
                Assert.NotNull(metric);
                int expected = (int)MathF.Round(origin.Y + e.Position.Y + offset.Y + metric.Value.Ascent);
                int observed = ranges[index].MaxY - metric.Value.Bottom;
                return (expected, observed);
            }).ToArray();
            reports.Add($"{face} CJK: {string.Join(", ", ranges.Select((r, i) => $"[{r.MinY}..{r.MaxY}]=>{baselines[i].observed}"))}");
            Assert.All(baselines, baseline => Assert.Equal(baselines[0].expected, baseline.expected));
            Assert.All(baselines, baseline => Assert.Equal(baselines[0].observed, baseline.observed));
            Assert.All(baselines, baseline => Assert.InRange(baseline.observed, baseline.expected - 1, baseline.expected + 1));
            Assert.All(ranges, range => Assert.InRange(range.MinY, 0, image.Height - 1));
            Assert.All(ranges, range => Assert.InRange(range.MaxY, 0, image.Height - 1));
            renderer.SavePng(Path.Combine(TestArtifacts.DirectoryFor("text-baseline"), $"{face}-cjk.png"));
        }

        foreach (string face in cjkFaces.Where(face => catalog.Find(face) is not null))
        {
            var latinStyle = new TextStyle { ScriptFont = "MS Gothic", FontFamily = face, FixedPitch = true, Size = 18 };
            var latinLayout = new TextLayout(fonts).Layout([new TextRun("aegyp", latinStyle)], new(200));
            renderer.SetScene(new([new TextItem(latinLayout, new(8, 8))])); renderer.Render(TimeSpan.Zero, false);
            var latinImage = renderer.Capture();
            var latinRanges = latinLayout.Elements.Where(e => !e.IsRuby).Select(e => InkBounds(latinImage, e, new(8, 8))).ToArray();
            var latinBaselines = latinLayout.Elements.Where(e => !e.IsRuby).Select((e, index) =>
            {
                Rune rune = e.Text.EnumerateRunes().Single();
                fonts.DrawingFont(e.Text, latinStyle, 1, out var offset);
                var metric = fonts.DrawingGlyphMetric(latinStyle, 1, rune);
                Assert.NotNull(metric);
                int expected = (int)MathF.Round(8 + e.Position.Y + offset.Y + metric.Value.Ascent);
                return (expected, observed: latinRanges[index].MaxY - metric.Value.Bottom);
            }).ToArray();
            reports.Add($"{face} Latin: {string.Join(", ", latinRanges.Select((r, i) => $"[{r.MinY}..{r.MaxY}]=>{latinBaselines[i].observed}"))}");
            Assert.All(latinBaselines, baseline => Assert.Equal(latinBaselines[0].expected, baseline.expected));
            Assert.All(latinBaselines, baseline => Assert.Equal(latinBaselines[0].observed, baseline.observed));
            Assert.All(latinBaselines, baseline => Assert.InRange(baseline.observed, baseline.expected - 1, baseline.expected + 1));
            renderer.SavePng(Path.Combine(TestArtifacts.DirectoryFor("text-baseline"), $"{face}-latin.png"));
        }
        File.WriteAllLines(Path.Combine(TestArtifacts.DirectoryFor("text-baseline"), "baseline-pixels.txt"), reports);
    }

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
    private static (int MinY, int MaxY) InkBounds(RgbaImage image, PositionedTextElement element, Vector2 origin)
    {
        int left = Math.Clamp((int)MathF.Floor(origin.X + element.Position.X) - 1, 0, image.Width - 1);
        int right = Math.Clamp((int)MathF.Ceiling(origin.X + element.Position.X + element.Size.X) + 1, left + 1, image.Width);
        var rows = Enumerable.Range(0, image.Height).Where(y => Enumerable.Range(left, right - left).Any(x =>
        {
            int offset = (y * image.Width + x) * 4;
            return image.Pixels[offset] != 0 || image.Pixels[offset + 1] != 0 || image.Pixels[offset + 2] != 0;
        })).ToArray();
        Assert.NotEmpty(rows);
        return (rows[0], rows[^1]);
    }
    private static void RequireGpu() { if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for text presentation."); }
}
