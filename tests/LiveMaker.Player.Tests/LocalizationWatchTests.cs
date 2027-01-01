using LiveMaker.Core.Archive;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Media.Text;
using LiveMaker.Player.Overlay;

namespace LiveMaker.Player.Tests;

public sealed class LocalizationWatchTests : IDisposable
{
    private readonly string root = TestArtifacts.DirectoryFor("l10n-watch/" + Guid.NewGuid().ToString("N"));
    private readonly string language;
    private readonly GameFileSystem files;
    private readonly TranslationSession session;
    private readonly LmVm vm;
    private readonly SystemFontCatalog catalog = new();
    private readonly FontProvider fonts;
    private readonly VmTextMeasurer text;

    public LocalizationWatchTests()
    {
        string translations = Path.Combine(root, "translations");
        language = Path.Combine(translations, "fr");
        Manifest("First");
        files = GameFileSystem.Open(Directory.CreateDirectory(Path.Combine(root, "game")).FullName, translationsDirectory: translations);
        var scripts = new VfsScriptSource(files, new());
        session = new(files, scripts, new()); session.Select("fr");
        vm = new(scripts) { Files = files };
        fonts = new(catalog); text = new(fonts, new GameMediaCache(files, LmEncoding.Cp932));
    }

    private void Manifest(string name) => LocalizationJson.Write(Path.Combine(language, "manifest.json"),
        new TranslationManifest { Language = "fr", DisplayName = name }, LocalizationJson.Context.TranslationManifest);

