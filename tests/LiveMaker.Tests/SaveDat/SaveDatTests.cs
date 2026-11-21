using System.Text;
using LiveMaker.Core.Cinema;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Text;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.SaveDat;

public sealed class SaveDatTests
{
    [Fact]
    public void Version202TracksHaveNoOuterCountAndUsePropertySpecificWireTypes()
    {
        var game = SaveDataCodec.CreateGame(); game["Version"].Value = 202;
        var component = SaveDataCodec.CreateComponent(4, 202); component["Source"].Value = LsbString.FromText("two.lcm", LmEncoding.Cp932);
        game.Record("Scene").Record("Base0").Records("Children").Add(component);
        var history = SaveDataCodec.CreateHistory(202); game.Records("Histories").Add(history);
        string[] newFields = ["TpWord_0AC", "TpWord_0A8", "Group_024", "Group_028"];
        for (int i = 0; i < newFields.Length; i++) history[newFields[i]].Value = 631 + i;
        using var wire = new MemoryStream(); using var w = new BinaryWriter(wire, Encoding.ASCII, true);
        w.Write(4); w.Write((int)CinemaProperty.COP_STARTX); w.Write(-71); w.Write((int)CinemaProperty.COP_BACKSIDE); w.Write((byte)1);
        w.Write((int)CinemaProperty.COP_ENDANGLE); w.Write(1.75); w.Write((int)CinemaProperty.COP_NAME); w.Write(3); w.Write("new"u8);
        w.Write(0); // the second track has no overrides
        component.Record("CinemaTracks").Fields.Add(new("fixture", SaveStorage.FixedBytes, wire.ToArray(), (int)wire.Length));
        var bytes = SaveDataCodec.Write(game); Assert.Throws<InvalidDataException>(() => SaveDataCodec.ReadGame(bytes));
        var parsed = SaveDataCodec.ReadGame(bytes, new() { ResolveTrackCount = path => { Assert.Equal("two.lcm", path); return 2; } });
        var tracks = parsed.Record("Scene").Record("Base0").Records("Children")[0].Record("CinemaTracks");
        var props = tracks.Records("0"); Assert.Equal(-71, props[0].Get<int>("Value")); Assert.Equal(1.75, BitConverter.ToDouble(props[2].Get<byte[]>("Value")));
        Assert.Equal("new", props[3].Text("Value")); Assert.Empty(tracks.Records("1")); Assert.Equal(bytes, SaveDataCodec.Write(parsed));
        Assert.Equal([631, 632, 633, 634], newFields.Select(parsed.Records("Histories")[0].Get<int>).ToArray());
    }
    [Fact]
    public void FeedbackCinemaSlotRebuildsEveryByteAndKeepsPerInstanceChanges()
    {
        var kit = Environment.GetEnvironmentVariable("LM_STEP4_FEEDBACK_KIT"); if (string.IsNullOrEmpty(kit)) Assert.Skip("Set LM_STEP4_FEEDBACK_KIT for the native capture.");
        var path = Path.Combine(kit, "results/steps/cinema/20261117-030446782/native/saves/save.dat");
        using var archive = VfArchive.Open(path); var bytes = archive.Read("GAMESAVEDATA33");
        var slot = SaveDataCodec.ReadGame(bytes, new() { ResolveTrackCount = name => LiveMaker.Core.Formats.Lcm.LcmReader.Read(File.ReadAllBytes(Path.Combine(kit, "loose", name))).Tracks.Count });
        Assert.Equal(bytes, SaveDataCodec.Write(slot));
        var stage = slot.Record("Scene").Record("Base0").Records("Children").Single(c => c.Text("Name") == "stage");
        var a = stage.Records("Children").Single(c => c.Text("Name") == "cinema_a").Record("CinemaTracks");
        var b = stage.Records("Children").Single(c => c.Text("Name") == "cinema_b").Record("CinemaTracks");
        Assert.Contains(a.Fields.SelectMany(f => (List<SaveRecord>)f.Value), p => p.Get<int>("Property") == (int)CinemaProperty.COP_NAME && p.Text("Value") == "renamed");
        Assert.All(b.Fields, f => Assert.Empty((List<SaveRecord>)f.Value));
        using var files = GameFileSystem.Open(Path.Combine(kit, "loose"));
        using var vm = LiveMaker.Core.Vm.LmVm.FromGame(files); var store = new LiveMaker.Core.Vm.VmSaveStore(new());
        store.File.Entries.Add(new() { Name = "GAMESAVEDATA33", Data = bytes }); vm.AttachSaves(store); Assert.True(vm.LoadGame(33));
        Assert.Equal("renamed", vm.Scene.Find("cinema_a")!.Cinema!.Timeline.Document.Tracks[0].Name);
        Assert.Equal("chara", vm.Scene.Find("cinema_b")!.Cinema!.Timeline.Document.Tracks[0].Name);
        vm.SetProperty("cinema_b", PropertyType.PR_SOURCE, "color.gal");
        var fresh = vm.Scene.Create("another", LiveMaker.Core.Vm.SceneObjectKind.Cinema); vm.SetProperty(fresh.Name, PropertyType.PR_SOURCE, "named.lcm");
        var written = SaveDataCodec.ReadGame(SaveDataCodec.Write(vm.CaptureGame()), new() { ResolveTrackCount = _ => 2 });
        Assert.Equal(202, written.Get<int>("Version"));
        Assert.All(written.Record("Scene").Record("Base0").Records("Children").Single(c => c.Text("Name") == "another").Record("CinemaTracks").Fields,
            f => Assert.Empty((List<SaveRecord>)f.Value));
    }
    [Fact]
    public void OfficialSaveParsesEveryByteAndRebuildsIdentically()
    {
        var path = Path.Combine(TestResources.OfficialDirectory, "mes-control", "runimage", "save.dat");
        var save = SaveDatFile.Read(path, new SaveReadOptions
        {
            ResolveCommand = (script, pc) =>
            {
                Assert.Equal("00000001.lsb", script);
                Assert.Equal(7, pc);
                return SaveCommandKind.TextIns;
            }
        });
        Assert.Equal(2, save.Entries.Count);
        var game = save.Entries.Single(e => e.Name == "GAMESAVEDATA0").Record!;
        var status = save.Entries.Single(e => e.Name == "STATUSSAVEDATA").Record!;
        Assert.Equal(18281, game.Length);
        Assert.Equal(2783, status.Length);
        Assert.Equal(138, game.Get<int>("Version"));
        Assert.Equal(73, game.Records("Variables").Count);
        Assert.Equal(18, status.Records("Variables").Count);
        Assert.All(status.Records("Variables"), v => Assert.Equal(1, v.Get<byte>("Persistent")));
        Assert.All(game.Records("Variables"), v => Assert.Equal(0, v.Get<byte>("Persistent")));
        Assert.Equal(5, status.Records("ReadMarks").Count);
        var scene = game.Record("Scene");
        Assert.Equal(640, scene.Get<int>("Width"));
        Assert.Equal(480, scene.Get<int>("Height"));
        var cabinet = scene.Record("Base0").Records("Children").Single(x => x.Text("Name") == "キャビネット");
        Assert.Equal(27, cabinet.Get<byte>("Type"));
        Assert.Equal(3, cabinet.Records("Children").Count);
        Assert.Equal(3, scene.Records("NonVisualComponents").Count);
        Assert.Equal(2, game.Records("Histories").Count);
        Assert.Equal("01. 05/04/11 10:08 成夫　「無論！」", save.GetCaption(0));
        Assert.Empty(save.GetCaption(31));
        var command = game.Record("Project").Record("CommandState");
        Assert.Equal("メッセージボックス", command.Text("Component"));
        var frame = game.Record("Project").Record("BaseFrame");
        var nested = SaveDataCodec.ReadCommandState(frame.Get<byte[]>("CommandStateBytes"), SaveCommandKind.TextIns);
        Assert.Equal(command.Text("Component"), nested.Text("Component"));
        using var original = VfArchive.Open(path);
        foreach (var entry in save.Entries) Assert.Equal(original.Read(entry.Name), entry.GetBytes());
        using var directory = new SaveDirectory();
        save.Write(directory.File("roundtrip.dat"));
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(directory.File("roundtrip.dat")));
        Assert.Throws<InvalidDataException>(() => SaveDatFile.Read(path));
    }

    [Fact]
    public void StatusKeepsArraysReferencesExtendedPrecisionAndNoncanonicalBytes()
    {
        var bytes = NativeSaveFixture.Status();
        var status = SaveDataCodec.ReadStatus(bytes);
        Assert.Equal(5, status.Records("Variables").Count);
        var integer = status.Records("Variables")[0];
        Assert.Equal(-42, integer.Record("Value").Records("Elements")[0].Get<int>("Value"));
        Assert.Equal(2, integer.Record("Value").Records("Dimensions").Count);
        var floating = status.Records("Variables")[1].Record("Value").Records("Elements")[0].Get<Extended80>("Value");
        Assert.Equal(NativeSaveFixture.ExtendedBytes, floating.RawBytes.ToArray());
        Assert.Equal(0xff, status.Records("Variables")[2].Record("Value").Records("Elements")[0].Get<byte>("Value"));
        Assert.Equal("≒", status.Records("Variables")[3].Record("Value").Records("Elements")[0].Text("Value"));
        Assert.Equal("array", status.Records("Variables")[4].Record("Value").Text("TargetName"));
        Assert.Equal(bytes, SaveDataCodec.Write(status));
        integer.Record("Value").Records("Elements")[0]["Value"].Value = 99;
        var changed = SaveDataCodec.ReadStatus(SaveDataCodec.Write(status));
        Assert.Equal(99, changed.Records("Variables")[0].Record("Value").Records("Elements")[0].Get<int>("Value"));
        Assert.Single(status.Record("Database").Records("Tables"));
    }

    [Theory]
    [InlineData(138)]
    [InlineData(200)]
    public void NativeSnapshotsPreserveCabinetObjectsAndTypedVariableState(int version)
    {
        var bytes = NativeSaveFixture.Game(version);
        var slot = SaveDataCodec.ReadGame(bytes);
        var cabinet = Assert.Single(slot.Record("Scene").Record("Base0").Records("Children"));
        Assert.Equal("cabinet", cabinet.Text("Name"));
        var image = Assert.Single(cabinet.Records("Children"));
        Assert.Equal("picture.gal", image.Text("Source"));
        if (version == 200)
        {
            Assert.Equal(NativeSaveFixture.ExtendedBytes, image.Get<Extended80>("ZoomX").RawBytes.ToArray());
            var pushed = Assert.Single(slot.Records("VariableStack"));
            Assert.Equal("before", Assert.Single(pushed.Records("Variables")).Record("Value").Records("Elements")[0].Text("Value"));
        }
        else Assert.Equal(256, image.Get<int>("ZoomX"));
        Assert.Equal(3, slot.Record("Scene").Records("NonVisualComponents").Count);
        Assert.Single(slot.Record("Scene").Records("PendingEvents"));
        Assert.Equal(bytes, SaveDataCodec.Write(slot));
        image["Source"].Value = LsbString.FromText("別名.gal", LmEncoding.Cp932);
        Assert.Equal("別名.gal", SaveDataCodec.ReadGame(SaveDataCodec.Write(slot)).Record("Scene")
            .Record("Base0").Records("Children")[0].Records("Children")[0].Text("Source"));
    }

    [Theory]
    [InlineData(SaveCommandKind.Wait)]
    [InlineData(SaveCommandKind.Flip)]
    [InlineData(SaveCommandKind.MovieStop)]
    [InlineData(SaveCommandKind.TextIns)]
    public void UntaggedCommandSnapshotsUseExplicitScriptMetadata(SaveCommandKind kind)
    {
        var bytes = NativeSaveFixture.Command(kind);
        var command = SaveDataCodec.ReadCommandState(bytes, kind);
        Assert.Equal(bytes, SaveDataCodec.Write(command));
        Assert.Throws<InvalidDataException>(() => SaveDataCodec.ReadCommandState(bytes[..^1], kind));
    }

    [Fact]
    public void ArchiveEditsKeepOtherEntriesAndArbitrarySlotNumbers()
    {
        using var directory = new SaveDirectory();
        var file = new SaveDatFile();
        file.Entries.Add(new SaveDatEntry { Name = "STATUSSAVEDATA", Record = SaveDataCodec.ReadStatus(NativeSaveFixture.Status()) });
        file.Entries.Add(new SaveDatEntry { Name = "GAMESAVEDATA12345", Record = SaveDataCodec.ReadGame(NativeSaveFixture.Game(200)) });
        file.Entries.Add(new SaveDatEntry { Name = "save:__savescr12345.gal", Data = [1, 2, 3], Compression = VfCompressionMethod.EncryptedZlib });
        file.Write(directory.File("first.dat"));
        var restored = SaveDatFile.Read(directory.File("first.dat"));
        restored.Entries[1].Record!["Caption"].Value = LsbString.FromText("変更", LmEncoding.Cp932);
        restored.Write(directory.File("second.dat"));
        var second = SaveDatFile.Read(directory.File("second.dat"));
        Assert.Equal("変更", second.GetCaption(12345));
        Assert.Equal(new byte[] { 1, 2, 3 }, second.Entries[2].Data);
        Assert.Equal(file.Entries[0].GetBytes(), second.Entries[0].GetBytes());
        using var firstVf = VfArchive.Open(directory.File("first.dat"));
        using var secondVf = VfArchive.Open(directory.File("second.dat"));
        Assert.Equal(firstVf.ReadRaw(firstVf.GetEntry("save:__savescr12345.gal")), secondVf.ReadRaw(secondVf.GetEntry("save:__savescr12345.gal")));
        second.Entries[2].Data = [4, 5, 6, 7];
        second.Write(directory.File("third.dat"));
        Assert.Equal(new byte[] { 4, 5, 6, 7 }, SaveDatFile.Read(directory.File("third.dat")).Entries[2].Data);
        Assert.Throws<IOException>(() => second.Write(directory.File("second.dat")));
    }

    [Fact]
    public void MalformedAndUnsupportedDataIsNotAcceptedAsPartialSuccess()
    {
        var status = NativeSaveFixture.Status();
        Assert.Throws<InvalidDataException>(() => SaveDataCodec.ReadStatus(status[..^1]));
        Assert.Throws<InvalidDataException>(() => SaveDataCodec.ReadStatus((byte[])[.. status, 0]));
        var bad = (byte[])status.Clone();
        bad.AsSpan(9, 4).Fill(0xff);
        Assert.Throws<InvalidDataException>(() => SaveDataCodec.ReadStatus(bad));
        bad = (byte[])status.Clone(); bad[13] = 0x7f;
        Assert.Throws<InvalidDataException>(() => SaveDataCodec.ReadStatus(bad));
        var game = NativeSaveFixture.Game(200); game[0] = 201;
        Assert.Throws<NotSupportedException>(() => SaveDataCodec.ReadGame(game));
        Assert.Throws<InvalidDataException>(() => SaveDataCodec.ReadGame(NativeSaveFixture.Game(200), new SaveReadOptions { MaximumDepth = 2 }));
        var record = SaveDataCodec.ReadStatus(status);
        record["Signature"].Value = new byte[8];
        Assert.Throws<InvalidDataException>(() => SaveDataCodec.Write(record));
    }

    private sealed class SaveDirectory : IDisposable
    {
        private readonly string path = TestArtifacts.DirectoryFor("savedat-tests/" + Guid.NewGuid().ToString("N"));
        public SaveDirectory() => Directory.CreateDirectory(path);
        public string File(string name) => Path.Combine(path, name);
        public void Dispose() => Directory.Delete(path, recursive: true);
    }
}

