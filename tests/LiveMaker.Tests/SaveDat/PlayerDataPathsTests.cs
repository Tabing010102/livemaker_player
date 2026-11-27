using LiveMaker.Core.Host;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.SaveDat;

public sealed class PlayerDataPathsTests
{
    private readonly string root = TestArtifacts.DirectoryFor(Path.Combine("data-paths", Guid.NewGuid().ToString("N")));

    [Fact]
    public void PackagedCliSharesThePlayerDirectoryAndTheOverrideTakesPrecedence()
    {
        string tools = Directory.CreateDirectory(Path.Combine(root, "tools")).FullName;
        Assert.Equal(Path.Combine(root, "data"), PlayerDataPaths.PreferredRoot(root, false, null));
        Assert.Equal(Path.Combine(tools, "data"), PlayerDataPaths.PreferredRoot(tools, true, null));
        File.WriteAllText(Path.Combine(root, "LiveMaker.Player.exe"), "");
        Assert.Equal(Path.Combine(root, "data"), PlayerDataPaths.PreferredRoot(tools + Path.DirectorySeparatorChar, true, null));
        Assert.Equal(Path.Combine(tools, "data"), PlayerDataPaths.PreferredRoot(tools, false, null));
        Assert.Equal(root, PlayerDataPaths.PreferredRoot(tools, true, root));
        Assert.Throws<ArgumentException>(() => PlayerDataPaths.PreferredRoot(root, false, "relative"));
    }

    [Fact]
    public void NoLegacyDataCreatesAnEmptyRootAndAnExistingRootIsNeverOverlaid()
    {
        string data = Path.Combine(root, "data"), legacy = Path.Combine(root, "legacy");
        Assert.Equal(data, PlayerDataPaths.Open(data, legacy).Root);
        Assert.Empty(Directory.GetFileSystemEntries(data));
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "settings.json"), "old");
        var again = PlayerDataPaths.Open(data, legacy);
        Assert.Null(again.CopiedFrom); Assert.False(again.Fallback);
        Assert.Empty(Directory.GetFileSystemEntries(data));
    }

    [Fact]
    public void CompetingFirstRunsPublishOneCopyOfOnlyThePersistentFiles()
    {
        string data = Path.Combine(root, "data"), legacy = Path.Combine(root, "legacy");
        string[] selected = ["settings.json", "recent-games.json", "saves/game/save.dat", "saves/game/player-settings.json", "saves/game/screenshots/nested/a.png",
            "saves/game/SaveBackup/File1/save.dat", "saves/game/wallpaper.bmp", "saves/game/export/cache/kept.txt"];
        string[] ignored = ["logs/player.log", "saves/game/cache/fonts-v2.json", "saves/game/save.dat.tmp", "unrelated.txt"];
        foreach (string path in selected.Concat(ignored)) Write(legacy, path, path);
        var attempts = new PlayerDataDirectory[4];
        Parallel.For(0, attempts.Length, i => attempts[i] = PlayerDataPaths.Open(data, legacy));
        var winner = Assert.Single(attempts, location => location.CopiedFrom == legacy);
        List<string> info = [];
        winner.ReportOnce(true, info.Add, Assert.Fail); winner.ReportOnce(true, Assert.Fail, Assert.Fail);
        Assert.Equal($"已从 {legacy} 复制存档和设置。", Assert.Single(info));
        Assert.All(attempts, location => Assert.Equal(data, location.Root));
        foreach (string path in selected.Concat(ignored)) Assert.Equal(path, File.ReadAllText(Path.Combine(legacy, path)));
        foreach (string path in selected) Assert.Equal(path, File.ReadAllText(Path.Combine(data, path)));
        foreach (string path in ignored) Assert.False(File.Exists(Path.Combine(data, path)));
        Write(legacy, "settings.json", "late change");
        Assert.Null(PlayerDataPaths.Open(data, legacy).CopiedFrom); Assert.Equal("settings.json", File.ReadAllText(Path.Combine(data, "settings.json")));
        Assert.Empty(Directory.GetFileSystemEntries(root, "*.tmp"));
    }

    [Fact]
    public void UnreadableSourceIsSkippedAndReportedOnceAlongsideWorkingFiles()
    {
        string data = Path.Combine(root, "data"), legacy = Path.Combine(root, "legacy");
        Write(legacy, "settings.json", "keep");
        Directory.CreateDirectory(Path.Combine(legacy, "recent-games.json")); // Not a readable file, even for an administrator.
        var migrated = PlayerDataPaths.Open(data, legacy);
        Assert.Equal(1, migrated.Skipped); Assert.False(migrated.Fallback);
        List<string> messages = [];
        migrated.ReportOnce(false, messages.Add, messages.Add); migrated.ReportOnce(false, Assert.Fail, Assert.Fail);
        Assert.Equal(2, messages.Count); Assert.Equal($"Copied saves and settings from {legacy}.", messages[0]); Assert.Equal("Skipped 1 file(s) that could not be copied.", messages[1]);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(data, "settings.json"))); Assert.Single(Directory.GetFileSystemEntries(data));
        Assert.Empty(Directory.GetFileSystemEntries(root, "*.tmp"));
    }

    [Fact]
    public void UnusableDestinationFallsBackWithoutReplacingEitherTreeOrLeavingStaging()
    {
        string data = Path.Combine(root, "data"), legacy = Path.Combine(root, "legacy");
        File.WriteAllText(data, "occupied"); Write(legacy, "settings.json", "old");
        var location = PlayerDataPaths.Open(data, legacy);
        Assert.Equal(legacy, location.Root); Assert.True(location.Fallback); Assert.Null(location.CopiedFrom);
        List<string> warnings = [];
        location.ReportOnce(false, Assert.Fail, warnings.Add); location.ReportOnce(false, Assert.Fail, Assert.Fail);
        Assert.Equal($"The Player folder is not writable; using {legacy}.", Assert.Single(warnings));
        Assert.Equal("occupied", File.ReadAllText(data)); Assert.Equal("old", File.ReadAllText(Path.Combine(legacy, "settings.json")));
        Assert.Empty(Directory.GetFileSystemEntries(root, "*.tmp"));
    }

    private static void Write(string directory, string path, string contents)
    {
        string destination = Path.Combine(directory, path);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.WriteAllText(destination, contents);
    }
}
