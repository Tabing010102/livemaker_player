using System.Text;
using System.Text.Json.Nodes;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lmt;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsc;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Host;
using LiveMaker.Core.Text;
using LiveMaker.Core.Verification;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Verification;

public sealed class VerificationTests
{
    private static LsbString Text(string text) => LsbString.FromText(text, LmEncoding.Cp932);

    [Fact]
    public void EveryGeneratedNativeArchiveContainsTypedPagesIncludingCasesFocusAndOfficial()
    {
        string sample = TestResources.SampleGameDirectory, official = TestResources.OfficialDirectory;
        string root = TestArtifacts.DirectoryFor("verification/native-headers-" + Guid.NewGuid().ToString("N"));
        try
        {
            string prefix = Path.Combine(root, "runtime-prefix.bin"), kit = Path.Combine(root, "kit");
            using (var input = File.OpenRead(Path.Combine(sample, "Game.exe")))
            { var bytes = new byte[1_977_856]; input.ReadExactly(bytes); File.WriteAllBytes(prefix, bytes); }
            // Archive/diagnostic placement only. This fixture is never loaded as a DLL.
            string logger = Path.Combine(root, "logger.dll"); byte[] loggerBytes = "synthetic diagnostic copy fixture"u8.ToArray();
            File.WriteAllBytes(logger, loggerBytes);
            var manifest = VerificationKitBuilder.Build(new(kit, prefix, sample, official, ModernRuntimePath: prefix, NativeLogPath: logger));
            var executables = Directory.GetFiles(kit, "Verify.exe", SearchOption.AllDirectories);
            Assert.Equal(manifest.EntryPoints.Count + manifest.FocusVariants.Count + 2, executables.Length);
            foreach (string executable in executables)
            {
                Assert.Equal(loggerBytes, File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(executable)!, "LiveLog.dll")));
                using var map = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(executable)!, "command-map.json")));
                using var archive = VfArchive.Open(executable);
                var project = LpbProject.Read(archive.Read(archive.Entries.Single(e => e.Name == "live.lpb")), LmEncoding.Cp932);
                Assert.Equal(project.Write(), project.WriteLinked(archive.Entries.Select(e => e.Name)));
                if (executable.Contains("official-mes-control", StringComparison.Ordinal))
                    Assert.Equal("ノベルシステム\\■終了時.lsb", project.ExitScript!.Text);
                foreach (var lpm in archive.Entries.Where(e => e.Name is "probe.lpm" or "repeat.lpm"))
                    Assert.Equal(200, LiveMaker.Core.Formats.Lpm.LpmReader.Read(archive.Read(lpm)).Version);
                var scripts = archive.Entries.Where(e => e.Name.EndsWith(".lsb", StringComparison.OrdinalIgnoreCase)).ToArray();
                Assert.All(archive.Entries.Where(e => Path.GetExtension(e.Name).ToLowerInvariant() is ".ogg" or ".wav"),
                    e => Assert.Equal(VfCompressionMethod.None, e.CompressionMethod));
                Assert.NotEmpty(scripts);
                foreach (var entry in scripts)
                {
                    var bytes = archive.Read(entry, verifyChecksum: true);
                    var mapped = map.RootElement.GetProperty("scripts").GetProperty(GamePath.Normalize(entry.Name));
                    var decoded = LsbScript.Read(bytes, LmEncoding.Cp932);
                    Assert.Equal(decoded.Commands.Count, mapped.GetArrayLength());
                    foreach (var command in decoded.Commands)
                    {
                        Assert.Equal(command.LineNumber, mapped[command.Index].GetProperty("line").GetUInt32());
                        Assert.Equal(command.Type.ToString(), mapped[command.Index].GetProperty("type").GetString());
                    }
                    Assert.Equal(117U, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes));
                    Assert.True(bytes[4] is >= 1 and <= 4, $"{executable}:{entry.Name} has ParamType {bytes[4]}.");
                    if (!executable.Contains("official-mes-control", StringComparison.Ordinal))
                    {
                        var script = decoded;
                        foreach (var type in NativeComponentProperties.Commands)
                        {
                            Assert.True(NativeComponentProperties.ForCommand(type).All(script.ComponentProperties(type).Contains),
                                $"{executable}:{entry.Name} has a partial {type} mask.");
                            Assert.Empty(script.ComponentProperties(type).Except(NativeComponentProperties.ObservedForCommand(type)));
                        }
                    }
                }
            }
            foreach (string source in Directory.GetFiles(Path.Combine(kit, "loose"), "*.lsc"))
                Assert.Equal("1", System.Xml.Linq.XDocument.Load(source).Root!.Element("ParamType")!.Value);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void LpbLinkerRejectsSourceNamesAndMissingPagesWithoutRewritingStatusStrings()
    {
        LpbProject Project(string initial, string exit) => new()
        {
            Version = 117, ProjectName = Text("links"), Width = 640, Height = 480, SecondaryWidth = 640, SecondaryHeight = 480,
            InitialScript = Text(initial), ExitScript = Text(exit), ProjectDirectory = Text(""),
            Flag2 = 0, AudioFormats = Text(""), Flag3 = 0, Flag4 = 0, Flag5 = 0, InsertDiskPrompt = Text(""), ExitPrompt = Text("")
        };
        var project = Project("main.lsb", "exit.lsc");
        project.SystemSettings.Add(new(Text("ordinary"), new Operand.String(Text("not-a-page.lsc"))));
        Assert.Throws<InvalidDataException>(() => project.WriteLinked(["main.lsb", "exit.lsb"]));
        Assert.Throws<InvalidDataException>(() => project.WriteLinked(["main.lsb", "exit.lsc"]));
        Assert.Throws<InvalidDataException>(() => project.WriteLinked(["exit.lsc"]));
        var valid = Project("MAIN.lsb", "");
        valid.SystemSettings.AddRange(project.SystemSettings);
        var bytes = valid.WriteLinked(["main.lsb"]);
        Assert.Equal("not-a-page.lsc", Assert.IsType<Operand.String>(LpbProject.Read(bytes, LmEncoding.Cp932).SystemSettings.Single().Value).Value.Text);
        Assert.Throws<InvalidDataException>(() => Project("main.lsb", "exit.lsb").WriteLinked(["main.lsb"]));
        Assert.Throws<InvalidDataException>(() => Project("main.lsc", "").WriteLinked(["main.lsc"]));
    }

    [Fact]
    public void SelectedCheckpointRetainsNativeAndStatusBytesAndRemapsOnlyArchiveKeys()
    {
        string root = TestArtifacts.DirectoryFor("verification/selection-" + Guid.NewGuid().ToString("N"));
        try
        {
            var save = new SaveDatFile();
            save.Entries.Add(new() { Name = "STATUSSAVEDATA", Record = SaveDataCodec.CreateStatus() });
            save.Entries.Add(new() { Name = "GAMESAVEDATA14", Record = SaveDataCodec.CreateGame() });
            save.Entries.Add(new() { Name = "GAMESAVEDATA20", Record = SaveDataCodec.CreateGame() });
            save.Entries.Add(new() { Name = "LMPLAYER_VM_14", Data = "opaque-companion"u8.ToArray() });
            save.Entries.Add(new() { Name = "save:required.bin", Data = [7, 8, 9] });
            string input = Path.Combine(root, "input.dat"), output = Path.Combine(root, "selected", "save.dat"); save.Write(input);
            var selection = VerificationSaveInput.SelectSlot(input, output, 14); Assert.Equal(0, selection.TargetSlot);
            using var a = VfArchive.Open(input); using var b = VfArchive.Open(output);
            byte[] Read(VfArchive file, string name) => file.Read(file.Entries.Single(e => e.Name == name));
            Assert.Equal(Read(a, "GAMESAVEDATA14"), Read(b, "GAMESAVEDATA0"));
            Assert.Equal(Read(a, "STATUSSAVEDATA"), Read(b, "STATUSSAVEDATA"));
            Assert.Equal(Read(a, "LMPLAYER_VM_14"), Read(b, "LMPLAYER_VM_0"));
            Assert.Equal(new byte[] { 7, 8, 9 }, Read(b, "save:required.bin"));
            Assert.DoesNotContain(b.Entries, e => e.Name == "GAMESAVEDATA20");
            string kit = Path.Combine(root, "kit"); Directory.CreateDirectory(kit);
            VerificationCatalog.WriteManifest(Path.Combine(kit, "kit-manifest.json"), new(1, "game-context", [], [], []));
            var report = VerificationComparer.Compare(Path.GetDirectoryName(output)!, Path.GetDirectoryName(output)!, kit, Path.Combine(root, "report"), 0, allVariables: true);
            Assert.True(report.Complete); Assert.True(report.Equal); Assert.True(report.ComparedValues >= 4);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void AuthoredNamedCinemaUsesPredecessorTimingAndNativeNamesWithoutEditorAssets()
    {
        var document = LcmReader.Read(VerificationCinemaWriter.Images(false, true), LmEncoding.Cp932);
        Assert.Equal(113, document.Version);
        Assert.Equal(new[] { "chara", "follow" }, document.Tracks.Select(t => t.Name));
        Assert.Equal(999, document.Tracks[1].AuthoredStart);
        Assert.Equal(60, document.GetStartFrame(1));
        Assert.Equal(120, document.DurationFrames);
        Assert.All(document.Tracks, t => Assert.Equal("color.gal", Assert.IsType<CinemaImage>(t.Content).Source));
        var motion = LmtReader.Read(VerificationCinemaWriter.Images(true, false), LmEncoding.Cp932);
        Assert.Equal(112, motion.Version); Assert.Equal(30, motion.DurationFrames);
        Assert.Equal(1, motion.AnchorEnabled);
        var positioned = new LiveMaker.Core.Cinema.MotionSource(new(motion)).EvaluateFrame(10, new(40, 50));
        Assert.Equal(new CinemaPoint(40, 50), positioned.Element!.Pose.Position);
        Assert.Equal("dot.gal", Assert.IsType<CinemaImage>(Assert.Single(motion.Tracks).Content).Source);
        foreach (bool repeat in new[] { false, true })
        {
            var particles = LcmReader.Read(VerificationCinemaWriter.Particles(true, repeat));
            var effect = Assert.IsType<CinemaEffect>(Assert.Single(particles.Tracks).Content);
            Assert.Equal("particle.lmt", effect.Source);
            Assert.Equal(repeat ? (byte)1 : (byte)0, Assert.Single(effect.Fields.Single(f => f.Name == "NativeF8").Bytes));
        }
    }

    [Fact]
    public void SourceCompiledJapaneseTranscodesExplicitlyWithoutMutatingUnicodeIr()
    {
        var script = LscReader.Read(System.Text.Encoding.UTF8.GetBytes("""
            <Page><Version>200</Version><Command>
            <Item Command="VarNew"><Name>名前</Name><Type>4</Type><InitVal>"ソ\\道"</InitVal></Item>
            <Item Command="TextIns"><Text>あソ&lt;EVENT VALUE="通知" END&gt;</Text><Target>"本文"</Target></Item>
            </Command></Page>
            """));
        var unicode = script.Write(); var native = script.Write(LsbFileFormat.Legacy, LmEncoding.Cp932);
        var restored = LsbScript.Read(native, LmEncoding.Cp932);
        Assert.Equal("名前", restored.Commands[0].Get<LsbString>("Name").Text);
        Assert.Equal("あソ", string.Concat(restored.Commands[1].Text!.Glyphs.OfType<CharacterGlyph>().Select(c => c.Character.Text)));
        Assert.Equal("通知", Assert.Single(restored.Commands[1].Text!.Glyphs.OfType<EventGlyph>()).Name);
        Assert.Equal(native, restored.Write()); Assert.Equal(unicode, script.Write());
    }

    [Fact]
    public void LpbVersionGatesPreserveTypedSettingsOriginalBytesAndFolderTail()
    {
        for (uint version = 103; version <= 117; version++)
        {
            var project = new LpbProject
            {
                Version = version, ProjectName = LsbString.FromBytes([0x87, 0x90], LmEncoding.Cp932), Width = 640, Height = 480,
                SecondaryWidth = 800, SecondaryHeight = 600, InitialScript = Text("main.lsb"), ExitScript = Text("exit.lsb"),
                ProjectDirectory = Text("."), Unknown3 = 0xabcdef, Flag1 = 1, Flag2 = 2, AudioFormats = Text(".ogg.mid"),
                Flag3 = 3, Flag4 = 4, Flag5 = 5, InsertDiskPrompt = Text("disk"), ExitPrompt = Text("exit")
            };
            project.SystemSettings.AddRange([new(Text("integer"), new Operand.Integer(-7)), new(Text("float"), new Operand.Float(Extended80.FromDouble(1.25))),
                new(Text("boolean"), new Operand.Boolean(0xff)), new(Text("string"), new Operand.String(Text("ソ")))]);
            var bytes = project.Write([new(Text("images\\"), 2)]);
            var restored = LpbProject.Read(bytes, LmEncoding.Cp932);
            Assert.Equal(bytes, restored.Write()); Assert.Equal(new byte[] { 0x87, 0x90 }, restored.ProjectName.GetBytes());
            Assert.Equal("images\\", Assert.Single(restored.ReadFolders()).Path.Text); Assert.Equal(4, restored.SystemSettings.Count);
        }
    }

    [Fact]
    public void KitManifestUsesVersionOneAndCamelCaseForNestedFields()
    {
        string root = TestArtifacts.DirectoryFor("verification/manifest-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(root, "kit-manifest.json");
            var experiment = VerificationCatalog.Experiments[0];
            VerificationCatalog.WriteManifest(path, new(1, "test", [experiment], [new("file", "digest", 42, "test")], [])
            {
                FocusVariants = [new("focus", 1, 123)], EntryPoints = [new(experiment.Id, "case", false, "missing")]
            });
            var json = JsonNode.Parse(File.ReadAllBytes(path))!;
            Assert.Equal(1, (int)json["version"]!);
            Assert.Equal("test", (string?)json["kitId"]);
            Assert.Equal(experiment.Id, (string?)json["experiments"]![0]!["id"]);
            Assert.Equal("digest", (string?)json["assets"]![0]!["sha256"]);
            Assert.Equal(123, (int)json["focusVariants"]![0]!["lpbByteOffset"]!);
            Assert.Equal("missing", (string?)json["entryPoints"]![0]!["blockedReason"]);
            Assert.Equal(experiment, Assert.Single(VerificationCatalog.ReadManifest(path).Experiments));
            json["version"] = 2;
            File.WriteAllText(path, json.ToJsonString());
            Assert.Throws<InvalidDataException>(() => VerificationCatalog.ReadManifest(path));
            json.AsObject().Remove("version");
            File.WriteAllText(path, json.ToJsonString());
            Assert.Throws<InvalidDataException>(() => VerificationCatalog.ReadManifest(path));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ComparisonDetectsMissingBothSidesNumericAndPixelChanges()
    {
        var root = TestArtifacts.DirectoryFor("verification/compare-" + Guid.NewGuid().ToString("N"));
        try
        {
            var kit = Path.Combine(root, "kit"); Directory.CreateDirectory(kit);
            var a = Path.Combine(root, "a"); var b = Path.Combine(root, "b"); Directory.CreateDirectory(a); Directory.CreateDirectory(b);
            VerificationCatalog.WriteManifest(Path.Combine(kit, "kit-manifest.json"), new(1, "synthetic", [], [], ["save:probe.gal"]));
            var missing = VerificationComparer.Compare(a, b, kit, Path.Combine(root, "missing"));
            Assert.False(missing.Equal); Assert.False(missing.Complete); Assert.Contains(missing.Errors, e => e.Contains("missing save:probe.gal", StringComparison.Ordinal));
            Write(a, 12, 80); Write(b, 15, 81);
            var changed = VerificationComparer.Compare(a, b, kit, Path.Combine(root, "changed"));
            Assert.True(changed.Complete); Assert.False(changed.Equal);
            Assert.Contains(changed.Differences, d => d.Delta == 3); Assert.Equal(1, Assert.Single(changed.Images).DifferentPixels);
            var report = JsonNode.Parse(File.ReadAllBytes(Path.Combine(root, "changed", "report.json")))!;
            Assert.True((bool)report["complete"]!); Assert.False((bool)report["equal"]!);
            Assert.Equal(changed.ComparedValues, (int)report["comparedValues"]!);
            Assert.Equal(changed.Differences[0].Key, (string?)report["differences"]![0]!["key"]);
            Assert.Equal(1, (int)report["images"]![0]!["differentPixels"]!);
            Assert.Empty(report["errors"]!.AsArray());
            var game = VerificationComparer.Compare(a, b, kit, Path.Combine(root, "full-game"), 0, allVariables: true);
            Assert.True(game.Complete); Assert.Empty(game.Images);
            Assert.Contains(game.Differences, d => d.Key.StartsWith("slot/0/chapter@", StringComparison.Ordinal) && d.Reference == "12" && d.Player == "15");
            Assert.Contains(game.Differences, d => d.Key.StartsWith("status/ending_unlocked@", StringComparison.Ordinal) && d.Reference == "12" && d.Player == "15");
            Assert.True(File.Exists(Path.Combine(root, "changed", "diff", "probe.png")));
            var paired = VerificationComparer.CompareImageFiles(Path.Combine(root, "changed", "reference", "probe.png"),
                Path.Combine(root, "changed", "player", "probe.png"), Path.Combine(root, "paired"));
            Assert.False(paired.Equal); Assert.Equal(1, Assert.Single(paired.Images).MaximumChannelDelta);
            File.Delete(Path.Combine(b, "save.dat")); Write(b, 12, 80);
            Assert.True(VerificationComparer.Compare(a, b, kit, Path.Combine(root, "equal")).Equal);
        }
        finally { Directory.Delete(root, true); }

        static void Write(string directory, int value, byte red)
        {
            var slot = SaveDataCodec.CreateGame(); slot["Caption"].Value = Text("complete");
            slot.Records("Variables").Add(Variable("vk_done", 1)); slot.Records("Variables").Add(Variable("vk_value", value));
            slot.Records("Variables").Add(Variable("chapter", value));
            var save = new SaveDatFile(); save.Entries.Add(new() { Name = "GAMESAVEDATA0", Record = slot });
            var status = SaveDataCodec.CreateStatus(); status.Records("Variables").Add(Variable("ending_unlocked", value));
            save.Entries.Add(new() { Name = "STATUSSAVEDATA", Record = status });
            save.Entries.Add(new() { Name = "save:probe.gal", Data = GalEncoder.Encode(new(1, 1, [red, 20, 30, 255])) });
            save.Write(Path.Combine(directory, "save.dat"));
        }
        static SaveRecord Variable(string name, int number)
        {
            var element = new SaveRecord("Int32"); element.Fields.Add(new("Value", SaveStorage.Int32, number));
            var parameter = new SaveRecord("Parameter"); parameter.Fields.Add(new("Dimensions", SaveStorage.Records, new List<SaveRecord>()));
            parameter.Fields.Add(new("Elements", SaveStorage.Records, new List<SaveRecord> { element }));
            var variable = new SaveRecord("Variable");
            variable.Fields.AddRange([new("Type", SaveStorage.Byte, (byte)1), new("Name", SaveStorage.String, Text(name)), new("Value", SaveStorage.Record, parameter),
                new("Persistent", SaveStorage.Byte, (byte)0), new("Flag24", SaveStorage.Byte, (byte)0), new("CallDepth", SaveStorage.Int32, 0), new("Local", SaveStorage.Byte, (byte)0)]);
            return variable;
        }
    }

    [Fact]
    public void SampleLpbRoundTripsAndKitRunsAllAutomaticScriptsWithoutNativeExecution()
    {
        var sample = TestResources.SampleGameDirectory;
        var root = TestArtifacts.DirectoryFor("verification/build-" + Guid.NewGuid().ToString("N"));
        var kit = Path.Combine(root, "kit");
        try
        {
            using var archive = VfArchive.Open(Path.Combine(sample, "Game.exe"));
            var lpb = archive.Read(archive.Entries.Single(e => e.Name == "live.lpb"));
            Assert.Equal(lpb, LpbProject.Read(lpb, LmEncoding.Cp932).Write());
            var prefix = Path.Combine(root, "runtime-prefix.bin");
            using (var input = File.OpenRead(Path.Combine(sample, "Game.exe")))
            { var data = new byte[1_977_856]; input.ReadExactly(data); File.WriteAllBytes(prefix, data); }
            var manifest = VerificationKitBuilder.Build(new(kit, prefix, sample));
            Assert.Equal(15, manifest.Experiments.Count(e => e.Automatic)); Assert.Equal(59, manifest.ExpectedScreenshots.Count);
            Assert.Equal(2, manifest.FocusVariants.Count);
            foreach (var variant in manifest.FocusVariants)
            {
                var json = JsonNode.Parse(File.ReadAllBytes(Path.Combine(kit, variant.Directory, "focus-variant.json")))!;
                Assert.Equal(variant.StopOnDeactive, (byte)json["stopOnDeactive"]!);
                Assert.Equal(variant.LpbByteOffset, (int)json["lpbByteOffset"]!);
            }
            var focus0 = File.ReadAllBytes(Path.Combine(kit, "focus-continue", "loose", "live.lpb"));
            var focus1 = File.ReadAllBytes(Path.Combine(kit, "focus-pause", "loose", "live.lpb"));
            Assert.Single(Enumerable.Range(0, focus0.Length), i => focus0[i] != focus1[i]);
            Assert.False(LpbProject.Read(focus0, LmEncoding.Cp932).StopOnDeactive); Assert.True(LpbProject.Read(focus1, LmEncoding.Cp932).StopOnDeactive);
            Assert.Throws<IOException>(() => VerificationKitBuilder.Build(new(kit, prefix, sample)));
            var saves = Path.Combine(root, "saves");
            using var files = GameFileSystem.Open(Path.Combine(kit, "loose"), saveDirectory: saves);
            var readOptions = new SaveReadOptions { ResolveCommand = (name, pc) =>
            {
                var commands = LsbScript.Read(files.ReadAllBytes(name), LmEncoding.Cp932).Commands;
                if ((uint)pc >= commands.Count) return SaveCommandKind.None;
                return commands[pc].Type switch
                {
                    CommandType.Wait => SaveCommandKind.Wait, CommandType.Flip => SaveCommandKind.Flip,
                    CommandType.MovieStop => SaveCommandKind.MovieStop, CommandType.TextIns => SaveCommandKind.TextIns,
                    _ => SaveCommandKind.None
                };
            } };
            using var vm = new LmVm(new VfsScriptSource(files, new())) { Files = files };
            vm.AttachSaves(new(new(), saves, files.GameDirectory)); vm.LoadProject(VmProjectLoader.Load(files, new())!); vm.Start("automatic.lsb");
            for (long now = 0; now <= 180000 && vm.State is not (VmState.Terminated or VmState.Faulted); now += 16) vm.Update(now);
            Assert.Empty(vm.Diagnostics.Errors); Assert.Equal(VmState.Terminated, vm.State);
            var results = SaveDatFile.Read(Path.Combine(saves, "save.dat"), readOptions);
            Assert.Equal("COMPLETE " + VerificationCatalog.KitId, results.GetCaption(0));
            Assert.All(manifest.Experiments.Where(e => e.Automatic), e => Assert.NotEmpty(results.GetCaption(e.Slot)));
            Assert.True(vm.LoadGame(14));
            for (long now = vm.Now; now <= 360000 && vm.State is not (VmState.Terminated or VmState.Faulted); now += 16) vm.Update(now);
            Assert.Empty(vm.Diagnostics.Errors); Assert.Equal(VmState.Terminated, vm.State);
            Assert.Equal("interop-load observed", SaveDatFile.Read(Path.Combine(saves, "save.dat"), readOptions).GetCaption(24));
            var callback = SaveDatFile.Read(Path.Combine(saves, "save.dat"), readOptions).Entries.Single(e => e.Name == "GAMESAVEDATA24").Record!;
            int Observe(string name) => callback.Records("Variables").Single(v => v.Text("Name") == name).Record("Value").Records("Elements")[0].Get<int>("Value");
            Assert.Equal(99, Observe("vk_interop_before_pop")); Assert.Equal(41, Observe("vk_interop_after_pop")); Assert.Equal(73, Observe("vk_interop_db"));

            // Both directions run the actual interop entry. Discard Player-only state before each load.
            Assert.Empty(results.Entries.Single(e => e.Name == "GAMESAVEDATA48").Record!.Records("VariableStack"));
            var seed = results.Entries.Single(e => e.Name == "GAMESAVEDATA48").Record!;
            var sound = seed.Record("Scene").Records("NonVisualComponents").Single(c => c.Text("Name") == "save_audio");
            int bookmark = sound.Get<int>("Index"); Assert.True(bookmark > 0);
            Assert.Equal(0, sound.Get<byte>("PlayState")); Assert.Equal(1, sound.Get<byte>("Native_02C"));
            for (var leg = 0; leg < 2; leg++)
            {
                results.Entries.RemoveAll(e => e.Name.StartsWith("LMPLAYER_", StringComparison.Ordinal));
                File.Delete(Path.Combine(saves, "save.dat"));
                results.Write(Path.Combine(saves, "save.dat"));
                using var incoming = LmVm.FromGame(files, new() { TraceInstructions = true }); bool readback = false;
                bool measured = false, rewrote = false;
                incoming.Diagnostics.Trace += e =>
                {
                    if (e.Kind == "cmd" && e.Location is { Script: "interop-load.lsb", Instruction: 4 }) readback = true;
                    if (e.Kind == "cmd" && e.Location is { Script: "after-load-empty.lsb", Instruction: 3 }) measured = true;
                    if (e is { Kind: "save", Detail: "GAMESAVEDATA24" }) rewrote = true;
                };
                incoming.Start("entry-interop-load.lsb");
                for (int ms = 0; ms < 6000 && incoming.State != VmState.Terminated; ms += 16) incoming.Update(ms);
                Assert.Equal(VmState.Terminated, incoming.State); Assert.Empty(incoming.Diagnostics.Errors);
                Assert.Equal(leg == 1, readback); Assert.True(measured); Assert.True(rewrote);
                results = SaveDatFile.Read(Path.Combine(saves, "save.dat"), readOptions);
                callback = results.Entries.Single(e => e.Name == "GAMESAVEDATA24").Record!;
                Assert.Empty(callback.Records("VariableStack")); Assert.Equal("interop empty-stack return", results.GetCaption(24));
                Assert.Equal(seed.Record("Project").Records("Frames").Count + 1, callback.Record("Project").Records("Frames").Count);
                Assert.Equal(bookmark, Observe("vk_interop_audio"));
                Assert.Equal(99, Observe("vk_interop_before_pop")); Assert.Equal(41, Observe("vk_interop_after_pop")); Assert.Equal(73, Observe("vk_interop_db"));
                Assert.True(Observe("vk_interop_ticks_after") > Observe("vk_interop_ticks_before"));
            }

            var hostSaves = Path.Combine(root, "host-saves");
            using var hostFiles = GameFileSystem.Open(Path.Combine(kit, "loose"), saveDirectory: hostSaves);
            hostFiles.SetTranslationOverride("unicode.txt", [0xef, 0xbb, 0xbf, .. System.Text.Encoding.UTF8.GetBytes("中文测试\r\nsecond")]);
            using var hostVm = new LmVm(new VfsScriptSource(hostFiles, new()), system: new DialogProbeHost()) { Files = hostFiles };
            hostVm.AttachSaves(new(new(), hostSaves, hostFiles.GameDirectory)); hostVm.LoadProject(VmProjectLoader.Load(hostFiles, new())!); hostVm.Start("entry-host-functions.lsb");
            for (long now = 0; now <= 60000 && hostVm.State is not (VmState.Terminated or VmState.Faulted); now += 16) hostVm.Update(now);
            Assert.Empty(hostVm.Diagnostics.Errors); Assert.Equal(VmState.Terminated, hostVm.State);
            Assert.Equal(1, hostVm.Expressions.Evaluator.Evaluate("vk_open_read_ok").AsInt());
            Assert.Equal("中文测试\r\nsecond", hostVm.Expressions.Evaluator.Evaluate("vk_open_text").AsString());
            foreach (string name in new[] { "selectopenfile", "selectsavefile", "selectdirectory" })
                Assert.Equal(1, hostVm.Expressions.Evaluator.Evaluate("vk_" + name + "_cancel_preserved").AsInt());
        }
        finally { if (Directory.Exists(kit)) Directory.Delete(kit, true); Directory.Delete(root, true); }
    }

    [Fact]
    public void SaveSupplementMismatchIsIgnoredWithWarningAndMatchingSupplementStillRestores()
    {
        var word = new TpWord(); foreach (char c in "ABCD") word.Glyphs.Add(new CharacterGlyph(Str(c.ToString())) { TextSpeed = 100 });
        var source = new MemoryScriptSource(); source.Add("main.lsb", global::LiveMaker.Tests.Vm.ExecutionTests.Text(word, true) is { } textCommand ? Script(textCommand) : throw new InvalidOperationException());
        using var vm = new LmVm(source); vm.Start("main.lsb"); vm.Update(0); vm.Update(100); Assert.True(vm.SaveGame(0, "checkpoint"));

        using (var matching = new LmVm(source))
        {
            matching.AttachSaves(vm.Saves!);
            Assert.True(matching.LoadGame(0));
            Assert.Empty(matching.Diagnostics.Warnings);
            Assert.Equal("AB", matching.Scene.Find("message")!.TextPlayback!.VisibleText);
        }

        var companion = vm.Saves!.File.Entries.Single(e => e.Name == "LMPLAYER_VM_0");
        var json = JsonNode.Parse(companion.Data)!.AsObject(); json["NativeHash"] = new string('0', 64);
        companion.Data = Encoding.UTF8.GetBytes(json.ToJsonString()); companion.Record = null;
        using var stale = new LmVm(source); stale.AttachSaves(vm.Saves);
        Assert.True(stale.LoadGame(0));
        var warning = Assert.Single(stale.Diagnostics.Warnings);
        Assert.Contains("key=LMPLAYER_VM_0", warning.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("native-hash-mismatch", warning.Detail, StringComparison.Ordinal);
        Assert.Equal("AB", stale.Scene.Find("message")!.TextPlayback!.VisibleText);
        Assert.Empty(stale.Diagnostics.Errors);
    }

    [Fact]
    public void OptionalKit6SaveRegressionFilesDoNotCrashOnStartupOrLoad()
    {
        var root = Environment.GetEnvironmentVariable("LM_KIT6_REGRESSION_SAVES");
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) Assert.Skip("Set LM_KIT6_REGRESSION_SAVES to the external KIT5 save-results directory.");
        var candidates = Directory.GetFiles(root, "save.dat", SearchOption.AllDirectories)
            .Where(path => path.Contains("restart-player", StringComparison.OrdinalIgnoreCase) || path.Contains("player-return", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (candidates.Length == 0) Assert.Skip("No restart-player/player-return save.dat files were found.");
        foreach (var candidate in candidates)
        {
            var temp = TestArtifacts.DirectoryFor("verification/kit6-save-regression-" + Guid.NewGuid().ToString("N"));
            try
            {
                File.Copy(candidate, Path.Combine(temp, "save.dat"));
                using var files = GameFileSystem.Open(TestResources.SampleGameDirectory, saveDirectory: temp);
                using var vm = LmVm.FromGame(files);
                Assert.True(vm.LoadGame(0), $"Could not load external regression save: {candidate}");
                Assert.Empty(vm.Diagnostics.Errors);
            }
            finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
        }
    }

    private sealed class DialogProbeHost : ISystemHost
    {
        private int calls;
        public IReadOnlyList<DisplayMode> DisplayModes => [new(640, 480)];
        public string GetSaveCaption(int slot) => "";
        public string? SelectPath(PathDialogKind kind, string initialPath, string filter) => calls++ % 2 == 0 ? "unicode.txt" : null;
        public bool OpenUrl(string url) => false;
        public bool SetWallPaper(string source, int placement) => false;
        public bool ExtractFile(IReadOnlyList<string> sources, bool confirmOverwrite, string destination) => false;
        public bool CopyFile(GameFileSystem files, string source, string destination) => false;
    }
}
