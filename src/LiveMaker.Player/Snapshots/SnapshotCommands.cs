using System.Globalization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Localization;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Snapshots;

internal sealed record SnapshotRow(string Id, DateTimeOffset Saved, string Text, Core.Imaging.RgbaImage? Preview, UiText? Reason);
internal sealed record SnapshotSelection(SnapshotLocale Locale, AvailableLanguage[] Packages, string[]? SelectedFiles = null);
internal sealed class SnapshotMismatch(UiText reason) : Exception { internal UiText Reason { get; } = reason; }
internal sealed record RestoreCandidate(Action Publish, Action Discard);

internal sealed class SnapshotCommands(string saveDirectory, SnapshotAssets assets, Func<SnapshotSelection> selection,
    Func<UiText?> blocked, Func<bool> presented, Func<FrozenSession> freeze,
    Func<SnapshotMetadata, Dictionary<string, byte[]>, RestoreCandidate> stage, Action<string> diagnostic, Action<bool>? suspend = null) : IDisposable
{
    private string DirectoryPath => GamePath.GetContainedPath(saveDirectory, "snapshots");
    private Task pending = Task.CompletedTask;
    internal IEnumerable<string> Ids() => !Directory.Exists(DirectoryPath) ? [] : Directory.EnumerateFiles(DirectoryPath, "*.lmsnap")
        .Select(p => Path.GetFileNameWithoutExtension(p)).Where(ValidId).OrderDescending(StringComparer.Ordinal).ToArray();
    private static bool ValidId(string id) => id == "before-restore" || id.Length is >= 15 and <= 26 && id[8] == '-' &&
        id.AsSpan(0, 8).IndexOfAnyExceptInRange('0', '9') < 0 && id.AsSpan(9, 6).IndexOfAnyExceptInRange('0', '9') < 0 &&
        (id.Length == 15 || id.Length >= 17 && id[15] == '-' && id.AsSpan(16).IndexOfAnyExceptInRange('0', '9') < 0);
    private string PathFor(string id) => GamePath.GetContainedPath(saveDirectory, $"snapshots/{id}.lmsnap");
    private FileStream Open(string id) => new(PathFor(id), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
    internal Task<SnapshotRow[]> Rows()
    {
        var packages = selection().Packages;
        return Task.Run(() => List(packages));
    }
    internal Task<DebugReply> Execute(string? operation, string? id, ConsoleLocale ui, bool dialogAtRequest)
    {
        var op = operation?.ToLowerInvariant() ?? "list";
        if (op is not ("save" or "restore" or "list" or "delete") || (op is "restore" or "delete") != (id is not null)) throw ConsoleHelp.Find("snapshot")!.Invalid(ui);
        if (id is not null && (!ValidId(id) || !File.Exists(PathFor(id)))) return Task.FromResult(new DebugReply(false, ui.Format(UiText.SnapUnknown, id)));
        if (op is "save" or "restore" && (dialogAtRequest ? UiText.SnapWhyDialog : blocked()) is { } reason)
            return Task.FromResult(new DebugReply(false, op == "save" ? ui.Format(UiText.SnapCannotSave, ui[reason]) : ui.Format(UiText.SnapCannotRestore, id!, ui[reason])));
        if (op == "delete") { File.Delete(PathFor(id!)); return Task.FromResult(new DebugReply(true, ui.Format(UiText.SnapDeleted, id!))); }
        var selected = selection();
        if (op == "save")
        {
            if (!presented()) throw new FormatException(ui.Format(UiText.Unavailable, "snapshot save"));
            var frame = freeze();
            var task = Task.Run(() => new DebugReply(true, ui.Format(UiText.SnapSaved, Save(frame, selected, automatic: false))));
            pending = task; return task;
        }
        if (op == "list")
        {
            var task = Task.Run(() =>
            {
                var rows = List(selected.Packages);
                return new DebugReply(true, rows.Length == 0 ? ui[UiText.SnapEmpty] : string.Join('\n', rows.Select(r =>
                    string.Create(CultureInfo.InvariantCulture, $"{r.Id}  {r.Saved.LocalDateTime:yyyy-MM-dd HH:mm:ss}  {r.Text}") +
                    (r.Reason is { } why ? ui.Format(UiText.SnapUnavailable, ui[why]) : ""))));
            });
            pending = task; return task;
        }
        suspend?.Invoke(true);
        try { return Task.FromResult(Restore(id!, ui, selected)); } finally { suspend?.Invoke(false); }
    }
    internal SnapshotRow[] List(AvailableLanguage[] packages)
    {
        var rows = new List<SnapshotRow>();
        var checkedIds = new Dictionary<(string Player, string Game, string Resources, string? Language, string Selected), UiText?>();
        foreach (var id in Ids())
        {
            try
            {
                using var file = Open(id); var info = SnapshotFile.Read(file, false).Metadata;
                var bound = info.Identity; var key = (bound.Player, bound.Game, bound.Resources, bound.Locale.Language, string.Join('\0', bound.SelectedFiles));
                if (!checkedIds.TryGetValue(key, out var reason)) checkedIds.Add(key, reason = assets.Check(bound, packages));
                rows.Add(new(id, info.Saved, info.Text, info.Preview, reason));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                rows.Add(new(id, File.GetLastWriteTimeUtc(PathFor(id)), "", null, e is SnapshotVersionException ? UiText.SnapWhyVersion : UiText.SnapWhyDamaged));
            }
        }
        return rows.OrderByDescending(r => r.Saved).ThenByDescending(r => r.Id, StringComparer.Ordinal).ToArray();
    }
    private DebugReply Restore(string id, ConsoleLocale ui, SnapshotSelection current)
    {
        RestoreCandidate? candidate = null;
        bool validated = false;
        try
        {
            // Close the reader before writing before-restore: it may itself be the chosen file.
            (SnapshotMetadata Metadata, Dictionary<string, byte[]> Blocks) contents;
            using (var file = Open(id)) contents = SnapshotFile.Read(file, true);
            var identity = contents.Metadata.Identity;
            if (assets.Check(identity, current.Packages) is { } reason) return Failure(reason);
            candidate = stage(contents.Metadata, contents.Blocks);
            validated = true;
            if (blocked() is { } changed) return Failure(changed);
            if (presented())
            {
                var previous = freeze();
                Task.Run(() => Save(previous, current, automatic: true)).GetAwaiter().GetResult();
            }
            candidate.Publish(); candidate = null;
            return new(true, ui.Format(UiText.SnapRestored, id));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            diagnostic(e.ToString());
            if (validated) return new(false, ui.Format(UiText.Unavailable, "snapshot restore")); // A failed backup/normal save does not mean the chosen snapshot is damaged.
            return Failure(e switch { SnapshotVersionException => UiText.SnapWhyVersion, SnapshotMismatch m => m.Reason, _ => UiText.SnapWhyDamaged });
        }
        finally { candidate?.Discard(); }
        DebugReply Failure(UiText why) => new(false, ui.Format(UiText.SnapCannotRestore, id, ui[why]));
    }
    private string Save(FrozenSession frame, SnapshotSelection selected, bool automatic)
    {
        var identity = assets.Measure(selected.Locale, selected.Packages, selected.SelectedFiles);
        Directory.CreateDirectory(DirectoryPath);
        string temporary = GamePath.GetContainedPath(saveDirectory, $"snapshots/{Guid.NewGuid():N}.tmp");
        try
        {
            SnapshotFile.Write(temporary, new(frame.Saved, frame.Text, frame.Preview, identity), frame.Encode());
            if (automatic) { File.Move(temporary, PathFor("before-restore"), true); return "before-restore"; }
            var stem = frame.Saved.LocalDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            for (int n = 1; ; n++)
            {
                var id = n == 1 ? stem : string.Create(CultureInfo.InvariantCulture, $"{stem}-{n}"); var path = PathFor(id);
                try { File.Move(temporary, path); return id; }
                catch (IOException) when (File.Exists(path)) { /* Another save in the same second. */ }
            }
        }
        finally { File.Delete(temporary); }
    }
    internal bool Busy => !pending.IsCompleted;
    public void Dispose() { try { pending.GetAwaiter().GetResult(); } catch (Exception e) { diagnostic(e.ToString()); } }
}
