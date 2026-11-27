using LiveMaker.Core.Expressions;
using LiveMaker.Core.Vm;

namespace LiveMaker.Player.Diagnostics;

internal sealed record SessionLock(string Address, string Context, SavedValue Value);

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
    internal SessionLock[] CaptureLocks() => held.Values.Select(h => new SessionLock(h.Row.Address, h.Row.Context, SavedValue.From(h.Value))).ToArray();
    internal void RestoreLocks(SessionLock[] rules)
    {
        foreach (var rule in rules)
        {
            var row = new VariableRow(rule.Address, rule.Context, "", "", true, false, 0);
            held.Add(rule.Address, new(row, rule.Value.Value()));
        }
        MaintainLocks(deferFrameWrites: true);
    }

    internal string Lock(string address, string? text = null, VariableRow? expected = null)
    {
        var cell = Resolve(address);
        CheckDraft(cell.Row, expected);
        if (!cell.Row.Writable) throw new FormatException(ui[cell.Row.Expandable ? UiText.SelectElement : UiText.ReadOnly]);
        var before = State(cell); string? edit = null;
        if (text is not null && text != cell.Row.Value)
        {
            var value = Parse(before.Value.Type, text);
            if (TooLong(cell, value)) throw new FormatException(ui.Format(UiText.FieldLimit, cell.Field!.ByteLength));
            WriteCell(cell, value); string after = Raw(cell.Reference!.Value);
            edit = $"{cell.Row.Address}: {Audit(cell.Row)} → {Audit(cell.Row with { Value = after })}";
            if (tracking) { Observe(cell.Row.Address, cell.Row.Value); Observe(cell.Row.Address, after); }
        }
        var entry = HoldCell(cell, cell.Reference!.Value); Remember([new(cell.Row.Address, before, State(cell))]);
        return (edit is null ? "" : edit + "\n") + ui.Format(UiText.VarHeld, cell.Row.Address) + " · " + LockStatus(entry);
    }
    private Held HoldCell(Cell cell, LmValue value)
    {
        var target = cell.Row.Address;
        if (!held.TryGetValue(target, out var entry)) held.Add(target, entry = new(cell.Row, value));
        else if (entry.Missing || entry.Value != value) { entry.Detach(); entry.Value = value; }
        Bind(entry, cell);
        lockRevision++;
        return entry;
    }

    internal string Unlock(string address)
    {
        if (address.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            int count = held.Count;
            List<Change> changes = new(count);
            foreach (var item in held.Values) { changes.Add(ReleaseChange(item)); item.Detach(); }
            held.Clear(); lockRevision++; Remember(changes);
            return ui.Format(UiText.VarReleased, count);
        }
        var target = held.ContainsKey(address) ? address : Resolve(address).Row.Address;
        if (!held.TryGetValue(target, out var entry)) throw new FormatException(ui.Format(UiText.VarNotLocked, target));
        var change = ReleaseChange(entry); ReleaseCell(target); Remember([change]);
        return ui.Format(UiText.VarReleased, target);
    }

    private Change ReleaseChange(Held entry)
    {
        var cell = TryCell(entry.Row.Address);
        var value = cell?.Reference?.Value ?? entry.Value;
        return new(entry.Row.Address, new(value, entry.Value), new(value, null));
    }
    private void ReleaseCell(string address)
    { if (held.Remove(address, out var entry)) { entry.Detach(); lockRevision++; } }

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

    internal void MaintainLocks(bool deferFrameWrites = false)
    {
        if (held.Count == 0) return;
        foreach (var entry in held.Values)
        {
            try
            {
                var cell = Resolve(entry.Row.Address);
                if (cell.Row.Writable && !cell.Row.Expandable && cell.Reference!.Value.Type == entry.Value.Type &&
                    !(cell.Field is { Type: LiveMaker.Core.Formats.Lsb.OperandType.String } field && vm.Expressions.Bytes.Length(entry.Value.AsString()) > field.ByteLength))
                {
                    // The new frame has not yet run. Preserve a system/DB change made by the
                    // last script, or newer persistent progress, until the normal N+1 lock pass.
                    if (!deferFrameWrites || cell.Reference.Value == entry.Value) Bind(entry, cell);
                    continue;
                }
            }
            catch (Exception e) when (e is FormatException or ExpressionEvaluationException or ArgumentException) { /* Gone or reshaped. */ }
            entry.Detach(); entry.Missing = true;
        }
    }

    internal void Close()
    {
        foreach (var entry in held.Values) entry.Detach();
        held.Clear(); captured.Clear(); snapshot = null; plan = null; translationJob?.Cancel();
    }
}
