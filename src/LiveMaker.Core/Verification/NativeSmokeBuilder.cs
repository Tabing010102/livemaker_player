using System.Security.Cryptography;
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
using LiveMaker.Core.Vm;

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
        void SetMovieStopWait(Dictionary<string, byte[]> files, string page)
        {
            string sourcePage = Path.ChangeExtension(page, ".lsc");
            string compiledPage = Path.ChangeExtension(page, ".lsb");
            var xml = XDocument.Parse(Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(kit, "loose", sourcePage))));
            var commands = xml.Root!.Element("Command")!;
            foreach (var item in commands.Elements("Item").Where(e => (string?)e.Attribute("Command") == "MovieStop"))
                item.Element("Wait")?.SetValue("TRUE");
            Compile(files, compiledPage, commands);
        }
        void EndCallback(Dictionary<string, byte[]> files, string page)
        {
            var xml = XDocument.Parse(Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(kit, "loose", Path.ChangeExtension(page, ".lsc")))));
            var commands = xml.Root!.Element("Command")!;
            if ((string?)commands.Elements().Last().Attribute("Command") == "Terminate") return;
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
            var prior = commands.Elements().Last().PreviousNode as XElement;
            if ((string?)prior?.Attribute("Command") == "Wait" && int.TryParse(prior.Element("Time")?.Value, out int delay) && delay >= 1200) return;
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
            // Keep the short-process source beside the native archive for independent auditing.
            foreach (var (name, bytes) in files.Where(p => p.Key.EndsWith(".lsc", StringComparison.OrdinalIgnoreCase)))
            {
                string path = Path.Combine(directory, "source", name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, bytes);
            }
            var end = endpoint ?? "entry-" + sourceCase + ".lsb";
            var settings = LpbProject.Read(files["live.lpb"], LmEncoding.Cp932);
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
                ["actions"] = new JsonArray(), ["closePrompt"] = settings.ExitPrompt.Text,
                ["logicalWidth"] = settings.Width, ["logicalHeight"] = settings.Height
            };
            runs.Add(r); return r;
        }
        void Click(JsonObject r, string page, int delay, int x, int y)
        {
            ((JsonArray)r["actions"]!).Add(new JsonObject { ["page"] = page, ["type"] = "Wait", ["delayMs"] = delay, ["kind"] = "click", ["x"] = x, ["y"] = y });
        }
        static JsonObject Landmark(string page, int line, string type) => new() { ["page"] = page, ["line"] = line, ["type"] = type };
        static JsonObject Required(string id, JsonObject point) => new() { ["id"] = id, ["point"] = point.DeepClone() };
        void PollingCheckpoint(JsonObject r, bool isSample, string field = "observeCheckpoint")
        {
            string page = isSample ? "ノベルシステム\\選択メニュー\\■選択実行.lsb" : "ノベルシステム\\プレビューメニュー\\■選択実行.lsb";
            var point = Point(isSample ? original : official, page, isSample ? CommandType.While : CommandType.Wait, false);
            if ((uint)point["line"]! != (isSample ? 48U : 71U)) throw new InvalidDataException("Polling checkpoint source changed: " + page);
            r[field] = new JsonObject
            {
                ["point"] = point,
                ["pages"] = Array([page, "ノベルシステム\\メッセージボックス\\アイドル時.lsb"]),
                ["hits"] = 3, ["stableMs"] = 1200
            };
        }
        void DirectShowWmvLimit(JsonObject r)
        {
            r["expectedNativeLimit"] = true;
            r["nativeLimit"] = new JsonObject
            {
                ["id"] = "sample-live-dll-directshow-wmv", ["kind"] = "stall",
                ["point"] = new JsonObject { ["page"] = "smoke.lsb", ["line"] = 0, ["type"] = "Movie" },
                ["evidence"] = "ddf0164 native round3: archived None and loose WMV both stall at Movie; standalone I386 DirectShow completes. WMP is the native reference."
            };
        }
        void MovieStopWaitLimit(JsonObject r, Dictionary<string, byte[]> files, string page)
        {
            r["expectedNativeLimit"] = true; r["mediaWaitProbe"] = true;
            r["nativeLimit"] = new JsonObject
            {
                ["id"] = "sample-movie-stop-wait", ["kind"] = "stall",
                ["point"] = Point(files, page, CommandType.MovieStop, false),
                ["evidence"] = "Native sample and WMP full pages both stop at the first MovieStop with Wait=TRUE after the 1000ms fade request; the post-stop callback/save endpoint is absent."
            };
        }
        string[] Captures(string page) => ExtractCaptures(Path.Combine(kit, "loose", page + ".lsc"));
        string[] CapturesAfterMovieStop(string page)
        {
            var root = XDocument.Load(Path.Combine(kit, "loose", page + ".lsc"));
            var items = root.Root?.Element("Command")?.Elements("Item").ToList() ?? throw new InvalidDataException("Missing command list: " + page);
            var stop = items.FindIndex(item => (string?)item.Attribute("Command") == "MovieStop");
            if (stop < 0) throw new InvalidDataException("Missing MovieStop: " + page);
            return ExtractCaptures(items.Skip(stop + 1).SelectMany(item => item.Descendants("Calc")));
        }
        Add("automatic", "automatic", false, 130, 175, 12,
            VerificationCatalog.Experiments.Where(e => e.Automatic).Select(e => e.Slot).Append(0).ToArray(),
            ReadManifestImages(kit), endpoint: "automatic.lsb");
        var visual = Add("visual-input", "visual-input", false, 7, 18, 10, [36], Captures("visual-input"));
        Click(visual, "visual-input.lsb", 600, 120, 100); Click(visual, "visual-input.lsb", 1500, 145, 345); Click(visual, "visual-input.lsb", 3200, 510, 405);
        visual["visualReview"] = "Map SELECT count, Wave click count, readable Memo and labelled Finish; inspect before/after captures.";
        visual["requiredLogPoints"] = new JsonArray
        {
            new JsonObject { ["id"] = "map-in", ["point"] = Point(basic, "visual-MAPIN.lsb", CommandType.Calc) },
            new JsonObject { ["id"] = "map-select", ["point"] = Point(basic, "visual-SELECT.lsb", CommandType.Calc) },
            new JsonObject { ["id"] = "wave-click", ["point"] = Point(basic, "wave-click.lsb", CommandType.Calc) }
        };
        foreach (string id in new[] { "map-probe-large", "map-probe-short", "map-probe-utf8", "map-probe-select" })
        {
            var probe = Add(id, id, false, 3, 12, 6, [], endpoint: id + ".lsb", entry: id + ".lsb");
            Click(probe, id + ".lsb", 700, 120, 100);
            probe["visualReview"] = "Map probe: move into the test rectangle, click once, and inspect the callback status.";
            var required = new JsonArray
            {
                new JsonObject { ["id"] = "map-select", ["point"] = Point(basic, "map-probe-select-event.lsb", CommandType.Calc) }
            };
            if (id != "map-probe-select")
                required.Insert(0, new JsonObject { ["id"] = "map-in", ["point"] = Point(basic, "map-probe-in.lsb", CommandType.Calc) });
            probe["requiredLogPoints"] = required;
        }
        foreach (var (id, slot, input, callback) in new[] { ("visual-restore", 35, 34, "visual-after"), ("cabinet-restore", 38, 37, "cab-after"), ("memo-restore", 42, 36, "visual-input-after") })
            Add(id, id, false, 7, 18, 8, [slot], Captures(callback), id == "memo-restore" ? "visual-input" : "automatic", [input],
                files => EndCallback(files, callback + ".lsb"), callback + ".lsb");
        foreach (bool warm in new[] { false, true })
        {
            var r = Add(warm ? "transient-warm" : "transient-cold", "transient-load", false, 6, 18, 8, [30], Captures("transient-after"), "automatic", [29],
                files => EndCallback(files, "transient-after.lsb"), "transient-after.lsb");
            Click(r, "transient-load.lsb", 800, 110, warm ? 164 : 128);
            if (warm) r["requiredLogPoint"] = Point(basic, "transient-warm.lsb", CommandType.Calc);
            else r["forbiddenLogPage"] = "transient-warm.lsb";
        }
        Add("transient-missing", "movie-missing", false, 7, 15, 8, [31], Captures("movie-missing"));
        var repeat = Add("repeat-selection", "repeat-selection", false, 7, 18, 10, [26]);
        Click(repeat, "repeat-selection.lsb", 700, 80, 150); Click(repeat, "repeat-selection.lsb", 1000, 270, 150); Click(repeat, "repeat-selection.lsb", 4500, 510, 405);
        foreach (string format in new[] { "mpg", "avi", "wmv", "rgb.avi" })
        {
            string id = "video-" + format.Replace('.', '-');
            var r = Add(id, id, true, 7, 14, 7, [40], ["save:smoke-video.gal"], change: files => Compile(files, "smoke.lsb", Video("timecode." + format)), endpoint: "smoke.lsb", entry: "smoke.lsb");
            if (format == "wmv") { r["ini"] = "[Video]\r\nUseWMP=0\r\n"; r["mediaStorage"] = "archive-none"; DirectShowWmvLimit(r); }
        }
        var looseWmv = Add("video-wmv-loose", "video-wmv", true, 7, 14, 7, [40], ["save:smoke-video.gal"], change: files =>
        {
            Compile(files, "smoke.lsb", Video("timecode.wmv")); files.Remove("timecode.wmv");
        }, endpoint: "smoke.lsb", entry: "smoke.lsb");
        File.WriteAllBytes(Path.Combine(output, "games", "video-wmv-loose", "native", "timecode.wmv"), basic["timecode.wmv"]);
        looseWmv["ini"] = "[Video]\r\nUseWMP=0\r\n"; looseWmv["mediaStorage"] = "loose-only";
        DirectShowWmvLimit(looseWmv);
        var wmp = Add("video-wmp", "video-wmp", true, 7, 14, 7, [40], ["save:smoke-video.gal"], change: files => Compile(files, "smoke.lsb", Video("timecode.wmv")), endpoint: "smoke.lsb", entry: "smoke.lsb");
        wmp["ini"] = "[Video]\r\nUseWMP=1\r\n";
        foreach (var (id, page, slot, seconds, useWmp, click) in new[]
        {
            ("media-full-directshow", "video", 40, 35, false, false), ("media-full-wmp", "video-wmp", 47, 16, true, false),
            ("media-click-directshow", "video", 40, 35, false, true), ("media-click-wmp", "video-wmp", 47, 16, true, true)
        })
        {
            var r = Add(id, page, click, seconds, seconds + 12, 10, [slot], Captures(page));
            r["ini"] = "[Video]\r\nUseWMP=" + (useWmp ? "1" : "0") + "\r\n";
            r["fullMediaPage"] = page + ".lsb";
            r["fullMediaClick"] = click;
            r["fullMediaSha256"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(basic[page + ".lsb"]));
            r["visualReview"] = "Exact full user MEDIA-M2 page: normal/overlay, pause, MediaPlay and MovieStop fade; inspect window frames and phase labels. WMP GAL may omit its video surface.";
            if (click)
            {
                Click(r, page + ".lsb", 6800, 300, 220);
                if (id == "media-click-wmp")
                {
                    r["forbiddenLogPage"] = "video-click.lsb";
                    r["expectedNativeLimit"] = true; r["wmpClickProbe"] = true;
                    r["nativeLimit"] = new JsonObject
                    {
                        ["id"] = "sample-wmp-child-click", ["kind"] = "wmp-child-click",
                        ["point"] = Point(basic, "video-click.lsb", CommandType.ObjDel),
                        ["evidence"] = "UseWMP=1 receives the device click in the WMP child window, shows the WMP control bar, and emits no video-click.lsb callback; a callback remains a normal complete run."
                    };
                }
                else r["requiredLogPoint"] = Point(basic, "video-click.lsb", CommandType.ObjDel);
            }
        }
        foreach (var (id, page, slot, seconds, useWmp) in new[]
        {
            ("media-wait-directshow", "video", 40, 35, false), ("media-wait-wmp", "video-wmp", 47, 16, true)
        })
        {
            var r = Add(id, page, true, seconds, seconds + 12, 10, [slot], CapturesAfterMovieStop(page),
                change: files => SetMovieStopWait(files, page), entry: "entry-" + page + ".lsb");
            r["ini"] = "[Video]\r\nUseWMP=" + (useWmp ? "1" : "0") + "\r\n";
            r["mediaWaitPage"] = page + ".lsb";
            r["visualReview"] = "Exact full MEDIA-M2 page with Wait=TRUE MovieStop; preserve the stopped tail and missing post-stop artifacts.";
            MovieStopWaitLimit(r, basic, page + ".lsb");
        }
        Add("video-overlay", "video-overlay", true, 6, 14, 7, [40], ["save:smoke-video.gal"], change: files => Compile(files, "smoke.lsb", Video("timecode.mpg", true)), endpoint: "smoke.lsb", entry: "smoke.lsb");
        Add("video-loose", "video-loose", true, 6, 14, 7, [40], ["save:smoke-video.gal"], change: files => Compile(files, "smoke.lsb", Video("timecode.mpg")), endpoint: "smoke.lsb", entry: "smoke.lsb");
        File.WriteAllBytes(Path.Combine(output, "games", "video-loose", "native", "timecode.mpg"), basic["timecode.mpg"]);
        foreach (var (id, exe) in new[] { ("official-sample", runtime), ("official-modern", modern) })
        {
            var r = Add(id, "", false, 12, 25, 12, [], prefix: exe, basis: official);
            r["end"] = Point(official, "ノベルシステム\\■終了時.lsb", CommandType.Calc);
            r["closeAt"] = Point(official, "ノベルシステム\\プレビューメニュー\\■選択実行.lsb", CommandType.Wait, false);
            PollingCheckpoint(r, false, "closeCheckpoint");
            r["visualReview"] = "Sample only after the stable title-menu checkpoint, before closing. Require background and all six menu items.";
            ((JsonArray)r["actions"]!).Add(new JsonObject { ["page"] = "0000006D.lsb", ["type"] = "TextIns", ["delayMs"] = 1500, ["kind"] = "click", ["x"] = 620, ["y"] = 460 });
        }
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
            bool human = id == "host-functions";
            var r = Add(id, id, id is not ("host" or "input"), id == "midi-listen" ? 30 : id == "midi-state" ? 18 : id == "host" ? 9 : 7, id == "midi-listen" ? 45 : 28, id == "midi-listen" ? 14 : 10,
                human ? [] : id == "midi-state" ? [44, 46] : [experiment.Slot], human ? [] : Captures(id), id == "midi-restore" ? "midi-state" : null, id == "midi-restore" ? [46] : [],
                id == "midi-restore" ? files => EndCallback(files, "midi-after.lsb") : null,
                id == "midi-restore" ? "midi-after.lsb" : null, id == "named-cinema" ? modern : runtime);
            if (id == "input") { Click(r, "input.lsb", 500, 80, 140); Click(r, "input.lsb", 1400, 270, 140); Click(r, "input.lsb", 2100, 320, 140); Click(r, "input.lsb", 3200, 510, 405); r["expectedBNotifications"] = 1; r["visualReview"] = "B is cut at x=300. Slot18: exactly one B:PR_ONNOTIFY for the two clicks."; }
            if (id == "host") { Click(r, "host.lsb", 500, 120, 265); Click(r, "host.lsb", 1200, 350, 265); Click(r, "host.lsb", 4300, 500, 435); r["visualReview"] = "Readable Edit, Cursor/Fade/Finish labels, cursor count and fade status updates."; }
            if (human)
            {
                r["observeOnly"] = true; r["end"] = null; r["observePage"] = id + ".lsb"; r["expectedDialog"] = id == "host-functions";
                if (id == "host-functions")
                {
                    r["observePage"] = null;
                    r["visualReview"] = "Readable IME Edit and result Memo before the first file dialog; preserve dialog text and buttons.";
                    var dialog = LsbScript.Read(basic[id + ".lsb"], LmEncoding.Cp932).Commands.Single(c => c.Type == CommandType.VarNew && c.Get<LsbString>("Name").Text == "vk_selectopenfile_ok");
                    r["dialogAt"] = new JsonObject { ["page"] = id + ".lsb", ["line"] = dialog.LineNumber, ["type"] = "VarNew" };
                }
            }
        }
        var menu = Add("menu-layout", "", true, 4, 12, 6, [], entry: "main.lsb");
        menu["observeOnly"] = true; menu["observePage"] = "main.lsb"; menu["end"] = null;
        foreach (string id in new[] { "focus-continue", "focus-pause" })
        {
            var basis = Read(Path.Combine(kit, id, "native", "Verify.exe"));
            var r = Add(id, "focus", false, 12, 22, 12, [27], basis: basis, endpoint: "entry-focus.lsb");
            r["visualReview"] = "Visible Finish label, advancing ticks/audio/x status, and Finish received before natural exit.";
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
        // Standalone continuation probes. A positive endpoint is reachable only from restored game code.
        const string loader = "resume-load.lsb", proof = "resume-proof.lsb";
        var loadPoint = new JsonObject { ["page"] = loader, ["line"] = 0, ["type"] = "GameLoad" };
        void LoadAndProof(Dictionary<string, byte[]> files, int slot, int outputSlot)
        {
            Compile(files, loader, new XElement("Command", Item("GameLoad", ("No", slot.ToString(System.Globalization.CultureInfo.InvariantCulture))), Wait(1500), Item("Terminate")));
            Compile(files, proof, new XElement("Command", Item("GameSave", ("No", outputSlot.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("Caption", Quote("continued after GameLoad"))), Wait(1200), Item("Terminate")));
        }
        void Redirect(Dictionary<string, byte[]> files, string page, int pc, int line, CommandType type, string from, string to)
        {
            var script = LsbScript.Read(files[page], LmEncoding.Cp932); var cmd = script.Commands[pc];
            if (cmd.LineNumber != line || cmd.Type != type || cmd.Get<LabelReference>("Page").Page.Text != from)
                throw new InvalidDataException($"Continuation landmark changed: {page}@{pc}");
            cmd.Arguments["Page"] = new LabelReference(LsbString.FromText(to, LmEncoding.Cp932), 0); files[page] = script.Write();
        }

        const string titleMenu = "ノベルシステム\\プレビューメニュー\\■選択実行.lsb";
        var title = Add("resume-official-title", "", true, 26, 45, 12, [51], basis: official, entry: loader, endpoint: proof, change: files =>
        {
            LoadAndProof(files, 0, 51);
            Redirect(files, "0000006D.lsb", 41, 41, CommandType.Jump, "00000001.lsb", proof);
        });
        void TitleSelection(JsonObject run, int delay)
        {
            run["onlyExplicit"] = true; PollingCheckpoint(run, false, "actionCheckpoint");
            run["requiredLogPoints"] = new JsonArray(Required("load", loadPoint), Required("ready", Landmark(titleMenu, 71, "Wait")),
                Required("hover", Landmark(titleMenu, 88, "If")), Required("click", Landmark(titleMenu, 92, "If")),
                Required("selection", Landmark(titleMenu, 100, "Calc")), Required("new-game", Landmark("0000006D.lsb", 41, "Jump")));
            run["actions"] = new JsonArray(new JsonObject { ["kind"] = "click", ["page"] = titleMenu, ["type"] = "Wait", ["line"] = 71,
                ["delayMs"] = delay, ["afterCheckpoint"] = true, ["hoverMs"] = 800, ["x"] = 320, ["y"] = 283 });
        }
        title["routeSeed"] = "official-23"; TitleSelection(title, 22000); // Sample the background after the old ~20s disappearance.
        var waitTitle = (JsonObject)title.DeepClone(); waitTitle["id"] = "resume-title-wait"; waitTitle["generatedSlot"] = 57; runs.Add(waitTitle);

        // Independent A/B: the stock title constructs its own Cinema and menu. Arm a one-shot
        // timer at the caller's original line 57; neither the menu PCs nor its parameters change.
        const string arm = "title-arm.lsb", snapshot = "title-snapshot.lsb", mark = "title-reenter.lsb";
        void ControlPages(Dictionary<string, byte[]> files)
        {
            LoadAndProof(files, 54, 56); Redirect(files, "0000006D.lsb", 41, 41, CommandType.Jump, "00000001.lsb", proof);
            var caller = LsbScript.Read(files["0000006D.lsb"], LmEncoding.Cp932); var old = caller.Commands[57];
            if (old.LineNumber != 57 || old.Type != CommandType.Calc || !old.Get<LiveParser>("Calc").Render().Contains("選択実行中", StringComparison.Ordinal))
                throw new InvalidDataException("Title control arming landmark changed");
            var command = LscReader.Read(Encoding.UTF8.GetBytes(new XElement("Page", new XElement("Version", 200), new XElement("ParamType", 1),
                new XElement("Command", Item("Call", ("Page", arm), ("Calc", "TRUE")))).ToString())).Commands.Single();
            command.LineNumber = old.LineNumber; caller.Commands[57] = command; files["0000006D.lsb"] = caller.Write();
            Compile(files, arm, new XElement("Command", Item("Calc", ("Calc", "選択実行中 = TRUE")),
                Item("VarNew", ("Name", "title_control_loaded"), ("Type", "1"), ("InitVal", "0"), ("Scope", "0")),
                Item("Timer", ("PR_NAME", Quote("title_probe_timer")), ("PR_DELAY", "3500"), ("PR_ONNOTIFY", Quote(snapshot)), ("PR_PAUSED", "FALSE")), Item("Exit", ("Calc", "TRUE"))));
            Compile(files, snapshot, new XElement("Command", Item("Exit", ("Calc", "Not(Exists(\"選択メニュー\"))")),
                Item("Exit", ("Calc", "ExtractFileName(GetProp(\"選択メニュー\", PR_SOURCE)) != \"ＧＴＥタイトルメニュー.lpm\"")),
                Item("ObjDel", ("Name", Quote("title_probe_timer"))), Item("GameSave", ("No", "54"), ("Caption", Quote("native title at Wait 71")), ("Page", mark)),
                // A timer event can run past GameSave before the scheduler commits it. Keep the
                // readback branch beyond a real yield, whether the slot records the Wait or its successor.
                Wait(1200), Item("Exit", ("Calc", "title_control_loaded != 0")), Wait(1200), Item("Terminate")));
            Compile(files, mark, new XElement("Command", Item("Calc", ("Calc", "title_control_loaded = 1")), Item("Exit", ("Calc", "TRUE"))));
        }
        var nativeTitle = Add("title-native-write", "", true, 12, 45, 12, [54], basis: official, endpoint: snapshot, change: ControlPages);
        nativeTitle["onlyExplicit"] = true;
        nativeTitle["requiredLogPoints"] = new JsonArray(Required("ready", Landmark(titleMenu, 71, "Wait")), Required("save", Landmark(snapshot, 3, "GameSave")),
            Required("terminate", nativeTitle["end"]!.AsObject()));
        nativeTitle["end"] = Point(official, "ノベルシステム\\■終了時.lsb", CommandType.Calc); // The untouched LPB runs this after Terminate.
        ((JsonArray)nativeTitle["actions"]!).Add(new JsonObject { ["page"] = "0000006D.lsb", ["type"] = "TextIns", ["delayMs"] = 1500, ["kind"] = "click", ["x"] = 620, ["y"] = 460 });
        var nativeRead = Add("resume-native-title", "", true, 7, 35, 12, [56], basis: official, entry: loader, endpoint: proof,
            dependency: "title-native-write", inputSlots: [54], change: ControlPages);
        TitleSelection(nativeRead, 0);

        const string story = "000030CF.lsb", portrait = "resume-portrait.lsb";
        var trueEnding = Add("resume-true-portrait", "", true, 40, 120, 40, [52], ["save:true-portrait.gal"], basis: original, entry: loader, endpoint: portrait, change: files =>
        {
            LoadAndProof(files, 0, 52);
            // The 3C9E equipment helper returns BEFORE the credits. Let the authored text/events
            // paint the ruins and both actors; suspend only message advancement once this exact pose exists.
            Redirect(files, story, 509, 568, CommandType.Call, "ノベルシステム\\メッセージボックス\\終了待ち.lsb", portrait);
            Compile(files, portrait, new XElement("Command",
                Item("Wait", ("Calc", "(ExtractFileName(GetProp(\"NPC1\", PR_SOURCE)) != \"エルザ通常憂い.gal\") | (ExtractFileName(GetProp(\"表情\", PR_SOURCE)) != \"立ち【表情普】とまどい.gal\")"), ("Time", "0"), ("StopEvent", "FALSE")),
                Item("SetProp", ("ObjName", Quote("メッセージボックス")), ("ObjProp", "PR_TEXTPAUSED"), ("Value", "TRUE")), Wait(1000),
                Item("Calc", ("Calc", "SaveScreen(\"save:true-portrait.gal\",0,0,FALSE,0)")),
                Item("GameSave", ("No", "52"), ("Caption", Quote("post-credits portrait"))), Wait(1200), Item("Terminate")));
        });
        trueEnding["onlyExplicit"] = true; trueEnding["routeSeed"] = "sample-true";
        trueEnding["portraitExpectation"] = "whole";
        trueEnding["requiredLogPoints"] = new JsonArray(Required("load", loadPoint), Required("true-choice", Landmark(story, 471, "Calc")), Required("equipment", Landmark("00003C9E.lsb", 7, "Exit")),
            Required("credits", Landmark(story, 523, "TextIns")), Required("ruins", Landmark(story, 567, "TextIns")), Required("pose", Landmark(portrait, 4, "GameSave")),
            Required("portrait-idle", Landmark("000000FD.lsb", 34, "VarNew")));
        trueEnding["captureAt"] = Landmark(portrait, 4, "GameSave");
        trueEnding["actions"] = new JsonArray(new JsonObject { ["kind"] = "hold-control", ["page"] = loader, ["type"] = "GameLoad", ["delayMs"] = 300, ["durationMs"] = 6000 },
            new JsonObject { ["kind"] = "click", ["page"] = "ノベルシステム\\選択メニュー\\■選択実行.lsb", ["type"] = "While", ["line"] = 48, ["delayMs"] = 1200, ["hoverMs"] = 600, ["x"] = 400, ["y"] = 273 },
            new JsonObject { ["kind"] = "hold-control", ["page"] = story, ["type"] = "Calc", ["line"] = 471, ["delayMs"] = 100, ["durationMs"] = 95000 });

        var nested = Add("clip-nested", "input", true, 6, 20, 10, [53], Captures("input"), change: files =>
        {
            var commands = XDocument.Load(Path.Combine(kit, "loose", "input.lsc")).Root!.Element("Command")!;
            var outer = commands.Elements().Single(e => e.Element("PR_NAME")?.Value == Quote("parent"));
            var inner = new XElement(outer); outer.AddAfterSelf(inner);
            outer.SetElementValue("PR_LEFT", "40"); outer.SetElementValue("PR_OFFSETX", "-10");
            inner.SetElementValue("PR_NAME", Quote("inner")); inner.SetElementValue("PR_PARENT", Quote("parent"));
            inner.SetElementValue("PR_LEFT", "180"); inner.SetElementValue("PR_TOP", "-12"); inner.SetElementValue("PR_OFFSETX", "-5");
            inner.SetElementValue("PR_WIDTH", "180"); inner.SetElementValue("PR_HEIGHT", "80"); inner.SetElementValue("PR_CLIPLEFT", "5"); inner.SetElementValue("PR_CLIPWIDTH", "55"); inner.SetElementValue("PR_CLIPHEIGHT", "100");
            var b = commands.Elements().Single(e => e.Element("PR_NAME")?.Value == Quote("B"));
            b.SetElementValue("PR_PARENT", Quote("inner")); b.SetElementValue("PR_LEFT", "-15"); b.SetElementValue("PR_TOP", "-5");
            commands.Elements().Single(e => (string?)e.Attribute("Command") == "GameSave").SetElementValue("No", "53");
            Compile(files, "input.lsb", commands);
        });
        Click(nested, "input.lsb", 600, 260, 110); Click(nested, "input.lsb", 1300, 297, 110); Click(nested, "input.lsb", 2000, 320, 110);
        Click(nested, "input.lsb", 2700, 260, 95); Click(nested, "input.lsb", 3500, 510, 405);
        nested["visualReview"] = "Nested negative offsets. B paint x=[240,295), y>=100. Slot53: only the first two of four clicks should notify B; compare BitBlt and saved GAL.";
        nested["expectedBNotifications"] = 2;
        foreach (bool sampleGame in new[] { false, true })
        {
            string id = sampleGame ? "resume-sample" : "resume-official";
            var r = Add(id, "", true, sampleGame ? 30 : 7, sampleGame ? 100 : 30, 12, [50], basis: sampleGame ? original : official,
                entry: loader, endpoint: proof, change: files =>
                {
                    LoadAndProof(files, 0, 50);
                    if (sampleGame)
                    {
                        // This unconditional Jump is immediately AFTER the real 終了待ち Call. No earlier PC moves.
                        const string page = "000030CF.lsb";
                        var script = LsbScript.Read(files[page], LmEncoding.Cp932);
                        if (!script.Commands[322].Get<LabelReference>("Page").Page.Text.Contains("終了待ち", StringComparison.Ordinal)
                            || script.Commands[323].Type != CommandType.Jump || script.Commands[323].LineNumber != 363) throw new InvalidDataException("Sample continuation landmark changed.");
                        script.Commands[323].Arguments["Page"] = new LabelReference(LsbString.FromText(proof, LmEncoding.Cp932), 0);
                        files[page] = script.Write();
                    }
                    else
                    {
                        const string idle = "ノベルシステム\\メッセージボックス\\アイドル時.lsb";
                        const string savedIdle = "resume-original-idle.lsb";
                        var originalIdle = LsbScript.Read(files[idle], LmEncoding.Cp932);
                        foreach (var cmd in originalIdle.Commands)
                            if (cmd.Arguments.GetValueOrDefault("Page") is LabelReference jump && Path.ChangeExtension(jump.Page.Text, ".lsb") == idle)
                                cmd.Arguments["Page"] = jump with { Page = LsbString.FromText(savedIdle, LmEncoding.Cp932) };
                        files[savedIdle] = originalIdle.Write();
                        Compile(files, idle, new XElement("Command", Item("Jump", ("Page", proof), ("Calc", "GetProp(\"メッセージボックス\", PR_INDEX) >= 1")),
                            Item("Jump", ("Page", "resume-original-idle.lsb"), ("Calc", "TRUE"))));
                    }
                });
            r["onlyExplicit"] = true; r["routeSeed"] = sampleGame ? "sample-normal" : "official-10";
            r["forbiddenLogPage"] = "ノベルシステム\\■リセット.lsb";
            r["requiredLogPoints"] = new JsonArray {
                new JsonObject { ["id"] = "load", ["point"] = loadPoint.DeepClone() },
                new JsonObject { ["id"] = "story", ["point"] = new JsonObject { ["page"] = sampleGame ? "000030CF.lsb" : proof,
                    ["line"] = sampleGame ? 363 : 0, ["type"] = sampleGame ? "Jump" : "GameSave" } } };
            ((JsonArray)r["actions"]!).Add(new JsonObject { ["kind"] = "hold-control", ["page"] = loader, ["type"] = "GameLoad", ["delayMs"] = 1800, ["durationMs"] = sampleGame ? 85000 : 20000 });
        }
        foreach (bool pushed in new[] { false, true })
        {
            string id = pushed ? "resume-push-player" : "resume-synthetic";
            var r = Add(id, "", true, 5, 18, 9, [24], entry: loader, endpoint: pushed ? "after-load.lsb" : proof, change: files =>
            {
                LoadAndProof(files, 14, 24);
                var root = new XElement("Command", Item("Call", ("Page", "save-state.lsb"), ("Calc", "TRUE")));
                if (!pushed)
                {
                    // Positive control: no pending PushVar at snapshot time; require the restored callback AND all three returns.
                    var commands = XDocument.Load(Path.Combine(kit, "loose", "nested2.lsc")).Root!.Element("Command")!;
                    commands.Elements().Where(e => e.Element("Calc")?.Value is "PushVar(\"vk_save_value\")" or "PopVar()").Remove();
                    Compile(files, "nested2.lsb", commands);
                    commands = XDocument.Load(Path.Combine(kit, "loose", "after-load.lsc")).Root!.Element("Command")!;
                    commands.Elements().Where(e => e.Element("Calc")?.Value is "PopVar()" or "PushVar(\"vk_save_value\")").Remove();
                    commands.Elements().SkipWhile(e => (string?)e.Attribute("Command") != "GameSave").Remove();
                    commands.Add(Item("Exit", ("Calc", "TRUE")));
                    Compile(files, "after-load.lsb", commands);
                    root.Add(Item("Jump", ("Page", proof), ("Calc", "(vk_save_loaded == 1) & (vk_interop_db == 73) & (vk_interop_before_pop == 99) & (vk_interop_ticks_after > vk_interop_ticks_before)")));
                }
                root.Add(Wait(1200), Item("Terminate")); Compile(files, "resume-seed.lsb", root);
            });
            r["onlyExplicit"] = true; r["requiredLogPoint"] = loadPoint.DeepClone();
            string game = Path.Combine(output, "games", id, "native", "Verify.exe");
            using var vfs = GameFileSystem.Open(game);
            using var vm = LmVm.FromGame(vfs); vm.AttachSaves(new(new())); vm.Start("resume-seed.lsb");
            for (int ms = 0; ms < 6000 && vm.GetSaveCaption(14).Length == 0; ms += 16) vm.Update(ms);
            if (vm.GetSaveCaption(14).Length == 0) throw new InvalidDataException("Player failed to create the slot14 probe input: " + id);
            Directory.CreateDirectory(Path.Combine(output, "seeds")); string seed = "seeds/" + id + ".dat";
            vm.Saves!.File.Write(Path.Combine(output, seed)); r["seed"] = seed;
            r["seedSha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(output, seed))));
            r["seedProvenance"] = "Current Player: resume-seed -> save-state -> nested1 -> nested2 GameSave14";
            if (pushed)
            {
                var self = (JsonObject)r.DeepClone(); self["id"] = "resume-push-native"; self.Remove("seed"); self.Remove("seedSha256"); self.Remove("seedProvenance");
                self["dependency"] = "automatic"; self["inputSlots"] = Array(["GAMESAVEDATA14"]); runs.Add(self);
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
    private static string[] ExtractCaptures(string path) => ExtractCaptures(XDocument.Load(path).Descendants("Calc"));
    private static string[] ExtractCaptures(IEnumerable<XElement> elements) =>
        elements.SelectMany(e => System.Text.RegularExpressions.Regex.Matches(e.Value, "save:[A-Za-z0-9_-]+\\.gal").Select(m => m.Value)).Distinct().ToArray();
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
