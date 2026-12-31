using System.Globalization;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Localization;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Snapshots;

internal enum SnapshotFilter { All, Manual, Auto }

internal sealed record SnapshotRow(string Id, DateTimeOffset Saved, string Text, Core.Imaging.RgbaImage? Preview, UiText? Reason,
    string Note = "", string? AutoKind = null)
{
    internal bool IsAuto => AutoKind is not null || Id is "before-restore" or "before-restart";
    internal bool CanEditNote => Reason is not (UiText.SnapWhyDamaged or UiText.SnapWhyVersion);
    internal string LocalTime => Saved.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    internal string TimeLabel(ConsoleLocale ui) => !IsAuto ? LocalTime : LocalTime + ui[
        AutoKind == "restore" || Id == "before-restore" ? UiText.SnapAuto :
        AutoKind == "restart" || Id == "before-restart" ? UiText.SnapAutoRestart : UiText.SnapAutoGeneric];
    internal string StatusLabel(ConsoleLocale ui) => Reason is { } why ? ui[why] : "";
    internal string ListLabel(ConsoleLocale ui) => $"{Id}  {TimeLabel(ui)}" + (Note.Length > 0 ? $"  [{Note}]" : "") +
        (Text.Length > 0 ? "  " + Text : "") + (Reason is null ? "" : ui.Format(UiText.SnapUnavailable, StatusLabel(ui)));

    internal static SnapshotRow[] Filter(SnapshotRow[] rows, SnapshotFilter filter) => filter == SnapshotFilter.All
        ? rows : rows.Where(r => r.IsAuto == (filter == SnapshotFilter.Auto)).ToArray();
}
internal readonly record struct SnapshotActions(SnapshotRow? Row, bool Busy)
{
    internal bool CanSave => !Busy;
    internal bool CanRestore => !Busy && Row is { Reason: null };
    internal bool CanDelete => !Busy && Row is not null;
}
internal sealed record SnapshotSelection(SnapshotLocale Locale, AvailableLanguage[] Packages, string[]? SelectedFiles = null, SnapshotAssets.Mount? Mount = null);
internal sealed class SnapshotRestoreFailure(UiText reason, Exception? cause = null) : Exception(cause?.Message, cause)
{
    internal UiText Reason { get; } = reason;
}
internal sealed record RestoreCandidate(Action FlushStatus, Action Publish, Action Discard);

