using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Media.Diagnostics;

namespace LiveMaker.Media.Text;

/// <summary>A catalog identity, not an open file. Memory assets own one immutable, pinned snapshot.</summary>
internal sealed record FontAsset(string Path)
{
    internal byte[]? Buffer { get; private init; }
    internal static FontAsset Snapshot(ReadOnlySpan<byte> input)
    {
        var buffer = GC.AllocateUninitializedArray<byte>(input.Length, pinned: true); input.CopyTo(buffer);
        return new("") { Buffer = buffer };
    }
}

/// <summary>A render-thread pool: all styles, systems and TTC faces of a file lease the same view.</summary>
internal sealed class FontStorage
{
    private readonly Dictionary<FontAsset, FontView> views = [];

    internal FontLease Open(SystemFontFace face)
    {
        if (!views.TryGetValue(face.Asset, out var view)) views.Add(face.Asset, view = new(face.Asset));
        view.Readers++;
        try { return new(this, view, view.Face(face.Face.Index)); }
        catch { Release(view); throw; }
    }

    internal void Release(FontView view)
    {
        if (--view.Readers != 0) return;
        views.Remove(view.Asset); view.Dispose();
    }

    internal FontStorageStatistics Statistics(long managedBytes)
    {
        long mapped = 0; long? resident = 0; int files = 0;
        foreach (var view in views.Values)
            if (view.Asset.Buffer is null)
            {
                files++; mapped += view.Length;
                resident += OperatingSystem.IsWindows() ? view.ResidentBytes() : null;
            }
        return new(files, mapped, resident, managedBytes);
    }
}

internal sealed class FontLease(FontStorage owner, FontView view, TtcSplitter.FaceTables face) : IDisposable
{
    private FontStorage? pool = owner;
    internal FontView View { get; } = view;
    internal TtcSplitter.FaceTables Face { get; } = face;
    public void Dispose() { pool?.Release(View); pool = null; }
}

internal sealed unsafe class FontView : IDisposable
{
    internal FontAsset Asset { get; }
    internal int Readers { get; set; }
    internal int Length { get; }
    private readonly FileStream? file;
    private readonly MemoryMappedViewAccessor? view;
    private readonly Dictionary<int, TtcSplitter.FaceTables> faces = [];

    internal FontView(FontAsset asset)
    {
        Asset = asset;
        if (asset.Buffer is { } bytes) { Length = bytes.Length; return; }
        file = new(asset.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        try
        {
            if (file.Length is <= 0 or > int.MaxValue) throw new InvalidDataException("Invalid sfnt file length.");
            Length = (int)file.Length;
            using var mapping = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: true);
            view = mapping.CreateViewAccessor(0, Length, MemoryMappedFileAccess.Read);
        }
        catch { file.Dispose(); throw; }
    }

    // The sole accessor owner is this view. A source keeps its lease alive through every stb call;
    // the last render-thread release closes the accessor and its sharing lock. No outstanding
    // DangerousAddRef/GCHandle to leak if a consumer abandons a whole provider without disposal.
    internal byte* Pointer
    {
        get
        {
            if (Asset.Buffer is { } pinned) { fixed (byte* p = pinned) return p; }
            return (byte*)view!.SafeMemoryMappedViewHandle.DangerousGetHandle() + view.PointerOffset;
        }
    }
    internal ReadOnlySpan<byte> Bytes => new(Pointer, Length);
    internal TtcSplitter.FaceTables Face(int index) => faces.TryGetValue(index, out var face) ? face : faces[index] = TtcSplitter.ReadFace(Bytes, index);

    // Valid working-set pages, not the mapping's logical length or private commit. Querying does
    // not touch/fault in the font itself. Sample only on diagnostics requests.
    [SupportedOSPlatform("windows")]
    internal long? ResidentBytes()
    {
        const int batch = 256;
        int page = Environment.SystemPageSize; byte* start = Pointer;
        WorkingSetPage* pages = stackalloc WorkingSetPage[batch];
        long resident = 0;
        for (long offset = 0; offset < Length;)
        {
            int n = 0;
            for (; n < batch && offset < Length; n++, offset += page) pages[n] = new() { Address = (nint)(start + offset) };
            if (!K32QueryWorkingSetEx(-1, pages, (uint)(n * sizeof(WorkingSetPage)))) return null;
            for (int i = 0; i < n; i++) if ((pages[i].Flags & 1) != 0) resident += page;
        }
        GC.KeepAlive(this); return resident;
    }

    [StructLayout(LayoutKind.Sequential)] private struct WorkingSetPage { public nint Address; public nuint Flags; }
    [DllImport("kernel32", ExactSpelling = true)] private static extern bool K32QueryWorkingSetEx(nint process, WorkingSetPage* pages, uint bytes);
    public void Dispose() { view?.Dispose(); file?.Dispose(); }
}
