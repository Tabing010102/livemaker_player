using LiveMaker.Cli;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Localization;

public sealed class RuntimeSessionTests
{
    [Fact]
    public void SwitchingLanguageUpdatesAnOpenMenuBuiltFromTheCallersArray()
    {
        static LsbScript Caller(string label) => Script(
            Variable("choices", OperandType.String, VariableScope.Global, "\"\""),
            Calc("AddArray(choices, \"" + label + "\")"), Calc("AddArray(choices, \"Extra\")"),
            Calc("TrimArray(choices)"), Call("menu.lsb", "", "ArrayToString(choices)"));
        var command = Command(CommandType.Menu);
        command.Components.Add(new(PropertyType.PR_NAME, ExpressionParser.Parse("\"menu\"")));
        command.Components.Add(new(PropertyType.PR_TEXT, ExpressionParser.Parse("@ParamStr[0]")));
        var menu = Script(command, Wait("TRUE", 10000));
        var original = Caller("Start"); var translated = Caller("开始");
        var source = new MemoryScriptSource(); source.Add("main.lsb", original); source.Add("menu.lsb", menu);
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        var owner = vm.Scene.Find("menu")!;
        var item = owner.MenuItems[0]; owner.MenuItems[1].Enabled = false;
        vm.SetActiveMenuItem(owner, 0);
        long instructions = vm.InstructionCount;

        void Switch(LsbScript from, LsbScript to, string expected)
        {
            source.Add("main.lsb", to);
            vm.RefreshLocalization(new Dictionary<string, LsbScript> { ["main.lsb"] = from, ["menu.lsb"] = menu });
            Assert.Equal(expected + "\r\nExtra", vm.GetProperty("menu", PropertyType.PR_TEXT).AsString());
            Assert.Equal(expected + "\r\nExtra", vm.Expressions.Evaluator.Evaluate("@ParamStr[0]").AsString());
            Assert.Same(item, owner.MenuItems[0]); Assert.Equal(expected, item.Name);
            Assert.False(owner.MenuItems[1].Enabled); Assert.Equal(0, owner.Control.ActiveIndex);
            Assert.Equal(instructions, vm.InstructionCount);
        }
        Switch(original, translated, "开始");
        Switch(translated, original, "Start");
    }

