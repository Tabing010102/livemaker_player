using LiveMaker.Core.Expressions;

namespace LiveMaker.Player.Diagnostics;

internal sealed partial class VariableInspector
{
    private sealed class Held(VariableRow row, LmValue value)
    {
        public VariableRow Row = row;
        public LmValue Value = value;
        public LmVariable? Owner;
        public LmVariable.ElementLock? Handle;
        public long Previous;
        public bool Missing;
        public long Blocked => Previous + (Handle?.BlockedWrites ?? 0);
        public void Detach()
        {
            if (Handle is null) return;
            Previous += Handle.BlockedWrites; Owner!.Release(Handle); Owner = null; Handle = null;
        }
    }
    private readonly Dictionary<string, Held> held = new(StringComparer.OrdinalIgnoreCase);
    private int lockRevision;

    internal string Lock(string address, string? text = null, VariableRow? expected = null)
    {
        var cell = Resolve(address);
        CheckIdentity(cell.Row, expected);
        if (!cell.Row.Writable) throw new FormatException(ui[cell.Row.Expandable ? UiText.SelectElement : UiText.ReadOnly]);
        string? edit = text is not null && text != cell.Row.Value ? Set(address, text, expected) : null;
        var target = cell.Row.Address; var value = cell.Reference!.Value;
        if (!held.TryGetValue(target, out var entry)) held.Add(target, entry = new(cell.Row, value));
        else if (entry.Missing || entry.Value != value) { entry.Detach(); entry.Value = value; }
        Bind(entry, cell);
        lockRevision++;
        return (edit is null ? "" : edit + "\n") + ui.Format(UiText.VarHeld, target) + " · " + LockStatus(entry);
    }

    internal string Unlock(string address, VariableRow? expected = null)
    {
        if (address.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            int count = held.Count;
            foreach (var item in held.Values) item.Detach();
            held.Clear(); lockRevision++;
            return ui.Format(UiText.VarReleased, count);
        }
        var target = held.ContainsKey(address) ? address : Resolve(address).Row.Address;
        if (!held.TryGetValue(target, out var entry)) throw new FormatException(ui.Format(UiText.VarNotLocked, target));
        if (expected is not null) CheckIdentity(entry.Missing ? entry.Row : Resolve(target).Row, expected);
        entry.Detach(); held.Remove(target); lockRevision++;
        return ui.Format(UiText.VarReleased, target);
    }

    internal string Locks() => held.Count == 0 ? ui[UiText.VarNoLocks] : string.Join('\n', held.Values.OrderBy(h => h.Row.Address, StringComparer.OrdinalIgnoreCase)
        .Select(h => $"{h.Row.Address} = {Audit(h.Row with { Value = Raw(h.Value) })} · {LockStatus(h)}" +
            (h.Handle is not null && h.Blocked > 0 ? "" : " · " + Blocked(h.Blocked))));

    private string LockStatus(Held entry) => entry.Missing ? ui[UiText.VarMissing] : entry.Handle is null ? ui[UiText.VarFrameRestore] :
        entry.Blocked == 0 ? ui[UiText.VarActive] : Blocked(entry.Blocked);
    private string Blocked(long n) => ui.Format(n == 1 ? UiText.VarBlockedOne : UiText.VarBlocked, n);

    private void Bind(Held entry, Cell cell)
    {
        entry.Row = cell.Row; entry.Missing = false;
        if (cell.Reference!.Variable is { } variable && !cell.Row.Address.StartsWith("system:", StringComparison.OrdinalIgnoreCase))
        {
            if (entry.Owner == variable) return;
            entry.Detach(); entry.Handle = variable.Hold(cell.Indices, entry.Value); entry.Owner = variable;
        }
        else
        {
            entry.Detach();
            if (cell.Reference.Value != entry.Value) cell.Reference.Set(entry.Value);
        }
    }

    internal void MaintainLocks()
    {
        if (held.Count == 0) return;
        foreach (var entry in held.Values)
        {
            try
            {
                var cell = Resolve(entry.Row.Address);
                if (cell.Row.Writable && !cell.Row.Expandable && cell.Reference!.Value.Type == entry.Value.Type &&
                    !(cell.Field is { Type: LiveMaker.Core.Formats.Lsb.OperandType.String } field && vm.Expressions.Bytes.Length(entry.Value.AsString()) > field.ByteLength))
                { Bind(entry, cell); continue; }
            }
            catch (Exception e) when (e is FormatException or ExpressionEvaluationException or ArgumentException) { /* Gone or reshaped. */ }
            entry.Detach(); entry.Missing = true;
        }
    }

    internal void Close()
    {
        foreach (var entry in held.Values) entry.Detach();
        held.Clear(); translationJob?.Cancel();
    }
}
