using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class TextHistoryTests
{
    internal static string Evidence()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var directory = Path.Combine(root?.FullName ?? throw new InvalidOperationException("Workspace not found."), "tmp", "p4-text");
        Directory.CreateDirectory(directory); return directory;
    }
    [Fact]
    public void OverflowPagesWaitForClearAndCommitReadOnlyWhenComplete()
    {
        var word = new TpWord(); foreach (var c in "ABCDEFGHI") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())) { TextSpeed = 10 });
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        using var vm = new LmVm(scripts); var owner = vm.Scene.Create("message", SceneObjectKind.Message);
        vm.SetProperty(owner.Name, PropertyType.PR_WIDTH, 24); vm.SetProperty(owner.Name, PropertyType.PR_HEIGHT, 24);
        vm.Start("main.lsb"); vm.Update(0); Assert.Equal(5, owner.TextPlayback!.PageCount);
        vm.Update(1); Assert.Empty(vm.ReadMarks); vm.Update(10);
        Assert.Single(vm.ReadMarks); Assert.Equal("AB", owner.TextPlayback.VisibleText);
        vm.AdvanceText(owner); vm.Update(11); Assert.Equal(1, owner.TextPlayback.PageIndex); Assert.Equal("C", owner.TextPlayback.VisibleText);
        for (var i = 0; i < 4; i++) { vm.Update(100 + i * 100); vm.AdvanceText(owner); }
        vm.Update(500); Assert.Equal(VmState.Completed, vm.State); Assert.Equal(5, vm.ReadMarks.Count);
    }
    [Fact]
    public void NamedHistoryUsesPixelRangesRetainsHistCharAndNeverReplaysEvents()
    {
        var word = new TpWord(); word.Glyphs.Add(new VariableGlyph(true) { Expression = Str("\"Name\\n\"") });
        foreach (var c in "ABC") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        using var vm = new LmVm(scripts); var owner = vm.Scene.Create("message", SceneObjectKind.Message);
        vm.SetProperty(owner.Name, PropertyType.PR_WIDTH, 120); vm.SetProperty(owner.Name, PropertyType.PR_HEIGHT, 48);
        vm.RegisterHistory(owner.Name, "named"); vm.Expressions.Evaluator.Evaluate("SetHistoryMaxCount(\"named\",3)");
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1);
        Assert.Equal("ABC", owner.TextPlayback!.VisibleText); Assert.Equal(3, vm.GetHistoryMaxCount("named"));
        Assert.Equal(48, vm.GetHistoryCount("named")); Assert.Equal(1, vm.HistoryCount);
        var view = vm.Scene.Create("view", SceneObjectKind.Message);
        vm.ShowHistory(view.Name, 24, 24, formatName: "named");
        Assert.True(view.TextPlayback!.DisplayOnly); Assert.Equal(24, view.TextPlayback.ScrollY); Assert.StartsWith("Name", view.TextPlayback.VisibleText, StringComparison.Ordinal);
        Assert.Equal(-1, vm.GetProperty(view.Name, PropertyType.PR_INDEX).AsInt());
        var fingerprint = vm.GetSaveFingerprint(); vm.SaveGame(0, "history"); vm.LoadGame(0);
        Assert.Equal(fingerprint, vm.GetSaveFingerprint()); Assert.Equal(48, vm.GetHistoryCount("named"));
    }
    [Fact]
    public void OfficialGlyphStreamMatchesSourceNodes()
    {
        var game = Path.Combine(TestResources.OfficialDirectory, "mes-control", "runimage");
        using var files = GameFileSystem.Open(game);
        var source = new VfsScriptSource(files, new()); var word = source.Load("00000001.lsb").Commands[7].Text!;
        var saved = SaveDatFile.Read(Path.Combine(game, "save.dat"), new() { ResolveCommand = (_, _) => SaveCommandKind.TextIns });
        var record = saved.Entries.Single(e => e.Name == "GAMESAVEDATA0").Record!;
        IEnumerable<SaveRecord> Walk(SaveRecord r)
        {
            yield return r;
            if (r.Fields.FirstOrDefault(f => f.Name == "Children")?.Value is List<SaveRecord> children)
                foreach (var c in children) foreach (var nested in Walk(c)) yield return nested;
        }
        var message = Walk(record.Record("Scene").Record("Base0")).Single(r => r.Fields.Any(f => f.Name == "GlyphStateBytes"));
        var counts = new List<int>(); int count = 0;
        foreach (var glyph in word.Glyphs)
        {
            if (glyph is CharacterGlyph or VariableGlyph or ImageGlyph) count++;
            if (glyph is ReturnGlyph { Kind: TextBreak.Page or TextBreak.Clear }) { counts.Add(count); count = 0; }
        }
        counts.Add(count);
        var bytes = message.Get<byte[]>("GlyphStateBytes");
        File.WriteAllBytes(Path.Combine(Evidence(), "official-glyph.bin"), bytes);
        File.WriteAllLines(Path.Combine(Evidence(), "official-source.txt"), word.Glyphs.Select((g, i) => $"{i} {g.Type} {g switch { CharacterGlyph c => c.Character.Text, ReturnGlyph r => r.Kind.ToString(), _ => "" }}"));
        var pages = NativeGlyphState.ReadCompleted(bytes, counts.Sum(), new LmEncoding().GameEncoding);
        Assert.Equal(bytes, NativeGlyphState.Write(pages, new LmEncoding().GameEncoding));
        Assert.True(pages[28].Reported);
    }
}
