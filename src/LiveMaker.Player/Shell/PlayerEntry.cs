using System.Text;
using LiveMaker.Core.Host;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player;

/// <summary>WinExe diagnostics also work without an attached terminal; no modal dialogs in automation.</summary>
public static class PlayerEntry
{
    public static int Run(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // Explorer starts a WinExe without a console. Leave the last game's diagnostic log intact.
        if (args.Length == 0 && OperatingSystem.IsWindows() && Environment.UserInteractive)
        {
            NativeSystemDialogs.Message(0, "请把 LiveMaker 3 游戏的 EXE 或游戏文件夹拖到 LiveMaker.Player.exe 图标上。\n详细步骤见同目录的 使用说明.txt。\n\nDrag a LiveMaker 3 game EXE or game folder onto LiveMaker.Player.exe to play.");
            return 0;
        }
        int index = Array.IndexOf(args, "--log");
        string path = index >= 0 && index + 1 < args.Length ? args[index + 1] : Path.Combine(
            PlayerDataPaths.Root, "logs", "player.log");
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
