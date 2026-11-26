using System.Text;
using LiveMaker.Core.Host;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player;

/// <summary>WinExe diagnostics also work without an attached terminal; no modal dialogs in automation.</summary>
public static class PlayerEntry
{
    public static int Run(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        GameOpening.AwaitPredecessor();
        int index = Array.IndexOf(args, "--log");
        string path = index >= 0 && index + 1 < args.Length ? args[index + 1] : Path.Combine(
            PlayerDataPaths.Root, "logs", "player.log");
        var originalOut = Console.Out; var originalError = Console.Error;
        bool launcher = args.Length == 0 && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) && Environment.UserInteractive;
        do
        {
            if (launcher && OperatingSystem.IsWindows())
            {
                // Opening and dismissing the launcher must not truncate the previous session's log.
                void Diagnostic(string message)
                {
                    try { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!); File.AppendAllText(path, new LogLine(0, DateTimeOffset.Now, LogLevel.Warn, LogSource.Player, message) + Environment.NewLine); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { originalError.WriteLine(e.Message); }
                }
                var game = new Win32Launcher(new(Diagnostic), ConsoleLocale.Create(), path, Diagnostic).Choose();
                if (game == null) return 0;
                args = [game];
            }
            else if (launcher && OperatingSystem.IsMacOS())
            {
                var game = MacDialogs.ChooseGame(ConsoleLocale.Create());
                if (game is null) return 0;
                args = [game];
            }
            bool retry = false;
            int code = Play(args, path, originalOut, originalError, () => retry = true);
            if (!launcher || !retry) return code;
        } while (true);
    }

    private static int Play(string[] args, string path, TextWriter originalOut, TextWriter originalError, Action startupFailed)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using var writer = new StreamWriter(path, append: false, new UTF8Encoding(false)) { AutoFlush = true };
            var log = new PlayerLog(writer, originalOut, originalError);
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
