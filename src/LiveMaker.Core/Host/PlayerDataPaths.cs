using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Host;

/// <summary>Per-user storage shared by the Windows Player and its command-line tools.</summary>
public static class PlayerDataPaths
{
    public static string Root
    {
        get
        {
            string local = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "";
            if (!Path.IsPathFullyQualified(local)) local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!Path.IsPathFullyQualified(local)) throw new IOException("Cannot locate local application data.");
            return Path.Combine(local, "LiveMakerPlayer");
        }
    }

    public static string SaveDirectory(string game) => VmSaveStore.DefaultDirectory(Path.TrimEndingDirectorySeparator(game), Root);
}