internal sealed class SnapshotCommands(string saveDirectory, SnapshotAssets assets, Func<SnapshotSelection> selection,
    Func<bool, UiText?> blocked, Func<bool> presented, Func<FrozenSession> freeze,
    Func<SnapshotMetadata, Dictionary<string, byte[]>, RestoreCandidate> stage, Action<string> diagnostic, Action<bool>? suspend = null) : IDisposable
{
    internal string DirectoryPath => GamePath.GetContainedPath(saveDirectory, "snapshots");
    private SnapshotSelection Current() => selection() with { Mount = assets.CaptureMount() };
    private Task pending = Task.CompletedTask;
    internal IEnumerable<string> Ids() => !Directory.Exists(DirectoryPath) ? [] : Directory.EnumerateFiles(DirectoryPath, "*.lmsnap")
        .Select(p => Path.GetFileNameWithoutExtension(p)).Where(ValidId).OrderDescending(StringComparer.Ordinal).ToArray();
    private static bool ValidId(string id) => id is "before-restore" or "before-restart" || id.Length is >= 15 and <= 26 && id[8] == '-' &&
        id.AsSpan(0, 8).IndexOfAnyExceptInRange('0', '9') < 0 && id.AsSpan(9, 6).IndexOfAnyExceptInRange('0', '9') < 0 &&
        (id.Length == 15 || id.Length >= 17 && id[15] == '-' && id.AsSpan(16).IndexOfAnyExceptInRange('0', '9') < 0);
    private string PathFor(string id) => GamePath.GetContainedPath(saveDirectory, $"snapshots/{id}.lmsnap");
    private FileStream Open(string id) => new(PathFor(id), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
    internal Task<SnapshotRow[]> Rows()
    {
        var selected = Current();
        var reading = Task.Run(() => List(selected.Packages, selected.Mount));
        // Serialize with restore without retaining the completed task's decoded previews after the window closes.
        pending = Task.WhenAll((Task)reading); return reading;
    }
    internal static string NoteCommand(string id, string value)
    {
        string note = SnapshotMetadata.NormalizeNote(value);
        return "snapshot note " + id + (note.Length == 0 ? "" : " " + CompletionWord.Quote(note, always: true));
    }

    internal Task<DebugReply> Execute(string operation, string? id, ConsoleLocale ui, bool dialogAtRequest,
        string? note = null, SnapshotFilter filter = SnapshotFilter.All)
    {
        var op = operation.ToLowerInvariant();
        if (op is not ("save" or "restore" or "list" or "delete" or "note") || (op is "restore" or "delete" or "note") != (id is not null)) throw ConsoleHelp.Find("snapshot")!.Invalid(ui);
        if (id is not null && (!ValidId(id) || op == "restore" && !File.Exists(PathFor(id)))) return Task.FromResult(new DebugReply(false, ui.Format(UiText.SnapUnknown, id)));
        if (op is "save" or "restore" && (dialogAtRequest ? UiText.SnapWhyDialog : BlockReason()) is { } reason)
            return Task.FromResult(new DebugReply(false, op == "save" ? ui.Format(UiText.SnapCannotSave, ui[reason]) : ui.Format(UiText.SnapCannotRestore, id!, ui[reason])));
        if (op == "delete") return Task.FromResult(Delete(id!, ui));
        if (op == "note")
        {
            var task = Task.Run(() => UpdateNote(id!, SnapshotMetadata.NormalizeNote(note), ui));
            pending = task; return task;
        }
        var selected = Current();
        if (op == "save")
        {
            var task = SaveManual(selected, ui, note);
            pending = task; return task;
        }
        if (op == "list")
        {
            var task = Task.Run(() =>
            {
                var rows = List(selected.Packages, selected.Mount);
                var visible = SnapshotRow.Filter(rows, filter);
                return new DebugReply(true, rows.Length == 0 ? ui[UiText.SnapEmpty] : visible.Length == 0 ? ui[UiText.SnapFilterEmpty] :
                    string.Join('\n', visible.Select(r => r.ListLabel(ui))));
            });
            pending = task; return task;
        }
        suspend?.Invoke(true);
        try { return Task.FromResult(Restore(id!, ui, selected)); } finally { suspend?.Invoke(false); }
    }
    private UiText? BlockReason(bool ignoreInput = false) => blocked(ignoreInput) ?? (presented() ? null : UiText.SnapWhyStarting);
    private static string ErrorMessage(Exception error) => error.Message.TrimEnd('.', '。', '\r', '\n');

    private async Task<DebugReply> SaveManual(SnapshotSelection selected, ConsoleLocale ui, string? note)
    {
        try
        {
            var frame = freeze();
            var id = await Task.Run(() => Save(frame, selected, note, autoKind: null)).ConfigureAwait(false);
            return new(true, ui.Format(UiText.SnapSaved, id));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            diagnostic(e.ToString()); return new(false, ui.Format(UiText.SnapSaveFailed, ErrorMessage(e)));
        }
    }
    private DebugReply UpdateNote(string id, string note, ConsoleLocale ui)
    {
        try
        {
            SnapshotFile.RewriteMetadata(PathFor(id), metadata => metadata with { Note = note });
            return new(true, ui.Format(note.Length == 0 ? UiText.SnapNoteCleared : UiText.SnapNoteSaved, id));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(false, ui.Format(UiText.SnapUnknown, id)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            diagnostic(e.ToString());
            string reason = e switch
            {
                SnapshotVersionException => ui[UiText.SnapWhyVersion],
                EndOfStreamException => ui[UiText.SnapWhyDamaged],
                IOException or UnauthorizedAccessException => ErrorMessage(e),
                _ => ui[UiText.SnapWhyDamaged]
            };
            return new(false, ui.Format(UiText.SnapNoteFailed, reason, id));
        }
    }
    private DebugReply Delete(string id, ConsoleLocale ui)
    {
        try
        {
            var path = PathFor(id);
            File.GetAttributes(path); // File.Delete silently succeeds on a missing file; File.Exists hides access failures.
            File.Delete(path); return new(true, ui.Format(UiText.SnapDeleted, id));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(false, ui.Format(UiText.SnapUnknown, id)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            diagnostic(e.ToString()); return new(false, ui.Format(UiText.SnapDeleteFailed, ErrorMessage(e), id));
        }
    }
    internal SnapshotRow[] List(AvailableLanguage[] packages, SnapshotAssets.Mount? mount = null)
    {
        var rows = new List<SnapshotRow>();
        var checkedIds = new Dictionary<(string Player, string Game, string Resources, string? Language, string Selected), UiText?>();
        foreach (var id in Ids())
        {
            try
            {
                using var file = Open(id); var info = SnapshotFile.Read(file, false).Metadata;
                var bound = info.Identity; var key = (bound.Player, bound.Game, bound.Resources, bound.Locale.Language, string.Join('\0', bound.SelectedFiles));
                if (!checkedIds.TryGetValue(key, out var reason)) checkedIds.Add(key, reason = assets.Check(bound, packages, mount));
                rows.Add(new(id, info.Saved, info.Text, info.Preview, reason, info.Note ?? "", info.AutoKind));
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
        (SnapshotMetadata Metadata, Dictionary<string, byte[]> Blocks) contents;
        try
        {
            // Close the reader before writing before-restore: it may itself be the chosen file.
            using (var file = Open(id)) contents = SnapshotFile.Read(file, true);
            if (assets.Check(contents.Metadata.Identity, current.Packages, current.Mount) is { } reason) return Failure(reason);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return Failure(e is SnapshotVersionException ? UiText.SnapWhyVersion : UiText.SnapWhyDamaged, e);
        }

        RestoreCandidate? candidate = null;
        try
        {
            candidate = stage(contents.Metadata, contents.Blocks);
            if (BlockReason() is { } changed) return Failure(changed);
            try
            {
                SaveAutomatic(current, "restore");
                candidate.FlushStatus();
            }
            catch (Exception e) { return Failure(UiText.SnapWhyBackup, e); }
            candidate.Publish(); candidate = null;
            return new(true, ui.Format(UiText.SnapRestored, id));
        }
        catch (SnapshotRestoreFailure e) { return Failure(e.Reason, e); }
        catch (Exception e) { return Failure(UiText.SnapWhyError, e); }
        finally { candidate?.Discard(); }
        DebugReply Failure(UiText why, Exception? error = null)
        {
            if (error is not null) diagnostic(error.ToString());
            var reason = error is null ? ui[why] : ui.Format(why, ErrorMessage(error));
            return new(false, ui.Format(UiText.SnapCannotRestore, id, reason));
        }
    }
    // Called at a presented-frame boundary. Report a blocked frame to the host and let I/O
    // failures propagate, just as they do before restore. No restart is initiated here.
    internal UiText? SaveBeforeRestart(bool wasComposing = false)
    {
        pending.GetAwaiter().GetResult();
        // Suspend cleared the VM's input, including edit composition. The modal dialog may
        // have consumed key-up messages, so the window's held keys are no longer authoritative.
        if (wasComposing) return UiText.SnapWhyIme;
        if (BlockReason(ignoreInput: true) is { } reason) return reason;
        SaveAutomatic(Current(), "restart");
        return null;
    }

    private void SaveAutomatic(SnapshotSelection selected, string kind)
    {
        var prior = freeze();
        Task.Run(() => Save(prior, selected, note: null, autoKind: kind)).GetAwaiter().GetResult();
    }

    private string Save(FrozenSession frame, SnapshotSelection selected, string? note, string? autoKind)
    {
        var identity = assets.Measure(selected.Locale, selected.Packages, selected.SelectedFiles, selected.Mount);
        Directory.CreateDirectory(DirectoryPath);
        string temporary = GamePath.GetContainedPath(saveDirectory, $"snapshots/{Guid.NewGuid():N}.tmp");
        try
        {
            SnapshotFile.Write(temporary, new(frame.Saved, frame.Text, frame.Thumbnail(), identity, note, autoKind), frame.Encode());
            if (autoKind is not null)
            {
                var automatic = "before-" + autoKind;
                File.Move(temporary, PathFor(automatic), true); return automatic;
            }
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
