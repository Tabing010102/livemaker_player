using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Core.Archive;
using LiveMaker.Tests.Archive;
using LiveMaker.Tests.Cinema;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Vm;

public sealed class ControlTests
{
    [Fact]
    public void OpeningMeasuresBeforePresentationAndAWaitInTheHandlerStartsTheDelay()
    {
        var scripts = new MemoryScriptSource();
        var create = ExecutionTests.Command(CommandType.Menu); create.NotUpdate = 0;
        foreach (var (property, value) in new[] { (PropertyType.PR_NAME, "\"m\""), (PropertyType.PR_TEXT, "\"row\""),
            (PropertyType.PR_ONOPENING, "\"before.lsb\""), (PropertyType.PR_ONOPENED, "\"after.lsb\""), (PropertyType.PR_DELAY, "20") })
            create.Components.Add(new(property, ExpressionParser.Parse(value)));
        scripts.Add("main.lsb", ExecutionTests.Script(create, ExecutionTests.Wait("TRUE", 1000)));
        scripts.Add("before.lsb", ExecutionTests.Script(ExecutionTests.Calc("SetProp(@Sender, PR_LEFT, GetProp(@Sender, PR_WIDTH))"),
            ExecutionTests.Call("place.lsb", "")));
        scripts.Add("place.lsb", ExecutionTests.Script(ExecutionTests.Calc("SetProp(@Sender, PR_TOP, 40)"), ExecutionTests.Wait("TRUE", 100)));
        scripts.Add("after.lsb", ExecutionTests.Script());
        using var vm = new LmVm(scripts); var events = new List<VmTraceEntry>(); vm.Diagnostics.Trace += events.Add;
        vm.Start("main.lsb"); vm.Update(0);
        var menu = vm.Scene.Find("m")!; Assert.True(vm.IsMenuAwaitingOpening(menu)); Assert.False(vm.IsInputAvailable(menu));
        vm.Update(10, 1); Assert.True(vm.IsMenuAwaitingOpening(menu)); // split after just the X setter
        vm.Update(50); Assert.False(vm.IsMenuAwaitingOpening(menu)); Assert.True(vm.IsInputAvailable(menu));
        Assert.True(menu.Get(PropertyType.PR_LEFT).AsInt() > 0); Assert.Equal(40, menu.Get(PropertyType.PR_TOP).AsInt());
        vm.Update(69); Assert.Equal(MenuPhase.Opening, menu.Control.Phase);
        vm.Update(70); Assert.Equal(MenuPhase.Open, menu.Control.Phase);
        Assert.Equal(new[] { "PR_ONOPENING", "PR_ONOPENED" }, events.Where(e => e.Kind == "dispatch").Select(e => e.Detail));
    }

    [Fact]
    public void EachPreviewSelectionKeepsItsCompletionWhileAnEarlierHandlerWaits()
    {
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", ExecutionTests.Script(ExecutionTests.Wait("TRUE", 1000)));
        scripts.Add("completion.lsb", ExecutionTests.Script(ExecutionTests.Calc("log = log ++ @ParamStr[0]"), ExecutionTests.Wait("TRUE", 100, stop: true)));
        using var vm = new LmVm(scripts); vm.Start("main.lsb"); vm.Update(0);
        vm.Expressions.Variables.Declare("log", OperandType.String, VariableScope.Global, () => "");
        var bar = vm.Scene.Create("bar", SceneObjectKind.PreviewMenu); bar.MenuItems.AddRange([new("A"), new("B")]);
        bar.Set(PropertyType.PR_ONPLAYEND, "completion.lsb");
        Assert.True(vm.ActivateMenuItem("bar", 0)); vm.Update(1);
        Assert.True(vm.ActivateMenuItem("bar", 1)); vm.Update(2); Assert.Equal("A", vm.Expressions.Evaluator.Evaluate("log").AsString());
        vm.Update(101); vm.Update(102); Assert.Equal("AB", vm.Expressions.Evaluator.Evaluate("log").AsString());
    }

