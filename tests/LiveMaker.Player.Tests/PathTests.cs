using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using LiveMaker.Cli;
using LiveMaker.Cli.Commands;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

[CollectionDefinition("Player paths", DisableParallelization = true)] public sealed class PathCollection;

[Collection("Player paths")]
public sealed class PathTests
{
    internal static string Scratch() => Path.GetFullPath(TestArtifacts.DirectoryFor("paths/" + Guid.NewGuid().ToString("N")));
    internal static void Export(string game, string dir, string name)
    {
        using var output = new StringWriter(); using var error = new StringWriter();
        int code = new ExportVnttCommand().Execute(new(output, error, new Dictionary<string, ICliCommand>()), [game, dir, "--display-name", name, "--font", "Microsoft YaHei"]);
        Assert.True(code == 0, error.ToString());
    }
    internal sealed class IsolateData(string root) : IDisposable
    {
        private readonly string? before = Environment.GetEnvironmentVariable("LM_DATA_DIR");
        internal void Enter() => Environment.SetEnvironmentVariable("LM_DATA_DIR", Directory.CreateDirectory(root).FullName);
        public void Dispose() => Environment.SetEnvironmentVariable("LM_DATA_DIR", before);
    }

    [Fact]
    public void RecognizesEachFolderShapeDeduplicatesPhysicalPackagesAndAddsAtomically()
    {
        var root = Scratch(); var game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string built = Path.Combine(game, "translations", "zh"), bundle = Path.Combine(root, "bundle"), translations = Path.Combine(bundle, "translations");
        string jp = Path.Combine(translations, "ja"), zh = Path.Combine(translations, "zh"), third = Path.Combine(root, "third", "zh");
        Export(game, built, "内置"); Export(game, jp, "A"); Export(game, zh, "B"); Export(game, third, "C");
        using var files = GameFileSystem.Open(game); var session = new TranslationSession(files, new(files, new()), new());
        Assert.Equal("内置", Assert.Single(session.Discover()).DisplayName);
        Assert.Equal(0, session.Sources.Add(built)!.Added); Assert.Empty(session.Sources.External);
        var added = session.Sources.Add(bundle)!; Assert.Equal((2, "ja"), (added.Added, added.First.Language));
        Assert.Equal(translations, Assert.Single(session.Sources.External));
        Assert.Equal(("zh#2", 0), (session.Sources.Add(zh)!.First.Language, session.Sources.Add(translations)!.Added));
        Assert.Equal("zh#3", session.Sources.Add(third)!.First.Language); Assert.Equal(zh, files.LanguageDirectory("zh#2"));
        session.Select("zh#2"); Assert.Equal(Path.Combine(zh, "files"), files.TranslationFilesDirectory); Assert.Equal("B", session.Package!.Manifest.DisplayName);
        session.RemoveSource(translations); Assert.Null(session.Language); Assert.Equal(["zh", "zh#3"], session.Discover().Select(l => l.Language));
        var broken = Path.Combine(root, "bad"); Export(game, Path.Combine(broken, "a"), "ok"); Directory.CreateDirectory(Path.Combine(broken, "z"));
        File.WriteAllText(Path.Combine(broken, "z", "manifest.json"), "{"); Assert.Throws<JsonException>(() => session.Sources.Add(broken));
        Assert.Null(session.Sources.Find("a")); Assert.Null(session.Sources.Add(Path.Combine(root, "absent"))); Assert.Equal([third], session.Sources.External);
    }

