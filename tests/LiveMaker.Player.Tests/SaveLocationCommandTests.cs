using LiveMaker.Core.Host;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class SaveLocationCommandTests
{
    [Fact]
    public void PlayerAndTraceOptionsAcceptTheThreeSaveModes()
    {
        Assert.Equal(SaveLocationMode.GameData, PlayerCommandLine.Parse(["game", "--save-mode", "game-data"]).SaveMode);
        Assert.Equal(SaveLocationMode.PlayerData, PlayerCommandLine.Parse(["game", "--save-mode", "player-data"]).SaveMode);
        Assert.Equal(SaveLocationMode.GameNative, PlayerCommandLine.Parse(["game", "--save-mode", "game-native"]).SaveMode);
        Assert.Contains("--save-mode", PlayerCommandLine.Help, StringComparison.Ordinal);
    }

    [Fact]
    public void SavedirHelpAndCompletionExposeTheRequiredSubcommands()
    {
        var ui = new ConsoleLocale(false);
        var command = ConsoleHelp.Lookup("savedir", ui);
        Assert.Contains("savedir", command.Usage, StringComparison.Ordinal);
        Assert.Contains("takes effect after restarting Player", command.English, StringComparison.Ordinal);
        Assert.Equal(["edit", "mode", "game"], CompletionWord.At("savedir ", 8).Candidates());
        Assert.Equal(["game-data", "player-data", "game-native"], CompletionWord.At("savedir mode ", 13).Candidates());
        Assert.Equal(["default", "game-data", "player-data", "game-native"], CompletionWord.At("savedir game ", 13).Candidates());
    }

    [Fact]
    public void ControllerPersistsGlobalAndPerGameSelectionsWithoutChangingTheActiveSession()
    {
        string root = TestArtifacts.DirectoryFor("save-location-command/" + Guid.NewGuid().ToString("N"));
        string? old = Environment.GetEnvironmentVariable("LM_DATA_DIR");
        Environment.SetEnvironmentVariable("LM_DATA_DIR", root);
        try
        {
            string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
            var active = SaveLocationResolver.Resolve(game, playerRoot: root,
                dataEnvironmentPresent: false, writable: _ => true);
            var controller = new SaveLocationController(active);
            var ui = new ConsoleLocale(false);
            Assert.Contains("player-data", controller.Execute("mode", "player-data", ui), StringComparison.Ordinal);
            Assert.Equal(active.SaveDirectory, controller.Snapshot().ActiveDirectory);
            Assert.Contains("custom", controller.Execute("game", Path.Combine(game, "custom"), ui), StringComparison.Ordinal);
            Assert.Equal(SaveLocationMode.Custom, controller.Snapshot().GameMode);
            Assert.Contains("after restarting Player", controller.Execute("game", "default", ui), StringComparison.Ordinal);
            Assert.Null(controller.Snapshot().GameMode);
            string settings = File.ReadAllText(Path.Combine(PlayerDataPaths.Root, "settings.json"));
            Assert.Contains("player-data", settings, StringComparison.Ordinal);
        }
        finally { Environment.SetEnvironmentVariable("LM_DATA_DIR", old); }
    }

    [Fact]
    public void CommandLineOverrideStillPersistsTheNextLaunchPreference()
    {
        string root = TestArtifacts.DirectoryFor("save-location-command-cli/" + Guid.NewGuid().ToString("N"));
        string? old = Environment.GetEnvironmentVariable("LM_DATA_DIR");
        Environment.SetEnvironmentVariable("LM_DATA_DIR", root);
        try
        {
            string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
            var active = SaveLocationResolver.Resolve(game, commandLineMode: SaveLocationMode.GameNative, playerRoot: root,
                dataEnvironmentPresent: false, writable: _ => true);
            var controller = new SaveLocationController(active);
            var reply = controller.Execute("mode", "player-data", new ConsoleLocale(false));
            Assert.Contains("after restarting Player", reply, StringComparison.Ordinal);
            Assert.Contains("--save-dir", reply, StringComparison.Ordinal);
            Assert.Contains("player-data", File.ReadAllText(Path.Combine(PlayerDataPaths.Root, "settings.json")), StringComparison.Ordinal);
        }
        finally { Environment.SetEnvironmentVariable("LM_DATA_DIR", old); }
    }
}
