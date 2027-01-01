using System.Security.Cryptography;
using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Db;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;

namespace LiveMaker.Core.Vm;

internal sealed record SessionFrame(long? Preparing, long? WaitOwner, bool? DetachedWait);
internal sealed record SessionHover(long Object, bool Hovered, ControlPart HoverPart, ControlPart PressedPart);
internal sealed record PendingSave(bool Load, int Slot, string Caption, string Script, uint Label);
internal sealed record SessionScheduler(int Budget, int StackDepth, bool InstantText, DateTime CalendarEpoch, bool WallCalendar);
internal sealed record SessionRuntime(long Time, long Instructions, VmState State, long NextOrder, VmReadMark? CurrentRead,
    string ReadMessageBox, int MouseX, int MouseY, int RepeatDelay, int RepeatInterval, long? SelectedMenu, string SelectedText,
    string SelectedSource, long? PressedButton, long? Focus, bool BudgetExhausted, PendingSave? Pending, SessionFrame[] Frames,
    string[] DeleteAtExit, Dictionary<string, int[]> FieldWidths, Dictionary<long, byte[]> SiblingOrder, string[] MissingMemory, SessionHover[] Hover,
    int[] VariableOrder, int[] TableOrder, SessionScheduler Scheduler);

// Native slots partition ordinary and persistent lists. Only record how many persistent entries
// preceded each ordinary entry; never put a Status value or table into the snapshot.
internal static class SessionOrder
{
    internal static int[] Capture<T>(IEnumerable<T> items, Func<T, bool> persistent)
    {
        var order = new List<int>(); int count = 0;
        foreach (var item in items) { if (persistent(item)) count++; else order.Add(count); }
        return order.ToArray();
    }
    internal static void Restore<T>(List<T> items, Func<T, bool> persistent, int[] order)
    {
        var latest = items.Where(persistent).ToArray(); var session = items.Where(i => !persistent(i)).ToArray();
        if (session.Length != order.Length) throw new InvalidDataException("Saved collection order differs.");
        items.Clear(); int index = 0;
        for (int i = 0; i < session.Length; i++)
        {
            while (index < latest.Length && index < order[i]) items.Add(latest[index++]);
            items.Add(session[i]);
        }
        while (index < latest.Length) items.Add(latest[index++]);
    }
}

// The native slot and its companion are detached before returning to the player loop. Neither
// capture nor restore dispatches a game save/load or borrows a slot from the player's save.dat.
internal sealed record FrozenVm(SaveRecord Game, VmSaveSupplement Supplement, SessionRuntime Runtime, Dictionary<string, byte[]> Memory,
    VariableEntry[] Variables, MemoryTable[] Tables, string ActiveTable, NativeSaveMapper Mapper)
{
    internal (byte[] Native, byte[] Extra) Encode()
    {
        var record = NativeSaveMapper.CopyFields(Game);
        LmVm.WriteVariableEntries(record, Mapper, Variables);
        record["Database"].Value = Mapper.Database(Tables, ActiveTable, Game.Record("Database"));
        var native = SaveDataCodec.Write(record);
        Supplement.NativeHash = Convert.ToHexStringLower(SHA256.HashData(native));
        Supplement.Strings = NativeSaveMapper.StringFields(record).Select(f => ((LsbString)f.Value).Text).ToArray();
        Supplement.DatabaseStrings = Tables.Select(t => new SavedDbStrings(t.Name, t.Records.Select(row => row.Select(v => v.Type == OperandType.String ? v.AsString() : "").ToArray()).ToArray())).ToList();
        return (native, JsonSerializer.SerializeToUtf8Bytes(Supplement, SessionValueJson.Default.VmSaveSupplement));
    }
}

