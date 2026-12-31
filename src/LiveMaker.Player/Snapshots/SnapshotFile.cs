using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Media.Audio;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Input;
using LiveMaker.Player.Presentation;

namespace LiveMaker.Player.Snapshots;

internal sealed record SnapshotLocale(string? Language, string? Font, int Scale);
internal sealed record SnapshotIdentity(string Player, string Game, string Resources, SnapshotLocale Locale, string[] SelectedFiles);
internal sealed record SnapshotMetadata(DateTimeOffset Saved, string Text, RgbaImage Preview, SnapshotIdentity Identity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AutoKind = null)
{
    internal const int NoteLimit = 200;

    internal static string NormalizeNote(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        Span<char> result = stackalloc char[NoteLimit];
        int length = 0;
        bool folding = false;
        foreach (char c in value.AsSpan().Trim())
        {
            bool separator = c is '\r' or '\n' or '\t';
            if (separator && folding) continue;
            folding = separator;
            result[length++] = separator ? ' ' : c;
            if (length == NoteLimit) break;
        }
        // The two native edits count UTF-16 units. Never leave half a surrogate pair at the limit.
        if (length > 0 && char.IsHighSurrogate(result[length - 1])) length--;
        return result[..length].TrimEnd().ToString();
    }

    internal SnapshotMetadata WithNote(string? value) => this with { Note = NormalizeNote(value) is { Length: > 0 } text ? text : null };
}
internal sealed record SnapshotBlock(string Name, int Schema, int Size, int Packed, string Hash, string PackedHash);
internal sealed record SnapshotHeader(SnapshotMetadata Metadata, SnapshotBlock[] Blocks);
internal sealed record TransitionInfo(TransitionSettings Settings, long Start, long Duration, int MaskWidth, int MaskHeight);
internal sealed record SessionData(SessionRuntime Vm, MixerSession Audio, PointerState Pointer, PlaybackTime Clock, SessionLock[] Locks,
    int Width, int Height, TransitionInfo? Transition, bool FlipRegistered, bool HistoricalDisplay, Dictionary<string, string> ScriptSources, Dictionary<string, bool> Ime);
internal sealed record FrozenSession(FrozenVm Vm, MixerSession Audio, PointerState Pointer, PlaybackTime Clock, SessionLock[] Locks,
    FrozenTransition? Transition, RgbaImage Screen, string Text, DateTimeOffset Saved, bool FlipRegistered, bool HistoricalDisplay,
    Dictionary<string, string> ScriptSources, Dictionary<string, bool> Ime)
{
    // The save worker samples the detached game pixels; only the GPU readback needs the game thread.
    internal RgbaImage Thumbnail()
    {
        float scale = Math.Min(1, 160f / Math.Max(Screen.Width, Screen.Height));
        int width = Math.Max(1, (int)(Screen.Width * scale)), height = Math.Max(1, (int)(Screen.Height * scale));
        if (width == Screen.Width && height == Screen.Height) return Screen;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int row = y * Screen.Height / height * Screen.Width;
            for (int x = 0; x < width; x++)
                Screen.Pixels.AsSpan(4 * (row + x * Screen.Width / width), 4).CopyTo(pixels.AsSpan(4 * (y * width + x)));
        }
        return new(width, height, pixels);
    }

    internal Dictionary<string, byte[]> Encode()
    {
        var (native, extra) = Vm.Encode();
        var blocks = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["slot"] = native, ["supplement"] = extra };
        TransitionInfo? info = null;
        if (Transition is { } t)
        {
            var mask = t.Settings.Mask;
            info = new(t.Settings with { Mask = null }, t.StartTicks, t.DurationTicks, mask?.Width ?? 0, mask?.Height ?? 0);
            blocks.Add("from", t.From.Pixels);
            if (mask is not null) blocks.Add("mask", mask.Pixels);
            if (t.BlurredFrom is { } a && t.BlurredTo is { } b) { blocks.Add("blur-from", a.Pixels); blocks.Add("blur-to", b.Pixels); }
        }
        if (HistoricalDisplay) blocks.Add("display", Screen.Pixels);
        blocks.Add("runtime", JsonSerializer.SerializeToUtf8Bytes(new SessionData(Vm.Runtime, Audio, Pointer, Clock, Locks, Screen.Width, Screen.Height, info, FlipRegistered, HistoricalDisplay, ScriptSources, Ime), SnapshotJson.Default.SessionData));
        foreach (var (name, data) in Vm.Memory) blocks.Add("mem/" + name, data);
        return blocks;
    }
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, Converters = [typeof(SessionStringConverter)])]
[JsonSerializable(typeof(SessionData))]
[JsonSerializable(typeof(SnapshotHeader))]
internal sealed partial class SnapshotJson : JsonSerializerContext;

