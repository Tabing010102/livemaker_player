using System.Globalization;
using System.Text;
using LiveMaker.Core.Vm;

namespace LiveMaker.Player.Diagnostics;

public enum LogLevel { Trace, Debug, Info, Warn, Error }
public enum LogSource { Player, VM, Script, Resource, Audio, Media, Save, Console }
public readonly record struct LogLine(long Sequence, DateTimeOffset Time, LogLevel Level, LogSource Source, string Message)
{
    public bool Continuation { get; init; }
    internal string DisplayText() => (Continuation ? new string(' ', 31) : string.Create(CultureInfo.InvariantCulture,
        $"{Time:HH:mm:ss.fff}  {Level.ToString().ToUpperInvariant(),-5}  {Source,-8}  ")) + Message.Replace('\0', '�');
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Time:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level.ToString().ToUpperInvariant()}] [{Source}] {Message}");
}
public sealed record LogView(LogLevel Minimum = LogLevel.Info, LogSource? Source = null)
{
    // Command replies always remain visible, even after 'level error' or 'filter audio'.
    public bool Includes(LogLine line) => line.Source == LogSource.Console || line.Level >= Minimum && (Source is null || Source == line.Source);
}

/// <summary>One ordered, thread-safe channel. The file threshold and bounded console view are independent.</summary>
public sealed class PlayerLog(TextWriter? file = null, TextWriter? stdout = null, TextWriter? stderr = null, TimeProvider? clock = null)
{
    internal string? FilePath { get; } = file is StreamWriter { BaseStream: FileStream stream } ? stream.Name : null;
    private const int HistoryLimit = 512;
    private readonly Lock gate = new();
    private readonly Queue<LogLine> history = new();
    private long sequence;
    private bool completed;
    private LogView view = new();
    internal const LogLevel DefaultFileMinimum = LogLevel.Info;
    private LogLevel fileMinimum = DefaultFileMinimum;
    public LogLevel FileMinimum { get { lock (gate) return fileMinimum; } set { lock (gate) fileMinimum = value; } }
    public LogView View { get { lock (gate) return view; } set { lock (gate) view = value; } }
    internal long LatestSequence { get { lock (gate) return sequence; } }
    internal void Complete() { lock (gate) completed = true; }

    public static T ParseName<T>(string name) where T : struct, Enum => Enum.GetNames<T>().Contains(name, StringComparer.OrdinalIgnoreCase)
        ? Enum.Parse<T>(name, true) : throw new FormatException($"Expected {string.Join('|', Enum.GetNames<T>())}.");

    internal static LogLevel EnvironmentLevel(string variable, LogLevel fallback) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } name ? ParseName<LogLevel>(name) : fallback;

    public void Write(LogLevel level, LogSource source, string text)
    {
        lock (gate)
        {
            if (completed) return;
            // Split multiline diagnostics, exception stacks, and reports into independently labelled lines.
            bool continuation = false;
            foreach (var line in text.AsSpan().EnumerateLines())
            {
                var entry = new LogLine(++sequence, (clock ?? TimeProvider.System).GetLocalNow(), level, source, line.ToString()) { Continuation = continuation };
                continuation = true;
                if (level >= fileMinimum) file?.WriteLine(entry.ToString());
                (level >= LogLevel.Warn ? stderr : stdout)?.WriteLine(entry.Message);
                if (history.Count == HistoryLimit) history.Dequeue();
                history.Enqueue(entry.Message.Length > 4096 ? entry with { Message = entry.Message[..4096] + "…" } : entry);
            }
        }
    }

    /// <summary>UI cursor. A filter change or falling behind the ring replaces the visible tail.</summary>
    public LogLine[] Read(ref long cursor, ref LogView? previous, out bool reset) => Read(ref cursor, ref previous, out reset, 0);

    public LogLine[] Recent(int limit = 200, LogLevel? level = null, LogSource? source = null)
    {
        lock (gate)
        {
            return history.Where(line => (!level.HasValue || line.Level >= level.Value) && (!source.HasValue || line.Source == source.Value))
                .TakeLast(Math.Clamp(limit, 0, HistoryLimit)).ToArray();
        }
    }

    internal LogLine[] Read(ref long cursor, ref LogView? previous, out bool reset, long clearedThrough)
    {
        lock (gate)
        {
            reset = previous != view || history.TryPeek(out var first) && cursor < first.Sequence - 1;
            if (!reset && cursor == sequence) return [];
            var after = reset ? clearedThrough : Math.Max(clearedThrough, cursor);
            cursor = sequence; previous = view;
            return history.Where(e => e.Sequence > after && view.Includes(e)).ToArray();
        }
    }

    public TextWriter Writer(LogLevel level, LogSource source) => new LineWriter(this, level, source);

    private sealed class LineWriter(PlayerLog log, LogLevel level, LogSource source) : TextWriter
    {
        private readonly StringBuilder pending = new();
        private bool carriageReturn;
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value)
        {
            if (value == '\n' && carriageReturn) { carriageReturn = false; return; }
            carriageReturn = value == '\r';
            if (value is '\r' or '\n') Emit(); else pending.Append(value);
        }
        public override void Write(string? value) { foreach (char ch in value.AsSpan()) Write(ch); }
        public override void WriteLine(string? value) { Write(value); Write(NewLine); }
        public override void Flush() { if (pending.Length != 0) Emit(); }
        private void Emit() { log.Write(level, source, pending.ToString()); pending.Clear(); }
    }

    public void VmEntry(VmTraceEntry entry)
    {
        (LogLevel level, LogSource source) = entry.Kind switch
        {
            "cmd" => (LogLevel.Trace, LogSource.Script),
            "choice" or "page" => (LogLevel.Debug, LogSource.Script),
            "exception" => (LogLevel.Error, LogSource.VM),
            "warning" when entry.Source == "Save" => (LogLevel.Warn, LogSource.Save),
            "save" or "load" => (LogLevel.Info, LogSource.Save),
            "unimpl:resource" => (LogLevel.Warn, LogSource.Resource),
            "unimpl:audio" => (LogLevel.Warn, LogSource.Audio),
            "unimpl:media" => (LogLevel.Warn, LogSource.Media),
            "unimpl:save" => (LogLevel.Warn, LogSource.Save),
            var k when k.StartsWith("resource:", StringComparison.Ordinal) => (LogLevel.Info, LogSource.Resource),
            "dispatch" or "batch" => (LogLevel.Trace, LogSource.VM),
            _ => (LogLevel.Warn, LogSource.VM)
        };
        string message = entry.Kind switch
        {
            "warning" => "Warning: " + entry.Detail,
            "unimpl:resource" => $"Missing resource '{entry.Detail}' requested",
            _ => $"{entry.Kind}: {entry.Detail}"
        };
        Write(level, source, message + (entry.Location is null ? "" : $" at {entry.Location}"));
    }
}
