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
using LiveMaker.Player.Presentation;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

public sealed class LocalizationPresentationTests
{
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
        using var files = GameFileSystem.Open(game, translationsDirectory: translations); var scripts = new VfsScriptSource(files, new());
        var session = new TranslationSession(files, scripts, new()); session.Select(null);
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
