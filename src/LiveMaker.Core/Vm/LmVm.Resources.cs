namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private readonly Dictionary<string, ScriptLocation?> resourceOrigins = new(StringComparer.OrdinalIgnoreCase);

    public void RecordResourceRequest(string source, ScriptLocation? origin)
    {
        if (source.Length > 0) resourceOrigins[source] = origin;
    }

    public void ReportMissingResource(string source)
        => Diagnostics.Missing(Now, "resource", source, resourceOrigins.GetValueOrDefault(source) ?? Location);

    private static void ResetMissingImage(SceneObject item)
    {
        item.Set(Formats.Lsb.PropertyType.PR_INDEX, 0);
        item.Set(Formats.Lsb.PropertyType.PR_COUNT, 1);
        item.Set(Formats.Lsb.PropertyType.PR_ORIGWIDTH, 8); item.Set(Formats.Lsb.PropertyType.PR_ORIGHEIGHT, 8);
        item.Set(Formats.Lsb.PropertyType.PR_WIDTH, 8); item.Set(Formats.Lsb.PropertyType.PR_HEIGHT, 8);
    }
}
