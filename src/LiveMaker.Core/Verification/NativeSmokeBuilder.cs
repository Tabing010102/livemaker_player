using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lpm;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsc;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Verification;

/// <summary>Native-only, short independent processes. Build-time code only; never starts a runtime.</summary>
public static class NativeSmokeBuilder
{
    public static void Build(string kit, string output, string runtime, string modern, string sample)
    {
        Directory.CreateDirectory(output);
        var manifest = new JsonObject { ["schema"] = 1, ["globalSeconds"] = 480, ["runs"] = new JsonArray() };
        var runs = (JsonArray)manifest["runs"]!;
        Dictionary<string, byte[]> Read(string path)
        {
            using var archive = VfArchive.Open(path);
            return archive.Entries.ToDictionary(e => e.Name, e => archive.Read(e), StringComparer.OrdinalIgnoreCase);
        }
        var basic = Read(Path.Combine(kit, "native", "Verify.exe"));
        var official = Read(Path.Combine(kit, "official-mes-control", "native", "Verify.exe"));
        var original = Read(Path.Combine(sample, "Game.exe"));
        JsonObject Point(Dictionary<string, byte[]> files, string page, CommandType type, bool last = true)
        {
            var commands = LsbScript.Read(files[page], LmEncoding.Cp932).Commands.Where(c => c.Type == type);
            var command = last ? commands.Last() : commands.First();
            return new() { ["page"] = page, ["line"] = command.LineNumber, ["type"] = type.ToString() };
        }
        void Compile(Dictionary<string, byte[]> files, string page, XElement commands)
        {
            var xml = new XDocument(new XElement("Page", new XElement("Version", 200), new XElement("ParamType", 1), commands));
            files[Path.ChangeExtension(page, ".lsc")] = Encoding.UTF8.GetBytes(xml.ToString());
            files[page] = LscReader.Read(files[Path.ChangeExtension(page, ".lsc")]).Write(LsbFileFormat.Legacy, LmEncoding.Cp932);
        }
        void EndCallback(Dictionary<string, byte[]> files, string page)
        {
            var xml = XDocument.Parse(Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(kit, "loose", Path.ChangeExtension(page, ".lsc")))));
            var commands = xml.Root!.Element("Command")!;
            if ((string?)commands.Elements().Last().Attribute("Command") != "Exit") throw new InvalidDataException("Expected a restore callback Exit: " + page);
            commands.Elements().Last().ReplaceWith(Wait(1200), Item("Terminate"));
            Compile(files, page, commands);
        }
        void CommitBeforeExit(Dictionary<string, byte[]> files, string page)
        {
            var xml = XDocument.Load(Path.Combine(kit, "loose", Path.ChangeExtension(page, ".lsc")));
            var commands = xml.Root!.Element("Command")!;
            string expected = page == "focus.lsb" ? "Exit" : "Terminate";
            if ((string?)commands.Elements().Last().Attribute("Command") != expected) throw new InvalidDataException("Unexpected smoke exit: " + page);
            commands.Elements().Last().AddBeforeSelf(Wait(1200));
            Compile(files, page, commands);
        }
        JsonObject Add(string id, string sourceCase, bool sweep, int estimate, int limit, int stall, int[] slots,
            string[]? images = null, string? dependency = null, int[]? inputSlots = null,
            Action<Dictionary<string, byte[]>>? change = null, string? endpoint = null, string? prefix = null,
            Dictionary<string, byte[]>? basis = null, string? entry = null)
        {
            var files = new Dictionary<string, byte[]>(basis ?? basic, StringComparer.OrdinalIgnoreCase);
            // Direct synthetic entries Call an experiment whose final GameSave can still be pending
            // on return. Keep every such process alive for a full commit interval before Terminate.
            if (basis is null && sourceCase != "automatic" && files.ContainsKey("entry-" + sourceCase + ".lsb"))
                CommitBeforeExit(files, "entry-" + sourceCase + ".lsb");
            change?.Invoke(files);
            if (basis is null || entry is not null)
            {
                var p = LpbProject.Read(files["live.lpb"], LmEncoding.Cp932);
                files["live.lpb"] = Project(p, entry ?? "entry-" + sourceCase + ".lsb").WriteLinked(files.Keys, p.ReadFolders());
            }
            string directory = Path.Combine(output, "games", id), native = Path.Combine(directory, "native");
            Directory.CreateDirectory(native);
            using (var writer = new VfWriter(Path.Combine(native, "Verify.exe"), new() { ExecutablePrefixPath = prefix ?? runtime }))
            {
                foreach (var (name, bytes) in files.Where(p => !p.Key.EndsWith(".lsc", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.Key, StringComparer.Ordinal)) writer.Add(name, bytes, NativeAssetStorage.ForPath(name));
                writer.Write();
            }
            File.Copy(Path.Combine(kit, "native", "live.dll"), Path.Combine(native, "live.dll"));
            File.Copy(Path.Combine(kit, "native", "LiveLog.dll"), Path.Combine(native, "LiveLog.dll"));
            NativeCommandMap.Write(Path.Combine(native, "command-map.json"), files);
            // Build-time variants are auditable outside the native archive. Copied binary edits are
            // documented in probe-notes.txt and NativeSmokeBuilder.cs rather than passed off as LSC.
            foreach (var (name, bytes) in files.Where(p => p.Key.EndsWith(".lsc", StringComparison.OrdinalIgnoreCase)))
            {
                string path = Path.Combine(directory, "source", name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, bytes);
            }
            var end = endpoint ?? "entry-" + sourceCase + ".lsb";
            var r = new JsonObject
            {
                ["id"] = id, ["game"] = "games/" + id + "/native", ["sweep"] = sweep,
                ["sourcePolicy"] = ReferenceEquals(basis, original) ? "sample" : ReferenceEquals(basis, official) ? "official" : "synthetic",
                ["video"] = id.StartsWith("video-", StringComparison.Ordinal),
                ["requireVideoPixels"] = id.StartsWith("video-", StringComparison.Ordinal) && id is not ("video-wmp" or "video-overlay"),
                ["estimateSeconds"] = estimate, ["limitSeconds"] = limit, ["stallSeconds"] = stall,
                ["slots"] = Array(slots.Select(n => "GAMESAVEDATA" + n)), ["images"] = Array(images ?? []),
                ["dependency"] = dependency, ["inputSlots"] = Array((inputSlots ?? []).Select(n => "GAMESAVEDATA" + n)),
                ["end"] = files.ContainsKey(end) && LsbScript.Read(files[end], LmEncoding.Cp932).Commands.Any(c => c.Type == CommandType.Terminate) ? Point(files, end, CommandType.Terminate) : null,
                ["actions"] = new JsonArray(), ["closePrompt"] = LpbProject.Read(files["live.lpb"], LmEncoding.Cp932).ExitPrompt.Text
            };
            if (id.StartsWith("official-textins-", StringComparison.Ordinal))
            {
                r["requiredLogPoint"] = Point(files, "probe-notify.lsb", CommandType.SetProp);
                r["probe"] = "Exact title line 8 TpWord; notify increments vk_events and paints the indicator green. Inspect slot50 and save:official-textins.gal.";
            }
            runs.Add(r); return r;
        }
        void Click(JsonObject r, string page, int delay, int x, int y)
        {
            ((JsonArray)r["actions"]!).Add(new JsonObject { ["page"] = page, ["type"] = "Wait", ["delayMs"] = delay, ["kind"] = "click", ["x"] = x, ["y"] = y });
        }
        void PollingCheckpoint(JsonObject r, bool isSample)
        {
            string page = isSample ? "ノベルシステム\\選択メニュー\\■選択実行.lsb" : "ノベルシステム\\プレビューメニュー\\■選択実行.lsb";
            var point = Point(isSample ? original : official, page, isSample ? CommandType.While : CommandType.Wait, false);
            if ((uint)point["line"]! != (isSample ? 48U : 71U)) throw new InvalidDataException("Polling checkpoint source changed: " + page);
            r["observeCheckpoint"] = new JsonObject
            {
                ["point"] = point,
                ["pages"] = Array([page, "ノベルシステム\\メッセージボックス\\アイドル時.lsb"]),
                ["hits"] = 3, ["stableMs"] = 1200
            };
        }
        string[] Captures(string page) => ExtractCaptures(Path.Combine(kit, "loose", page + ".lsc"));
        Add("automatic", "automatic", false, 108, 150, 12,
            VerificationCatalog.Experiments.Where(e => e.Automatic).Select(e => e.Slot).Append(0).ToArray(),
            ReadManifestImages(kit), endpoint: "automatic.lsb");
        var visual = Add("visual-input", "visual-input", false, 5, 18, 10, [36], Captures("visual-input"));
        Click(visual, "visual-input.lsb", 600, 120, 100); Click(visual, "visual-input.lsb", 1300, 510, 405);
        foreach (var (id, slot, input, callback) in new[] { ("visual-restore", 35, 34, "visual-after"), ("cabinet-restore", 38, 37, "cab-after"), ("memo-restore", 42, 36, "visual-input-after") })
            Add(id, id, false, 7, 18, 8, [slot], Captures(callback), id == "memo-restore" ? "visual-input" : "automatic", [input],
                files => EndCallback(files, callback + ".lsb"), callback + ".lsb");
        foreach (bool warm in new[] { false, true })
        {
            var r = Add(warm ? "transient-warm" : "transient-cold", "transient-load", false, 6, 18, 8, [30], Captures("transient-after"), "automatic", [29],
                files => EndCallback(files, "transient-after.lsb"), "transient-after.lsb");
            Click(r, "transient-load.lsb", 800, 110, warm ? 125 : 100);
        }
        Add("transient-missing", "movie-missing", false, 7, 15, 8, [31], Captures("movie-missing"));
        var repeat = Add("repeat-selection", "repeat-selection", false, 7, 18, 10, [26]);
        Click(repeat, "repeat-selection.lsb", 700, 80, 150); Click(repeat, "repeat-selection.lsb", 1000, 270, 150); Click(repeat, "repeat-selection.lsb", 4500, 510, 405);
        foreach (string format in new[] { "mpg", "avi", "wmv", "rgb.avi" })
        {
            string id = "video-" + format.Replace('.', '-');
            Add(id, id, false, 7, 14, 7, [40], ["save:smoke-video.gal"], change: files => Compile(files, "smoke.lsb", Video("timecode." + format)), endpoint: "smoke.lsb", entry: "smoke.lsb");
        }
        var wmp = Add("video-wmp", "video-wmp", true, 6, 14, 7, [40], ["save:smoke-video.gal"], change: files => Compile(files, "smoke.lsb", Video("timecode.wmv")), endpoint: "smoke.lsb", entry: "smoke.lsb");
        wmp["ini"] = "[Video]\r\nUseWMP=1\r\n";
        Add("video-overlay", "video-overlay", true, 6, 14, 7, [40], ["save:smoke-video.gal"], change: files => Compile(files, "smoke.lsb", Video("timecode.mpg", true)), endpoint: "smoke.lsb", entry: "smoke.lsb");
        Add("video-loose", "video-loose", true, 6, 14, 7, [40], ["save:smoke-video.gal"], change: files => Compile(files, "smoke.lsb", Video("timecode.mpg")), endpoint: "smoke.lsb", entry: "smoke.lsb");
        File.WriteAllBytes(Path.Combine(output, "games", "video-loose", "native", "timecode.mpg"), basic["timecode.mpg"]);
        foreach (var (id, exe) in new[] { ("official-sample", runtime), ("official-modern", modern) })
        {
            var r = Add(id, "", false, 12, 25, 12, [], prefix: exe, basis: official);
            r["end"] = Point(official, "ノベルシステム\\■終了時.lsb", CommandType.Calc);
            r["closeAt"] = Point(official, "ノベルシステム\\プレビューメニュー\\■選択実行.lsb", CommandType.Wait, false);
            r["minimumCaptureSeconds"] = 2; r["visualReview"] = "Title background and all six menu items; white/hover-only is NOT a valid visual reference.";
            ((JsonArray)r["actions"]!).Add(new JsonObject { ["page"] = "0000006D.lsb", ["type"] = "TextIns", ["delayMs"] = 1500, ["kind"] = "click", ["x"] = 620, ["y"] = 460 });
        }
        // Exact compiled title events in a minimal native message box, with a counting callback.
        foreach (var (id, exe) in new[] { ("official-textins-sample", runtime), ("official-textins-modern", modern) })
            Add(id, "", false, 5, 12, 6, [50], ["save:official-textins.gal"], change: files =>
            {
                Compile(files, "smoke.lsb", new XElement("Command",
                    Item("VarNew", ("Name", "vk_events"), ("Type", "1"), ("InitVal", "0")),
                    Item("BoxNew", ("PR_NAME", "\"indicator\""), ("PR_LEFT", "520"), ("PR_TOP", "380"), ("PR_WIDTH", "80"), ("PR_HEIGHT", "80"), ("PR_COLOR", "$0000FF"), ("PR_PRIORITY", "2000")),
                    Item("MesNew", ("PR_NAME", "\"probe_mes\""), ("PR_WIDTH", "400"), ("PR_HEIGHT", "250"), ("PR_PAUSED", "0"), ("PR_ONNOTIFY", "\"probe-notify.lsb\"")),
                    Item("TextIns", ("Text", ""), ("Target", "\"probe_mes\""), ("Wait", "FALSE"), ("StopEvent", "FALSE")), Wait(1800),
                    Item("Calc", ("Calc", "SaveScreen(\"save:official-textins.gal\",0,0,FALSE,0)")),
                    Item("GameSave", ("No", "50"), ("Caption", "\"native title event count\"")), Wait(1200), Item("Terminate")));
                var script = LsbScript.Read(files["smoke.lsb"], LmEncoding.Cp932);
                script.Commands.Single(c => c.Type == CommandType.TextIns).Arguments["Text"] = LsbScript.Read(official["0000006D.lsb"], LmEncoding.Cp932).Commands.Single(c => c.LineNumber == 8).Text!;
                files["smoke.lsb"] = script.Write(); files.Remove("smoke.lsc");
                Compile(files, "probe-notify.lsb", new XElement("Command", Item("Calc", ("Calc", "vk_events=vk_events+1")),
                    Item("SetProp", ("ObjName", "\"indicator\""), ("ObjProp", "PR_COLOR"), ("Value", "$00A000")), Item("Exit", ("Calc", "TRUE"))));
            }, endpoint: "smoke.lsb", prefix: exe, basis: official, entry: "smoke.lsb");
        Add("official-mes-transparency", "", false, 4, 12, 6, [], change: files =>
        {
            Compile(files, "smoke.lsb", new XElement("Command",
                Item("BoxNew", ("PR_NAME", "\"under\""), ("PR_WIDTH", "640"), ("PR_HEIGHT", "480"), ("PR_COLOR", "$C04020"), ("PR_PRIORITY", "-100")),
                Item("MesNew", ("PR_NAME", "\"probe_mes\"")), Wait(2500), Item("Terminate")));
            var script = LsbScript.Read(files["smoke.lsb"], LmEncoding.Cp932);
            var source = LsbScript.Read(official["メッセージボックス作成.lsb"], LmEncoding.Cp932);
            var mes = source.Commands.Single(c => c.Type == CommandType.MesNew);
            var expressions = new LscExpressionCompiler();
            for (int i = 0; i < mes.Components.Count; i++)
            {
                var p = mes.Components[i]; string? value = p.Property switch
                {
                    PropertyType.PR_NAME => "\"probe_mes\"", PropertyType.PR_PARENT => "\"\"", PropertyType.PR_LEFT or PropertyType.PR_TOP => "100",
                    PropertyType.PR_WIDTH => "400", PropertyType.PR_HEIGHT => "250", PropertyType.PR_FONTNAME => "\"ＭＳ ゴシック\"",
                    _ => p.Property.ToString().StartsWith("PR_ON", StringComparison.Ordinal) ? "\"\"" : null
                };
                if (value is not null) mes.Components[i] = p with { Expression = expressions.Compile(value) };
            }
            script.CommandParameterMasks[(int)CommandType.MesNew] = source.CommandParameterMasks[(int)CommandType.MesNew];
            mes.Index = 1; mes.LineNumber = 1; script.Commands[1] = mes; files["smoke.lsb"] = script.Write(LsbFileFormat.Legacy, LmEncoding.Cp932); files.Remove("smoke.lsc");
        }, endpoint: "smoke.lsb", basis: official, entry: "smoke.lsb");
        var explicitBg = Add("official-explicit-bg", "", false, 8, 20, 10, [], change: files =>
        {
            Compile(files, "background.lsb", new XElement("Command", Item("ImgNew", ("PR_NAME", Quote("背景")), ("PR_PARENT", "\"\""),
                ("PR_SOURCE", Quote("グラフィック\\タイトル\\タイトル背景.gal")), ("PR_LEFT", "0"), ("PR_TOP", "0"), ("PR_PRIORITY", "0"), ("PR_VISIBLE", "1"))));
            var page = LsbScript.Read(files["0000006D.lsb"], LmEncoding.Cp932);
            foreach (uint line in new uint[] { 8, 25 })
            {
                int index = page.Commands.FindIndex(c => c.LineNumber == line && c.Type == CommandType.TextIns);
                var image = LsbScript.Read(files["background.lsb"], LmEncoding.Cp932).Commands[0];
                var components = image.Components.ToDictionary(p => p.Property, p => p.Expression);
                var properties = page.ComponentProperties(CommandType.ImgNew).ToArray();
                if (components.Any(p => p.Value.Operations.Count > 0 && !properties.Contains(p.Key))) throw new InvalidDataException("Official image row lacks a requested probe property.");
                image.Components.Clear();
                foreach (var property in properties) image.Components.Add(new(property, components.GetValueOrDefault(property) ?? new LiveParser()));
                image.Index = index; image.LineNumber = line; image.NotUpdate = 0; page.Commands[index] = image;
            }
            files["0000006D.lsb"] = page.Write();
        }, basis: official);
        explicitBg["end"] = Point(official, "ノベルシステム\\■終了時.lsb", CommandType.Calc);
        explicitBg["closeAt"] = Point(official, "ノベルシステム\\プレビューメニュー\\■選択実行.lsb", CommandType.Wait, false);
        explicitBg["minimumCaptureSeconds"] = 2;
        // Crossed resource/command paths: untouched sample XML, stock binary, equivalent XML, and direct GAL.
        string sampleLpm = original.Keys.First(n => n.EndsWith("ウィンドウ標準800-124.lpm", StringComparison.Ordinal));
        string officialLpm = official.Keys.First(n => n.EndsWith("ＧＴＥタイトルメニュー.lpm", StringComparison.Ordinal));
        foreach (string mode in new[] { "sample-xml", "official-binary", "official-xml", "official-image" })
        {
            var basis = mode == "sample-xml" ? original : official;
            var source = mode == "sample-xml" ? sampleLpm : officialLpm;
            Add("lpm-" + mode, "", true, 4, 12, 6, [], change: files =>
            {
                if (mode == "official-xml")
                {
                    var lpm = LpmReader.Read(files[source], LmEncoding.Cp932);
                    var xml = new XDocument(new XDeclaration("1.0", "shift_jis", null), new XElement("PrevMenu", new XElement("Version", 200),
                        new XElement("Width", lpm.Width), new XElement("Height", lpm.Height), new XElement("Button", lpm.Buttons.Select(b => new XElement("Item", b.Fields.Select(p => new XElement(p.Key, p.Value)))))));
                    files[source] = LmEncoding.Cp932.GetBytes(xml.Declaration + "\n" + xml);
                }
                if (mode == "official-image")
                    source = GamePath.Normalize(Path.Combine(Path.GetDirectoryName(source)!, LpmReader.Read(files[source], LmEncoding.Cp932).Buttons[0].Source));
                var c = new XElement("Command", Item(mode == "official-image" ? "ImgNew" : "PrevMenuNew", ("PR_NAME", "\"probe\""), ("PR_PARENT", "\"\""), ("PR_SOURCE", Quote(source)), ("PR_VISIBLE", "1"), ("PR_PAUSED", "0")), Wait(2500), Item("Terminate"));
                Compile(files, "smoke.lsb", c);
            }, endpoint: "smoke.lsb", basis: basis, entry: "smoke.lsb");
        }
        // Remaining unique full-kit experiments. Human-only cases stop at the first authored wait/dialog.
        foreach (string id in new[] { "input", "host", "host-functions", "named-cinema", "midi-listen", "midi-state", "midi-restore" })
        {
            var experiment = VerificationCatalog.Experiments.Single(e => e.Id == id);
            bool human = id is "host" or "host-functions";
            var r = Add(id, id, true, id == "midi-listen" ? 30 : id == "midi-state" ? 16 : 7, id == "midi-listen" ? 45 : 28, id == "midi-listen" ? 14 : 10,
                human ? [] : id == "midi-state" ? [44, 46] : [experiment.Slot], human ? [] : Captures(id), id == "midi-restore" ? "midi-state" : null, id == "midi-restore" ? [46] : [],
                id == "midi-restore" ? files => EndCallback(files, "midi-after.lsb") : null,
                id == "midi-restore" ? "midi-after.lsb" : null, id == "named-cinema" ? modern : runtime);
            if (id == "input") { Click(r, "input.lsb", 500, 80, 105); Click(r, "input.lsb", 1500, 510, 405); }
            if (human)
            {
                r["observeOnly"] = true; r["end"] = null; r["observePage"] = id + ".lsb"; r["expectedDialog"] = id == "host-functions";
                if (id == "host-functions")
                {
                    var dialog = LsbScript.Read(basic[id + ".lsb"], LmEncoding.Cp932).Commands.Single(c => c.Type == CommandType.VarNew && c.Get<LsbString>("Name").Text == "vk_selectopenfile_ok");
                    r["dialogAt"] = new JsonObject { ["page"] = id + ".lsb", ["line"] = dialog.LineNumber, ["type"] = "VarNew" };
                }
            }
        }
        var menu = Add("menu-layout", "", true, 4, 12, 6, [], entry: "main.lsb");
        menu["observeOnly"] = true; menu["observePage"] = "main.lsb"; menu["end"] = null;
        foreach (string id in new[] { "focus-continue", "focus-pause" })
        {
            var basis = Read(Path.Combine(kit, id, "native", "Verify.exe")); CommitBeforeExit(basis, "focus.lsb");
            var r = Add(id, "focus", true, 10, 20, 12, [27], basis: basis, endpoint: "focus.lsb");
            r["end"] = Point(basis, "focus.lsb", CommandType.Exit); r["closeAt"] = r["end"]!.DeepClone();
            ((JsonArray)r["actions"]!).Add(new JsonObject { ["page"] = "focus.lsb", ["type"] = "Wait", ["delayMs"] = 1500, ["kind"] = "focus-away", ["durationMs"] = 5000 });
            Click(r, "focus.lsb", 7500, 510, 405);
        }
        foreach (string id in new[] { "sample-start", "official-save" })
        {
            bool isSample = id == "sample-start";
            var r = Add(id, "", true, 6, 20, 10, [], basis: isSample ? original : official);
            r["observeOnly"] = true; r["end"] = null; PollingCheckpoint(r, isSample);
            if (!isSample) ((JsonArray)r["actions"]!).Add(new JsonObject { ["page"] = "0000006D.lsb", ["type"] = "TextIns", ["delayMs"] = 1500, ["kind"] = "click", ["x"] = 620, ["y"] = 460 });
            if (!isSample)
            {
                // Original editor-supplied native v138 slot, not a Player checkpoint.
                File.Copy(Path.Combine(kit, "official-mes-control", "native-input", "save.dat"), Path.Combine(output, "games", id, "native", "save.dat"));
                r["visualReview"] = "Original native slot present; title/Continue observation only.";
            }
        }
        File.WriteAllText(Path.Combine(output, "smoke-manifest.json"), manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static XElement Item(string type, params (string Name, string Value)[] fields) => new("Item", new XAttribute("Command", type), new XAttribute("NotUpdate", type is "Wait" or "GameSave" ? 0 : 1), fields.Select(f => new XElement(f.Name, f.Value)));
    private static XElement Wait(int ms) => Item("Wait", ("Calc", "1"), ("Time", ms.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("StopEvent", "0"));
    private static string Quote(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    private static JsonArray Array(IEnumerable<string> values) => new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
    private static XElement Video(string source, bool overlay = false) => new("Command",
        Item("Movie", ("PR_NAME", "\"movie\""), ("PR_SOURCE", Quote(source)), ("PR_LEFT", "40"), ("PR_TOP", "60"), ("PR_VISIBLE", "1"), ("PR_OVERLAY", overlay ? "1" : "0"), ("PR_AUTOSCRAP", "0")),
        Wait(1500), Item("Calc", ("Calc", "SaveScreen(\"save:smoke-video.gal\",0,0,FALSE,0)")), Wait(2000),
            Item("GameSave", ("No", "40"), ("Caption", "\"video endpoint\"")), Wait(1200), Item("Terminate"));
    private static string[] ReadManifestImages(string kit)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(kit, "kit-manifest.json")));
        return json.RootElement.GetProperty("ExpectedScreenshots").EnumerateArray().Select(v => v.GetString()!).ToArray();
    }
    private static string[] ExtractCaptures(string path)
    {
        var xml = XDocument.Load(path);
        return xml.Descendants("Calc").SelectMany(e => System.Text.RegularExpressions.Regex.Matches(e.Value, "save:[A-Za-z0-9_-]+\\.gal").Select(m => m.Value)).Distinct().ToArray();
    }
    private static LpbProject Project(LpbProject p, string initial)
    {
        var result = new LpbProject
        {
            Version = p.Version, ProjectName = p.ProjectName, Width = p.Width, Height = p.Height, SecondaryWidth = p.SecondaryWidth, SecondaryHeight = p.SecondaryHeight,
            InitialScript = LsbString.FromText(initial, LmEncoding.Cp932), ExitScript = LsbString.FromText("", LmEncoding.Cp932), ProjectDirectory = LsbString.FromText("", LmEncoding.Cp932),
            Unknown3 = p.Unknown3, Flag1 = p.Flag1, Flag2 = p.Flag2, AudioFormats = p.AudioFormats, Flag3 = 0, Flag4 = 0, Flag5 = p.Flag5,
            InsertDiskPrompt = p.InsertDiskPrompt, ExitPrompt = p.ExitPrompt
        };
        result.SystemSettings.AddRange(p.SystemSettings); return result;
    }
}