    [Fact]
    public void PreferencesRememberTheSourceNotTheSuffixAndPreserveMissingLanguages()
    {
        var root = Scratch(); var game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName; var settingsDir = Directory.CreateDirectory(Path.Combine(root, "saves")).FullName;
        string file = Path.Combine(settingsDir, "player-settings.json"), first = Path.Combine(root, "Pack A", "zh"), second = Path.Combine(root, "Pack B", "zh");
        Export(game, first, "第一版"); Export(game, second, "第二版");
        File.WriteAllText(file, """{"version":1,"fonts":{"":"Font A"}}"""); var options = new GameOptions(game); List<string> info = [];
        PlayerFontSettings Prefs() => PlayerFontSettings.ForGame(options, settingsDir, Assert.Fail, info.Add)!;
        var pref = Prefs(); Assert.Equal("Font A", pref.Get("", _ => true));
        using var files = GameFileSystem.Open(game); var session = new TranslationSession(files, new(files, new()), new());
        session.Discover(); session.Sources.Add(first); session.Sources.Add(second); session.Select("zh#2"); pref.Remember(session, true);
        using (var json = JsonDocument.Parse(File.ReadAllBytes(file)))
        { Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32()); Assert.Equal(second, json.RootElement.GetProperty("language").GetProperty("source").GetString()); }
        Assert.Empty(Directory.GetFiles(settingsDir, "*.tmp"));
        // Reordering the remembered roots changes the IDs but not the selected package.
        var doc = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!; doc["translationSources"] = new System.Text.Json.Nodes.JsonArray(second, first); File.WriteAllText(file, doc.ToJsonString());
        using var next = GameFileSystem.Open(game); var restart = new TranslationSession(next, new(next, new()), new());
        Assert.Equal("zh", Prefs().Restore(restart, null)); Assert.Equal("第二版", restart.Sources.Find("zh")!.DisplayName);
        Assert.Equal("zh#2", Prefs().Restore(restart, "zh#2"));
        File.Delete(Path.Combine(first, "manifest.json")); Directory.Delete(Path.Combine(first, "meta"), true); Directory.Move(second, second + "-away");
        using var absent = GameFileSystem.Open(game); var offline = new TranslationSession(absent, new(absent, new()), new());
        Assert.Null(Prefs().Restore(offline, null)); Assert.Equal(2, offline.Sources.External.Count);
        Assert.True(offline.Discover().Single(l => l.Source == second).Missing); Assert.False(offline.Discover().Single(l => l.Source == first).Missing);
        offline.Select(offline.Sources.Find(first, "zh")!.Language); Prefs().Remember(offline, true);
        Assert.Equal("zh", offline.Package!.Manifest.DisplayName); Assert.Equal(offline.Language, Prefs().Restore(offline, null));
        Assert.Contains(info, s => s.Contains(second, StringComparison.Ordinal));
        var before = File.ReadAllBytes(file); Assert.Null(PlayerFontSettings.ForGame(options with { Hidden = true }, settingsDir, Assert.Fail, Assert.Fail)); Assert.Equal(before, File.ReadAllBytes(file));
    }

    [Fact]
    public void RecentFilesUseTheDataDirectoryAreOrderedAndBoundedAndRemovalNeverDeletesTheGame()
    {
        string root = Scratch(); using var isolate = new IsolateData(root); isolate.Enter(); var store = new RecentGames(Assert.Fail);
        var now = DateTimeOffset.Now;
        for (int n = 0; n < 24; n++) store.Started(Path.Combine(root, "Game" + n), "Title " + n, null, now.AddMinutes(n));
        string g = Path.Combine(root, "Game12"); File.WriteAllText(g, "data"); store.Started(g.ToUpperInvariant(), "Replay", "Translation", now.AddDays(1)); store.Finished(g, "New");
        var list = store.Read(); Assert.Equal(20, list.Length); Assert.Equal(("Replay", "New"), (list[0].Title, list[0].Translation));
        Assert.Equal("Title 23", list[1].Title); Assert.Equal(root, PlayerDataPaths.Root);
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "recent-games.json")));
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
        Assert.True(json.RootElement.GetProperty("games")[0].TryGetProperty("lastPlayed", out _));
        store.Remove(g); Assert.Equal(19, store.Read().Length); Assert.True(File.Exists(g));
    }

    [Fact]
    public void FailedStartupUsesTheActualLogAndOnlyShowsAMessageInInteractiveMode()
    {
        if (!(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) || !Environment.UserInteractive) Assert.Skip("Requires an interactive desktop; no real dialog is displayed.");
        string root = Scratch(), path = Path.Combine(root, "bad.exe"), logPath = Path.Combine(root, "startup.log");
        File.WriteAllBytes(path, new byte[32]); using var writer = File.CreateText(logPath); var log = new PlayerLog(writer);
        List<(string Title, string Body)> messages = []; string[] args = [path, "--console-lang", "en", "--save-dir", Path.Combine(root, "saves"), "--log", logPath];
        Assert.Equal(1, GameApplication.Run(args, log, null, (t, b) => messages.Add((t, b))));
        var message = Assert.Single(messages); Assert.Equal("LiveMaker Player — Cannot open the game", message.Title);
        Assert.StartsWith($"Cannot open this game:\n{path}\n\nReason: ", message.Body, StringComparison.Ordinal); Assert.EndsWith("\n\nLog: " + logPath, message.Body, StringComparison.Ordinal);
        Assert.Equal(1, GameApplication.Run([.. args, "--hidden"], log, null, (_, _) => Assert.Fail("Unexpected modal dialog")));
        GameOpening.Fault(new(path) { ConsoleLanguage = "zh" }, new IOException("first line\nsecond"), logPath, (_, b) => Assert.Contains("原因：first line\n\n详细日志：", b, StringComparison.Ordinal));
    }

    [Fact, System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void ConfiguresEachCommonItemDialogOnAnStaWithoutShowingIt()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows shell COM.");
        string root = Scratch(); Exception? failure = null;
        var thread = new Thread(() => { try { foreach (var p in Enum.GetValues<PathPurpose>()) using (new ShellFileDialog(new(p, true, root, p == PathPurpose.Screenshot ? "frame.png" : null))) { } } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void FolderDialogPurposesHaveSeparateLabelsAndAssetPackMruGuid()
    {
        Assert.Equal((UiText.PathChooseTranslation, UiText.PathLoad), ShellFileDialog.LabelsFor(PathPurpose.Translation));
        Assert.Equal((UiText.AssetsChooseFolder, UiText.PathLoad), ShellFileDialog.LabelsFor(PathPurpose.AssetPack));
        Assert.Equal((UiText.SaveLocChooseFolder, (UiText?)null), ShellFileDialog.LabelsFor(PathPurpose.SaveLocation));
        var assetGuid = (Guid)typeof(ShellFileDialog).GetField("AssetPackClient", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var clients = (Guid[])typeof(ShellFileDialog).GetField("Clients", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Assert.DoesNotContain(assetGuid, clients);
    }

    [Fact]
    public void PathCommandsRunAtTheFrameBoundaryAndOnlyHandoffAfterValidation()
    {
        var root = Scratch(); var game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName; var external = Path.Combine(root, "translation pack", "en");
        File.WriteAllBytes(Path.Combine(game, "ゲームメイン.lsb"), new LsbScript().Write());
        Export(game, external, "External"); using var files = GameFileSystem.Open(game); var source = new VfsScriptSource(files, new()); using var vm = new LmVm(source);
        var catalog = new SystemFontCatalog(); using var fonts = new FontProvider(catalog); var text = new VmTextMeasurer(fonts, new GameMediaCache(files, vm.Expressions.Encoding.GameEncoding));
        using var overlay = new LocalizationOverlay(new(files, source, new()), files, vm, fonts, text, catalog) { PickerLocale = new(false) };
        var port = new DebugCommandQueue { Locale = overlay.PickerLocale };
        ProcessStartInfo? launched = null; bool closed = false;
        var paths = new PlayerPathCommands(overlay, new(root, _ => Assert.Fail("Unexpected screenshot"), _ => { }), p => GameOpening.Open(p, true, s => launched = s, () => closed = true));
        using var session = new DebugSession(vm, port, new()) { Paths = paths };
        DebugReply Run(string s) { var pending = port.Submit(s); session.RunPending(); return pending.GetAwaiter().GetResult(); }
        var add = Run("language add " + CompletionWord.Quote(external, true)); Assert.True(add.Success, add.Text); Assert.Contains("External", add.Text, StringComparison.Ordinal);
        Assert.Contains(external, Run("language sources").Text, StringComparison.Ordinal); Assert.Contains(" — " + external, Run("language list").Text, StringComparison.Ordinal);
        Assert.True(Run("language remove en").Success); Assert.Null(overlay.Language); Assert.Contains("cannot be removed", Run("language remove").Text, StringComparison.Ordinal);
        Assert.False(Run("language add").Success); Assert.False(Run("language next extra").Success); Assert.False(Run("open missing").Success); Assert.False(closed); Assert.Null(launched);
        Assert.True(Run("open " + CompletionWord.Quote(game, true)).Success); Assert.True(closed); Assert.Equal([game, "--debug-console"], launched!.ArgumentList);
        bool confirmed = false;
        File.Delete(Path.Combine(external, "manifest.json")); Directory.Delete(Path.Combine(external, "meta"), true);
        GameApplication.HandleDrop([external, game], overlay, _ => throw new InvalidOperationException(), _ => Assert.Fail("message folder treated as game")); Assert.Equal("en", overlay.Language);
        GameApplication.HandleDrop([game], overlay, _ => { confirmed = true; return false; }, _ => Assert.Fail("declined game was opened")); Assert.True(confirmed);
    }

    [Fact]
    public void PostedF12SavesExactlyOnePngOutsideTheWorkingDirectory()
    {
        var game = Environment.GetEnvironmentVariable("LM_SAMPLE_GAME");
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("LM_GPU_TESTS") != "1" || game is null)
            Assert.Skip("Requires the sample and a hidden Windows GPU window.");
        string root = Scratch(), cwd = Directory.CreateDirectory(Path.Combine(root, "cwd")).FullName, save = Path.Combine(root, "saves"), logPath = Path.Combine(root, "f12.log");
        var before = Environment.CurrentDirectory; Environment.CurrentDirectory = cwd;
        try
        {
            using var log = File.CreateText(logPath);
            var result = GameApplication.Execute(new(game) { Hidden = true, VirtualTime = true, NoAudio = true, Frames = 8, SaveDirectory = save, Log = logPath,
                FrameDriver = f => { if (f.Now == 0) { Assert.True(PostMessageW(f.Window!.Handle, 0x100, 0x7b, 1)); Assert.True(PostMessageW(f.Window.Handle, 0x100, 0x7b, 1 << 30)); Assert.True(PostMessageW(f.Window.Handle, 0x101, 0x7b, 0)); } } }, new(log));
            Assert.Empty(result.Errors); Assert.Empty(Directory.GetFileSystemEntries(cwd));
            var png = Assert.Single(Directory.GetFiles(Path.Combine(save, "screenshots"))); Assert.Matches(@"^shot-\d{8}-\d{6}-\d{3}-\d+\.png$", Path.GetFileName(png));
            Assert.Equal(new byte[] { 137, 80, 78, 71 }, File.ReadAllBytes(png)[..4]);
        }
        finally { Environment.CurrentDirectory = before; }
    }
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint msg, nuint w, nint l);
}
