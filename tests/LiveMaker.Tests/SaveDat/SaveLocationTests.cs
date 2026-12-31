using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Host;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.SaveDat;

public sealed class SaveLocationTests
{
    private readonly string root = TestArtifacts.DirectoryFor("save-locations/" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void ThreeModesUseTheSpecifiedLayout()
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        var gameData = SaveLocationResolver.Resolve(game, playerRoot: root, dataEnvironmentPresent: false, writable: _ => true);
        Assert.Equal(SaveLocationMode.GameData, gameData.Mode);
        Assert.Equal(Path.Combine(game, "lmplayer_data"), gameData.DataDirectory);
        Assert.Equal(Path.Combine(game, "lmplayer_data", "save"), gameData.SaveDirectory);
        Assert.Equal(gameData.SaveDirectory, gameData.ResourceSaveDirectory);

        var playerData = SaveLocationResolver.Resolve(game, commandLineMode: SaveLocationMode.PlayerData, playerRoot: root,
            dataEnvironmentPresent: false, writable: _ => true);
        Assert.Equal(VmSaveStore.DefaultDirectory(game, Path.GetFullPath(root)), playerData.DataDirectory, ignoreCase: true);
        Assert.Equal(playerData.DataDirectory, playerData.SaveFilePath[..^"save.dat".Length].TrimEnd(Path.DirectorySeparatorChar), ignoreCase: true);

        var native = SaveLocationResolver.Resolve(game, commandLineMode: SaveLocationMode.GameNative, playerRoot: root,
            dataEnvironmentPresent: false, writable: _ => true);
        Assert.Equal(game, native.SaveDirectory);
        Assert.Equal(Path.Combine(game, "save.dat"), native.SaveFilePath);
        Assert.Equal(Path.Combine(game, "lmplayer_data"), native.DataDirectory);
        Assert.Equal(Path.Combine(native.DataDirectory, "save.dat.orig.bak"), native.OriginalBackupPath);
    }

    [Fact]
    public void CommandLineAndEnvironmentIsolationWinOverSavedPreferences()
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string settingsRoot = Directory.CreateDirectory(Path.Combine(root, "player")).FullName;
        new SaveLocationPreferences(SaveLocationMode.GameNative,
            new Dictionary<string, SaveLocationOverride>(StringComparer.OrdinalIgnoreCase)
            { [SaveLocationResolver.NormalizeGameDirectory(game)] = new(SaveLocationMode.GameData) }).Save(settingsRoot);

