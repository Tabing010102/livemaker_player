using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Audio;
using LiveMaker.Player;
using LiveMaker.Player.Diagnostics;
using Raylib_cs;

if (args.Length < 6) throw new ArgumentException("MODE CUT FOLLOW [Player arguments including game, --log, --save-dir]");
string mode = args[0]; long cut = long.Parse(args[1]); int follow = int.Parse(args[2]); var options = PlayerCommandLine.Parse(args[3..]);
if (mode is not ("baseline" or "record" or "resume" or "in-process") || cut < 0 || cut % options.FrameMs != 0 || follow < 1) throw new ArgumentException("Invalid comparison mode or frame range.");
if (options.SaveDirectory is null || options.Log is null || !Directory.Exists(Environment.GetEnvironmentVariable("LM_DATA_DIR"))) throw new ArgumentException("An isolated save, log and data root are required.");
var output = Path.GetDirectoryName(Path.GetFullPath(options.Log))!;
var port = new DebugCommandQueue(); bool observing = false, restored = false; long end = cut + follow * options.FrameMs;
bool resume = mode == "resume", inProcess = mode == "in-process";
Task<DebugReply>? saving = null, restoring = null; var timer = new Stopwatch(); double pause = 0, write = 0, first = 0; long bytes = 0;
string? savedId = null; string saves = options.SaveDirectory; Directory.CreateDirectory(saves);
using var file = File.CreateText(options.Log); using var trace = File.CreateText(Path.Combine(output, "trace.jsonl"));
using var states = File.CreateText(Path.Combine(output, "state.jsonl")); using var pixels = File.CreateText(Path.Combine(output, "rgba.jsonl"));
int observed = 0; var enter = (Environment.GetEnvironmentVariable("LM_SNAPSHOT_ENTER") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToHashSet();
if (resume)
    savedId = Path.GetFileNameWithoutExtension(Directory.GetFiles(Path.Combine(saves, "snapshots"), "*.lmsnap").Single());
var result = GameApplication.Execute(options with
{
    NoAudio = true, VirtualTime = true, Hidden = true, NoSplash = true, DebugCommands = port, ConsoleLanguage = "en", ExitMs = 0, WallTimeoutMs = 180000,
    SnapshotPause = span => { if (saving is not null && savedId is null) pause = span.TotalMilliseconds; },
    FrameDriver = f =>
    {
        if (saving is not null && savedId is null && (!inProcess || f.Now >= cut + 512)) { _ = saving.GetAwaiter().GetResult(); write = timer.Elapsed.TotalMilliseconds; }
        if (restoring is { IsCompleted: true } && !restoring.Result.Success) throw new InvalidDataException(restoring.Result.Text);
        if (resume && !restored) return;
        if (enter.Count > 0)
        {
            bool down = enter.Contains(f.Now), up = enter.Contains(f.Now - options.FrameMs);
            if ((down || up) && !PostMessageW(f.Window!.Handle, down ? 0x100u : 0x101u, 13, down ? 0x001c0001 : unchecked((int)0xc01c0001))) throw new IOException("PostMessageW failed.");
            const KeyboardKey key = KeyboardKey.Enter;
            f.InputRouter!(new(new(-1, -1), false, false, false, false, 0, Raylib.IsKeyPressed(key) ? [(int)key] : [], Raylib.IsKeyReleased(key) ? [(int)key] : [], Raylib.IsKeyDown(key) ? [(int)key] : [], "", "", 0));
        }
        if (f.Now == 0 && Environment.GetEnvironmentVariable("LM_SNAPSHOT_GLYPH_MS") is { Length: > 0 } delay)
        {
            var box = f.Vm.Scene.Objects.Single(o => o.TextPlayback is { Playing: true, DisplayOnly: false }); f.Vm.SetProperty(box.Name, PropertyType.PR_DELAY, int.Parse(delay));
        }
        if (f.Now == options.FrameMs && Environment.GetEnvironmentVariable("LM_SNAPSHOT_CINEMA") == "1")
        {
            var script = new VfsScriptSource(f.Vm.Files!, f.Vm.Expressions.Encoding).Load("00000B6A.lsb");
            var cg = script.Commands[685].Text!.Glyphs.OfType<EventGlyph>().First(g => g.Name == "CREATECG" && g.Parameters.Any(p => p.EndsWith("侵攻図01.lcm", StringComparison.Ordinal)));
            f.Vm.QueueObjectEvent(f.Vm.Scene.Objects.Single(o => o.TextPlayback is { DisplayOnly: false, Finished: false }), PropertyType.PR_ONNOTIFY, cg.Parameters);
        }
    },
    Presented = probe =>
    {
        var frame = probe.Frame; var vm = frame.Vm;
        if (resume && restoring is null)
        {
            timer.Restart(); restoring = port.Submit("snapshot restore " + savedId); return;
        }
        if (probe.Restored) { restored = true; first = timer.Elapsed.TotalMilliseconds; }
        if (saving is { IsCompleted: true } && savedId is null)
        {
            if (!saving.Result.Success) throw new InvalidDataException(saving.Result.Text);
            string snap = Directory.GetFiles(Path.Combine(saves, "snapshots"), "*.lmsnap").Single(); savedId = Path.GetFileNameWithoutExtension(snap);
            bytes = new FileInfo(snap).Length;
            if (write == 0) write = timer.Elapsed.TotalMilliseconds;
            if (!inProcess) frame.Stop = true;
        }
        if (inProcess && savedId is not null && restoring is null && frame.Now >= cut + 512)
        {
            File.WriteAllText(Path.Combine(output, "before-restore.json"), JsonSerializer.Serialize(new { vm.Now, vm.Location, vm.InstructionCount, Scene = LiveState(vm) }));
            timer.Restart(); restoring = port.Submit("snapshot restore " + savedId);
        }
        if (frame.Now == cut && saving is null && (inProcess || mode == "record"))
        {
            // Supply the cold process the identical *normal* persistent progress at N. This file is
            // independent of the snapshot and can be changed to exercise newer unlocks/other slots.
            vm.SaveStatus(); File.Copy(Path.Combine(saves, "save.dat"), Path.Combine(output, "normal-at-cut.dat"));
            timer.Restart(); saving = port.Submit("snapshot save");
        }
        if (mode == "record" || (inProcess || resume) && !restored || frame.Now < cut) return;
        if (!observing)
        {
            if (frame.Now != cut) throw new InvalidDataException("First restored frame has the wrong clock.");
            File.WriteAllText(Path.Combine(output, "moment.json"), JsonSerializer.Serialize(new { vm.Now, vm.Location, vm.State, vm.InstructionCount,
                Stack = vm.GetExecutionStack(), Flip = vm.Flip, Objects = vm.Scene.Objects.Count, Live = LiveState(vm),
                Text = vm.Scene.Objects.Where(o => o.TextPlayback is { DisplayOnly: false, Finished: false }).Select(o => new { o.Name, o.TextPlayback!.GlyphIndex,
                    o.TextPlayback.VisibleText, o.TextPlayback.AtPageBoundary, Partial = o.TextPlayback.PlayedGlyphs.Count(g => o.TextPlayback.Opacity(g.LayoutIndex, vm.Now, o.Get(PropertyType.PR_DELAY).AsInt()) is > 0 and < 1) }),
                Cinema = vm.Scene.Objects.Where(o => o.Cinema is { Clock.IsComplete: false, Clock.Paused: false }).Select(o => new { o.Name, o.Cinema!.Source, o.Cinema.Frame, o.Cinema.Timeline.DurationFrames }) }));
            vm.Diagnostics.Trace += e => trace.WriteLine(JsonSerializer.Serialize(e)); vm.Options.TraceInstructions = observing = true;
        }
        var state = vm.CaptureSession(); var encoded = state.Encode();
        states.WriteLine(JsonSerializer.Serialize(new { vm.Now, vm.InstructionCount, vm.State, Runtime = state.Runtime, Stack = vm.GetExecutionStack(), Native = Hash(encoded.Native), Extra = Hash(encoded.Extra),
            Mem = state.Memory.OrderBy(p => p.Key).Select(p => new { p.Key, Hash = Hash(p.Value) }), Audio = ((MixerAudioHost)vm.Audio).CaptureSession(), Live = LiveState(vm) }));
        var image = probe.Renderer.Capture(); pixels.WriteLine(JsonSerializer.Serialize(new { vm.Now, image.Width, image.Height, Sha256 = Hash(image.Pixels) }));
        if (vm.Now == cut || vm.Now == cut + follow / 2 * options.FrameMs || vm.Now == end)
        { using var png = File.Create(Path.Combine(output, $"{vm.Now}.png")); StandardImageCodec.WritePng(image, png); }
        observed++; if (vm.Now == end) frame.Stop = true;
    }
}, new PlayerLog(file: file));
if (mode == "record" ? savedId is null : observed != follow + 1) throw new InvalidDataException($"Incomplete {mode} run: {string.Join(';', result.Errors)}");
File.WriteAllText(Path.Combine(output, "metric.json"), JsonSerializer.Serialize(new { mode, pid = Environment.ProcessId, cut, follow, bytes, pause, write, first, observed }));

static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
static string LiveState(LmVm vm)
{
    using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
    void Value(LiveMaker.Core.Expressions.LmValue v)
    {
        w.Write((int)v.Type);
        if (v.Type != OperandType.String) { w.Write(v.AsFloat()); return; }
        w.Write(v.AsString()); var raw = NativeStringBytes.Original(v.AsString(), vm.Expressions.Encoding.GameEncoding); w.Write(raw?.Length ?? -1); if (raw is not null) w.Write(raw);
    }
    // Persistent data comes from the independently supplied normal save; its later changes are tested separately.
    foreach (var e in vm.Expressions.Variables.Entries.Where(e => e.Scope != VariableScope.Status))
    { w.Write(e.Name); w.Write((int)e.Scope); w.Write(e.OwnerDepth); w.Write((int)e.Variable.Type); w.Write(e.Variable.IsArray); foreach (var d in e.Variable.Dimensions) w.Write(d); foreach (var v in e.Variable.Values) Value(v); }
    w.Write(vm.Expressions.Database.Active?.Name ?? "");
    foreach (var t in vm.Expressions.Database.Tables.Where(t => !t.IsStatus))
    { w.Write(t.Name); w.Write(t.RecordNumber); foreach (var f in t.Fields) { w.Write(f.Name); w.Write((int)f.Type); w.Write(f.ByteLength); } foreach (var row in t.Records) foreach (var v in row) Value(v); }
    foreach (var o in vm.Scene.Objects.OrderBy(o => o.Order))
    {
        w.Write(o.Name); w.Write(o.Parent); w.Write(o.Order); w.Write((int)o.Kind); foreach (var p in o.Properties.OrderBy(p => p.Key)) { w.Write((int)p.Key); Value(p.Value); }
        w.Write(o.Control.Hovered); w.Write(o.Control.Held); w.Write(o.Control.Pressed); w.Write(o.Control.PressedIndex); w.Write((int)o.Control.PressedPart); w.Write((int)o.Control.HoverPart);
        w.Write(o.TextPlayback?.VisibleText ?? ""); w.Write(o.TextPlayback?.GlyphIndex ?? -1); w.Write(o.Cinema?.Frame ?? -1);
    }
    return Hash(stream.ToArray());
}

[DllImport("user32", ExactSpelling = true)]
[return: MarshalAs(UnmanagedType.Bool)]
static extern bool PostMessageW(nint window, uint message, nuint wParam, nint lParam);