internal sealed class SnapshotVersionException : Exception;

// Small trailer-addressed manifest: listings can read metadata and verify compressed bytes
// without opening a VM or inflating a framebuffer. No entry is extracted to a pathname.
internal static class SnapshotFile
{
    private static ReadOnlySpan<byte> Magic => "LMSNAP\r\n"u8;
    private const int Version = 1, Prefix = 8 + 4 + 8 + 32, MaxHeader = 2 << 20, MaxBlock = 256 << 20, MaxTotal = 512 << 20;
    internal static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    internal static void Write(string temporary, SnapshotMetadata metadata, Dictionary<string, byte[]> data)
    {
        using var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        file.Position = Prefix;
        var blocks = new List<SnapshotBlock>();
        foreach (var (name, bytes) in data)
        {
            if (bytes.Length > MaxBlock) throw new InvalidDataException("Snapshot block too large.");
            using var packed = new MemoryStream();
            using (var deflate = new DeflateStream(packed, CompressionLevel.Fastest, true)) deflate.Write(bytes);
            var compressed = packed.GetBuffer().AsSpan(0, checked((int)packed.Length));
            blocks.Add(new(name, 1, bytes.Length, compressed.Length, Hash(bytes), Hash(compressed))); file.Write(compressed);
        }
        Finish(file, new(metadata.WithNote(metadata.Note), blocks.ToArray()));
    }

    private static void Finish(FileStream file, SnapshotHeader header)
    {
        var offset = file.Position;
        var trailer = JsonSerializer.SerializeToUtf8Bytes(header, SnapshotJson.Default.SnapshotHeader);
        file.Write(trailer); file.Position = 0;
        using var writer = new BinaryWriter(file, System.Text.Encoding.UTF8, true);
        writer.Write(Magic); writer.Write(Version); writer.Write(offset); writer.Write(SHA256.HashData(trailer)); file.Flush(true);
        file.Position = 0; Read(file, inflate: false);
    }

