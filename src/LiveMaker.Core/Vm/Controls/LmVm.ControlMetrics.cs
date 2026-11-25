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
            int rows = N(PropertyType.PR_ROWCOUNT), width = 0, height = 0, visible = 0;
            int fixedWidth = N(PropertyType.PR_WIDTH), fixedHeight = N(PropertyType.PR_HEIGHT);
            foreach (var option in item.MenuItems)
            {
                if (!option.Visible) continue;
                visible++;
                if (fixedWidth > 0 && fixedHeight > 0) continue;
                var metrics = TextMeasurer.Measure(new(option.Name, item.Get(PropertyType.PR_FONTNAME).AsString(), N(PropertyType.PR_FONTHEIGHT), int.MaxValue, 0) { StyleOwner = item });
                width = Math.Max(width, metrics.CaretX); height = Math.Max(height, metrics.LineHeight);
            }
            var check = ControlImageSize(item.Get(PropertyType.PR_CHECKSOURCE).AsString());
            int scroll = rows > 0 && rows < visible ? Math.Max(12, ControlImageSize(item.Get(PropertyType.PR_SCROLLSOURCE).AsString()).Width / 7) : 0;
            var border = GetMenuInsets(item); int count = rows > 0 ? Math.Min(rows, visible) : visible;
            return (fixedWidth > 0 ? fixedWidth : width + Math.Max(0, N(PropertyType.PR_MARGINX)) * 2 + check.Width / 2 + scroll + border.Left + border.Right,
                fixedHeight > 0 ? fixedHeight : height * count + (int)MathF.Ceiling(Math.Max(0, TextMeasurer.LineSpace(item)) * Math.Max(0, count - 1)) + Math.Max(0, N(PropertyType.PR_MARGINY)) * 2 + border.Top + border.Bottom);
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
    public (int Left, int Top, int Right, int Bottom) GetMenuInsets(SceneObject item)
    {
        var sizes = Enumerable.Range((int)PropertyType.PR_BORDERSOURCETL, 9).Select(i => ControlImageSize(item.Get((PropertyType)i).AsString())).ToArray();
        return (Math.Max(sizes[0].Width, Math.Max(sizes[3].Width, sizes[6].Width)),
            Math.Max(sizes[0].Height, Math.Max(sizes[1].Height, sizes[2].Height)),
            Math.Max(sizes[2].Width, Math.Max(sizes[5].Width, sizes[8].Width)),
            Math.Max(sizes[6].Height, Math.Max(sizes[7].Height, sizes[8].Height)));
    }
    private (int Width, int Height) ControlImageSize(string source)
    {
        if (source.Length == 0 || Files?.Exists(source) != true) return (0, 0);
        if (!imageSizes.TryGetValue(source, out var size))
        {
            var bytes = Files.ReadAllBytes(source);
            if (bytes.AsSpan().StartsWith("Gale"u8))
            {
                var gal = GalDecoder.ReadMetadata(bytes, Expressions.Encoding.GameEncoding); size = (gal.Width, gal.Height, gal.Frames.Count);
                controlFrameDurations[source] = gal.Frames.Select(f => Math.Max(1, f.DelayMilliseconds)).ToArray();
            }
            else if (bytes.AsSpan().StartsWith("Live"u8)) return (0, 0);
            else { var image = StandardImageCodec.Decode(bytes); size = (image.Width, image.Height, 1); }
            imageSizes[source] = size;
        }
        return (size.Width, size.Height);
    }
}
