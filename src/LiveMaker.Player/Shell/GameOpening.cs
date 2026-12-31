using System.Diagnostics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Host;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal static class GameOpening
{
    internal static bool GameExtension(string path) => Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".ext" or ".dat";
    internal static string Probe(string path)
    {
        var encoding = new LmEncoding();
        using var files = GameFileSystem.Open(path, encoding: encoding.GameEncoding);
        var project = VmProjectLoader.Load(files, encoding);
        // A loose directory is valid without an archive or LPB, provided the Player can load its entry script.
        new VfsScriptSource(files, encoding).Load(project?.InitialScript.Text ?? "ゲームメイン.lsb");
        return string.IsNullOrWhiteSpace(project?.ProjectName.Text) ? Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) : project.ProjectName.Text;
    }

    internal static bool Confirm(nint owner, string name, ConsoleLocale ui) =>
        OperatingSystem.IsMacOS() ? MacDialogs.Confirm(ui.Format(UiText.PathConfirmOpen, name), ui) :
            PathNative.MessageBoxW(owner, ui.Format(UiText.PathConfirmOpen, name), "LiveMaker Player", 0x124) == 6; // Yes/No, default No

    internal static bool ConfirmRestart(nint owner, ConsoleLocale ui) =>
        OperatingSystem.IsMacOS() ? MacDialogs.Confirm(ui[UiText.RestartConfirm], ui, ui[UiText.RestartTitle]) :
        OperatingSystem.IsWindows() && PathNative.MessageBoxW(owner, ui[UiText.RestartConfirm], ui[UiText.RestartTitle], 0x124) == 6;

    internal static void Fault(GameOptions options, Exception error, string? logPath, Action<string, string>? show = null)
    {
        if (!Environment.UserInteractive || !options.AllowsFaultDialog) return;
        if (show is null)
        {
            if (OperatingSystem.IsMacOS()) show = MacDialogs.Alert;
            else if (OperatingSystem.IsWindows()) show = (title, text) => PathNative.MessageBoxW(0, text, title, 0x10);
            else return;
        }
        var ui = ConsoleLocale.Create(options.ConsoleLanguage);
        string path = options.Game;
        try { path = Path.GetFullPath(path); } catch (ArgumentException) { }
        show(ui[UiText.PathFaultTitle], ui.Format(UiText.PathFault, path, error.Message.Split(['\r', '\n'], 2)[0], logPath ?? options.Log ?? Path.Combine(PlayerDataPaths.Root, "logs", "player.log")));
    }

    internal static void Open(string path, bool console, Action<ProcessStartInfo> start, Action close)
    {
        path = Path.GetFullPath(path); Probe(path);
        bool standalone = System.Reflection.Assembly.GetEntryAssembly() == typeof(PlayerEntry).Assembly;
        var exe = standalone ? Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate Player executable.") :
            Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "LiveMaker.Player.exe" : "LiveMaker.Player");
        var info = new ProcessStartInfo(exe) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "LiveMaker.Player.dll"));
        info.ArgumentList.Add(path); if (console) info.ArgumentList.Add("--debug-console");
        // The default log is exclusively writable. Let the successor open it after this Player flushes its saves and exits.
        if (standalone) info.Environment[Handoff] = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        start(info); close();
    }
    private const string Handoff = "LM_PLAYER_HANDOFF_PID";
    internal static void AwaitPredecessor()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(Handoff), out int id) || id == Environment.ProcessId) return;
        Environment.SetEnvironmentVariable(Handoff, null);
        try { using var old = Process.GetProcessById(id); old.WaitForExit(10000); } catch (ArgumentException) { } catch (InvalidOperationException) { }
    }
}
