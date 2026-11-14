using System.Text;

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
            Console.SetOut(new TeeWriter(originalOut, writer)); Console.SetError(new TeeWriter(originalError, writer));
            try { return args.Contains("--demo", StringComparer.Ordinal) ? DemoApplication.Run(args) : GameApplication.Run(args); }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { Console.SetOut(originalOut); Console.SetError(originalError); }
        }
        catch (Exception ex) { originalError.WriteLine($"Cannot open player log '{path}': {ex}"); return 1; }
    }
    private sealed class TeeWriter(TextWriter terminal, TextWriter log) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value) { terminal.Write(value); log.Write(value); }
        public override void Write(string? value) { terminal.Write(value); log.Write(value); }
        public override void WriteLine(string? value) { terminal.WriteLine(value); log.WriteLine(value); }
    }
}
