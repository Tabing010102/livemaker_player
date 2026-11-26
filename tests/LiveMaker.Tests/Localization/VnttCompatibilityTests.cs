using System.Text;
using System.Text.Json;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;

namespace LiveMaker.Tests.Localization;

public sealed class VnttCompatibilityTests
{
    [Fact]
    public void JsonMatchesTheReadAndStringEnumerationContractOfVNTextPatch()
    {
        List<VnttEntry> entries = [new() { Name = "勇者", Message = "中文\n台词" },
            new() { Names = ["甲", "乙"], Message = "多人" }, new() { Message = "选项一\\n选项二" }];
        AssertCompatible(entries);
        var json = JsonSerializer.SerializeToUtf8Bytes(entries, LocalizationJson.Context.ListVnttEntry);
        Assert.False(json.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }));
        var text = Encoding.UTF8.GetString(json);
        Assert.Contains("\n  {\n    \"name\": \"勇者\"", text, StringComparison.Ordinal);
        Assert.Contains("中文", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u4", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ExportedVariableNamesAreBomFreeVnttMessagesOnly()
    {
        using var tmp = new LocalizationTemporaryDirectory(); var game = Path.Combine(tmp.Path, "game"); Directory.CreateDirectory(game);
        var script = VariableNameCatalogTests.Script(); VariableNameCatalogTests.Declare(script, "得点", 2);
        File.WriteAllBytes(Path.Combine(game, "main.lsb"), script.Write()); var dir = Path.Combine(tmp.Path, "zh");
        LocalizationWorkspace.Export(new DirectorySurveyFileSource(game), LocalizationFixtures.Encoding, dir, new() { Language = "zh", DisplayName = "中文" });
        string translations = Path.Combine(dir, "translate");
        var paths = Directory.GetFiles(translations, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["literals.json", "scripts/main.lsb.json", "variables.json"], paths.Select(p => Path.GetRelativePath(translations, p).Replace('\\', '/')));
        foreach (string path in paths) AssertCompatible(LocalizationJson.Read(path, LocalizationJson.Context.ListVnttEntry));
        var bytes = File.ReadAllBytes(Path.Combine(translations, "variables.json")); Assert.Equal((byte)'[', bytes[0]);
        using var json = JsonDocument.Parse(bytes); var entry = Assert.Single(json.RootElement.EnumerateArray());
        var message = Assert.Single(entry.EnumerateObject()); Assert.Equal("message", message.Name); Assert.Equal("得点", message.Value.GetString());
        AssertCompatible(TranslationPackage.Load(dir).Variables!.Entries);
    }

    // Independent schema and enumeration check against JsonScript.cs lines 13-37 and 83-105.
    // Name takes precedence over Names there; our exporter never emits both.
    internal static void AssertCompatible(List<VnttEntry> entries)
    {
        using var json = JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(entries, LocalizationJson.Context.ListVnttEntry));
        Assert.Equal(JsonValueKind.Array, json.RootElement.ValueKind);
        var actual = new List<(string Type, string Text)>();
        foreach (var item in json.RootElement.EnumerateArray())
        {
            Assert.Equal(JsonValueKind.Object, item.ValueKind);
            Assert.All(item.EnumerateObject(), p => Assert.Contains(p.Name, new[] { "name", "names", "message" }));
            Assert.Equal(JsonValueKind.String, item.GetProperty("message").ValueKind);
            if (item.TryGetProperty("name", out var name))
            {
                Assert.False(item.TryGetProperty("names", out _));
                Assert.Equal(JsonValueKind.String, name.ValueKind);
                Assert.False(string.IsNullOrEmpty(name.GetString()));
                actual.Add(("CharacterName", name.GetString()!));
            }
            else if (item.TryGetProperty("names", out var names))
            {
                Assert.Equal(JsonValueKind.Array, names.ValueKind);
                Assert.True(names.GetArrayLength() > 1);
                foreach (var n in names.EnumerateArray())
                {
                    Assert.Equal(JsonValueKind.String, n.ValueKind);
                    actual.Add(("CharacterName", n.GetString()!));
                }
            }
            actual.Add(("Message", item.GetProperty("message").GetString()!));
        }
        var expected = entries.SelectMany(e => (e.Name is { } name ? new[] { name } : e.Names?.ToArray() ?? [])
            .Select(n => ("CharacterName", n)).Append(("Message", e.Message))).ToArray();
        Assert.Equal(expected, actual);
    }
}