        var saved = SaveLocationResolver.Resolve(game, playerRoot: settingsRoot, dataEnvironmentPresent: false, writable: _ => true);
        Assert.Equal(SaveLocationMode.GameData, saved.Mode);
        var environment = SaveLocationResolver.Resolve(game, playerRoot: settingsRoot, dataEnvironmentPresent: true, writable: _ => true);
        Assert.Equal(SaveLocationMode.PlayerData, environment.Mode);
        var cli = SaveLocationResolver.Resolve(game, commandLineMode: SaveLocationMode.GameNative, playerRoot: settingsRoot,
            dataEnvironmentPresent: true, writable: _ => true);
        Assert.Equal(SaveLocationMode.GameNative, cli.Mode);
        Assert.True(cli.CommandLineOverride);
    }

    [Fact]
    public void NativeSaveCreatesOneOriginalBackupAndKeepsItOnLaterWrites()
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        var location = SaveLocationResolver.Resolve(game, commandLineMode: SaveLocationMode.GameNative, playerRoot: root,
            dataEnvironmentPresent: false, writable: _ => true);
        var original = new SaveDatFile { Encoding = new LmEncoding().GameEncoding };
        original.Write(location.SaveFilePath);
        byte[] originalBytes = File.ReadAllBytes(location.SaveFilePath);
        var store = new VmSaveStore(new LmEncoding(), location.DataDirectory, game, saveFilePath: location.SaveFilePath,
            originalBackupPath: location.OriginalBackupPath);
        store.Flush();
        Assert.Equal(originalBytes, File.ReadAllBytes(location.OriginalBackupPath!));
        File.WriteAllText(location.OriginalBackupPath!, "keep");
        store.Flush();
        Assert.Equal("keep", File.ReadAllText(location.OriginalBackupPath!));
    }

    [Fact]
    public void SaveLocationSettingsPreserveUnknownFields()
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string settings = Path.Combine(root, "settings.json");
        File.WriteAllText(settings, """{"version":1,"future":{"value":7},"saveLocation":{"futureFlag":true}}""");
        new SaveLocationPreferences(SaveLocationMode.PlayerData,
            new Dictionary<string, SaveLocationOverride>(StringComparer.OrdinalIgnoreCase)
            { [SaveLocationResolver.NormalizeGameDirectory(game)] = new(SaveLocationMode.Custom, Path.Combine(root, "custom")) }).Save(root);
        var json = JsonNode.Parse(File.ReadAllText(settings))!.AsObject();
        Assert.Equal(1, (int)json["version"]!);
        Assert.Equal(7, (int)json["future"]!["value"]!);
        Assert.True((bool)json["saveLocation"]!["futureFlag"]!);
        Assert.Equal("player-data", (string)json["saveLocation"]!["defaultMode"]!);
        Assert.Equal("custom", (string)json["saveLocation"]!["games"]![SaveLocationResolver.NormalizeGameDirectory(game)]!["mode"]!);
        Assert.Equal(SaveLocationMode.Custom, SaveLocationPreferences.Load(root).ForGame(game)?.Mode);
    }

    [Fact]
    public void UnwritableTargetFallsBackToLocalApplicationDataAndReportsTheReason()
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string local = Directory.CreateDirectory(Path.Combine(root, "local")).FullName;
        List<string> warnings = [];
        var location = SaveLocationResolver.Resolve(game, commandLineMode: SaveLocationMode.GameData, playerRoot: root,
            localAppData: local, writable: path => !path.Equals(game, StringComparison.OrdinalIgnoreCase), warn: warnings.Add);
        Assert.True(location.IsFallback);
        Assert.Equal(SaveLocationMode.PlayerData, location.Mode);
        Assert.Equal(VmSaveStore.DefaultDirectory(game, Path.Combine(local, "LiveMakerPlayer")), location.DataDirectory, ignoreCase: true);
        Assert.Equal(SaveLocationMode.GameData, location.ConfiguredMode);
        Assert.NotNull(location.FallbackReason);
        Assert.Contains(location.SaveDirectory, Assert.Single(warnings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"saveLocation":{"defaultMode":"game-native"}}""")]
    [InlineData("""{"version":2,"saveLocation":{"defaultMode":"game-native"}}""")]
    [InlineData("""{"version":1.0}""")]
    [InlineData("""{"version":true}""")]
    [InlineData("""{"version":2,"version":1}""")]
    public void InvalidGlobalSettingsAreNeverReplacedBySaveLocationEdits(string original)
    {
        string path = GlobalSettingsStore.PathFor(root);
        File.WriteAllText(path, original);
        Assert.ThrowsAny<JsonException>(() => GlobalSettingsStore.Read(root));
        Assert.Same(SaveLocationPreferences.Empty, SaveLocationPreferences.Load(root));
        Assert.Throws<InvalidDataException>(() => SaveLocationPreferences.Empty.Save(root));
        Assert.Equal(original, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }

    [Fact]
    public void GlobalSettingsSerializeConcurrentEditsAndSkipUnchangedDocuments()
    {
        string path = GlobalSettingsStore.PathFor(root);
        Assert.Empty(GlobalSettingsStore.Read(root));
        Assert.False(GlobalSettingsStore.Update(root, doc => doc.Remove("absent"), skipUnchanged: true));
        Assert.False(File.Exists(path));
        SaveLocationPreferences.Empty.Save(root);
        Assert.Equal(1, (int)GlobalSettingsStore.Read(root)["version"]!);
        Parallel.For(0, 12, _ => GlobalSettingsStore.Update(root, doc =>
        {
            doc["version"] = 2;
            doc["counter"] = ((int?)doc["counter"] ?? 0) + 1;
        }));
        using var json = JsonDocument.Parse(File.ReadAllBytes(path));
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(12, json.RootElement.GetProperty("counter").GetInt32());
        Assert.False(GlobalSettingsStore.Update(root, doc => doc["counter"] = 12, skipUnchanged: true));
        Assert.False(GlobalSettingsStore.Update(root, doc => doc.Remove("version"), skipUnchanged: true));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GameDataIgnoresCentralFilesAndImportsOnlyTheOriginalGameSave(bool useFallbackRoot)
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string local = Path.Combine(root, "local");
        string central = VmSaveStore.DefaultDirectory(game, useFallbackRoot ? Path.Combine(local, "LiveMakerPlayer") : root);
        Directory.CreateDirectory(central);
        File.WriteAllText(Path.Combine(central, "save.dat"), "central");
        File.WriteAllText(Path.Combine(central, "player-settings.json"), "settings");
        string originalPath = Path.Combine(game, "save.dat");
        var original = new SaveDatFile();
        original.Entries.Add(new() { Name = "save:screen.gal", Data = [1, 2, 3] });
        original.Write(originalPath);
        byte[] bytes = File.ReadAllBytes(originalPath);

        var location = SaveLocationResolver.Resolve(game, playerRoot: root, localAppData: local, dataEnvironmentPresent: false);
        Assert.Equal(SaveLocationMode.GameData, location.Mode);
        Assert.False(File.Exists(location.SaveFilePath));
        Assert.False(File.Exists(Path.Combine(location.DataDirectory, "player-settings.json")));
        var fresh = new VmSaveStore(new(), location.DataDirectory, game, importLegacy: false, saveFilePath: location.SaveFilePath);
        Assert.Empty(fresh.File.Entries);
        var store = new VmSaveStore(new(), location.DataDirectory, game, saveFilePath: location.SaveFilePath);
        Assert.Equal("save:screen.gal", Assert.Single(store.File.Entries).Name);
        store.Flush();
        Assert.True(File.Exists(location.SaveFilePath));
        Assert.Equal(bytes, File.ReadAllBytes(originalPath));
        Assert.Equal("central", File.ReadAllText(Path.Combine(central, "save.dat")));
        Assert.Equal("settings", File.ReadAllText(Path.Combine(central, "player-settings.json")));
    }
}
