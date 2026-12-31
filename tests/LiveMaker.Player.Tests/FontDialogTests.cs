using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Shell;
using Raylib_cs;

namespace LiveMaker.Player.Tests;

public sealed class FontDialogTests
{
    private const FontCoverage Ja = FontCoverage.Hiragana | FontCoverage.Katakana | FontCoverage.Han;
    private static SystemFontFace Face(string en, string? local = null, int lang = 0x804, FontCoverage coverage = Ja, bool symbol = false, string? alias = null, bool bold = false) =>
        new(en + (bold ? "-bold" : "") + ".ttf", new(0, 0, new[] { en, local, alias }.OfType<string>().ToArray(), bold, false)
        { FamilyNames = local is null ? [new(0x409, 1, en)] : [new(0x409, 1, en), new(lang, 1, local)], Coverage = coverage, Symbol = symbol });

    [Fact]
    public void TraditionalFamiliesGroupOnceAndSearchAllStylesAndLocalizedNames()
    {
        SystemFontFace[] faces = [Face("SimSun", "宋体"), Face("@Vertical"), Face("MS Gothic", "ＭＳ ゴシック", 0x411), Face("SimHei", "黑体"),
            Face("Microsoft YaHei", "微软雅黑"), Face("Microsoft YaHei Light", "微软雅黑 Light"), Face("Arial", coverage: FontCoverage.Latin),
            Face("SimHei", "黑体", alias: "SyntheticPS-Bold", bold: true), Face("Zebra"), Face("Symbolic", symbol: true), Face("Segoe Fluent Icons")];
        var m = FontDialogModel.Build(1, true, null, faces, ["宋体", "Missing"], "Arial", "  \r\n一\r\n二\n三  ");
        Assert.Equal("一\n二", m.PreviewText); Assert.Equal("SimSun", m.DefaultPreview?.Family);
        Assert.Equal(new[] { UiText.PickerDefault, UiText.FontGroupPackage, UiText.FontGroupCommon, UiText.FontGroupAll }, m.Rows.Where(r => r.Header).Select(r => r.Group));
        Assert.Equal(new[] { "Microsoft YaHei", "SimHei", "MS Gothic" }, m.Rows.Where(r => !r.Header && r.Group == UiText.FontGroupCommon).Select(r => r.Value));
        Assert.Equal(new[] { "Arial", "Microsoft YaHei Light", "Segoe Fluent Icons", "Symbolic", "Zebra" }, m.Rows.Where(r => !r.Header && r.Group == UiText.FontGroupAll).Select(r => r.Value));
        var hei = Assert.Single(m.Rows, r => r.Value == "SimHei"); Assert.Equal(("黑体", "SimHei"), (hei.Primary, hei.Secondary));
        Assert.DoesNotContain(m.Rows, r => r.Value == "@Vertical");
        foreach (var alias in new[] { "ＳＹＮＴＨＥＴＩＣ　ｐｓ", "hei", "黑体" })
            Assert.Contains(m.Filter(alias, true, out _), i => m.Rows[i] == hei);
        Assert.Contains(m.Filter("ms gothic", true, out _), i => m.Rows[i].Primary == "ＭＳ ゴシック");
        Assert.Contains(m.Filter("ＭＳ", true, out _), i => m.Rows[i].Value == "MS Gothic");
        int[] visible = m.Filter("not-a-family", true, out bool empty);
        Assert.True(empty); Assert.Equal(new[] { UiText.FontGroupAll }, visible.Select(i => m.Rows[i]).Where(r => r.Header).Select(r => r.Group));
        Assert.Equal("Arial", m.Rows[visible[^1]].Value); Assert.Equal(m.Current, visible[^1]);
        Assert.DoesNotContain(m.Filter("", true, out _), i => m.Rows[i].Symbol);
        Assert.Equal(2, m.Filter("", false, out _).Count(i => m.Rows[i].Symbol));
        var en = FontDialogModel.Build(2, false, null, faces, [], "黑体", null);
        Assert.Equal(("SimHei", "黑体"), (en.Rows[en.Current].Primary, en.Rows[en.Current].Secondary));
        Assert.Equal("", Assert.Single(en.Rows, r => r.Value == "Arial").Secondary);
    }

