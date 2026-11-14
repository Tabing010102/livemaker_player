using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public readonly record struct CaptionCell(int Index, int X, int Y);

/// <summary>Fixed-cell image text. The atlas is row-major; unknown characters occupy an empty cell.</summary>
public sealed record CgCaptionLayout(int Width, int Height, int GlyphWidth, int GlyphHeight, IReadOnlyList<CaptionCell> Cells)
{
    public static CgCaptionLayout Create(SceneObject owner)
    {
        int width = Math.Max(0, owner.Get(PropertyType.PR_GLYPHWIDTH).AsInt());
        int height = Math.Max(0, owner.Get(PropertyType.PR_GLYPHHEIGHT).AsInt());
        var lines = EventGlyph.SplitParameters(owner.Get(PropertyType.PR_TEXT).AsString());
        var rows = lines.Select(line => line.EnumerateRunes().ToArray()).ToArray();
        int columns = rows.Select(row => row.Length).DefaultIfEmpty(0).Max();
        var map = owner.Get(PropertyType.PR_MAPTEXT).AsString().EnumerateRunes().ToArray();
        var cells = new List<CaptionCell>();
        int spacing = owner.Get(PropertyType.PR_LINESPACE).AsInt();
        int align = owner.Get(PropertyType.PR_HALIGN).AsInt();
        for (int y = 0; y < rows.Length; y++)
        {
            int offset = (columns - rows[y].Length) * width;
            offset = align == 1 ? offset / 2 : align == 2 ? offset : 0;
            for (int x = 0; x < rows[y].Length; x++)
            {
                int index = Array.IndexOf(map, rows[y][x]);
                if (index >= 0) cells.Add(new(index, offset + x * width, y * (height + spacing)));
            }
        }
        return new(columns * width, rows.Length == 0 ? 0 : rows.Length * height + (rows.Length - 1) * spacing, width, height, cells);
    }
}
