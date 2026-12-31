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
        Assert.Equal(root, PlayerDataPaths.PreferredRoot(tools, false, root + Path.DirectorySeparatorChar));
        Assert.Throws<ArgumentException>(() => PlayerDataPaths.PreferredRoot(root, false, "relative"));
    }

    [Fact]
    public void NewPreferredRootStartsEmptyEvenWhenTheUserDirectoryHasData()
    {
        string data = Path.Combine(root, "data"), user = Path.Combine(root, "LiveMakerPlayer");
        Write(user, "settings.json", "user");
        Write(user, "recent-games.json", "recent");
        Write(user, "saves/game/save.dat", "save");
        var location = PlayerDataPaths.Open(data, user);
        Assert.Equal(data, location.Root); Assert.False(location.Fallback);
        location.ReportOnce(false, Assert.Fail);
        Assert.Empty(Directory.GetFileSystemEntries(data));
        Assert.Equal("save", File.ReadAllText(Path.Combine(user, "saves/game/save.dat")));
    }

    [Fact]
    public void ExistingPreferredRootKeepsItsFilesAndDoesNotMergeUserData()
    {
        string data = Path.Combine(root, "data"), user = Path.Combine(root, "LiveMakerPlayer");
        Write(data, "settings.json", "preferred");
        Write(user, "settings.json", "user");
        Write(user, "recent-games.json", "recent");
        var location = PlayerDataPaths.Open(data, user);
        Assert.Equal(data, location.Root); Assert.False(location.Fallback);
        Assert.Equal("preferred", File.ReadAllText(Assert.Single(Directory.GetFileSystemEntries(data))));
        Assert.Equal("user", File.ReadAllText(Path.Combine(user, "settings.json")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnwritablePreferredRootFallsBackAndWarnsOnce(bool chinese)
    {
        string data = Path.Combine(root, "data"), user = Path.Combine(root, "LiveMakerPlayer");
        File.WriteAllText(data, "occupied"); Write(user, "settings.json", "user");
        var location = PlayerDataPaths.Open(data, user);
        Assert.Equal(user, location.Root); Assert.True(location.Fallback);
        List<string> warnings = [];
        location.ReportOnce(chinese, warnings.Add); location.ReportOnce(!chinese, Assert.Fail);
        Assert.Equal(chinese ? $"播放器目录不可写，改用 {user}。" : $"The Player folder is not writable; using {user}.", Assert.Single(warnings));
        Assert.Equal("occupied", File.ReadAllText(data)); Assert.Equal("user", File.ReadAllText(Path.Combine(user, "settings.json")));
        Assert.Single(Directory.GetFileSystemEntries(user));
    }

    private static void Write(string directory, string path, string contents)
    {
        string destination = Path.Combine(directory, path);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.WriteAllText(destination, contents);
    }
}
