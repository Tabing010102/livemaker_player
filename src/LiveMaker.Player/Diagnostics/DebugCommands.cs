using System.Globalization;
using System.Text;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Diagnostics;
using LiveMaker.Player.Snapshots;
using LiveMaker.Player.Control;

namespace LiveMaker.Player.Diagnostics;

public sealed record DebugReply(bool Success, string Text);

/// <summary>Thread-safe input port for an interactive shell, inspector, or headless host.</summary>
public sealed class DebugCommandQueue
{
    private sealed record Request(Action<DebugSession> Run, Action Cancel, bool RequiresPresentedFrame);
    private readonly Queue<Request> pending = new();
    private readonly Lock gate = new();
    private bool closed;
    internal ConsoleLocale Locale { get; set; } = ConsoleLocale.Create();
    private long variableRevision;
    private long sessionGeneration;
    internal long SessionGeneration => Volatile.Read(ref sessionGeneration);
    internal void SessionChanged() => Interlocked.Increment(ref sessionGeneration);
    internal long VariableRevision => Volatile.Read(ref variableRevision);
    internal void VariablesChanged() => Interlocked.Increment(ref variableRevision);

    internal Func<bool>? GameDialogOpen { get; set; }
    public Task<DebugReply> Submit(string command)
    {
        var name = CompletionWord.At(command.TrimStart(), 0).Command;
        if (name == "restart")
            return Post(s => s.Command(command, atBoundary: true), requiresPresentedFrame: true, generation: SessionGeneration);
        if (name == "snapshot")
        {
            bool modal = GameDialogOpen?.Invoke() == true;
            return Post(s => s.SnapshotCommand(command, modal), requiresPresentedFrame: true).Unwrap();
        }
        return Post(s => s.Command(command));
    }
    public Task<VariablePage> Inspect(VariableQuery query) => Post(s => s.Variables.Inspect(query));
    public Task<DebugReply> Set(VariableRow selected, string value) => Set(selected, value, SessionGeneration);
    internal Task<DebugReply> Set(VariableRow selected, string value, long generation) => Post(s => s.Reply(() => s.Variables.Set(selected.Address, value, selected)), generation: generation);
    internal Task<DebugReply> InspectorCommand(string command, long generation) => Post(s => s.Command(command), generation: generation);