    [Fact]
    public void ControlMeasurementsResolveOncePerBuildAndNoticeNewHigherMounts()
    {
        using var temp = new ArchiveTemporaryDirectory(); string game = temp.File("game"); Directory.CreateDirectory(game);
        static byte[] Gal(int width) => Core.Formats.Gal.GalEncoder.Encode(new(width, 1, new byte[width * 4]));
        using (var writer = new VfWriter(Path.Combine(game, "game.dat"))) { writer.Add("ui\\frame.gal", Gal(3)); writer.Write(); }
        using var files = GameFileSystem.Open(game, language: "en"); using var vm = Idle(); vm.Files = files;
        var menu = vm.Scene.Create("list", SceneObjectKind.Menu);
        const string source = "ui/frame.gal"; menu.Set(PropertyType.PR_BORDERSOURCETL, source); menu.Set(PropertyType.PR_BORDERSOURCEBR, source);
        LmVm.ControlMeasurePass Pass() => new(files.BeginReadBatch());
        int Width(LmVm.ControlMeasurePass? pass = null) => vm.GetControlSize(menu, pass ?? Pass()).Width;
        var first = Pass(); Assert.Equal(6, Width(first)); Assert.Single(first.Sizes);
        Directory.CreateDirectory(Path.Combine(game, "UI")); var loose = Path.Combine(game, "UI", "FRAME.PNG"); File.WriteAllBytes(loose, Gal(5));
        Assert.Equal(6, Width(first)); Assert.Equal(10, Width());
        File.WriteAllBytes(loose, Gal(6)); File.SetLastWriteTimeUtc(loose, DateTime.UtcNow.AddSeconds(2)); Assert.Equal(12, Width());
        var tr = Path.Combine(files.TranslationFilesDirectory!, "ui"); Directory.CreateDirectory(tr); File.WriteAllBytes(Path.Combine(tr, "frame.bmp"), Gal(7));
        Assert.Equal(14, Width()); files.SetTranslationOverride("ui/frame.jpg", Gal(9)); Assert.Equal(18, Width());
        files.SetLanguage(null); Assert.Equal(12, Width()); File.Delete(loose); Assert.Equal(6, Width());
        menu.Set(PropertyType.PR_BORDERSOURCETL, "missing.gal"); Assert.Equal(3, Width());
        File.WriteAllBytes(Path.Combine(game, "missing.jpg"), Gal(4)); Assert.Equal(7, Width());
        int reads = 0; var payload = Gal(2);
        files.MountSaveResources(key => { reads++; return key == "save:x.gal" ? payload : null; }, (_, _) => { });
        menu.Set(PropertyType.PR_BORDERSOURCETL, "save:x.gal"); menu.Set(PropertyType.PR_BORDERSOURCEBR, "save:x.gal");
        var build = Pass(); Assert.Equal(4, Width(build)); var firstReads = reads; payload = Gal(8);
        Assert.Equal(4, Width(build)); Assert.Equal(firstReads, reads); Assert.Equal(16, Width());
    }

