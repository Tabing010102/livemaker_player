using System.Text;

namespace LiveMaker.Core.Vm;

public readonly record struct MapPoint(int X, int Y);
public sealed record MapRegion(string Name, byte Shape, MapPoint[] Points)
{
    public bool Contains(double x, double y)
    {
        if (Shape is 0 or 1)
        {
            var a = Points[0]; var b = Points[1];
            if (x < a.X || y < a.Y || x >= b.X + 1.0 || y >= b.Y + 1.0) return false;
            if (Shape == 0) return true;
            double rx = (b.X + 1.0 - a.X) / 2, ry = (b.Y + 1.0 - a.Y) / 2;
            return rx > 0 && ry > 0 && Math.Pow((x - a.X - rx) / rx, 2) + Math.Pow((y - a.Y - ry) / ry, 2) <= 1;
        }
        int winding = 0;
        for (int i = 0; i < Points.Length; i++)
        {
            var a = Points[i]; var b = Points[(i + 1) % Points.Length];
            double cross = (b.X - (double)a.X) * (y - a.Y) - (x - a.X) * (b.Y - (double)a.Y);
            if (a.Y <= y && b.Y > y && cross > 0) winding++;
            else if (a.Y > y && b.Y <= y && cross < 0) winding--;
        }
        return winding != 0;
    }
}
public sealed record ImageMap(IReadOnlyList<MapRegion> Regions)
{
    public static ImageMap Read(byte[] bytes, Encoding encoding)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes), encoding);
        int Count(int limit) { int n = reader.ReadInt32(); return n >= 0 && n <= limit ? n : throw new InvalidDataException("Invalid image map count."); }
        var regions = new MapRegion[Count(100000)];
        for (int i = 0; i < regions.Length; i++)
        {
            int length = Count(bytes.Length); var nameBytes = reader.ReadBytes(length);
            if (nameBytes.Length != length) throw new EndOfStreamException();
            byte shape = reader.ReadByte();
            var points = new MapPoint[shape is 0 or 1 ? 2 : Count(100000)];
            for (int j = 0; j < points.Length; j++) points[j] = new(reader.ReadInt32(), reader.ReadInt32());
            regions[i] = new(encoding.GetString(nameBytes), shape, points);
        }
        if (reader.BaseStream.Position != bytes.Length) throw new InvalidDataException("Trailing image map data.");
        return new(regions);
    }
}
