using LiveMaker.Core.Formats.SaveDat;

namespace LiveMaker.Core.Vm;

/// <summary>Isolated diagnostic checkpoint, including status, save slots and mem: resources.</summary>
public sealed class VmCheckpoint
{
    internal Dictionary<string, byte[]> Entries { get; init; } = [];
    internal Dictionary<string, byte[]> Memory { get; init; } = [];
    internal Dictionary<string, byte[]> ReservedEntries { get; init; } = [];
    internal long Time { get; init; }
    internal bool LeftDown { get; init; }
    internal string? SelectedMenu { get; init; }
    internal string SelectedText { get; init; } = "";
    internal string SelectedSource { get; init; } = "";
    internal string? PressedButton { get; init; }
}

public sealed partial class LmVm
{
    /// <summary>Capture without writing to the attached save directory or replacing a game slot.</summary>
    public VmCheckpoint CaptureCheckpoint()
    {
        var original = Saves;
        var isolated = new VmSaveStore(Expressions.Encoding);
        if (original is not null)
            foreach (var entry in original.File.Entries) isolated.File.Entries.Add(new() { Name = entry.Name, Payload = new(entry.GetBytes()) });
        var reserved = new[] { VmSaveStore.SlotKey(int.MaxValue), VmSaveStore.ExtraKey(int.MaxValue) }
            .Select(isolated.Find).OfType<SaveDatEntry>().ToDictionary(e => e.Name, e => e.GetBytes(), StringComparer.OrdinalIgnoreCase);
        Saves = isolated;
        try
        {
            SaveGame(int.MaxValue, "diagnostic checkpoint");
            return new()
            {
                Entries = isolated.File.Entries.ToDictionary(e => e.Name, e => e.GetBytes(), StringComparer.OrdinalIgnoreCase),
                ReservedEntries = reserved,
                Memory = Files?.CaptureMemory() ?? [], Time = Now, LeftDown = Input.LeftDown,
                SelectedMenu = autoSelectedMenu is { } selected && ReferenceEquals(Scene.Find(selected.Name), selected) ? selected.Name : null,
                SelectedText = autoSelectedText, SelectedSource = autoSelectedSource,
                PressedButton = autoPressedButton is { } pressed && ReferenceEquals(Scene.Find(pressed.Name), pressed) ? pressed.Name : null
            };
        }
        finally { Saves = original; }
    }

    /// <summary>Restore as an independent in-memory save store. Coverage and instruction counters remain cumulative.</summary>
    public void RestoreCheckpoint(VmCheckpoint checkpoint)
    {
        var store = new VmSaveStore(Expressions.Encoding);
        foreach (var (name, data) in checkpoint.Entries)
            store.File.Entries.Add(new() { Name = name, Payload = new(data.ToArray()),
                Record = name.Equals("STATUSSAVEDATA", StringComparison.OrdinalIgnoreCase) ? SaveDataCodec.ReadStatus(data, new() { Encoding = Expressions.Encoding.GameEncoding }) : null });
        Input.Reset(); Now = checkpoint.Time;
        Files?.RestoreMemory(checkpoint.Memory);
        AttachSaves(store); LoadGame(int.MaxValue);
        store.File.Entries.RemoveAll(e => e.Name.Equals(VmSaveStore.SlotKey(int.MaxValue), StringComparison.OrdinalIgnoreCase)
            || e.Name.Equals(VmSaveStore.ExtraKey(int.MaxValue), StringComparison.OrdinalIgnoreCase));
        foreach (var (name, bytes) in checkpoint.ReservedEntries) store.Put(name, bytes);
        Input.LeftDown = checkpoint.LeftDown;
        autoSelectedMenu = checkpoint.SelectedMenu is { } selected ? Scene.Find(selected) : null;
        autoSelectedText = checkpoint.SelectedText; autoSelectedSource = checkpoint.SelectedSource;
        autoPressedButton = checkpoint.PressedButton is { } pressed ? Scene.Find(pressed) : null;
    }
}
