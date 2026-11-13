using System.Globalization;
using System.Xml.Linq;

namespace LiveMaker.Core.Formats.Lpm;

public sealed class LpmDocument
{
    public int Version { get; internal set; }
    public int Width { get; internal set; }
    public int Height { get; internal set; }
    public string BackgroundFile { get; internal set; } = "";
    public IReadOnlyList<LpmButton> Buttons { get; internal set; } = [];
    public XDocument? Xml { get; internal set; }
    public ReadOnlyMemory<byte> OriginalBytes { get; internal set; }
}

public sealed class LpmButton
{
    public IReadOnlyDictionary<string, string> Fields { get; internal set; } = new Dictionary<string, string>();
    public int Left => Number("Left");
    public int Top => Number("Top");
    public int PreviewLeft => Number("PrevLeft");
    public int PreviewTop => Number("PrevTop");
    public int Group => Number("Group");
    public string Name => Get("Name");
    public string Source => Get("Path");
    public string HoverImage => Get("InImagePath");
    public string LeaveImage => Get("OutImagePath");
    public string SelectedImage => Get("SettleImagePath");
    public string DisabledImage => Get("DisImagePath");
    public string HoverPreview => Get("InPrevPath");
    public string LeavePreview => Get("OutPrevPath");
    public string SelectedPreview => Get("SettlePrevPath");
    public string Cursor => Get("CursorPath");
    public string Get(string field) => Fields.GetValueOrDefault(field, "");
    public int Number(string field, int fallback = 0) => Fields.TryGetValue(field, out string? value)
        ? int.Parse(value, CultureInfo.InvariantCulture) : fallback;
}
