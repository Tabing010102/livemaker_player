using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class TextHistoryTests
{
    internal static string Evidence() => TestArtifacts.DirectoryFor("text-history");
    private sealed class Calendar : TimeProvider
    {
        public DateTimeOffset Utc { get; set; } = new(2034, 12, 31, 18, 42, 59, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Utc;
        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(9), "test", "test");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CalendarVariablesAndHistoryUseTheSameLocalOrDeterministicClock(bool wall)
    {
        var word = new TpWord(); word.Glyphs.Add(new CharacterGlyph(Str("A")));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        var calendar = new Calendar();
        using var vm = new LmVm(scripts, new() { CalendarClock = wall ? calendar : null });
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1234);
        var expected = wall ? calendar.GetLocalNow().DateTime : new DateTime(2000, 1, 1, 0, 0, 1, 234, DateTimeKind.Utc);
        int Get(string name) => vm.Expressions.Resolve(name)!.Value.AsInt();
        Assert.Equal([expected.Year, expected.Month, expected.Day, expected.Hour, expected.Minute, expected.Second, (int)expected.DayOfWeek + 1],
            new[] { "@Year", "@Month", "@Day", "@Hour", "@Min", "@Sec", "@Week" }.Select(Get));
        Assert.Equal(expected.ToOADate(), Assert.Single(vm.History).Timestamp);
        calendar.Utc = calendar.Utc.AddDays(1); // even while game time is stopped
        Assert.Equal(wall ? expected.Day + 1 : expected.Day, Get("@Day"));
        Assert.Equal(1234, Get("@TickCount"));
    }
    [Fact]
    public void OverflowPagesWaitForClearAndCommitReadOnlyWhenComplete()
    {
        var word = new TpWord(); foreach (var c in "ABCDEFGHI") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())) { TextSpeed = 10 });
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        using var vm = new LmVm(scripts); var owner = vm.Scene.Create("message", SceneObjectKind.Message);
        vm.SetProperty(owner.Name, PropertyType.PR_WIDTH, 24); vm.SetProperty(owner.Name, PropertyType.PR_HEIGHT, 24);
        vm.Start("main.lsb"); vm.Update(0); Assert.Equal(5, owner.TextPlayback!.PageCount);
        vm.Update(1); Assert.Empty(vm.ReadMarks); vm.Update(20);
        Assert.Single(vm.ReadMarks); Assert.Equal("AB", owner.TextPlayback.VisibleText);
        vm.AdvanceText(owner); vm.Update(21); Assert.Equal(1, owner.TextPlayback.PageIndex); Assert.Equal("C", owner.TextPlayback.VisibleText);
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
    public void HeadlessAutomaticPagesNeverSplitUnicodeSurrogatePairs()
    {
        var word = new TpWord(); foreach (var c in "A😀B") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        using var vm = new LmVm(scripts, new() { InstantText = true }); var owner = vm.Scene.Create("message", SceneObjectKind.Message);
        owner.Set(PropertyType.PR_WIDTH, 24); owner.Set(PropertyType.PR_HEIGHT, 24);
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); Assert.Equal("A", owner.TextPlayback!.VisibleText);
        vm.AdvanceText(owner); vm.Update(2); Assert.Equal("😀", owner.TextPlayback.VisibleText);
        vm.AdvanceText(owner); vm.Update(3); Assert.Equal("B", owner.TextPlayback.VisibleText);
        Assert.Equal(3, vm.HistoryCount); Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void NativeHistoryUsesSavedExpansionOrSkipsExpiredVariableWithoutLosingAdjacentText()
    {
        var word = new TpWord(); word.Glyphs.Add(new VariableGlyph(false) { Expression = Str("expired") });
        word.Glyphs.Add(new CharacterGlyph(Str("!"))); word.Glyphs.Add(new VariableGlyph(false) { Expression = Str("cached") });
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        using var vm = new LmVm(scripts, new() { InstantText = true });
        vm.Expressions.Variables.Declare("expired", OperandType.String, VariableScope.Global, () => "old");
        vm.Expressions.Variables.Declare("cached", OperandType.String, VariableScope.Global, () => "current");
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); vm.AdvanceText(vm.Scene.Find("message")!); vm.Update(2);
        vm.SaveGame(0, "history"); var store = vm.Saves!; store.File.Entries.RemoveAll(e => e.Name == "LMPLAYER_VM_0");
        var slot = store.File.Entries.Single(e => e.Name == "GAMESAVEDATA0").Record!;
        slot.Records("Variables").RemoveAll(v => v.Text("Name") == "expired");
        var range = Assert.Single(Assert.Single(slot.Records("Histories")).Records("Formats")).Records("Entries")[0];
        range["Extra"].Value = Str("cached=historical\r\n");
        using var fresh = new LmVm(scripts); fresh.AttachSaves(store); Assert.True(fresh.LoadGame(0));
        var view = fresh.Scene.Create("view", SceneObjectKind.Message); fresh.ShowHistory(view.Name, 0, 1);
        Assert.Equal("!historical", view.TextPlayback!.VisibleText); Assert.Empty(fresh.Diagnostics.Errors);
    }
    [Theory]
    [InlineData("play-normal")]
    [InlineData("play-true")]
    public void FeedbackNativeResaveCanContinueIntoEndingText(string step)
    {
        string? kit = Environment.GetEnvironmentVariable("LM_STEP4_FEEDBACK_KIT");
        if (string.IsNullOrEmpty(kit)) Assert.Skip("Set LM_STEP4_FEEDBACK_KIT for native slot1.");
        string run = Directory.GetDirectories(Path.Combine(kit, "results", "steps", step)).Single();
        using var files = LiveMaker.Core.Archive.GameFileSystem.Open(Path.Combine(kit, "sample-context/native/Verify.exe"));
        using var vm = LmVm.FromGame(files, new() { InstantText = true });
        vm.AttachSaves(new(new(), gameDirectory: Path.Combine(run, "native/saves")));
        Assert.True(vm.LoadGame(1)); int shown = 0;
        vm.Diagnostics.Trace += e => { if (e.Kind == "page" && e.Location?.Script == "000030CF.lsb") shown++; };
        for (int ms = 0; ms <= 3000 && shown == 0; ms += 16) { if (ms % 160 == 0) vm.AutoInput(); vm.Update(ms); }
        Assert.Empty(vm.Diagnostics.Errors); Assert.True(shown > 0);
    }
    [Fact]
    public void MisalignedNativeGlyphStreamWarnsAndRestoresReadablePageWithoutReplayingEvents()
    {
        var word = new TpWord(); word.Glyphs.Add(new CharacterGlyph(Str("A")) { TextSpeed = 100 });
        word.Glyphs.Add(new EventGlyph(Str("already-applied"))); word.Glyphs.Add(new CharacterGlyph(Str("B")));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        using var vm = new LmVm(scripts); vm.Start("main.lsb"); vm.Update(0); vm.Update(1); vm.SaveGame(0, "partial");
        var store = vm.Saves!; store.File.Entries.RemoveAll(e => e.Name == "LMPLAYER_VM_0");
        var message = store.File.Entries.Single(e => e.Name == "GAMESAVEDATA0").Record!.Record("Scene").Record("Base0").Records("Children").Single();
        // A partial page whose row cannot exist on this host, with an event after the saved cursor.
        message["GlyphStateBytes"].Value = NativeGlyphState.Write([new(0, 99, 1, false, "", [255, 0])], LmEncoding.Cp932);
        using var fresh = new LmVm(scripts); fresh.AttachSaves(store); Assert.True(fresh.LoadGame(0));
        var text = fresh.Scene.Find("message")!.TextPlayback!;
        Assert.Equal("AB", text.VisibleText); Assert.True(text.AtPageBoundary);
        Assert.Contains(fresh.Diagnostics.Warnings, w => w.Detail.Contains("Row outside", StringComparison.Ordinal) && w.Location?.Script == "main.lsb");
        fresh.Update(1000); Assert.Equal(0, fresh.HistoryCount); Assert.Empty(fresh.Diagnostics.Errors);
    }
    [Theory]
    [InlineData("play-official-10", 39)]
    [InlineData("play-official-20", 43)]
    public void Step4bNativeOfficialResaveRestoresMessageAndContinuesWithEnter(string step, int pc)
    {
        string? kit = Environment.GetEnvironmentVariable("LM_STEP4B_FEEDBACK_KIT");
        if (string.IsNullOrEmpty(kit)) Assert.Skip("Set LM_STEP4B_FEEDBACK_KIT for the native official resaves.");
        string input = Directory.GetFiles(Path.Combine(kit, "results", "steps", step), "imported-save.dat", SearchOption.AllDirectories)
            .Single(p => new DirectoryInfo(Path.GetDirectoryName(p)!).Name == "player-return");
        string saves = TestArtifacts.DirectoryFor(step + "-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.Copy(input, Path.Combine(saves, "save.dat"));
            using var files = GameFileSystem.Open(Path.Combine(kit, "official-mes-control/loose"), saveDirectory: saves);
            using var vm = LmVm.FromGame(files, new() { InstantText = true });
            Assert.True(vm.LoadGame(1)); var text = vm.Scene.Find("メッセージボックス")!.TextPlayback!;
            Assert.Equal(pc, text.Origin.Instruction); Assert.True(text.AtPageBoundary);
            Assert.Equal("成夫\n「そんじゃ帰るか。今日はゴメンな。めちゃくちゃ疲れただろ。今度埋め合わせするよ」", text.VisibleText);
            Assert.DoesNotContain(vm.Diagnostics.Warnings, w => w.Detail.Contains("Native glyph layout", StringComparison.Ordinal));
            for (int ms = 0; ms <= 3000; ms += 16)
            {
                if (ms == 1600) { vm.Input.KeysDown.Add(13); vm.Input.KeysClicked.Add(13); }
                if (ms == 1664) vm.Input.KeysDown.Remove(13);
                vm.Update(ms);
            }
            Assert.Equal(1, text.PageIndex); Assert.StartsWith("ネルネ\n", text.VisibleText, StringComparison.Ordinal);
            string continued = text.VisibleText;
            Assert.True(vm.SaveGame(2, "continued")); Assert.True(vm.LoadGame(2));
            Assert.Equal(continued, vm.Scene.Find("メッセージボックス")!.TextPlayback!.VisibleText);
            Assert.Empty(vm.Diagnostics.Errors);
        }
        finally { Directory.Delete(saves, true); }
    }
    [Fact]
    public void NegativeWaitIgnoresZeroRateButMinusOneSkipsItAndFadeDelaysTheEndEvent()
    {
        var word = new TpWord(); word.Glyphs.Add(new CharacterGlyph(Str("A")) { TextSpeed = unchecked((uint)-100) }); word.Glyphs.Add(new CharacterGlyph(Str("B")));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        using var vm = new LmVm(scripts); var owner = vm.Scene.Create("message", SceneObjectKind.Message);
        vm.SetProperty(owner.Name, PropertyType.PR_TEXTDELAY, 0); vm.SetProperty(owner.Name, PropertyType.PR_DELAY, 50);
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); vm.Update(49);
        Assert.Equal("A", owner.TextPlayback!.VisibleText); Assert.True(owner.TextPlayback.Playing);
        vm.Update(100); Assert.Equal("AB", owner.TextPlayback.VisibleText); Assert.Empty(vm.ReadMarks);
        vm.Update(150); Assert.Single(vm.ReadMarks);
        vm.SetProperty(owner.Name, PropertyType.PR_TEXTDELAY, -1); vm.SetProperty(owner.Name, PropertyType.PR_INDEX, 0);
        vm.Update(151); Assert.Equal("AB", owner.TextPlayback.VisibleText); Assert.True(owner.TextPlayback.Playing);
        vm.Update(200); Assert.False(owner.TextPlayback.Playing);
    }
    [Fact]
    public void ScriptOwnedActivationAdvancesOnlyOnceAndReportsAlreadyReadOnRestart()
    {
        var word = new TpWord();
        foreach (var c in "ABC") { word.Glyphs.Add(new CharacterGlyph(Str(c.ToString()))); word.Glyphs.Add(new ReturnGlyph(TextBreak.Page)); }
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        scripts.Add("start.lsb", Script(Calc("wasRead = @ParamStr[0]")));
        var advance = Calc("SetProp(\"message\",44,GetProp(\"message\",44)+1)"); advance.Indent = 1;
        scripts.Add("idle.lsb", Script(Command(CommandType.If, ("Calc", ExpressionParser.Parse("@LClick"))), advance));
        using var vm = new LmVm(scripts); var owner = vm.Scene.Create("message", SceneObjectKind.Message);
        vm.Expressions.Variables.Declare("wasRead", OperandType.String, VariableScope.Global, () => "");
        vm.SetProperty(owner.Name, PropertyType.PR_ONPLAYSTART, "start.lsb"); vm.SetProperty(owner.Name, PropertyType.PR_ONIDLE, "idle.lsb");
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); vm.Update(2);
        Assert.Equal("0", vm.Expressions.Evaluator.Evaluate("wasRead").AsString());
        vm.Input.LeftClick = true; vm.AdvanceText(owner); vm.Update(3); vm.Update(4);
        Assert.Equal(1, owner.TextPlayback!.PageIndex);
        vm.SetProperty(owner.Name, PropertyType.PR_INDEX, 0); vm.Update(5); vm.Update(6);
        Assert.Equal("1", vm.Expressions.Evaluator.Evaluate("wasRead").AsString());
    }
    [Fact]
    public void NativeMessageStateRestoresWithoutVmSupplement()
    {
        var word = new TpWord(); foreach (var c in "ABCD") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())) { TextSpeed = 100 });
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(ExecutionTests.Text(word, true)));
        using var vm = new LmVm(scripts); vm.Start("main.lsb"); vm.Update(0); vm.Update(100);
        Assert.Equal("AB", vm.Scene.Find("message")!.TextPlayback!.VisibleText);
        vm.SaveGame(0, "partial"); vm.Saves!.File.Entries.RemoveAll(e => e.Name == "LMPLAYER_VM_0");
        using var fresh = new LmVm(scripts); fresh.AttachSaves(vm.Saves!); Assert.True(fresh.LoadGame(0));
        Assert.Equal("AB", fresh.Scene.Find("message")!.TextPlayback!.VisibleText);
        fresh.Update(100); Assert.Equal("ABCD", fresh.Scene.Find("message")!.TextPlayback!.VisibleText);
        Assert.Empty(fresh.Diagnostics.Errors);
    }
    [Fact]
    public void NativeGlyphPendingEventsReplaceUnencodableTextAndPreserveOriginalBytes()
    {
        var encoding = LmEncoding.Cp932;
        var fragment = NativeStringBytes.Decode([0x82], encoding);
        var bytes = NativeGlyphState.Write([
            new(0, 1, 0, false, "ノ诺村", [255]),
            new(0, 1, 0, false, fragment, [128])
        ], encoding);
        var pages = NativeGlyphState.Read(bytes, [1, 1], encoding);
        Assert.Equal("ノ?村", pages[0].PendingEvents);
        Assert.Equal(new byte[] { 0x82 }, NativeStringBytes.Original(pages[1].PendingEvents, encoding));
        Assert.Equal(bytes, NativeGlyphState.Write(pages, encoding));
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
    [Theory]
    [InlineData("auto")]
    [InlineData("read-skip")]
    [InlineData("control-all")]
    public void SampleNovelSystemOwnsAutoAndSkipAndRetainsHistoryAfterSave(string mode)
    {
        using var files = GameFileSystem.Open(TestResources.SampleGameDirectory);
        using var vm = LmVm.FromGame(files);
        long now = 0;
        SceneObject? message = null;
        for (; now < 40000; now += 16)
        {
            if (now % 160 == 0) vm.AutoInput(); vm.Update(now);
            message = vm.Scene.Objects.FirstOrDefault(o => o.TextPlayback is { Origin.Script: "00000001.lsb", AtPageBoundary: true } && !vm.Scene.InCabinet(o));
            if (message is not null) break;
        }
        Assert.NotNull(message); Assert.Empty(vm.Diagnostics.Errors);
        vm.Input.LeftDown = false; vm.Input.KeysDown.Clear();
        long before = vm.PageCount;
        switch (mode)
        {
            case "auto":
                vm.Expressions.Evaluator.Evaluate("自動送り = TRUE"); vm.Expressions.Evaluator.Evaluate("自動送りフラグ = TRUE");
                vm.Expressions.Evaluator.Evaluate("StatusAutoTextWait = 1"); break;
            case "read-skip":
                vm.Expressions.Evaluator.Evaluate("StatusSkipRead = TRUE"); vm.Expressions.Evaluator.Evaluate("既読スキップ使用済み = FALSE");
                vm.SetProperty(message.Name, PropertyType.PR_INDEX, message.TextPlayback!.PageIndex); break;
            default: vm.Input.KeysDown.Add(17); break;
        }
        long stop = now + 15000;
        for (now += 16; now < stop && vm.PageCount < before + 2; now += 16) vm.Update(now);
        Assert.Empty(vm.Diagnostics.Errors); Assert.True(vm.PageCount >= before + 2, $"Mode {mode} stalled at {vm.Location}.");
        Assert.NotEmpty(vm.ReadMarks); Assert.True(vm.HistoryCount > 0);
        Assert.DoesNotContain(vm.Diagnostics.Unimplemented, u => u.Name == "FormatHist");
        var history = vm.History.ToArray(); var read = vm.ReadMarks.ToHashSet();
        vm.SaveGame(0, mode); vm.LoadGame(0);
        Assert.Equal(history.Select(h => (h.Group, h.Text, h.Height)), vm.History.Select(h => (h.Group, h.Text, h.Height)));
        Assert.True(read.SetEquals(vm.ReadMarks));
    }
}