    [Fact]
    public void MenuNavigationKeepsOriginalIndicesAndIndependentChecks()
    {
        var vm = Idle(); var menu = vm.Scene.Create("menu", SceneObjectKind.Menu);
        vm.SetProperty(menu.Name, PropertyType.PR_TEXT, "zero\r\none\r\ntwo\r\nthree\r\nfour");
        vm.SetProperty(menu.Name, PropertyType.PR_ROWCOUNT, 2);
        menu.MenuItems[1].Visible = false;
        vm.Expressions.Evaluator.Evaluate("SetCheck(\"menu\", 2, TRUE)");
        Key(vm, 40, 1); Assert.Equal(0, menu.Control.ActiveIndex);
        Key(vm, 40, 2); Assert.Equal(2, menu.Control.ActiveIndex);
        Key(vm, 34, 3); Assert.Equal(4, menu.Control.ActiveIndex); Assert.Equal(3, menu.Get(PropertyType.PR_TOPINDEX).AsInt());
        Key(vm, 40, 4); Assert.Equal(4, menu.Control.ActiveIndex);
        Assert.True(vm.ActivateMenuItem("menu", 2));
        Assert.Equal(2, vm.Expressions.Evaluator.Evaluate("@SelIndex").AsInt());
        Assert.True(menu.MenuItems[2].Checked); Assert.False(menu.MenuItems[2].Selected);
        Assert.Equal([0, 1, 2, 3, 4], menu.MenuItems.Select(m => m.OriginalIndex));
    }
    [Fact]
    public void PreviewNavigationIncludesDisabledVisibleItemsAndToggleGroupsDoNotShareChecks()
    {
        var vm = Idle(); var menu = vm.Scene.Create("preview", SceneObjectKind.PreviewMenu);
        menu.Set(PropertyType.PR_HANDLEKEY, true);
        menu.MenuItems.AddRange([new("skip", -1, 0), new("auto", -1, 1), new("hidden", 0, 2) { Visible = false }, new("disabled", 0, 3) { Enabled = false }]);
        Key(vm, 37, 1); Assert.Equal(3, menu.Control.ActiveIndex); Assert.False(vm.ActivateMenuItem(menu.Name, 3));
        Key(vm, 39, 2); Assert.Equal(0, menu.Control.ActiveIndex);
        Assert.True(vm.ActivateMenuItem(menu.Name, 0)); vm.Update(3); Assert.True(vm.ActivateMenuItem(menu.Name, 1)); vm.Update(4);
        Assert.All(menu.MenuItems.Take(2), m => { Assert.True(m.Selected); Assert.False(m.Checked); });
        vm.ActivateMenuItem(menu.Name, 0); Assert.False(menu.MenuItems[0].Selected); Assert.True(menu.MenuItems[1].Selected);
    }
    [Fact]
    public void ButtonGroupAllowAllUpAndClickedCompletionAreSeparate()
    {
        var vm = Idle(); var trace = new List<VmTraceEntry>(); vm.Diagnostics.Trace += trace.Add;
        var a = vm.Scene.Create("a", SceneObjectKind.Button); var b = vm.Scene.Create("b", SceneObjectKind.Button);
        vm.SetProperty("a", PropertyType.PR_GROUPINDEX, 7); vm.SetProperty("b", PropertyType.PR_GROUPINDEX, 7);
        vm.SetProperty("a", PropertyType.PR_ALLOWALLUP, true); Assert.True(b.Get(PropertyType.PR_ALLOWALLUP).AsBool());
        a.Set(PropertyType.PR_ONNOTIFY, "event.lsb"); a.Set(PropertyType.PR_ONPLAYEND, "event.lsb");
        vm.ActivateButton(a); vm.Update(1);
        Assert.True(a.Get(PropertyType.PR_SELECTED).AsBool()); Assert.True(a.Control.Clicked);
        Assert.Single(trace, e => e.Kind == "dispatch" && e.Detail == "PR_ONNOTIFY");
        Assert.DoesNotContain(trace, e => e.Kind == "dispatch" && e.Detail == "PR_ONPLAYEND");
        vm.Update(2); Assert.False(a.Control.Clicked); Assert.Single(trace, e => e.Kind == "dispatch" && e.Detail == "PR_ONPLAYEND");
        vm.ActivateButton(b); Assert.False(a.Get(PropertyType.PR_SELECTED).AsBool());
        vm.ActivateButton(b); Assert.False(b.Get(PropertyType.PR_SELECTED).AsBool());
        vm.SetProperty("a", PropertyType.PR_ALLOWALLUP, false);
        vm.ActivateButton(b); vm.ActivateButton(b); Assert.True(b.Get(PropertyType.PR_SELECTED).AsBool());
    }
    [Fact]
    public void PreviewImagesUseTheLastTransitionAndAnEmptySettleKeepsTheRunningImage()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        files.WriteAllBytes("mem:controls/m.lpm", """
            <PrevMenu><Button>
            <Item><Name>toggle</Name><Group>-1</Group><Path>up</Path><InImagePath>in</InImagePath><OutImagePath>out</OutImagePath>
            <DisImagePath>dis</DisImagePath><DisInImagePath>di</DisInImagePath><DisOutImagePath>do</DisOutImagePath>
            <DownImagePath>on</DownImagePath><DownInImagePath>oni</DownInImagePath><DownOutImagePath>ono</DownOutImagePath><SettleImagePath>unused</SettleImagePath></Item>
            <Item><Name>plain</Name><Path>motion.lmt</Path><SettlePrevPath>preview.lmt</SettlePrevPath></Item>
            </Button></PrevMenu>
            """u8);
        foreach (var (name, frames) in new[] { ("motion", 60), ("preview", 6) })
            files.WriteAllBytes("mem:controls/" + name + ".lmt", CinemaFixture.Document(111, true, 0, default, true, new CinemaFixture.Track(CinemaFixture.Box(), frames)).OriginalBytes.Span);
        using var vm = Idle(); vm.Files = files;
        var menu = vm.Scene.Create("m", SceneObjectKind.PreviewMenu); vm.SetProperty("m", PropertyType.PR_SOURCE, "mem:controls/m.lpm");
        string Current() => vm.GetProperty("\u0001m\u00010", PropertyType.PR_SOURCE).AsString().Split('\\').Last();
        Assert.Equal("up", Current()); vm.SetActiveMenuItem(menu, 0); Assert.Equal("in", Current());
        vm.SetActiveMenuItem(menu, -1); Assert.Equal("out", Current()); vm.Update(1); vm.Update(2); Assert.Equal("up", Current());
        vm.SetActiveMenuItem(menu, 0); vm.Expressions.Evaluator.Evaluate("SetEnabled(\"m\", 0, FALSE)"); Assert.Equal("dis", Current());
        vm.SetActiveMenuItem(menu, -1); Assert.Equal("do", Current()); vm.SetActiveMenuItem(menu, 0); Assert.Equal("di", Current());
        vm.Expressions.Evaluator.Evaluate("SetSelected(\"m\", 0, TRUE)"); Assert.Equal("on", Current());
        vm.SetActiveMenuItem(menu, -1); Assert.Equal("ono", Current()); vm.SetActiveMenuItem(menu, 0); Assert.Equal("oni", Current());
        vm.Expressions.Evaluator.Evaluate("SetEnabled(\"m\", 0, TRUE)"); Assert.Equal("up", Current());
        Assert.True(vm.ActivateMenuItem("m", 0)); Assert.Equal("up", Current()); // toggle off; not SettleImagePath

