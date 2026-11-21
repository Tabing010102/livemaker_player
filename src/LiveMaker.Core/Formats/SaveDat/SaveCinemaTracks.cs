using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Cinema;
using LiveMaker.Core.Formats.Lcm;
using LiveMaker.Core.Formats.Lmt;

namespace LiveMaker.Core.Formats.SaveDat;

internal static class SaveCinemaTracks
{
    // LivePlayer's COP wire type table at VA 1C307C. Float values here are f64, not Extended80.
    internal static SaveStorage Storage(CinemaProperty property) => property switch
    {
        CinemaProperty.COP_BACKSIDE or CinemaProperty.COP_HFLIP or CinemaProperty.COP_VFLIP or CinemaProperty.COP_ANTIALIAS
            or CinemaProperty.COP_WIPEREVERSE or CinemaProperty.COP_WIPEDIFFERENCEONLY or CinemaProperty.COP_IMAGEREPEATED => SaveStorage.Byte,
        CinemaProperty.COP_FONTNAME or CinemaProperty.COP_FONTSTYLE or CinemaProperty.COP_TEXT or CinemaProperty.COP_WIPESOURCE
            or CinemaProperty.COP_SOURCE or CinemaProperty.COP_NAME => SaveStorage.String,
        CinemaProperty.COP_STARTZOOMX or CinemaProperty.COP_STARTANGLE or CinemaProperty.COP_ENDZOOMX or CinemaProperty.COP_ENDANGLE
            or CinemaProperty.COP_STARTZOOMY or CinemaProperty.COP_ENDZOOMY or >= CinemaProperty.COP_STARTDPARAM1 and <= CinemaProperty.COP_ENDDPARAM3 => SaveStorage.FixedBytes,
        >= 0 and <= CinemaProperty.COP_NAME => SaveStorage.Int32,
        _ => throw new InvalidDataException($"Unknown v202 cinema property {(int)property}.")
    };
    internal static bool HasTrackStream(string source) => source.EndsWith(".lcm", StringComparison.OrdinalIgnoreCase) || source.EndsWith(".lmt", StringComparison.OrdinalIgnoreCase);
    internal static int Count(GameFileSystem? files, string source, Encoding encoding)
    {
        if (files is null || !files.Exists(source)) throw new InvalidDataException($"Missing v202 cinema track source '{source}'.");
        var bytes = files.ReadAllBytes(source);
        return (bytes.AsSpan().StartsWith("LiveMotion"u8) ? LmtReader.Read(bytes, encoding) : LcmReader.Read(bytes, encoding)).Tracks.Count;
    }
}
