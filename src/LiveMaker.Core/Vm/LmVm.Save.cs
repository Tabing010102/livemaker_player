using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using static LiveMaker.Core.Vm.NativeSaveMapper;

namespace LiveMaker.Core.Vm;

public sealed record VmHistoryEntry(string Group, string Text, string Script, int Command, int Page, double Timestamp)
{
    public byte[]? RichText { get; init; }
    public int Height { get; init; }
    public int LayoutPages { get; init; } = 1;
    public int SourceStart { get; init; }
    public int SourceEnd { get; init; }
}
public sealed record VmReadMark(string Script, int Command, int Page);

public sealed partial class LmVm
{
    private sealed record SaveRequest(bool Load, int Slot, string Caption, string Script, uint Label);
    private SaveRequest? saveRequest;
    private SaveRecord? gameTemplate;
    private SaveRecord? statusTemplate;
    private readonly List<VmHistoryEntry> historyEntries = [];
    private readonly HashSet<VmReadMark> readMarks = [];
    private VmReadMark? currentRead;
    private string readMessageBox = "";
    private bool disposed;
    private readonly HashSet<string> deleteCapturesAtExit = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<VmHistoryEntry> History => historyEntries;
    public IReadOnlySet<VmReadMark> ReadMarks => readMarks;
    public VmSaveStore? Saves { get; private set; }
    private NativeSaveMapper Mapper => new(Expressions.Encoding.GameEncoding);

