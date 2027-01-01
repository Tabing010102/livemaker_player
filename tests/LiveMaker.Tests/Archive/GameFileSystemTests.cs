using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Archive;

public sealed class GameFileSystemTests
{
    [Fact]
    public async Task IndependentReadersShareRequestParsingAcrossCacheResets()
    {
        using var temp = new ArchiveTemporaryDirectory();
        using var files = GameFileSystem.Open(temp.Path);
        files.WriteAllBytes("mem:icon.png", [1]);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(reader => Task.Run(() =>
        {
            using var batch = files.BeginReadBatch();
            for (int i = 0; i < 1500; i++)
            {
                string label = $"{reader}-{i}";
                var result = batch.Resolve("mem:icon.gal:" + label)!;
                Assert.Equal("mem:icon.png", result.Path);
                Assert.Equal(label, result.Label);
            }
        }, TestContext.Current.CancellationToken)));
    }

    [Fact]
    public void SharedTranslationPrefixesUseOneListingPerDirectoryAndRefreshAtTheNextFrame()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string game = Directory.CreateDirectory(temp.File("game")).FullName;
        const string parts = @"グラフィック\部品", characters = @"グラフィック\キャラ";
        using (var writer = new VfWriter(Path.Combine(game, "Game.dat")))
        {
            for (int i = 0; i < 40; i++)
            {
                writer.Add($@"{parts}\{i}.gal", [1]);
                writer.Add($@"{characters}\{i}.gal", [2]);
            }
            writer.Write();
        }
        string folder = Directory.CreateDirectory(Path.Combine(game, "translations", "fr", "files", "グラフィック", "部品")).FullName;
        string original = Path.Combine(folder, "override.PNG");
        File.WriteAllBytes(original, [1]);
        using var files = GameFileSystem.Open(game, "fr");
        using var outer = files.BeginReadBatch();
        for (int i = 0; i < 40; i++)
        {
            Assert.Equal(GameFileLayer.Archive, outer.Resolve($@"{parts}\{i}.gal")!.Layer);
            Assert.Equal(GameFileLayer.Archive, outer.Resolve($@"{characters}\{i}.gal")!.Layer);
        }
        Assert.Equal(4, outer.DirectoryCount); // game, files, files/グラフィック and its 部品 child
        string icon = parts + @"\override.gal", first = parts + @"\0.gal";
        var resolved = outer.Resolve(icon)!;
        Assert.Equal(GameFileLayer.Translation, resolved.Layer);
        var expected = files.VersionOf(resolved);
        File.WriteAllBytes(original, [1, 2, 3]);
        Assert.Equal(expected, outer.VersionOf(resolved)); // length and ticks came from the listing
        File.WriteAllBytes(Path.Combine(folder, "0.jpg"), [3]);
        File.WriteAllBytes(Path.Combine(folder, "override.gal"), [4]);
        var inner = files.BeginReadBatch();
        Assert.Equal(GameFileLayer.Translation, inner.Resolve(first)!.Layer);
        Assert.Equal(new byte[] { 4 }, files.ReadAllBytes(inner.Resolve(icon)!));
        Assert.Equal(GameFileLayer.Archive, outer.Resolve(first)!.Layer);
        inner.Dispose();
        File.Delete(Path.Combine(folder, "override.gal"));
        File.Delete(Path.Combine(folder, "0.jpg"));
        using var reused = files.BeginReadBatch();
        inner.Dispose();
        Assert.Throws<ObjectDisposedException>(() => inner.Resolve(first));
        Assert.Throws<ObjectDisposedException>(() => inner.VersionOf(resolved));
        Assert.Equal(GameFileLayer.Archive, reused.Resolve(first)!.Layer);
        Assert.Equal(3L, reused.VersionOf(reused.Resolve(icon)!)!.Value.Length);
        File.Delete(original);
        Assert.Null(files.BeginReadBatch().Resolve(icon));
    }

    [Fact]
    public void WritesAndMountsInvalidateActiveBatchesWithoutDiscardingDirectoriesForMemoryWrites()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string game = Directory.CreateDirectory(temp.File("game")).FullName;
        string save = Path.Combine(game, "saves"), data = Path.Combine(game, "player");
        foreach (var dir in new[] { data, Path.Combine(game, "lmplayer_data") })
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(dir).FullName, "a.txt"), [9]);
        using var files = GameFileSystem.Open(game, saveDirectory: save, dataDirectory: data);
        using var batch = files.BeginReadBatch();
        Assert.Null(batch.Resolve("player/a.txt")); Assert.Null(batch.Resolve("lmplayer_data/a.txt"));
        Assert.Throws<ArgumentException>(() => batch.Resolve("../outside"));
        Assert.Null(batch.Resolve("mem:pic.gal")); Assert.Null(batch.Resolve("save:pic.gal"));
        int listed = batch.DirectoryCount;
        files.WriteAllBytes("mem:pic.png", [1]);
        Assert.Equal(listed, batch.DirectoryCount);
        var old = batch.Resolve("mem:pic.gal")!;
        files.WriteAllBytes("mem:pic.png", [2]);
        Assert.NotEqual(batch.VersionOf(old), batch.VersionOf(batch.Resolve("mem:pic.gal")!));
        var memory = files.CaptureMemory();
        Assert.True(files.RemoveMemoryFile("mem:pic.png")); Assert.Null(batch.Resolve("mem:pic.gal"));
        files.RestoreMemory(memory); Assert.NotNull(batch.Resolve("mem:pic.gal"));
        Assert.Equal(listed, batch.DirectoryCount);
        files.WriteAllBytes("save:pic.png", [1]);
        var saved = batch.Resolve("save:pic.gal")!;
        Assert.True(batch.VersionOf(saved)!.Value.CompareContent);
        files.WriteAllBytes("save:pic.gal", [2, 3]);
        Assert.Equal(2L, batch.VersionOf(batch.Resolve("save:pic.gal")!)!.Value.Length);
        Assert.Null(batch.Resolve("saves/pic.gal"));
        files.MountSaveResources(_ => [4], (_, _) => { });
        Assert.Equal(new byte[] { 4 }, files.ReadAllBytes(batch.Resolve("save:pic.gal")!));
        Assert.Null(batch.Resolve("pic.gal"));
        var pack = Directory.CreateDirectory(temp.File("pack")).FullName;
        File.WriteAllBytes(Path.Combine(pack, "pic.png"), [1]);
        string id = files.MountAssetPack(pack);
        Assert.Equal(GameFileLayer.AssetPack, batch.Resolve("pic.gal")!.Layer);
        File.WriteAllBytes(Path.Combine(pack, "pic.gal"), [2]); files.ReloadAssetPacks();
        Assert.Equal("pic.gal", batch.Resolve("pic.gal")!.Path);
        Assert.True(files.UnmountAssetPack(id)); Assert.Null(batch.Resolve("pic.gal"));
        files.MountAssetPack(pack); files.SetTranslationOverride("pic.gal", [3]);
        Assert.Equal(GameFileLayer.Translation, batch.Resolve("pic.gal")!.Layer);
        files.SetLanguage(null); Assert.Equal(GameFileLayer.AssetPack, batch.Resolve("pic.gal")!.Layer);
        files.ClearAssetPacks(); Assert.Null(batch.Resolve("pic.gal"));
        string selected = files.MountSelectedFile(Path.Combine(pack, "pic.png"));
        Assert.Equal(selected, batch.Resolve(selected)!.PhysicalPath);
    }

    [Fact]
    public void IndexedNestedLinksAndLinkedRootsAreNeverTrustedAfterAnError()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string folder = Directory.CreateDirectory(temp.File(Path.Combine("translations", "fr", "files", "Ui", "Nested"))).FullName;
        File.WriteAllBytes(Path.Combine(folder, "icon.png"), [1]);
        using var files = GameFileSystem.Open(temp.Path, "fr");
        foreach (string target in new[] { folder, files.TranslationFilesDirectory! })
        {
            string moved = temp.File("moved");
            Directory.Move(target, moved);
            CreateLink(target, moved);
            try
            {
                using var batch = files.BeginReadBatch();
                foreach (string name in new[] { "icon", "icon", "sibling", "another" })
                    Assert.StartsWith("Game paths cannot traverse symbolic links: ",
                        Assert.Throws<IOException>(() => batch.Resolve($"Ui/Nested/{name}.gal")).Message, StringComparison.Ordinal);
            }
            finally { Directory.Delete(target); Directory.Move(moved, target); }
        }
    }

    private static void CreateLink(string link, string target)
    {
        try { Directory.CreateSymbolicLink(link, target); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!OperatingSystem.IsWindows()) Assert.Skip("Requires symbolic link privileges.");
            // NTFS junctions exercise the same ReparsePoint checks without developer mode.
            var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /c mklink /J \"%TEST_LINK%\" \"%TEST_TARGET%\"")
                { CreateNoWindow = true, UseShellExecute = false };
            start.Environment["TEST_LINK"] = link; start.Environment["TEST_TARGET"] = target;
            using var process = System.Diagnostics.Process.Start(start)!;
            process.WaitForExit();
            if (process.ExitCode != 0) Assert.Skip("Requires directory link support.");
        }
    }

    [Fact]
    public void AmbiguityOnlyFailsTheRequestedNameIncludingIndexedOverrides()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string folder = Directory.CreateDirectory(temp.File(Path.Combine("translations", "fr", "files"))).FullName;
        File.WriteAllBytes(Path.Combine(folder, "one.png"), [1]);
        string twin = Path.Combine(folder, "ONE.PNG");
        if (File.Exists(twin)) Assert.Skip("Requires a case-sensitive directory.");
        File.WriteAllBytes(twin, [2]); File.WriteAllBytes(Path.Combine(folder, "other.png"), [3]);
        using var files = GameFileSystem.Open(temp.Path, "fr"); using var batch = files.BeginReadBatch();
        Assert.NotNull(batch.Resolve("other.gal"));
        Assert.StartsWith("Ambiguous case-insensitive game path: ", Assert.Throws<IOException>(() => batch.Resolve("one.gal")).Message, StringComparison.Ordinal);
        Assert.Throws<IOException>(() => batch.Resolve("ONE.png"));
    }

    [Fact]
    public void MediaStemsPreserveExactSpellingFallbackPriorityAndFrameDirectoryNames()
    {
        using var temp = new ArchiveTemporaryDirectory();
        string folder = Directory.CreateDirectory(temp.File("Ui")).FullName;
        foreach (string name in new[] { "Icon.JPG", "ICON.PnG", "icon.WeBp", "Film.GIF", "Film.WEBP", "Song.OGG", "Song.WAV" })
            File.WriteAllBytes(Path.Combine(folder, name), [1]);
        foreach (string name in new[] { "Icon.gal.frames", "First.GAL.frames", "Second.frames", "Third.png.frames" })
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(folder, name)).FullName, "frames.json"), "{}");
        var index = new MediaOverrideIndex(temp.Path);
        Assert.True(index.TryResolve("./Ui/icoN.Jpg:tag", MediaCategory.Image, out var exact));
        Assert.Equal(@"Ui\icoN.Jpg", exact.Relative);
        Assert.True(index.TryResolve("ui/icon.gal", MediaCategory.Image, out var image));
        Assert.Equal(@"UI\ICON.png", image.Relative); Assert.False(image.Frames);
        Assert.True(index.TryResolve("ui/song.mid", MediaCategory.Audio, out var audio)); Assert.Equal(@"UI\SONG.wav", audio.Relative);
        Assert.True(index.TryResolve("ui/film.mp4", MediaCategory.Video, out var video)); Assert.Equal(@"UI\FILM.gif", video.Relative);
        foreach (var (stem, spelling) in new[] { ("first", @"UI\FIRST.gal.frames"), ("second", @"UI\SECOND.frames"), ("third", @"Ui\Third.png.frames") })
        {
            Assert.True(index.TryResolve($"ui/{stem}.gal", MediaCategory.Image, out var frames));
            Assert.True(frames.Frames); Assert.Equal(spelling, frames.Relative);
        }
        Assert.False(index.TryResolve("ui/icon.wav", MediaCategory.Audio, out _));
    }

    [Fact]
    public void MacTranslationOverridesResolveDecomposedKana()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Skip("macOS disk spelling");
        using var directory = new ArchiveTemporaryDirectory();
        using var files = GameFileSystem.Open(directory.Path, language: "zh-Hans");
        var folder = Directory.CreateDirectory(Path.Combine(files.TranslationFilesDirectory!, "ク\u3099ラフィック"));
        File.WriteAllBytes(Path.Combine(folder.FullName, "ホ\u3099タン.png"), [42]);

        const string logical = @"グラフィック\ボタン.png";
        Assert.Contains(logical, files.EnumerateResourcePaths());
        for (int frame = 0; frame < 2; frame++)
        {
            var resolved = files.BeginReadBatch().Resolve(logical)!;
            Assert.Equal(GameFileLayer.Translation, resolved.Layer);
            Assert.Equal(logical, resolved.Path);
            Assert.Equal(new byte[] { 42 }, files.ReadAllBytes(resolved));
        }
    }

    [Fact]
    public void PhysicalHintsRecheckLinksAndHigherExtensionCandidatesOnTheNextBuild()
    {
        using var temp = new ArchiveTemporaryDirectory(); string game = Directory.CreateDirectory(temp.File("game")).FullName;
        string dir = Directory.CreateDirectory(Path.Combine(game, "Ui")).FullName; File.WriteAllBytes(Path.Combine(dir, "a.Gal"), [1]);
        using var files = GameFileSystem.Open(game, "fr"); const string requested = "ui/a.gal";
        Assert.Equal(GameFileLayer.Loose, files.BeginReadBatch().Resolve(requested)!.Layer);
        var higher = Directory.CreateDirectory(Path.Combine(files.TranslationFilesDirectory!, "ui")).FullName;
        File.WriteAllBytes(Path.Combine(higher, "a.png"), [2]);
        Assert.Equal(GameFileLayer.Translation, files.BeginReadBatch().Resolve(requested)!.Layer);
        Directory.Delete(higher, true); Assert.Equal(GameFileLayer.Loose, files.BeginReadBatch().Resolve(requested)!.Layer);
        string twin = Path.Combine(dir, "A.GAL");
        if (!File.Exists(twin)) // case-sensitive host or directory
        {
            File.WriteAllBytes(twin, [3]); Assert.Throws<IOException>(() => files.BeginReadBatch().Resolve(requested)); File.Delete(twin);
        }
        Directory.Move(dir, temp.File("moved"));
        CreateLink(dir, temp.File("moved"));
        try
        {
            var batch = files.BeginReadBatch(); Assert.Throws<IOException>(() => batch.Resolve(requested)); Assert.Throws<IOException>(() => batch.Resolve(requested));
            // No physical hint for either name. A failed prefix check must not validate the
            // directory for the next sibling or extension candidate in this build.
            Assert.Throws<IOException>(() => batch.Resolve("ui/other.gal"));
            Assert.Throws<IOException>(() => batch.Resolve("ui/another.gal"));
        }
        finally { Directory.Delete(dir); }
    }

    [Fact]
    public void LayerPriorityAndExtensionFallbackAreAppliedPerLayer()
    {
        using var directory = new ArchiveTemporaryDirectory();
        var game = directory.File("game");
        Directory.CreateDirectory(game);
        using (var writer = new VfWriter(Path.Combine(game, "Game.dat")))
        {
            writer.Add("ui\\名前.GAL", "archive"u8);
            writer.Add("script\\■選択実行.lsb", "script"u8);
            writer.Add("名前.TXT", "names"u8);
            writer.Write();
        }
        using var vfs = GameFileSystem.Open(game, language: "zh-Hans");
        Assert.Equal("archive"u8.ToArray(), vfs.ReadAllBytes(".\\ui/名前.gal"));
        Assert.Equal("names"u8.ToArray(), vfs.ReadAllBytes("名前.txt"));
        Directory.CreateDirectory(Path.Combine(game, "UI"));
        File.WriteAllText(Path.Combine(game, "UI", "名前.jpg"), "loose", Encoding.UTF8);
        Assert.Equal(GameFileLayer.Loose, vfs.Resolve("ui/名前.gal")!.Layer);
        Assert.EndsWith(".jpg", vfs.Resolve("ui/名前.gal")!.Path, StringComparison.Ordinal);
        var translated = Path.Combine(game, "translations", "zh-Hans", "files", "Ui");
        Directory.CreateDirectory(translated);
        File.WriteAllText(Path.Combine(translated, "名前.PNG"), "translated", Encoding.UTF8);
        var resolved = vfs.Resolve("./UI/名前.gal")!;
        Assert.Equal(GameFileLayer.Translation, resolved.Layer);
        Assert.Equal("Ui\\名前.PNG", resolved.Path);
        File.WriteAllText(Path.Combine(translated, "名前.GAL"), "translated-gal", Encoding.UTF8);
        Assert.EndsWith(".GAL", vfs.Resolve("UI/名前.gal")!.Path, StringComparison.Ordinal);
        var script = vfs.Resolve("script/■選択実行.lsc:カウントダウン終了")!;
        Assert.Equal("script\\■選択実行.lsb", script.Path);
        Assert.Equal("カウントダウン終了", script.Label);
        Assert.Equal("script"u8.ToArray(), vfs.ReadAllBytes(".\\script\\■選択実行.LSC:カウントダウン終了"));
    }

    [Fact]
    public void RuntimeOnlyExeAndItsDirectoryUseTheSameCompanionOrder()
    {
        using var directory = new ArchiveTemporaryDirectory();
        var exe = directory.File("novel.exe");
        File.WriteAllBytes(exe, "MZ-runtime"u8.ToArray());
        foreach (var name in new[] { "other.ext", "game.ext", "Novel.ext" })
        {
            using var writer = new VfWriter(directory.File(name));
            writer.Add("which", Encoding.ASCII.GetBytes(name));
            writer.Write();
        }
        foreach (var expected in new[] { "Novel.ext", "game.ext", "other.ext" })
        {
            foreach (var input in new[] { exe, directory.Path })
            {
                using var files = GameFileSystem.Open(input);
                Assert.Equal(expected, Encoding.ASCII.GetString(files.ReadAllBytes("which")));
            }
            File.Delete(directory.File(expected));
        }
        Assert.Throws<InvalidDataException>(() => VfArchive.Open(exe));
    }

    [Fact]
    public void DamagedAttachedArchiveIsNotTreatedAsARuntimeOnlyExe()
    {
        using var directory = new ArchiveTemporaryDirectory();
        using (var writer = new VfWriter(directory.File("game.ext"))) writer.Write();
        var exe = directory.File("novel.exe");
        File.WriteAllBytes(exe, [.. "MZ"u8, 0, 0, 0, 0, .. "lv"u8]);
        Assert.Throws<InvalidDataException>(() => GameFileSystem.Open(exe));
    }

    [Fact]
    public void LooseDirectoryWorksWithoutArchiveAndRefreshesOverrides()
    {
        using var directory = new ArchiveTemporaryDirectory();
        File.WriteAllText(directory.File("a.txt"), "loose", Encoding.UTF8);
        using var vfs = GameFileSystem.Open(directory.Path);
        Assert.Null(vfs.Archive);
        Assert.Equal(GameFileLayer.Loose, vfs.Resolve("./A.TXT")!.Layer);
        Assert.False(vfs.Exists("missing"));
        File.WriteAllText(directory.File("screen.BMP"), "bmp", Encoding.UTF8);
        Assert.Equal("screen.BMP", vfs.Resolve("screen.gal")!.Path);
        using var stream = vfs.OpenRead("a.txt");
        Assert.True(stream.CanRead);
        Assert.False(stream.CanWrite);
    }

    [Fact]
    public void MemoryAndSaveMountsAreIsolatedAndCopyTheirInput()
    {
        using var directory = new ArchiveTemporaryDirectory();
        var game = directory.File("game");
        Directory.CreateDirectory(game);
        var saves = directory.File("player-saves");
        File.WriteAllText(Path.Combine(game, "original.txt"), "original", Encoding.UTF8);
        Directory.CreateDirectory(Path.Combine(game, "lmplayer_data", "cache"));
        File.WriteAllText(Path.Combine(game, "lmplayer_data", "cache", "internal.txt"), "internal", Encoding.UTF8);
        using var vfs = GameFileSystem.Open(game, saveDirectory: saves);
        var bytes = "memory"u8.ToArray();
        vfs.WriteAllBytes("mem:Folder/Picture.gal", bytes);
        bytes[0] = 0;
        Assert.Equal("memory"u8.ToArray(), vfs.ReadAllBytes("MEM:.\\FOLDER/picture.GAL"));
        using (var memory = vfs.OpenRead("mem:folder/picture.gal"))
        {
            Assert.False(memory.CanWrite);
        }
        vfs.WriteAllBytes("save:Slots/Save0.bin", "save"u8);
        vfs.WriteAllBytes("SAVE:slots/save0.BIN", "updated"u8);
        Assert.Equal("updated"u8.ToArray(), vfs.ReadAllBytes("save:SLOTS/SAVE0.bin"));
        Assert.Single(Directory.GetFiles(saves, "*", SearchOption.AllDirectories));
        Assert.False(vfs.Exists("slots/save0.bin"));
        Assert.False(vfs.Exists("lmplayer_data/cache/internal.txt"));
        Assert.DoesNotContain(vfs.EnumerateResourcePaths(), p => p.Contains("lmplayer_data", StringComparison.OrdinalIgnoreCase));
        Assert.False(vfs.Exists("save:original.txt"));
        Assert.Throws<UnauthorizedAccessException>(() => vfs.WriteAllBytes("original.txt", "changed"u8));
        Assert.Equal("original", File.ReadAllText(Path.Combine(game, "original.txt"), Encoding.UTF8));
        Assert.True(vfs.RemoveMemoryFile("mem:folder/picture.gal"));
        Assert.False(vfs.Exists("mem:folder/picture.gal"));
    }

    [Fact]
    public void SaveMountMustBeExplicitAndPathsStayInsideTheirRoot()
    {
        using var directory = new ArchiveTemporaryDirectory();
        using var vfs = GameFileSystem.Open(directory.Path);
        Assert.Throws<InvalidOperationException>(() => vfs.WriteAllBytes("save:a", "a"u8));
        Assert.Throws<ArgumentException>(() => GameFileSystem.Open(directory.Path, saveDirectory: directory.Path));
        string childPath = Path.GetFullPath(directory.File("data"));
        using (var childSave = GameFileSystem.Open(directory.Path, saveDirectory: childPath))
            Assert.Equal(childPath, childSave.SaveDirectory);
        Assert.Throws<ArgumentException>(() => GameFileSystem.Open(directory.Path, saveDirectory: Directory.GetParent(directory.Path)!.FullName));
        Assert.Throws<ArgumentException>(() => vfs.WriteAllBytes("mem:../outside", []));
        Assert.Throws<ArgumentException>(() => vfs.WriteAllBytes("save:../outside", []));
        Assert.Throws<ArgumentException>(() => vfs.ReadAllBytes("../outside"));
        Assert.Throws<ArgumentException>(() => vfs.ReadAllBytes("C:\\outside"));
        Assert.Throws<ArgumentException>(() => vfs.WriteAllBytes("mem:a:label", []));
        Assert.Throws<ArgumentException>(() => GameFileSystem.Open(directory.Path, language: "../../escape"));
        Assert.Equal("a\\c", GamePath.Normalize(".\\.\\a/b/../c"));
        Assert.Equal(new GameReference("mem:a.lsb", "label"), GamePath.ParseReference("MEM:./a.lsc:label"));
    }

    [Fact]
    public void SampleReferenceNormalizesCaseAndSeparatesEventLabel()
    {
        using var vfs = GameFileSystem.Open(TestResources.SampleGameDirectory);
        var names = vfs.Resolve("グラフィック/名前/名前.txt")!;
        Assert.Equal(GameFileLayer.Archive, names.Layer);
        Assert.EndsWith("名前.TXT", names.Path, StringComparison.Ordinal);
        var reference = vfs.Resolve("ノベルシステム\\選択メニュー\\■選択実行.lsc:カウントダウン終了");
        Assert.NotNull(reference);
        Assert.Equal("カウントダウン終了", reference.Label);
        Assert.EndsWith(".lsb", reference.Path, StringComparison.Ordinal);
    }
}
