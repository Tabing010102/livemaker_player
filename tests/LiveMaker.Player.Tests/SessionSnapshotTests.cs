using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Presentation;
using LiveMaker.Player.Snapshots;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Player.Tests;

public sealed class SessionSnapshotTests
{
    [Fact]
    public void ListExcerptUsesRevealedMessageGlyphsInsideTheDisplayedClip()
    {
        var fragment = new TextRun("", new TextStyle());
        var glyphs = new[] { new PositionedTextElement(fragment, " A\t", null, new(0, 0), new(4, 4), 0),
            new(fragment, "B", null, new(5, 0), new(4, 4), 1), new(fragment, "hidden", null, new(10, 0), new(4, 4), 2),
            new(fragment, "clipped", null, new(40, 0), new(4, 4), 3) };
        var item = new TextItem(new(glyphs, [], [], 1, new(30, 5)), default) { FromMessage = true, Opacities = [1, .5f, 0, 1] };
        Assert.Equal("A B", GameWorld.MessageSummary(new([item]), new(0, 0, 30, 10)));
        var text = new string('字', 41); glyphs[0] = glyphs[0] with { Text = text };
        var saved = new DateTime(2026, 11, 27, 13, 24, 59, DateTimeKind.Local);
        var row = new SnapshotRow("20261127-132459", saved, GameWorld.MessageSummary(new([item]), new(0, 0, 30, 10)), null, null);
        Assert.Equal(text[..40] + "…", row.Text);
        Assert.Equal("2026-11-27 13:24:59", row.TimeLabel(new(true))); Assert.Equal("", row.StatusLabel(new(false)));
        var automatic = row with { Id = "before-restore", Reason = UiText.SnapWhyVersion };
        Assert.Equal("2026-11-27 13:24:59（恢复前自动保存）", automatic.TimeLabel(new(true)));
        Assert.Equal("2026-11-27 13:24:59 (auto, before restore)", automatic.TimeLabel(new(false)));
        Assert.Equal("由其他版本的 Player 保存", automatic.StatusLabel(new(true)));
        Assert.Equal("it was saved by a different Player version", automatic.StatusLabel(new(false)));
        Assert.False(row.IsAuto); Assert.True(automatic.IsAuto); Assert.False(automatic.CanEditNote);
        Assert.True((row with { Reason = UiText.SnapWhyGame }).CanEditNote);
        Assert.False((row with { Reason = UiText.SnapWhyDamaged }).CanEditNote);
        Assert.Equal(row.LocalTime + "（重启前自动保存）", (row with { Id = "before-restart" }).TimeLabel(new(true)));
        Assert.Equal(row.LocalTime + " (auto, before restart)", (row with { AutoKind = "restart" }).TimeLabel(new(false)));
        Assert.Equal(row.LocalTime + " (auto)", (row with { AutoKind = "future" }).TimeLabel(new(false)));
        CheckButtons(new(null, false), true, false, false); CheckButtons(new(row, false), true, true, true);
        CheckButtons(new(automatic, false), true, false, true); CheckButtons(new(row, true), false, false, false);
        static void CheckButtons(SnapshotActions actions, bool save, bool restore, bool delete) =>
            Assert.Equal((save, restore, delete), (actions.CanSave, actions.CanRestore, actions.CanDelete));
    }
    [Theory]
    [InlineData(FlipEffect.Fade)]
    [InlineData(FlipEffect.BlurBlack)]
    public void InterruptedTransitionsAndThumbnailsRetainOnlyGamePixels(FlipEffect effect)
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        using var window = new PlayerWindow(96, 64, 96, 64, true);
        using var fonts = new FontProvider(new()); using var origin = new PresentationRenderer(96, 64, 96, 64, fonts);
        using var otherFonts = new FontProvider(new()); using var clean = new PresentationRenderer(96, 64, 96, 64, otherFonts);
        PresentationList start = new([new SolidItem(new(0, 0, 40, 61), new(245, 12, 36))]);
        PresentationList game = new([new SolidItem(new(33, 3, 60, 44), new(16, 220, 20))]);
        PresentationList Announced(PresentationList scene) => scene with { Items = [.. scene.Items, new SolidItem(new(0, 0, 60, 12), TextColor.White)] };
        origin.SetGameLayer(start, true, null, default, default, null); origin.SetScene(Announced(start)); origin.Render(TimeSpan.Zero, false); origin.RenderGameLayer(TimeSpan.Zero, true);
        clean.SetScene(start); clean.Render(TimeSpan.Zero, false); Assert.Equal(clean.Capture().Pixels, origin.CaptureGameLayer().Pixels);
        var length = TimeSpan.FromMilliseconds(400); var at = TimeSpan.FromMilliseconds(107); var next = new TransitionSettings(effect);
        origin.SetGameLayer(game, true, next, length, TimeSpan.Zero, null); origin.TransitionTo(Announced(game), next, length, TimeSpan.Zero);
        origin.Render(at, false); origin.RenderGameLayer(at, true); clean.TransitionTo(game, next, length, TimeSpan.Zero); clean.Render(at, false);
        var expected = clean.Capture(); Assert.Equal(expected.Pixels, origin.CaptureGameLayer().Pixels);
        Assert.NotEqual(expected.Pixels, origin.Capture().Pixels);
        using var resumedFonts = new FontProvider(new()); using var resumed = new PresentationRenderer(96, 64, 96, 64, resumedFonts);
        resumed.SetScene(game); resumed.RestoreTransition(origin.CaptureTransition()!); resumed.Render(at, false); Assert.Equal(expected.Pixels, resumed.Capture().Pixels);
        var interrupted = TimeSpan.FromMilliseconds(201);
        resumed.TransitionTo(start, FlipEffect.Fade, length, at); clean.TransitionTo(start, FlipEffect.Fade, length, at);
        clean.Render(interrupted, false); resumed.Render(interrupted, false); Assert.Equal(clean.Capture().Pixels, resumed.Capture().Pixels);
    }
    [Fact]
    public void DigestCacheUsesTheGameDataRootAndDiscardsInvalidIndexes()
    {
        string root = TestArtifacts.DirectoryFor("snapshot-cache/" + Guid.NewGuid().ToString("N"));
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string data = Path.Combine(game, "lmplayer_data"), save = Path.Combine(data, "save");
        string index = Path.Combine(data, "cache", "snapshot-sha256.json");
        using var files = GameFileSystem.Open(game, saveDirectory: save, dataDirectory: data);
        SnapshotAssets Open() => new(new(game) { MidiBank = "none" }, () => files, new());
        var locale = new SnapshotLocale(null, null, 100);
        // A selected file persists an approval even on systems without stable file stamps.
        string selected = Path.Combine(root, "selected.txt");
        File.WriteAllText(selected, "selected");
        var identity = Open().Measure(locale, [], [selected]);
        Assert.False(Directory.Exists(Path.Combine(save, "cache")));
        var json = JsonNode.Parse(File.ReadAllBytes(index))!;
        Assert.Equal(1, (int)json["version"]!);
        Assert.Equal(selected, (string?)Assert.Single(json["approved"]!.AsArray()));
        Assert.Null(Open().Check(identity, []));

        json["files"]!["unused"] = JsonNode.Parse("""{"stamp":{},"hash":"unused"}""");
        string InvalidIndex(int version, params JsonNode?[] paths)
        {
            json["version"] = version;
            json["approved"] = new JsonArray(paths);
            return json.ToJsonString();
        }
        string[] invalidIndexes = [InvalidIndex(2, selected), InvalidIndex(1, selected, null), InvalidIndex(1, selected, ""), "{"];
        foreach (string invalid in invalidIndexes)
        {
            File.WriteAllText(index, invalid);
            var cold = Open();
            Assert.Equal(UiText.SnapWhyGame, cold.Check(identity, []));
            Assert.Equal(identity.Game, cold.Measure(locale, [], [selected]).Game);
            var rebuilt = JsonNode.Parse(File.ReadAllBytes(index))!;
            Assert.Equal(1, (int)rebuilt["version"]!);
            Assert.Equal(selected, (string?)Assert.Single(rebuilt["approved"]!.AsArray()));
            Assert.False(rebuilt["files"]!.AsObject().ContainsKey("unused"));
            Assert.Null(Open().Check(identity, []));
        }
    }

    [Fact]
    public async Task ValidatesFullContentAndClassifiesVersionDamageAndSameSizeEdits()
    {
        string root = TestArtifacts.DirectoryFor("snapshot-files/" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(root, "game"), save = Path.Combine(root, "save"), lang = Path.Combine(game, "translations", "zh");
        Directory.CreateDirectory(lang);
        string script = Path.Combine(game, "main.lsb"), catalog = Path.Combine(lang, "manifest.json");
        File.WriteAllText(script, "lsb1"); File.WriteAllText(catalog, "abc");
        using var files = GameFileSystem.Open(game, saveDirectory: save);
        var options = new GameOptions(game) { MidiBank = "none" }; var fonts = new SystemFontCatalog();
        var assets = new SnapshotAssets(options, () => files, fonts); AvailableLanguage[] packages = [new("zh", "zh", Directory: lang)];
        var id = assets.Measure(new("zh", "Font", 110), packages); Assert.Null(assets.Check(id, packages));
        var fresh = new SnapshotAssets(options, () => files, fonts); var stamp = File.GetLastWriteTimeUtc(script);
        File.WriteAllText(script, "lsb2"); File.SetLastWriteTimeUtc(script, stamp); Assert.Equal(UiText.SnapWhyGame, fresh.Check(id, packages));
        File.WriteAllText(script, "lsb1"); File.WriteAllText(catalog, "xyz"); Assert.Equal(UiText.SnapWhyLocale, fresh.Check(id, packages));
        File.WriteAllText(catalog, "abc"); Assert.Null(fresh.Check(id, packages)); Assert.Equal(UiText.SnapWhyVersion, assets.Check(id with { Player = "other" }, packages));
        var directory = Directory.CreateDirectory(Path.Combine(save, "snapshots")).FullName;
        var path = Path.Combine(directory, "20261127-010203.lmsnap"); var now = DateTimeOffset.Now;
        SnapshotFile.Write(path, new(now, "shown", new RgbaImage(1, 1, [1, 2, 3, 4]), id), new() { ["runtime"] = [1], ["supplement"] = [2], ["slot"] = [3] });
        using var commands = new SnapshotCommands(save, assets, () => new(id.Locale, packages), _ => null, () => true, () => throw new InvalidOperationException(),
            (_, _) => throw new InvalidOperationException(), _ => { });
        var listed = Assert.Single(commands.List(packages)); Assert.Null(listed.Reason); Assert.Equal("shown", listed.Text); Assert.Equal(new byte[] { 1, 2, 3, 4 }, listed.Preview!.Pixels);
        var ui = new ConsoleLocale(false);
        async Task CheckReply(UiText reason)
        {
            var reply = await commands.Execute("restore", listed.Id, ui, false); Assert.False(reply.Success);
            Assert.Equal(ui.Format(UiText.SnapCannotRestore, listed.Id, ui[reason]), reply.Text);
        }
        File.WriteAllText(script, "changed"); await CheckReply(UiText.SnapWhyGame); File.WriteAllText(script, "lsb1");
        File.WriteAllText(catalog, "changed"); await CheckReply(UiText.SnapWhyLocale); File.WriteAllText(catalog, "abc");
        var data = File.ReadAllBytes(path);
        File.WriteAllBytes(path, data[..^1]); await CheckReply(UiText.SnapWhyDamaged); Assert.Equal(UiText.SnapWhyDamaged, Assert.Single(commands.List(packages)).Reason);
        data[52] ^= 1; File.WriteAllBytes(path, data); await CheckReply(UiText.SnapWhyDamaged); Assert.Equal(UiText.SnapWhyDamaged, Assert.Single(commands.List(packages)).Reason);
        data[8]++; File.WriteAllBytes(path, data); await CheckReply(UiText.SnapWhyVersion); Assert.Equal(UiText.SnapWhyVersion, Assert.Single(commands.List(packages)).Reason);
        Assert.False(File.Exists(Path.Combine(directory, "before-restore.lmsnap")));
        Assert.Equal(new[] { "save", "list", "note", "restore", "delete" }, CompletionWord.At("snapshot ", 9).Candidates());
        Assert.Equal(new[] { "all", "manual", "auto" }, CompletionWord.At("snapshot list ", 14).Candidates());
        foreach (string op in new[] { "restore", "delete", "note" })
        {
            string input = $"snapshot {op} ";
            Assert.True(CompletionWord.At(input, input.Length).IsDynamic);
        }
    }

    [Fact]
    public void RewritePreservesOriginalCaptureAndEveryPackedByteAndRejectsDamageBeforeUpdating()
    {
        string root = TestArtifacts.DirectoryFor("snapshot-rewrite/" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(root, "before-restart.lmsnap");
        var pixels = new byte[256 * 256 * 4]; new Random(42).NextBytes(pixels);
        var identity = new SnapshotIdentity("player", "game", "resources", new("zh", "Font", 150), ["file"]);
        var metadata = new SnapshotMetadata(DateTimeOffset.Now, "原文", new(1, 1, [1, 2, 3, 4]), identity, "old", "restart");
        SnapshotFile.Write(path, metadata, new() { ["runtime"] = [1], ["slot"] = [2], ["supplement"] = [3], ["from"] = pixels, ["display"] = pixels });
        var original = File.ReadAllBytes(path);
        int offset = checked((int)BitConverter.ToInt64(original, 12));
        Assert.True(offset > 65536);
        SnapshotFile.RewriteMetadata(path, m => m with
        {
            Saved = default, Identity = identity with { Player = "changed" }, AutoKind = null, Note = "  进线前\r\n\t存档  1  "
        });
        var edited = File.ReadAllBytes(path);
        Assert.Equal(original[..20], edited[..20]);
        Assert.NotEqual(original[20..52], edited[20..52]);
        Assert.Equal(original[52..offset], edited[52..offset]);
        var manifest = JsonNode.Parse(original.AsSpan(offset))!;
        manifest["Metadata"]!["Note"] = "进线前 存档  1";
        Assert.Equal(manifest.ToJsonString(), JsonNode.Parse(edited.AsSpan(offset))!.ToJsonString());
        using (var read = File.OpenRead(path)) Assert.Equal(pixels, SnapshotFile.Read(read, true).Blocks["display"]);
        foreach (int index in new[] { 20, 52, offset - 1, offset })
        {
            var damaged = edited.ToArray(); damaged[index] ^= 1; File.WriteAllBytes(path, damaged);
            Assert.Throws<InvalidDataException>(() => SnapshotFile.RewriteMetadata(path, _ => throw new InvalidOperationException()));
            Assert.Equal(damaged, File.ReadAllBytes(path));
        }
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        Assert.Equal(new string('字', 200), SnapshotMetadata.NormalizeNote(new string('字', 201)));
        Assert.Equal(new string('字', 199), SnapshotMetadata.NormalizeNote(new string('字', 199) + "🌙"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NotesFiltersLegacySlotsAndInvalidArgumentsUseTheConsoleGrammar(bool chinese)
    {
        string root = TestArtifacts.DirectoryFor("snapshot-notes/" + Guid.NewGuid().ToString("N"));
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName, save = Path.Combine(root, "save");
        using var files = GameFileSystem.Open(game, saveDirectory: save);
        var assets = new SnapshotAssets(new(game) { MidiBank = "none" }, () => files, new());
        var selection = new SnapshotSelection(new(null, null, 100), []);
        var identity = assets.Measure(selection.Locale, []);
        using var store = new SnapshotCommands(save, assets, () => selection, ignoreInput => ignoreInput ? UiText.SnapWhyVideo : UiText.SnapWhyInput, () => true,
            () => throw new InvalidOperationException(), (_, _) => throw new InvalidOperationException(), _ => { });
        var ui = new ConsoleLocale(chinese);
        using var vm = new LmVm(new MemoryScriptSource());
        using var session = new DebugSession(vm, new() { Locale = ui }, new()) { Snapshots = store };
        async Task<string> Run(string input, bool success = true)
        {
            var reply = await session.SnapshotCommand("snapshot " + input, false);
            Assert.Equal(success, reply.Success); return reply.Text;
        }
        Assert.Equal(ui[UiText.SnapEmpty], await Run("list auto"));
        Assert.Equal(ui.Format(UiText.SnapUnknown, "before-restart"), await Run("note before-restart x", false));
        Assert.Equal(UiText.SnapWhyVideo, store.SaveBeforeRestart());
        Assert.Equal(UiText.SnapWhyIme, store.SaveBeforeRestart(wasComposing: true));
        string dir = Directory.CreateDirectory(store.DirectoryPath).FullName;
        const string id = "20261127-132459";
        string PathOf(string name) => Path.Combine(dir, name + ".lmsnap");
        var at = new DateTime(2026, 11, 27, 13, 24, 59, DateTimeKind.Local);
        void Write(string name, int minutes, SnapshotIdentity bound, string? kind = null) => SnapshotFile.Write(PathOf(name),
            new(at.AddMinutes(minutes), "風", new(1, 1, new byte[4]), bound, AutoKind: kind), new() { ["runtime"] = [1], ["slot"] = [2], ["supplement"] = [3] });
        Write(id, 0, identity);
        var legacy = File.ReadAllBytes(PathOf(id));
        Assert.Equal(1, BitConverter.ToInt32(legacy, 8));
        var oldMetadata = JsonNode.Parse(legacy.AsSpan((int)BitConverter.ToInt64(legacy, 12)))!["Metadata"]!.AsObject();
        Assert.False(oldMetadata.ContainsKey("Note")); Assert.False(oldMetadata.ContainsKey("AutoKind"));
        var manual = Assert.Single(store.List([])); Assert.Equal("", manual.Note); Assert.Null(manual.AutoKind);
        Assert.Equal(ui[UiText.SnapFilterEmpty], await Run("list auto"));
        Assert.Equal(ui.Format(UiText.SnapNoteSaved, id), await Run($"note {id} \"new\""));
        Assert.Equal($"{id}  {manual.LocalTime}  [new]  風", await Run("LIST MANUAL"));
        Assert.Equal(ui.Format(UiText.SnapNoteCleared, id), await Run($"note {id}"));
        Assert.Equal($"{id}  {manual.LocalTime}  風", await Run("list"));
        await Run($"note {id} some more words"); Assert.Equal("some more words", Assert.Single(store.List([])).Note);
        Assert.Equal(ui.Format(UiText.SnapNoteCleared, id), await Run($"note {id} \"  \t \""));
        Write("before-restore", 1, identity with { Game = "different" });
        Write("before-restart", 2, identity with { Player = "different" }, "restart");
        await Run("note before-restore old slot"); await Run("note before-restart another slot");
        var rows = store.List([]);
        Assert.Equal(new[] { "before-restart", "before-restore", id }, rows.Select(r => r.Id));
        Assert.Equal(new[] { "before-restore", "before-restart" }, session.Candidates("snapshot", "before-"));
        Assert.Equal(UiText.SnapWhyVersion, rows[0].Reason); Assert.Equal(UiText.SnapWhyGame, rows[1].Reason);
        Assert.True(rows[1].IsAuto); Assert.Null(rows[1].AutoKind);
        var auto = await Run("list auto");
        Assert.Equal($"before-restart  {rows[0].LocalTime}{ui[UiText.SnapAutoRestart]}  [another slot]  風{ui.Format(UiText.SnapUnavailable, ui[UiText.SnapWhyVersion])}\n" +
            $"before-restore  {rows[1].LocalTime}{ui[UiText.SnapAuto]}  [old slot]  風{ui.Format(UiText.SnapUnavailable, ui[UiText.SnapWhyGame])}", auto);
        Assert.Equal(auto + "\n" + await Run("list manual"), await Run("list all"));
        Assert.Equal(await Run("list all"), await Run("list"));
        foreach (string wrong in new[] { "note", "list other", "list auto extra", "delete", $"delete {id} extra", "restore", $"restore {id} extra" })
            Assert.Equal(ConsoleHelp.Find("snapshot")!.Invalid(ui).Message, await Run(wrong, false));
        foreach (var (index, why) in new[] { (52, UiText.SnapWhyDamaged), (8, UiText.SnapWhyVersion) })
        {
            var damaged = legacy.ToArray(); damaged[index] ^= 1; File.WriteAllBytes(PathOf(id), damaged);
            Assert.Equal(ui.Format(UiText.SnapNoteFailed, ui[why], id), await Run($"note {id} test", false));
            Assert.Equal(damaged, File.ReadAllBytes(PathOf(id)));
        }
        Assert.Equal(ui.Format(UiText.SnapDeleted, "before-restart"), await Run("delete before-restart"));
        Assert.True(File.Exists(PathOf("before-restore")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandFailuresUseTheLocalizedMessageAndTrimOnlyTheErrorEnding(bool chinese)
    {
        var root = TestArtifacts.DirectoryFor("snapshot-replies/" + Guid.NewGuid().ToString("N"));
        var game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        var save = Path.Combine(root, "save"); var directory = Directory.CreateDirectory(Path.Combine(save, "snapshots")).FullName;
        using var files = GameFileSystem.Open(game, saveDirectory: save);
        var assets = new SnapshotAssets(new(game) { MidiBank = "none" }, () => files, new());
        var selection = new SnapshotSelection(new(null, null, 100), []); var ui = new ConsoleLocale(chinese);
        const string id = "20261127-010203";
        var identity = assets.Measure(selection.Locale, selection.Packages);
        SnapshotFile.Write(Path.Combine(directory, id + ".lmsnap"), new(DateTimeOffset.Now, "", new(1, 1, new byte[4]), identity),
            new() { ["runtime"] = [1], ["slot"] = [2], ["supplement"] = [3] });

        bool presented = false, failRebuild = true, discarded = false;
        using var commands = new SnapshotCommands(save, assets, () => selection, _ => null, () => presented,
            () => throw new IOException("Drive {D}: full.\r\n"),
            (_, _) => failRebuild ? throw new InvalidOperationException("GPU 1.2 unavailable。\n") :
                 new(() => Assert.Fail("Unexpected Status flush"), () => Assert.Fail("Unexpected publish"), () => discarded = true), _ => { });
        using var vm = new LmVm(new MemoryScriptSource()); var port = new DebugCommandQueue { Locale = ui };
        string? opened = null;
        using var session = new DebugSession(vm, port, new()) { Snapshots = commands, OpenSnapshots = (path, _) => { opened = path; return Task.CompletedTask; } };
        var opening = port.Submit("sNaPsHoT"); Assert.Null(opened); session.RunPending();
        Assert.Equal(new DebugReply(true, chinese ? "已打开会话快照。" : "Opened Session Snapshots."), await opening); Assert.Equal(directory, opened);
        var headless = new DebugCommandQueue { Locale = ui }; using var noWindows = new DebugSession(vm, headless, new()) { Snapshots = commands };
        var unavailable = headless.Submit("snapshot"); noWindows.RunPending();
        Assert.Equal(new DebugReply(false, ui.Format(UiText.Unavailable, "snapshot")), await unavailable);
        async Task Check(string op, string? target, string en, string zh) => Assert.Equal(
            new DebugReply(false, chinese ? zh : en), await commands.Execute(op, target, ui, false));

        await Check("save", null, "Cannot save now: the game is still starting.", "现在不能保存：游戏还在启动。");
        await Check("restore", id, $"Cannot restore {id}: the game is still starting.", $"无法恢复 {id}：游戏还在启动。");
        presented = true;
        await Check("save", null, "Could not save session snapshot: Drive {D}: full.", "无法保存会话快照：Drive {D}: full。");
        await Check("restore", id, $"Cannot restore {id}: an error occurred (GPU 1.2 unavailable).", $"无法恢复 {id}：出现错误（GPU 1.2 unavailable）。");
        failRebuild = false;
        await Check("restore", id, $"Cannot restore {id}: could not save the current progress first (Drive {{D}}: full).", $"无法恢复 {id}：无法先保存当前进度（Drive {{D}}: full）。");
        Assert.True(discarded);

        const string missing = "before-restore";
        await Check("delete", missing, $"No session snapshot named {missing}.", $"没有名为 {missing} 的会话快照。");
        var obstruction = Directory.CreateDirectory(Path.Combine(directory, missing + ".lmsnap")).FullName;
        var error = Record.Exception(() => File.Delete(obstruction)); Assert.NotNull(error);
        var detail = error.Message.TrimEnd('.', '。', '\r', '\n');
        await Check("delete", missing, $"Could not delete session snapshot {missing}: {detail}.", $"无法删除会话快照 {missing}：{detail}。");
    }

    [Fact]
    public void RunningPlayerSwitchesLocaleAndLocksAndCanUndoRestoreWithLatestNormalProgress()
    {
        if (Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1") Assert.Skip("Set LM_GPU_TESTS=1.");
        string root = TestArtifacts.DirectoryFor("snapshot-player/" + Guid.NewGuid().ToString("N"));
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName, save = Path.Combine(root, "saves");
        var script = new LsbScript(); for (int i = 0; i < 64; i++) script.CommandParameterMasks.Add([]);
        var wait = new LsbCommand { Type = CommandType.Wait, NotUpdate = 1 };
        foreach (var (key, value) in new[] { ("Calc", "TRUE"), ("Time", "999999"), ("StopEvent", "FALSE") }) wait.Arguments[key] = ExpressionParser.Parse(value);
        script.Commands.Add(wait); var main = Path.Combine(game, "ゲームメイン.lsb"); File.WriteAllBytes(main, script.Write(LsbFileFormat.Utf8));
        var package = Path.Combine(game, "translations", "zh"); Directory.CreateDirectory(package);
        using (var image = File.Create(Path.Combine(game, "intro.png"))) StandardImageCodec.WritePng(new(1, 1, new byte[4]), image);
        string manifest = Path.Combine(package, "manifest.json"); LocalizationJson.Write(manifest, new TranslationManifest { Language = "zh", DisplayName = "中文", Splash = [new("intro.png", 500)] }, LocalizationJson.Context.TranslationManifest);
        string originalManifest = File.ReadAllText(manifest);
        var port = new DebugCommandQueue(); int step = 0; string? id = null; Task<DebugReply>? task = null; LmVm? previous = null;
        var beforeFirstFrame = port.Submit("snapshot save"); Task<DebugReply>? duringSplash = null;
        string snapshots = Path.Combine(save, "snapshots"), automatic = Path.Combine(snapshots, "before-restore.lmsnap"), normal = Path.Combine(save, "save.dat");
        const string retryId = "20261127-000001";
        Directory.CreateDirectory(snapshots); File.WriteAllBytes(automatic, []); // A known ID; startup must reject restore before reading it.
        using var log = File.CreateText(Path.Combine(root, "player.log"));
        var result = GameApplication.Execute(new GameOptions(game)
        {
            Hidden = true, NoAudio = true, VirtualTime = true, MidiBank = "none", ConsoleLanguage = "zh", SaveDirectory = save, DebugCommands = port, Language = "zh", Frames = 100,
            FrameDriver = f =>
            {
                if (f.Now == 16 && duringSplash is null) duringSplash = port.Submit("snapshot restore before-restore");
                if (task is not null) task.GetAwaiter().GetResult();
            },
            Presented = probe =>
            {
                var f = probe.Frame; var vm = f.Vm;
                if (task is not null && step is >= 1 and <= 10 and not (5 or 6)) Assert.True(task.Result.Success, task.Result.Text);
                switch (step++)
                {
                    case 0:
                        Assert.Equal(new DebugReply(false, "现在不能保存：游戏还在启动。"), beforeFirstFrame.Result);
                        Assert.NotNull(duringSplash); Assert.Equal(new DebugReply(false, "无法恢复 before-restore：游戏还在启动。"), duringSplash.Result);
                        File.Delete(automatic);
                        vm.Expressions.Variables.Declare("score", OperandType.Integer, VariableScope.Global, () => 1);
                        vm.Expressions.Variables.Declare("unlock", OperandType.Integer, VariableScope.Status, () => 1);
                        vm.Files!.WriteAllBytes("mem:temp", [1]); f.Localization.Perform("font", "Arial");
                        task = port.Submit("lock global:score 7"); break;
                    case 1: task = port.Submit("snapshot save \"note\""); break;
                    case 2:
                        id = Path.GetFileNameWithoutExtension(Assert.Single(Directory.GetFiles(Path.Combine(save, "snapshots"), "*.lmsnap")));
                        using (var stream = File.OpenRead(Path.Combine(snapshots, id + ".lmsnap"))) Assert.Equal("note", SnapshotFile.ReadHeader(stream).Metadata.Note);
                        Assert.Equal($"已保存会话快照 {id}。", task!.Result.Text); task = port.Submit("unlock all"); break;
                    case 3:
                        vm.Expressions.Variables.Find("score")!.Variable.SetScalar(22); vm.Expressions.Variables.Find("unlock")!.Variable.SetScalar(9);
                        vm.Files!.WriteAllBytes("mem:temp", [2]); vm.SaveGame(5, "later"); f.Localization.Perform("language", "original"); f.Localization.Perform("font", null);
                        File.AppendAllText(manifest, " "); previous = vm; task = port.Submit("snapshot list"); break;
                    case 4:
                        Assert.Contains("（不能恢复：译文或字体文件已改变或缺失）", task!.Result.Text, StringComparison.Ordinal); task = port.Submit("snapshot restore " + id); break;
                    case 5:
                        Assert.Equal($"无法恢复 {id}：译文或字体文件已改变或缺失。", task!.Result.Text); Assert.Same(previous, vm);
                        File.WriteAllText(manifest, originalManifest); vm.Input.LeftDown = true; task = port.Submit("snapshot save"); break;
                    case 6:
                        Assert.Equal("现在不能保存：按键或鼠标按钮仍按着。", task!.Result.Text); vm.Input.LeftDown = false;
                        task = port.Submit("snapshot restore " + id); break;
                    case 7:
                        Assert.True(probe.Restored); Assert.NotSame(previous, vm); Assert.Equal("zh", f.Localization.Language); Assert.Equal("Arial", f.Localization.FontOverride);
                        Assert.Equal(9, vm.Expressions.Variables.Find("unlock")!.Variable.Get().AsInt()); Assert.Equal("later", vm.GetSaveCaption(5));
                        vm.Expressions.Variables.Find("score")!.Variable.SetScalar(99); Assert.Equal(7, vm.Expressions.Variables.Find("score")!.Variable.Get().AsInt());
                        Assert.Equal(new byte[] { 1 }, vm.Files!.ReadAllBytes("mem:temp")); vm.SaveGame(6, "after restore");
                        task = port.Post(s =>
                        {
                            var original = File.ReadAllBytes(automatic);
                            Assert.Null(s.Snapshots!.SaveBeforeRestart());
                            Assert.Equal(original, File.ReadAllBytes(automatic));
                            using (var stream = File.OpenRead(automatic)) Assert.Equal("restore", SnapshotFile.ReadHeader(stream).Metadata.AutoKind);
                            using (var stream = File.OpenRead(Path.Combine(snapshots, "before-restart.lmsnap"))) Assert.Equal("restart", SnapshotFile.ReadHeader(stream).Metadata.AutoKind);
                            return s.SnapshotCommand("snapshot restore before-restore", false);
                        }, requiresPresentedFrame: true).Unwrap(); break;
                    case 8:
                        Assert.True(probe.Restored); Assert.Null(f.Localization.Language); Assert.Equal(22, vm.Expressions.Variables.Find("score")!.Variable.Get().AsInt());
                        Assert.Equal("after restore", vm.GetSaveCaption(6)); Assert.Equal(new byte[] { 2 }, vm.Files!.ReadAllBytes("mem:temp"));
                        task = port.Submit("snapshot restore before-restart"); break;
                    case 9:
                        Assert.Equal("zh", f.Localization.Language); Assert.Equal(7, vm.Expressions.Variables.Find("score")!.Variable.Get().AsInt());
                        task = port.Submit("snapshot delete " + id); break;
                    case 10:
                        Assert.Equal($"已删除会话快照 {id}。", task!.Result.Text);
                        Assert.True(f.Localization.Dialogs.Enter(Raise)); task = port.Submit("snapshot restore before-restore"); break;
                    case 11:
                        Assert.Equal("无法恢复 before-restore：游戏正在显示对话框。", task!.Result.Text); f.Localization.Dialogs.Leave(Raise);
                        vm.Scene.Create("edit", SceneObjectKind.Edit); Assert.True(vm.FocusControl("edit")); vm.SetEditComposition("字", 1);
                        task = port.Submit("snapshot save multi word note"); break;
                    case 12:
                        Assert.Equal("现在不能保存：输入法正在组字。", task!.Result.Text); vm.SetEditComposition("", 0);
                        var good = Path.Combine(save, "snapshots", "before-restore.lmsnap");
                        (SnapshotMetadata Metadata, Dictionary<string, byte[]> Blocks) payload;
                        using (var stream = File.OpenRead(good)) payload = SnapshotFile.Read(stream, true);
                        var supplement = JsonNode.Parse(payload.Blocks["supplement"])!;
                        Assert.Equal(1, (int)supplement["version"]!);
                        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(payload.Blocks["slot"])), (string?)supplement["nativeHash"]);
                        Assert.NotNull(supplement["systemValues"]!["@HistoryMaxCount"]);
                        var node = JsonNode.Parse(payload.Blocks["runtime"])!; node["Audio"]!["Rate"] = -1;
                        payload.Blocks["runtime"] = JsonSerializer.SerializeToUtf8Bytes(node);
                        SnapshotFile.Write(Path.Combine(save, "snapshots", "20261127-000000.lmsnap"), payload.Metadata, payload.Blocks);
                        previous = vm; task = port.Submit("snapshot restore 20261127-000000"); break;
                    case 13:
                        Assert.Equal("无法恢复 20261127-000000：文件已损坏。", task!.Result.Text); Assert.Same(previous, vm);
                        Assert.Equal(7, vm.Expressions.Variables.Find("score")!.Variable.Get().AsInt());
                        File.Move(automatic, Path.Combine(snapshots, retryId + ".lmsnap")); Directory.CreateDirectory(automatic);
                        task = port.Submit("snapshot restore " + retryId); break;
                    case 14:
                        Directory.Delete(automatic);
                        AssertBackupFailed();
                        File.Move(normal, normal + ".kept"); Directory.CreateDirectory(normal);
                        task = port.Submit("snapshot restore " + retryId); break;
                    case 15:
                        Directory.Delete(normal); File.Move(normal + ".kept", normal);
                        AssertBackupFailed();
                        Directory.Move(snapshots, snapshots + ".kept"); File.WriteAllText(snapshots, "occupied");
                        task = port.Submit("snapshot save"); break;
                    case 16:
                        File.Delete(snapshots); Directory.Move(snapshots + ".kept", snapshots);
                        Assert.False(task!.Result.Success); Assert.StartsWith("无法保存会话快照：", task.Result.Text, StringComparison.Ordinal);
                        if (Environment.GetEnvironmentVariable("LM_TEST_MEDIA") is { } media && Environment.GetEnvironmentVariable("LM_FFMPEG_DIR") is not null)
                        {
                            vm.Files!.WriteAllBytes("mem:movie.avi", File.ReadAllBytes(Path.Combine(media, "movie.avi")));
                            vm.Scene.Create("movie", SceneObjectKind.Movie); vm.SetProperty("movie", PropertyType.PR_SOURCE, "mem:movie.avi");
                            vm.Video.Play("movie", false, vm.Now); task = port.Submit("snapshot save");
                        }
                        else f.Stop = true;
                        break;
                    case 17:
                        Assert.Equal("现在不能保存：正在播放视频。", task!.Result.Text); task = port.Submit("snapshot restore " + retryId); break;
                    case 18: Assert.Equal($"无法恢复 {retryId}：正在播放视频。", task!.Result.Text); f.Stop = true; break;
                }
                void AssertBackupFailed()
                {
                    Assert.False(task!.Result.Success); Assert.False(probe.Restored); Assert.Same(previous, vm);
                    Assert.StartsWith($"无法恢复 {retryId}：无法先保存当前进度（", task.Result.Text, StringComparison.Ordinal);
                    Assert.EndsWith("）。", task.Result.Text, StringComparison.Ordinal);
                }
            }
        }, new PlayerLog(file: log));
        Assert.Empty(result.Errors); Assert.InRange(step, 17, 19);
        Assert.Equal("after restore", new VmSaveStore(new(), save, game).GetCaption(6));
        static void Raise() { }
    }
}
