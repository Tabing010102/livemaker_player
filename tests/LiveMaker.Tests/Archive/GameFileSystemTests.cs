using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Archive;

public sealed class GameFileSystemTests
{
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
        try { Directory.CreateSymbolicLink(dir, temp.File("moved")); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return; } // link privilege is optional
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