// Hand-built native wire fixtures based on the IDA writers, not generated by SaveDataCodec.
internal static class NativeSaveFixture
{
    internal static readonly byte[] ExtendedBytes = [0x01, 0, 0, 0, 0, 0, 0, 0x80, 0xff, 0x3f];

    private static byte[] Make(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        write(writer);
        return stream.ToArray();
    }
    private static void S(BinaryWriter w, string text)
    {
        var bytes = LmEncoding.Cp932.GetBytes(text); w.Write(bytes.Length); w.Write(bytes);
    }
    private static void Z(BinaryWriter w, int bytes) => w.Write(new byte[bytes]);

    internal static byte[] Status() => Make(w =>
    {
        w.Write("Status103"u8); w.Write(5);
        w.Write((byte)1); S(w, "array"); w.Write(2); w.Write(2); w.Write(1); w.Write(2); w.Write(-42); w.Write(7); Flags(w);
        w.Write((byte)2); S(w, "float"); w.Write(0); w.Write(1); w.Write(ExtendedBytes); Flags(w);
        w.Write((byte)3); S(w, "bool"); w.Write(0); w.Write(1); w.Write((byte)0xff); Flags(w);
        w.Write((byte)4); S(w, "duplicate"); w.Write(0); w.Write(1); w.Write(2); w.Write(new byte[] { 0x87, 0x90 }); Flags(w);
        w.Write((byte)0); S(w, "reference"); w.Write(0); S(w, "array[0]"); S(w, "array"); w.Write((byte)1); w.Write(0); Flags(w);
        w.Write(1); S(w, "test.lsb"); w.Write(2); w.Write(3); w.Write(3); w.Write(0); w.Write(1);
        S(w, "test.lsb"); w.Write(3); w.Write(1); S(w, "message"); w.Write((byte)1);
        w.Write(100); w.Write(1); w.Write((byte)0); S(w, "table"); w.Write((byte)1);
        w.Write(2); w.Write(4); S(w, "number"); w.Write((byte)1); w.Write(8); S(w, "text"); w.Write((byte)4);
        w.Write(1); w.Write(42); w.Write(new byte[] { 0x41, 0, 0xfe, 0, 0, 0, 0, 0 }); w.Write(0);
    });
    private static void Flags(BinaryWriter w) { w.Write((byte)1); w.Write((byte)0); w.Write(-1); w.Write((byte)0); }

