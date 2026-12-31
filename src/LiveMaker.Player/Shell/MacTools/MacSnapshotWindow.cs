using System.Runtime.Versioning;
using System.Text.Json;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Imaging;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Snapshots;

namespace LiveMaker.Player.Shell;

/// <summary>Session Snapshots. As on Windows, rows and every operation go through the F3 queue.</summary>
[SupportedOSPlatform("macos")]
internal sealed class MacSnapshotWindow(DebugCommandQueue port, string directory, MacToolWindow window) : IDisposable
{
    internal MacToolWindow Window { get; } = window;
    private FileSystemWatcher? watcher;
    private int changed, watchFailed;
    private string? opening;
    private ConsoleLocale Ui => port.Locale;

    internal void Show(string reply)
    {
        opening = reply;
        bool visible = Window.Visible;
        Window.Show(Ui[UiText.SnapTitle]);
        if (visible) Window.Changed();
    }

    internal object? Action(DebugSession session, string action, JsonElement args)
    {
        switch (action)
        {
            case "open":
                Watch();
                var status = opening; opening = null;
                return new { status };
            case "rows": return MacToolWindow.Later(port.SessionSnapshots(), Rows);
            case "changed": return new { changed = Watch(), language = Ui.Code };
            case "save": return MacToolWindow.Later(port.Submit("snapshot save"));
            case "note": return MacToolWindow.Later(port.Submit(SnapshotCommands.NoteCommand(
                args.GetProperty("id").GetString()!, args.GetProperty("note").GetString()!)));
            case "restore": return MacToolWindow.Later(port.Submit("snapshot restore " + args.GetString()));
            case "delete":
                if (!MacDialogs.Confirm(Ui[UiText.SnapConfirmDelete], Ui)) return null;
                return MacToolWindow.Later(port.Submit("snapshot delete " + args.GetString()));
            case "closed": StopWatching(); return null;
            default: throw new ArgumentException(action);
        }
    }

    private object Rows(SnapshotRow[] rows) => new
    {
        language = Ui.Code,
        rows = rows.Select(r => new { r.Id, time = r.TimeLabel(Ui), r.Note, r.IsAuto, r.CanEditNote, r.Text, status = r.StatusLabel(Ui), canRestore = r.Reason is null,
            preview = r.Preview is { } image ? Png(image) : null })
    };

    private static string Png(RgbaImage image)
    {
        // The preview is the game layer; draw it opaque as the Windows list does.
        var pixels = image.Pixels.ToArray();
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        using var png = new MemoryStream();
        StandardImageCodec.WritePng(new(image.Width, image.Height, pixels), png);
        return "data:image/png;base64," + Convert.ToBase64String(png.GetBuffer(), 0, (int)png.Length);
    }

    // Notifications are hints for publications by other windows or processes; only the queue supplies rows.
    // The directory may not exist until the first save.
    private bool Watch()
    {
        bool exists = Directory.Exists(directory), refresh = Interlocked.Exchange(ref changed, 0) != 0;
        if (Interlocked.Exchange(ref watchFailed, 0) != 0 || watcher is not null && !exists) { StopWatching(); refresh = true; }
        if (!exists || watcher is not null) return refresh;
        try
        {
            watcher = new(directory, "*.lmsnap") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
            watcher.Created += Changed; watcher.Deleted += Changed; watcher.Changed += Changed; watcher.Renamed += Changed;
            watcher.Error += (_, _) => Interlocked.Exchange(ref watchFailed, 1);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StopWatching(); // Without notifications, the window reads the list on each check.
        }
        return true;
        void Changed(object sender, FileSystemEventArgs e) => Interlocked.Exchange(ref changed, 1);
    }
    private void StopWatching() { watcher?.Dispose(); watcher = null; }

    public void Dispose() { StopWatching(); Window.Dispose(); }
}
