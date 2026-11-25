using System.Numerics;
using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Input;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Tests;

public sealed class ControlIntegrationTests
{
    private static string Evidence => Environment.GetEnvironmentVariable("LM_EVIDENCE_DIR") ?? TestArtifacts.DirectoryFor("controls");
    [Fact]
    public void SiblingNameTieBreakIsSharedByDrawingAndMouseHits()
    {
        Directory.CreateDirectory(Evidence);
        using var files = GameFileSystem.Open(Evidence);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        using var vm = new LmVm(new MemoryScriptSource()) { Files = files };
        var top = vm.Scene.Create("z-first", SceneObjectKind.Box); var bottom = vm.Scene.Create("a-second", SceneObjectKind.Box);
        foreach (var item in new[] { top, bottom })
        { item.Set(PropertyType.PR_WIDTH, 100); item.Set(PropertyType.PR_HEIGHT, 100); item.Set(PropertyType.PR_ONLBTNDOWN, "click.lsb"); }
        top.Set(PropertyType.PR_COLOR, 0xff); bottom.Set(PropertyType.PR_COLOR, 0xff00);
        var presenter = new ScenePresenter(vm, media, text, fonts);
        var before = presenter.Build(); Assert.Same(top, presenter.HitTest(new(20, 20))!.Owner);
        bottom.Set(PropertyType.PR_PRIORITY, 1);
        var after = presenter.Build(); Assert.Same(bottom, presenter.HitTest(new(20, 20))!.Owner);
        Assert.NotEqual(before.Items.OfType<SolidItem>().Last().Color, after.Items.OfType<SolidItem>().Last().Color);
    }
    [Fact]
    public void HitMaskTransformAncestorClipCaptureAndSliderDraggingShareDrawGeometry()
    {
        Directory.CreateDirectory(Evidence);
        using var files = GameFileSystem.Open(Evidence);
        files.WriteAllBytes("mem:mask.gal", GalEncoder.Encode(new RgbaImage(2, 1, [255, 0, 0, 127, 0, 255, 0, 128])));
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        var vm = new LmVm(new MemoryScriptSource()) { Files = files };
        var parent = vm.Scene.Create("parent", SceneObjectKind.Box); parent.Set(PropertyType.PR_WIDTH, 35); parent.Set(PropertyType.PR_HEIGHT, 30);
        var button = vm.Scene.Create("button", SceneObjectKind.Button, parent.Name);
        vm.SetProperty(button.Name, PropertyType.PR_SOURCE, "mem:mask.gal");
        button.Set(PropertyType.PR_LEFT, 10); button.Set(PropertyType.PR_TOP, 10); button.Set(PropertyType.PR_WIDTH, 40); button.Set(PropertyType.PR_HEIGHT, 10); button.Set(PropertyType.PR_CAPTUREMASK, true);
        var presenter = new ScenePresenter(vm, media, text, fonts); var input = new SceneInput(vm, presenter); presenter.Build();
        Assert.Null(presenter.HitTest(new(15, 15))); Assert.Same(button, presenter.HitTest(new(32, 15))!.Owner); Assert.Null(presenter.HitTest(new(38, 15)));
        button.Set(PropertyType.PR_FLIPH, true); presenter.Build(); Assert.Same(button, presenter.HitTest(new(15, 15))!.Owner); Assert.Null(presenter.HitTest(new(32, 15)));
        input.Apply(Mouse(new(15, 15), down: true)); Assert.Same(button, input.Captured!.Owner);
        input.Apply(Mouse(new(90, 90), up: true)); Assert.Null(input.Captured); Assert.False(button.Control.Clicked);
        parent.Set(PropertyType.PR_PAUSED, true); presenter.Build(); Assert.Null(presenter.HitTest(new(15, 15)));
        parent.Set(PropertyType.PR_PAUSED, false); button.Set(PropertyType.PR_CAPTUREMASK, false); vm.SetProperty(button.Name, PropertyType.PR_ANGLE, 64);
        presenter.Build(); Assert.Same(button, presenter.HitTest(new(5, 20))!.Owner); Assert.Null(presenter.HitTest(new(20, 15)));
        var slider = vm.Scene.Create("slider", SceneObjectKind.Slider); slider.Set(PropertyType.PR_BARSIZE, 100); slider.Set(PropertyType.PR_TOP, 50);
        presenter.Build(); var thumb = Assert.Single(presenter.Hits, h => h.Owner == slider && h.Part == ControlPart.Thumb);
        input.Apply(Mouse(Center(thumb), down: true)); Assert.True(slider.Control.Held);
        input.Apply(Mouse(new(500, 55))); Assert.Equal(100, slider.Get(PropertyType.PR_VALUE).AsInt());
        input.Apply(Mouse(new(500, 55), up: true)); Assert.False(slider.Control.Held);
    }