    internal Task<T> Post<T>(Func<DebugSession, T> work, bool requiresPresentedFrame = false, long? generation = null)
    {
        var reply = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            if (closed) reply.SetCanceled();
            else if (pending.Count >= 256) reply.SetException(new InvalidOperationException(Locale[UiText.QueueFull]));
            else pending.Enqueue(new(s =>
            {
                if (generation.HasValue && generation != s.SessionGeneration) { reply.SetCanceled(); return; }
                try { reply.SetResult(work(s)); } catch (Exception e) { reply.SetException(e); }
            }, () => reply.SetCanceled(), requiresPresentedFrame));
        }
        return reply.Task;
    }

    internal void Drain(DebugSession session)
    {
        // Bound work per frame, and never hold the queue lock while doing VM or I/O work.
        for (int i = 0; i < 32; i++)
        {
            Request? next;
            lock (gate)
            {
                if (!pending.TryPeek(out next) || next.RequiresPresentedFrame && (i > 0 || session.Snapshots?.Busy == true)) return;
                pending.Dequeue();
            }
            next.Run(session);
            if (next.RequiresPresentedFrame) break;
        }
    }
    internal void Close()
    {
        lock (gate) { closed = true; while (pending.TryDequeue(out var request)) request.Cancel(); }
    }
    internal bool AtPresentedFrame { get { lock (gate) return pending.TryPeek(out var next) && next.RequiresPresentedFrame; } }
    internal Task<BrowserSlice> Browse(BrowserRequest request, long? generation = null) => Post(s => s.Variables.Browse(request), generation: generation ?? SessionGeneration);
    internal Task<SnapshotInfo> RecordSnapshot(BrowserQuery? within, long? generation = null) => Post(s => s.Variables.RecordSnapshot(within), generation: generation ?? SessionGeneration);
    internal Task<BatchResult> Preview(BrowserSelection selection, BatchInput input, long? generation = null) => Post(s => s.Variables.Batch(selection, input), generation: generation ?? SessionGeneration);
    internal Task<DebugReply> Batch(BrowserSelection selection, BatchInput input, long? generation = null) => Post(s => s.ApplyBatch(selection, input), generation: generation ?? SessionGeneration);
    internal Task<string> CopyVariables(BrowserSelection selection, int format, long? generation = null) => Post(s => s.Variables.CopySelection(selection, format), generation: generation ?? SessionGeneration);
    internal Task<bool> HideBrowser() => Post(s => { s.Variables.HideBrowser(); return true; });
    internal Task<DebugReply> Hold(VariableRow row, string? value, long? generation = null) => Post(s => s.Reply(() => s.Variables.Lock(row.Address, value, value is null ? null : row)), generation: generation ?? SessionGeneration);
    internal Task<DebugReply> Release(VariableRow row, long? generation = null) => Post(s => s.Reply(() => s.Variables.Unlock(row.Address)), generation: generation ?? SessionGeneration);

    public Task<DebugStatus> Status() => Post(s => s.Status());
    internal Task<SnapshotRow[]> SessionSnapshots() => Post(s => s.Snapshots?.Rows() ?? Task.FromResult(Array.Empty<SnapshotRow>()), requiresPresentedFrame: true).Unwrap();
    internal Task<CacheDialogSnapshot> CacheSnapshot() => Post(s => s.CacheSnapshot());
    internal Task<DebugReply> CommitCache(string[] commands) => Post(s =>
    {
        // One frame-boundary request; exactly the same echo, validation and persistence as F3.
        foreach (string command in commands) if (s.Command(command) is { Success: false } failure) return failure;
        return new DebugReply(true, "");
    });
    internal Task<DebugReply> ApplySaveLocation(SaveLocationEdit edit) => Post(s => s.ApplySaveLocation(edit));
    internal Task<string[]> Candidates(string command, string prefix) => Post(s => s.Candidates(command, prefix));
}

