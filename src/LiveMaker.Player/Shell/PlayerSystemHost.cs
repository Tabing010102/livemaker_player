using System.ComponentModel;
using System.Diagnostics;
using System.IO.Enumeration;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Host;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player;

/// <summary>Window host for script interactions. Exports are confined to the player's save directory.</summary>
public sealed class PlayerSystemHost(GameFileSystem files, string outputDirectory, LmEncoding encoding,
    PlayerWindow? window = null, IScreenCapture? capture = null, bool interactive = false) : ISystemHost
{
    public IReadOnlyList<DisplayMode> DisplayModes { get; } = [new(window?.LogicalWidth ?? 800, window?.LogicalHeight ?? 600)];
    public string GetSaveCaption(int slot) => "";
    private volatile bool dialogOpen;
    internal bool DialogOpen => dialogOpen;
    private T Modal<T>(Func<T> show) { dialogOpen = true; try { return show(); } finally { dialogOpen = false; } }
    public bool Alert(string message) => interactive && Modal(() => OperatingSystem.IsMacOS() ? MacDialogs.Alert(message) :
        OperatingSystem.IsWindows() && NativeSystemDialogs.Message(window?.Handle ?? 0, message));
    public bool OpenUrl(string url)
    {
        if (!interactive || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "mailto")) return false;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); return true; }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { return false; }
    }
    public string? SelectPath(PathDialogKind kind, string initialPath, string filter)
    {
        if (!interactive) return null;
        var selected = Modal(() => OperatingSystem.IsMacOS() ? MacDialogs.Select(kind, initialPath, filter, outputDirectory) :
            OperatingSystem.IsWindows() ? NativeSystemDialogs.Select(window?.Handle ?? 0, kind, initialPath, filter, outputDirectory) : null);
        if (selected is null) return null;
        if (kind == PathDialogKind.OpenFile) return files.MountSelectedFile(selected);
        return selected;
    }
    public bool GetImeOpened(string component) => interactive && window?.GetImeOpened(component) == true;
    public bool SetImeOpened(string component, bool opened) => interactive && window?.SetImeOpened(component, opened) == true;

    public bool CopyFile(GameFileSystem sourceFiles, string source, string destination)
    {
        try
        {
            if (!sourceFiles.Exists(source)) return false;
            var data = sourceFiles.ReadAllBytes(source);
            if (destination.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || destination.StartsWith("save:", StringComparison.OrdinalIgnoreCase))
                sourceFiles.WriteAllBytes(destination, data);
            else
            {
                var path = ExportPath(destination); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, data);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    public bool ExtractFile(IReadOnlyList<string> sources, bool confirmOverwrite, string destination)
    {
        try
        {
            if (destination.Length == 0) destination = SelectPath(PathDialogKind.Directory, outputDirectory, "") ?? "";
            if (destination.Length == 0) return false;
            var sourcePaths = new List<string>();
            foreach (var source in sources)
            {
                if (source.IndexOfAny(['*', '?']) < 0) { if (files.Exists(source)) sourcePaths.Add(source); continue; }
                var pattern = GamePath.Normalize(source);
                var slash = pattern.LastIndexOf('\\'); var folder = slash < 0 ? "" : pattern[..(slash + 1)];
                sourcePaths.AddRange(files.EnumerateResourcePaths().Where(p => p.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                    && !p.AsSpan(folder.Length).Contains('\\') && FileSystemName.MatchesSimpleExpression(pattern.AsSpan(slash + 1), p.AsSpan(folder.Length), ignoreCase: true)));
            }
            var writes = sourcePaths.Distinct(StringComparer.OrdinalIgnoreCase).Select(source =>
            {
                var name = Path.GetFileName(source.Replace('\\', Path.DirectorySeparatorChar));
                var target = destination.TrimEnd('\\', '/') + "\\" + name;
                if (!target.StartsWith("save:", StringComparison.OrdinalIgnoreCase)) target = ExportPath(target);
                return (source, target);
            }).ToArray();
            if (writes.Length == 0) return false;
            foreach (var (source, target) in writes)
            {
                var saved = target.StartsWith("save:", StringComparison.OrdinalIgnoreCase);
                if (confirmOverwrite && (saved ? files.Exists(target) : File.Exists(target)) && !ConfirmOverwrite(target)) return false;
                var bytes = files.ReadAllBytes(source);
                if (saved) files.WriteAllBytes(target, bytes);
                else { Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.WriteAllBytes(target, bytes); }
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    private bool ConfirmOverwrite(string path) => interactive && Modal(() => OperatingSystem.IsMacOS()
        ? MacDialogs.Confirm("Overwrite " + path + "?", ConsoleLocale.Create())
        : OperatingSystem.IsWindows() && NativeSystemDialogs.ConfirmOverwrite(window?.Handle ?? 0, path));

    public bool SetWallPaper(string source, int placement)
    {
        if (!interactive || !OperatingSystem.IsWindows() || placement is < 0 or > 2) return false;
        try
        {
            RgbaImage? image;
            if (source.Length == 0) image = capture?.Capture(window?.LogicalWidth ?? 800, window?.LogicalHeight ?? 600, false);
            else
            {
                if (!files.Exists(source)) return false;
                var data = files.ReadAllBytes(source);
                image = data.AsSpan().StartsWith("Gale"u8) ? GalDecoder.Decode(data, encoding.GameEncoding).Frames[0].Composite : StandardImageCodec.Decode(data);
            }
            if (image is null) return false;
            var path = ExportPath("wallpaper.bmp"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = File.Create(path)) WriteBitmap(image, stream);
            return NativeSystemDialogs.SetWallpaper(path, placement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException) { return false; }
    }

    private string ExportPath(string destination)
    {
        // Absolute selections remain usable only inside the configured player-owned tree.
        var relative = Path.IsPathFullyQualified(destination) ? Path.GetRelativePath(outputDirectory, destination) : destination;
        return GamePath.GetContainedPath(outputDirectory, relative);
    }

    private static void WriteBitmap(RgbaImage image, Stream stream)
    {
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int length = checked(image.Width * image.Height * 4);
        writer.Write((ushort)0x4d42); writer.Write(54 + length); writer.Write(0); writer.Write(54);
        writer.Write(40); writer.Write(image.Width); writer.Write(-image.Height); writer.Write((ushort)1); writer.Write((ushort)32);
        writer.Write(0); writer.Write(length); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
        for (var i = 0; i < image.Pixels.Length; i += 4)
        { writer.Write(image.Pixels[i + 2]); writer.Write(image.Pixels[i + 1]); writer.Write(image.Pixels[i]); writer.Write((byte)0); }
    }
}
