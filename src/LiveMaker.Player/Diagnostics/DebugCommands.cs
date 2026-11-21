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

    public Task<DebugReply> Submit(string command) => Post(s => s.Command(command));
    public Task<VariablePage> Inspect(VariableQuery query) => Post(s => s.Variables.Inspect(query));
    public Task<DebugReply> Set(VariableRow selected, string value) => Post(s => s.Reply(() => s.Variables.Set(selected.Address, value, selected)));

    private Task<T> Post<T>(Func<DebugSession, T> work)
    {
        var reply = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            if (closed) reply.SetCanceled();
            else if (pending.Count >= 256) reply.SetException(new InvalidOperationException("Debug command queue is full."));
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
}

/// <summary>Single game-thread consumer. The platform layer receives only the queue and the log.</summary>
public sealed class DebugSession(LmVm vm, DebugCommandQueue queue, PlayerLog log, Action? openInspector = null) : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    internal VariableInspector Variables { get; } = new(vm);
    public const string Help = "help | level [trace|debug|info|warn|error] | filter [all|Player|VM|Script|Resource|Audio|Media|Save|Console]\n" +
        "find [name [offset]] | get NAME [offset] | set NAME VALUE | vars (open inspector) | trace [on|off]\n" +
        "Use \"quotes\" for spaces/empty strings; indices start at 0. Example: get local:1:x[0,2]";

    public void RunPending()
    {
        if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("Debug commands must run on the game thread.");
        queue.Drain(this);
    }
    public void Dispose() => queue.Close();

    internal DebugReply Reply(Func<string> run)
    {
        try { var message = run(); log.Write(LogLevel.Info, LogSource.Console, message); return new(true, message); }
        catch (Exception e) when (e is FormatException or ExpressionEvaluationException or ArgumentException or OverflowException or InvalidOperationException)
        { log.Write(LogLevel.Error, LogSource.Console, e.Message); return new(false, e.Message); }
    }

    internal DebugReply Command(string input) => Reply(() =>
    {
        log.Write(LogLevel.Debug, LogSource.Player, "> " + input);
        var parts = Tokenize(input);
        if (parts.Length == 0) throw new FormatException("Enter a command; try help.");
        switch (parts[0].ToLowerInvariant())
        {
            case "help" when parts.Length == 1: return Help;
            case "level" when parts.Length <= 2:
                if (parts.Length == 2) log.View = log.View with { Minimum = PlayerLog.ParseName<LogLevel>(parts[1]) };
                return $"Console level: {log.View.Minimum}";
            case "filter" when parts.Length <= 2:
                if (parts.Length == 2) log.View = log.View with { Source = parts[1].Equals("all", StringComparison.OrdinalIgnoreCase) ? null : PlayerLog.ParseName<LogSource>(parts[1]) };
                return $"Console source: {log.View.Source?.ToString() ?? "all"}";
            case "trace" when parts.Length <= 2:
                if (parts.Length == 2) vm.Options.TraceInstructions = parts[1].ToLowerInvariant() switch
                    { "on" => true, "off" => false, _ => throw new FormatException("Expected trace on|off.") };
                return $"Instruction trace: {(vm.Options.TraceInstructions ? "on (level trace to display)" : "off")}";
            case "vars" when parts.Length == 1:
                if (openInspector is null) throw new InvalidOperationException("Inspector window unavailable in this run.");
                openInspector(); return "Opened variable inspector.";
            case "find" when parts.Length <= 3: return Rows(Variables.Inspect(new(parts.ElementAtOrDefault(1) ?? "", Offset: Offset())));
            case "get" when parts.Length is 2 or 3:
                var row = Variables.Get(parts[1]);
                return row.Expandable ? row + "\n" + Rows(Variables.Inspect(new(Parent: row.Address, Offset: Offset()))) : row.ToString();
            case "set" when parts.Length == 3: return Variables.Set(parts[1], parts[2]);
            default: throw new FormatException($"Unknown command or invalid arguments: {parts[0]}. Try help.");
        }
        int Offset() => parts.Length < 3 ? 0 : int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : throw new FormatException("Expected a nonnegative offset.");
        static string Rows(VariablePage page) => string.Join('\n', page.Rows.Select(r => r.ToString()).Append(page.Range));
    });

    private static string[] Tokenize(string input)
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
        if (quoted) throw new FormatException("Unclosed double quote.");
        if (started) words.Add(token.ToString());
        return words.ToArray();
    }
}
