using System.Numerics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Input;
using LiveMaker.Player.Presentation;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

public sealed class LocalizationPresentationTests
{
    [Fact]
    public void HiddenSampleReloadsAnExternalCatalogOnTheCurrentDialoguePage()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for sample localization acceptance.");
        string? game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME"); if (string.IsNullOrEmpty(game)) Assert.Skip("Set LM_SAMPLE_GAME for sample localization acceptance.");
        string root = TestArtifacts.DirectoryFor("l10n-sample/" + Guid.NewGuid().ToString("N")), translations = Path.Combine(root, "translations"), language = Path.Combine(translations, "zh-test");
        using var originals = GameFileSystem.Open(game);
        const string scriptPath = "00000001.lsb";
        var script = LsbScript.Read(originals.ReadAllBytes(scriptPath), LmEncoding.Cp932);
        var catalog = ScriptLocalization.Export(script, scriptPath);
        int entry = catalog.Metadata.Entries.FindIndex(a => a.NameKeys.Count > 0);
        Assert.True(entry >= 0); int commandIndex = catalog.Metadata.Entries[entry].CommandIndex;
        // The acceptance messages are synthetic; source game strings exist only in the gated output directory.
        const string initial = "本地化验收：准备完成。", updated = "修改之后，当前页已经自动热重载。";
        catalog.Entries[entry] = catalog.Entries[entry] with { Message = initial };
        LocalizationJson.Write(Path.Combine(language, "manifest.json"), new TranslationManifest { Language = "zh-test", DisplayName = "合成中文验收", Fonts = ["Microsoft YaHei"] }, LocalizationJson.Context.TranslationManifest);
        TranslationPackage.WriteCatalog(language, catalog);
        int stage = 0; long changedAt = 0;
        var result = GameApplication.Execute(new(game)
        {
            Language = "zh-test", TranslationsDirectory = translations, Hidden = true, VirtualTime = true, NoAudio = true,
            ExitMs = 60000, Frames = 4000, ScreenshotDirectory = Path.Combine(root, "captures"), SaveDirectory = Path.Combine(root, "saves"),
            FrameDriver = frame =>
            {
                var current = frame.Vm.Scene.Objects.Select(o => o.TextPlayback).FirstOrDefault(p => p is not null && p.Origin.Script == scriptPath && p.Origin.Instruction == commandIndex);
                if (stage == 0)
                {
                    if (current is { AtPageBoundary: true } && current.VisibleText == initial)
                    { frame.Input.Suspend(); frame.CaptureName = "translated-current"; stage = 1; changedAt = frame.Now; }
                    else if (frame.Now % 160 == 0) frame.Input.AutoClick();
                    return;
                }
                frame.Input.Suspend();
                if (stage == 1 && frame.Now >= changedAt + 64)
                { catalog.Entries[entry] = catalog.Entries[entry] with { Message = updated }; TranslationPackage.WriteCatalog(language, catalog); stage = 2; }
                else if (stage == 2 && current?.VisibleText == updated) { frame.CaptureName = "hotreloaded-current"; stage = 3; }
                else if (stage == 3) frame.Stop = true;
            }
        });
        Assert.Equal(3, stage); Assert.Empty(result.Errors);
        Assert.Contains(result.LocalizationChanges, c => c.Contains("reload=", StringComparison.Ordinal));
        var captures = result.Captures.Where(c => c.Kind == "script").ToArray(); Assert.Equal(2, captures.Length);
        Assert.All(captures, c => Assert.True(c.TextPixels > 100));
        Assert.False(File.ReadAllBytes(captures[0].Path).SequenceEqual(File.ReadAllBytes(captures[1].Path)));
    }

    [Fact]
    public void OverlayCancelsCaptureSuppressesRepeatAndReturnsInputToTheSameEditFocus()
    {
        var systemFonts = SystemFontCatalog.ScanSystem(); if (!systemFonts.Faces.Any()) Assert.Skip("Requires a system font.");
        using var fonts = new FontProvider(systemFonts);
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("l10n-input-empty"));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", new()); scripts.Add("notify.lsb", new());
        using var vm = new LmVm(scripts); vm.Start("main.lsb");
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        var presenter = new ScenePresenter(vm, media, text, fonts); var input = new SceneInput(vm, presenter);
        var session = new TranslationSession(files, new(files, new()), new());
        var overlay = new LocalizationOverlay(session, files, vm, fonts, text, systemFonts);
        var edit = vm.Scene.Create("edit", SceneObjectKind.Edit);
        vm.SetProperty(edit.Name, PropertyType.PR_HANDLEKEY, true); vm.SetProperty(edit.Name, PropertyType.PR_TEXT, "abcd");
        vm.SetProperty(edit.Name, PropertyType.PR_WIDTH, 200); vm.SetProperty(edit.Name, PropertyType.PR_HEIGHT, 30);
        vm.SetProperty(edit.Name, PropertyType.PR_ONKEYDOWN, "notify.lsb"); vm.SetProperty(edit.Name, PropertyType.PR_ONKEYUP, "notify.lsb");
        vm.FocusControl(edit.Name); edit.Control.Edit.Select("abcd", 0, 0); presenter.Build();
        var none = LocalizationOverlay.EmptyInput;
        overlay.ApplyInput(input, none with { PressedKeys = [(int)KeyboardKey.Right], DownKeys = [(int)KeyboardKey.Right] }, 0); vm.Update(0);
        Assert.Equal(1, edit.Control.Edit.Caret);
        var dispatches = new List<VmTraceEntry>(); vm.Diagnostics.Trace += e => { if (e.Kind == "dispatch") dispatches.Add(e); };
        overlay.ApplyInput(input, none with { PressedKeys = [(int)KeyboardKey.F6], DownKeys = [(int)KeyboardKey.Right], Text = "漏", Composition = "组字", CompositionCursor = 2 }, 10); vm.Update(10);
        overlay.ApplyInput(input, none with { PressedKeys = [(int)KeyboardKey.Escape], DownKeys = [(int)KeyboardKey.Right] }, 1000); vm.Update(1000);
        overlay.ApplyInput(input, none with { DownKeys = [(int)KeyboardKey.Right] }, 2000); vm.Update(2000);
        overlay.ApplyInput(input, none with { ReleasedKeys = [(int)KeyboardKey.Right] }, 2010); vm.Update(2010);
        Assert.Equal(1, edit.Control.Edit.Caret); Assert.Equal("abcd", edit.Get(PropertyType.PR_TEXT).AsString()); Assert.Empty(edit.Control.Edit.Composition);
        Assert.Same(edit, vm.FocusedControl); Assert.Empty(dispatches);
        overlay.ApplyInput(input, none with { PressedKeys = [(int)KeyboardKey.Right], DownKeys = [(int)KeyboardKey.Right] }, 2020); vm.Update(2020);
        Assert.Equal(2, edit.Control.Edit.Caret);
        overlay.ApplyInput(input, none with { Text = "中" }, 2030); vm.Update(2030); Assert.Equal("ab中cd", edit.Get(PropertyType.PR_TEXT).AsString());
        presenter.Build();
        overlay.ApplyInput(input, none with { MouseInside = true, Mouse = new(10, 10), LeftPressed = true }, 2040); vm.Update(2040);
        Assert.NotNull(input.Captured);
        dispatches.Clear(); overlay.ApplyInput(input, none with { PressedKeys = [(int)KeyboardKey.F6], Mouse = new(150, 10) }, 2050); vm.Update(2050);
        Assert.Null(input.Captured); Assert.False(vm.Input.LeftDown); Assert.Empty(dispatches); Assert.Empty(vm.Diagnostics.Errors);
        overlay.Perform("menu", "off"); overlay.ApplyInput(input, none, 2060); vm.Update(2060);
        var menu = vm.Scene.Create("menu", SceneObjectKind.Menu);
        vm.SetProperty(menu.Name, PropertyType.PR_TEXT, "first\r\nsecond"); vm.SetProperty(menu.Name, PropertyType.PR_LEFT, 10); vm.SetProperty(menu.Name, PropertyType.PR_TOP, 60);
        vm.SetProperty(menu.Name, PropertyType.PR_ONMAPOUT, "notify.lsb"); presenter.Build();
        var hit = Assert.Single(presenter.Hits, h => h.Owner == menu && h.MenuIndex == 0);
        var point = new Vector2(hit.Bounds.X + 2, hit.Bounds.Y + 2);
        overlay.ApplyInput(input, none with { MouseInside = true, Mouse = point }, 2070); vm.Update(2070);
        Assert.Equal(0, menu.Control.ActiveIndex); dispatches.Clear();
        overlay.ApplyInput(input, none with { PressedKeys = [(int)KeyboardKey.F6] }, 2080); vm.Update(2080);
        Assert.Equal(0, menu.Control.ActiveIndex); Assert.False(menu.Control.Hovered); Assert.Empty(dispatches);
    }

    [Fact]
    public void HiddenOverlaySwitchesCurrentPageFontAndWatchesJsonWithoutLeakingKeys()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1 for localization UI acceptance.");
        string root = TestArtifacts.DirectoryFor("l10n-ui/" + Guid.NewGuid().ToString("N")), game = Path.Combine(root, "game"), translations = Path.Combine(root, "translations"), lang = Path.Combine(translations, "zh");
        Directory.CreateDirectory(game);
        var word = new TpWord(); foreach (char c in "Original page") word.Glyphs.Add(new CharacterGlyph(LsbString.FromText(c.ToString(), LsbExtendedFormat.Utf8)) { Decorator = -1 });
        var script = new LsbScript(); for (int i = 0; i < 64; i++) script.CommandParameterMasks.Add([]);
        var command = new LsbCommand { Type = CommandType.TextIns, NotUpdate = 1 }; command.Arguments["Text"] = word;
        foreach (var (key, value) in new[] { ("Target", "\"message\""), ("Wait", "TRUE"), ("Hist", "TRUE"), ("StopEvent", "FALSE") }) command.Arguments[key] = ExpressionParser.Parse(value);
        script.Commands.Add(command); File.WriteAllBytes(Path.Combine(game, "main.lsb"), script.Write(LsbFileFormat.Utf8));
        var catalog = ScriptLocalization.Export(script, "main.lsb"); catalog.Entries[0] = catalog.Entries[0] with { Message = "这是中文翻译。" };
        LocalizationJson.Write(Path.Combine(lang, "manifest.json"), new TranslationManifest { Language = "zh", DisplayName = "简体中文", Fonts = ["Microsoft YaHei"] }, LocalizationJson.Context.TranslationManifest);
        TranslationPackage.WriteCatalog(lang, catalog);
        using var files = GameFileSystem.Open(game); var scripts = new VfsScriptSource(files, new());
        var session = new TranslationSession(files, scripts, new()); session.Discover(); session.Sources.Add(translations); session.Select(null);
        using var window = new PlayerWindow(360, 320, 360, 320, true);
        var systemFonts = SystemFontCatalog.ScanSystem(); using var fonts = new FontProvider(systemFonts);
        using var renderer = new PresentationRenderer(360, 320, 360, 320, fonts);
        var media = new GameMediaCache(files, LmEncoding.Cp932); var text = new VmTextMeasurer(fonts, media);
        using var vm = new LmVm(scripts, new() { InstantText = true }, textMeasurer: text) { Files = files };
        var owner = vm.Scene.Create("message", SceneObjectKind.Message); owner.Set(PropertyType.PR_WIDTH, 340); owner.Set(PropertyType.PR_HEIGHT, 90);
        owner.Set(PropertyType.PR_LEFT, 10); owner.Set(PropertyType.PR_TOP, 230); owner.Set(PropertyType.PR_FONTCOLOR, 0xffffff);
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        var presenter = new ScenePresenter(vm, media, text, fonts); var overlay = new LocalizationOverlay(session, files, vm, fonts, text, systemFonts);
        var original = Shot("original.png"); var none = new PlayerInput(Vector2.Zero, true, false, false, false, 0, [], [], [], "", "", 0);
        var filtered = overlay.Update(none with { PressedKeys = [(int)KeyboardKey.F7], DownKeys = [(int)KeyboardKey.F7] }, 10);
        Assert.Empty(filtered.PressedKeys); Assert.Empty(filtered.DownKeys); Assert.Equal("这是中文翻译。", owner.TextPlayback!.VisibleText);
        Assert.Equal("Microsoft YaHei", text.Style(owner).FontFamily); var chinese = Shot("chinese.png"); Assert.False(original.Pixels.SequenceEqual(chinese.Pixels));
        catalog.Entries[0] = catalog.Entries[0] with { Message = "文件修改后，当前页已自动热重载。" }; TranslationPackage.WriteCatalog(lang, catalog);
        overlay.Update(none, 2000); Assert.Equal("文件修改后，当前页已自动热重载。", owner.TextPlayback.VisibleText);
        if (systemFonts.Find("SimSun") is not null) { overlay.Perform("font", "SimSun"); Assert.Equal("SimSun", text.Style(owner).FontFamily); }
        overlay.Perform("language", "original"); Assert.Equal("Original page", owner.TextPlayback.VisibleText);
        overlay.Perform("language", "zh"); Assert.Equal("文件修改后，当前页已自动热重载。", owner.TextPlayback.VisibleText);
        if (systemFonts.Find("SimSun") is not null) Assert.Equal("SimSun", text.Style(owner).FontFamily);
        overlay.Perform("layout", "on"); overlay.Perform("menu", "on");
        filtered = overlay.Update(none with { PressedKeys = [(int)KeyboardKey.Space], Text = "x", LeftPressed = true }, 2100);
        Assert.Empty(filtered.PressedKeys); Assert.Empty(filtered.Text); Assert.False(filtered.LeftPressed); Assert.False(filtered.MouseInside);
        Shot("overlay-layout.png"); Assert.Single(vm.History); Assert.Equal(1, vm.PageCount); Assert.Empty(vm.Diagnostics.Errors); Assert.Empty(overlay.Warnings);
        var malformed = Path.Combine(lang, "manifest.json"); File.WriteAllText(malformed, "{"); overlay.Perform("reload");
        Assert.Equal("zh", session.Language); Assert.NotEmpty(overlay.Warnings);
        Core.Imaging.RgbaImage Shot(string filename)
        {
            renderer.SetScene(overlay.Compose(presenter.Build(), presenter)); renderer.Render(TimeSpan.Zero);
            var pixels = renderer.Capture(); using var output = File.Create(Path.Combine(root, filename)); StandardImageCodec.WritePng(pixels, output); return pixels;
        }
    }
}