/// <summary>Single game-thread consumer. The platform layer receives only the queue and the log.</summary>
public sealed class DebugSession : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private LmVm vm;
    private readonly DebugCommandQueue queue;
    private readonly PlayerLog log;
    private Action? openInspector;
    internal Action? ToggleConsole { get; set; }
    internal Action<CacheDialogSnapshot>? OpenCache { get; set; }
    internal Func<string, string, Task>? OpenSnapshots { get; set; }
    internal IDebugPlayer? Player { get; init; }
    internal PlayerPathCommands? Paths { get; init; }
    internal RaylibLog? RayLog { get; init; }
    internal PerformanceSettings? Settings { get; init; }
    private ConsoleLocale Ui => queue.Locale;
    internal VariableInspector Variables { get; private set; }
    internal SnapshotCommands? Snapshots { get; set; }
    internal SaveLocationController? SaveLocations { get; set; }
    internal AgentControlHost? AgentControl { get; set; }
    internal Func<string>? RestartGame { get; set; }
    internal long SessionGeneration => queue.SessionGeneration;
    internal bool AtPresentedFrame => queue.AtPresentedFrame;
    internal DebugCommandQueue CommandQueue => queue;
    internal void AttachWindows(IDebugWindows windows)
    {
        openInspector = windows.OpenInspector;
        ToggleConsole = windows.ToggleConsole;
        OpenCache = windows.OpenCache;
        OpenSnapshots = windows.OpenSnapshots;
    }
    internal void Rebind(LmVm next, VariableInspector variables)
    {
        Variables.Close(); vm = next; Variables = variables; Variables.HistoryChanged = queue.VariablesChanged;
        queue.SessionChanged(); queue.VariablesChanged();
    }
    public static string Help => ConsoleHelp.Summary(ConsoleLocale.Create());

    public DebugSession(LmVm vm, DebugCommandQueue queue, PlayerLog log, Action? openInspector = null)
    {
        this.vm = vm; this.queue = queue; this.log = log; this.openInspector = openInspector;
        Variables = new(vm, queue.Locale) { HistoryChanged = queue.VariablesChanged };
    }

    public void RunPending()
    {
        if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("Debug commands must run on the game thread.");
        queue.Drain(this);
    }
    public void Dispose() { Variables.Close(); queue.Close(); }

    internal DebugReply ApplyBatch(BrowserSelection selection, BatchInput input)
    {
        var result = Variables.Batch(selection, input, true, text => log.Write(LogLevel.Info, LogSource.Console, text));
        return new(!result.Limited, result.Summary);
    }

    internal DebugReply ApplySaveLocation(SaveLocationEdit edit) => SaveLocations?.Apply(edit, Ui) ??
        new(false, Ui.Format(UiText.Unavailable, "savedir edit"));

    internal DebugReply Reply(Func<string> run)
    {
        try { var message = run(); log.Write(LogLevel.Info, LogSource.Console, message); return new(true, message); }
        catch (Exception e) when (e is FormatException or ExpressionEvaluationException or ArgumentException or OverflowException or InvalidOperationException or IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            string message = e is FormatException ? e.Message : Ui.Format(UiText.Failure, e.Message);
            log.Write(LogLevel.Error, LogSource.Console, message); return new(false, message);
        }
    }

    internal DebugReply Command(string input) => Command(input, atBoundary: false);
    internal DebugReply Command(string input, bool atBoundary) => Reply(() =>
    {
        log.Write(LogLevel.Info, LogSource.Console, "> " + input);
        var parts = Tokenize(input);
        if (parts.Length == 0) throw new FormatException(Ui[UiText.EnterCommand]);
        var cmd = ConsoleHelp.Lookup(parts[0], Ui);
        if (parts.Length - 1 < cmd.Min || parts.Length - 1 > cmd.Max) throw cmd.Invalid(Ui);
        string? arg = parts.ElementAtOrDefault(1);
        switch (cmd.Name)
        {
            // Direct calls (including Agent Control's cmd) never acquire interactive confirmation.
            case "restart": return atBoundary && RestartGame is not null ? RestartGame() : throw Unavailable();
            case "help": return arg is null ? ConsoleHelp.Summary(Ui) : ConsoleHelp.Lookup(arg, Ui).Detail(Ui);
            case "lang":
                if (arg is not null) Ui.Chinese = arg.ToLowerInvariant() switch { "zh" => true, "en" => false, _ => throw cmd.Invalid(Ui) };
                return $"{Ui[UiText.ConsoleLanguage]}: {Ui.Code}";
            case "theme":
                if (arg is not null)
                {
                    var choice = UiTheme.Parse(arg) ?? throw cmd.Invalid(Ui);
                    UiTheme.Set(choice);
                    Settings?.Theme.Set(choice);
                    Settings?.SaveGlobal();
                }
                return UiTheme.Mode == UiThemeMode.Auto
                    ? Ui.Format(UiText.ThemeStatusAuto, Ui[UiTheme.IsDark ? UiText.ThemeNameDark : UiText.ThemeNameLight])
                    : Ui.Format(UiText.ThemeStatus, Ui[UiTheme.Name(UiTheme.Mode)]);
            case "console":
                if (ToggleConsole is null) throw Unavailable(); ToggleConsole(); return Ui[UiText.Toggled];
            case "level":
                if (arg is not null) log.View = log.View with { Minimum = Named<LogLevel>(arg) };
                return Level(UiText.ConsoleLevel, log.View.Minimum);
            case "filelevel":
                if (arg is not null) { log.FileMinimum = Named<LogLevel>(arg); Settings?.FileLevel.Set(log.FileMinimum); Settings?.SaveGlobal(); }
                return Level(UiText.FileLevel, log.FileMinimum);
            case "raylevel":
                if (RayLog is null) throw Unavailable();
                if (arg is not null) { RayLog.Minimum = Named<LogLevel>(arg); Settings?.RayLevel.Set(RayLog.Minimum); Settings?.SaveGlobal(); }
                return Level(UiText.RayLevel, RayLog.Minimum);
            case "filter":
                if (arg is not null) log.View = log.View with { Source = arg.Equals("all", StringComparison.OrdinalIgnoreCase) ? null : Named<LogSource>(arg) };
                return $"{Ui[UiText.Source]}: {log.View.Source?.ToString() ?? "all"}";
            case "trace":
                if (arg is not null) vm.Options.TraceInstructions = arg.ToLowerInvariant() switch { "on" => true, "off" => false, _ => throw cmd.Invalid(Ui) };
                return $"{Ui[UiText.InstructionTrace]}: {Ui.State(vm.Options.TraceInstructions)}";
            case "vars":
                if (openInspector is null) throw Unavailable(); openInspector(); return Ui[UiText.OpenInspector];
            case "agent":
                if (AgentControl is null) throw Unavailable();
                return AgentControl.ExecuteConsole(parts[1..], Ui);
            case "cache" when string.Equals(arg, "edit", StringComparison.OrdinalIgnoreCase):
                if (parts.Length != 2) throw cmd.Invalid(Ui);
                if (OpenCache is null) throw new FormatException(Ui.Format(UiText.Unavailable, "cache edit"));
                OpenCache(CacheSnapshot()); return Ui[UiText.CacheOpened];
            case "find": return Rows(Variables.Inspect(new(arg ?? "", Offset: Offset())));
            case "get":
                var row = Variables.Get(parts[1]);
                return row.Expandable ? row + "\n" + Rows(Variables.Inspect(new(Parent: row.Address, Offset: Offset()))) : row.ToString();
            case "set":
                if (parts.Length == 3) return Variables.Set(parts[1], parts[2]);
                if (parts[3] != "--escaped") throw cmd.Invalid(Ui);
                using (var literal = System.Text.Json.JsonDocument.Parse("\"" + parts[2] + "\""))
                    return Variables.Set(parts[1], literal.RootElement.GetString()!);
            case "lock": return Variables.Lock(parts[1], parts.ElementAtOrDefault(2));
            case "unlock": return Variables.Unlock(parts[1]);
            case "locks": return Variables.Locks();
            case "undo": return Variables.Replay(false);
            case "redo": return Variables.Replay(true);
            default:
                var operand = parts.ElementAtOrDefault(2);
                if (Paths is not null && PlayerPathCommands.Handles(cmd.Name)) return Paths.Execute(cmd, arg, Ui, operand);
                return Player?.Execute(cmd, arg, Ui, operand) ?? throw Unavailable();
        }
        FormatException Unavailable() => new(Ui.Format(UiText.Unavailable, cmd.Name));
        T Named<T>(string value) where T : struct, Enum => Enum.GetNames<T>().Contains(value, StringComparer.OrdinalIgnoreCase) ? Enum.Parse<T>(value, true) : throw cmd.Invalid(Ui);
        string Level(UiText label, LogLevel level) => $"{Ui[label]}: {level.ToString().ToLowerInvariant()}";
        int Offset() => parts.Length < 3 ? 0 : int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : throw new FormatException(Ui[UiText.Offset]);
        static string Rows(VariablePage page) => string.Join('\n', page.Rows.Select(r => r.ToString()).Append(page.Range));
    });

    internal async Task<DebugReply> SnapshotCommand(string input, bool dialog)
    {
        log.Write(LogLevel.Info, LogSource.Console, "> " + input);
        try
        {
            var parts = Tokenize(input);
            if (Snapshots is null) throw new FormatException(Ui.Format(UiText.Unavailable, "snapshot"));
            DebugReply result;
            if (parts.Length == 1)
            {
                if (OpenSnapshots is null) throw new FormatException(Ui.Format(UiText.Unavailable, "snapshot"));
                result = new(true, Ui[UiText.SnapOpened]);
                await OpenSnapshots(Snapshots.DirectoryPath, result.Text).ConfigureAwait(false);
            }
            else
            {
                var op = parts[1].ToLowerInvariant();
                var work = op switch
                {
                    "save" => Snapshots.Execute(op, null, Ui, dialog, string.Join(' ', parts.Skip(2))),
                    "note" when parts.Length >= 3 => Snapshots.Execute(op, parts[2], Ui, dialog, string.Join(' ', parts.Skip(3))),
                    "list" when parts.Length <= 3 => Snapshots.Execute(op, null, Ui, dialog, filter: parts.ElementAtOrDefault(2)?.ToLowerInvariant() switch
                    {
                        null or "all" => SnapshotFilter.All,
                        "manual" => SnapshotFilter.Manual,
                        "auto" => SnapshotFilter.Auto,
                        _ => throw ConsoleHelp.Find("snapshot")!.Invalid(Ui)
                    }),
                    "restore" or "delete" when parts.Length == 3 => Snapshots.Execute(op, parts[2], Ui, dialog),
                    _ => throw ConsoleHelp.Find("snapshot")!.Invalid(Ui)
                };
                result = await work.ConfigureAwait(false);
            }
            log.Write(result.Success ? LogLevel.Info : LogLevel.Error, LogSource.Console, result.Text); return result;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            var message = e is FormatException ? e.Message : Ui.Format(UiText.Unavailable, "snapshot");
            log.Write(LogLevel.Debug, LogSource.Save, e.ToString()); log.Write(LogLevel.Error, LogSource.Console, message); return new(false, message);
        }
    }

    internal string[] Tokenize(string input)
    {
        var words = new List<string>(); var token = new StringBuilder(); bool quoted = false, started = false;
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '"') { quoted = !quoted; started = true; }
            else if (quoted && c == '\\' && i + 1 < input.Length && input[i + 1] is '"' or '\\') token.Append(input[++i]);
            else if (!quoted && char.IsWhiteSpace(c)) { if (started) { words.Add(token.ToString()); token.Clear(); started = false; } }
            else { token.Append(c); started = true; }
        }
        if (quoted) throw new FormatException(Ui[UiText.Quote]);
        if (started) words.Add(token.ToString());
        return words.ToArray();
    }

    internal DebugStatus Status() => new(vm.State, vm.Location, Player?.Status(), log.View, log.FileMinimum,
        RayLog?.Minimum, vm.Options.TraceInstructions, Ui.Code, openInspector is not null, log.FilePath,
        vm.State == VmState.Waiting && vm.Scene.Objects.Any(o => o.TextPlayback is { AtPageBoundary: true, Finished: false }
            || o.Kind is SceneObjectKind.Menu or SceneObjectKind.PreviewMenu && vm.IsInputAvailable(o)), AgentControl?.Snapshot(), UiTheme.Mode);

    internal CacheDialogSnapshot CacheSnapshot() => Player?.CacheSnapshot() ?? new(Settings?.Budgets ?? CacheBudgets.Default, Settings?.IdleSeconds.Value ?? CacheLifetime.DefaultIdleSeconds);

    internal string[] Candidates(string command, string prefix)
    {
        if (command == "snapshot") return (Snapshots?.Ids() ?? []).Where(Matches).ToArray();
        if (command is not ("get" or "set" or "find"))
            return (Player?.Candidates(command) ?? (command == "language" ? Paths?.LanguageIds : null) ?? []).Where(Matches).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var matches = new List<string>();
        for (int offset = 0; matches.Count < 200;)
        {
            var page = Variables.Inspect(new VariableQuery(Search: prefix, Offset: offset));
            foreach (var row in page.Rows)
                if (Matches(row.Address)) { matches.Add(row.Address); if (matches.Count == 200) break; }
            offset += page.Rows.Length;
            if (page.Rows.Length == 0 || offset >= page.Total) break;
        }
        return matches.ToArray();
        bool Matches(string word) => word.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
