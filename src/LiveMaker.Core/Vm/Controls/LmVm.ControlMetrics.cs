using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    public sealed class ControlMeasurePass(GameFileSystem.ReadBatch? files)
    {
        internal GameFileSystem.ReadBatch? Files => files;
        internal Dictionary<string, (int Width, int Height)> Sizes { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
    public (int Width, int Height) GetControlSize(SceneObject item, ControlMeasurePass? pass = null)
        => GetControlSize(item, pass, out _);

    public (int Width, int Height) GetControlSize(SceneObject item, ControlMeasurePass? pass, out (int Left, int Top, int Right, int Bottom) border)
    {
        border = default;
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
            var check = ControlImageSize(item.Get(PropertyType.PR_CHECKSOURCE).AsString(), pass);
            int scroll = rows > 0 && rows < visible ? Math.Max(12, ControlImageSize(item.Get(PropertyType.PR_SCROLLSOURCE).AsString(), pass).Width / 7) : 0;
            border = GetMenuInsets(item, pass); int count = rows > 0 ? Math.Min(rows, visible) : visible;
            return (fixedWidth > 0 ? fixedWidth : width + Math.Max(0, N(PropertyType.PR_MARGINX)) * 2 + check.Width / 2 + scroll + border.Left + border.Right,
                fixedHeight > 0 ? fixedHeight : height * count + (int)MathF.Ceiling(Math.Max(0, TextMeasurer.LineSpace(item)) * Math.Max(0, count - 1)) + Math.Max(0, N(PropertyType.PR_MARGINY)) * 2 + border.Top + border.Bottom);
        }
        bool vertical = N(PropertyType.PR_ORIENTATION) == 1;
        var bar = ControlImageSize(item.Get(PropertyType.PR_SOURCE).AsString(), pass);
        var thumb = ControlImageSize(item.Get(PropertyType.PR_THUMBSOURCE).AsString(), pass);
        var button = ControlImageSize(item.Get(PropertyType.PR_BUTTONSOURCE).AsString(), pass);
        bar.Width /= 2; thumb.Width /= 3; button.Width /= 6;
        int axis = item.Properties.ContainsKey(PropertyType.PR_BARSIZE) ? Math.Max(0, N(PropertyType.PR_BARSIZE)) : Math.Max(0, vertical ? bar.Height : bar.Width);
        if (!item.Properties.ContainsKey(PropertyType.PR_BARSIZE) && axis == 0) axis = 100;
        int cross = Math.Max(vertical ? bar.Width : bar.Height, Math.Max(vertical ? thumb.Width : thumb.Height, vertical ? button.Width : button.Height));
        axis += 2 * (vertical ? button.Height : button.Width);
        return vertical ? (Math.Max(12, cross), axis) : (axis, Math.Max(12, cross));
    }
    public (int Left, int Top, int Right, int Bottom) GetMenuInsets(SceneObject item, ControlMeasurePass? pass = null)
    {
        Span<(int Width, int Height)> sizes = stackalloc (int, int)[9];
        for (int i = 0; i < sizes.Length; i++) sizes[i] = ControlImageSize(item.Get(PropertyType.PR_BORDERSOURCETL + i).AsString(), pass);
        return (Math.Max(sizes[0].Width, Math.Max(sizes[3].Width, sizes[6].Width)),
            Math.Max(sizes[0].Height, Math.Max(sizes[1].Height, sizes[2].Height)),
            Math.Max(sizes[2].Width, Math.Max(sizes[5].Width, sizes[8].Width)),
            Math.Max(sizes[6].Height, Math.Max(sizes[7].Height, sizes[8].Height)));
    }
    private (int Width, int Height) ControlImageSize(string source, ControlMeasurePass? pass)
    {
        if (source.Length == 0 || Files is not { } files) return default;
        if (pass is not null && pass.Sizes.TryGetValue(source, out var seen)) return seen;
        var resolved = pass?.Files is { } batch ? batch.Resolve(source) : files.Resolve(source);
        (int Width, int Height) dimensions = default;
        if (resolved is not null)
        {
            var version = pass?.Files is { } read ? read.VersionOf(resolved) : files.VersionOf(resolved);
            if (version is { CompareContent: false } && imageSizes.TryGetValue(source, out var old) && old.Version == version)
                dimensions = (old.Size.Width, old.Size.Height);
            else
            {
                var bytes = files.ReadView(resolved);
                (int Width, int Height, int Count) size = default;
                if (bytes.Span.StartsWith("Gale"u8))
                {
                    var gal = GalDecoder.ReadMetadata(bytes, Expressions.Encoding.GameEncoding); size = (gal.Width, gal.Height, gal.Frames.Count);
                    controlFrameDurations[source] = gal.Frames.Select(f => Math.Max(1, f.DelayMilliseconds)).ToArray();
                }
                else if (!bytes.Span.StartsWith("Live"u8)) { var image = StandardImageCodec.Decode(bytes); size = (image.Width, image.Height, 1); }
                if (version is { CompareContent: false } known && size.Count > 0) imageSizes[source] = (known, size);
                dimensions = (size.Width, size.Height);
            }
        }
        if (pass is not null) pass.Sizes[source] = dimensions;
        return dimensions;
    }
}
