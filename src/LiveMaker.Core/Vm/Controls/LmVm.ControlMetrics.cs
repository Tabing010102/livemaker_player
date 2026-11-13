using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    public (int Width, int Height) GetControlSize(SceneObject item)
    {
        int N(PropertyType p) => item.Get(p).AsInt();
        if (item.Kind == SceneObjectKind.Menu)
        {
            int rows = N(PropertyType.PR_ROWCOUNT), width = 0, height = 0;
            var visible = item.MenuItems.Where(m => m.Visible).ToArray();
            foreach (var option in visible)
            {
                var metrics = TextMeasurer.Measure(new(option.Name, item.Get(PropertyType.PR_FONTNAME).AsString(), N(PropertyType.PR_FONTHEIGHT), int.MaxValue, 0));
                width = Math.Max(width, metrics.CaretX); height = Math.Max(height, metrics.LineHeight);
            }
            var check = ControlImageSize(item.Get(PropertyType.PR_CHECKSOURCE).AsString());
            int scroll = rows > 0 && rows < visible.Length ? Math.Max(12, ControlImageSize(item.Get(PropertyType.PR_SCROLLSOURCE).AsString()).Width / 7) : 0;
            return (N(PropertyType.PR_WIDTH) > 0 ? N(PropertyType.PR_WIDTH) : width + Math.Max(0, N(PropertyType.PR_MARGINX)) * 2 + check.Width / 2 + scroll,
                N(PropertyType.PR_HEIGHT) > 0 ? N(PropertyType.PR_HEIGHT) : (height + Math.Max(0, N(PropertyType.PR_LINESPACE))) * (rows > 0 ? Math.Min(rows, visible.Length) : visible.Length) + Math.Max(0, N(PropertyType.PR_MARGINY)) * 2);
        }
        bool vertical = N(PropertyType.PR_ORIENTATION) == 1;
        var bar = ControlImageSize(item.Get(PropertyType.PR_SOURCE).AsString());
        var thumb = ControlImageSize(item.Get(PropertyType.PR_THUMBSOURCE).AsString());
        var button = ControlImageSize(item.Get(PropertyType.PR_BUTTONSOURCE).AsString());
        bar.Width /= 2; thumb.Width /= 3; button.Width /= 6;
        int axis = item.Properties.ContainsKey(PropertyType.PR_BARSIZE) ? Math.Max(0, N(PropertyType.PR_BARSIZE)) : Math.Max(0, vertical ? bar.Height : bar.Width);
        if (!item.Properties.ContainsKey(PropertyType.PR_BARSIZE) && axis == 0) axis = 100;
        int cross = Math.Max(vertical ? bar.Width : bar.Height, Math.Max(vertical ? thumb.Width : thumb.Height, vertical ? button.Width : button.Height));
        axis += 2 * (vertical ? button.Height : button.Width);
        return vertical ? (Math.Max(12, cross), axis) : (axis, Math.Max(12, cross));
    }
    private (int Width, int Height) ControlImageSize(string source)
    {
        if (source.Length == 0 || Files?.Exists(source) != true) return (0, 0);
        if (!imageSizes.TryGetValue(source, out var size))
        {
            var bytes = Files.ReadAllBytes(source);
            if (bytes.AsSpan().StartsWith("Gale"u8))
            {
                var gal = GalDecoder.Decode(bytes, Expressions.Encoding.GameEncoding); size = (gal.Width, gal.Height, gal.Frames.Count);
                controlFrameDurations[source] = gal.Frames.Select(f => Math.Max(1, f.DelayMilliseconds)).ToArray();
            }
            else if (bytes.AsSpan().StartsWith("Live"u8)) return (0, 0);
            else { var image = StandardImageCodec.Decode(bytes); size = (image.Width, image.Height, 1); }
            imageSizes[source] = size;
        }
        return (size.Width, size.Height);
    }
}
