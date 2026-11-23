using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Raylib_cs;

namespace LiveMaker.Player.Diagnostics;

/// <summary>raylib writes to native stdout, bypassing Console.SetOut. Its callback is process-wide like its window.</summary>
internal sealed unsafe class RaylibLog : IDisposable
{
    private static volatile PlayerLog? sink;
    public RaylibLog(PlayerLog log, LogLevel minimum = LogLevel.Info) { sink = log; Raylib.SetTraceLogCallback(&Receive); Minimum = minimum; }
    public LogLevel Minimum
    {
        get;
        set
        {
            Raylib.SetTraceLogLevel(NativeLevel(value));
            field = value;
        }
    }
    internal static TraceLogLevel NativeLevel(LogLevel level) => level switch
    {
        LogLevel.Trace => TraceLogLevel.Trace, LogLevel.Debug => TraceLogLevel.Debug, LogLevel.Info => TraceLogLevel.Info,
        LogLevel.Warn => TraceLogLevel.Warning, LogLevel.Error => TraceLogLevel.Error, _ => throw new ArgumentOutOfRangeException(nameof(level))
    };
    public void Dispose() { Raylib.SetTraceLogCallback(null); sink = null; Raylib.SetTraceLogLevel(TraceLogLevel.Info); }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Receive(int level, sbyte* format, sbyte* args)
    {
        try
        {
            string message = Logging.GetLogMessage((nint)format, (nint)args);
            var severity = (TraceLogLevel)level switch
            {
                TraceLogLevel.Fatal or TraceLogLevel.Error => LogLevel.Error, TraceLogLevel.Warning => LogLevel.Warn,
                TraceLogLevel.Debug => LogLevel.Debug, TraceLogLevel.Trace => LogLevel.Trace, _ => LogLevel.Info
            };
            sink?.Write(severity, message.StartsWith("AUDIO:", StringComparison.Ordinal) ? LogSource.Audio : LogSource.Media, message);
        }
        catch (Exception) { /* I/O or formatting failures cannot cross raylib's native callback. */ }
    }
}
