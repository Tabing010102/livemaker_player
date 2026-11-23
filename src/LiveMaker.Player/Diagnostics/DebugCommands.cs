using System.Globalization;
using System.Text;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Vm;

namespace LiveMaker.Player.Diagnostics;

public sealed record DebugReply(bool Success, string Text);

/// <summary>Thread-safe input port for an interactive shell, inspector, or headless host.</summary>
public sealed class DebugCommandQueue
{
    private sealed record Request(Action<DebugSession> Run, Action Cancel);
    private readonly Queue<Request> pending = new();
    private readonly Lock gate = new();
    private bool closed;
    internal ConsoleLocale Locale { get; set; } = ConsoleLocale.Create();

    public Task<DebugReply> Submit(string command) => Post(s => s.Command(command));
    public Task<VariablePage> Inspect(VariableQuery query) => Post(s => s.Variables.Inspect(query));
    public Task<DebugReply> Set(VariableRow selected, string value) => Post(s => s.Reply(() => s.Variables.Set(selected.Address, value, selected)));

    private Task<T> Post<T>(Func<DebugSession, T> work)
    {
        var reply = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            if (closed) reply.SetCanceled();
            else if (pending.Count >= 256) reply.SetException(new InvalidOperationException(Locale[UiText.QueueFull]));
            else pending.Enqueue(new(s =>
            {
                try { reply.SetResult(work(s)); } catch (Exception e) { reply.SetException(e); }
            }, () => reply.SetCanceled()));
        }
        return reply.Task;
    }

    internal void Drain(DebugSession session)
    {
        // Bound work per frame, and never hold the queue lock while doing VM or I/O work.
        for (int i = 0; i < 32; i++)
        {
            Request? next;
            lock (gate) { if (!pending.TryDequeue(out next)) return; }
            next.Run(session);
        }
    }
    internal void Close()
    {
        lock (gate) { closed = true; while (pending.TryDequeue(out var request)) request.Cancel(); }
    }
    internal Task<BrowserSlice> Browse(BrowserRequest request) => Post(s => s.Variables.Browse(request));
    internal Task<bool> HideBrowser() => Post(s => { s.Variables.HideBrowser(); return true; });
    internal Task<DebugReply> Hold(VariableRow row, string? value) => Post(s => s.Reply(() => s.Variables.Lock(row.Address, value, row)));
    internal Task<DebugReply> Release(VariableRow row) => Post(s => s.Reply(() => s.Variables.Unlock(row.Address, row)));
}