    /// <summary>Attach before Start/LoadProject so persistent declarations retain their saved values.</summary>
    public void AttachSaves(VmSaveStore store)
    {
        Saves = store;
        if (Files is not null) store.Mount(Files);
        if (store.Find("STATUSSAVEDATA")?.Record is { } status)
        {
            status = Clone(status);
            var extra = ReadSupplement("LMPLAYER_STATUS", status);
            ApplyStrings(status, extra);
            statusTemplate = status;
            currentRead = status.Text("ReadScript").Length == 0 ? null : new(status.Text("ReadScript"), status.Get<int>("ReadCommand"), status.Get<int>("ReadPage"));
            readMessageBox = status.Text("ReadMessageBox");
            RestoreVariables(status, status: true);
            Expressions.Database.Restore(Mapper.ReadDatabase(status.Record("Database")), true, null);
            RestoreDbStrings(extra);
            readMarks.Clear();
            foreach (var marks in status.Records("ReadMarks"))
            {
                var commands = marks.Get<byte[]>("CommandIndices"); var pages = marks.Get<byte[]>("PageIndices");
                for (var i = 0; i < marks.Get<int>("Count"); i++)
                    readMarks.Add(new(marks.Text("Script"), BinaryPrimitives.ReadInt32LittleEndian(commands.AsSpan(i * 4)), BinaryPrimitives.ReadInt32LittleEndian(pages.AsSpan(i * 4))));
            }
        }
    }
    public void Dispose()
    {
        if (disposed) return;
        foreach (var name in deleteCapturesAtExit)
            if (name.StartsWith("mem:", StringComparison.OrdinalIgnoreCase)) Files?.RemoveMemoryFile(name);
            else Saves?.Remove(name);
        SaveStatus(); disposed = true;
    }
    public string GetSaveCaption(int slot) => Saves?.GetCaption(slot) ?? "";
    /// <summary>Deterministic continuation fingerprint, excluding persistent status and host/diagnostic counters.</summary>
    public string GetSaveFingerprint() => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
        CaptureSupplement(CaptureGame(), status: false), VmSaveJson.Default.VmSaveSupplement)));
    public bool SaveGame(int slot, string caption, string afterLoadScript = "", uint afterLoadLabel = 0)
    {
        if (slot < 0 || caption.Length == 0) return false;
        EnsureSaves();
        var record = CaptureGame(caption, afterLoadScript, afterLoadLabel);
        Saves!.Put(VmSaveStore.SlotKey(slot), record);
        var extra = CaptureSupplement(record, status: false, Saves.Find(VmSaveStore.SlotKey(slot))!.GetBytes());
        Saves.Put(VmSaveStore.ExtraKey(slot), JsonSerializer.SerializeToUtf8Bytes(extra, VmSaveJson.Default.VmSaveSupplement));
        SaveStatus();
        Diagnostics.Emit(new(Now, "save", VmSaveStore.SlotKey(slot), Location));
        return true;
    }
    public bool LoadGame(int slot)
    {
        if (slot < 0) return false;
        EnsureSaves();
        if (Saves!.ReadSlot(slot, ResolveSaveCommand) is not { } saved) return false;
        var record = Clone(saved);
        var extra = ReadSupplement(VmSaveStore.ExtraKey(slot), record);
        ApplyStrings(record, extra);
        RestoreGame(record, extra);
        Diagnostics.Emit(new(Now, "load", VmSaveStore.SlotKey(slot), Location));
        return true;
    }
    private void EnsureSaves() { if (Saves is null) AttachSaves(new(Expressions.Encoding)); }
    private bool CommitSaveRequest()
    {
        if (saveRequest is not { } request) return false;
        saveRequest = null;
        if (request.Load) return LoadGame(request.Slot);
        SaveGame(request.Slot, request.Caption, request.Script, request.Label);
        return false;
    }
    public void SaveStatus()
    {
        if (Saves is null) return;
        var m = Mapper; var r = statusTemplate is null ? SaveDataCodec.CreateStatus() : Clone(statusTemplate);
        WriteVariables(r, true);
        m.Set(r, "ReadScript", currentRead?.Script ?? ""); m.Set(r, "ReadCommand", currentRead?.Command ?? 0);
        m.Set(r, "ReadPage", currentRead?.Page ?? 0); m.Set(r, "ReadMessageBox", readMessageBox);
        r["ReadMarks"].Value = readMarks.OrderBy(v => v.Script, StringComparer.Ordinal).ThenBy(v => v.Command).ThenBy(v => v.Page)
            .GroupBy(v => v.Script).Select(g =>
            {
                var commands = new byte[g.Count() * 4]; var pages = new byte[commands.Length]; var index = 0;
                foreach (var mark in g)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(commands.AsSpan(index * 4), mark.Command);
                    BinaryPrimitives.WriteInt32LittleEndian(pages.AsSpan(index++ * 4), mark.Page);
                }
                return m.Record("ReadMarks", m.S("Script", g.Key), I("Count", index),
                    new("CommandIndices", SaveStorage.FixedBytes, commands, commands.Length), new("PageIndices", SaveStorage.FixedBytes, pages, pages.Length));
            }).ToList();
        r["Database"].Value = m.Database(Expressions.Database, true, r.Record("Database"));
        Saves.Put("STATUSSAVEDATA", r);
        var extra = CaptureSupplement(r, status: true, Saves.Find("STATUSSAVEDATA")!.GetBytes());
        Saves.Put("LMPLAYER_STATUS", JsonSerializer.SerializeToUtf8Bytes(extra, VmSaveJson.Default.VmSaveSupplement));
        Saves.Flush();
    }
    /// <summary>Native v200 slot tree. VM-only details are kept separately in the hash-bound companion entry.</summary>
    public SaveRecord CaptureGame(string caption = "snapshot", string afterLoadScript = "", uint afterLoadLabel = 0)
    {
        var m = Mapper; var r = gameTemplate is null ? SaveDataCodec.CreateGame() : Clone(gameTemplate);
        if (afterLoadScript.Length > 0)
        {
            var target = Target(afterLoadScript, afterLoadLabel);
            afterLoadScript = target.Path; afterLoadLabel = checked((uint)target.Pc);
        }
        m.Set(r, "Caption", caption); m.Set(r, "AfterLoadScript", afterLoadScript); m.Set(r, "AfterLoadLabel", checked((int)afterLoadLabel));
        r["Scene"].Value = CaptureScene(r.Record("Scene"), r.Get<int>("Version"));
        r["Histories"].Value = CaptureHistory(r.Records("Histories"));
        r["Project"].Value = CaptureProject();
        WriteVariables(r, false);
        CaptureVariableStack(r);
        m.Set(r, "HistoryMaxCount", systemValues["@HistoryMaxCount"]);
        r["Database"].Value = m.Database(Expressions.Database, false, r.Record("Database"));
        return r;
    }
    private void WriteVariables(SaveRecord r, bool status)
    {
        var m = Mapper;
        var old = r.Records("Variables");
        var variables = Expressions.Variables.Entries.Where(e => (e.Scope == VariableScope.Status) == status).Select(e =>
        {
            var encoded = m.Variable(e);
            var original = old.FirstOrDefault(v => v.Text("Name") == e.Name && v.Get<int>("CallDepth") == e.OwnerDepth && v.Get<byte>("Local") == (e.Scope == VariableScope.Local ? 1 : 0));
            if (original is not null)
            {
                encoded["Flag24"].Value = original["Flag24"].Value;
                // Preserve Extended payloads, legacy duplicate encodings, scalar dimensions and flag bits when unchanged.
                var decoded = m.ReadVariable(original);
                if (decoded is not null && decoded.Variable.Type == e.Variable.Type && decoded.Variable.Values.SequenceEqual(e.Variable.Values)
                    && decoded.Variable.IsArray == e.Variable.IsArray && decoded.Variable.Dimensions.SequenceEqual(e.Variable.Dimensions)) return Clone(original);
            }
            return encoded;
        }).ToList();
        variables.AddRange(old.Where(v => (v.Get<byte>("Type") & 0x7f) == 0).Select(Clone));
        r["Variables"].Value = variables;
    }
    private void RestoreVariables(SaveRecord r, bool status)
    {
        if (r.Records("Variables").Any(v => (v.Get<byte>("Type") & 0x7f) == 0)) ReportUnimplemented("save", "variable-reference");
        Expressions.Variables.Restore(r.Records("Variables").Select(Mapper.ReadVariable).OfType<VariableEntry>(), status);
    }
    private SaveCommandKind ResolveSaveCommand(string path, int pc)
    {
        var script = scripts.Load(path);
        return (uint)pc < script.Commands.Count ? CommandKind(script.Commands[pc].Type) : SaveCommandKind.None;
    }
    private static SaveCommandKind CommandKind(CommandType type) => type switch
    {
        CommandType.Wait => SaveCommandKind.Wait, CommandType.Flip => SaveCommandKind.Flip,
        CommandType.MovieStop => SaveCommandKind.MovieStop, CommandType.TextIns => SaveCommandKind.TextIns, _ => SaveCommandKind.None
    };
    private SaveRecord CaptureProject()
    {
        var m = Mapper; var r = SaveDataCodec.CreateGame().Record("Project");
        if (Current is { } current)
        {
            m.Set(r, "Script", current.Path); m.Set(r, "PC", current.Pc - (current.Wait is null ? 0 : 1));
            m.Set(r, "Suspended", current.Wait is not null); m.Set(r, "Sender", current.Sender);
            r["Parameters"].Value = m.StringList(current.Parameters.Values.Select(v => v.AsString()));
            if (current.Wait is not null) r.Fields.Add(R("CommandState", CaptureCommand(current.Wait)));
        }
        if (frames.Count > 1) r["BaseFrame"].Value = CaptureFrame(frames[0]);
        r["Frames"].Value = frames.Skip(1).Take(Math.Max(0, frames.Count - 2)).Select(CaptureFrame).ToList();
        return r;
    }
    private SaveRecord CaptureFrame(Frame frame)
    {
        var m = Mapper; var r = SaveDataCodec.CreateFrame();
        m.Set(r, "Script", frame.Path); m.Set(r, "PC", frame.Pc - (frame.Wait is null ? 0 : 1));
        m.Set(r, "Suspended", frame.Wait is not null); m.Set(r, "Sender", frame.Sender);
        r["Parameters"].Value = m.StringList(frame.Parameters.Values.Select(v => v.AsString()));
        if (frame.Wait is not null) r["CommandStateBytes"].Value = SaveDataCodec.Write(CaptureCommand(frame.Wait));
        r["ResultType"].Value = (byte)frame.Result.Type;
        r.Fields.Add(R("Result", m.Parameter(frame.ResultValues)));
        return r;
    }
    private SaveRecord CaptureCommand(WaitState wait)
    {
        var m = Mapper; var kind = CommandKind(wait.Kind); var r = new SaveRecord(kind.ToString());
        if (kind == SaveCommandKind.None) return r;
        r.Fields.Add(new("Signature", SaveStorage.FixedBytes, "live100"u8.ToArray(), 7));
        if (kind == SaveCommandKind.Wait)
            r.Fields.AddRange([I("StartTime", 0), I("Duration", wait.Deadline is { } deadline ? checked((int)Math.Max(0, deadline - Now)) : 0), B("StopEvent", wait.StopEvents)]);
        else
        {
            if (kind is SaveCommandKind.TextIns or SaveCommandKind.MovieStop) r.Fields.Add(m.S("Component", wait.Target));
            r.Fields.AddRange([B("Flag0", false), B("Flag1", wait.StopEvents)]);
        }
        return r;
    }
    private void RestoreGame(SaveRecord r, VmSaveSupplement? extra)
    {
        var project = r.Record("Project");
        var savedFrames = new List<SaveRecord>();
        if (project.Record("BaseFrame").Text("Script").Length != 0) savedFrames.Add(project.Record("BaseFrame"));
        savedFrames.AddRange(project.Records("Frames"));
        if (project.Text("Script").Length != 0) savedFrames.Add(project);
        if (savedFrames.Count > Options.MaximumStackDepth) throw new InvalidDataException("Saved stack exceeds VM limit.");
        var restored = savedFrames.Select((f, i) =>
        {
            var detail = extra?.Frames.ElementAtOrDefault(i);
            var path = f.Text("Script"); var script = scripts.Load(path); var suspended = f.Get<byte>("Suspended") != 0;
            var pc = f.Get<int>("PC") + (suspended ? 1 : 0);
            if ((uint)pc > script.Commands.Count) throw new InvalidDataException("Saved PC is outside the script.");
            var frame = new Frame(path, script, pc, f.Records("Parameters").Select(p => p.Text("Value")).ToArray(), f.Text("Sender"), detail?.ResultVariable ?? "", detail?.EventKey, detail?.IsEvent ?? false);
            if (detail is not null)
            {
                frame.IsAfterLoad = detail.IsAfterLoad;
                frame.Result = detail.Result.Value();
                if (detail.ResultItems is { } values)
                {
                    frame.ResultValues.Replace(values.Select(v => v.Value()));
                    if (detail.ResultShape is { Length: > 1 } shape) frame.ResultValues.Resize(shape);
                }
                foreach (var branch in detail.Branches) frame.Branches.Add(branch.Key, branch.Value);
            }
            return frame;
        }).ToList();
        // Validate companion text before replacing the live scene.
        var texts = extra?.Objects.Where(o => o.Text is not null).ToDictionary(o => o.Name, o => TextPlayback.Restore(o.Text!, Now), StringComparer.OrdinalIgnoreCase);
        if (extra is null) texts = RestoreNativeTexts(r);
        Scene.Clear(); frames.Clear(); events.Clear(); activeEvents.Clear(); mediaStops.Clear(); Flip = null; saveRequest = null;
        RestoreVariables(r, false);
        RestoreVariableStack(r, extra?.LegacyVariableStack);
        Expressions.Database.Restore(Mapper.ReadDatabase(r.Record("Database")), false, r.Record("Database").Text("SelectedTable"));
        RestoreDbStrings(extra);
        frames.AddRange(restored); Expressions.Variables.Depth = StackDepth;
        Width = r.Record("Scene").Get<int>("Width"); Height = r.Record("Scene").Get<int>("Height");
        RestoreScene(r.Record("Scene"), extra, texts);
        if (Scene.Objects.LastOrDefault(o => o.TextPlayback is { DisplayOnly: false, Playing: true }) is { TextPlayback: { } activeText } activeMessage)
        { currentRead = new(activeText.Origin.Script, activeText.Origin.Instruction, activeText.PageIndex); readMessageBox = activeMessage.Name; }
        RestoreHistory(r.Records("Histories"), extra is null);
        if (extra is not null) { historyEntries.Clear(); historyEntries.AddRange(extra.History); }
        systemValues["@HistoryMaxCount"] = r.Get<int>("HistoryMaxCount");
        var queue = r.Record("Scene").Records("PendingEvents");
        for (var i = 0; i < queue.Count; i++)
        {
            var evt = queue[i]; var detail = extra?.Events.ElementAtOrDefault(i);
            events.Enqueue(new(evt.Text("Script"), evt.Text("Sender"), (PropertyType)evt.Get<byte>("EventType"), evt.Records("Parameters").Select(p => p.Text("Value")).ToArray(), detail?.Key, detail?.Origin));
            if (detail?.Key is { } key) activeEvents.Add(key);
        }
        if (extra is not null)
        {
            systemValues.Clear(); foreach (var (key, value) in extra.SystemValues) systemValues[key] = value.Value();
            Expressions.Functions.RandomState = extra.RandomState; Expressions.TempVariable = extra.TempVariable;
            PageCount = extra.PageCount; Location = extra.Location;
            foreach (var (name, remaining) in extra.MediaStops) mediaStops[name] = Now + remaining;
            Flip = extra.Flip is { } flip ? flip with { StartMs = Now + flip.StartMs } : null;
        }
        for (var i = 0; i < frames.Count; i++)
        {
            var frame = frames[i]; var wait = extra?.Frames.ElementAtOrDefault(i)?.Wait;
            if (wait is not null) RestoreWait(frame, wait);
            else if (savedFrames[i].Get<byte>("Suspended") != 0) RestoreNativeWait(frame, savedFrames[i]);
            if (frame.EventKey is { } key) activeEvents.Add(key);
        }
        gameTemplate = Clone(r);
        State = Current?.Wait is not null ? VmState.Waiting : frames.Count == 0 ? VmState.Completed : VmState.Running;
        if (r.Text("AfterLoadScript").Length > 0)
        {
            Push(r.Text("AfterLoadScript"), checked((uint)r.Get<int>("AfterLoadLabel")), [], "", "", null);
            Current!.IsAfterLoad = true; State = VmState.Running;
        }
    }
    private void RestoreWait(Frame frame, SavedWait wait)
    {
        var deadline = wait.Remaining is { } remaining ? Now + remaining : (long?)null;
        var command = frame.Script.Commands[Math.Max(0, frame.Pc - 1)];
        Func<bool> condition = wait.Kind switch
        {
            CommandType.Wait => () => Evaluate(command, "Calc", LmValue.From(true)).AsBool(),
            CommandType.TextIns => () => Scene.Find(wait.Target)?.TextPlayback is { Finished: false },
            CommandType.MovieStop => () => Scene.Find(wait.Target) is not null,
            CommandType.Flip => () => deadline is { } end && Now < end,
            _ => () => false
        };
        frame.Wait = new(condition, deadline, wait.StopEvents, wait.Kind, wait.Target);
    }
    private void RestoreNativeWait(Frame frame, SaveRecord native)
    {
        var kind = frame.Script.Commands[Math.Max(0, frame.Pc - 1)].Type;
        var state = native.Fields.FirstOrDefault(f => f.Name == "CommandState")?.Value as SaveRecord;
        if (state is null && native.Fields.FirstOrDefault(f => f.Name == "CommandStateBytes")?.Value is byte[] bytes)
            state = SaveDataCodec.ReadCommandState(bytes, CommandKind(kind));
        long? remaining = kind == CommandType.Wait && state is not null && state.Get<int>("Duration") > 0 ? state.Get<int>("Duration") : null;
        RestoreWait(frame, new(kind, state?.Fields.Any(f => f.Name == "Component") == true ? state.Text("Component") : "", remaining,
            state?.Fields.FirstOrDefault(f => f.Name is "StopEvent" or "Flag1")?.Value is byte stop && stop != 0));
    }
    private VmSaveSupplement CaptureSupplement(SaveRecord record, bool status, byte[]? nativeBytes = null)
    {
        var extra = new VmSaveSupplement
        {
            BrightnessModel = 1,
            NativeHash = Convert.ToHexStringLower(SHA256.HashData(nativeBytes ?? SaveDataCodec.Write(record))),
            Strings = StringFields(record).Select(f => ((LsbString)f.Value).Text).ToArray(),
            DatabaseStrings = Expressions.Database.Tables.Where(t => t.IsStatus == status).Select(t => new SavedDbStrings(t.Name,
                t.Records.Select(row => row.Select(v => v.Type == OperandType.String ? v.AsString() : "").ToArray()).ToArray())).ToList()
        };
        if (status) return extra;
        extra.LegacyVariableStack = CaptureLegacyVariableStack(record);
        extra.Frames = frames.Select(f => new SavedFrame(f.ResultVariable, SavedValue.From(f.Result), f.IsEvent, f.EventKey, new(f.Branches),
            f.Wait is { } w ? new(w.Kind, w.Target, w.Deadline - Now, w.StopEvents) : null,
            f.ResultValues.IsArray ? f.ResultValues.Values.Select(SavedValue.From).ToArray() : null,
            f.ResultValues.IsArray ? f.ResultValues.Dimensions.ToArray() : null, f.IsAfterLoad)).ToList();
        extra.Objects = Scene.Objects.OrderBy(o => o.Order).Select(o => new SavedObject(o.Name, o.Parent, o.Order, o.Origin,
            o.Properties.ToDictionary(p => p.Key, p => SavedValue.From(p.Value)), o.TextPlayback?.Save(o.SuspendedAt ?? Now),
            o.MenuItems.Select(i => new SavedMenuItem(i.Name, i.Group, i.Enabled, i.Visible, i.Selected, i.Checked, i.OriginalIndex, i.Settled, i.Leaving, SaveControlAnimation(i.Animation, o.SuspendedAt ?? Now))).ToArray(),
            o.Kind == SceneObjectKind.Timer ? o.NextTimerTick - (o.SuspendedAt ?? Now) : 0, Scene.InCabinet(o), o.MediaWasPlaying,
            o.Kind is SceneObjectKind.Sound or SceneObjectKind.Movie ? MediaHost(o).GetPlayback(o.Name) : null, SaveControl(o))
        {
            Cinema = CaptureCinema(o.Cinema),
            PropertyMotion = CapturePropertyMotion(o.PropertyMotion),
            Visual = CaptureVisual(o.Visual),
            PreviewSelection = o.PreviewSelection is { } selection ? new(selection.Index, selection.ElapsedMs, selection.Complete, CaptureCinema(selection.Cinema)) : null
        }).ToList();
        extra.Events = events.Select(e => new SavedEvent(e.Key, e.Origin)).ToList();
        extra.History = historyEntries.ToList();
        extra.SystemValues = systemValues.ToDictionary(p => p.Key, p => SavedValue.From(p.Value));
        extra.MediaStops = mediaStops.ToDictionary(p => p.Key, p => p.Value - (Scene.Find(p.Key)?.SuspendedAt ?? Now));
        extra.RandomState = Expressions.Functions.RandomState; extra.TempVariable = Expressions.TempVariable;
        extra.PageCount = PageCount; extra.State = State; extra.Location = Location;
        extra.Flip = Flip is { } flip ? flip with { StartMs = flip.StartMs - Now } : null;
        return extra;
    }
    private VmSaveSupplement? ReadSupplement(string key, SaveRecord native)
    {
        if (Saves?.Find(key) is not { } entry) return null;
        VmSaveSupplement extra;
        try { extra = JsonSerializer.Deserialize(entry.GetBytes(), VmSaveJson.Default.VmSaveSupplement) ?? throw new InvalidDataException("empty supplement"); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            Diagnostics.Warn(Now, $"Ignored VM save supplement key={key}; reason=invalid-json:{ex.Message}", Location);
            return null;
        }
        var expected = Convert.ToHexStringLower(SHA256.HashData(SaveDataCodec.Write(native)));
        if (extra.Version != 1)
        {
            Diagnostics.Warn(Now, $"Ignored VM save supplement key={key}; reason=version:{extra.Version}; expectedVersion=1", Location);
            return null;
        }
        if (!string.Equals(extra.NativeHash, expected, StringComparison.OrdinalIgnoreCase))
        {
            Diagnostics.Warn(Now, $"Ignored VM save supplement key={key}; reason=native-hash-mismatch; expected={expected}; actual={extra.NativeHash}", Location);
            return null;
        }
        return extra;
    }
    private void ApplyStrings(SaveRecord r, VmSaveSupplement? extra)
    {
        if (extra is null) return;
        var fields = StringFields(r).ToArray();
        if (fields.Length != extra.Strings.Length) throw new InvalidDataException("VM save string map does not match native data.");
        for (var i = 0; i < fields.Length; i++)
            if (((LsbString)fields[i].Value).Text != extra.Strings[i]) fields[i].Value = Mapper.String(extra.Strings[i]);
    }
    private void RestoreDbStrings(VmSaveSupplement? extra)
    {
        if (extra is null) return;
        foreach (var saved in extra.DatabaseStrings)
        {
            var table = Expressions.Database.Find(saved.Table);
            if (table is null || table.Records.Count != saved.Rows.Length) throw new InvalidDataException("VM DB supplement does not match native data.");
            for (var row = 0; row < saved.Rows.Length; row++)
                for (var column = 0; column < table.Fields.Count; column++)
                    if (table.Fields[column].Type == OperandType.String) table.Records[row][column] = saved.Rows[row][column];
        }
    }
    private List<SaveRecord> CaptureHistory(List<SaveRecord> templates)
    {
        var m = Mapper;
        return historyFormats.Keys.Union(historyEntries.Select(h => h.Group), StringComparer.OrdinalIgnoreCase).Select(name =>
        {
            var g = historyEntries.Where(h => h.Group.Equals(name, StringComparison.OrdinalIgnoreCase));
            var original = templates.FirstOrDefault(t => t.Text("Name") == name);
            var r = original is null ? SaveDataCodec.CreateHistory() : Clone(original); m.Set(r, "Name", name);
            var format = historyFormats.GetValueOrDefault(name);
            if (format is not null)
            {
                string[] fields = ["Group_00C", "Group_010", "Group_014", "Group_018", "Group_01C", "Group_020"];
                int[] values = [format.FontHeight, format.Border, format.Shadow, format.Width, format.Height, format.LineSpace];
                for (var i = 0; i < fields.Length; i++) m.Set(r, fields[i], values[i]);
            }
            m.Set(r, "Native_03C", GetHistoryMaxCount(name));
            r["Entries"].Value = g.Where(h => h.Script.Length == 0).Select(h => m.Record("HistoryEntry", m.S("Text", h.Text), I("CommandIndex", h.Command), I("PageIndex", h.Page),
                new("Timestamp", SaveStorage.FixedBytes, BitConverter.GetBytes(h.Timestamp), 8))).ToList();
            r["Formats"].Value = g.Where(h => h.Script.Length > 0).Select(h => m.Record("HistoryFormat",
                L("Entries", [m.Record("FormatEntry", m.S("Name", h.Script), I("Native_008", h.Command), I("Native_00C", h.SourceStart),
                    I("Native_010", h.SourceEnd), I("Native_014", h.Height), m.S("Extra", ""))]), I("CurrentIndex", h.Height))).ToList();
            return r;
        }).ToList();
    }
    private void RestoreHistory(List<SaveRecord> groups, bool resolveSources)
    {
        historyEntries.Clear();
        historyFormats.Clear();
        foreach (var group in groups)
        {
            historyFormats[group.Text("Name")] = new(group.Get<int>("Group_00C"), group.Get<int>("Group_010"), group.Get<int>("Group_014"),
                group.Get<int>("Group_018"), group.Get<int>("Group_01C"), group.Get<int>("Group_020"), group.Get<int>("Native_03C"));
            foreach (var entry in group.Records("Entries")) historyEntries.Add(new(group.Text("Name"), entry.Text("Text"), "", entry.Get<int>("CommandIndex"), entry.Get<int>("PageIndex"), BitConverter.ToDouble(entry.Get<byte[]>("Timestamp"))));
            if (resolveSources) RestoreNativeHistoryFormats(group);
        }
    }
}
