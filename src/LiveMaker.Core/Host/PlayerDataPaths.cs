using System.Globalization;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Host;

/// <summary>Portable storage shared by the Player and the packaged trace command (per user on macOS).</summary>
public static class PlayerDataPaths
{
    private static readonly Lock Gate = new();
    private static (string? Data, string? Local) environment;
    private static PlayerDataDirectory? current;

    public static string Root => Current.Root;
    public static PlayerDataDirectory Current
    {
        get
        {
            lock (Gate)
            {
                var key = (Data: Environment.GetEnvironmentVariable("LM_DATA_DIR"), Local: Environment.GetEnvironmentVariable("LOCALAPPDATA"));
                if (current is null || key != environment)
                {
                    current = Open(PreferredRoot(key.Data), LegacyRoot(key.Local));
                    environment = key;
                }
                return current;
            }
        }
    }

    public static string SaveDirectory(string game) => VmSaveStore.DefaultDirectory(Path.TrimEndingDirectorySeparator(game), Root);

    // A GC relay must see a legacy memorySaver setting on first launch. Only the child (the
    // process which owns the log) may publish the migration and consume its one-time notice.
    public static string StartupSettingsRoot
    {
        get
        {
            string preferred = PreferredRoot(Environment.GetEnvironmentVariable("LM_DATA_DIR"));
            return Directory.Exists(preferred) ? Root : LegacyRoot(Environment.GetEnvironmentVariable("LOCALAPPDATA")) ?? preferred;
        }
    }

    // A signed app bundle is replaced as a whole on update, so macOS keeps data in Application Support.
    private static string PreferredRoot(string? data) =>
        string.IsNullOrEmpty(data) && OperatingSystem.IsMacOS() && LegacyRoot(Environment.GetEnvironmentVariable("LOCALAPPDATA")) is { } user ? user :
        PreferredRoot(AppContext.BaseDirectory, AppDomain.CurrentDomain.FriendlyName.Equals("lmplayer", StringComparison.OrdinalIgnoreCase), data);

    internal static string PreferredRoot(string appDirectory, bool cli, string? data)
    {
        // This overload of GetFullPath requires a fully qualified base, independent of the working directory.
        if (!string.IsNullOrEmpty(data)) return Path.TrimEndingDirectorySeparator(Path.GetFullPath(".", data));
        var directory = new DirectoryInfo(Path.TrimEndingDirectorySeparator(appDirectory));
        if (cli && directory.Name.Equals("tools", StringComparison.OrdinalIgnoreCase) && directory.Parent is { } parent &&
            File.Exists(Path.Combine(parent.FullName, "LiveMaker.Player.exe"))) directory = parent;
        return Path.Combine(directory.FullName, "data");
    }

    private static string? LegacyRoot(string? local)
    {
        if (string.IsNullOrEmpty(local) || !Path.IsPathFullyQualified(local)) local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.IsPathFullyQualified(local) ? Path.GetFullPath(Path.Combine(local, "LiveMakerPlayer")) : null;
    }

    internal static PlayerDataDirectory Open(string preferred, string? legacy)
    {
        try
        {
            if (!Directory.Exists(preferred) && Directory.Exists(legacy)) return Migrate(preferred, legacy);
            CheckWritable(preferred);
            return new(preferred);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && legacy is not null)
        {
            CheckWritable(legacy);
            return new(legacy, fallback: true);
        }
    }

    private static void CheckWritable(string directory)
    {
        Directory.CreateDirectory(directory);
        using var probe = new FileStream(Path.Combine(directory, Path.GetRandomFileName()), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    private static PlayerDataDirectory Migrate(string preferred, string legacy)
    {
        // Publish a complete pass in one rename. Another process can win the rename; neither
        // process ever overlays files on a directory a player or an earlier run already owns.
        string staging = preferred + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(staging);
        try
        {
            var copy = new LegacyDataCopy(legacy, staging);
            copy.Run();
            try { Directory.Move(staging, preferred); }
            catch (IOException) when (Directory.Exists(preferred)) { CheckWritable(preferred); return new(preferred); }
            return new(preferred, copiedFrom: legacy, skipped: copy.Skipped);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
    }
}

public sealed class PlayerDataDirectory
{
    public string Root { get; }
    internal string? CopiedFrom { get; }
    internal bool Fallback { get; }
    internal int Skipped { get; }
    private int reported;

    internal PlayerDataDirectory(string root, string? copiedFrom = null, bool fallback = false, int skipped = 0) =>
        (Root, CopiedFrom, Fallback, Skipped) = (root, copiedFrom, fallback, skipped);

    public void ReportOnce(bool chinese, Action<string> info, Action<string> warn)
    {
        if (Interlocked.Exchange(ref reported, 1) != 0) return;
        if (Fallback) warn(chinese ? $"播放器目录不可写，改用 {Root}。" : $"The Player folder is not writable; using {Root}.");
        if (CopiedFrom is null) return;
        info(chinese ? $"已从 {CopiedFrom} 复制存档和设置。" : $"Copied saves and settings from {CopiedFrom}.");
        if (Skipped != 0)
        {
            string count = Skipped.ToString(CultureInfo.InvariantCulture);
            warn(chinese ? $"有 {count} 个文件无法复制，已跳过。" : $"Skipped {count} file(s) that could not be copied.");
        }
    }
}
