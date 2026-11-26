using LiveMaker.Cli;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Tests.Cinema;

namespace LiveMaker.Player.Tests;

internal sealed class InspectorTranslationFixture : IDisposable
{
    public readonly GameFileSystem Files;
    public readonly TranslationSession Translations;
    public const string Source = "神殿の外を見る", Translated = "看看神殿外面";
    public InspectorTranslationFixture(string root)
    {
        string game = Path.Combine(root, "game"), translations = Path.Combine(root, "translations"), language = Path.Combine(translations, "zh");
        Directory.CreateDirectory(game);
        var script = new LsbScript(); for (int i = 0; i < 64; i++) script.CommandParameterMasks.Add([]);
        var word = new TpWord { Version = 105 }; LsbString S(string s) => LsbString.FromText(s, LmEncoding.Cp932);
        word.Glyphs.Add(new EventGlyph(S("\x01NAMELABEL\r\nhero")));
        foreach (char c in Source) { if (c == 'の') word.Glyphs.Add(new EventGlyph(S("\x01WAIT\r\n5"))); word.Glyphs.Add(new CharacterGlyph(S(c.ToString())) { Decorator = -1 }); }
        var text = new LsbCommand { Type = CommandType.TextIns, LineNumber = 1 }; text.Arguments["Text"] = word;
        foreach (string key in new[] { "Target", "Hist", "Wait", "StopEvent" }) text.Arguments[key] = new LiveParser(); script.Commands.Add(text);
        var property = new LsbCommand { Type = CommandType.SetProp, LineNumber = 2 };
        property.Arguments["ObjName"] = ExpressionParser.Parse("\"message\""); property.Arguments["ObjProp"] = ExpressionParser.Parse(((int)PropertyType.PR_TEXT).ToString(System.Globalization.CultureInfo.InvariantCulture));
        property.Arguments["Value"] = ExpressionParser.Parse("\"Door sign\""); script.Commands.Add(property);
        File.WriteAllBytes(Path.Combine(game, "main.lsb"), script.Write(LsbFileFormat.Utf8));
        var film = CinemaFixture.Document(new CinemaFixture.Track(new CinemaText("The end", 0, "Noto", 20, 0, 0, 0xffffff, 1, CinemaFixture.Transform)));
        File.WriteAllBytes(Path.Combine(game, "film.lcm"), film.OriginalBytes.ToArray());
        File.WriteAllText(Path.Combine(game, "names.tsv"), "画像\t文字列\r\nhero.gal\t勇者\\n\r\n", LmEncoding.Cp932);
        using var report = new StringWriter(); int exit = CliApplication.Run(["export-vntt", game, language, "--lang", "zh", "--name-table", "names.tsv", "--overwrite"], report, report);
        Assert.True(exit == 0, report.ToString());
        foreach (var (path, catalog) in TranslationPackage.Load(language).Catalogs)
        {
            for (int i = 0; i < catalog.Entries.Count; i++)
            {
                var e = catalog.Entries[i]; catalog.Entries[i] = catalog.Metadata.Entries[i].Kind switch
                { "page" => e with { Name = "旅人", Message = e.Message.Replace("神殿", "看看神殿", StringComparison.Ordinal).Replace("の外を見る", "外面", StringComparison.Ordinal) },
                    "property" => e with { Message = "门牌" }, _ => e with { Message = "剧终" } };
            }
            TranslationPackage.WriteCatalog(language, catalog);
        }
        Files = GameFileSystem.Open(game, translationsDirectory: translations, saveDirectory: Path.Combine(root, "saves"));
        Translations = new(Files, new(Files, new()), new()); Translations.Select("zh");
    }
    public void Dispose() => Files.Dispose();
}

public sealed class VariableTranslationTests
{
    [Fact]
    public void ExportedPagesNameTablePropertiesAndCinemaWorkInBothDirectionsAndInvalidateOnReload()
    {
        using var fixture = new InspectorTranslationFixture(TestArtifacts.DirectoryFor("inspector-index"));
        using var vm = new LmVm(new MemoryScriptSource()) { Files = fixture.Files }; var v = new VariableInspector(vm, new(false)) { Package = fixture.Translations.Package };
        var value = vm.Expressions.Variables.Declare("line", OperandType.String, VariableScope.Global, () => "\r\n " + InspectorTranslationFixture.Translated + "  ");
        var request = new BrowserRequest(new(VarCategory.Global, Match: VarMatch.Value, Type: VarType.String), 0, 10);
        BrowserSlice Read(string search, VarText mode) => v.Browse(request with { Query = request.Query with { Search = search, Text = mode } });
        Assert.True(SpinWait.SpinUntil(() => Read("", VarText.Current).IndexProgress == 100 && Read("", VarText.Current).Lines[0].Cells[0]!.Original is not null, 5000));
        Assert.Equal(1, Read("外を見る", VarText.Original).Total); Assert.Equal(0, Read("看看", VarText.Original).Total); Assert.Equal(1, Read("看看", VarText.Translation).Total);
        Assert.Equal(0, Read("外を見る", VarText.Current).Total); Assert.Equal(1, Read("外を見る", VarText.Both).Total);
        foreach (var (from, to) in new[] { (InspectorTranslationFixture.Source, InspectorTranslationFixture.Translated), ("Door sign", "门牌"), ("勇者", "旅人"), ("The end", "剧终") })
        {
            value.Set(from); Assert.Equal(to, Assert.Single(Read(to, VarText.Translation).Lines).Cells[0]!.Translation);
            value.Set(to); Assert.Equal(from, Assert.Single(Read(from, VarText.Original).Lines).Cells[0]!.Original);
        }
        fixture.Translations.Select(null); v.Package = null; Assert.False(Read("剧终", VarText.Current).HasTranslations); Assert.Empty(Read("The end", VarText.Both).Lines);
        Assert.Equal("{x}\nabc\\n", ScriptLocalization.VisiblePageText(@"\{x}\n{{LV:Style:0}}{{LV:Ruby:0}}reading{{LV:EndRuby:0}}abc{{LV:EndStyle:0}}\\n")); v.Close();
    }
}
