using System.Collections.Concurrent;
using System.Text.Json;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Overlay;

namespace LiveMaker.Player.Shell;

internal sealed class MacFontDialog(ConcurrentQueue<FontDialogEvent> events, Action toggleConsole) : IFontDialog
{
    private readonly MacToolWindow window = new("font", 620, 520);
    private FontDialogModel? model;
    public void Show(FontDialogModel value) { model = value; Raise(); window.Changed(); }
    public void Raise() => window.Show(new ConsoleLocale(model!.Chinese)[UiText.ChooseFont]);
    public void Hide() { model = null; window.Hide(); }
    public void Relabel(FontDialogModel value)
    {
        model = value;
        window.Title(new ConsoleLocale(value.Chinese)[UiText.ChooseFont]);
        window.Changed();
    }
    public void Poll() => window.Poll((action, args) => Task.FromResult(Handle(action, args)));
    private object? Handle(string action, JsonElement args)
    {
        if (model == null) return null;
        var ui = new ConsoleLocale(model.Chinese);
        switch (action)
        {
            case "labels": return MacToolWindow.Labels(ui);
            case "toggleConsole": toggleConsole(); return null;
            case "model": return new { model.Chinese, model.Session, model.Current, model.Scale, model.PreviewText,
                filter = MacToolWindow.Caption(ui[model.FilterLabel]), defaultFace = model.DefaultPreview?.Family, model.Rows };
            case "filter":
                var indices = model.Filter(args.GetProperty("search").GetString()!, args.GetProperty("coverage").GetBoolean(), out bool empty);
                return new { indices, empty };
            case "closed": events.Enqueue(new(model.Session, FontDialogAction.Cancel)); break;
            case "event":
                if (model.Session != args.GetProperty("session").GetInt32()) break;
                var kind = Enum.Parse<FontDialogAction>(args.GetProperty("kind").GetString()!);
                if (kind is FontDialogAction.Preview or FontDialogAction.Commit)
                {
                    int index = args.GetProperty("index").GetInt32(), scale = args.GetProperty("scale").GetInt32();
                    if ((uint)index >= model.Rows.Length || model.Rows[index].Header || scale is < 50 or > 200) break;
                    events.Enqueue(new(model.Session, kind, model.Rows[index].Value, scale));
                }
                else events.Enqueue(new(model.Session, kind));
                break;
            default: throw new ArgumentException(action);
        }
        return null;
    }
    public void Dispose() => window.Dispose();
}
