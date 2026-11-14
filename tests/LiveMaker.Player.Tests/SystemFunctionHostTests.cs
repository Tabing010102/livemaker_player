using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Player.Tests;

public sealed class SystemFunctionHostTests
{
    [Fact]
    public void ExtractReadsOverridesAndWildcardsAndWritesOnlyPlayerOwnedPaths()
    {
        var root = Path.Combine(TestArtifacts.DirectoryFor("p6-functions"), Guid.NewGuid().ToString("N"));
        var game = Path.Combine(root, "game"); var save = Path.Combine(root, "save"); Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "one.txt"), "original"); Directory.CreateDirectory(Path.Combine(game, "sound"));
        File.WriteAllBytes(Path.Combine(game, "sound", "one.ogg"), [1]); File.WriteAllBytes(Path.Combine(game, "sound", "two.ogg"), [2]);
        using var files = GameFileSystem.Open(game, saveDirectory: save); files.SetTranslationOverride("one.txt", "translated"u8.ToArray());
        var host = new PlayerSystemHost(files, save, new());
        Assert.True(host.ExtractFile(["one.txt", "sound\\*.ogg"], false, "exports"));
        Assert.Equal("translated", File.ReadAllText(Path.Combine(save, "exports", "one.txt"))); Assert.Equal("original", File.ReadAllText(Path.Combine(game, "one.txt")));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(save, "exports")).Length);
        Assert.False(host.ExtractFile(["one.txt"], true, "exports"));
        Assert.False(host.ExtractFile(["one.txt"], false, game)); Assert.False(host.CopyFile(files, "one.txt", "..\\game\\one.txt"));
        Assert.False(host.OpenUrl("https://example.invalid")); Assert.False(host.Alert("hidden")); Assert.False(host.SetWallPaper("", 0));
        var selected = files.MountSelectedFile(Path.Combine(save, "exports", "one.txt")); Assert.Equal("translated", Encoding.UTF8.GetString(files.ReadAllBytes(selected)));
    }

    [Theory]
    [InlineData((byte)0, false)]
    [InlineData((byte)1, true)]
    public void ProjectInactivePolicyUsesLpbFlag3AndExplicitOverrides(byte flag, bool expected)
    {
        var root = Path.Combine(TestArtifacts.DirectoryFor("p6-functions"), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var encoding = new LmEncoding(); LsbString S(string s) => LsbString.FromText(s, encoding.GameEncoding);
        var project = new LpbProject
        {
            Version = 113, ProjectName = S("focus"), InitialScript = S("main.lsb"), ExitScript = S(""), ProjectDirectory = S(""),
            Width = 640, Height = 480, SecondaryWidth = 640, SecondaryHeight = 480, Flag3 = flag, Flag2 = 0,
            AudioFormats = S(".wav"), InsertDiskPrompt = S(""), ExitPrompt = S("")
        };
        File.WriteAllBytes(Path.Combine(root, "live.lpb"), project.Write([]));
        using var files = GameFileSystem.Open(root);
        var options = new GameOptions(root) { Inactive = "project" };
        Assert.Equal(expected, FocusPolicy.PauseOnInactive(options, files, encoding));
        Assert.True(FocusPolicy.PauseOnInactive(options with { Inactive = "pause" }, files, encoding));
        Assert.False(FocusPolicy.PauseOnInactive(options with { Inactive = "continue" }, files, encoding));
        Assert.False(FocusPolicy.PauseOnInactive(options with { Hidden = true }, files, encoding));
    }

    [Fact]
    public void ProjectInactivePolicyStillReadsLpr()
    {
        var root = Path.Combine(TestArtifacts.DirectoryFor("p6-functions"), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "live.lpr"), "[Setting]\r\nStopOnDeactive=1\r\n");
        using var files = GameFileSystem.Open(root);
        Assert.True(FocusPolicy.PauseOnInactive(new GameOptions(root) { Inactive = "project" }, files, new()));
    }
}
