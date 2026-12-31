using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Host;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class SaveIntegrationTests
{
    private sealed class CaptureHost : IScreenCapture
    {
        public (int Width, int Height, bool Back) Request { get; private set; }
        public RgbaImage? Capture(int width, int height, bool backSurface)
        {
            Request = (width, height, backSurface);
            return new(width, height, Enumerable.Repeat((byte)255, width * height * 4).ToArray());
        }
    }
    internal static string Scratch()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var directory = Path.Combine(Environment.GetEnvironmentVariable("LM_TEST_OUTPUT") ?? Path.Combine(root?.FullName ?? throw new InvalidOperationException("Workspace not found."), "tmp", "p4-saveint"), "saveint", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory); return directory;
    }

    [Fact]
    public void NativeBaseOneResumesImageIdleAndResavesTheSamePhysicalFront()
    {
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Wait("TRUE", 5000)));
        scripts.Add("idle.lsb", Script(Calc("hits = hits + 1")));
        using var original = new LmVm(scripts); original.Start("main.lsb"); original.Update(0);
        original.Expressions.Variables.Declare("hits", OperandType.Integer, VariableScope.Global, () => 0);
        original.Scene.Create("rear", SceneObjectKind.Image, SceneGraph.BackSurface);
        original.Scene.Create("driver", SceneObjectKind.Image).Set(PropertyType.PR_ONIDLE, "idle.lsb");
        var slot = original.CaptureGame(); var scene = slot.Record("Scene");
        var first = scene.Record("Base0")["Children"]; var second = scene.Record("Base1")["Children"];
        (first.Value, second.Value) = (second.Value, first.Value); scene["Native_044"].Value = 1;
        Assert.Equal("idle.lsb", scene.Record("Base1").Records("Children").Single().Text("Native_180"));
        var store = new VmSaveStore(new()); store.File.Entries.Add(new() { Name = "GAMESAVEDATA52", Data = SaveDataCodec.Write(slot) });
        using var vm = new LmVm(scripts); vm.AttachSaves(store); Assert.True(vm.LoadGame(52));
        Assert.True(vm.Scene.InPrimary(vm.Scene.Find("driver")!)); Assert.False(vm.Scene.InPrimary(vm.Scene.Find("rear")!));
        vm.Update(16); vm.Update(32); Assert.True(vm.Expressions.Evaluator.Evaluate("hits").AsInt() > 0);
        Assert.True(vm.SaveGame(3, "round trip")); var saved = store.File.Entries.Single(e => e.Name == "GAMESAVEDATA3").Record!.Record("Scene");
        Assert.Equal(1, saved.Get<int>("Native_044")); Assert.Equal("rear", saved.Record("Base0").Records("Children").Single().Text("Name"));
        Assert.Equal("idle.lsb", saved.Record("Base1").Records("Children").Single().Text("Native_180"));
    }
    [Fact]
    public void CabinetMovesLiveObjectsAndFreezesTimerAcrossSaveLoad()
    {
        LsbCommand CabinetCommand(CommandType kind)
        {
            var command = Command(kind, ("Act", ExpressionParser.Parse("TRUE")), ("Targets", new List<LiveParser>()));
            command.Components.Add(new(PropertyType.PR_NAME, ExpressionParser.Parse("\"cabinet\""))); return command;
        }
        var source = new MemoryScriptSource();
        source.Add("main.lsb", Script(CabinetCommand(CommandType.SaveCabinet), Wait("TRUE", 200), CabinetCommand(CommandType.LoadCabinet), Wait("TRUE", 1000)));
        source.Add("tick.lsb", Script(Calc("ticks = ticks + 1")));
        using var vm = new LmVm(source);
        vm.Expressions.Variables.Declare("ticks", OperandType.Integer, VariableScope.Global, () => 0);
        var box = vm.Scene.Create("box", SceneObjectKind.Box, SceneGraph.BackSurface);
        vm.Scene.Create("timer", SceneObjectKind.Timer, box.Name);
        vm.SetProperty("timer", PropertyType.PR_DELAY, 100); vm.SetProperty("timer", PropertyType.PR_ONNOTIFY, "tick.lsb");
        vm.Start("main.lsb"); vm.Update(0);
        Assert.Same(box, vm.Scene.Find("box")); Assert.True(vm.Scene.InCabinet(box));
        vm.Update(100); Assert.Equal(0, vm.Expressions.Evaluator.Evaluate("ticks").AsInt());
        vm.SaveGame(0, "cabinet"); vm.Update(200); Assert.Null(vm.Scene.Find("cabinet"));
        vm.LoadGame(0); vm.Update(299); Assert.True(vm.Scene.InCabinet(vm.Scene.Find("box")!));
        vm.Update(300); Assert.Null(vm.Scene.Find("cabinet"));
        vm.Update(399); Assert.Equal(0, vm.Expressions.Evaluator.Evaluate("ticks").AsInt());
        vm.Update(400); Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("ticks").AsInt());
        Assert.Equal(SceneGraph.BackSurface, vm.Scene.Find("box")!.Parent);
        Assert.Empty(vm.Diagnostics.Errors);
    }
    [Fact]
    public void StagedExitCopiesReadProgressAndCleansOnlyTheCandidateUntilFlush()
    {
        var game = Scratch(); var save = Scratch();
        var word = new TpWord(); word.Glyphs.Add(new CharacterGlyph(Str("A")));
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(ExecutionTests.Text(word, true), Wait("TRUE", 10000)));
        using var files = GameFileSystem.Open(game, saveDirectory: save);
        using var vm = new LmVm(source, screenCapture: new CaptureHost()) { Files = files };
        vm.AttachSaves(new(new(), save, game)); vm.Scene.Create("message", SceneObjectKind.Message);
        Assert.True(vm.Expressions.Evaluator.Evaluate("SaveScreen(\"save:temp.gal\",2,2,FALSE,1)").AsBool());
        Assert.True(vm.Expressions.Evaluator.Evaluate("SaveScreen(\"mem:temp.gal\",2,2,FALSE,1)").AsBool());
        var path = vm.Saves!.Path!; var original = File.ReadAllBytes(path);
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); vm.Update(500);
        var mark = Assert.Single(vm.ReadMarks);
        var candidate = new VmSaveStore(new(), save, game); vm.WriteExitStatus(candidate);
        Assert.Null(candidate.Find("save:temp.gal")); Assert.True(files.Exists("save:temp.gal")); Assert.True(files.Exists("mem:temp.gal"));
        Assert.Equal(original, File.ReadAllBytes(path)); Assert.Single(vm.ReadMarks);
        candidate.Flush();
        using var next = new LmVm(source); next.AttachSaves(new(new(), save, game));
        Assert.Contains(mark, next.ReadMarks); Assert.Null(next.Saves!.Find("save:temp.gal"));
    }
    [Fact]
    public void SaveScreenUsesIndependentDefaultDimensionsAndPersistsOnlyDurableResources()
    {
        var game = Scratch(); var save = Scratch(); var capture = new CaptureHost();
        using var files = GameFileSystem.Open(game, saveDirectory: save);
        using (var vm = new LmVm(new MemoryScriptSource(), screenCapture: capture) { Files = files })
        {
            vm.AttachSaves(new(new(), save, game));
            Assert.True(vm.Expressions.Evaluator.Evaluate("SaveScreen(\"save:thumb.gal\",10,0,TRUE,0)").AsBool());
            Assert.Equal((10, 600, true), capture.Request);
            var image = GalDecoder.Decode(files.ReadAllBytes("save:thumb.gal")); Assert.Equal((10, 600), (image.Width, image.Height));
            Assert.True(vm.Expressions.Evaluator.Evaluate("SaveScreen(\"save:temporary.gal\",0,2,FALSE,1)").AsBool());
            Assert.Equal((800, 2, false), capture.Request);
            Assert.False(vm.Expressions.Evaluator.Evaluate("SaveScreen(\"save:invalid.gal\",-1,1)").AsBool());
        }
        var saved = SaveDatFile.Read(Path.Combine(save, "save.dat"));
        Assert.Contains(saved.Entries, e => e.Name == "save:thumb.gal"); Assert.DoesNotContain(saved.Entries, e => e.Name == "save:temporary.gal");
        Assert.Empty(Directory.EnumerateFiles(game));
    }
    [Fact]
    public void NativeUnknownFieldsAndUnchangedDbPaddingSurviveImportAndResave()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 100)));
        using var original = new LmVm(source); original.Start("main.lsb"); original.Update(0);
        original.Scene.Create("box", SceneObjectKind.Box);
        original.Expressions.Database.Create("table", false); original.Expressions.Database.Active!.LoadTsv("key\tvalue\r\na\tb", original.Expressions.Bytes);
        var native = original.CaptureGame("native"); var box = native.Record("Scene").Record("Base0").Records("Children").Single();
        box["Native_038"].Value = 987654; box["Native_074"].Value = (byte)0xe7;
        var cell = native.Record("Database").Records("Tables")[0].Records("Rows")[0].Fields[0];
        ((byte[])cell.Value)[^1] = 0xcc;
        var store = new VmSaveStore(new()); store.File.Entries.Add(new() { Name = "GAMESAVEDATA3", Record = native });
        using var restored = new LmVm(source); restored.AttachSaves(store); restored.LoadGame(3); restored.SaveGame(4, "resaved");
        var saved = store.File.Entries.Single(e => e.Name == "GAMESAVEDATA4").Record!;
        var restoredBox = saved.Record("Scene").Record("Base0").Records("Children").Single();
        Assert.Equal(987654, restoredBox.Get<int>("Native_038")); Assert.Equal(0xe7, restoredBox.Get<byte>("Native_074"));
        Assert.Equal(cell.Value, saved.Record("Database").Records("Tables")[0].Records("Rows")[0].Fields[0].Value);
        var bytes = SaveDataCodec.Write(saved);
        Assert.Equal(bytes, SaveDataCodec.Write(SaveDataCodec.ReadGame(bytes, new() { ResolveCommand = (_, _) => SaveCommandKind.Wait })));
    }
    [Fact]
    public void TruncatedDbAndCountedAnsiStringsSurviveColdReadAndResave()
    {
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Wait("TRUE", 1000)));
        using var original = new LmVm(scripts); original.Start("main.lsb"); original.Update(0);
        original.Expressions.Database.Create("t", false); var table = original.Expressions.Database.Active!;
        table.LoadTsv("value char 2\r\nAあ", original.Expressions.Bytes);
        var a = original.Expressions.Variables.Declare("arr", OperandType.String, VariableScope.Global, () => "");
        a.Replace(["first", "second"]);
        var slot = original.CaptureGame();
        static byte[] Cell(SaveRecord r) => r.Record("Database").Records("Tables")[0].Records("Rows")[0].Get<byte[]>("0");
        Assert.Equal(new byte[] { 0x41, 0x82, 0 }, Cell(slot));
        Assert.Equal("A" + LegacyByteView.LeadBytePlaceholder, table.Get("value")!.Value.AsString());
        var invalid = LsbString.FromBytes([0x81, 0x30, 0x83], System.Text.Encoding.GetEncoding(932));
        slot["Caption"].Value = invalid;
        slot.Records("Variables").Single(v => v.Text("Name") == "arr").Record("Value").Records("Elements")[0]["Value"].Value = invalid;
        var store = new VmSaveStore(new()); store.File.Entries.Add(new() { Name = "GAMESAVEDATA3", Data = SaveDataCodec.Write(slot) });
        using var vm = new LmVm(scripts); vm.AttachSaves(store);
        var caption = vm.GetSaveCaption(3); Assert.NotEmpty(caption); Assert.True(vm.LoadGame(3));
        table = vm.Expressions.Database.Find("t")!;
        Assert.Equal("A", LegacyByteView.FixStr(table.Get("value")!.Value.AsString()));
        var restored = vm.Expressions.Variables.Find("arr")!.Variable; restored.Set("edited", 1);
        Assert.True(vm.SaveGame(4, caption));
        var saved = store.File.Entries.Single(e => e.Name == "GAMESAVEDATA4").Record!;
        Assert.Equal(Cell(slot), Cell(saved));
        Assert.Equal(invalid.GetBytes(), saved.Get<LsbString>("Caption").GetBytes());
        Assert.Equal(invalid.GetBytes(), saved.Records("Variables").Single(v => v.Text("Name") == "arr").Record("Value").Records("Elements")[0].Get<LsbString>("Value").GetBytes());
        Assert.True(table.Set("value", "Aア", vm.Expressions.Bytes)); // same display text, different dangling lead
        Assert.Equal(new byte[] { 0x41, 0x83, 0 }, Cell(vm.CaptureGame()));
        Assert.True(table.Set("value", "Z\0Y", vm.Expressions.Bytes)); Assert.Equal("Z", table.Get("value")!.Value.AsString());
    }
    [Fact]
    public void HashMismatchIgnoresStaleCompanionAndLoadsTheNativeSlot()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 100)));
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0); vm.Scene.Create("keep", SceneObjectKind.Box);
        vm.SaveGame(0, "original");
        vm.Scene.Create("live-only", SceneObjectKind.Box);
        vm.Saves!.File.Entries.Single(e => e.Name == "GAMESAVEDATA0").Record!["Caption"].Value = Str("edited");
        Assert.True(vm.LoadGame(0));
        var warning = Assert.Single(vm.Diagnostics.Warnings);
        Assert.Contains("key=LMPLAYER_VM_0", warning.Detail, StringComparison.Ordinal);
        Assert.Contains("native-hash-mismatch", warning.Detail, StringComparison.Ordinal);
        Assert.NotNull(vm.Scene.Find("keep"));
        Assert.Null(vm.Scene.Find("live-only"));
        Assert.Equal("edited", vm.GetSaveCaption(0));
        Assert.Equal(VmState.Waiting, vm.State);
    }
    [Fact]
    public void SlotAndStatusWriteCamelCaseVersionOneSupplements()
    {
        var directory = Scratch();
        using var vm = new LmVm(new MemoryScriptSource()); vm.AttachSaves(new(new(), directory));
        vm.Scene.Create("TitlePanel", SceneObjectKind.Box).Set(PropertyType.PR_BRIGHTNESS, 73);
        Assert.True(vm.SaveGame(0, "中文😀"));
        var store = new VmSaveStore(new(), directory);
        foreach (var (key, native) in new[] { ("LMPLAYER_VM_0", "GAMESAVEDATA0"), ("LMPLAYER_STATUS", "STATUSSAVEDATA") })
        {
            var json = JsonNode.Parse(store.Find(key)!.Data)!.AsObject();
            Assert.All(json, field => Assert.True(char.IsLower(field.Key[0]), field.Key));
            Assert.Equal(1, (int)json["version"]!);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(store.Find(native)!.GetBytes())), (string?)json["nativeHash"]);
            Assert.NotNull(json["strings"]);
            Assert.NotNull(json["objects"]);
            Assert.False(json.ContainsKey("brightnessModel"));
            Assert.False(json.ContainsKey("nativeSchedulerLayout"));
        }
        Assert.Equal("中文😀", store.GetCaption(0));
        using var fresh = new LmVm(new MemoryScriptSource()); fresh.AttachSaves(store);
        Assert.True(fresh.LoadGame(0)); Assert.Empty(fresh.Diagnostics.Warnings);
        Assert.Equal(73, fresh.GetProperty("TitlePanel", PropertyType.PR_BRIGHTNESS).AsInt());
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SupplementRoundTripPreservesVariableNamesSystemValuesAndObjectKeys(bool session)
    {
        var context = session ? SessionValueJson.Default.VmSaveSupplement : VmSaveJson.Default.VmSaveSupplement;
        var fragment = NativeStringBytes.Decode([0x82], LmEncoding.Cp932);
        var extra = new VmSaveSupplement
        {
            LegacyVariableStack = [[new("HeroName", OperandType.String, false, [], [SavedValue.From(fragment)])]],
            SystemValues = { ["@HistoryMaxCount"] = SavedValue.From(37) },
            MediaStops = { ["TitleClip"] = 250 },
            Objects = [new("TitleClip", "", 0, null, new() { [PropertyType.PR_BRIGHTNESS] = SavedValue.From(73) }, null, [], 0, false, false, null)]
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(extra, context);
        var json = JsonNode.Parse(bytes)!;
        Assert.Equal("HeroName", (string?)json["legacyVariableStack"]![0]![0]!["name"]);
        Assert.Equal(37, (int)json["systemValues"]!["@HistoryMaxCount"]!["number"]!);
        Assert.Equal(250, (int)json["mediaStops"]!["TitleClip"]!);
        Assert.Equal(73, (int)json["objects"]![0]!["properties"]!["PR_BRIGHTNESS"]!["number"]!);
        var restored = JsonSerializer.Deserialize(bytes, context)!;
        var pushed = Assert.Single(Assert.Single(restored.LegacyVariableStack!));
        Assert.Equal("HeroName", pushed.Name); Assert.Equal(OperandType.String, pushed.Type);
        var text = Assert.Single(pushed.Values).Text;
        Assert.Equal(fragment, text);
        if (session) Assert.Equal(new byte[] { 0x82 }, NativeStringBytes.Original(text, LmEncoding.Cp932));
        Assert.Equal(37, restored.SystemValues["@HistoryMaxCount"].Value().AsInt());
        var item = Assert.Single(restored.Objects); Assert.Equal("TitleClip", item.Name);
        Assert.Equal(250, restored.MediaStops[item.Name]);
        Assert.Equal(73, item.Properties[PropertyType.PR_BRIGHTNESS].Value().AsInt());
        json.AsObject().Remove("version");
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(json.ToJsonString(), context));
    }
    [Theory]
    [InlineData(null, "invalid-json")]
    [InlineData(2, "version:2")]
    public void MissingOrUnsupportedSupplementVersionWarnsAndLoadsNativeSlot(int? version, string reason)
    {
        using var vm = new LmVm(new MemoryScriptSource());
        vm.Scene.Create("box", SceneObjectKind.Box).Set(PropertyType.PR_BRIGHTNESS, 73);
        Assert.True(vm.SaveGame(0, "native"));
        var entry = vm.Saves!.Find("LMPLAYER_VM_0")!;
        var json = JsonNode.Parse(entry.Data)!.AsObject();
        if (version is null) json.Remove("version"); else json["version"] = version.Value;
        json["strings"]![0] = "untrusted";
        entry.Data = JsonSerializer.SerializeToUtf8Bytes(json);
        Assert.Equal("native", vm.GetSaveCaption(0));
        Assert.True(vm.LoadGame(0));
        Assert.Contains($"key=LMPLAYER_VM_0; reason={reason}", Assert.Single(vm.Diagnostics.Warnings).Detail, StringComparison.Ordinal);
        Assert.Equal(255, vm.Scene.Find("box")!.Get(PropertyType.PR_BRIGHTNESS).AsInt());
    }
    [Fact]
    public void SlotListReadsOnlyTheBoundUnicodeCaptionAndRejectsAnInvalidCompanion()
    {
        var store = new VmSaveStore(new());
        byte[] native = [200, 0, 0, 0, 4, 0, 0, 0, .. "base"u8];
        var hash = Convert.ToHexStringLower(SHA256.HashData(native));
        store.File.Entries.Add(new() { Name = "GAMESAVEDATA1", Data = native });
        var extra = new SaveDatEntry { Name = "LMPLAYER_VM_1" }; store.File.Entries.Add(extra);
        string json = $$"""{"history":[{"strings":["not the caption"]}],"strings":["中文😀","other"],"nativeHash":"{{hash}}","version":1}""";
        void Set(string s) => extra.Data = System.Text.Encoding.UTF8.GetBytes(s);
        Set(json); Assert.Equal("中文😀", store.GetCaption(1));
        Set(json[..^1]); Assert.Equal("base", store.GetCaption(1));
        Set(json.Replace("中文😀", @"\uD800", StringComparison.Ordinal)); Assert.Equal("base", store.GetCaption(1));
        Set(json.Replace(hash, "stale", StringComparison.Ordinal)); Assert.Equal("base", store.GetCaption(1));
        foreach (var version in new[] { "", ",\"version\":2", ",\"version\":\"1\"", ",\"version\":1,\"version\":1" })
        {
            Set(json.Replace(",\"version\":1", version, StringComparison.Ordinal));
            Assert.Equal("base", store.GetCaption(1));
        }
    }
    [Fact]
    public void EveryNativeComponentFactoryProducesAReadableVersion200Tree()
    {
        var game = SaveDataCodec.CreateGame();
        for (byte type = 1; type <= 27; type++)
            if (type != 10) game.Record("Scene").Records("NonVisualComponents").Add(SaveDataCodec.CreateComponent(type));
        var bytes = SaveDataCodec.Write(game);
        Assert.Equal(bytes, SaveDataCodec.Write(SaveDataCodec.ReadGame(bytes)));
        var status = SaveDataCodec.Write(SaveDataCodec.CreateStatus());
        Assert.Equal(status, SaveDataCodec.Write(SaveDataCodec.ReadStatus(status)));
    }
    [Fact]
    public void NativeSlotAndCompanionRestoreCallsBranchesVariablesObjectsCabinetAndQueuedEvents()
    {
        var source = new MemoryScriptSource();
        source.Add("main.lsb", Script(Variable("result", OperandType.String, VariableScope.Global, "\"\""), Call("sub.lsb", "result", "\"arg\""), Calc("done = 1")));
        var branch = Command(CommandType.If, ("Calc", ExpressionParser.Parse("TRUE")));
        var wait = Wait("TRUE", 100); wait.Indent = 1;
        var result = Calc("@Result = @ParamStr[0] ++ local"); result.Indent = 1;
        var otherwise = Command(CommandType.Else);
        var wrong = Calc("@Result = \"bad\""); wrong.Indent = 1;
        source.Add("sub.lsb", Script(Variable("local", OperandType.String, VariableScope.Local, "\"日本語\""), branch, wait, result, otherwise, wrong));
        source.Add("event.lsb", Script(Calc("notified = notified + 1")));
        var directory = Scratch(); var encoding = new LmEncoding();
        using var vm = new LmVm(source);
        vm.AttachSaves(new(encoding, directory));
        vm.Expressions.Variables.Declare("done", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Expressions.Variables.Declare("notified", OperandType.Integer, VariableScope.Global, () => 0);
        var array = vm.Expressions.Variables.Declare("matrix", OperandType.Float, VariableScope.Global, () => 0.5);
        array.Resize(2, 3); array.Set(1.25, 4);
        var cabinet = vm.Scene.Create("cabinet", SceneObjectKind.Cabinet, "\x03");
        var box = vm.Scene.Create("box", SceneObjectKind.Box, cabinet.Name); vm.SetProperty(box.Name, PropertyType.PR_LEFT, 123);
        vm.SetProperty(box.Name, PropertyType.PR_TAG, "简体中文😀");
        var menu = vm.Scene.Create("menu", SceneObjectKind.Menu); vm.SetProperty(menu.Name, PropertyType.PR_TEXT, "a\r\nb");
        vm.SetProperty(menu.Name, PropertyType.PR_ONSELECT, "event.lsb");
        menu.MenuItems[1].Enabled = false;
        vm.Start("main.lsb"); vm.Update(10); vm.QueueObjectEvent(menu, PropertyType.PR_ONSELECT, ["choice"]);
        var expected = vm.GetSaveFingerprint();
        Assert.True(vm.SaveGame(7, "caption"));
        using var fresh = new LmVm(source); fresh.AttachSaves(new(encoding, directory)); fresh.Update(500);
        Assert.True(fresh.LoadGame(7));
        Assert.Equal(expected, fresh.GetSaveFingerprint());
        Assert.True(fresh.Scene.InCabinet(fresh.Scene.Find("box")!));
        Assert.Equal(123, fresh.GetProperty("box", PropertyType.PR_LEFT).AsInt());
        Assert.Equal("简体中文😀", fresh.GetProperty("box", PropertyType.PR_TAG).AsString());
        Assert.False(fresh.Scene.Find("menu")!.MenuItems[1].Enabled);
        Assert.Equal([2, 3], fresh.Expressions.Variables.Find("matrix")!.Variable.Dimensions);
        Assert.Equal(1.25, fresh.Expressions.Variables.Find("matrix")!.Variable.Get(4).AsFloat());
        fresh.Update(501); fresh.Update(600); fresh.Update(601);
        Assert.Empty(fresh.Diagnostics.Errors);
        Assert.Equal("arg日本語", fresh.Expressions.Evaluator.Evaluate("result").AsString());
        Assert.Equal(1, fresh.Expressions.Evaluator.Evaluate("notified").AsInt());
        Assert.Null(fresh.Expressions.Variables.Find("local"));
        var path = Path.Combine(directory, "save.dat");
        var parsed = SaveDatFile.Read(path, new() { ResolveCommand = (_, _) => SaveCommandKind.Wait });
        Assert.Equal("caption", parsed.GetCaption(7));
        var rewrite = Path.Combine(directory, "rewrite.dat"); parsed.Write(rewrite);
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(rewrite));
    }
    [Fact]
    public void StatusIsLoadedBeforeDeclarationsAndNeverRolledBackByGameLoad()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(Wait("TRUE", 100)));
        var directory = Scratch(); var encoding = new LmEncoding();
        using (var vm = new LmVm(source))
        {
            vm.AttachSaves(new(encoding, directory)); vm.Start("main.lsb"); vm.Update(0);
            vm.Expressions.Variables.Declare("persistent", OperandType.String, VariableScope.Status, () => "old");
            vm.Expressions.Variables.Declare("ordinary", OperandType.Integer, VariableScope.Global, () => 1);
            vm.Expressions.Database.Create("global", true); vm.Expressions.Database.Active!.LoadTsv("key\tvalue\r\na\told", vm.Expressions.Bytes);
            vm.Expressions.Database.Create("slot", false); vm.Expressions.Database.Active!.LoadTsv("key\tvalue\r\na\tone", vm.Expressions.Bytes);
            vm.SaveGame(0, "status");
            vm.Expressions.Evaluator.Evaluate("persistent = \"新😀\""); vm.Expressions.Evaluator.Evaluate("ordinary = 2");
            vm.Expressions.Database.Find("global")!.Records[0][1] = "最新😀";
            vm.Expressions.Database.Find("slot")!.Records[0][1] = "two";
            vm.LoadGame(0);
            Assert.Equal("新😀", vm.Expressions.Evaluator.Evaluate("persistent").AsString());
            Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("ordinary").AsInt());
            Assert.Equal("最新😀", vm.Expressions.Database.Find("global")!.Records[0][1].AsString());
            Assert.Equal("one", vm.Expressions.Database.Find("slot")!.Records[0][1].AsString());
        }
        using var fresh = new LmVm(source); fresh.AttachSaves(new(encoding, directory));
        var value = fresh.Expressions.Variables.Declare("persistent", OperandType.String, VariableScope.Status, () => "incorrect");
        Assert.Equal("新😀", value.Get().AsString());
        Assert.Equal("最新😀", fresh.Expressions.Database.Find("global")!.Records[0][1].AsString());
    }
    [Fact]
    public void NativeReturnListOwnsCalleeResultAndIgnoresLastPoppedScratch()
    {
        var source = new MemoryScriptSource();
        source.Add("main.lsb", Script(Variable("answer", OperandType.Integer, VariableScope.Global, "0"), Call("sub.lsb", "answer"), Calc("answer = answer + 1")));
        source.Add("sub.lsb", Script(Calc("@Result = 41"), Wait("TRUE", 10)));
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0); vm.SaveGame(0, "test");
        var store = vm.Saves!; store.File.Entries.RemoveAll(e => e.Name == "LMPLAYER_VM_0");
        var project = store.File.Entries.Single(e => e.Name == "GAMESAVEDATA0").Record!.Record("Project");
        var caller = Assert.Single(project.Records("Frames")); Assert.Equal("main.lsb", caller.Text("Script")); Assert.Equal(2, caller.Get<int>("PC"));
        Assert.Equal(1, caller.Get<byte>("ResultType")); Assert.Equal(41, caller.Record("Result").Records("Elements")[0].Get<int>("Value"));
        project.Record("BaseFrame")["Script"].Value = Str("not-a-live-page.lsb");
        using var fresh = new LmVm(source); fresh.AttachSaves(store); Assert.True(fresh.LoadGame(0));
        Assert.Equal(1, fresh.StackDepth); fresh.Update(11); Assert.Equal(42, fresh.Expressions.Evaluator.Evaluate("answer").AsInt());
    }
    [Fact]
    public void SuspendedTextWaitAndGlyphNotificationSurviveNativeStream()
    {
        var source = new MemoryScriptSource(); var word = new TpWord(); word.Glyphs.Add(new EventGlyph(Str("MESEND")));
        source.Add("main.lsb", Script(Call("sub.lsb", ""))); source.Add("sub.lsb", Script(ExecutionTests.Text(word, true)));
        using var vm = new LmVm(source); var mes = vm.Scene.Create("message", SceneObjectKind.Message);
        mes.Set(PropertyType.PR_ONNOTIFY, "notify.lsb"); mes.Set(PropertyType.PR_ONPLAYSTART, "started.lsb");
        vm.Start("main.lsb"); vm.Update(0);
        var slot = SaveDataCodec.ReadGame(SaveDataCodec.Write(vm.CaptureGame()), new() { ResolveCommand = (_, _) => SaveCommandKind.TextIns });
        Assert.Equal(1, slot.Record("Project").Record("CommandState").Get<byte>("Flag0"));
        var scene = slot.Record("Scene"); Assert.Equal(1, scene.Record("Base0").Records("Children")[0].Record("TextPlayback").Get<byte>("Native_080"));
        var queued = Assert.Single(scene.Records("PendingEvents")); Assert.Equal(101, queued.Get<byte>("EventType")); Assert.Equal(0, queued.Get<int>("CallDepth"));
        mes.Set(PropertyType.PR_ONNOTIFY, ""); Assert.Equal(0, vm.CaptureGame().Record("Scene").Record("Base0").Records("Children")[0].Record("TextPlayback").Get<byte>("Native_080"));
    }
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void SuspendedNativeTextWaitFlagDecidesIfNextCommandCanRun(byte flag, int expected)
    {
        var word = new TpWord(); word.Glyphs.Add(new CharacterGlyph(Str("a")));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Variable("done", OperandType.Integer, VariableScope.Global, "0"), ExecutionTests.Text(word, true), Calc("done = 1")));
        using var vm = new LmVm(scripts); vm.Start("main.lsb"); vm.Update(0); vm.SaveGame(2, "native");
        var store = vm.Saves!; store.File.Entries.RemoveAll(e => e.Name == "LMPLAYER_VM_2");
        store.File.Entries.Single(e => e.Name == "GAMESAVEDATA2").Record!.Record("Project").Record("CommandState")["Flag0"].Value = flag;
        using var fresh = new LmVm(scripts); fresh.AttachSaves(store); Assert.True(fresh.LoadGame(2)); fresh.Update(0);
        Assert.Equal(expected, fresh.Expressions.Evaluator.Evaluate("done").AsInt());
    }
    [Fact]
    public void TextResumeDoesNotReplayEventsAndHistoryContainsResolvedNameNewline()
    {
        var text = new TpWord();
        text.Glyphs.Add(new VariableGlyph(true) { Expression = Str("DBDirectGetStr(\"names\",\"key\",\"a\",FALSE,FALSE,\"name\",\"\")") });
        text.Glyphs.Add(new CharacterGlyph(Str("a")) { TextSpeed = 50 });
        text.Glyphs.Add(new EventGlyph(Str("EVENT")));
        text.Glyphs.Add(new CharacterGlyph(Str("b")) { TextSpeed = 50 });
        var source = new MemoryScriptSource(); source.Add("main.lsb", Script(ExecutionTests.Text(text, true)));
        source.Add("notify.lsb", Script(Calc("events = events + 1")));
        using var vm = new LmVm(source);
        vm.Expressions.Variables.Declare("events", OperandType.Integer, VariableScope.Global, () => 0);
        vm.Expressions.Database.Create("names", false); vm.Expressions.Database.Active!.LoadTsv("key\tname\r\na\tAlice\\n", vm.Expressions.Bytes);
        vm.Scene.Create("message", SceneObjectKind.Message); vm.SetProperty("message", PropertyType.PR_ONNOTIFY, "notify.lsb");
        vm.Start("main.lsb"); vm.Update(0); vm.Update(1); vm.Update(50);
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("events").AsInt());
        vm.SaveGame(0, "text");
        vm.Update(51); vm.Update(100);
        Assert.Equal("Alice\r\nab", Assert.Single(vm.History).Text);
        Assert.Single(vm.ReadMarks);
        vm.LoadGame(0); vm.Update(101); vm.Update(150);
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("events").AsInt());
        Assert.Equal("Alice\r\nab", Assert.Single(vm.History).Text);
        Assert.Single(vm.ReadMarks);
    }
    [Fact]
    public void GameSaveCommandContinuesAtNextInstructionAndCallsSymbolicAfterLoadTarget()
    {
        var source = new MemoryScriptSource();
        source.Add("main.lsb", Script(Variable("value", OperandType.Integer, VariableScope.Global, "1"),
            Command(CommandType.GameSave, ("No", ExpressionParser.Parse("2")), ("Caption", ExpressionParser.Parse("\"test\"")), ("Page", Str("after.lsb:entry")), ("Label", 0u)),
            Calc("value = value + 1"), Wait("TRUE", 100)));
        source.Add("after.lsb", Script(Calc("value = 999"), Label("entry"), Calc("value = value + 10")));
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0);
        Assert.Equal(2, vm.Expressions.Evaluator.Evaluate("value").AsInt());
        var native = vm.Saves!.File.Entries.Single(e => e.Name == "GAMESAVEDATA2").Record!;
        Assert.Equal("after.lsb", native.Text("AfterLoadScript")); Assert.Equal(1, native.Get<int>("AfterLoadLabel"));
        Assert.True(vm.LoadGame(2)); vm.Update(1);
        Assert.Equal(12, vm.Expressions.Evaluator.Evaluate("value").AsInt());
        Assert.Equal("test", vm.GetSaveCaption(2));
    }
    [Fact]
    public void SaveResourcesKeepPrefixAndGameDirectoryIsNeverWritten()
    {
        var game = Scratch(); var saves = Scratch(); var encoding = new LmEncoding();
        var original = new SaveDatFile(); original.Entries.Add(new() { Name = "save:screen.gal", Data = [1, 2, 3] }); original.Write(Path.Combine(game, "save.dat"));
        var hash = SHA256.HashData(File.ReadAllBytes(Path.Combine(game, "save.dat")));
        using var files = GameFileSystem.Open(game, saveDirectory: saves);
        using var vm = new LmVm(new MemoryScriptSource()) { Files = files }; vm.AttachSaves(new(encoding, saves, game));
        Assert.Equal(new byte[] { 1, 2, 3 }, files.ReadAllBytes("save:screen.gal"));
        files.WriteAllBytes("mem:capture.gal", [4, 5]);
        Assert.True(vm.Expressions.Evaluator.Evaluate("CopyFile(\"mem:capture.gal\",\"save:new.gal\")").AsBool());
        Assert.Equal(new byte[] { 4, 5 }, files.ReadAllBytes("save:new.gal"));
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(Path.Combine(game, "save.dat"))));
        var gameChildSave = new VmSaveStore(encoding, Path.Combine(game, "saves"), game);
        Assert.Equal(Path.Combine(game, "saves", "save.dat"), gameChildSave.Path);
        Assert.NotEqual(VmSaveStore.DefaultDirectory(game), VmSaveStore.DefaultDirectory(saves));
        var saved = SaveDatFile.Read(Path.Combine(saves, "save.dat"));
        Assert.Contains(saved.Entries, e => e.Name == "save:new.gal");
        Assert.DoesNotContain(saved.Entries, e => e.Name.StartsWith("mem:", StringComparison.Ordinal));
    }
    [Theory]
    [InlineData("title-menu")]
    [InlineData("after-title")]
    [InlineData("dialogue")]
    public void SampleFreshVmSaveRoundTripsAtMultipleExecutionPoints(string point)
    {
        var game = TestResources.SampleGameDirectory; var directory = Scratch();
        using var files = GameFileSystem.Open(game, saveDirectory: directory);
        using var vm = LmVm.FromGame(files);
        var started = false; var reached = false;
        vm.Diagnostics.Trace += e => { if (e.Kind == "choice" && e.Detail == "スタート") started = true; };
        for (var now = 0; vm.InstructionCount < 70000 && now < 90000; now += 16)
        {
            if (now % 160 == 0) vm.AutoInput();
            vm.Update(now);
            Assert.NotEqual(VmState.Faulted, vm.State);
            var titleMenu = vm.Scene.Objects.Any(o => !vm.Scene.InCabinet(o) && o.MenuItems.Any(i => i.Name == "スタート") && o.Get(PropertyType.PR_VISIBLE).AsBool());
            reached = point switch
            {
                "title-menu" => titleMenu,
                "after-title" => started && !titleMenu,
                _ => started && vm.Scene.Objects.Any(o => o.TextPlayback is { VisibleText.Length: > 0, Origin.Script: "00000001.lsb" } && !vm.Scene.InCabinet(o))
            };
            if (reached) break;
        }
        Assert.True(reached, $"Did not reach {point} at {vm.Location}.");
        File.WriteAllText(Path.Combine(directory, "checkpoint.txt"), $"{point}: steps={vm.InstructionCount} now={vm.Now} location={vm.Location}");
        var expected = vm.GetSaveFingerprint(); vm.SaveGame(0, "sample");
        using var freshFiles = GameFileSystem.Open(game, saveDirectory: directory);
        using var fresh = LmVm.FromGame(freshFiles);
        Assert.True(fresh.LoadGame(0)); Assert.Equal(expected, fresh.GetSaveFingerprint());
        for (var now = 0; now < 3000; now += 16) { if (now % 160 == 0) fresh.AutoInput(); fresh.Update(now); }
        Assert.Empty(fresh.Diagnostics.Errors);
    }
    [Fact]
    public void OfficialNativeStatusAndGlyphLayoutResumeWithoutReplayingConsumedEvents()
    {
        var game = Path.Combine(TestResources.OfficialDirectory, "mes-control", "runimage");
        var directory = Path.Combine(TextHistoryTests.Evidence(), "official-test", Guid.NewGuid().ToString("N"));
        using var files = GameFileSystem.Open(game, saveDirectory: directory);
        using var vm = LmVm.FromGame(files);
        Assert.NotEmpty(vm.GetSaveCaption(0));
        Assert.Equal(18, vm.Expressions.Variables.Entries.Count(e => e.Scope == VariableScope.Status));
        Assert.True(vm.LoadGame(0));
        var message = Assert.Single(vm.Scene.Objects, o => o.TextPlayback is not null);
        Assert.Equal(28, message.TextPlayback!.PageIndex); Assert.Equal(29, message.TextPlayback.PageCount);
        Assert.Contains("無論", message.TextPlayback.VisibleText, StringComparison.Ordinal);
        Assert.False(message.TextPlayback.Playing); Assert.NotEmpty(vm.History); Assert.True(vm.HistoryCount > 0);
        var batches = new List<VmTraceEntry>(); vm.Diagnostics.Trace += e => { if (e.Kind == "batch") batches.Add(e); };
        for (var now = 0; now < 4000; now += 16) { if (now % 160 == 0) vm.AutoInput(); vm.Update(now); }
        Assert.Empty(vm.Diagnostics.Errors);
        Assert.DoesNotContain(batches, b => b.Location?.Instruction == 7 && b.Location.Script == "00000001.lsb");
        Assert.True(vm.PageCount > 0);
    }
}