/// <summary>Single game-thread consumer. The platform layer receives only the queue and the log.</summary>
public sealed class DebugSession : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly LmVm vm;
    private readonly DebugCommandQueue queue;
    private readonly PlayerLog log;
    private readonly Action? openInspector;
    internal Action? ToggleConsole { get; init; }
    internal PlayerCommands? Player { get; init; }
    internal RaylibLog? RayLog { get; init; }
    private ConsoleLocale Ui => queue.Locale;
    internal VariableInspector Variables { get; }
    public static string Help => ConsoleHelp.Summary(ConsoleLocale.Create());

    public DebugSession(LmVm vm, DebugCommandQueue queue, PlayerLog log, Action? openInspector = null)
    {
        this.vm = vm; this.queue = queue; this.log = log; this.openInspector = openInspector;
        Variables = new(vm, queue.Locale);
    }

    public void RunPending()
    {
        if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("Debug commands must run on the game thread.");
        queue.Drain(this);
    }
    public void Dispose() { Variables.Close(); queue.Close(); }

    internal DebugReply Reply(Func<string> run)
    {
        try { var message = run(); log.Write(LogLevel.Info, LogSource.Console, message); return new(true, message); }
        catch (Exception e) when (e is FormatException or ExpressionEvaluationException or ArgumentException or OverflowException or InvalidOperationException or IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            string message = e is FormatException ? e.Message : Ui.Format(UiText.Failure, e.Message);
            log.Write(LogLevel.Error, LogSource.Console, message); return new(false, message);
        }
    }

    internal DebugReply Command(string input) => Reply(() =>
    {
        log.Write(LogLevel.Debug, LogSource.Player, "> " + input);
        var parts = Tokenize(input);
        if (parts.Length == 0) throw new FormatException(Ui[UiText.EnterCommand]);
        var cmd = ConsoleHelp.Lookup(parts[0], Ui);
        if (parts.Length - 1 < cmd.Min || parts.Length - 1 > cmd.Max) throw cmd.Invalid(Ui);
        string? arg = parts.ElementAtOrDefault(1);
        switch (cmd.Name)
        {
            case "help": return arg is null ? ConsoleHelp.Summary(Ui) : ConsoleHelp.Lookup(arg, Ui).Detail(Ui);
            case "lang":
                if (arg is not null) Ui.Chinese = arg.ToLowerInvariant() switch { "zh" => true, "en" => false, _ => throw cmd.Invalid(Ui) };
                return $"{Ui[UiText.ConsoleLanguage]}: {Ui.Code}";
            case "console":
                if (ToggleConsole is null) throw Unavailable(); ToggleConsole(); return Ui[UiText.Toggled];
            case "level":
                if (arg is not null) log.View = log.View with { Minimum = Named<LogLevel>(arg) };
                return Level(UiText.ConsoleLevel, log.View.Minimum);
            case "filelevel":
                if (arg is not null) log.FileMinimum = Named<LogLevel>(arg);
                return Level(UiText.FileLevel, log.FileMinimum);
            case "raylevel":
                if (RayLog is null) throw Unavailable();
                if (arg is not null) RayLog.Minimum = Named<LogLevel>(arg);
                return Level(UiText.RayLevel, RayLog.Minimum);
            case "filter":
                if (arg is not null) log.View = log.View with { Source = arg.Equals("all", StringComparison.OrdinalIgnoreCase) ? null : Named<LogSource>(arg) };
                return $"{Ui[UiText.Source]}: {log.View.Source?.ToString() ?? "all"}";
            case "trace":
                if (arg is not null) vm.Options.TraceInstructions = arg.ToLowerInvariant() switch { "on" => true, "off" => false, _ => throw cmd.Invalid(Ui) };
                return $"{Ui[UiText.InstructionTrace]}: {Ui.State(vm.Options.TraceInstructions)}";
            case "vars":
                if (openInspector is null) throw Unavailable(); openInspector(); return Ui[UiText.OpenInspector];
            case "find": return Rows(Variables.Inspect(new(arg ?? "", Offset: Offset())));
            case "get":
                var row = Variables.Get(parts[1]);
                return row.Expandable ? row + "\n" + Rows(Variables.Inspect(new(Parent: row.Address, Offset: Offset()))) : row.ToString();
            case "set": return Variables.Set(parts[1], parts[2]);
            case "lock": return Variables.Lock(parts[1], parts.ElementAtOrDefault(2));
            case "unlock": return Variables.Unlock(parts[1]);
            case "locks": return Variables.Locks();
            default: return Player?.Execute(cmd, arg, Ui) ?? throw Unavailable();
        }
        FormatException Unavailable() => new(Ui.Format(UiText.Unavailable, cmd.Name));
        T Named<T>(string value) where T : struct, Enum => Enum.GetNames<T>().Contains(value, StringComparer.OrdinalIgnoreCase) ? Enum.Parse<T>(value, true) : throw cmd.Invalid(Ui);
        string Level(UiText label, LogLevel level) => $"{Ui[label]}: {level.ToString().ToLowerInvariant()}";
        int Offset() => parts.Length < 3 ? 0 : int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : throw new FormatException(Ui[UiText.Offset]);
        static string Rows(VariablePage page) => string.Join('\n', page.Rows.Select(r => r.ToString()).Append(page.Range));
    });

    private string[] Tokenize(string input)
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
}