    [Theory]
    [InlineData(null, FontCoverage.Hiragana | FontCoverage.Katakana, false)]
    [InlineData("zh-SG", FontCoverage.SimplifiedHan | FontCoverage.Zi, true)]
    [InlineData("zh-Hans", FontCoverage.Han | FontCoverage.TraditionalTi, false)]
    [InlineData("zh-TW", FontCoverage.Han | FontCoverage.TraditionalTi, true)]
    [InlineData("zh-HK", FontCoverage.Zi, false)]
    [InlineData("ko-KR", FontCoverage.Hangul, true)]
    [InlineData("en-US", FontCoverage.None, true)]
    public void FilterUsesAllProbesForTheGameLanguageButKeepsThePackage(string? lang, FontCoverage coverage, bool shown)
    {
        var m = FontDialogModel.Build(0, true, lang, [Face("Test", coverage: coverage), Face("Package", coverage: 0)], ["Package"], null, null);
        var visible = m.Filter("", true, out _).Select(i => m.Rows[i]).ToArray();
        Assert.Equal(shown, visible.Any(r => r.Value == "Test")); Assert.Contains(visible, r => r.Value == "Package");
    }

    [Theory, SupportedOSPlatform("windows")]
    [InlineData("arial.ttf", "Arial", "黑　\u200d 体", false)] // spaces/ZWJ do not make a name legible
    [InlineData("arial.ttf", "Arial", "黑 A 体", true)]
    [InlineData("simsunb.ttf", "SimSun-ExtB", "\U00020000", true)] // GDI reports both surrogate halves as missing
    [InlineData("simsunb.ttf", "SimSun-ExtB", "\U0010ffff", false)]
    public void AVerifiedFaceNeedsAtLeastOneVisibleGlyphInTheActualName(string file, string family, string name, bool expected)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file)))
            Assert.Skip("Requires Windows GDI and " + family + ".");
        nint dc = CreateCompatibleDC(0), font = CreateFontW(-20, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, family);
        try
        {
            Assert.NotEqual(0, dc); Assert.NotEqual(0, font);
            Assert.Equal(expected, Win32FontDialog.HasNameGlyph(dc, font, name));
        }
        finally { DeleteObject(font); DeleteDC(dc); }
    }
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern nint CreateFontW(int height, int width, int esc, int orient, int weight,
        uint italic, uint underline, uint strike, uint charset, uint output, uint clip, uint quality, uint pitch, string name);

    [Fact]
    public void PreviewIsFrameQueuedCancelRestoresAndLateEventsCannotCrossALanguageChange()
    {
        string dir = TestArtifacts.DirectoryFor("font-dialog-state/" + Guid.NewGuid().ToString("N"));
        var catalog = new SystemFontCatalog();
        foreach (var file in new[] { "simhei.ttf", "simsun.ttc" }) catalog.AddFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file));
        if (catalog.Find("SimHei") is null || catalog.Find("SimSun") is null) Assert.Skip("Requires SimHei and SimSun.");
        string saves = Path.Combine(dir, "saves"), path = Path.Combine(saves, "player-settings.json");
        using var files = GameFileSystem.Open(Directory.CreateDirectory(Path.Combine(dir, "game")).FullName, saveDirectory: saves); var source = new VfsScriptSource(files, new());
        LocalizationJson.Write(Path.Combine(files.LanguageDirectory("zh"), "manifest.json"), new TranslationManifest { Language = "zh", DisplayName = "简体中文" }, LocalizationJson.Context.TranslationManifest);
        var session = new TranslationSession(files, source, new());
        using var fonts = new FontProvider(catalog); using var vm = new LmVm(source);
        var text = new VmTextMeasurer(fonts, new GameMediaCache(files, vm.Expressions.Encoding.GameEncoding));
        var settings = PlayerFontSettings.ForGame(new(dir), saves, Assert.Fail, Assert.Fail)!;
        var dialog = new DetachedDialog();
        using var overlay = new LocalizationOverlay(session, files, vm, fonts, text, catalog, "SimSun", null, Assert.Fail, settings,
            queue => { dialog.Events = queue; return dialog; }, initialScale: 115) { PickerLocale = new(true) };
        var none = LocalizationOverlay.EmptyInput;
        Assert.True(overlay.OpenFontPicker()); int first = dialog.Model!.Session; Assert.True(overlay.BlocksGameInput);
        Assert.Equal(115, dialog.Model.Scale); dialog.Events.Enqueue(new(first, FontDialogAction.Preview, "SimHei", 130)); Assert.Equal("SimSun", text.FontOverride);
        overlay.Update(none, 0); Assert.Equal(("SimHei", 130), (text.FontOverride, text.FontScale)); Assert.False(File.Exists(path));
        overlay.PickerLocale.Chinese = false; overlay.Update(none, 1); Assert.False(dialog.Model.Chinese);
        overlay.Update(none with { PressedKeys = [(int)KeyboardKey.Escape] }, 2); Assert.Equal(("SimSun", 115), (text.FontOverride, text.FontScale)); Assert.False(File.Exists(path));
        overlay.OpenFontPicker(); int second = dialog.Model.Session;
        dialog.Events.Enqueue(new(first, FontDialogAction.Commit, "SimSun", 180)); dialog.Events.Enqueue(new(second, FontDialogAction.Commit, "SimHei", 125));
        overlay.Update(none, 3); Assert.Equal("SimHei", text.FontOverride);
        using var json = JsonDocument.Parse(File.ReadAllBytes(path)); Assert.Equal("SimHei", json.RootElement.GetProperty("fonts").GetProperty("").GetString());
        Assert.Equal(125, json.RootElement.GetProperty("fontScales").GetProperty("").GetInt32());
        overlay.OpenFontPicker(); int third = dialog.Model.Session;
        dialog.Events.Enqueue(new(third, FontDialogAction.Preview, "SimSun")); overlay.Update(none, 4);
        overlay.Update(none with { PressedKeys = [(int)KeyboardKey.F7] }, 5); Assert.Null(dialog.Model); Assert.Equal("zh", overlay.Language);
        var saved = File.ReadAllBytes(path); // F7 persists a language choice; a late font commit must not change it.
        dialog.Events.Enqueue(new(third, FontDialogAction.Commit, "SimSun")); overlay.Update(none, 6);
        Assert.Null(text.FontOverride); Assert.Equal(saved, File.ReadAllBytes(path));
        Assert.Equal(115, overlay.FontScale);
        overlay.ApplyAction("font", "SimSun"); overlay.ApplyAction("language", "original"); Assert.Equal("SimHei", text.FontOverride);
        Assert.Equal(125, overlay.FontScale);
        var style = new TextStyle { FontFamily = "SimHei" };
        var old = fonts.GetFont(style, 1); overlay.OpenFontPicker();
        overlay.Update(none with { PressedKeys = [(int)KeyboardKey.F9] }, 7);
        Assert.Null(dialog.Model); Assert.NotSame(old, fonts.GetFont(style, 1)); Assert.Equal(("SimHei", 125), (text.FontOverride, overlay.FontScale));
        overlay.ApplyAction("font"); var restored = PlayerFontSettings.ForGame(new(dir), saves, Assert.Fail, Assert.Fail)!;
        Assert.Null(restored.Get("", _ => true)); Assert.Equal("SimSun", restored.Get("zh", _ => true));
        session.Select("zh");
        using var restart = new LocalizationOverlay(session, files, vm, fonts, text, catalog, null, null, null, restored, null);
        Assert.Equal("SimSun", text.FontOverride);
        using var cliOverride = new LocalizationOverlay(session, files, vm, fonts, text, catalog, "SimHei", null, _ => { }, restored,
            _ => throw new InvalidOperationException("Window creation failed"));
        Assert.Equal("SimHei", text.FontOverride); Assert.False(cliOverride.OpenFontPicker()); Assert.True(cliOverride.BlocksGameInput);
        Assert.Contains("Window creation failed", Assert.Single(cliOverride.Warnings), StringComparison.Ordinal);
        cliOverride.ApplyAction("language", "original"); cliOverride.ApplyAction("language", "zh"); Assert.Equal("SimSun", text.FontOverride);
    }

    [Fact]
    public void ScalePreferencesIgnoreBadEntriesAndCommandsValidateBeforeWriting()
    {
        string dir = TestArtifacts.DirectoryFor("font-scale/" + Guid.NewGuid().ToString("N")), path = Path.Combine(dir, "player-settings.json");
        File.WriteAllText(path, """{"version":1,"fonts":{},"fontScales":{"":110,"zh":200,"b":2,"c":"90","d":1.5}}""");
        var original = File.ReadAllBytes(path); List<string> notices = [];
        var cli = PlayerCommandLine.Parse([dir, "--font-scale", "150"]);
        foreach (string bad in new[] { "49", "201", "1.5", "+2", "oops" }) Assert.Throws<ArgumentException>(() => PlayerCommandLine.Parse([dir, "--font-scale", bad]));
        var settings = PlayerFontSettings.ForGame(cli, dir, Assert.Fail, notices.Add)!;
        Assert.Equal(3, notices.Count); Assert.Equal(110, settings.GetScale("")); Assert.Equal(100, settings.GetScale("d"));
        using var files = GameFileSystem.Open(dir); var source = new VfsScriptSource(files, new());
        var session = new TranslationSession(files, source, new()); using var vm = new LmVm(source); using var fonts = new FontProvider(new());
        var text = new VmTextMeasurer(fonts, new GameMediaCache(files, vm.Expressions.Encoding.GameEncoding));
        using var overlay = new LocalizationOverlay(session, files, vm, fonts, text, new(), null, null, Assert.Fail, settings, null, cli.FontScale);
        string Cmd(string? arg) => overlay.FontScaleCommand(ConsoleHelp.Find("fontscale")!, arg, new(false));
        Assert.Equal("Text size: 150% (original)", Cmd(null)); Assert.Equal(original, File.ReadAllBytes(path));
        overlay.ApplyAction("font"); Assert.Equal(110, settings.GetScale("")); // selecting a font did not save the CLI override
        var saved = File.ReadAllBytes(path);
        foreach (var input in new[] { "49", "201", "1.75", "-", "+foo" }) Assert.Contains("fontscale", Assert.Throws<FormatException>(() => Cmd(input)).Message, StringComparison.Ordinal);
        Assert.Equal(saved, File.ReadAllBytes(path));
        Assert.Equal("Text size: 119% (original)", Cmd("119")); Assert.Equal("Text size: 124% (original)", Cmd("+5"));
        Assert.Equal("Text size: 50% (original)", Cmd("-500")); Assert.Equal("Text size: 200% (original)", Cmd("+2147483647"));
        Assert.Equal("Text size: 100% (original)", Cmd("reset")); using var reset = JsonDocument.Parse(File.ReadAllBytes(path));
        Assert.False(reset.RootElement.GetProperty("fontScales").TryGetProperty("", out _)); Assert.Equal(200, settings.GetScale("zh"));
        settings.SetScale("zh", 100); using var empty = JsonDocument.Parse(File.ReadAllBytes(path)); Assert.False(empty.RootElement.TryGetProperty("fontScales", out _));
        Assert.Equal(["reset", "+5", "-5"], CompletionWord.At("fontscale ", 10).Candidates());
    }

    [Fact]
    public void SettingsReplaceAtomicallyAndNeverOpenInAutomation()
    {
        string dir = TestArtifacts.DirectoryFor("font-dialog-settings/" + Guid.NewGuid().ToString("N")), path = Path.Combine(dir, "player-settings.json");
        List<string> warnings = [], info = []; File.WriteAllText(path, "{"); var interactive = new GameOptions(dir);
        foreach (var options in new[] { interactive with { Hidden = true }, interactive with { VirtualTime = true }, interactive with { Scenario = "demo" },
            interactive with { AutoClick = true }, interactive with { FrameDriver = _ => { } }, interactive with { LocalizationActions = [new(0, "font")] } })
            Assert.Null(PlayerFontSettings.ForGame(options, dir, Assert.Fail, Assert.Fail));
        Assert.Equal("{", File.ReadAllText(path));
        File.Delete(path);
        var settings = PlayerFontSettings.ForGame(interactive, dir, warnings.Add, info.Add)!;
        settings.Set("", "Font A");
        if (OperatingSystem.IsWindows())
        {
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) settings.Set("zh-Hans", "Font B");
            Assert.Single(warnings); Assert.DoesNotContain("Font B", File.ReadAllText(path), StringComparison.Ordinal);
            Assert.Empty(Directory.GetFiles(dir, "*.tmp")); warnings.Clear();
        }
        settings.Set("zh-Hans", "Font B"); Assert.Contains("Font B", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Null(settings.Get("", _ => false)); Assert.Contains("Font A", Assert.Single(info), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        string blocked = Path.Combine(dir, "no-directory"); File.WriteAllText(blocked, "x");
        PlayerFontSettings.ForGame(interactive, blocked, warnings.Add, info.Add)!.Set("", "Font A"); Assert.Single(warnings);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"fonts":{"":"Font A"}}""")]
    [InlineData("""{"version":1}""")]
    [InlineData("""{"version":2,"fonts":{"":"Font A"},"windowScale":1.5}""")]
    public void InvalidPlayerSettingsWarnOnceAndStayUntouchedOnEdits(string original)
    {
        string dir = PerformanceSettingsTests.Scratch(), path = Path.Combine(dir, "player-settings.json");
        File.WriteAllText(path, original);
        List<string> warnings = [];
        var settings = PlayerFontSettings.ForGame(new(dir), dir, warnings.Add, Assert.Fail)!;
        Assert.Null(settings.Get("", _ => true)); Assert.Null(settings.WindowScale);
        settings.Set("", "Font B"); settings.SetWindowScale(2);
        Assert.Contains(path, Assert.Single(warnings), StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllText(path));
    }

    internal sealed class DetachedDialog : IFontDialog
    {
        public ConcurrentQueue<FontDialogEvent> Events { get; set; } = new();
        public FontDialogModel? Model { get; private set; }
        public void Show(FontDialogModel model) => Model = model;
        public void Relabel(FontDialogModel model) => Model = model;
        public void Raise() { }
        public void Hide() => Model = null;
        public void Dispose() { }
    }
}
