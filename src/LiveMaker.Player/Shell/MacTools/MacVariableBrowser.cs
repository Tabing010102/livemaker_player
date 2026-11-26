using System.Text.Json;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed class MacVariableBrowser
{
    private BrowserSlice? page;
    private BrowserSelection? selection, batch;
    private BrowserQuery query = new();

    internal void BeginBatch() => batch = Selected();
    private BrowserSelection Selected() => selection is { Count: > 0 } s ? s : throw new InvalidOperationException("Select a variable.");

    internal object? Inspect(DebugSession session, ConsoleLocale ui, string action, JsonElement args)
    {
        var variables = session.Variables;
        switch (action)
        {
            case "browse":
                var next = args.GetProperty("query").Deserialize<BrowserQuery>(MacToolWindow.Json)!;
                if (query.Parent != next.Parent || query.Category != next.Category) selection = null;
                query = next;
                page = variables.Browse(new(query, args.GetProperty("offset").GetInt32(), VariablePage.Size,
                    args.GetProperty("rebuild").GetBoolean(), Selection: selection));
                selection = page.Mapped;
                static object? Item(BrowserItem? i) => i == null ? null : new { i.Row, i.Name, i.Display, i.TranslatedName,
                    i.Type, i.Category, i.Original, i.Translation, i.Position, i.Locks, i.Field, i.Index, snapshot = i.Snapshot?.AsString() };
                return new { page.Offset, page.Total, page.Version, page.GridHeaders, page.Grid, page.CanGrid,
                    lines = page.Lines.Select((l, i) => new { l.Index, cells = l.Cells.Select(Item), selected = selection?.Chosen.Has(page.Offset + i) == true }),
                    item = Item(page.Selection), page.Options, count = selection?.Count ?? 0, column = selection?.Column ?? 0,
                    page.CanUndo, page.CanRedo, page.Counts, language = ui.Code, page.HasTranslations, page.Limited, page.IndexProgress,
                    page.IndexError, page.RecentLimited, snapshot = page.Snapshot is { } snap ? ui.Format(UiText.VarSnapshotState, snap.Time, snap.Count) : null };
            case "select":
                if (page == null || page.Version != args.GetProperty("version").GetInt64()) return null;
                int row = args.GetProperty("row").GetInt32(), col = args.GetProperty("column").GetInt32();
                if ((uint)row >= page.Total || (uint)col >= Math.Max(1, page.Rows.Width)) return null;
                var chosen = selection?.Chosen ?? RowSet.Empty;
                int anchor = selection?.Focus ?? row;
                chosen = args.GetProperty("mode").GetString() switch
                {
                    "all" => RowSet.All,
                    "range" => RowSet.Empty.With(Math.Min(row, anchor), Math.Max(row, anchor), true, page.Total),
                    "toggle" => chosen.With(row, row, !chosen.Has(row), page.Total),
                    _ => RowSet.One(row)
                };
                selection = new(page.Rows, chosen, row, col); return null;
            case "snapshot":
                return variables.RecordSnapshot(args.GetBoolean() ? query : null);
            case "copySelection":
                MacToolWindow.lm_tool_copy(variables.CopySelection(Selected(), args.GetInt32())); return null;
            case "undo": case "redo": return session.Command(action);
            case "set": case "lock": case "unlock":
                var expected = args.GetProperty("row").Deserialize<VariableRow>(MacToolWindow.Json)!;
                var value = args.GetProperty("value").GetString()!;
                return session.Reply(() => action switch
                {
                    "set" => variables.Set(expected.Address, value, expected),
                    "lock" => variables.Lock(expected.Address, value, expected),
                    _ => variables.Unlock(expected.Address)
                });
            default: throw new ArgumentException(action);
        }
    }

    internal object Batch(DebugSession session, string action, JsonElement args)
    {
        var input = args.Deserialize<BatchInput>(MacToolWindow.Json)!;
        return action switch
        {
            "preview" => session.Variables.Batch(batch!, input),
            "apply" => session.ApplyBatch(batch!, input),
            _ => throw new ArgumentException(action)
        };
    }
}
