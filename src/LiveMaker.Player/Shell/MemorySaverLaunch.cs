using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal static class MemorySaverLaunch
{
    private const string Variable = "DOTNET_GCConserveMemory", ChildMarker = "LM_PLAYER_MEMSAVER_CHILD", RequestedLevel = "4";

    // The runtime reports the effective integer as GCConserveMem, including when set in runtimeconfig.
    internal static long CurrentLevel { get; } = GC.GetConfigurationVariables().GetValueOrDefault("GCConserveMem") is long level ? level : 0;

    internal static Process? TryStart(string[] args, bool launcher, out string? warning)
    {
        warning = null;
        if (Environment.GetEnvironmentVariable(ChildMarker) == "1")
        {
            // The CLR has already consumed our private override. F3 Open and external tools must
            // inherit the original environment; the next Player will read its own saved preference.
            Environment.SetEnvironmentVariable(ChildMarker, null);
            if (Environment.GetEnvironmentVariable(Variable) == RequestedLevel) Environment.SetEnvironmentVariable(Variable, null);
            return null;
        }
        if (!ShouldRelaunch(args, launcher)) return null;
        try
        {
            var exe = Environment.ProcessPath ?? throw new IOException("Cannot locate Player executable.");
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory };
            if (OperatingSystem.IsWindows())
            {
                // Keep the OS argument tail verbatim, including dotnet exec host options, empty
                // arguments, embedded quotes and trailing backslashes. Only argv[0] is replaced.
                // Environment.CommandLine is the managed command line; the dotnet muxer has
                // already stripped itself, 'exec' and any host switches from that string.
                var raw = Marshal.PtrToStringUni(GetCommandLineW())!;
                bool quoted = false;
                int i = 0;
                for (; i < raw.Length; i++)
                {
                    if (raw[i] == '"') quoted = !quoted;
                    else if (!quoted && raw[i] is ' ' or '\t') break;
                }
                info.Arguments = raw[i..];
            }
            else
            {
                if (Path.GetFileName(exe) == "dotnet") info.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
                foreach (var arg in args) info.ArgumentList.Add(arg);
            }
            info.Environment[Variable] = RequestedLevel;
            info.Environment[ChildMarker] = "1";
            return Process.Start(info) ?? throw new IOException("Could not start Player.");
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            warning = e.Message;
            return null;
        }
    }

    internal static bool ShouldRelaunch(string[] args, bool launcher)
    {
        if (Environment.GetEnvironmentVariable(Variable) is not null || Environment.GetEnvironmentVariable("COMPlus_GCConserveMemory") is not null ||
            AppContext.GetData("System.GC.ConserveMemory") is not null || CurrentLevel != 0) return false;
        if (args.Length == 0) return launcher && PerformanceSettings.ReadMemorySaver();
        if (args[0].StartsWith('-') || args.Any(a => a is "--demo" or "--help" or "-h")) return false;
        try
        {
            return PlayerCommandLine.Parse(args, skipActionFile: true) is { IsInteractive: true, ExitMs: 0 } && PerformanceSettings.ReadMemorySaver();
        }
        catch (Exception e) when (e is ArgumentException or FormatException or OverflowException)
        {
            return false; // Let normal startup report argument errors in its log.
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GetCommandLineW(); // Borrowed process-lifetime string.
}