    internal static byte[] Command(SaveCommandKind kind) => Make(w =>
    {
        w.Write("live100"u8);
        if (kind == SaveCommandKind.Wait) { w.Write(1234); w.Write(500); w.Write((byte)1); }
        else if (kind == SaveCommandKind.Flip) { w.Write((byte)1); w.Write((byte)0); }
        else { S(w, "message"); w.Write((byte)1); w.Write((byte)0); }
    });

    internal static byte[] Game(int version) => Make(w =>
    {
        w.Write(version); S(w, "caption"); S(w, "after.lsb"); w.Write(7);
        w.Write(640); w.Write(480); w.Write(0);
        Control(w, "\u0001BASE0", () =>
        {
            w.Write(1); w.Write((byte)27); Control(w, "cabinet", () =>
            {
                w.Write(1); w.Write((byte)8); Control(w, "image");
                w.Write(255);
                if (version == 200) { w.Write(ExtendedBytes); w.Write(ExtendedBytes); w.Write((byte)0); }
                else { w.Write(256); w.Write(0); }
                Z(w, 3);
                if (version == 200) { w.Write(ExtendedBytes); Z(w, 8); w.Write(128); } else w.Write(256);
                Z(w, 13); w.Write(0); Z(w, 2); S(w, "picture.gal"); S(w, ""); S(w, "");
            });
        });
        Control(w, "\u0001BASE1");
        w.Write(3);
        w.Write((byte)15); Base(w, "timer"); S(w, "tick.lsb"); w.Write(50); w.Write(new byte[] { 1, 1, 0 });
        w.Write((byte)17); Base(w, "sound"); S(w, "sound.ogg"); Z(w, 5); w.Write(0); w.Write(100); w.Write(25); w.Write(0); w.Write((byte)3); S(w, ""); Z(w, 2); w.Write(1000);
        w.Write((byte)26); Base(w, "motion"); S(w, "image"); w.Write(4); w.Write(ExtendedBytes); w.Write(400); w.Write(2); w.Write(ExtendedBytes); w.Write(99); w.Write((byte)1);
        w.Write(1); S(w, "event.lsb"); S(w, "image"); w.Write((byte)33); w.Write(2); w.Write(2); S(w, "A"); S(w, "B"); S(w, "image");
        w.Write(0); // History groups.
        S(w, "main.lsb"); w.Write(13); Z(w, 6); S(w, "image"); w.Write(1); S(w, "argument");
        S(w, ""); w.Write(0); Z(w, 6); w.Write(0); S(w, ""); w.Write(0); w.Write((byte)0);
        w.Write(0); w.Write(2); // Call frames and wait mode.
        w.Write(0); // Ordinary variables.
        w.Write(50); S(w, ""); S(w, "saved caption"); w.Write(0); S(w, "");
        if (version == 200)
        {
            w.Write(1); w.Write(1); w.Write(4); S(w, "pushed"); w.Write(0); w.Write(1); S(w, "before");
        }
        w.Write(100); w.Write(0); S(w, "");
    });

    private static void Base(BinaryWriter w, string name) { S(w, name); Z(w, 8); S(w, ""); }
    private static void Control(BinaryWriter w, string name, Action? children = null)
    {
        Base(w, name); Z(w, 24 + 1 + 16 + 16 + 1 + 1 + 4 + 16 + 1);
        for (var i = 0; i < 10; i++) S(w, "");
        w.Write((byte)0);
        for (var i = 0; i < 5; i++) S(w, "");
        if (children is null) w.Write(0); else children();
    }
}
