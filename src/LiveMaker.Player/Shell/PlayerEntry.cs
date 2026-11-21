using System.Text;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player;

/// <summary>WinExe diagnostics also work without an attached terminal; no modal dialogs in automation.</summary>
public static class PlayerEntry
{
    public static int Run(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        int index = Array.IndexOf(args, "--log");
        string path = index >= 0 && index + 1 < args.Length ? args[index + 1] : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LiveMakerPlayer", "logs", "player.log");
        var originalOut = Console.Out; var originalError = Console.Error;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using var writer = new StreamWriter(path, append: false, new UTF8Encoding(false)) { AutoFlush = true };
            var log = new PlayerLog(writer, originalOut, originalError);
            Console.SetOut(log.Writer(LogLevel.Info, LogSource.Player)); Console.SetError(log.Writer(LogLevel.Error, LogSource.Player));
            try { return args.Contains("--demo", StringComparer.Ordinal) ? DemoApplication.Run(args, log) : GameApplication.Run(args, log); }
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
        catch (Exception ex) { originalError.WriteLine($"Cannot open player log '{path}': {ex}"); return 1; }
    }
}