public sealed partial class LmVm
{
    internal FrozenVm CaptureSession()
    {
        var record = CaptureGame("snapshot", "", 0, deferValues: true);
        long? Live(SceneObject? obj) => obj is not null && Scene.Find(obj.Name) == obj ? obj.Order : null;
        SessionFrame FrameState(Frame frame)
        {
            var wait = frame.Wait;
            var id = Live(wait?.Owner);
            // Only these two predicates close over an object. Never evaluate a script Wait/Calc here.
            bool? detached = wait?.Owner is not null && (id is null || wait.Playback is not null && wait.Owner.TextPlayback != wait.Playback)
                ? wait.ContinueWaiting() : wait?.Detached;
            return new(Live(frame.PreparingMenu), detached is null ? id : null, detached);
        }
        var runtime = new SessionRuntime(Now, InstructionCount, State, Scene.NextOrder, currentRead, readMessageBox,
            Input.MouseX, Input.MouseY, Input.RepeatDelayMs, Input.RepeatIntervalMs, Live(autoSelectedMenu), autoSelectedText,
            autoSelectedSource, Live(autoPressedButton), Live(focusedControl), InstructionBudgetExhausted,
            saveRequest is { } req ? new(req.Load, req.Slot, req.Caption, req.Script, req.Label) : null, frames.Select(FrameState).ToArray(),
            deleteCapturesAtExit.Where(n => n.StartsWith("mem:", StringComparison.OrdinalIgnoreCase)).ToArray(), Expressions.Database.Tables.Where(t => !t.IsStatus).ToDictionary(t => t.Name, t => t.Fields.Select(f => f.ByteLength).ToArray()),
            Scene.Objects.Where(o => !o.NameOrderKey.AsSpan().SequenceEqual(o.SiblingNameOrderKey)).ToDictionary(o => o.Order, o => o.SiblingNameOrderKey),
            restoredMemorySources.ToArray(), Scene.Objects.Where(o => o.Control.Hovered || o.Control.HoverPart != ControlPart.Body || o.Control.PressedPart != ControlPart.Body)
                .OrderBy(o => o.Order).Select(o => new SessionHover(o.Order, o.Control.Hovered, o.Control.HoverPart, o.Control.PressedPart)).ToArray(),
            SessionOrder.Capture(Expressions.Variables.Entries, v => v.Scope == VariableScope.Status), SessionOrder.Capture(Expressions.Database.Tables, t => t.IsStatus),
            new(Options.InstructionsPerUpdate, Options.MaximumStackDepth, Options.InstantText, Options.CalendarEpoch, Options.CalendarClock is not null));
        var tables = Expressions.Database.Tables.Where(t => !t.IsStatus).Select(t =>
        {
            var copy = new MemoryTable(t.Name, false) { RecordNumber = t.RecordNumber }; copy.Fields.AddRange(t.Fields);
            copy.Records.AddRange(t.Records.Select(row => row.ToArray())); return copy;
        }).ToArray();
        var variables = Expressions.Variables.Entries.Where(v => v.Scope != VariableScope.Status).Select(v => v with { Variable = v.Variable.Clone() }).ToArray();
        return new(record, CaptureSupplement(record, false, deferValues: true), runtime, Files?.FreezeMemory() ?? [], variables, tables, Expressions.Database.Active?.Name ?? "", Mapper);
    }

