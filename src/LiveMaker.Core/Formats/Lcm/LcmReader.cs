using System.Text;
using LiveMaker.Core.Imaging;

namespace LiveMaker.Core.Formats.Lcm;

/// <summary>Reads LiveCinema and the structurally identical LiveMotion track container.</summary>
public static class LcmReader
{
    public static CinemaDocument Read(ReadOnlyMemory<byte> bytes, Encoding? encoding = null) => ReadContainer(bytes, "LiveCinema", encoding);

    internal static CinemaDocument ReadContainer(ReadOnlyMemory<byte> bytes, string signature, Encoding? encoding)
    {
        var r = new MediaReader(bytes, encoding);
        if (Encoding.ASCII.GetString(r.Take(10)) != signature) throw new InvalidDataException($"Not a {signature} file.");
        int version = MediaReader.Number(Encoding.ASCII.GetString(r.Take(3)));
        if (version is < 100 or > 113) throw new NotSupportedException($"Unsupported {signature} version {version}.");
        var doc = new CinemaDocument
        {
            Signature = signature, Version = version, Width = r.Int(), Height = r.Int(), BackgroundColor = r.Int(),
            AnchorEnabled = version >= 102 ? r.Byte() : (byte)0,
            Anchor = version >= 104 ? Point(r) : default,
            Parameter = version >= 106 ? r.Int() : 0,
            OriginalBytes = bytes.ToArray(),
        };
        int count = r.Count(100_000);
        var tracks = new List<CinemaTrack>(count);
        doc.Tracks = tracks;
        for (int i = 0; i < count; i++)
        {
            var track = new CinemaTrack
            {
                Offset = r.Position, TypeByte = r.Byte(), Previous = r.Int(), Duration = r.Int(), Order = r.Int(),
                AuthoredStart = r.Int(), Period = r.Int(), Parameter = r.Int(), Flag0 = r.Byte(), Flag1 = r.Byte(), Flag2 = r.Byte(),
            };
            if (track.Previous < -1 || track.Previous >= count) throw new InvalidDataException("Invalid cinema predecessor.");
            if (version >= 113) track.Name = r.String();
            track.Content = ReadContent(r, version, track.Kind);
            track.ByteLength = r.Position - track.Offset;
            tracks.Add(track);
        }
        r.End();
        for (int i = 0; i < tracks.Count; i++) doc.GetStartFrame(i);
        return doc;
    }