    public void Dispose()
    {
        vm.Dispose(); fonts.Dispose(); files.Dispose();
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void DefaultPollSeesAddsRenamesSameLengthEditsDeletesAndReturningLanguageImmediately()
    {
        using var overlay = new LocalizationOverlay(session, files, vm, fonts, text, catalog);
        Assert.Equal(0, overlay.WatcherCount);
        void Tick(int ms) => overlay.Update(LocalizationOverlay.EmptyInput, ms);
        Tick(0);
        var folder = Directory.CreateDirectory(Path.Combine(language, "files", "ui")).FullName;
        File.WriteAllText(Path.Combine(folder, "import-REPORT.JSON"), "ignored");
        Tick(1000); Assert.Empty(overlay.Changes);
        string first = Path.Combine(folder, "one.txt"), second = Path.Combine(folder, "two.txt");
        File.WriteAllText(first, "A");
        Tick(1999); Assert.Empty(overlay.Changes);
        Tick(2000); Assert.Single(overlay.Changes);
        File.Move(first, second);
        Tick(3000); Assert.Equal(2, overlay.Changes.Count);
        var stamp = File.GetLastWriteTimeUtc(second);
        File.WriteAllText(second, "B"); File.SetLastWriteTimeUtc(second, stamp.AddSeconds(10));
        Tick(4000); Assert.Equal(3, overlay.Changes.Count);
        File.Delete(second);
        Tick(5000); Assert.Equal(4, overlay.Changes.Count);
        string away = Path.Combine(root, "away");
        Directory.Move(language, away);
        Tick(6000); Assert.Equal(4, overlay.Changes.Count); Assert.True(Assert.Single(overlay.Languages).Missing);
        Directory.Move(away, language);
        Tick(7000); Assert.Equal(5, overlay.Changes.Count); Assert.False(Assert.Single(overlay.Languages).Missing);
        Assert.Empty(overlay.Warnings);
    }

    [Fact]
    public void SignatureIsIndependentOfEnumerationOrderAndIncludesEachMountPath()
    {
        string pack = Directory.CreateDirectory(Path.Combine(root, "pack")).FullName;
        File.Copy(Path.Combine(language, "manifest.json"), Path.Combine(pack, "manifest.json"));
        var a = new LocalizationRoots(null, [language, pack]);
        var b = new LocalizationRoots(null, [pack, language]);
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(a.Signature(token), b.Signature(token));
        Assert.NotEqual(new LocalizationRoots(null, [language]).Signature(token), new LocalizationRoots(null, [pack]).Signature(token));
    }

    [Fact]
    public void RealtimeWatchDebouncesAndTracksLanguageAndPackLifetimesEvenWhilePaused()
    {
        string pack = Directory.CreateDirectory(Path.Combine(root, "pack")).FullName;
        File.WriteAllText(Path.Combine(pack, "assets.json"), "{\"version\":1}");
        files.MountAssetPack(pack);
        using var overlay = new LocalizationOverlay(session, files, vm, fonts, text, catalog, synchronousPoll: false);
        Assert.Equal(2, overlay.WatcherCount);
        File.WriteAllText(Path.Combine(language, "manifest.json"), "{");
        overlay.Update(LocalizationOverlay.EmptyInput, 0);
        Manifest("Second version");
        Until(overlay, () => session.Package?.Manifest.DisplayName == "Second version");
        Assert.Single(overlay.Changes); Assert.Empty(overlay.Warnings); Assert.Equal(2, overlay.WatcherCount);

        overlay.Perform("language", "original");
        Assert.Equal(1, overlay.WatcherCount);
        string nested = Directory.CreateDirectory(Path.Combine(pack, "ui")).FullName;
        File.WriteAllBytes(Path.Combine(nested, "icon.webp"), [1]);
        Until(overlay, () => overlay.Changes.Count == 3);
        Assert.Equal(GameFileLayer.AssetPack, files.Resolve("ui/icon.gal")!.Layer);
        files.ClearAssetPacks(); overlay.Update(LocalizationOverlay.EmptyInput, 0);
        Assert.Equal(0, overlay.WatcherCount);
        overlay.Perform("language", "fr"); Assert.Equal(1, overlay.WatcherCount);
        overlay.Dispose(); Assert.Equal(0, overlay.WatcherCount);
        Assert.Empty(overlay.Warnings);
    }

    [Fact]
    public void RealtimeReloadKeepsTheLastGoodLanguageAndObservesTheNextEditAfterAnError()
    {
        using var overlay = new LocalizationOverlay(session, files, vm, fonts, text, catalog, diagnostic: _ => { }, synchronousPoll: false);
        File.WriteAllText(Path.Combine(language, "manifest.json"), "{");
        Until(overlay, () => overlay.Warnings.Count > 0);
        Assert.Equal("First", session.Package!.Manifest.DisplayName);
        Assert.Empty(overlay.Changes); Assert.Equal(1, overlay.WatcherCount);
        Manifest("Repaired");
        Until(overlay, () => session.Package?.Manifest.DisplayName == "Repaired");
        Assert.Single(overlay.Changes);
    }

    [Fact]
    public void MissingPackUsesBackgroundPollingAndRegainsItsWatcherOnReturn()
    {
        string pack = Directory.CreateDirectory(Path.Combine(root, "pack")).FullName;
        File.WriteAllBytes(Path.Combine(pack, "icon.png"), [1]);
        files.MountAssetPack(pack);
        string offline = Path.Combine(root, "offline"); Directory.Move(pack, offline);
        using var overlay = new LocalizationOverlay(session, files, vm, fonts, text, catalog, synchronousPoll: false);
        Assert.Equal(1, overlay.WatcherCount);
        Directory.Move(offline, pack);
        Until(overlay, () => overlay.WatcherCount == 2);
        Assert.Single(overlay.Changes); Assert.Empty(overlay.Warnings);
    }

    private static void Until(LocalizationOverlay overlay, Func<bool> done)
    {
        // A fixed playback clock rules out the virtual-time poll. The normal fallback is 10s.
        Assert.True(SpinWait.SpinUntil(() =>
        {
            overlay.Update(LocalizationOverlay.EmptyInput, 0);
            return done();
        }, TimeSpan.FromSeconds(6)), string.Join('\n', overlay.Warnings));
    }
}
