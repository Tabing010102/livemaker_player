namespace LiveMaker.Core.Archive;

/// <summary>Host-independent game paths; comparison uses StringComparer.OrdinalIgnoreCase.</summary>
public static class GamePath
{
    public static string Normalize(string path) => LogicalSpelling(NormalizeSegments(path));

    internal static string LogicalSpelling(string path) => OperatingSystem.IsMacOS() && !System.Text.Ascii.IsValid(path) ? path.Normalize() : path;

    private static string NormalizeSegments(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        path = path.Replace('/', '\\');
        if (path.StartsWith('\\') || path.Contains(':', StringComparison.Ordinal) || path.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("A game path must be relative and contain no colon or NUL.", nameof(path));
        }
        var parts = new List<string>();
        foreach (var part in path.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
            {
                continue;
            }
            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    throw new ArgumentException("Game path escapes its root.", nameof(path));
                }
                parts.RemoveAt(parts.Count - 1);
            }
            else
            {
                parts.Add(part);
            }
        }
        return string.Join('\\', parts);
    }

    public static GameReference ParseReference(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var prefix = "";
        if (reference.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || reference.StartsWith("save:", StringComparison.OrdinalIgnoreCase))
        {
            var colon = reference.IndexOf(':', StringComparison.Ordinal);
            prefix = reference[..(colon + 1)].ToLowerInvariant();
            reference = reference[(colon + 1)..];
        }
        if (reference.Length >= 3 && char.IsAsciiLetter(reference[0]) && reference[1] == ':' && reference[2] is '/' or '\\')
        {
            throw new ArgumentException("A game reference cannot contain an absolute drive path.", nameof(reference));
        }
        var labelIndex = reference.IndexOf(':', StringComparison.Ordinal);
        var label = labelIndex < 0 ? null : reference[(labelIndex + 1)..];
        var path = Normalize(labelIndex < 0 ? reference : reference[..labelIndex]);
        if (path.EndsWith(".lsc", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^4] + ".lsb";
        }
        return new GameReference(prefix + path, label);
    }

    public static string GetContainedPath(string directory, string relativePath)
    {
        var root = Path.GetFullPath(directory);
        // Preserve the spelling of physical entries, including when checking links on an external volume.
        var normalized = NormalizeSegments(relativePath);
        if (normalized.Length == 0)
        {
            throw new ArgumentException("A file path cannot be empty.", nameof(relativePath));
        }
        var full = Path.GetFullPath(Path.Combine(root, normalized.Replace('\\', Path.DirectorySeparatorChar)));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, comparison))
        {
            throw new ArgumentException("Game path escapes its root.", nameof(relativePath));
        }
        // Reject existing links instead of allowing writes/reads outside the mounted root.
        var current = root;
        foreach (var part in normalized.Split('\\').Prepend(""))
        {
            current = Path.Combine(current, part);
            CheckExistingLink(current);
        }
        return full;
    }
    internal static void CheckExistingLink(string path)
    {
        if (File.Exists(path) || Directory.Exists(path)) CheckLink(path, (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0);
    }
    internal static void CheckLink(string path, bool isLink)
    {
        if (isLink) throw new IOException($"Game paths cannot traverse symbolic links: {path}");
    }
}

public sealed record GameReference(string Path, string? Label);
