using System.Globalization;
using LiveMaker.Core.Archive;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private readonly Dictionary<string, ScriptLocation?> resourceOrigins = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> restoredMemorySources = new(StringComparer.OrdinalIgnoreCase);

    public void RecordResourceRequest(string source, ScriptLocation? origin)
    {
        if (source.Length == 0) return;
        resourceOrigins[source] = origin;
        var path = GamePath.ParseReference(source).Path;
        // Load callbacks also recreate transient images which were not themselves in the slot.
        // mem: files survive an in-process load but are deliberately absent after a restart.
        if (path.StartsWith("mem:", StringComparison.OrdinalIgnoreCase) && frames.Any(f => f.IsAfterLoad)) restoredMemorySources.Add(path);
        else restoredMemorySources.Remove(path);
    }

    public void ReportMissingResource(string source)
    {
        var path = GamePath.ParseReference(source).Path;
        var origin = resourceOrigins.GetValueOrDefault(source) ?? Location;
        string? kind = null;
        const string thumbnail = "save:__savescr";
        if (Saves is not null && path.StartsWith(thumbnail, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".gal", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(path.AsSpan(thumbnail.Length, path.Length - thumbnail.Length - 4), NumberStyles.None, CultureInfo.InvariantCulture, out int slot)
            && Saves.Find(VmSaveStore.SlotKey(slot)) is null)
            kind = "empty-save-thumbnail";
        else if (restoredMemorySources.Contains(path)) kind = "restored-transient-missing";
        if (kind is null) { Diagnostics.Missing(Now, "resource", source, origin); return; }
        if (Diagnostics.ResourceNotices.Any(n => n.Kind == kind && n.Source.Equals(source, StringComparison.OrdinalIgnoreCase))) return;
        Diagnostics.ResourceNotices.Add(new(kind, source, Now, origin));
        Diagnostics.Emit(new(Now, "resource:" + kind, source, origin));
    }

    private static void ResetMissingImage(SceneObject item)
    {
        item.Set(Formats.Lsb.PropertyType.PR_INDEX, 0);
        item.Set(Formats.Lsb.PropertyType.PR_COUNT, 1);
        item.Set(Formats.Lsb.PropertyType.PR_ORIGWIDTH, 8); item.Set(Formats.Lsb.PropertyType.PR_ORIGHEIGHT, 8);
        item.Set(Formats.Lsb.PropertyType.PR_WIDTH, 8); item.Set(Formats.Lsb.PropertyType.PR_HEIGHT, 8);
    }
}
