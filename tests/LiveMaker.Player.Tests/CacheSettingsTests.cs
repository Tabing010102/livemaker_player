using System.Globalization;
using System.Text.Json.Nodes;
using LiveMaker.Media;
using LiveMaker.Media.Audio;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Tests;

[Collection("Player paths")]
public sealed class CacheSettingsTests
{
    private const long MiB = CacheBudgets.MiB;

    [Theory]
    [InlineData(32, 16, 8)] [InlineData(64, 32, 8)] [InlineData(128, 64, 16)] [InlineData(256, 128, 32)] [InlineData(512, 256, 64)]
    public void EveryTierMapsToFourExactBudgets(int tier, int pcm, int glyphs)
    {
        var options = PlayerCommandLine.Parse(["game", "--cache-preset", tier.ToString(CultureInfo.InvariantCulture)]);
        var s = PerformanceSettingsTests.Load(PerformanceSettingsTests.Scratch(), options);
        Assert.Equal((tier * MiB, tier * MiB, pcm * MiB, glyphs * MiB), (s.Budgets.Image, options.TextureBudgetBytes, s.Budgets.Audio, options.FontAtlasBudgetBytes));
        Assert.Equal(tier, s.Budgets.Tier); Assert.Null((s.Budgets with { Atlas = s.Budgets.Atlas + 1 }).Tier);
        Assert.Equal((GameMediaCache.DefaultBudgetBytes, TextureCache.DefaultBudgetBytes, MixerAudioHost.DefaultBudgetBytes, 16 * MiB),
            (CacheBudgets.Default.Image, CacheBudgets.Default.Texture, CacheBudgets.Default.Audio, CacheBudgets.Default.Atlas));
    }

    [Fact]
    public void PresetNeverMasksAnIndividualArgumentOrLeaksIntoTheSavedDocument()
    {
        var root = PerformanceSettingsTests.Scratch(); string path = Path.Combine(root, "settings.json");
        File.WriteAllText(path, """{"version":1,"cache":{"imageMb":256,"textureMb":256,"audioMb":128,"atlasMb":32,"idleSeconds":45,"future":42}}""");
        var old = PerformanceSettingsTests.Load(root); Assert.Equal((256, 45), (old.Budgets.Tier, old.IdleSeconds.Value));
        string[] preset = ["--cache-preset", "32", "--cache-idle-seconds", "0"], single = ["--texture-cache-mb", "192"];
        foreach (var args in new string[][] { ["game", .. preset, .. single], ["game", .. single, .. preset] })
        {
            var o = PlayerCommandLine.Parse(args); var s = PerformanceSettingsTests.Load(root, o);
            Assert.Equal(new(32 * MiB, 192 * MiB, 16 * MiB, 8 * MiB), s.Budgets); Assert.Equal(192 * MiB, o.TextureBudgetBytes);
            Assert.Contains("Evict when idle: off (command line)", s.Describe(new(false), 1, false), StringComparison.Ordinal);
            s.Minimized.Set(true); s.SaveGlobal(); var cache = JsonNode.Parse(File.ReadAllText(path))!["cache"]!;
            Assert.Equal(45, (int)cache["idleSeconds"]!); Assert.Equal(256, (int)cache["textureMb"]!); Assert.Equal(42, (int)cache["future"]!);
        }
        old.IdleSeconds.Set(30); old.SaveGlobal(); Assert.Null(JsonNode.Parse(File.ReadAllText(path))!["cache"]!["idleSeconds"]);
        Assert.Throws<ArgumentException>(() => PlayerCommandLine.Parse(["game", "--cache-preset", "96"]));
        Assert.Throws<ArgumentException>(() => PlayerCommandLine.Parse(["game", "--cache-idle-seconds", "4"]));
    }

    [Theory]
    [InlineData("0", 0)] [InlineData("5", 5)] [InlineData("3600", 3600)] [InlineData("-1", null)] [InlineData("4", null)] [InlineData("3601", null)] [InlineData("\"60\"", null)] [InlineData("null", null)]
    public void IdleSecondsValidatesJustItsOwnField(string json, int? valid)
    {
        var root = PerformanceSettingsTests.Scratch(); File.WriteAllText(Path.Combine(root, "settings.json"), "{\"version\":1,\"cache\":{\"audioMb\":7,\"idleSeconds\":" + json + "}}");
        List<string> info = []; var s = PerformanceSettingsTests.Load(root, info: info.Add);
        Assert.Equal(valid ?? 30, s.IdleSeconds.Value); Assert.Equal(7 * MiB, s.Audio.Value);
        if (valid.HasValue) Assert.Empty(info); else Assert.Contains("idleSeconds", Assert.Single(info), StringComparison.Ordinal);
        s.SaveGlobal(); Assert.Equal(valid, (int?)JsonNode.Parse(File.ReadAllText(s.GlobalPath))!["cache"]!["idleSeconds"]);
    }

    [Fact]
    public void DraftSelectsMatchingTiersAndCommitsOnlyValidatedEquivalentCommands()
    {
        var draft = new CacheDialogModel(new(CacheBudgets.Default, 45)); draft.Select(32);
        Assert.Equal(["32", "32", "16", "8", "45"], draft.Values);
        Assert.Equal(32, draft.Tier); draft.Values[0] = "192"; draft.Select(null); Assert.Null(draft.Tier); Assert.Equal("192", draft.Values[0]);
        draft.Values[0] = "5000"; Assert.False(draft.Prepare(out var none, out int row)); Assert.Empty(none); Assert.Equal(0, row);
        draft.Values[0] = ""; Assert.False(draft.Prepare(out _, out row)); Assert.Equal(0, row);
        draft.Restore(); Assert.Equal(128, draft.Tier); Assert.False(draft.Never); Assert.Equal("30", draft.Values[4]);
        Assert.True(draft.Prepare(out var commands, out _)); Assert.Equal(["cache 128", "cache idle 30"], commands);
        draft.Values[0] = "192"; draft.Values[3] = "0"; draft.Values[4] = "4"; Assert.False(draft.Prepare(out _, out row)); Assert.Equal(4, row);
        draft.Never = true; Assert.True(draft.Prepare(out commands, out _)); Assert.Equal(["cache image 192", "cache atlas 0", "cache idle off"], commands);
        Assert.Equal("4", draft.Values[4]); draft.Never = false; draft.Values[4] = "45"; Assert.True(draft.Prepare(out commands, out _)); Assert.Equal(2, commands.Length);
    }
}
