namespace LiveMaker.Core.Host;

/// <summary>Copy the old Player's preferences and per-game save directories (without caches) into fresh staging.</summary>
internal sealed class LegacyDataCopy(string source, string staging)
{
    internal int Skipped { get; private set; }

    internal void Run()
    {
        CopyFile("settings.json");
        CopyFile("recent-games.json");
        VisitDirectory("saves", game =>
        {
            if (game is DirectoryInfo) CopyTree(Path.Combine("saves", game.Name), gameRoot: true);
        });
    }

    // Games also write their own files (backups, exports) beside save.dat. The font index and
    // decoded media under cache/ are rebuilt on demand; *.tmp are interrupted atomic writes.
    private void CopyTree(string directory, bool gameRoot = false) => VisitDirectory(directory, entry =>
    {
        string relative = Path.Combine(directory, entry.Name);
        if (entry is DirectoryInfo)
        {
            if (!(gameRoot && entry.Name.Equals("cache", StringComparison.OrdinalIgnoreCase))) CopyTree(relative);
        }
        else if (!entry.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) CopyFile(relative);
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
