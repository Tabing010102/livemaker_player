using System.Text;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lmt;

namespace LiveMaker.Tests.Cinema;

internal static class CinemaFixture
{
    internal sealed record Track(CinemaContent Content, int Duration = 6, int Previous = -1, int Start = 0,
        int Order = 0, int Period = 1, byte Flag0 = 0, byte Flag1 = 0, byte Flag2 = 0, int Priority = 0);

    internal static CinemaTransform Transform => new(default, new(default, default), 0, 0, new(0, 0),
        new(1, 1), 0, new(255, 255), 0, new(default, default), new(default, default), 0, 0, new(1, 1), 0, new(default, default));
    internal static CinemaImage Image(CinemaTransform? transform = null, string source = "image.gal") => new(source, transform ?? Transform, []);

    internal static CinemaDocument Document(params Track[] tracks) => Document(112, false, 0, default, false, tracks);

    internal static CinemaDocument Document(int version, bool motion, int repeatStart, CinemaPoint anchor, bool anchored, params Track[] tracks)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        w.Write(Encoding.ASCII.GetBytes($"{(motion ? "LiveMotion" : "LiveCinema")}{version}"));
        w.Write(32); w.Write(24); w.Write(-1); w.Write(anchored); w.Write(anchor.X); w.Write(anchor.Y);
        w.Write(repeatStart); w.Write(tracks.Length);
        void Text(string s) { byte[] bytes = Encoding.UTF8.GetBytes(s); w.Write(bytes.Length); w.Write(bytes); }
        void Point(CinemaPoint p) { w.Write(p.X); w.Write(p.Y); }
        void TransformBytes(CinemaTransform t)
        {
            Point(t.Pivot); Point(t.Position.Start); Point(t.Position.End); w.Write(t.PositionCurveX); w.Write(t.PositionCurveY);
            if (version < 110) { w.Write((int)t.Rotation.Start); w.Write((int)t.Rotation.End); }
            else { w.Write(t.Rotation.Start); w.Write(t.Rotation.End); }
            w.Write(t.ScaleX.Start); w.Write(t.ScaleX.End); w.Write(t.ScaleCurveX);
            w.Write(t.Opacity.Start); w.Write(t.Opacity.End); w.Write(t.OpacityCurve);
            Point(t.ClipOrigin.Start); Point(t.ClipSize.Start); Point(t.ClipOrigin.End); Point(t.ClipSize.End);
            w.Write(t.ClipCurveX); w.Write(t.ClipCurveY);
            w.Write(t.ScaleY.Start); w.Write(t.ScaleY.End); w.Write(t.ScaleCurveY);
            if (version >= 109) { Point(t.ExtraPosition.Start); Point(t.ExtraPosition.End); }
        }
        foreach (var track in tracks)
        {
            CinemaTrackKind kind = track.Content switch
            {
                CinemaImage { TileFields.Count: > 0 } => CinemaTrackKind.Tile, CinemaImage => CinemaTrackKind.Image,
                CinemaText => CinemaTrackKind.Text, CinemaSound => CinemaTrackKind.Sound, CinemaWipe => CinemaTrackKind.Wipe,
                CinemaEffect e => e.Kind, _ => throw new InvalidOperationException(),
            };
            w.Write((byte)kind); w.Write(track.Previous); w.Write(track.Duration); w.Write(track.Order); w.Write(track.Start);
            w.Write(track.Period); w.Write(track.Priority); w.Write(track.Flag0); w.Write(track.Flag1); w.Write(track.Flag2);
            switch (track.Content)
            {
                case CinemaImage image:
                    TransformBytes(image.Transform); Text(image.Source);
                    foreach (var field in image.TileFields) w.Write(field.Bytes);
                    break;
                case CinemaText text:
                    TransformBytes(text.Transform); Text(text.Text); w.Write(text.TextMode); Text(text.FontName);
                    w.Write(text.FontSize); w.Write(text.FontParameter); w.Write(text.FontStyle); w.Write(text.Color); w.Write(text.Antialias);
                    break;
                case CinemaSound sound:
                    Text(sound.Source); w.Write(sound.Volume.Start); w.Write(sound.Volume.End);
                    w.Write(sound.Pan.Start); w.Write(sound.Pan.End); w.Write(sound.VolumeCurve); w.Write(sound.PanCurve);
                    break;
                case CinemaWipe wipe:
                    w.Write(wipe.Type); Text(wipe.Source); w.Write(wipe.Parameter0); w.Write(wipe.Parameter1); w.Write(wipe.Flag0);
                    if (version >= 111) w.Write(wipe.Flag1);
                    break;
                case CinemaEffect effect:
                    if (kind == CinemaTrackKind.Particle) Text(effect.Source ?? "");
                    foreach (var field in effect.Fields) w.Write(field.Bytes);
                    break;
            }
        }
        return motion ? LmtReader.Read(stream.ToArray(), Encoding.UTF8) : LcmReader.Read(stream.ToArray(), Encoding.UTF8);
    }

    internal static CinemaEffect Box(int color0 = 0x0000FF, int color1 = 0xFF0000)
    {
        var fields = new List<CinemaField>();
        void Ints(int offset, params int[] values) => fields.Add(new($"Native{offset:X}", 0, values.SelectMany(BitConverter.GetBytes).ToArray()));
        void Byte(int offset) => fields.Add(new($"Native{offset:X}", 0, [0]));
        Ints(56, 2, 3); Ints(48, 2, 3); Byte(64); Byte(65);
        Ints(128, 255); Ints(132, 255);
        foreach (int offset in new[] { 68, 72, 76, 80 }) Ints(offset, 12);
        Ints(136, color0); Ints(140, color1); Ints(144, 1); Ints(148, 1); Ints(152, 0); Ints(156, 0);
        foreach (int offset in new[] { 84, 100, 92, 108 }) Ints(offset, 0, 0);
        Byte(116); Byte(117);
        foreach (int offset in new[] { 160, 168, 164, 172 }) Ints(offset, 0);
        return new(CinemaTrackKind.Box, null, fields);
    }

    internal static CinemaImage Tile()
    {
        var fields = new List<CinemaField>();
        void Int(int offset, int value) => fields.Add(new($"Native{offset:X}", 0, BitConverter.GetBytes(value)));
        foreach (int offset in new[] { 224, 228, 232, 236 }) Int(offset, 20);
        foreach (int offset in new[] { 240, 244 }) Int(offset, 0);
        foreach (int offset in new[] { 248, 252 }) Int(offset, 100);
        fields.Add(new("Native100", 0, [1])); fields.Add(new("Native101", 0, [2]));
        Int(260, 3); Int(264, 4);
        foreach (int offset in new[] { 144, 160, 152, 168 })
            fields.Add(new($"Native{offset:X}", 0, BitConverter.GetBytes(offset is 160 or 168 ? 10 : 0)
                .Concat(BitConverter.GetBytes(offset is 160 or 168 ? 11 : 0)).ToArray()));
        fields.Add(new("NativeB0", 0, [0])); fields.Add(new("NativeB1", 0, [0]));
        return new("tile.gal", Transform, fields);
    }

    internal static CinemaEffect Fire()
    {
        var fields = Box().Fields.Where(f => int.Parse(f.Name.AsSpan(6), System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture) is not (128 or 132 or >= 136)).ToList();
        foreach (int offset in new[] { 128, 136, 144, 152 }) fields.Add(new($"Native{offset:X}", 0, BitConverter.GetBytes(1.0)));
        fields.Add(new("NativeA0", 0, [0])); fields.Add(new("NativeA1", 0, [0]));
        fields.Add(new("NativeA4", 0, BitConverter.GetBytes(7)));
        return new(CinemaTrackKind.Fire, null, fields);
    }

    internal static CinemaEffect Particle(string source = "dot.png")
    {
        var fields = new List<CinemaField>();
        void Int(int offset, int value) => fields.Add(new($"Native{offset:X}", 0, BitConverter.GetBytes(value)));
        fields.Add(new("Native90", 0, [1])); Int(140, 0);
        for (int offset = 148; offset <= 192; offset += 4) Int(offset, offset is 148 or 152 ? 20 : offset is 180 or 188 ? 30 : 0);
        fields.Add(new("NativeC4", 0, [0])); fields.Add(new("NativeC5", 0, [0]));
        foreach (int offset in new[] { 200, 216, 232, 208, 224, 240 }) fields.Add(new($"Native{offset:X}", 0, BitConverter.GetBytes(offset is 200 or 208 ? 1.5 : 2.0)));
        fields.AddRange(Fire().Fields.Where(f => int.Parse(f.Name.AsSpan(6), System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture) < 128));
        Int(128, 255); Int(132, 255); fields.Add(new("NativeF8", 0, [0]));
        return new(CinemaTrackKind.Particle, source, fields);
    }
}