        vm.SetActiveMenuItem(menu, 1); vm.Update(5); vm.Update(45);
        var running = Assert.IsType<SceneCinema>(menu.MenuItems[1].Animation.Cinema); long frame = running.Frame;
        Assert.True(vm.ActivateMenuItem("m", 1)); Assert.Null(menu.PreviewSelection!.Image); Assert.NotNull(menu.PreviewSelection.Overlay);
        vm.Update(95); Assert.False(menu.PreviewSelection.Complete); Assert.Same(running, menu.MenuItems[1].Animation.Cinema); Assert.True(running.Frame > frame);
        vm.Update(145); Assert.True(menu.PreviewSelection.Complete); Assert.Same(running, menu.MenuItems[1].Animation.Cinema);
    }
    [Fact]
    public void PreviewChildNamesSurviveAMenuRenameCabinetAndSaveWithoutChangingGetVisible()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        files.WriteAllBytes("mem:m.lpm", "<PrevMenu><Button><Item><Name>00</Name><Left>17</Left><Top>-5</Top><Path>icon.gal</Path></Item></Button></PrevMenu>"u8);
        files.WriteAllBytes("mem:icon.gal", LiveMaker.Core.Formats.Gal.GalEncoder.Encode(new(3, 2, new byte[24])));
        using var vm = Idle(); vm.Files = files;
        const string first = "\u0001map\u00010", next = "\u0001map\u00011";
        var old = vm.Scene.Create("map", SceneObjectKind.PreviewMenu); vm.SetProperty("map", PropertyType.PR_SOURCE, "mem:m.lpm");
        vm.Scene.Create("bag", SceneObjectKind.Cabinet, "\x03"); vm.Scene.Reparent(old, "bag");
        vm.Scene.Create("map", SceneObjectKind.PreviewMenu); vm.SetProperty("map", PropertyType.PR_SOURCE, "mem:m.lpm");
        bool Query(string fn, string name) => vm.Expressions.Evaluator.Evaluate($"{fn}(\"{name}\")").AsBool();
        Assert.True(Query("InCabinet", first)); Assert.True(Query("InPrimary", next)); Assert.False(Query("InPrimary", first));
        Assert.Equal("map_2", vm.GetProperty(first, PropertyType.PR_PARENT).AsString());
        Assert.Equal([17, -5, 3, 2], new[] { PropertyType.PR_LEFT, PropertyType.PR_TOP, PropertyType.PR_ORIGWIDTH, PropertyType.PR_ORIGHEIGHT }.Select(p => vm.GetProperty(next, p).AsInt()));
        vm.SetProperty(next, PropertyType.PR_VISIBLE, false); Assert.True(vm.Expressions.Evaluator.Evaluate("GetVisible(\"map\",0)").AsBool());
        Assert.True(vm.SaveGame(0, "nested menus")); Assert.True(vm.LoadGame(0));
        Assert.True(Query("InCabinet", first)); Assert.True(Query("InPrimary", next)); Assert.False(vm.GetProperty(next, PropertyType.PR_VISIBLE).AsBool());
        vm.Scene.Delete("map_2"); Assert.False(Query("Exists", first)); Assert.True(Query("Exists", next));
        vm.SetProperty("map", PropertyType.PR_SOURCE, ""); Assert.False(Query("Exists", next));
    }
    [Theory]
    [InlineData("", "", "", "", "", "up", "up", "up")]
    [InlineData("dis", "", "", "", "", "dis", "up", "up")]
    [InlineData("dis", "di", "do", "", "", "dis", "di", "do")]
    [InlineData("dis", "di", "do", "on", "", "on", "on", "on")]
    [InlineData("dis", "di", "do", "on", "oni", "on", "oni", "on")]
    public void DisabledToggleUsesDifferentFallbacksForSetSelectedAndKeyboardTransitions(string dis, string di, string dout,
        string down, string downIn, string afterSet, string afterIn, string afterOut)
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        files.WriteAllBytes("mem:m.lpm", System.Text.Encoding.UTF8.GetBytes($"""
            <PrevMenu><Button><Item><Name>A</Name><Group>-1</Group><Path>up</Path><DisImagePath>{dis}</DisImagePath>
            <DisInImagePath>{di}</DisInImagePath><DisOutImagePath>{dout}</DisOutImagePath><DownImagePath>{down}</DownImagePath>
            <DownInImagePath>{downIn}</DownInImagePath></Item><Item><Name>B</Name></Item></Button></PrevMenu>
            """));
        using var vm = Idle(); vm.Files = files; var menu = vm.Scene.Create("m", SceneObjectKind.PreviewMenu);
        vm.SetProperty("m", PropertyType.PR_SOURCE, "mem:m.lpm"); menu.Set(PropertyType.PR_HANDLEKEY, true); menu.Set(PropertyType.PR_ONMAPIN, "event.lsb");
        var trace = new List<VmTraceEntry>(); vm.Diagnostics.Trace += trace.Add;
        string PathNow() => ControlVisual.ItemSource(menu.PreviewMenu!.Buttons[0], menu.MenuItems[0], menu.Control.ActiveIndex == 0);
        vm.Expressions.Evaluator.Evaluate("SetEnabled(\"m\",0,FALSE)"); Assert.Equal(dis, PathNow());
        Key(vm, 39, 1); Assert.Equal(0, menu.Control.ActiveIndex); Assert.Equal(di.Length > 0 ? di : dis, PathNow());
        Assert.Contains(trace, e => e.Detail == "PR_ONMAPIN:A"); Key(vm, 13, 2); Assert.Null(menu.PreviewSelection);
        Key(vm, 39, 3); Assert.Equal(dout.Length > 0 ? dout : dis, PathNow());
        vm.Expressions.Evaluator.Evaluate("SetSelected(\"m\",0,TRUE)"); Assert.Equal(afterSet, PathNow());
        Key(vm, 39, 4); Assert.Equal(afterIn, PathNow()); Key(vm, 39, 5); Assert.Equal(afterOut, PathNow());
    }
    [Theory]
    [InlineData(SceneObjectKind.Slider, 1, 38, 55)]
    [InlineData(SceneObjectKind.Scrollbar, 1, 38, 45)]
    [InlineData(SceneObjectKind.Slider, 0, 39, 55)]
    [InlineData(SceneObjectKind.Scrollbar, 0, 39, 55)]
    public void NumericControlsNotifyOnlyUserChangesWithCorrectDirection(SceneObjectKind kind, int orientation, int key, int expected)
    {
        var vm = Idle(); var slider = vm.Scene.Create("value", kind); var events = new List<VmTraceEntry>(); vm.Diagnostics.Trace += events.Add;
        slider.Set(PropertyType.PR_ONNOTIFY, "event.lsb"); slider.Set(PropertyType.PR_ORIENTATION, orientation); slider.Set(PropertyType.PR_SMALLCHANGE, 5);
        vm.SetProperty(slider.Name, PropertyType.PR_VALUE, 50); vm.Update(1);
        Assert.DoesNotContain(events, e => e.Kind == "dispatch");
        Key(vm, key, 2); Assert.Equal(expected, slider.Get(PropertyType.PR_VALUE).AsInt());
        Assert.Single(events, e => e.Kind == "dispatch" && e.Detail == $"PR_ONNOTIFY:{expected}");
        vm.SetProperty(slider.Name, PropertyType.PR_VALUE, 500); Assert.Equal(100, slider.Get(PropertyType.PR_VALUE).AsInt());
        int before = events.Count;
        Assert.False(vm.ChangeControlValue(slider, 100)); vm.Update(3); Assert.Equal(before, events.Count);
    }
    [Fact]
    public void RepeatAndKeyArraysAreFocusedBatchedAndReadableMoreThanOnce()
    {
        var vm = Idle(); var trace = new List<VmTraceEntry>(); vm.Diagnostics.Trace += trace.Add;
        var a = vm.Scene.Create("a", SceneObjectKind.Slider); var b = vm.Scene.Create("b", SceneObjectKind.Slider);
        a.Set(PropertyType.PR_ONKEYDOWN, "event.lsb"); b.Set(PropertyType.PR_ONKEYDOWN, "event.lsb");
        vm.FocusControl("a"); vm.Input.KeysDown.UnionWith([39, 16]); vm.Input.KeysClicked.UnionWith([39, 16]); vm.Update(1);
        Assert.Equal(1, a.Get(PropertyType.PR_VALUE).AsInt()); Assert.Equal(0, b.Get(PropertyType.PR_VALUE).AsInt());
        Assert.Equal("a", Assert.Single(trace, e => e.Kind == "dispatch").Sender);
        Assert.Equal("PR_ONKEYDOWN:16", Assert.Single(trace, e => e.Kind == "dispatch").Detail);
        vm.Update(400); Assert.Equal(1, a.Get(PropertyType.PR_VALUE).AsInt());
        vm.Update(401); Assert.Equal(2, a.Get(PropertyType.PR_VALUE).AsInt());
        Assert.True(vm.Expressions.Evaluator.Evaluate("@KeyPush[39] && @KeyPush[39]").AsBool());
        vm.Input.KeysDown.Clear(); vm.Update(402); Assert.False(vm.Expressions.Evaluator.Evaluate("@KeyPush[39]").AsBool());
    }
    [Fact]
    public void EditCommitsUnicodeAtGraphemeBoundariesAndReadOnlyStillSelects()
    {
        var vm = Idle(); var edit = vm.Scene.Create("edit", SceneObjectKind.Edit); vm.FocusControl(edit.Name);
        vm.CommitEditText("中😀a\u0301\r\n"); Assert.Equal("中😀a\u0301", edit.Get(PropertyType.PR_TEXT).AsString());
        vm.SetEditComposition("组字", 1); Assert.Equal("中😀a\u0301", edit.Get(PropertyType.PR_TEXT).AsString());
        Key(vm, 8, 0); Assert.Equal("中😀a\u0301", edit.Get(PropertyType.PR_TEXT).AsString()); vm.SetEditComposition("", 0);
        Key(vm, 8, 1); Assert.Equal("中😀", edit.Get(PropertyType.PR_TEXT).AsString());
        Key(vm, 8, 2); Assert.Equal("中", edit.Get(PropertyType.PR_TEXT).AsString());
        vm.SetProperty(edit.Name, PropertyType.PR_READONLY, true); vm.CommitEditText("ignored"); Key(vm, 8, 3);
        Assert.Equal("中", edit.Get(PropertyType.PR_TEXT).AsString());
        vm.Input.KeysDown.Add(17); Key(vm, 65, 4); Assert.Equal("中", edit.Control.Edit.SelectedText(edit.Get(PropertyType.PR_TEXT).AsString()));
    }
    [Fact]
    public void GaugeUsesFullRangeSpeedAndDelayedLossTail()
    {
        var vm = Idle(); var gauge = vm.Scene.Create("gauge", SceneObjectKind.Gauge);
        vm.SetProperty(gauge.Name, PropertyType.PR_VALUE, 80); gauge.Set(PropertyType.PR_DELAY, 1000); gauge.Set(PropertyType.PR_DURATION, 500);
        vm.Update(1); vm.SetProperty(gauge.Name, PropertyType.PR_VALUE, 40); vm.Update(101);
        Assert.Equal(70, gauge.Control.Gauge.DisplayValue); Assert.Equal(80, gauge.Control.Gauge.LossValue); Assert.True(gauge.Get(PropertyType.PR_PLAYING).AsBool());
        vm.Update(401); Assert.Equal(40, gauge.Control.Gauge.DisplayValue); Assert.Equal(80, gauge.Control.Gauge.LossValue);
        vm.Update(601); Assert.Equal(70, gauge.Control.Gauge.LossValue);
        vm.Update(901); Assert.False(gauge.Get(PropertyType.PR_PLAYING).AsBool());
    }
    [Fact]
    public void FocusRejectsPausedAncestorHiddenAndCabinetObjects()
    {
        var vm = Idle(); var parent = vm.Scene.Create("parent", SceneObjectKind.Box); var child = vm.Scene.Create("child", SceneObjectKind.Edit, parent.Name);
        Assert.True(vm.FocusControl(child.Name)); parent.Set(PropertyType.PR_PAUSED, true); Assert.False(vm.IsInputAvailable(child)); vm.Update(1); Assert.Null(vm.FocusedControl);
        parent.Set(PropertyType.PR_PAUSED, false); parent.Set(PropertyType.PR_VISIBLE, false); Assert.False(vm.FocusControl(child.Name));
        parent.Set(PropertyType.PR_VISIBLE, true); vm.Scene.Create("cabinet", SceneObjectKind.Cabinet); vm.Scene.Reparent(parent, "cabinet"); Assert.False(vm.IsInputAvailable(child));
    }
    [Fact]
    public void SaveRestorePreservesControlValuesSelectionsCaretFocusAndGaugeClock()
    {
        using var vm = Idle();
        var menu = vm.Scene.Create("menu", SceneObjectKind.PreviewMenu);
        menu.MenuItems.AddRange([new("empty", 0, 0) { Visible = false }, new("toggle", -1, 1) { Selected = true, Checked = true }]);
        vm.SetActiveMenuItem(menu, 1);
        var slider = vm.Scene.Create("slider", SceneObjectKind.Slider); vm.SetProperty(slider.Name, PropertyType.PR_VALUE, 67);
        var edit = vm.Scene.Create("edit", SceneObjectKind.Edit); vm.SetProperty(edit.Name, PropertyType.PR_TEXT, "中文😀");
        edit.Control.Edit.Select("中文😀", 1, 4); vm.FocusControl(edit.Name);
        var gauge = vm.Scene.Create("gauge", SceneObjectKind.Gauge); vm.SetProperty(gauge.Name, PropertyType.PR_VALUE, 80);
        gauge.Set(PropertyType.PR_DELAY, 1000); gauge.Set(PropertyType.PR_DURATION, 500);
        vm.Update(1); vm.SetProperty(gauge.Name, PropertyType.PR_VALUE, 40); vm.Update(101);
        string fingerprint = vm.GetSaveFingerprint(); Assert.True(vm.SaveGame(0, "controls"));
        vm.Update(1000); vm.SetProperty(edit.Name, PropertyType.PR_TEXT, "changed"); Assert.True(vm.LoadGame(0));
        Assert.Equal(fingerprint, vm.GetSaveFingerprint());
        Assert.Equal("edit", vm.FocusedControl!.Name); Assert.Equal("中文😀", vm.GetProperty("edit", PropertyType.PR_TEXT).AsString());
        Assert.Equal("文😀", vm.FocusedControl.Control.Edit.SelectedText("中文😀"));
        Assert.Equal(67, vm.GetProperty("slider", PropertyType.PR_VALUE).AsInt());
        Assert.Equal(1, vm.Scene.Find("menu")!.Control.ActiveIndex); Assert.True(vm.Scene.Find("menu")!.MenuItems[1].Selected);
        Assert.Equal(70, vm.Scene.Find("gauge")!.Control.Gauge.DisplayValue); Assert.Equal(80, vm.Scene.Find("gauge")!.Control.Gauge.LossValue);
        vm.Update(1100); Assert.Equal(60, vm.Scene.Find("gauge")!.Control.Gauge.DisplayValue);
    }
    [Fact]
    public void MenuCaptionHelperCanReturnAnArrayAcrossSaveAndNestedCall()
    {
        var scripts = new MemoryScriptSource();
        scripts.Add("main.lsb", ExecutionTests.Script(ExecutionTests.Variable("captions", OperandType.String, VariableScope.Global, "\"\""), ExecutionTests.Call("helper.lsb", "captions")));
        scripts.Add("helper.lsb", ExecutionTests.Script(ExecutionTests.Calc("SetArray(@Result, 2)"), ExecutionTests.Calc("@Result[0] = \"first\""),
            ExecutionTests.Wait("TRUE", 100), ExecutionTests.Calc("@Result[1] = \"second\"")));
        using var vm = new LmVm(scripts); vm.Start("main.lsb"); vm.Update(0); Assert.True(vm.SaveGame(0, "array return"));
        vm.Update(10); Assert.True(vm.LoadGame(0)); vm.Update(110);
        Assert.Empty(vm.Diagnostics.Errors); Assert.Equal("first\r\nsecond", vm.Expressions.Evaluator.Evaluate("ArrayToString(captions)").AsString());
    }
    [Fact]
    public void ToolbarSelectionCanDisableAlreadyQueuedMessageIdleWithoutAdvancingText()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", ExecutionTests.Script(ExecutionTests.Wait("TRUE", 10000)));
        source.Add("select.lsb", ExecutionTests.Script(ExecutionTests.Calc("SetProp(\"message\", PR_ONIDLE, \"\")")));
        source.Add("idle.lsb", ExecutionTests.Script(ExecutionTests.Calc("advanced = advanced + 1")));
        using var vm = new LmVm(source); vm.Expressions.Variables.Declare("advanced", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Start("main.lsb"); vm.Update(0);
        var message = vm.Scene.Create("message", SceneObjectKind.Message); message.Set(PropertyType.PR_ONIDLE, "idle.lsb");
        var toolbar = vm.Scene.Create("toolbar", SceneObjectKind.PreviewMenu); toolbar.MenuItems.Add(new("save", originalIndex: 0)); toolbar.Set(PropertyType.PR_ONSELECT, "select.lsb");
        vm.Input.LeftClick = true; vm.ActivateMenuItem(toolbar.Name, 0); vm.Update(1); vm.Update(2);
        Assert.Equal(0, vm.Expressions.Evaluator.Evaluate("advanced").AsInt()); Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void KeyDownExitPreservesTheWheelSnapshotForIdleAndResumesTheRootWait()
    {
        var source = new MemoryScriptSource();
        source.Add("main.lsb", ExecutionTests.Script(ExecutionTests.Wait("wheel == 0", 10000), ExecutionTests.Calc("resumed = TRUE"), ExecutionTests.Wait("TRUE", 10000)));
        source.Add("key.lsb", ExecutionTests.Script(ExecutionTests.Command(CommandType.Exit, ("Calc", ExpressionParser.Parse("TRUE")))));
        source.Add("idle.lsb", ExecutionTests.Script(ExecutionTests.Calc("wheel = wheel + @WheelDown"), ExecutionTests.Command(CommandType.Exit, ("Calc", ExpressionParser.Parse("TRUE")))));
        using var vm = new LmVm(source);
        vm.Expressions.Variables.Declare("wheel", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Expressions.Variables.Declare("resumed", OperandType.Boolean, VariableScope.Global, () => false);
        vm.Start("main.lsb"); vm.Update(0);
        var bar = vm.Scene.Create("history", SceneObjectKind.Scrollbar); bar.Set(PropertyType.PR_HANDLEKEY, true);
        bar.Set(PropertyType.PR_ONKEYDOWN, "key.lsb"); bar.Set(PropertyType.PR_ONIDLE, "idle.lsb");
        vm.Input.KeysClicked.Add(256); vm.Update(1);
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("wheel").AsInt()); Assert.True(vm.Expressions.Evaluator.Evaluate("resumed").AsBool());
        vm.Update(2); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("wheel").AsInt()); Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void ButtonClickedMotionResumesItsClockAfterSaveAndCompletesOnce()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        files.WriteAllBytes("mem:controls/clicked.lmt", CinemaFixture.Document(111, true, 0, default, true, new CinemaFixture.Track(CinemaFixture.Box(), 6)).OriginalBytes.Span);
        using var vm = Idle(); vm.Files = files; var events = new List<VmTraceEntry>(); vm.Diagnostics.Trace += events.Add;
        var button = vm.Scene.Create("button", SceneObjectKind.Button); button.Set(PropertyType.PR_CLICKEDSOURCE, "mem:controls/clicked.lmt");
        button.Set(PropertyType.PR_ONPLAYEND, "event.lsb");
        vm.ActivateButton(button); vm.Update(1); vm.Update(51);
        Assert.NotNull(button.Control.Animation.Cinema); Assert.True(button.Control.Clicked); Assert.True(vm.GetProperty(button.Name, PropertyType.PR_PLAYING).AsBool());
        string before = vm.GetSaveFingerprint(); Assert.True(vm.SaveGame(0, "motion")); Assert.True(vm.LoadGame(0)); Assert.Equal(before, vm.GetSaveFingerprint());
        vm.Update(101); vm.Update(102);
        Assert.Single(events, e => e.Kind == "dispatch" && e.Detail == "PR_ONPLAYEND");
        Assert.False(vm.Scene.Find("button")!.Control.Clicked); Assert.Empty(vm.Diagnostics.Errors);
    }
    private static LmVm Idle()
    {
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", ExecutionTests.Script(ExecutionTests.Wait("TRUE", 1000000)));
        scripts.Add("event.lsb", ExecutionTests.Script()); var vm = new LmVm(scripts); vm.Start("main.lsb"); vm.Update(0); return vm;
    }
    private static void Key(LmVm vm, int key, long now) { vm.Input.KeysClicked.Add(key); vm.Update(now); }
}
