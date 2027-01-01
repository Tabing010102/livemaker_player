using System.IO.Enumeration;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Localization;

namespace LiveMaker.Player.Overlay;

// Capture paths on the game thread. Workers never consult the mutable mount or source registries.
internal sealed record LocalizationRoots(string? Language, string[] Packs)
{
    internal static LocalizationRoots Capture(GameFileSystem files) => new(
        files.Language is { } language ? files.LanguageDirectory(language) : null,
        files.AssetPacks.Select(pack => pack.Directory).ToArray());

    internal readonly record struct Digest(long Count, ulong Sum, ulong Xor)
    {
        internal static Digest Missing => new(-1, 0, 0);
    }

    private static readonly EnumerationOptions Options = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    internal Digest Signature(CancellationToken cancellation = default)
    {
        long count = 0;
        ulong sum = 0, xor = 0;
        if (Language is not null)
        {
            if (!Directory.Exists(Language)) return Digest.Missing;
            Add(Language);
        }
        foreach (string pack in Packs) if (Directory.Exists(pack)) Add(pack);
        return new(count, sum, xor);

        void Add(string root)
        {
            var entries = new FileSystemEnumerable<ulong>(root, static (ref FileSystemEntry entry) =>
            {
                // Hash both parts of the full path without materializing a string for each file.
                int parent = string.GetHashCode(entry.Directory, StringComparison.Ordinal);
                int name = string.GetHashCode(entry.FileName, StringComparison.Ordinal);
                long length = entry.Length, ticks = entry.LastWriteTimeUtc.Ticks;
                uint high = (uint)HashCode.Combine(parent, name, length, ticks);
                uint low = (uint)HashCode.Combine(ticks, length, name, parent);
                return ((ulong)high << 32) | low;
            }, Options)
            {
                ShouldIncludePredicate = static (ref FileSystemEntry entry) => !entry.IsDirectory &&
                    !entry.FileName.EndsWith("-report.json", StringComparison.OrdinalIgnoreCase)
            };
            foreach (ulong hash in entries)
            {
                cancellation.ThrowIfCancellationRequested();
                count++; sum = unchecked(sum + hash); xor ^= hash;
            }
        }
    }
}

/// <summary>One subscription per set of mounts. Callbacks signal changes; only Update consumes results.</summary>
internal sealed class LocalizationWatch : IDisposable
{
    internal sealed record Scan(LocalizationRoots.Digest Signature, IReadOnlyList<AvailableLanguage> Previous,
        AvailableLanguage[] Languages, string? Error = null);

    private const int DebounceMs = 200;
    private readonly LocalizationRoots roots;
    private readonly List<FileSystemWatcher> watchers = [];
    private readonly CancellationTokenSource stop = new();
    private int changes, failed, observed, scanning;
    private long due;
    private int interval;
    private Task<Scan>? pending;

    internal int WatcherCount => watchers.Count;

    internal LocalizationWatch(LocalizationRoots roots, bool verify)
    {
        this.roots = roots;
        Subscribe();
        due = Environment.TickCount64 + (verify ? DebounceMs : interval);
    }

    private void Subscribe()
    {
        interval = 10_000;
        if (roots.Language is { } directory) Add(directory);
        foreach (string pack in roots.Packs) Add(pack);
    }

    private void Add(string path)
    {
        if (!Directory.Exists(path)) { interval = 1000; return; }
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new(path)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size
            };
            watcher.Changed += Changed; watcher.Created += Changed; watcher.Deleted += Changed; watcher.Renamed += Changed;
            watcher.Error += WatchError;
            watcher.EnableRaisingEvents = true;
            watchers.Add(watcher);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            watcher?.Dispose();
            interval = 1000; // Missing or unwatchable mounts still get background checks.
        }
    }

    private void Changed(object sender, FileSystemEventArgs args) => Interlocked.Increment(ref changes);
    private void WatchError(object sender, ErrorEventArgs args)
    {
        Interlocked.Exchange(ref failed, 1);
        Interlocked.Increment(ref changes);
    }

    internal Scan? Poll(IReadOnlyList<AvailableLanguage> languages)
    {
        if (roots.Language is null && roots.Packs.Length == 0 && languages.Count == 0) return null;
        // Use wall time even during pause or accelerated playback. A later event supersedes
        // an in-flight scan (e.g. an editor still writing a temporary file before renaming it).
        long now = Environment.TickCount64;
        int revision = Volatile.Read(ref changes);
        if (revision != observed) { observed = revision; due = now + DebounceMs; }
        if (pending is not null)
        {
            if (!pending.IsCompleted) return null;
            var completed = pending; pending = null;
            var result = completed.GetAwaiter().GetResult();
            if (scanning != Volatile.Read(ref changes)) return null;
            return result;
        }
        if (now < due) return null;
        if (Interlocked.Exchange(ref failed, 0) != 0) { Unsubscribe(); Subscribe(); }
        scanning = revision;
        due = now + interval;
        pending = ScanAsync(roots, languages, stop.Token);
        return null;
    }

    private static Task<Scan> ScanAsync(LocalizationRoots roots, IReadOnlyList<AvailableLanguage> languages, CancellationToken token) =>
        Task.Run(() =>
        {
            try
            {
                var digest = roots.Signature(token);
                token.ThrowIfCancellationRequested();
                var updated = languages.Select(l => l with { Missing = !TranslationSources.IsPackage(l.Directory) }).ToArray();
                return new Scan(digest, languages, updated);
            }
            catch (Exception e) when (TranslationSources.IsSourceError(e)) { return new Scan(default, languages, [], e.Message); }
        }, token);

    private void Unsubscribe()
    {
        foreach (var watcher in watchers) watcher.Dispose();
        watchers.Clear();
    }

    public void Dispose()
    {
        stop.Cancel(); stop.Dispose();
        Unsubscribe();
    }
}
