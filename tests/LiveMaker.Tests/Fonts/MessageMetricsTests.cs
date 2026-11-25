using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Fonts;

public sealed class MessageMetricsTests
{
    [Fact]
    public void ControlRunsUseTheFullStyleOptionsAndFontMountGeneration()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("control-layout-generation"));
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem()); var text = new VmTextMeasurer(fonts, new(files, LmEncoding.Cp932));
        var style = new TextStyle { FontFamily = "MS Gothic", Size = 18 }; var options = new TextLayoutOptions(24);
        var original = text.ControlLayout("abc", style, options);
        Assert.Same(original, text.ControlLayout("abc", style with { }, options with { }));
        foreach (var changed in new[] { style with { FontFamily = "Arial" }, style with { ScriptFont = "Arial" }, style with { FixedPitch = true },
            style with { Size = 19 }, style with { UserScale = 1.1f }, style with { Bold = true }, style with { Italic = true },
            style with { Strikeout = true }, style with { Underline = true }, style with { Color = new(1, 2, 3) }, style with { LetterSpacing = 2 },
            style with { OutlineWidth = 1 }, style with { OutlineColor = new(1, 2, 3) }, style with { ShadowOffset = new(3) }, style with { ShadowColor = new(1, 2, 3) } })
            Assert.Equal(changed, text.ControlLayout("abc", changed, options).Elements[0].Style);
        foreach (var changed in new[] { options with { Width = 25 }, options with { Wrap = false }, options with { OutputScale = 2 },
            options with { EmptyLineHeight = 25 }, options with { LineSpacing = 2 } }) Assert.NotSame(original, text.ControlLayout("abc", style, changed));
        Assert.NotSame(original, text.ControlLayout("abcd", style, options));
        foreach (Action change in new Action[] { () => text.FontOverride = "Arial", () => text.SetFontScale(150), () => fonts.SetFallbacks(["Arial"]),
            () => fonts.AddPixelFont(new(LftFixture.Create(), LmEncoding.Cp932)), () => fonts.LoadPixelFonts(files, LmEncoding.Cp932),
            () => files.SetLanguage("en"), () => files.SetLanguage("en") }) // same language reload
        {
            change(); var next = text.ControlLayout("abc", style, options); Assert.NotSame(original, next); original = next;
        }
        for (int i = 0; i < 512; i++) text.ControlLayout(i.ToString(System.Globalization.CultureInfo.InvariantCulture), style, options);
        Assert.NotSame(original, text.ControlLayout("abc", style, options));
    }

    [Fact]
    public void EmptyRowsBelongToTheirTokensAcrossAutomaticAndExplicitPages()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("blank-row-geometry"));
        using var fonts = new FontProvider(new()); var text = new VmTextMeasurer(fonts, new GameMediaCache(files, LmEncoding.Cp932));
        using var vm = new LmVm(new MemoryScriptSource(), textMeasurer: text);
        var box = vm.Scene.Create("page", SceneObjectKind.Message);
        box.Set(PropertyType.PR_WIDTH, 180); box.Set(PropertyType.PR_HEIGHT, 49); box.Set(PropertyType.PR_FONTHEIGHT, 18);
        box.Set(PropertyType.PR_FONTBORDER, 1); box.Set(PropertyType.PR_LINESPACE, 6);
        var word = new TpWord();
        void Line() => word.Glyphs.Add(new ReturnGlyph(TextBreak.Line));
        void Char() => word.Glyphs.Add(new CharacterGlyph(LsbString.FromText("日", LmEncoding.Cp932)) { Decorator = -1 });
        word.Glyphs.Add(new EventGlyph(LsbString.FromText("MESON", LmEncoding.Cp932)));
        Line(); Line(); Line(); Char(); word.Glyphs.Add(new ReturnGlyph(TextBreak.Clear)); Line(); Char();
        var playback = new TextPlayback(word, new("page.lsb", 1, 0), false, 0); playback.Prepare(vm, box); box.TextPlayback = playback;
        Assert.Equal([new(0, 3), new(3, 6), new TextPage(6, 8)], playback.Pages);
        Assert.Equal([0, 2], text.RowStarts(new(word, playback.PreparedGlyphs, box, 0, 3)));
        var blank = text.Layout(box); Assert.Empty(blank.Elements); Assert.Equal(46, blank.Size.Y); Assert.Equal(2, blank.Lines.Count);
        foreach (int index in new[] { 1, 2 })
        {
            playback.SetPage(index, 0); var layout = text.Layout(box);
            Assert.Equal(26, Assert.Single(layout.Elements).Position.Y); Assert.Equal(46, layout.Size.Y);
        }
        // Display-only history uses the same geometry without slicing the viewport by reveal index.
        var history = new TpWord(); history.Glyphs.AddRange(word.Glyphs.Skip(6)); box.TextPlayback = TextPlayback.Display(vm, box, history);
        Assert.Equal(26, Assert.Single(text.Layout(box).Elements).Position.Y);
    }

    [Theory]
    [InlineData(0, 0, 24, 0, 24)] // native focus kit: ASCII dots have 24px cells
    [InlineData(1, 0, 18, 6, 26)] // sample prologue: text and six empty rows advance identically
    [InlineData(2, 3, 16, 4, 27)]
    public void DecoratedCellAndRowUseScriptUnits(int border, int shadow, int height, int gap, int pitch)
    {
        using var fonts = new FontProvider(new());
        var style = new TextStyle { Size = height, FixedPitch = true, OutlineWidth = border, ShadowOffset = new(shadow) };
        var result = new TextLayout(fonts).Layout([new TextRun("　.\n\n漢", style)], new(300, LineSpacing: gap) { EmptyLineHeight = fonts.EmptyRowHeight(style) });
        Assert.Equal(height + 2 * border + shadow, result.Elements[1].Position.X);
        Assert.Equal([0f, pitch, 2f * pitch], result.Lines.Select(l => l.Y));
        Assert.All(result.Lines, l => Assert.Equal(pitch - gap, l.Height));
        Assert.Equal(height + 2 * border + shadow + height / 5, fonts.Measure("A", style with { Italic = true }, 1).Advance);
    }

    [Fact]
    public void ScaledHistoryPixelRangesIncludeNewWrapsAndPreserveTheStoredHeight()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("scaled-history"));
        using var fonts = new FontProvider(new()); var text = new VmTextMeasurer(fonts, new GameMediaCache(files, LmEncoding.Cp932));
        var word = new TpWord(); word.Glyphs.Add(new ReturnGlyph(TextBreak.Line));
        foreach (char c in "日本語") word.Glyphs.Add(new CharacterGlyph(LsbString.FromText(c.ToString(), LmEncoding.Cp932)) { Decorator = -1 });
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Vm.ExecutionTests.Script(Vm.ExecutionTests.Text(word, true)));
        using var vm = new LmVm(scripts, new() { InstantText = true }, textMeasurer: text); var box = vm.Scene.Create("message", SceneObjectKind.Message);
        box.Set(PropertyType.PR_WIDTH, 60); box.Set(PropertyType.PR_HEIGHT, 130); box.Set(PropertyType.PR_FONTHEIGHT, 20); box.Set(PropertyType.PR_LINESPACE, 4);
        vm.RegisterHistory(box.Name, "log"); vm.SetHistoryMaxCount("log", 10); vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        Assert.Equal(48, vm.GetHistoryCount("log")); text.SetFontScale(150);
        Assert.Equal(108, vm.GetHistoryCount("log")); // blank + two text rows at 36px pitch
        vm.ShowHistory(box.Name, 80, 28, formatName: "log"); Assert.Equal(80, box.TextPlayback!.ScrollY);
        Assert.Equal("\n日本語", box.TextPlayback.VisibleText); Assert.Equal(3, text.Layout(box).Lines.Count);
        text.SetFontScale(100); Assert.Equal(48, vm.GetHistoryCount("log")); Assert.Equal(48, vm.History.Single(h => h.Group == "log").Height);
    }

    [Fact]
    public void ScriptCellSetsTheRasterEmAndSubstitutesKeepItRegardlessOfTheirVerticalMetrics()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows GDI/CJK fixtures.");
        var catalog = new SystemFontCatalog();
        foreach (string name in new[] { "msgothic.ttc", "SourceHanSansSC-Regular.otf", "msyh.ttc", "meiryo.ttc", "simhei.ttf" })
            if (File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), name))) catalog.AddFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), name));
        if (catalog.Find("MS Gothic") is null || catalog.Find("Microsoft YaHei") is null) Assert.Skip("Requires MS Gothic and Microsoft YaHei.");
        using var fonts = new FontProvider(catalog);
        var authored = new TextStyle { ScriptFont = "MS Gothic", FontFamily = "MS Gothic", Size = 18, FixedPitch = false };
        foreach (var substitute in new[] { "SimHei", "Meiryo", "Microsoft YaHei", "Source Han Sans SC", "MS Gothic" }.Where(n => catalog.Find(n) != null))
        {
            var style = authored with { FontFamily = substitute };
            Assert.Equal(18, fonts.GetFont(style, 1).FontSize);
            Assert.Equal(new TextMeasure(18, 18), fonts.Measure("　", style, 1));
        }
        var yahei = authored with { ScriptFont = "Microsoft YaHei", FontFamily = "Microsoft YaHei" };
        Assert.InRange(fonts.GetFont(yahei, 1).FontSize, 11, 15); // a positive lfHeight=18 does not request an 18px em here
        Assert.Equal(18, fonts.Measure("漢", yahei, 1).Height);
        var official = authored with { Size = 19, ShadowOffset = new(1) };
        // Official slot: MS Gothic at positive 19px; hinted ABC for に = 2+15+3 on this face.
        Assert.Equal(new TextMeasure(21, 20), fonts.Measure("に", official, 1));
        Assert.Equal(fonts.GetFont(yahei, 1).FontSize, fonts.GetFont(yahei with { FontFamily = "MS Gothic" }, 1).FontSize);
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("font-sized-captions"));
        var measurer = new VmTextMeasurer(fonts, new GameMediaCache(files, LmEncoding.Cp932)); using var vm = new LmVm(new MemoryScriptSource(), textMeasurer: measurer);
        var atlas = vm.Scene.Create("atlas", SceneObjectKind.CgCaption); atlas.Set(PropertyType.PR_MAPTEXT, "日本"); atlas.Set(PropertyType.PR_TEXT, "日本");
        atlas.Set(PropertyType.PR_GLYPHWIDTH, 12); atlas.Set(PropertyType.PR_GLYPHHEIGHT, 16);
        var caption = vm.Scene.Create("caption", SceneObjectKind.Caption); caption.Set(PropertyType.PR_FONTHEIGHT, 18); caption.Set(PropertyType.PR_TEXT, "日本");
        measurer.SetFontScale(150);
        Assert.Equal(54, vm.GetProperty("caption", PropertyType.PR_WIDTH).AsInt()); Assert.Equal(24, vm.GetProperty("atlas", PropertyType.PR_WIDTH).AsInt());
        var mes = vm.Scene.Create("mes", SceneObjectKind.Message); mes.Set(PropertyType.PR_FONTHEIGHT, 18); mes.Set(PropertyType.PR_FONTBORDER, 1);
        var ruby = new TextLayout(fonts).Layout([new TextRun("日本", measurer.Style(mes)) { Ruby = "にほん" }], new(200));
        Assert.Equal(60, ruby.Lines[0].Width); Assert.Equal(43.5f, ruby.Lines[0].Height); Assert.Equal(3, ruby.Elements.Count(e => e.IsRuby));
    }

    [Fact]
    public void ScaleReflowsVectorDecorationsAndEmptyRowsButNeverRematchesABitmapAtTheScaledSize()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("scaled-layout"));
        using var fonts = new FontProvider(new()); fonts.AddPixelFont(new(LftFixture.Create(), LmEncoding.Cp932));
        var text = new VmTextMeasurer(fonts, new GameMediaCache(files, LmEncoding.Cp932)); using var vm = new LmVm(new MemoryScriptSource(), textMeasurer: text);
        var box = vm.Scene.Create("message", SceneObjectKind.Message); box.Set(PropertyType.PR_WIDTH, 300); box.Set(PropertyType.PR_FONTHEIGHT, 16);
        box.Set(PropertyType.PR_FONTBORDER, 2); box.Set(PropertyType.PR_FONTSHADOW, 2); box.Set(PropertyType.PR_LINESPACE, 6); box.Set(PropertyType.PR_TEXT, "日\n\n本");
        text.SetFontScale(125); var layout = text.Layout(box); Assert.Equal(27.5f, layout.Elements[0].Size.X); Assert.Equal(70, layout.Elements[1].Position.Y);
        Assert.Equal(300, layout.Size.X); // the box itself did not zoom
        box.Set(PropertyType.PR_FONTHEIGHT, 8); box.Set(PropertyType.PR_FONTNAME, "Pixel Test"); box.Set(PropertyType.PR_TEXT, "あ\n\nあ");
        var pixel = text.Layout(box); text.SetFontScale(200); Assert.Equal(pixel.Elements.Select(e => (e.Position, e.Size)), text.Layout(box).Elements.Select(e => (e.Position, e.Size)));
        box.Set(PropertyType.PR_FONTHEIGHT, 4); Assert.Null(fonts.PixelFont(text.Style(box))); // would incorrectly match 8 if scaled first
    }
}