    [Fact]
    public void DescendantsIntersectAncestorBoundsAndOptionalPaintClipInScreenCoordinates()
    {
        Directory.CreateDirectory(Evidence); using var files = GameFileSystem.Open(Evidence);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem()); var media = new GameMediaCache(files, LmEncoding.Cp932);
        using var vm = new LmVm(new MemoryScriptSource()) { Files = files };
        var outer = vm.Scene.Create("outer", SceneObjectKind.Box);
        outer.Set(PropertyType.PR_LEFT, 104); outer.Set(PropertyType.PR_OFFSETX, 4); outer.Set(PropertyType.PR_TOP, 100);
        outer.Set(PropertyType.PR_WIDTH, 200); outer.Set(PropertyType.PR_HEIGHT, 100);
        var inner = vm.Scene.Create("inner", SceneObjectKind.Box, outer.Name);
        inner.Set(PropertyType.PR_LEFT, 100); inner.Set(PropertyType.PR_OFFSETX, -5); inner.Set(PropertyType.PR_TOP, -10);
        inner.Set(PropertyType.PR_WIDTH, 160); inner.Set(PropertyType.PR_HEIGHT, 70);
        inner.Set(PropertyType.PR_CLIPLEFT, 10); inner.Set(PropertyType.PR_CLIPWIDTH, 60); inner.Set(PropertyType.PR_CLIPHEIGHT, 100);
        var button = vm.Scene.Create("B", SceneObjectKind.Button, inner.Name); button.Set(PropertyType.PR_SOURCE, "$112233");
        button.Set(PropertyType.PR_WIDTH, 180); button.Set(PropertyType.PR_HEIGHT, 90);
        var presenter = new ScenePresenter(vm, media, new(fonts, media), fonts);
        Assert.Equal(new RectF(215, 100, 60, 60), presenter.Build().Items.OfType<SolidItem>().Last().Clip);
        Assert.Same(button, presenter.HitTest(new(299, 140))?.Owner); // explicit clip crops paint only
        Assert.Null(presenter.HitTest(new(300, 140))); Assert.Null(presenter.HitTest(new(270, 160)));
        inner.Set(PropertyType.PR_CLIPHEIGHT, 0);
        Assert.Equal(new RectF(205, 100, 95, 60), presenter.Build().Items.OfType<SolidItem>().Last().Clip);
    }
    [Fact]
    public void RightPressCancelsOnlyTheNewestEligibleMenuBeforeHitTestingAndConsumesTheEdge()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("menu-cancel"));
        using var fonts = new FontProvider(new()); var media = new GameMediaCache(files, LmEncoding.Cp932);
        using var vm = new LmVm(new MemoryScriptSource()); var presenter = new ScenePresenter(vm, media, new(fonts, media), fonts);
        var input = new SceneInput(vm, presenter); var background = vm.Scene.Create("bg", SceneObjectKind.Box);
        background.Set(PropertyType.PR_WIDTH, 200); background.Set(PropertyType.PR_HEIGHT, 200);
        background.Set(PropertyType.PR_ONRBTNDOWN, "down.lsb"); background.Set(PropertyType.PR_ONRBTNUP, "up.lsb");
        var first = Menu("first"); first.Set(PropertyType.PR_PRIORITY, 500); var second = Menu("second"); second.Set(PropertyType.PR_IGNOREMOUSE, 3);
        var ignored = Menu("ignore right"); ignored.Set(PropertyType.PR_IGNOREMOUSE, 4);
        var rear = Menu("back"); vm.Scene.Reparent(rear, SceneGraph.BackSurface);
        presenter.Build(); var pointer = Mouse(new(20, 20)); Assert.Same(background, presenter.HitTest(pointer.Mouse, 2)?.Owner);
        input.Apply(pointer with { RightPressed = true, RightDown = true });
        Assert.Null(vm.Scene.Find(second.Name)); Assert.Same(first, vm.Scene.Find(first.Name));
        Assert.False(vm.Input.RightClick); Assert.True(vm.Input.RightDown); Assert.Equal(-1, vm.Expressions.Evaluator.Evaluate("@SelIndex").AsInt());
        input.Apply(pointer with { RightReleased = true }); Assert.False(vm.Input.RightDown); Assert.Equal(0, vm.PendingEventCount);
        first.Set(PropertyType.PR_PAUSED, true); input.Apply(pointer with { RightPressed = true, RightDown = true });
        Assert.False(vm.Input.RightClick); Assert.Equal(1, vm.PendingEventCount);
        input.Apply(pointer with { RightReleased = true }); Assert.Equal(2, vm.PendingEventCount);

        SceneObject Menu(string name)
        {
            var m = vm.Scene.Create(name, SceneObjectKind.Menu); m.Set(PropertyType.PR_RCLICKSCRAP, true);
            m.Set(PropertyType.PR_LEFT, 100); m.Set(PropertyType.PR_WIDTH, 10); m.Set(PropertyType.PR_HEIGHT, 10);
            return m;
        }
    }

    [Fact]
    public void MenuRowsUseStableHitIndicesAndNineSliceRepeatsPixels()
    {
        Directory.CreateDirectory(Evidence);
        using var files = GameFileSystem.Open(Evidence);
        var pattern = new RgbaImage(2, 1, [255, 0, 0, 255, 0, 0, 255, 255]);
        files.WriteAllBytes("mem:tile.gal", GalEncoder.Encode(pattern));
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        var vm = new LmVm(new MemoryScriptSource()) { Files = files };
        var menu = vm.Scene.Create("menu", SceneObjectKind.Menu); vm.SetProperty(menu.Name, PropertyType.PR_TEXT, "zero\r\none\r\ntwo\r\nthree");
        menu.Set(PropertyType.PR_ROWCOUNT, 2); menu.Set(PropertyType.PR_TOPINDEX, 2); menu.Set(PropertyType.PR_WIDTH, 80);
        menu.Set(PropertyType.PR_BORDERSOURCECC, "mem:tile.gal");
        var presenter = new ScenePresenter(vm, media, text, fonts); var list = presenter.Build();
        Assert.Equal([2, 3], presenter.Hits.Where(h => h.MenuIndex >= 0).Select(h => h.MenuIndex));
        var border = Assert.Single(list.Items.OfType<TileRunItem>());
        Assert.Equal(2, border.First.Width); Assert.Equal(new Vector2(2, 1), border.Step);
        Assert.Equal(80, border.End.X); Assert.Equal(80, border.Clip!.Value.Width);
        var tile = vm.Scene.Create("tile", SceneObjectKind.Tile); tile.Set(PropertyType.PR_WIDTH, 80); tile.Set(PropertyType.PR_HEIGHT, 20);
        vm.SetProperty(tile.Name, PropertyType.PR_SOURCE, "mem:tile.gal"); Assert.Equal(80, tile.Get(PropertyType.PR_WIDTH).AsInt());
        tile.Set(PropertyType.PR_DISTANCEX, 3); tile.Set(PropertyType.PR_FLOATZOOMX, 1.5);
        tile.Set(PropertyType.PR_SCROLLX, -1); tile.Set(PropertyType.PR_SCROLLY, 2);
        var run = presenter.Build().Items.OfType<TileRunItem>().Last();
        Assert.Equal(new RectF(-3.5f, 0, 3, 1), run.First); Assert.Equal(new Vector2(4.5f, 1), run.Step);
        Assert.Equal(new Vector2(80, 20), run.End);
    }

    [Fact]
    public void ReusedMenuRowsKeepOffscreenGeometryButFollowHighlightVisibilityAndTopIndex()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("menu-row-reuse"));
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem()); var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        using var vm = new LmVm(new MemoryScriptSource(), textMeasurer: text) { Files = files };
        var menu = vm.Scene.Create("menu", SceneObjectKind.Menu); var presenter = new ScenePresenter(vm, media, text, fonts);
        menu.MenuItems.AddRange([new("A"), new("B"), new("a much wider last option")]); menu.Set(PropertyType.PR_ROWCOUNT, 1);
        TextItem Row() => Assert.Single(presenter.Build().Items.OfType<TextItem>());
        var first = Row(); float width = presenter.Hits[0].Bounds.Width;
        Assert.Same(first.Layout, Row().Layout); Assert.Equal(0, presenter.Hits[0].MenuIndex);
        menu.MenuItems[2].Visible = false; Row(); Assert.True(presenter.Hits[0].Bounds.Width < width);
        menu.Set(PropertyType.PR_LEFT, 60); menu.Set(PropertyType.PR_TOPINDEX, 1); menu.Set(PropertyType.PR_FONTHOVERCOLOR, 0xff);
        vm.SetActiveMenuItem(menu, 1); var hovered = Row(); var hit = presenter.Hits[0]; Assert.Equal(1, hit.MenuIndex); Assert.Equal(60, hit.Bounds.X);
        Assert.Equal(new TextColor(255, 0, 0), hovered.Layout.Elements[0].Style!.Color);
        menu.Set(PropertyType.PR_WIDTH, 55); menu.MenuItems[2] = new("off-screen wraps enough to determine row height"); Row();
        Assert.True(presenter.Hits[0].Bounds.Height > hit.Bounds.Height);
        menu.MenuItems.RemoveAt(2); vm.SetProperty(menu.Name, PropertyType.PR_TEXT, "new"); var renamed = Row();
        Assert.Equal("new", string.Concat(renamed.Layout.Elements.Select(e => e.Text))); Assert.Equal(0, presenter.Hits[0].MenuIndex);
    }

    [Fact]
    public void HiddenEditReceivesLongWin32CommitKeepsCompositionSeparateAndCopiesReadOnlySelection()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1" || !OperatingSystem.IsWindows()) Assert.Skip("Set LM_GPU_TESTS=1 on Windows.");
        Directory.CreateDirectory(Evidence);
        using var files = GameFileSystem.Open(Evidence);
        using var window = new PlayerWindow(320, 100, 640, 200, true);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        using var renderer = new PresentationRenderer(320, 100, 640, 200, fonts);
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media) { OutputScale = 2 };
        var scripts = new MemoryScriptSource(); scripts.Add("empty.lsb", new LsbScript());
        using var vm = new LmVm(scripts, textMeasurer: text); vm.Start("empty.lsb");
        var edit = vm.Scene.Create("edit", SceneObjectKind.Edit); edit.Set(PropertyType.PR_LEFT, 10); edit.Set(PropertyType.PR_TOP, 20);
        edit.Set(PropertyType.PR_WIDTH, 280); edit.Set(PropertyType.PR_HEIGHT, 36); edit.Set(PropertyType.PR_COLOR, 0x202020); edit.Set(PropertyType.PR_FONTCOLOR, 0xffffff);
        vm.FocusControl(edit.Name); window.SetTextInput(edit);
        var presenter = new ScenePresenter(vm, media, text, fonts); string copied = "";
        var input = new SceneInput(vm, presenter) { WriteClipboard = value => copied = value };
        string commit = new string('中', 32) + "𠀀😀";
        foreach (char ch in commit) WindowShellTests.PostInput(window.Handle, 0x102, ch, 0);
        input.Apply(window.ReadInput()); vm.Update(0); Assert.Equal(commit, edit.Get(PropertyType.PR_TEXT).AsString());
        input.Apply(Mouse(new(20, 25)) with { Composition = "拼音", CompositionCursor = 1 });
        Assert.Equal(commit, edit.Get(PropertyType.PR_TEXT).AsString()); Assert.Equal("拼音", edit.Control.Edit.Composition);
        renderer.SetScene(presenter.Build()); renderer.Render(TimeSpan.Zero);
        Assert.NotNull(presenter.EditCaret); window.SetTextCaret(presenter.EditCaret.Value.Position, presenter.EditCaret.Value.Height);
        renderer.SavePng(Path.Combine(Evidence, "edit-composition.png"));
        vm.SetProperty(edit.Name, PropertyType.PR_READONLY, true); edit.Control.Edit.Select(commit, 0, commit.Length);
        input.Apply(Mouse(new(20, 25)) with { PressedKeys = [67], DownKeys = [341, 67] }); vm.Update(16);
        Assert.Equal(commit, copied); input.Apply(Mouse(new(20, 25)) with { Text = "ignored" }); Assert.Equal(commit, edit.Get(PropertyType.PR_TEXT).AsString());
    }
    [Theory]
    [InlineData(SceneObjectKind.Edit)]
    [InlineData(SceneObjectKind.Memo)]
    public void DragSelectionSurvivesInputFramesUntilThereIsACommit(SceneObjectKind kind)
    {
        Directory.CreateDirectory(Evidence);
        using var files = GameFileSystem.Open(Evidence);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        var media = new GameMediaCache(files, LmEncoding.Cp932);
        using var vm = new LmVm(new MemoryScriptSource()) { Files = files };
        var edit = vm.Scene.Create("edit", kind);
        vm.SetProperty(edit.Name, PropertyType.PR_TEXT, "abcdef");
        edit.Set(PropertyType.PR_WIDTH, 240); edit.Set(PropertyType.PR_HEIGHT, 40);
        var presenter = new ScenePresenter(vm, media, new(fonts, media), fonts);
        var input = new SceneInput(vm, presenter); presenter.Build();
        var hit = presenter.Hits.First(h => h.Owner == edit && h.Text is not null);
        var start = hit.TextOrigin + hit.Text!.Carets[1]; var end = hit.TextOrigin + hit.Text.Carets[4];
        input.Apply(Mouse(start, down: true)); input.Apply(Mouse(end)); input.Apply(Mouse(end, up: true));
        input.Apply(Mouse(end) with { Composition = "拼", CompositionCursor = 1 });
        Assert.Equal("abcdef", edit.Get(PropertyType.PR_TEXT).AsString());
        Assert.Equal("bcd", edit.Control.Edit.SelectedText("abcdef"));
        input.Apply(Mouse(end) with { Text = "中" });
        Assert.Equal("a中ef", edit.Get(PropertyType.PR_TEXT).AsString());
    }
    [Fact]
    public void MemoBottomAndHitTestFollowTheFinalCaretAfterWrappedTextAndEmptyLines()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("memo-bottom"));
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem()); var media = new GameMediaCache(files, LmEncoding.Cp932);
        using var vm = new LmVm(new MemoryScriptSource()); var memo = vm.Scene.Create("memo", SceneObjectKind.Memo);
        memo.Set(PropertyType.PR_WIDTH, 145); memo.Set(PropertyType.PR_HEIGHT, 200); memo.Set(PropertyType.PR_FONTHEIGHT, 18);
        string value = new string('文', 35) + string.Concat(Enumerable.Repeat("\r\n", 16));
        vm.SetProperty(memo.Name, PropertyType.PR_TEXT, value); vm.FocusControl(memo.Name);
        memo.Control.Edit.Select(value, value.Length, value.Length);
        var presenter = new ScenePresenter(vm, media, new(fonts, media), fonts); presenter.Build();
        var input = new SceneInput(vm, presenter); input.Apply(Mouse(new(30, 150)) with { Wheel = -100 }); presenter.Build();
        var hit = Assert.Single(presenter.Hits, h => h.Owner == memo && h.Text is not null);
        var caret = presenter.EditCaret!.Value;
        Assert.Equal(hit.MaxScroll, memo.Control.Edit.ScrollY);
        Assert.InRange(caret.Position.Y + caret.Height, 197.9f, 198.1f);
        Assert.Equal(value.Length, ScenePresenter.EditIndexAt(hit, new(caret.Position.X + 2, caret.Position.Y + caret.Height / 2)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinishThenColdGameLoadKeepsTheMemoViewportCaretAndSelection(bool scrollBackToTop)
    {
        string dir = TestArtifacts.DirectoryFor("memo-load-" + Guid.NewGuid().ToString("N"));
        using var files = GameFileSystem.Open(dir);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem()); var media = new GameMediaCache(files, LmEncoding.Cp932);
        var scripts = new MemoryScriptSource();
        void Page(string name, string commands) => scripts.Add(name, LiveMaker.Core.Formats.Lsc.LscReader.Read(System.Text.Encoding.UTF8.GetBytes(
            "<Page><Version>200</Version><ParamType>1</ParamType><Command>" + commands + "</Command></Page>")));
        const string wait = "<Item Command='Wait'><Calc>TRUE</Calc><Time>0</Time><StopEvent>FALSE</StopEvent></Item>";
        Page("main.lsb", wait);
        Page("save.lsb", "<Item Command='GameSave'><No>36</No><Caption>\"memo\"</Caption><Page>after.lsb</Page></Item>");
        Page("load.lsb", "<Item Command='GameLoad'><No>36</No></Item>"); Page("after.lsb", wait);
        string value = "中文测试" + string.Concat(Enumerable.Repeat("\r\n", 21)) + "尾";
        float scroll; Vector2 caret;
        using (var writer = new LmVm(scripts))
        {
            writer.AttachSaves(new(new(), dir)); writer.Start("main.lsb"); writer.Update(0);
            var memo = writer.Scene.Create("memo", SceneObjectKind.Memo);
            memo.Set(PropertyType.PR_WIDTH, 285); memo.Set(PropertyType.PR_HEIGHT, 200); memo.Set(PropertyType.PR_FONTHEIGHT, 18);
            var finish = writer.Scene.Create("finish", SceneObjectKind.Button);
            finish.Set(PropertyType.PR_TOP, 220); finish.Set(PropertyType.PR_WIDTH, 80); finish.Set(PropertyType.PR_HEIGHT, 35);
            finish.Set(PropertyType.PR_ONNOTIFY, "save.lsb");
            writer.FocusControl(memo.Name); writer.CommitEditText(value); memo.Control.Edit.Select(value, value.Length - 1, value.Length);
            var presenter = new ScenePresenter(writer, media, new(fonts, media), fonts); presenter.Build();
            var input = new SceneInput(writer, presenter); input.Apply(Mouse(new(20, 180)) with { Wheel = -100 }); presenter.Build();
            scroll = Assert.Single(presenter.Hits, h => h.Owner == memo && h.Text is not null).MaxScroll;
            Assert.True(scroll > 0); Assert.Equal(scroll, memo.Control.Edit.ScrollY);
            if (scrollBackToTop)
            {
                input.Apply(Mouse(new(20, 180)) with { Wheel = 100 }); presenter.Build();
                Assert.Equal(0, memo.Control.Edit.ScrollY); scroll = 0;
            }
            caret = presenter.EditCaret!.Value.Position;
            input.Apply(Mouse(new(20, 230), down: true)); input.Apply(Mouse(new(20, 230), up: true)); writer.Update(16);
            Assert.Equal("memo", writer.GetSaveCaption(36));
        }
        using var reader = new LmVm(scripts); reader.AttachSaves(new(new(), dir)); reader.Start("load.lsb"); reader.Update(0);
        var restored = reader.Scene.Find("memo")!; var view = new ScenePresenter(reader, media, new(fonts, media), fonts);
        foreach (long ms in new[] { 16, 500, 3000 })
        {
            reader.Update(ms); view.Build(); Assert.Same(restored, reader.FocusedControl);
            Assert.Equal(value, restored.Get(PropertyType.PR_TEXT).AsString());
            Assert.Equal(value.Length, restored.Control.Edit.Caret); Assert.Equal(value.Length - 1, restored.Control.Edit.Anchor);
            Assert.Equal(scroll, restored.Control.Edit.ScrollY); Assert.Equal(caret, view.EditCaret!.Value.Position);
        }
        reader.SetProperty("finish", PropertyType.PR_HANDLEKEY, true); Assert.True(reader.FocusControl("finish"));
    }

    [Fact]
    public void MemoScrollbarScrollsOverflowWithoutSelectingOrEditingAndDisablesWhenTextFits()
    {
        Directory.CreateDirectory(Evidence); using var files = GameFileSystem.Open(Evidence);
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem()); var media = new GameMediaCache(files, LmEncoding.Cp932);
        using var vm = new LmVm(new MemoryScriptSource()) { Files = files }; var memo = vm.Scene.Create("memo", SceneObjectKind.Memo);
        memo.Set(PropertyType.PR_WIDTH, 200); memo.Set(PropertyType.PR_HEIGHT, 85); memo.Set(PropertyType.PR_READONLY, true);
        string text = string.Join("\r\n", Enumerable.Range(0, 25)); vm.SetProperty(memo.Name, PropertyType.PR_TEXT, text); memo.Control.Edit.Select(text, 0, 0);
        var presenter = new ScenePresenter(vm, media, new(fonts, media), fonts); var input = new SceneInput(vm, presenter);
        vm.FocusControl(memo.Name); presenter.Build(); var thumb = Assert.Single(presenter.Hits, h => h.Part == ControlPart.Thumb);
        input.Apply(Mouse(Center(thumb), down: true)); input.Apply(Mouse(new(191, 65))); input.Apply(Mouse(new(191, 65), up: true));
        presenter.Build(); float scroll = memo.Control.Edit.ScrollY; Assert.True(scroll > 150);
        input.Apply(Mouse(new(40, 12)) with { Wheel = 1 }); presenter.Build(); Assert.InRange(memo.Control.Edit.ScrollY, 1, scroll - 1);
        Assert.Equal(text, memo.Get(PropertyType.PR_TEXT).AsString()); Assert.Equal(0, memo.Control.Edit.SelectionLength);
        float savedScroll = memo.Control.Edit.ScrollY;
        Assert.True(vm.SaveGame(0, "scrolled")); Assert.True(vm.LoadGame(0)); memo = vm.Scene.Find("memo")!;
        presenter.Build(); Assert.Equal(savedScroll, memo.Control.Edit.ScrollY);
        vm.SetProperty(memo.Name, PropertyType.PR_TEXT, "one line"); var list = presenter.Build(); Assert.Equal(0, memo.Control.Edit.ScrollY);
        Assert.DoesNotContain(presenter.Hits, h => h.Part == ControlPart.Thumb);
        Assert.Contains(list.Items.OfType<SolidItem>(), item => item.Destination.Width == 17 && item.Destination.Height == 85);
    }
    [Fact]
    public void OverlappingPreviewItemsPickTheFirstHitEvenWhenDisabledButAnEmptyImageLetsThePointerThrough()
    {
        Directory.CreateDirectory(Evidence); using var files = GameFileSystem.Open(Evidence);
        files.WriteAllBytes("mem:p.gal", GalEncoder.Encode(new(2, 1, [255,0,0,255,0,255,0,127])));
        files.WriteAllBytes("mem:overlap.lpm", """
            <PrevMenu><Button><Item><Name>first</Name><Path>p.gal</Path><DisImagePath>p.gal</DisImagePath><CapMask>1</CapMask></Item>
            <Item><Name>second</Name><Path>p.gal</Path></Item></Button></PrevMenu>
            """u8);
        using var vm = new LmVm(new MemoryScriptSource()) { Files = files };
        var box = vm.Scene.Create("under", SceneObjectKind.Box); box.Set(PropertyType.PR_WIDTH, 10); box.Set(PropertyType.PR_HEIGHT, 10); box.Set(PropertyType.PR_ONLBTNDOWN, "under.lsb");
        var menu = vm.Scene.Create("m", SceneObjectKind.PreviewMenu); menu.Set(PropertyType.PR_PRIORITY, 10);
        vm.SetProperty("m", PropertyType.PR_SOURCE, "mem:overlap.lpm"); var eval = vm.Expressions.Evaluator;
        using var fonts = new FontProvider(SystemFontCatalog.ScanSystem()); var media = new GameMediaCache(files, LmEncoding.Cp932);
        var view = new ScenePresenter(vm, media, new(fonts, media), fonts); var mouse = new SceneInput(vm, view);
        eval.Evaluate("SetEnabled(\"m\",0,FALSE)"); view.Build(); Vector2 a = new(.5f,.5f), b = new(1.5f,.5f);
        Assert.Equal(0, view.HitTest(a)!.MenuIndex); Assert.Equal(1, view.HitTest(b)!.MenuIndex);
        mouse.Apply(Mouse(a, down: true)); mouse.Apply(Mouse(a, up: true)); Assert.Equal(0, menu.Control.ActiveIndex); Assert.Null(menu.PreviewSelection);
        eval.Evaluate("SetEnabled(\"m\",1,FALSE)"); var list = view.Build();
        Assert.Single(list.Items.OfType<SpriteItem>()); Assert.Same(box, view.HitTest(b)!.Owner); Assert.True(eval.Evaluate("GetVisible(\"m\",1)").AsBool());
        eval.Evaluate("SetVisible(\"m\",0,FALSE)"); Assert.Empty(view.Build().Items.OfType<SpriteItem>()); Assert.Same(box, view.HitTest(a)!.Owner);
    }
    [Fact]
    public void PointerReportsMenuLocalCoordinatesAndInterruptsConfirmationButNotSelectionHandler()
    {
        var dir = Path.Combine(Evidence, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "b.gal"), GalEncoder.Encode(new RgbaImage(24, 16, Enumerable.Repeat((byte)255, 24 * 16 * 4).ToArray())));
        File.WriteAllText(Path.Combine(dir, "m.lpm"), "<PrevMenu><Version>200</Version><Width>64</Width><Height>16</Height><Button><Item><Name>A</Name><Path>b.gal</Path><SettleImagePath>b.gal</SettleImagePath></Item><Item><Name>B</Name><Left>40</Left><Path>b.gal</Path><SettleImagePath>b.gal</SettleImagePath></Item></Button></PrevMenu>");
        using var files = GameFileSystem.Open(dir); using var fonts = new FontProvider(SystemFontCatalog.ScanSystem());
        var source = new MemoryScriptSource();
        void Page(string name, string xml) => source.Add(name + ".lsb", LiveMaker.Core.Formats.Lsc.LscReader.Read(System.Text.Encoding.UTF8.GetBytes("<Page><Version>200</Version><ParamType>1</ParamType><Command>" + xml + "</Command></Page>")));
        const string wait = "<Item Command='Wait'><Calc>TRUE</Calc><Time>700</Time><StopEvent>FALSE</StopEvent></Item>";
        Page("main", "<Item Command='VarNew' NotUpdate='1'><Name>log</Name><Type>4</Type><InitVal>\"\"</InitVal><Scope>0</Scope></Item>" + wait);
        foreach (string name in new[] { "down", "up", "select", "end", "notify" })
            Page(name, "<Item Command='Calc' NotUpdate='1'><Calc>log = log ++ \"" + name + ":\" ++ @ParamStr[0] ++ \",\" ++ @ParamStr[1] ++ \";\"</Calc></Item>" + (name == "select" ? wait : ""));
        using var vm = new LmVm(source) { Files = files }; vm.Start("main.lsb"); vm.Update(0);
        var parent = vm.Scene.Create("parent", SceneObjectKind.Box); parent.Set(PropertyType.PR_LEFT, 9); parent.Set(PropertyType.PR_TOP, 17);
        parent.Set(PropertyType.PR_WIDTH, 160); parent.Set(PropertyType.PR_HEIGHT, 120);
        var menu = vm.Scene.Create("menu", SceneObjectKind.PreviewMenu, parent.Name); menu.Set(PropertyType.PR_TOP, 70);
        parent.Set(PropertyType.PR_OFFSETX, 3); menu.Set(PropertyType.PR_OFFSETY, 4);
        vm.SetProperty(menu.Name, PropertyType.PR_SOURCE, "m.lpm"); menu.Set(PropertyType.PR_ONLBTNDOWN, "down.lsb");
        menu.Set(PropertyType.PR_ONSELECT, "select.lsb"); menu.Set(PropertyType.PR_ONPLAYEND, "end.lsb");
        var media = new GameMediaCache(files, LmEncoding.Cp932); var presenter = new ScenePresenter(vm, media, new(fonts, media), fonts);
        var input = new SceneInput(vm, presenter);
        void MouseEdge(int x, bool down)
        {
            presenter.Build(); input.Apply(Mouse(new(9 - 3 + x, 17 + 70 - 4 + 5), down, !down));
            if (down) { Assert.False(vm.Input.LeftClick); Assert.True(vm.Input.LeftDown); }
            vm.Update(vm.Now);
        }
        MouseEdge(7, true); MouseEdge(7, false); MouseEdge(46, true); MouseEdge(46, false); vm.Update(800); vm.Update(801);
        Assert.Equal("down:7,5;select:A,0;end:A,0;down:46,5;end:B,1;", vm.Expressions.Evaluator.Evaluate("log").AsString());
        var b = vm.Scene.Create("button", SceneObjectKind.Button); b.Set(PropertyType.PR_TOP, 82); b.Set(PropertyType.PR_LEFT, 106);
        b.Set(PropertyType.PR_WIDTH, 32); b.Set(PropertyType.PR_HEIGHT, 32); b.Set(PropertyType.PR_ONLBTNDOWN, "down.lsb");
        b.Set(PropertyType.PR_ONLBTNUP, "up.lsb"); b.Set(PropertyType.PR_ONNOTIFY, "notify.lsb"); presenter.Build();
        input.Apply(Mouse(new(111, 93), down: true)); input.Apply(Mouse(new(111, 93), up: true)); vm.Update(803);
        Assert.EndsWith("end:B,1;notify:,;", vm.Expressions.Evaluator.Evaluate("log").AsString(), StringComparison.Ordinal);
        MouseEdge(46, true); MouseEdge(46, false);
        Assert.EndsWith("down:46,5;select:B,1;", vm.Expressions.Evaluator.Evaluate("log").AsString(), StringComparison.Ordinal);
    }

    [Fact]
    public void HiddenSampleSystemControlsRoundTrip()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        var game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (string.IsNullOrEmpty(game)) Assert.Skip("Set LM_SAMPLE_GAME.");
        Directory.CreateDirectory(Evidence);
        var driver = new FlowDriver(Evidence);
        driver.Click("システム"); driver.Await("テキスト設定"); driver.Wait(320); driver.Capture("title-system");
        driver.Click("テキスト設定"); driver.Await("通常テキスト速度"); driver.Wait(320); driver.Capture("text-settings");
        driver.Click("通常テキスト速度"); driver.Await("スライダーテキスト速度"); driver.Wait(320); driver.Capture("text-slider-before");
        driver.Drag("スライダーテキスト速度", .6f); driver.Wait(320); driver.Capture("text-slider-after");
        driver.RightClick("スライダーテキスト速度"); driver.Await("キャンセル"); driver.Click("キャンセル");
        driver.Await("- キャンセル -"); driver.Click("- キャンセル -"); driver.Await("ロード");
        driver.Click("ロード"); driver.Await("ロードメニュー"); driver.Wait(320); driver.Capture("title-load");
        driver.RightClick("ロードメニュー"); driver.Await("スタート"); driver.Wait(320); driver.Capture("title-return"); driver.Finish();
        var result = GameApplication.Execute(new(game)
        {
            Hidden = true, VirtualTime = true, NoAudio = true, ExitMs = 180000, FrameDriver = driver.Update,
            ScreenshotDirectory = Evidence, SaveDirectory = Path.Combine(Evidence, "ui-saves-" + Guid.NewGuid().ToString("N"))
        });
        File.WriteAllText(Path.Combine(Evidence, "ui-result.json"), JsonSerializer.Serialize(result, JsonOptions));
        Assert.Empty(result.Errors); Assert.True(driver.Completed, driver.Failure);
    }
    [Fact]
    public void HiddenSampleDialogueToolbarScreensRoundTrip()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        var game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (string.IsNullOrEmpty(game)) Assert.Skip("Set LM_SAMPLE_GAME.");
        string directory = Path.Combine(Evidence, "dialogue"); Directory.CreateDirectory(directory);
        var driver = new FlowDriver(directory);
        driver.Click("スタート"); driver.AutoUntilDialogue(); driver.Wait(1000); driver.RememberDialogue(); driver.Capture("dialogue-toolbar");
        driver.Click("セーブ処理"); driver.Await("セーブメニュー"); driver.Wait(320); driver.Capture("dialogue-save");
        driver.RightClick("セーブメニュー"); driver.Await("メニュー"); driver.Wait(320); driver.CheckDialogue(); driver.Capture("dialogue-save-return");
        driver.Click("メニュー"); driver.Await("サウンド設定"); driver.Wait(320); driver.Capture("dialogue-system");
        driver.Click("- キャンセル -"); driver.Await("ログ"); driver.Wait(320); driver.CheckDialogue();
        driver.AutoUntilHistory(); driver.Wait(320); driver.RememberDialogue(); driver.Capture("dialogue-before-log"); driver.Click("ログ");
        HistoryScrolling(driver, "dialogue");
        driver.RightClick("メニュー背景"); driver.Await("メニュー"); driver.Wait(320); driver.CheckDialogue(); driver.Capture("dialogue-log-return"); driver.Finish();
        var result = GameApplication.Execute(new(game)
        {
            Hidden = true, VirtualTime = true, NoAudio = true, ExitMs = 180000, FrameDriver = driver.Update,
            ScreenshotDirectory = directory, SaveDirectory = Path.Combine(directory, "saves-" + Guid.NewGuid().ToString("N"))
        });
        File.WriteAllText(Path.Combine(directory, "ui-result.json"), JsonSerializer.Serialize(result, JsonOptions));
        Assert.Empty(result.Errors); Assert.True(driver.Completed, driver.Failure); AssertHistoryCaptures(result, "dialogue");
        // These optional character layers reference paths absent from the sample archive.
        Assert.All(result.Missing, missing => Assert.Contains(missing, new[]
        {
            "resource:runimage\\グラフィック\\キャラ\\ダミー.gal",
            "resource:グラフィック\\キャラ\\コマンド\\0.gal",
            "resource:グラフィック\\キャラ\\立ち\\表情\\立ち【顔色】ダミー.gal"
        }));
    }
    [Fact]
    public void HiddenOfficialSystemHistoryScrollsAndReturnsToTheSameDialogue()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        var official = Environment.GetEnvironmentVariable("LM_OFFICIAL_DIR");
        if (string.IsNullOrEmpty(official)) Assert.Skip("Set LM_OFFICIAL_DIR.");
        string directory = Path.Combine(Evidence, "official-history"); Directory.CreateDirectory(directory);
        var driver = new FlowDriver(directory);
        driver.Click("はじめから"); driver.AutoUntilHistory(); driver.Wait(1000); driver.RememberDialogue(); driver.Capture("official-toolbar");
        driver.Click("システム"); driver.Await("シナリオ回想"); driver.Wait(320); driver.Capture("official-system"); driver.Click("シナリオ回想");
        HistoryScrolling(driver, "official");
        driver.RightClick("メニュー背景"); driver.Await("シナリオ回想"); driver.Wait(320); driver.Capture("official-log-return-system");
        driver.RightClick("システムメニュー"); driver.Await("システム"); driver.Wait(320); driver.CheckDialogue(); driver.Capture("official-log-return"); driver.Finish();
        var result = GameApplication.Execute(new(Path.Combine(official, "mes-control", "runimage"))
        {
            Hidden = true, VirtualTime = true, NoAudio = true, ExitMs = 180000, FrameDriver = driver.Update,
            ScreenshotDirectory = directory, SaveDirectory = Path.Combine(directory, "saves-" + Guid.NewGuid().ToString("N"))
        });
        File.WriteAllText(Path.Combine(directory, "ui-result.json"), JsonSerializer.Serialize(result, JsonOptions));
        Assert.Empty(result.Errors); Assert.True(driver.Completed, driver.Failure); AssertHistoryCaptures(result, "official");
        Assert.Empty(result.Missing);
    }
    private static void AssertHistoryCaptures(GameRunResult result, string prefix)
    {
        foreach (string name in new[] { "log", "log-oldest", "log-keyboard", "log-wheel", "log-latest", "log-return" })
        {
            var capture = Assert.Single(result.Captures, c => Path.GetFileName(c.Path) == prefix + "-" + name + ".png");
            Assert.True(capture.TextPixels > 100, $"Missing rendered history/dialogue in {capture.Path}.");
        }
    }
    private const string HistoryMessage = "履歴用メッセージボックス", HistoryBar = "履歴用スクロールバー";
    private static void HistoryScrolling(FlowDriver driver, string prefix)
    {
        (string Text, int Scroll) latest = default, previous = default;
        int previousValue = 0;
        driver.AwaitObject(HistoryMessage); driver.Wait(320);
        driver.Check("history exceeds the viewport", frame =>
        {
            var bar = frame.Vm.Scene.Find(HistoryBar)!;
            Assert.True(bar.Get(PropertyType.PR_MAX).AsInt() > 0);
            Assert.Equal(bar.Get(PropertyType.PR_MAX).AsInt(), bar.Get(PropertyType.PR_VALUE).AsInt());
            latest = View(frame);
        });
        driver.Capture(prefix + "-log"); driver.Drag(HistoryBar, 0); driver.Wait(160);
        driver.Check("drag to oldest history", frame =>
        {
            Assert.Equal(0, frame.Vm.Scene.Find(HistoryBar)!.Get(PropertyType.PR_VALUE).AsInt());
            previous = View(frame); Assert.NotEqual(latest, previous);
        });
        driver.Capture(prefix + "-log-oldest"); driver.Key(264); driver.Wait(160);
        driver.Check("keyboard moves by one line and refreshes history", frame =>
        {
            var bar = frame.Vm.Scene.Find(HistoryBar)!;
            Assert.Equal(bar.Get(PropertyType.PR_SMALLCHANGE).AsInt(), bar.Get(PropertyType.PR_VALUE).AsInt());
            Assert.NotEqual(previous, View(frame)); previous = View(frame); previousValue = bar.Get(PropertyType.PR_VALUE).AsInt();
        });
        driver.Capture(prefix + "-log-keyboard"); driver.Wheel(-1); driver.Wait(160);
        driver.Check("wheel script refreshes history without recursive notifications", frame =>
        {
            Assert.True(frame.Vm.Scene.Find(HistoryBar)!.Get(PropertyType.PR_VALUE).AsInt() > previousValue);
            Assert.NotEqual(previous, View(frame));
        });
        driver.Capture(prefix + "-log-wheel"); driver.Drag(HistoryBar, 1); driver.Wait(160);
        driver.Check("return to latest history", frame => Assert.Equal(latest, View(frame))); driver.Capture(prefix + "-log-latest");
        static (string Text, int Scroll) View(GameFrame frame)
        {
            var playback = frame.Vm.Scene.Find(HistoryMessage)!.TextPlayback!;
            Assert.True(playback.DisplayOnly); Assert.NotEmpty(playback.VisibleText); return (playback.VisibleText, playback.ScrollY);
        }
    }
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static PlayerInput Mouse(Vector2 point, bool down = false, bool up = false) => new(point, true, down, up, false, 0, [], [], [], "", "", 0);
    private static Vector2 Center(SceneHit hit) => new(hit.Bounds.X + hit.Bounds.Width / 2, hit.Bounds.Y + hit.Bounds.Height / 2);
    private sealed class FlowDriver(string directory)
    {
        private readonly Queue<(string Name, Func<GameFrame, bool> Run)> steps = new();
        private readonly List<string> log = [];
        private long stepStart;
        private DialogueCheckpoint? dialogue;
        public bool Completed { get; private set; }
        public string Failure { get; private set; } = "";
        public void Click(string name)
        {
            Vector2? point = null;
            steps.Enqueue(("click " + name, frame =>
            {
                if (point is { } release) { frame.Input.Apply(Mouse(release, up: true), frame.Now); return true; }
                var hit = Find(frame, name);
                if (hit is null || (frame.Vm.Flip?.Progress(frame.Now) ?? 1) < 1) return false;
                point = Center(hit);
                if (frame.Presenter.HitTest(point.Value, 1) is not { } actual || actual.Owner != hit.Owner || actual.MenuIndex != hit.MenuIndex) { point = null; return false; }
                frame.Input.Apply(Mouse(point.Value, down: true), frame.Now); return false;
            }));
        }
        private static SceneHit? Find(GameFrame frame, string name) => frame.Presenter.Hits.LastOrDefault(h => frame.Vm.IsInputAvailable(h.Owner) &&
            h.Owner.Get(PropertyType.PR_IGNOREMOUSE).AsInt() is not (1 or 2 or 3) &&
            (h.Owner.Name == name || h.MenuIndex >= 0 && h.Owner.MenuItems[h.MenuIndex].Name.StartsWith(name, StringComparison.Ordinal) && h.Owner.MenuItems[h.MenuIndex].Enabled));
        public void Await(string name) => steps.Enqueue(("await " + name, frame => Find(frame, name) is not null && (frame.Vm.Flip?.Progress(frame.Now) ?? 1) >= 1));
        public void AwaitObject(string name) => steps.Enqueue(("await object " + name, frame => frame.Vm.Scene.Find(name) is { } item && frame.Vm.IsInputAvailable(item)));
        public void RightClick(string name)
        {
            Vector2? point = null;
            steps.Enqueue(("right-click " + name, frame =>
            {
                if (point is { } release) { frame.Input.Apply(Mouse(release) with { RightReleased = true }, frame.Now); return true; }
                var hit = Find(frame, name); if (hit is null) return false;
                point = Center(hit); frame.Input.Apply(Mouse(point.Value) with { RightPressed = true, RightDown = true }, frame.Now); return false;
            }));
        }
        public void Drag(string name, float fraction)
        {
            int stage = 0, before = 0; Vector2 point = default;
            steps.Enqueue(("drag " + name, frame =>
            {
                var hit = frame.Presenter.Hits.LastOrDefault(h => h.Owner.Name == name && h.Part == ControlPart.Thumb);
                if (hit?.Track is not { } track) return false;
                if (stage == 0)
                {
                    var start = Center(hit);
                    if (!hit.Contains(start))
                        start = Enumerable.Range(0, (int)hit.Bounds.Height).SelectMany(y => Enumerable.Range(0, (int)hit.Bounds.Width).Select(x => new Vector2(hit.Bounds.X + x + .5f, hit.Bounds.Y + y + .5f))).First(hit.Contains);
                    before = hit.Owner.Get(PropertyType.PR_VALUE).AsInt(); frame.Input.Apply(Mouse(start, down: true), frame.Now);
                    Assert.True(frame.Input.Captured?.Owner == hit.Owner && frame.Input.Captured.Part == ControlPart.Thumb,
                        $"Expected thumb at {start}, hit {frame.Presenter.HitTest(start)?.Owner.Name}/{frame.Input.Captured?.Part}, mask={hit.Contains(start)}");
                    stage++; return false;
                }
                if (stage == 1)
                {
                    point = hit.Owner.Get(PropertyType.PR_ORIENTATION).AsInt() == 1
                        ? new(track.X + track.Width / 2, track.Y + hit.ThumbLength / 2 + (track.Height - hit.ThumbLength) * fraction)
                        : new(track.X + hit.ThumbLength / 2 + (track.Width - hit.ThumbLength) * fraction, track.Y + track.Height / 2);
                    frame.Input.Apply(Mouse(point), frame.Now); stage++; return false;
                }
                frame.Input.Apply(Mouse(point, up: true), frame.Now);
                Assert.NotEqual(before, hit.Owner.Get(PropertyType.PR_VALUE).AsInt());
                Assert.InRange(hit.Owner.Get(PropertyType.PR_VALUE).AsInt(), hit.Owner.Get(PropertyType.PR_MIN).AsInt(), hit.Owner.Get(PropertyType.PR_MAX).AsInt());
                return true;
            }));
        }
        public void Wait(long milliseconds) => steps.Enqueue(("wait", frame => frame.Now - stepStart >= milliseconds));
        public void Check(string name, Action<GameFrame> check) => steps.Enqueue((name, frame => { check(frame); return true; }));
        public void RememberDialogue() => Check("remember dialogue", frame => dialogue = DialogueCheckpoint.From(frame.Vm));
        public void CheckDialogue() => Check("dialogue did not advance", frame =>
        {
            Assert.Null(frame.Vm.Scene.Find(HistoryMessage)); Assert.NotNull(dialogue); Assert.Equal(dialogue, DialogueCheckpoint.From(frame.Vm));
        });
        public void Key(int key)
        {
            bool pressed = false;
            steps.Enqueue(("key " + key, frame =>
            {
                var snapshot = Mouse(new(frame.Vm.Input.MouseX, frame.Vm.Input.MouseY));
                frame.Input.Apply(pressed ? snapshot with { ReleasedKeys = [key] } : snapshot with { PressedKeys = [key], DownKeys = [key] }, frame.Now);
                bool done = pressed; pressed = true; return done;
            }));
        }
        public void Wheel(float delta) => Check("wheel " + delta, frame => frame.Input.Apply(Mouse(new(frame.Vm.Input.MouseX, frame.Vm.Input.MouseY)) with { Wheel = delta }, frame.Now));
        public void AutoUntilHistory()
        {
            long next = 0;
            steps.Enqueue(("advance to scrollable history", frame =>
            {
                if (frame.Vm.HistoryFormats.GetValueOrDefault("") is { Formatted: true } format && frame.Vm.GetHistoryCount() >= format.Height + Math.Max(128, format.FontHeight * 6) &&
                    frame.Vm.Scene.Find("メッセージボックス") is { TextPlayback: { AtPageBoundary: true, Finished: false, DisplayOnly: false } } owner && frame.Vm.IsInputAvailable(owner))
                { if (frame.Vm.Input.LeftDown) frame.Input.AutoClick(); return true; }
                if (frame.Now >= next) { frame.Input.AutoClick(); next = frame.Now + 160; }
                return false;
            }));
        }
        public void AutoUntilDialogue()
        {
            long next = 0;
            steps.Enqueue(("advance to dialogue", frame =>
            {
                if (frame.Vm.Scene.Objects.Any(o => o.TextPlayback?.VisibleText.Contains("用意はよろしいですか", StringComparison.Ordinal) == true))
                { if (frame.Vm.Input.LeftDown) frame.Input.AutoClick(); return true; }
                if (frame.Now >= next) { frame.Input.AutoClick(); next = frame.Now + 160; }
                return false;
            }));
        }
        public void Capture(string name) => steps.Enqueue(("capture " + name, frame => { frame.CaptureName = name; Dump(frame, name); return true; }));
        public void Finish() => steps.Enqueue(("finish", frame => { Completed = true; frame.Stop = true; return true; }));
        public void Update(GameFrame frame)
        {
            frame.Input.Apply(Mouse(new(frame.Vm.Input.MouseX, frame.Vm.Input.MouseY)), frame.Now);
            if (steps.Count == 0) return;
            var (name, run) = steps.Peek();
            if (run(frame)) { log.Add($"{frame.Now}: {name}"); steps.Dequeue(); stepStart = frame.Now; File.WriteAllLines(Path.Combine(directory, "ui-flow.log"), log); }
            else if (frame.Now - stepStart > 20000)
            {
                Failure = $"Timed out at {name}; scene is in {directory}/timeout.json";
                Dump(frame, "timeout"); frame.CaptureName = "timeout"; frame.Stop = true;
            }
        }
        private void Dump(GameFrame frame, string name) => File.WriteAllText(Path.Combine(directory, name + ".json"), JsonSerializer.Serialize(new
        {
            frame.Now, frame.Vm.Location, frame.Vm.PageCount, frame.Vm.HistoryCount, frame.Vm.HistoryFormats, ReadCount = frame.Vm.ReadMarks.Count, frame.Vm.Diagnostics.Unimplemented,
            Objects = frame.Vm.Scene.DrawOrder().Select(o => new { o.Name, Kind = o.Kind.ToString(), o.Parent, Properties = o.Properties.ToDictionary(p => p.Key.ToString(), p => p.Value.AsString()), o.MenuItems,
                Text = o.TextPlayback is { } t ? new { t.Origin, t.PageIndex, t.GlyphIndex, t.VisibleText, t.DisplayOnly, t.ScrollY } : null }),
            Hits = frame.Presenter.Hits.Select(h => new { h.Owner.Name, h.MenuIndex, h.Part, h.Bounds, Item = h.MenuIndex >= 0 ? h.Owner.MenuItems[h.MenuIndex].Name : "" })
        }, JsonOptions));
    }
    private sealed record DialogueCheckpoint(ScriptLocation Origin, int Page, int Glyph, string Text, long Pages, int History, int Read)
    {
        public static DialogueCheckpoint From(LmVm vm)
        {
            var owner = vm.Scene.Find("メッセージボックス")!; Assert.True(vm.IsInputAvailable(owner));
            var text = owner.TextPlayback!; Assert.True(text.AtPageBoundary); Assert.False(text.DisplayOnly);
            return new(text.Origin, text.PageIndex, text.GlyphIndex, text.VisibleText, vm.PageCount, vm.HistoryCount, vm.ReadMarks.Count);
        }
    }
}
