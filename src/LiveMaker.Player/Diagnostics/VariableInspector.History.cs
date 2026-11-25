using LiveMaker.Core.Expressions;

namespace LiveMaker.Player.Diagnostics;

internal sealed partial class VariableInspector
{
    private readonly record struct CellState(LmValue Value, LmValue? Held);
    private readonly record struct Change(string Address, CellState Before, CellState After);
    private readonly List<List<Change>> undo = [], redo = [];
    internal Action? HistoryChanged { private get; init; }

    private Cell? TryCell(string address)
    {
        try { return Resolve(address); }
        catch (Exception e) when (e is FormatException or ExpressionEvaluationException) { return null; }
    }
    private CellState State(Cell cell) => new(cell.Reference!.Value, held.GetValueOrDefault(cell.Row.Address)?.Value);
    private void Remember(List<Change> changes)
    {
        changes.RemoveAll(c => c.Before == c.After); if (changes.Count == 0) return;
        if (undo.Count == 100) undo.RemoveAt(0); undo.Add(changes); redo.Clear(); HistoryChanged?.Invoke();
    }
    internal string Replay(bool forward)
    {
        var from = forward ? redo : undo; var to = forward ? undo : redo;
        if (from.Count == 0) return ui[forward ? UiText.NoRedo : UiText.NoUndo];
        var step = from[^1]; from.RemoveAt(from.Count - 1); List<Change> applied = [];
        foreach (var change in step)
        {
            var expected = forward ? change.Before : change.After; var restore = forward ? change.After : change.Before;
            var cell = TryCell(change.Address);
            if (cell is not { Row.Writable: true } || cell.Reference!.Value != expected.Value || TooLong(cell, restore.Value) ||
                restore.Held is { } oldLock && TooLong(cell, oldLock)) continue;
            ReleaseCell(change.Address);
            if (cell.Reference.Value != restore.Value) cell.Reference.Set(restore.Value);
            if (restore.Held is { } locked)
            {
                var entry = HoldCell(cell, locked);
                // A deferred lock may have been observed between a script write and the safe point.
                if (entry.Owner is null && cell.Reference.Value != restore.Value) cell.Reference.Set(restore.Value);
            }
            applied.Add(change);
        }
        // A skipped target was never restored: it must not participate in the opposite direction.
        if (applied.Count != 0) to.Add(applied); HistoryChanged?.Invoke();
        if (step.Count != applied.Count) return ui.Format(forward ? UiText.RedoSkipped : UiText.UndoSkipped, applied.Count, step.Count - applied.Count);
        if (step.Count == 1)
        {
            var c = step[0]; return ui.Format(forward ? UiText.RedoSingle : UiText.UndoSingle, c.Address,
                VariableLabels.SingleLine(Raw((forward ? c.Before : c.After).Value)), VariableLabels.SingleLine(Raw((forward ? c.After : c.Before).Value)));
        }
        return ui.Format(forward ? UiText.RedoDone : UiText.UndoDone, applied.Count);
    }
}
