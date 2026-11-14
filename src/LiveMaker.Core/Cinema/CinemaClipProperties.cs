using System.Buffers.Binary;
using System.Globalization;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lcm;

namespace LiveMaker.Core.Cinema;

/// <summary>Authored clip properties, rather than the interpolated component PR_* values.</summary>
public static class CinemaClipProperties
{
    public static LmValue Access(CinemaTrack track, CinemaProperty property, LmValue? replacement = null)
    {
        LmValue Exchange(LmValue current, Action<LmValue> set) { if (replacement is { } value) set(value); return current; }
        switch (property)
        {
            case CinemaProperty.COP_NAME: return Exchange(track.Name, v => track.Name = v.AsString());
            case CinemaProperty.COP_PRI: return Exchange(track.Parameter, v => track.Parameter = v.AsInt());
            case CinemaProperty.COP_BACKSIDE: return Exchange(track.OppositeSurface, v => track.Flag2 = (byte)(v.AsBool() ? 1 : 0));
            case CinemaProperty.COP_HFLIP: return Exchange(track.FlipX, v => track.Flag0 = (byte)(v.AsBool() ? 1 : 0));
            case CinemaProperty.COP_VFLIP: return Exchange(track.FlipY, v => track.Flag1 = (byte)(v.AsBool() ? 1 : 0));
            case CinemaProperty.COP_SOURCE:
                return Exchange(track.Content switch { CinemaImage i => i.Source, CinemaSound s => s.Source, CinemaEffect e => e.Source ?? "", _ => "" },
                    v => track.Content = track.Content switch { CinemaImage i => i with { Source = v.AsString() }, CinemaSound s => s with { Source = v.AsString() }, CinemaEffect e => e with { Source = v.AsString() }, _ => track.Content });
        }
        if (AccessField(track, property, replacement) is { } field) return field;
        var transform = track.Content switch { CinemaImage i => i.Transform, CinemaText label => label.Transform, _ => null };
        if (transform is { } t)
        {
            LmValue Change(LmValue current, Func<CinemaTransform, LmValue, CinemaTransform> change) => Exchange(current, v =>
                track.Content = track.Content switch { CinemaImage i => i with { Transform = change(t, v) }, CinemaText text => text with { Transform = change(t, v) }, _ => track.Content });
            switch (property)
            {
                case CinemaProperty.COP_BASEX: return Change(t.Pivot.X, (a, v) => a with { Pivot = a.Pivot with { X = v.AsInt() } });
                case CinemaProperty.COP_BASEY: return Change(t.Pivot.Y, (a, v) => a with { Pivot = a.Pivot with { Y = v.AsInt() } });
                case CinemaProperty.COP_STARTX: case CinemaProperty.COP_ENDX:
                    return Change(Point(t.Position).X, (a, v) => a with { Position = PointRange(a.Position, Point(a.Position) with { X = v.AsInt() }) });
                case CinemaProperty.COP_STARTY: case CinemaProperty.COP_ENDY:
                    return Change(Point(t.Position).Y, (a, v) => a with { Position = PointRange(a.Position, Point(a.Position) with { Y = v.AsInt() }) });
                case CinemaProperty.COP_XTYPE: return Change(t.PositionCurveX, (a, v) => a with { PositionCurveX = (byte)v.AsInt() });
                case CinemaProperty.COP_YTYPE: return Change(t.PositionCurveY, (a, v) => a with { PositionCurveY = (byte)v.AsInt() });
                case CinemaProperty.COP_STARTZOOMX: case CinemaProperty.COP_ENDZOOMX:
                    return Change(Real(t.ScaleX), (a, v) => a with { ScaleX = RealRange(a.ScaleX, v.AsFloat()) });
                case CinemaProperty.COP_STARTZOOMY: case CinemaProperty.COP_ENDZOOMY:
                    return Change(Real(t.ScaleY), (a, v) => a with { ScaleY = RealRange(a.ScaleY, v.AsFloat()) });
                case CinemaProperty.COP_ZOOMTYPEX: return Change(t.ScaleCurveX, (a, v) => a with { ScaleCurveX = (byte)v.AsInt() });
                case CinemaProperty.COP_ZOOMTYPEY: return Change(t.ScaleCurveY, (a, v) => a with { ScaleCurveY = (byte)v.AsInt() });
                case CinemaProperty.COP_STARTANGLE: case CinemaProperty.COP_ENDANGLE:
                    return Change(Real(t.Rotation), (a, v) => a with { Rotation = RealRange(a.Rotation, v.AsFloat()) });
                case CinemaProperty.COP_ANGLETYPE: return Change(t.RotationCurve, (a, v) => a with { OpacityCurve = (byte)v.AsInt() });
                case CinemaProperty.COP_STARTALPHA: case CinemaProperty.COP_ENDALPHA:
                    return Change(Integer(t.Opacity), (a, v) => a with { Opacity = IntRange(a.Opacity, v.AsInt()) });
                case CinemaProperty.COP_STARTCLIPLEFT: case CinemaProperty.COP_ENDCLIPLEFT:
                    return Change(Point(t.ClipOrigin).X, (a, v) => a with { ClipOrigin = PointRange(a.ClipOrigin, Point(a.ClipOrigin) with { X = v.AsInt() }) });
                case CinemaProperty.COP_STARTCLIPTOP: case CinemaProperty.COP_ENDCLIPTOP:
                    return Change(Point(t.ClipOrigin).Y, (a, v) => a with { ClipOrigin = PointRange(a.ClipOrigin, Point(a.ClipOrigin) with { Y = v.AsInt() }) });
                case CinemaProperty.COP_STARTCLIPWIDTH: case CinemaProperty.COP_ENDCLIPWIDTH:
                    return Change(Point(t.ClipSize).X, (a, v) => a with { ClipSize = PointRange(a.ClipSize, Point(a.ClipSize) with { X = v.AsInt() }) });
                case CinemaProperty.COP_STARTCLIPHEIGHT: case CinemaProperty.COP_ENDCLIPHEIGHT:
                    return Change(Point(t.ClipSize).Y, (a, v) => a with { ClipSize = PointRange(a.ClipSize, Point(a.ClipSize) with { Y = v.AsInt() }) });
                case CinemaProperty.COP_CLIPTYPEX: return Change(t.ClipCurveX, (a, v) => a with { ClipCurveX = (byte)v.AsInt() });
                case CinemaProperty.COP_CLIPTYPEY: return Change(t.ClipCurveY, (a, v) => a with { ClipCurveY = (byte)v.AsInt() });
                case CinemaProperty.COP_STARTBLURSPAN: case CinemaProperty.COP_ENDBLURSPAN:
                    return Change(Point(t.ExtraPosition).X, (a, v) => a with { ExtraPosition = PointRange(a.ExtraPosition, Point(a.ExtraPosition) with { X = v.AsInt() }) });
                case CinemaProperty.COP_STARTBLURDELAY: case CinemaProperty.COP_ENDBLURDELAY:
                    return Change(Point(t.ExtraPosition).Y, (a, v) => a with { ExtraPosition = PointRange(a.ExtraPosition, Point(a.ExtraPosition) with { Y = v.AsInt() }) });
            }
        }
        if (track.Content is CinemaText text)
        {
            switch (property)
            {
                case CinemaProperty.COP_TEXT: return Exchange(text.Text, v => track.Content = text with { Text = v.AsString() });
                case CinemaProperty.COP_FONTNAME: return Exchange(text.FontName, v => track.Content = text with { FontName = v.AsString() });
                case CinemaProperty.COP_FONTHEIGHT: return Exchange(text.FontSize, v => track.Content = text with { FontSize = v.AsInt() });
                case CinemaProperty.COP_FONTSTYLE: return Exchange(text.FontStyle, v => track.Content = text with { FontStyle = (byte)v.AsInt() });
                case CinemaProperty.COP_FONTCOLOR: return Exchange(text.Color, v => track.Content = text with { Color = v.AsInt() });
                case CinemaProperty.COP_ANTIALIAS: return Exchange(text.Antialias != 0, v => track.Content = text with { Antialias = (byte)(v.AsBool() ? 1 : 0) });
                case CinemaProperty.COP_HALIGN: return Exchange(text.TextMode, v => track.Content = text with { TextMode = (byte)v.AsInt() });
                case CinemaProperty.COP_ROWSPACE: return Exchange(text.FontParameter, v => track.Content = text with { FontParameter = v.AsInt() });
            }
        }
        if (track.Content is CinemaSound sound)
        {
            switch (property)
            {
                case CinemaProperty.COP_STARTVOL: case CinemaProperty.COP_ENDVOL: return Exchange(Integer(sound.Volume), v => track.Content = sound with { Volume = IntRange(sound.Volume, v.AsInt()) });
                case CinemaProperty.COP_STARTPAN: case CinemaProperty.COP_ENDPAN: return Exchange(Integer(sound.Pan), v => track.Content = sound with { Pan = IntRange(sound.Pan, v.AsInt()) });
                case CinemaProperty.COP_VOLTYPE: return Exchange(sound.VolumeCurve, v => track.Content = sound with { VolumeCurve = (byte)v.AsInt() });
                case CinemaProperty.COP_PANTYPE: return Exchange(sound.PanCurve, v => track.Content = sound with { PanCurve = (byte)v.AsInt() });
            }
        }
        if (track.Content is CinemaWipe wipe)
        {
            switch (property)
            {
                case CinemaProperty.COP_WIPETYPE: return Exchange(wipe.Type, v => track.Content = wipe with { Type = (byte)v.AsInt() });
                case CinemaProperty.COP_WIPESOURCE: return Exchange(wipe.Source, v => track.Content = wipe with { Source = v.AsString() });
                case CinemaProperty.COP_PARAM1: return Exchange(wipe.Parameter0, v => track.Content = wipe with { Parameter0 = v.AsInt() });
                case CinemaProperty.COP_PARAM2: return Exchange(wipe.Parameter1, v => track.Content = wipe with { Parameter1 = v.AsInt() });
                case CinemaProperty.COP_WIPEREVERSE: return Exchange(wipe.Flag0 != 0, v => track.Content = wipe with { Flag0 = (byte)(v.AsBool() ? 1 : 0) });
                case CinemaProperty.COP_WIPEDIFFERENCEONLY: return Exchange(wipe.Flag1 != 0, v => track.Content = wipe with { Flag1 = (byte)(v.AsBool() ? 1 : 0) });
            }
        }
        return property switch
        {
            CinemaProperty.COP_TEXT or CinemaProperty.COP_FONTNAME or CinemaProperty.COP_WIPESOURCE => LmValue.Empty,
            CinemaProperty.COP_FONTHEIGHT or CinemaProperty.COP_ROWSPACE => LmValue.From(12),
            CinemaProperty.COP_FONTCOLOR => LmValue.From(0xffffff),
            CinemaProperty.COP_STARTZOOMX or CinemaProperty.COP_ENDZOOMX or CinemaProperty.COP_STARTZOOMY or CinemaProperty.COP_ENDZOOMY => LmValue.From(1.0),
            CinemaProperty.COP_STARTALPHA or CinemaProperty.COP_ENDALPHA => LmValue.From(255), _ => LmValue.Zero
        };

        bool End() => property.ToString().StartsWith("COP_END", StringComparison.Ordinal);
        int Integer(CinemaRange<int> range) => End() ? range.End : range.Start;
        double Real(CinemaRange<double> range) => End() ? range.End : range.Start;
        CinemaPoint Point(CinemaRange<CinemaPoint> range) => End() ? range.End : range.Start;
        CinemaRange<int> IntRange(CinemaRange<int> range, int value) => End() ? range with { End = value } : range with { Start = value };
        CinemaRange<double> RealRange(CinemaRange<double> range, double value) => End() ? range with { End = value } : range with { Start = value };
        CinemaRange<CinemaPoint> PointRange(CinemaRange<CinemaPoint> range, CinemaPoint value) => End() ? range with { End = value } : range with { Start = value };
    }