    private static CinemaContent ReadContent(MediaReader r, int version, CinemaTrackKind kind)
    {
        switch (kind)
        {
            case CinemaTrackKind.Image:
            case CinemaTrackKind.Tile:
            {
                var transform = Transform(r, version);
                string source = r.String();
                var fields = new List<CinemaField>();
                if (kind == CinemaTrackKind.Tile)
                {
                    for (int offset = 224; offset <= 252; offset += 4) Field(r, fields, offset, 4);
                    Field(r, fields, 256, 1); Field(r, fields, 257, 1);
                    Field(r, fields, 260, 4); Field(r, fields, 264, 4);
                    if (version >= 101) ClipFields(r, fields, 144, 160, 152, 168, 176, 177);
                }
                return new CinemaImage(source, transform, fields);
            }
            case CinemaTrackKind.Text:
            {
                var transform = Transform(r, version);
                string text = r.String(); byte alignment = r.Byte(); string font = r.String();
                int height = r.Int(), width = r.Int(); byte style = r.Byte(); int color = r.Int();
                byte antialias = version >= 103 ? r.Byte() : (byte)0;
                return new CinemaText(text, alignment, font, height, width, style, color, antialias, transform);
            }
            case CinemaTrackKind.Sound:
                return new CinemaSound(r.String(), new(r.Int(), r.Int()), new(r.Int(), r.Int()), r.Byte(), r.Byte());
            case CinemaTrackKind.Wipe:
            {
                byte type = r.Byte();
                string source = version >= 101 ? r.String() : "";
                int p0 = version >= 101 ? r.Int() : 0, p1 = version >= 101 ? r.Int() : 0;
                byte flag0 = version >= 101 ? r.Byte() : (byte)0, flag1 = version >= 111 ? r.Byte() : (byte)0;
                return new CinemaWipe(type, source, p0, p1, flag0, flag1);
            }
            case CinemaTrackKind.Box:
            {
                var fields = new List<CinemaField>();
                RectFields(r, fields, false);
                Field(r, fields, 128, 4); Field(r, fields, 132, 4);
                for (int offset = 68; offset <= 80; offset += 4) Field(r, fields, offset, 4);
                for (int offset = 136; offset <= 156; offset += 4) Field(r, fields, offset, 4);
                if (version >= 101) ClipFields(r, fields, 84, 100, 92, 108, 116, 117);
                if (version >= 109)
                    foreach (int offset in new[] { 160, 168, 164, 172 }) Field(r, fields, offset, 4);
                return new CinemaEffect(kind, null, fields);
            }
            case CinemaTrackKind.Particle:
            {
                var fields = new List<CinemaField>(); string source = r.String();
                if (source.Length != 0)
                {
                    Field(r, fields, 144, 1); Field(r, fields, 140, 4);
                    for (int offset = 148; offset <= 192; offset += 4) Field(r, fields, offset, 4);
                    Field(r, fields, 196, 1); Field(r, fields, 197, 1);
                    foreach (int offset in new[] { 200, 216, 232, 208, 224, 240 }) Field(r, fields, offset, 8);
                    RectFields(r, fields, true);
                    ClipFields(r, fields, 84, 100, 92, 108, 116, 117);
                    Field(r, fields, 128, 4); Field(r, fields, 132, 4);
                    if (version >= 112) Field(r, fields, 248, 1);
                }
                return new CinemaEffect(kind, source, fields);
            }
            case CinemaTrackKind.Fire:
            {
                var fields = new List<CinemaField>();
                RectFields(r, fields, true);
                ClipFields(r, fields, 84, 100, 92, 108, 116, 117);
                foreach (int offset in new[] { 128, 136, 144, 152 }) Field(r, fields, offset, 8);
                Field(r, fields, 160, 1); Field(r, fields, 161, 1); Field(r, fields, 164, 4);
                return new CinemaEffect(kind, null, fields);
            }
            default: throw new NotSupportedException($"Unknown cinema track type {(int)kind} at {r.Position}.");
        }
    }

    private static CinemaTransform Transform(MediaReader r, int v)
    {
        var pivot = Point(r); var start = Point(r); var end = Point(r);
        byte cx = r.Byte(), cy = r.Byte();
        double angle0 = v < 110 ? r.Int() : r.Real(), angle1 = v < 110 ? r.Int() : r.Real();
        var sx = new CinemaRange<double>(r.Real(), r.Real()); byte scx = r.Byte();
        var alpha = new CinemaRange<int>(r.Int(), r.Int()); byte ac = r.Byte();
        CinemaPoint clip0 = default, size0 = default, clip1 = default, size1 = default;
        byte ccx = 0, ccy = 0;
        if (v >= 101)
        {
            clip0 = Point(r); size0 = Point(r); clip1 = Point(r); size1 = Point(r); ccx = r.Byte(); ccy = r.Byte();
        }
        var sy = v >= 105 ? new CinemaRange<double>(r.Real(), r.Real()) : sx;
        byte scy = v >= 105 ? r.Byte() : scx;
        var extra = v >= 109 ? new CinemaRange<CinemaPoint>(Point(r), Point(r)) : default;
        return new(pivot, new(start, end), cx, cy, new(angle0, angle1), sx, scx, alpha, ac,
            new(clip0, clip1), new(size0, size1), ccx, ccy, sy, scy, extra);
    }

    private static CinemaPoint Point(MediaReader r) => new(r.Int(), r.Int());
    private static void Field(MediaReader r, List<CinemaField> fields, int nativeOffset, int size)
    {
        int offset = r.Position;
        fields.Add(new($"Native{nativeOffset:X}", offset, r.Take(size).ToArray()));
    }
    private static void RectFields(MediaReader r, List<CinemaField> fields, bool includeAlphaAndSize)
    {
        Field(r, fields, 56, 8); Field(r, fields, 48, 8); Field(r, fields, 64, 1); Field(r, fields, 65, 1);
        if (includeAlphaAndSize)
            for (int offset = 68; offset <= 80; offset += 4) Field(r, fields, offset, 4);
    }
    private static void ClipFields(MediaReader r, List<CinemaField> fields, int a, int b, int c, int d, int e, int f)
    {
        foreach (int offset in new[] { a, b, c, d }) Field(r, fields, offset, 8);
        Field(r, fields, e, 1); Field(r, fields, f, 1);
    }
}