    [Fact]
    public void TranslatingAnOpenStaticMenuPreservesItsActiveIndexAndItemFlags()
    {
        LsbScript Menu(string value)
        {
            var command = new LsbCommand { Type = CommandType.Menu, LineNumber = 1, NotUpdate = 1 };
            command.Components.Add(new(PropertyType.PR_NAME, ExpressionParser.Parse("\"menu\"")));
            command.Components.Add(new(PropertyType.PR_TEXT, ExpressionParser.Parse("\"" + value + "\"")));
            command.Components.Add(new(PropertyType.PR_HANDLEKEY, ExpressionParser.Parse("TRUE")));
            return Script(command);
        }
        var original = Menu("first\\nsecond\\nthird"); var source = new MemoryScriptSource(); source.Add("main.lsb", original);
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        var owner = vm.Scene.Find("menu")!; owner.MenuItems[1].Enabled = false; owner.MenuItems[0].Checked = true;
        vm.SetActiveMenuItem(owner, 2); vm.FocusControl(owner.Name);
        source.Add("main.lsb", Menu("甲\\n乙\\n丙"));
        vm.RefreshLocalization(new Dictionary<string, LsbScript> { ["main.lsb"] = original });
        Assert.Equal(["甲", "乙", "丙"], owner.MenuItems.Select(i => i.Name));
        Assert.Equal(2, owner.Control.ActiveIndex); Assert.False(owner.MenuItems[1].Enabled); Assert.True(owner.MenuItems[0].Checked);
        Assert.Same(owner, vm.FocusedControl); Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void TraceUsesExternalCatalogAndRejectsOnlyInvalidAnchorsAndMarkers()
    {
        using var tmp = new LocalizationTemporaryDirectory();
        string game = Path.Combine(tmp.Path, "game"), root = Path.Combine(tmp.Path, "translations"), lang = Path.Combine(root, "zh-Hans");
        Directory.CreateDirectory(game);
        var script = Fixture("first", "broken anchor", "placeholder", "last");
        script.Commands[2].Text!.Glyphs.Insert(2, new VariableGlyph { Expression = Str("123"), Decorator = -1 });
        File.WriteAllBytes(Path.Combine(game, "main.lsb"), script.Write(LsbFileFormat.Utf8));
        var catalog = ScriptLocalization.Export(script, "main.lsb");
        for (int i = 0; i < catalog.Entries.Count; i++) catalog.Entries[i] = catalog.Entries[i] with { Message = "译文" + i };
        catalog.Metadata.Entries[1] = catalog.Metadata.Entries[1] with { OriginalHash = "stale" };
        Write(lang, catalog);
        var other = Fixture("other"); File.WriteAllBytes(Path.Combine(game, "other.lsb"), other.Write(LsbFileFormat.Utf8));
        var badCount = ScriptLocalization.Export(other, "other.lsb"); badCount.Entries.Clear(); TranslationPackage.WriteCatalog(lang, badCount);
        using var output = new StringWriter(); using var error = new StringWriter();
        int exit = CliApplication.Run(["trace", game, "--script", "main.lsb", "--translations", root, "--lang", "zh-Hans", "--show-text", "--instant-text", "--time-ms", "10000", "--save-dir", Path.Combine(tmp.Path, "saves")], output, error);
        Assert.Equal(0, exit);
        Assert.Contains("译文0", output.ToString(), StringComparison.Ordinal); Assert.Contains("译文3", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("broken anchor", output.ToString(), StringComparison.Ordinal); Assert.Contains("pl123aceholder", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("译文1", output.ToString(), StringComparison.Ordinal); Assert.DoesNotContain("译文2", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("Original hash mismatch", error.ToString(), StringComparison.Ordinal); Assert.Contains("entry-rejected", error.ToString(), StringComparison.Ordinal);
        using var files = GameFileSystem.Open(game, "zh-Hans", translationsDirectory: root);
        var source = new VfsScriptSource(files, new()); var session = new TranslationSession(files, source, new()); session.Select("zh-Hans");
        source.Load("other.lsb"); Assert.Contains(session.Report.Diagnostics, d => d.Code == "entry-count");
        Assert.Equal(script.Write(LsbFileFormat.Utf8), File.ReadAllBytes(Path.Combine(game, "main.lsb")));
    }

    [Fact]
    public void DeferredTextValidatesOnlyVisitedWordsAndKeepsOrdinalTranslationsOnWrite()
    {
        using var tmp = new LocalizationTemporaryDirectory();
        const string path = "chapter.lsb";
        var plain = Fixture("first", "stale", "third");
        File.WriteAllBytes(Path.Combine(tmp.Path, path), plain.Write(LsbFileFormat.Legacy));
        var catalog = ScriptLocalization.Export(plain, path);
        catalog.Entries[0] = catalog.Entries[0] with { Message = "第一页" };
        catalog.Metadata.Entries[1] = catalog.Metadata.Entries[1] with { OriginalHash = "out of date" };
        catalog.Entries[2] = catalog.Entries[2] with { Message = "第三页" };
        using var files = GameFileSystem.Open(tmp.Path);
        var chapter = new VfsScriptSource(files, new(), deferText: true).Load(path);
        var report = ScriptLocalization.Apply(chapter, path, catalog);
        Assert.Equal(0, report.Accepted); Assert.Empty(report.Diagnostics);
        var word = chapter.Commands[2].Get<TpWord>("Text");
        Assert.Equal("第三页", string.Concat(word.Glyphs.OfType<CharacterGlyph>().Select(c => c.Character.Text)));
        Assert.Same(word, chapter.Commands[2].Arguments["Text"]); Assert.Equal(1, report.Accepted);
        ScriptLocalization.Apply(plain, path, catalog);
        Assert.Equal(plain.Write(), chapter.Write());
        Assert.Equal(2, report.Accepted); Assert.Equal(1, report.Rejected); Assert.Equal(1, Assert.Single(report.Diagnostics).Entry);
    }

    [Fact]
    public void SlotRestoreUsesTheInstalledMessageOnlyPackageUntilAnExplicitReload()
    {
        using var tmp = new LocalizationTemporaryDirectory();
        string game = Directory.CreateDirectory(Path.Combine(tmp.Path, "game")).FullName, language = Path.Combine(tmp.Path, "messages");
        string messages = Path.Combine(language, "scripts/main.lsb.json");
        File.WriteAllBytes(Path.Combine(game, "main.lsb"), Fixture("Original").Write());
        void WritePage(string text) => LocalizationJson.Write(messages, [new() { Message = text }], LocalizationJson.Context.ListVnttEntry);
        WritePage("已载入");
        using var files = GameFileSystem.Open(game, translationsDirectory: language);
        var scripts = new VfsScriptSource(files, new(), deferText: true); var session = new TranslationSession(files, scripts, new()); session.Select("messages");
        using var vm = new LmVm(scripts, new() { InstantText = true }) { Files = files };
        vm.Scene.Create("message", SceneObjectKind.Message); vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        vm.SaveGame(0, "test"); WritePage("手动重载"); Assert.True(vm.LoadGame(0)); session.RefreshAfterLoad(vm);
        string Visible() => vm.Scene.Find("message")!.TextPlayback!.VisibleText;
        Assert.Equal("已载入", Visible()); session.Reload(vm); Assert.Equal("手动重载", Visible());
    }

    [Fact]
    public void SwitchAndReloadUpdateCurrentAndFuturePagesWithoutRepeatingEventsOrVariables()
    {
        using var tmp = new LocalizationTemporaryDirectory(); string game = Path.Combine(tmp.Path, "game"), root = Path.Combine(tmp.Path, "translations"), lang = Path.Combine(root, "zh");
        Directory.CreateDirectory(game);
        var word = new TpWord(); word.Glyphs.Add(new EventGlyph(Str("NOTICE")));
        foreach (var c in "Original") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())) { Decorator = -1 });
        word.Glyphs.Add(new VariableGlyph { Expression = Str("value"), Decorator = -1 });
        word.Glyphs.Add(new ReturnGlyph(TextBreak.Page));
        foreach (var c in "Future") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())) { Decorator = -1 });
        var script = Fixture("unused"); script.Commands[0].Arguments["Text"] = word;
        File.WriteAllBytes(Path.Combine(game, "main.lsb"), script.Write(LsbFileFormat.Utf8));
        var notify = Fixture(); notify.Commands.Add(Calc("events = events + 1")); File.WriteAllBytes(Path.Combine(game, "notify.lsb"), notify.Write(LsbFileFormat.Utf8));
        var catalog = ScriptLocalization.Export(script, "main.lsb");
        catalog.Entries[0] = catalog.Entries[0] with { Message = "当前译文{{LV:Variable:0}}" }; catalog.Entries[1] = catalog.Entries[1] with { Message = "下一页" }; Write(lang, catalog);
        using var files = GameFileSystem.Open(game, translationsDirectory: root); var scripts = new VfsScriptSource(files, new());
        var session = new TranslationSession(files, scripts, new()); using var vm = new LmVm(scripts, new() { InstantText = true }) { Files = files };
        vm.Expressions.Variables.Declare("events", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Expressions.Variables.Declare("value", OperandType.Integer, VariableScope.Global, () => 12);
        var owner = vm.Scene.Create("message", SceneObjectKind.Message); vm.SetProperty(owner.Name, PropertyType.PR_ONNOTIFY, "notify.lsb");
        vm.Start("main.lsb"); for (int n = 0; n < 10; n++) vm.Update(n);
        Assert.Equal("Original12", owner.TextPlayback!.VisibleText); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("events").AsInt());
        vm.Expressions.Evaluator.Evaluate("value = 99");
        long instructions = vm.InstructionCount, pages = vm.PageCount;
        session.Select("zh", vm);
        Assert.Equal("当前译文12", owner.TextPlayback.VisibleText); Assert.Equal(instructions, vm.InstructionCount); Assert.Equal(pages, vm.PageCount);
        catalog.Entries[1] = catalog.Entries[1] with { Message = "热重载后的下一页" }; Write(lang, catalog); session.Reload(vm);
        vm.AdvanceText(owner); vm.Update(20); vm.Update(21);
        Assert.Equal("热重载后的下一页", owner.TextPlayback.VisibleText); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("events").AsInt());
        session.Select(null, vm); Assert.Equal("Future", owner.TextPlayback.VisibleText);
        vm.Update(22); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("events").AsInt()); Assert.Empty(vm.Diagnostics.Errors);
        Assert.Equal(2, vm.PageCount);
    }

    [Fact]
    public void MovedConsumedEventIsNotReplayedAfterReloadAndSaveResume()
    {
        using var tmp = new LocalizationTemporaryDirectory(); string game = Path.Combine(tmp.Path, "game"), root = Path.Combine(tmp.Path, "translations"), lang = Path.Combine(root, "zh");
        Directory.CreateDirectory(game);
        var script = Fixture("ABC"); var word = script.Commands[0].Text!;
        word.Glyphs.Insert(1, new EventGlyph(Str("FIRST"))); word.Glyphs.Insert(3, new EventGlyph(Str("SECOND")));
        File.WriteAllBytes(Path.Combine(game, "main.lsb"), script.Write(LsbFileFormat.Utf8));
        var notify = Fixture(); notify.Commands.Add(Calc("events = events + 1")); File.WriteAllBytes(Path.Combine(game, "notify.lsb"), notify.Write(LsbFileFormat.Utf8));
        var catalog = ScriptLocalization.Export(script, "main.lsb"); catalog.Entries[0] = catalog.Entries[0] with { Message = "中{{LV:Event:1}}间{{LV:Event:0}}文" }; Write(lang, catalog);
        using var files = GameFileSystem.Open(game, translationsDirectory: root); var scripts = new VfsScriptSource(files, new()); var session = new TranslationSession(files, scripts, new());
        using var vm = new LmVm(scripts, new() { InstantText = true }) { Files = files };
        vm.Expressions.Variables.Declare("events", OperandType.Integer, VariableScope.Global, () => 0);
        var owner = vm.Scene.Create("message", SceneObjectKind.Message); vm.SetProperty(owner.Name, PropertyType.PR_ONNOTIFY, "notify.lsb");
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("events").AsInt());
        session.Select("zh", vm); vm.SaveGame(0, "reloaded"); vm.LoadGame(0);
        for (int now = 2; now < 10; now++) vm.Update(now);
        Assert.Equal("中间文", vm.Scene.Find("message")!.TextPlayback!.VisibleText);
        Assert.Equal(2, vm.Expressions.Evaluator.Evaluate("events").AsInt()); Assert.Empty(vm.Diagnostics.Errors);
    }

    [Fact]
    public void LanguageMountClearsGeneratedNamesAndImageFallbackOnSwitch()
    {
        using var tmp = new LocalizationTemporaryDirectory(); var root = Path.Combine(tmp.Path, "translations"); var game = Path.Combine(tmp.Path, "game"); Directory.CreateDirectory(game);
        File.WriteAllBytes(Path.Combine(game, "name.gal"), [1]); Directory.CreateDirectory(Path.Combine(root, "zh", "files"));
        File.WriteAllBytes(Path.Combine(root, "zh", "files", "name.png"), [2]);
        using var files = GameFileSystem.Open(game, "zh", translationsDirectory: root);
        Assert.Equal(new byte[] { 2 }, files.ReadAllBytes("name.gal")); files.SetTranslationOverride("table.txt", [3]);
        files.SetLanguage(null); Assert.Equal(new byte[] { 1 }, files.ReadAllBytes("name.gal")); Assert.False(files.Exists("table.txt"));
        Assert.Throws<ArgumentException>(() => files.SetLanguage("../other")); Assert.Null(files.Language);
        files.SetLanguage("zh"); Assert.Equal(new byte[] { 2 }, files.ReadAllBytes("name.gal"));
    }

    internal static LsbScript Fixture(params string[] pages)
    {
        var script = Script(); for (int i = 0; i < 64; i++) script.CommandParameterMasks.Add([]);
        foreach (var page in pages)
        {
            var word = new TpWord(); foreach (var c in page) word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())) { Decorator = -1 });
            var command = Vm.ExecutionTests.Text(word, true); command.Arguments["Hist"] = ExpressionParser.Parse("TRUE"); command.Arguments["StopEvent"] = ExpressionParser.Parse("FALSE"); script.Commands.Add(command);
        }
        return script;
    }
    internal static void Write(string directory, TranslationCatalog catalog)
    {
        LocalizationJson.Write(Path.Combine(directory, "manifest.json"), new TranslationManifest { Language = Path.GetFileName(directory), DisplayName = "中文", Fonts = ["Microsoft YaHei"] }, LocalizationJson.Context.TranslationManifest);
        TranslationPackage.WriteCatalog(directory, catalog);
    }
}
