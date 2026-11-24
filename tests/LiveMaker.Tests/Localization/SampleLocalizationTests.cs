using System.Text.Json;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsb.Survey;
using LiveMaker.Core.Localization;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Localization;

public sealed class SampleLocalizationTests
{
    [Fact]
    public void SampleExportsAllPagesAndNamesAndIdentityRoundTripsEveryScript()
    {
        using var source = GameSurveyFileSource.Open(TestResources.SampleGameDirectory, LocalizationFixtures.Encoding);
        var names = NameTable.Load(source, LocalizationFixtures.Encoding);
        Assert.NotNull(names);
        Assert.Equal(91, names.Count);
        var report = new LocalizationReport();
        var mappings = new NameTranslationMap();
        var accepted = 0;
        foreach (var file in source.Files.Where(f => f.Name.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase)))
        {
            using var input = source.OpenRead(file.Name);
            using var buffer = new MemoryStream();
            input.CopyTo(buffer);
            var bytes = buffer.ToArray();
            var script = LsbScript.Read(bytes, LocalizationFixtures.Encoding);
            var catalog = ScriptLocalization.Export(script, file.Name, names, report);
            VnttCompatibilityTests.AssertCompatible(catalog.Entries);
            // JSON serialization is part of the identity path, not only an in-memory short circuit.
            var json = JsonSerializer.SerializeToUtf8Bytes(catalog.Entries, LocalizationJson.Context.ListVnttEntry);
            var loaded = JsonSerializer.Deserialize(json, LocalizationJson.Context.ListVnttEntry)!;
            var result = ScriptLocalization.Apply(script, file.Name, catalog with { Entries = loaded }, mappings);
            Assert.Empty(result.Diagnostics);
            Assert.Equal(0, result.Rejected);
            Assert.Equal(0, result.Changed);
            accepted += result.Accepted;
            Assert.Equal(bytes, script.Write());
            var extended = script.Write(LsbFileFormat.Utf8);
            var restored = LsbScript.Read(extended, LocalizationFixtures.Encoding);
            Assert.Equal(extended, restored.Write());
            foreach (var (left, right) in script.Commands.Zip(restored.Commands))
                if (left.Text is { } text) Assert.Equal(text.Write(true), right.Text!.Write());
        }
        Assert.Equal(261, report.Scripts);
        Assert.Equal(9279, report.TextPages);
        Assert.Equal(8753, report.PagesWithoutPlaceholders);
        Assert.Equal(6461, report.NamedPages);
        Assert.Equal(1, report.MultipleNamePages);
        Assert.Equal(80, report.NameKeys.Count);
        Assert.Equal(80, report.FoundNameKeys.Count);
        Assert.Equal(23, report.PagesWithRuby);
        Assert.Equal(84, report.PagesWithMultipleDecorators);
        Assert.Equal(100, report.PagesWithStyleMarkers);
        Assert.Equal(6462, report.NameCrossChecks["Match"]);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is "name-missing" or "name-history");
        Assert.Equal(22, report.PropertyKinds["component constant"]);
        Assert.Equal(49, report.PropertyKinds["component expression"]);
        Assert.Equal(report.TextPages + report.PropertyKinds.Where(p => p.Key.EndsWith(" constant", StringComparison.Ordinal)).Sum(p => p.Value), accepted);
        Assert.NotEmpty(mappings.Resolve(report));
        Assert.DoesNotContain(report.Diagnostics, d => d.Code == "name-conflict");
        Assert.Equal(names.Translate(new Dictionary<string, string>()), names.Translate(mappings.Resolve(new())));
    }

    [Fact]
    public void SampleRuntimeDirectoryIdentityMatchesEveryOriginalScript()
    {
        using var directory = new LocalizationTemporaryDirectory();
        using var source = GameSurveyFileSource.Open(TestResources.SampleGameDirectory, LocalizationFixtures.Encoding);
        var export = LocalizationWorkspace.Export(source, LocalizationFixtures.Encoding, directory.Path,
            new TranslationManifest { Language = "zh-Hans", DisplayName = "简体中文" });
        Assert.Equal(9279, export.TextPages);
        Assert.Equal(33, export.Resources.Count);
        var package = TranslationPackage.Load(directory.Path);
        Assert.Equal(273, package.Catalogs.Count);
        Assert.Empty(package.LoadReport.Diagnostics);
        var report = new LocalizationReport();
        var resources = new LiteralResources(source.Files.Select(f => f.Name));
        foreach (var file in source.Files.Where(f => f.Name.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase)))
        {
            using var input = source.OpenRead(file.Name);
            using var buffer = new MemoryStream();
            input.CopyTo(buffer);
            var original = buffer.ToArray();
            var script = LsbScript.Read(original, LocalizationFixtures.Encoding);
            package.Apply(script, file.Name, report: report, resources: resources);
            Assert.Equal(original, script.Write());
        }
        Assert.Equal((9301, 0, 0), (report.Accepted, report.Changed, report.Rejected));
        Assert.Empty(report.Diagnostics);
    }
}
