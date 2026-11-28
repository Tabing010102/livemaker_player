using System.Text;
using LiveMaker.Core.Host;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player;

/// <summary>WinExe diagnostics also work without an attached terminal; no modal dialogs in automation.</summary>
public static class PlayerEntry
{
    public static int Run(string[] args) => Run(args, standalone: false);

    internal static int Run(string[] args, bool standalone)
    {
        GameOpening.AwaitPredecessor();
        bool launcher = args.Length == 0 && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) && Environment.UserInteractive;
        string? restartWarning = null;
        if (standalone)
        {
            using var child = MemorySaverLaunch.TryStart(args, launcher, out restartWarning);
            if (child is not null) { child.WaitForExit(); return child.ExitCode; }
            // A WinExe may be launched from an IDE/pipe with a non-UTF-8 legacy code page.
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { /* No terminal attached. */ }
        }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        PlayerDataDirectory data;
        try { data = PlayerDataPaths.Current; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Console.Error.WriteLine(e.Message); return 1; }
        int index = Array.IndexOf(args, "--log");
        string path = index >= 0 && index + 1 < args.Length ? args[index + 1] : Path.Combine(
            data.Root, "logs", "player.log");
        var originalOut = Console.Out; var originalError = Console.Error;
        // Opening and dismissing the launcher must not truncate the previous session's log.
        void Append(LogLevel level, string message)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!); File.AppendAllText(path, new LogLine(0, DateTimeOffset.Now, level, LogSource.Player, message) + Environment.NewLine); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { originalError.WriteLine(e.Message); }
        }
        void Diagnostic(string message) => Append(LogLevel.Warn, message);
        do
        {
            if (launcher)
            {
                if (restartWarning is not null) Diagnostic(restartWarning);
                var ui = ConsoleLocale.Create();
                string? game = null;
                if (OperatingSystem.IsWindows()) game = new Win32Launcher(new(Diagnostic), ui, path, Diagnostic).Choose();
                else if (OperatingSystem.IsMacOS()) game = MacDialogs.ChooseGame(ui);
                if (game == null) { data.ReportOnce(ui.Chinese, s => Append(LogLevel.Info, s), Diagnostic); return 0; }
                args = [game];
            }
            bool retry = false;
            int code = Play(args, path, originalOut, originalError, () => retry = true, restartWarning);
            restartWarning = null;
            if (!launcher || !retry) return code;
        } while (true);
    }

    private static int Play(string[] args, string path, TextWriter originalOut, TextWriter originalError, Action startupFailed, string? restartWarning)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using var writer = new StreamWriter(path, append: false, new UTF8Encoding(false)) { AutoFlush = true };
            var log = new PlayerLog(writer, originalOut, originalError);
            if (restartWarning is not null) log.Write(LogLevel.Warn, LogSource.Player, restartWarning);
            Console.SetOut(log.Writer(LogLevel.Info, LogSource.Player)); Console.SetError(log.Writer(LogLevel.Error, LogSource.Player));
            try
            {
                if (args is ["--media-probe", _, _] or ["--media-probe", _, _, "--log", _])
                {
                    Media.Video.MediaDecodeProbe.Write(args[1], args[2]); return 0;
                }
                return args.Contains("--demo", StringComparer.Ordinal) ? DemoApplication.Run(args, log) : GameApplication.Run(args, log, startupFailed);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                // Help, offline probes and argument errors have no game settings/locale of their own.
                PlayerDataPaths.Current.ReportOnce(ConsoleLocale.Create().Chinese, s => log.Write(LogLevel.Info, LogSource.Player, s), s => log.Write(LogLevel.Warn, LogSource.Player, s));
                try { Console.Out.Flush(); Console.Error.Flush(); }
                finally
                {
                    Console.SetOut(originalOut); Console.SetError(originalError);
                    log.Complete(); // A background MIDI load may still be finishing after an early startup error.
                }
            }
        }
        catch (Exception ex)
        {
            originalError.WriteLine($"Cannot open player log '{path}': {ex}");
            if (args.Length > 0 && !args[0].StartsWith('-'))
            {
                GameOptions options;
                try { options = PlayerCommandLine.Parse(args); } catch (Exception) { return 1; }
                GameOpening.Fault(options, ex, path); startupFailed();
            }
            return 1;
        }
    }
}
