using System.Security.Cryptography;
using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;

namespace LiveMaker.Core.Vm;

internal sealed record SessionFrame(long? Preparing, long? WaitOwner, bool? DetachedWait);
internal sealed record PendingSave(bool Load, int Slot, string Caption, string Script, uint Label);
internal sealed record SessionRuntime(long Time, long Instructions, VmState State, long NextOrder, VmReadMark? CurrentRead,
    string ReadMessageBox, int MouseX, int MouseY, int RepeatDelay, int RepeatInterval, long? SelectedMenu, string SelectedText,
    string SelectedSource, long? PressedButton, long? Focus, bool BudgetExhausted, PendingSave? Pending, SessionFrame[] Frames,
    string[] DeleteAtExit, Dictionary<string, int[]> FieldWidths, Dictionary<long, byte[]> SiblingOrder, string[] MissingMemory);

// The native slot and its companion are detached before returning to the player loop. Neither
// capture nor restore dispatches a game save/load or borrows a slot from the player's save.dat.
internal sealed record FrozenVm(SaveRecord Game, VmSaveSupplement Supplement, SessionRuntime Runtime, Dictionary<string, byte[]> Memory)
{
    internal (byte[] Native, byte[] Extra) Encode()
    {
        var native = SaveDataCodec.Write(Game);
        Supplement.NativeHash = Convert.ToHexStringLower(SHA256.HashData(native));
        return (native, JsonSerializer.SerializeToUtf8Bytes(Supplement, VmSaveJson.Default.VmSaveSupplement));
    }
}

public sealed partial class LmVm
{
    internal FrozenVm CaptureSession()
    {
        var record = CaptureGame();
        long? Live(SceneObject? obj) => obj is not null && Scene.Find(obj.Name) == obj ? obj.Order : null;
        SessionFrame FrameState(Frame frame)
        {
            var wait = frame.Wait;
            var id = Live(wait?.Owner);
            // Only these two predicates close over an object. Never evaluate a script Wait/Calc here.
            bool? detached = wait?.Owner is not null && (id is null || wait.Playback is not null && wait.Owner.TextPlayback != wait.Playback)
                ? wait.ContinueWaiting() : null;
            return new(Live(frame.PreparingMenu), id, detached);
        }
        var runtime = new SessionRuntime(Now, InstructionCount, State, Scene.NextOrder, currentRead, readMessageBox,
            Input.MouseX, Input.MouseY, Input.RepeatDelayMs, Input.RepeatIntervalMs, Live(autoSelectedMenu), autoSelectedText,
            autoSelectedSource, Live(autoPressedButton), Live(focusedControl), InstructionBudgetExhausted,
            saveRequest is { } req ? new(req.Load, req.Slot, req.Caption, req.Script, req.Label) : null, frames.Select(FrameState).ToArray(),
            deleteCapturesAtExit.ToArray(), Expressions.Database.Tables.Where(t => !t.IsStatus).ToDictionary(t => t.Name, t => t.Fields.Select(f => f.ByteLength).ToArray()),
            Scene.Objects.Where(o => !o.NameOrderKey.AsSpan().SequenceEqual(o.SiblingNameOrderKey)).ToDictionary(o => o.Order, o => o.SiblingNameOrderKey),
            restoredMemorySources.ToArray());
        return new(record, CaptureSupplement(record, false, []), runtime, Files?.CaptureMemory() ?? []);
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
        var extra = JsonSerializer.Deserialize(companion, VmSaveJson.Default.VmSaveSupplement);
        if (extra is not { Version: 1 } || extra.NativeHash != Convert.ToHexStringLower(SHA256.HashData(native))) throw new InvalidDataException("Invalid session companion.");
        ApplyStrings(record, extra);
        if (record.Text("AfterLoadScript").Length != 0 || extra.Frames.Count != state.Frames.Length || extra.Objects.Any(o => o.Order < 0 || o.Order >= state.NextOrder)
            || extra.Objects.Select(o => o.Order).Distinct().Count() != extra.Objects.Count || record.Records("Variables").Any(v => v.Get<byte>("Persistent") != 0)
            || record.Record("Database").Records("Tables").Any(t => t.Get<byte>("Persistent") != 0)) throw new InvalidDataException("Invalid session graph.");
        Now = state.Time;
        RestoreGame(record, extra);
        if (frames.Count != state.Frames.Length || Scene.Objects.Count != extra.Objects.Count) throw new InvalidDataException("Incomplete session graph.");
        var objects = Scene.Objects.ToDictionary(o => o.Order);
        SceneObject? Object(long? order) => order is { } id ? objects[id] : null;
        Scene.NextOrder = state.NextOrder;
        foreach (var (id, key) in state.SiblingOrder) objects[id].SiblingNameOrderKey = key;
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames[i]; var saved = state.Frames[i]; frame.PreparingMenu = Object(saved.Preparing);
            if (frame.Wait is not { } wait) continue;
            if (saved.DetachedWait is bool waiting) frame.Wait = wait with { ContinueWaiting = () => waiting };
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
            if (name.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || name.StartsWith("save:", StringComparison.OrdinalIgnoreCase)) deleteCapturesAtExit.Add(name);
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
}