    private static LmValue? AccessField(CinemaTrack track, CinemaProperty property, LmValue? replacement)
    {
        var fields = track.Content switch { CinemaImage image => image.TileFields, CinemaEffect effect => effect.Fields, _ => [] };
        if (fields.Count == 0) return null;
        bool tile = track.Kind == CinemaTrackKind.Tile, fire = track.Kind == CinemaTrackKind.Fire;
        if (property is >= CinemaProperty.COP_LEADTIME and <= CinemaProperty.COP_ENDDPARAM3 or CinemaProperty.COP_IMAGEREPEATED && track.Kind != CinemaTrackKind.Particle) return null;
        if (property == CinemaProperty.COP_POWER && !fire) return null;
        if (property is >= CinemaProperty.COP_STARTSCROLLX and <= CinemaProperty.COP_DISTANCEY && !tile) return null;
        if (property is CinemaProperty.COP_STARTALPHA or CinemaProperty.COP_ENDALPHA && fire) return null;
        var offset = property switch
        {
            CinemaProperty.COP_STARTX => 56, CinemaProperty.COP_STARTY => 60, CinemaProperty.COP_ENDX => 48, CinemaProperty.COP_ENDY => 52,
            CinemaProperty.COP_XTYPE => 64, CinemaProperty.COP_YTYPE => 65,
            CinemaProperty.COP_STARTWIDTH => tile ? 224 : 68, CinemaProperty.COP_STARTHEIGHT => tile ? 228 : 72,
            CinemaProperty.COP_ENDWIDTH => tile ? 232 : 76, CinemaProperty.COP_ENDHEIGHT => tile ? 236 : 80,
            CinemaProperty.COP_STARTALPHA => 128, CinemaProperty.COP_ENDALPHA => 132,
            CinemaProperty.COP_STARTCOLOR => 136, CinemaProperty.COP_ENDCOLOR => 140,
            CinemaProperty.COP_STARTBDWIDTH => 144, CinemaProperty.COP_ENDBDWIDTH => 148,
            CinemaProperty.COP_STARTBDCOLOR => 152, CinemaProperty.COP_ENDBDCOLOR => 156,
            CinemaProperty.COP_STARTSCROLLX => 240, CinemaProperty.COP_STARTSCROLLY => 244,
            CinemaProperty.COP_ENDSCROLLX => 248, CinemaProperty.COP_ENDSCROLLY => 252,
            CinemaProperty.COP_SCROLLXTYPE => 256, CinemaProperty.COP_SCROLLYTYPE => 257,
            CinemaProperty.COP_DISTANCEX => 260, CinemaProperty.COP_DISTANCEY => 264,
            CinemaProperty.COP_STARTCLIPLEFT => tile ? 144 : 84, CinemaProperty.COP_STARTCLIPTOP => tile ? 148 : 88,
            CinemaProperty.COP_STARTCLIPWIDTH => tile ? 160 : 100, CinemaProperty.COP_STARTCLIPHEIGHT => tile ? 164 : 104,
            CinemaProperty.COP_ENDCLIPLEFT => tile ? 152 : 92, CinemaProperty.COP_ENDCLIPTOP => tile ? 156 : 96,
            CinemaProperty.COP_ENDCLIPWIDTH => tile ? 168 : 108, CinemaProperty.COP_ENDCLIPHEIGHT => tile ? 172 : 112,
            CinemaProperty.COP_CLIPTYPEX => tile ? 176 : 116, CinemaProperty.COP_CLIPTYPEY => tile ? 177 : 117,
            CinemaProperty.COP_LEADTIME => 140, CinemaProperty.COP_PARTMOTION => 144, CinemaProperty.COP_POWER => 164,
            CinemaProperty.COP_STARTZOOMX when fire => 128, CinemaProperty.COP_ENDZOOMX when fire => 136,
            CinemaProperty.COP_STARTZOOMY when fire => 144, CinemaProperty.COP_ENDZOOMY when fire => 152,
            CinemaProperty.COP_ZOOMTYPEX when fire => 160, CinemaProperty.COP_ZOOMTYPEY when fire => 161,
            CinemaProperty.COP_STARTDELAY => 148, CinemaProperty.COP_ENDDELAY => 152,
            CinemaProperty.COP_STARTDELAYMARGIN => 156, CinemaProperty.COP_ENDDELAYMARGIN => 160,
            CinemaProperty.COP_STARTAPPEARX => 164, CinemaProperty.COP_STARTAPPEARY => 168,
            CinemaProperty.COP_ENDAPPEARX => 172, CinemaProperty.COP_ENDAPPEARY => 176,
            CinemaProperty.COP_STARTAPPEARMARGINX => 180, CinemaProperty.COP_STARTAPPEARMARGINY => 184,
            CinemaProperty.COP_ENDAPPEARMARGINX => 188, CinemaProperty.COP_ENDAPPEARMARGINY => 192,
            CinemaProperty.COP_APPEARTYPEX => fire ? 160 : 196, CinemaProperty.COP_APPEARTYPEY => fire ? 161 : 197,
            CinemaProperty.COP_STARTDPARAM1 => fire ? 128 : 200, CinemaProperty.COP_ENDDPARAM1 => fire ? 136 : 208,
            CinemaProperty.COP_STARTDPARAM2 => fire ? 144 : 216, CinemaProperty.COP_ENDDPARAM2 => fire ? 152 : 224,
            CinemaProperty.COP_STARTDPARAM3 => 232, CinemaProperty.COP_ENDDPARAM3 => 240,
            CinemaProperty.COP_STARTBLURSPAN => 160, CinemaProperty.COP_ENDBLURSPAN => 164,
            CinemaProperty.COP_STARTBLURDELAY => 168, CinemaProperty.COP_ENDBLURDELAY => 172,
            CinemaProperty.COP_IMAGEREPEATED => 248, _ => -1
        };
        bool proceduralProperty = property is >= CinemaProperty.COP_PARTMOTION and <= CinemaProperty.COP_POWER or CinemaProperty.COP_IMAGEREPEATED;
        if (proceduralProperty && track.Kind is not (CinemaTrackKind.Particle or CinemaTrackKind.Fire)) return null;
        if (property is >= CinemaProperty.COP_STARTCOLOR and <= CinemaProperty.COP_ENDBDCOLOR && track.Kind != CinemaTrackKind.Box) return null;
        if (property is >= CinemaProperty.COP_STARTBLURSPAN and <= CinemaProperty.COP_ENDBLURDELAY && track.Kind != CinemaTrackKind.Box) return null;
        bool real = property is >= CinemaProperty.COP_STARTDPARAM1 and <= CinemaProperty.COP_ENDDPARAM3
            || fire && property is CinemaProperty.COP_STARTZOOMX or CinemaProperty.COP_ENDZOOMX or CinemaProperty.COP_STARTZOOMY or CinemaProperty.COP_ENDZOOMY;
        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i]; var start = int.Parse(field.Name.AsSpan(6), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (offset < start || offset >= start + field.Bytes.Length) continue;
            var span = field.Bytes.AsSpan(offset - start);
            var current = real ? LmValue.From(BinaryPrimitives.ReadDoubleLittleEndian(span)) : span.Length == 1 ? LmValue.From(span[0]) : LmValue.From(BinaryPrimitives.ReadInt32LittleEndian(span));
            if (replacement is { } value)
            {
                var data = field.Bytes.ToArray(); var target = data.AsSpan(offset - start);
                if (real) BinaryPrimitives.WriteDoubleLittleEndian(target, value.AsFloat());
                else if (span.Length == 1) target[0] = (byte)value.AsInt();
                else BinaryPrimitives.WriteInt32LittleEndian(target, value.AsInt());
                var changed = fields.ToArray(); changed[i] = field with { Bytes = data };
                track.Content = track.Content switch { CinemaImage image => image with { TileFields = changed }, CinemaEffect effect => effect with { Fields = changed }, _ => track.Content };
            }
            return current;
        }
        return null;
    }
}
