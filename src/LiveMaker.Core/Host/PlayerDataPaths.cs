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
                    string? fallback = UserFallbackRoot(key.Local);
                    // A signed app bundle is replaced as a whole on update, so macOS uses Application Support.
                    bool cli = AppDomain.CurrentDomain.FriendlyName.Equals("lmplayer", StringComparison.OrdinalIgnoreCase);
                    string preferred = OperatingSystem.IsMacOS() && string.IsNullOrEmpty(key.Data) && fallback is not null
                        ? fallback : PreferredRoot(AppContext.BaseDirectory, cli, key.Data);
                    current = Open(preferred, fallback);
                    environment = key;
                }
                return current;
            }
        }
    }

    public static string SaveDirectory(string game) => VmSaveStore.DefaultDirectory(Path.TrimEndingDirectorySeparator(game), Root);

    internal static string PreferredRoot(string appDirectory, bool cli, string? data)
    {
        // This overload of GetFullPath requires a fully qualified base, independent of the working directory.
        if (!string.IsNullOrEmpty(data)) return Path.TrimEndingDirectorySeparator(Path.GetFullPath(".", data));
        var directory = new DirectoryInfo(Path.TrimEndingDirectorySeparator(appDirectory));
        if (cli && directory.Name.Equals("tools", StringComparison.OrdinalIgnoreCase) && directory.Parent is { } parent &&
            File.Exists(Path.Combine(parent.FullName, "LiveMaker.Player.exe"))) directory = parent;
        return Path.Combine(directory.FullName, "data");
    }

    private static string? UserFallbackRoot(string? local)
    {
        if (string.IsNullOrEmpty(local) || !Path.IsPathFullyQualified(local)) local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.IsPathFullyQualified(local) ? Path.GetFullPath(Path.Combine(local, "LiveMakerPlayer")) : null;
    }

    internal static PlayerDataDirectory Open(string preferred, string? fallback)
    {
        try
        {
            CheckWritable(preferred);
            return new(preferred);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && fallback is not null)
        {
            CheckWritable(fallback);
            return new(fallback, fallback: true);
        }
    }

    private static void CheckWritable(string directory)
    {
        Directory.CreateDirectory(directory);
        using var probe = new FileStream(Path.Combine(directory, Path.GetRandomFileName()), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }
}

public sealed class PlayerDataDirectory
{
    public string Root { get; }
    internal bool Fallback { get; }
    private int reported;

    internal PlayerDataDirectory(string root, bool fallback = false) => (Root, Fallback) = (root, fallback);

    public void ReportOnce(bool chinese, Action<string> warn)
    {
        if (!Fallback || Interlocked.Exchange(ref reported, 1) != 0) return;
        warn(chinese ? $"播放器目录不可写，改用 {Root}。" : $"The Player folder is not writable; using {Root}.");
    }
}