    internal static void RewriteMetadata(string path, Func<SnapshotMetadata, SnapshotMetadata> update)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var source = File.OpenRead(path))
            {
                var header = ReadHeader(source);
                VerifyPacked(source, header);
                long remaining = source.Position - Prefix;
                source.Position = Prefix;
                // Only the note is editable. Keep the original capture, identity and automatic slot.
                var metadata = header.Metadata.WithNote(update(header.Metadata).Note);
                using var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                target.Position = Prefix;
                byte[] buffer = new byte[64 * 1024];
                while (remaining > 0)
                {
                    var chunk = buffer.AsSpan(0, (int)Math.Min(remaining, buffer.Length));
                    source.ReadExactly(chunk); target.Write(chunk); remaining -= chunk.Length;
                }
                Finish(target, header with { Metadata = metadata });
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static SnapshotHeader ReadHeader(Stream file)
    {
        using var reader = new BinaryReader(file, System.Text.Encoding.UTF8, true);
        if (!reader.ReadBytes(8).AsSpan().SequenceEqual(Magic)) throw new InvalidDataException("Invalid snapshot signature.");
        if (reader.ReadInt32() != Version) throw new SnapshotVersionException();
        long offset = reader.ReadInt64(); var hash = reader.ReadBytes(32);
        if (offset < Prefix || offset > file.Length || file.Length - offset is <= 0 or > MaxHeader || offset - Prefix > MaxTotal) throw new InvalidDataException("Invalid manifest length.");
        file.Position = offset; var trailer = reader.ReadBytes(checked((int)(file.Length - offset)));
        if (!hash.AsSpan().SequenceEqual(SHA256.HashData(trailer))) throw new InvalidDataException("Invalid manifest digest.");
        var header = JsonSerializer.Deserialize(trailer, SnapshotJson.Default.SnapshotHeader);
        if (header?.Metadata is not { Text: not null, Preview: { Width: <= 160, Height: <= 160 }, Identity.Locale.Scale: >= 50 and <= 200 } ||
            header.Blocks is not { Length: >= 3 and <= 8192 }) throw new InvalidDataException("Invalid snapshot manifest.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase); long total = 0, packedSize = Prefix;
        foreach (var b in header.Blocks)
        {
            if (b.Name is not ("slot" or "supplement" or "runtime" or "from" or "display" or "blur-from" or "blur-to" or "mask") && !b.Name.StartsWith("mem/", StringComparison.Ordinal) ||
                !names.Add(b.Name) || b.Schema != 1 || b.Size is < 0 or > MaxBlock || b.Packed is <= 0 or > MaxBlock ||
                (total += b.Size) > MaxTotal || (packedSize += b.Packed) > offset) throw new InvalidDataException("Invalid snapshot block extent.");
        }
        if (packedSize != offset || !names.IsSupersetOf(["runtime", "slot", "supplement"])) throw new InvalidDataException("Incomplete snapshot.");
        file.Position = Prefix;
        return header.Metadata.Note is null ? header : header with { Metadata = header.Metadata.WithNote(header.Metadata.Note) };
    }

    // Listings and note changes need only the stored bytes, even for very large transition frames.
    private static void VerifyPacked(Stream file, SnapshotHeader header)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[64 * 1024];
        foreach (var block in header.Blocks)
        {
            for (int left = block.Packed; left > 0;)
            {
                var chunk = buffer.AsSpan(0, Math.Min(left, buffer.Length));
                file.ReadExactly(chunk); hash.AppendData(chunk); left -= chunk.Length;
            }
            if (Convert.ToHexStringLower(hash.GetHashAndReset()) != block.PackedHash) throw new InvalidDataException("Damaged compressed block.");
        }
    }

    internal static (SnapshotMetadata Metadata, Dictionary<string, byte[]> Blocks) Read(Stream file, bool inflate)
    {
        var header = ReadHeader(file);
        var data = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (!inflate) { VerifyPacked(file, header); return (header.Metadata, data); }
        using var reader = new BinaryReader(file, System.Text.Encoding.UTF8, true);
        foreach (var b in header.Blocks)
        {
            var packed = reader.ReadBytes(b.Packed);
            if (Hash(packed) != b.PackedHash) throw new InvalidDataException("Damaged compressed block.");
            var bytes = new byte[b.Size];
            using var zip = new DeflateStream(new MemoryStream(packed, writable: false), CompressionMode.Decompress);
            zip.ReadExactly(bytes);
            if (zip.ReadByte() != -1 || Hash(bytes) != b.Hash) throw new InvalidDataException("Damaged snapshot block.");
            data.Add(b.Name, bytes);
        }
        return (header.Metadata, data);
    }

    internal static FrozenTransition? Transition(SessionData state, Dictionary<string, byte[]> blocks)
    {
        if (state.Transition is not { } t) return null;
        if (t.Duration <= 0 || !Enum.IsDefined(t.Settings.Effect) || t.Settings.Mask is not null) throw new InvalidDataException("Invalid transition.");
        RgbaImage Surface(string name) => new(state.Width, state.Height, blocks[name]);
        return new(t.Settings with { Mask = t.MaskWidth == 0 ? null : new(t.MaskWidth, t.MaskHeight, blocks["mask"]) }, t.Start, t.Duration,
            Surface("from"), blocks.ContainsKey("blur-from") ? Surface("blur-from") : null, blocks.ContainsKey("blur-to") ? Surface("blur-to") : null);
    }
}