    // Called only on a new VM. Its normal store is already mounted; its status is that of the
    // outgoing session, including changes made since the last native GameSave.
    internal void RestoreSession(byte[] native, byte[] companion, SessionRuntime state, Dictionary<string, byte[]> memory)
    {
        if (state.Time < 0 || state.Instructions < 0 || state.State is not (VmState.Waiting or VmState.Running or VmState.Completed))
            throw new InvalidDataException("Invalid session execution point.");
        foreach (var name in memory.Keys)
            if (name.Length == 0 || GamePath.Normalize(name) != name) throw new InvalidDataException("Invalid memory resource.");
        Files?.RestoreMemory(memory);
        var record = SaveDataCodec.ReadGame(native, new() { Encoding = Expressions.Encoding.GameEncoding, ResolveCommand = ResolveSaveCommand,
            ResolveTrackCount = path => SaveCinemaTracks.Count(Files, path, Expressions.Encoding.GameEncoding) });
        var extra = JsonSerializer.Deserialize(companion, SessionValueJson.Default.VmSaveSupplement);
        if (extra is not { Version: 1 } || extra.NativeHash != Convert.ToHexStringLower(SHA256.HashData(native))) throw new InvalidDataException("Invalid session companion.");
        ApplyStrings(record, extra);
        if (record.Text("AfterLoadScript").Length != 0 || extra.Frames.Count != state.Frames.Length || state.NextOrder is < 0 or long.MaxValue || extra.Objects.Any(o => o.Order < 0 || o.Order >= state.NextOrder)
            || extra.Objects.Select(o => o.Order).Distinct().Count() != extra.Objects.Count || record.Records("Variables").Any(v => v.Get<byte>("Persistent") != 0)
            || record.Record("Database").Records("Tables").Any(t => t.Get<byte>("Persistent") != 0)) throw new InvalidDataException("Invalid session graph.");
        var parents = extra.Objects.ToDictionary(o => o.Name, o => o.Parent, StringComparer.OrdinalIgnoreCase);
        foreach (var name in parents.Keys)
        {
            string parent = name;
            for (int depth = 0; parents.TryGetValue(parent, out var next); depth++)
            { if (depth >= 256) throw new InvalidDataException("Invalid session parent chain."); parent = next; }
        }
        Now = state.Time;
        RestoreGame(record, extra);
        Expressions.Variables.RestoreSessionOrder(state.VariableOrder); Expressions.Database.RestoreSessionOrder(state.TableOrder);
        if (frames.Count != state.Frames.Length || Scene.Objects.Count != extra.Objects.Count) throw new InvalidDataException("Incomplete session graph.");
        var objects = Scene.Objects.ToDictionary(o => o.Order);
        SceneObject? Object(long? order) => order is { } id ? objects[id] : null;
        Scene.NextOrder = state.NextOrder;
        foreach (var (id, key) in state.SiblingOrder) Scene.RestoreSiblingKey(objects[id], key);
        foreach (var hover in state.Hover)
        {
            var control = objects[hover.Object].Control; control.Hovered = hover.Hovered; control.HoverPart = hover.HoverPart; control.PressedPart = hover.PressedPart;
        }
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames[i]; var saved = state.Frames[i]; frame.PreparingMenu = Object(saved.Preparing);
            if (frame.Wait is not { } wait) continue;
            if (saved.DetachedWait is bool waiting) frame.Wait = wait with { ContinueWaiting = () => waiting, Detached = waiting };
            else if (Object(saved.WaitOwner) is { } target)
            {
                var playback = target.TextPlayback;
                frame.Wait = wait with { Owner = target, Playback = wait.Kind == CommandType.TextIns ? playback : null,
                    ContinueWaiting = wait.Kind == CommandType.TextIns ? () => playback is { Finished: false } : () => Scene.Find(target.Name) == target };
            }
        }
        State = state.State; InstructionCount = state.Instructions; InstructionBudgetExhausted = state.BudgetExhausted;
        saveRequest = state.Pending is { } p ? new(p.Load, p.Slot, p.Caption, p.Script, p.Label) : null;
        currentRead = state.CurrentRead; readMessageBox = state.ReadMessageBox;
        Input.MouseX = state.MouseX; Input.MouseY = state.MouseY; Input.RepeatDelayMs = state.RepeatDelay; Input.RepeatIntervalMs = state.RepeatInterval;
        autoSelectedMenu = Object(state.SelectedMenu); autoSelectedText = state.SelectedText; autoSelectedSource = state.SelectedSource;
        autoPressedButton = Object(state.PressedButton); focusedControl = Object(state.Focus);
        foreach (var name in state.DeleteAtExit)
            if (name.StartsWith("mem:", StringComparison.OrdinalIgnoreCase)) deleteCapturesAtExit.Add(name);
            else throw new InvalidDataException("Invalid session resource lifetime.");
        restoredMemorySources.Clear(); restoredMemorySources.UnionWith(state.MissingMemory);
        foreach (var (name, widths) in state.FieldWidths)
        {
            var table = Expressions.Database.Find(name);
            if (table is not { IsStatus: false } || table.Fields.Count != widths.Length) throw new InvalidDataException("Restored table schema differs.");
            for (int i = 0; i < widths.Length; i++) table.Fields[i] = table.Fields[i] with { ByteLength = widths[i] };
        }
    }

    // The suspended world does not exit the game. Its cleanup list and persistence must not run
    // when discarding a failed candidate or retiring the old world after the atomic handoff.
    internal void DetachSession() => disposed = true;

    // This state belongs to the still-running normal save session, not to any .lmsnap file.
    internal void ContinuePersistentSession(LmVm previous)
    {
        deleteCapturesAtExit.UnionWith(previous.deleteCapturesAtExit.Where(p => p.StartsWith("save:", StringComparison.OrdinalIgnoreCase)));
        foreach (var table in previous.Expressions.Database.Tables.Where(t => t.IsStatus))
        {
            var current = Expressions.Database.Find(table.Name)!;
            for (int i = 0; i < table.Fields.Count; i++) current.Fields[i] = table.Fields[i];
        }
    }
}
