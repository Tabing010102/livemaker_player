namespace LiveMaker.Core.Host;

/// <summary>Copy only the old Player's persistent settings, saves and screenshots into fresh staging.</summary>
internal sealed class LegacyDataCopy(string source, string staging)
{
    internal int Skipped { get; private set; }

    internal void Run()
    {
        CopyFile("settings.json");
        CopyFile("recent-games.json");
        VisitDirectory("saves", game =>
        {
            if (game is not DirectoryInfo) return;
            string relative = Path.Combine("saves", game.Name);
            CopyFile(Path.Combine(relative, "save.dat"));
            CopyFile(Path.Combine(relative, "player-settings.json"));
            CopyScreenshots(Path.Combine(relative, "screenshots"));
        });
    }

    private void CopyScreenshots(string directory) => VisitDirectory(directory, entry =>
    {
        string relative = Path.Combine(directory, entry.Name);
        if (entry is DirectoryInfo) CopyScreenshots(relative); else CopyFile(relative);
    });

    private void VisitDirectory(string relative, Action<FileSystemInfo> visit)
    {
        var directory = new DirectoryInfo(Path.Combine(source, relative));
        FileSystemInfo[] entries;
        try
        {
            if (File.GetAttributes(directory.FullName).HasFlag(FileAttributes.ReparsePoint)) { Skipped++; return; }
            entries = directory.GetFileSystemInfos();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Skipped++; return; }
        foreach (var entry in entries)
        {
            // The caller may have placed the installation/override underneath the old tree.
            if (entry.FullName.Equals(staging, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) continue;
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) { Skipped++; continue; }
            visit(entry);
        }
    }

    private void CopyFile(string relative)
    {
        string from = Path.Combine(source, relative), to = Path.Combine(staging, relative);
        try
        {
            if (File.GetAttributes(from).HasFlag(FileAttributes.ReparsePoint)) { Skipped++; return; }
            using var input = File.OpenRead(from);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { /* Optional in older installations. */ }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Skipped++;
            if (File.Exists(to)) File.Delete(to); // Never publish the prefix of an unreadable file.
        }
    }
}
