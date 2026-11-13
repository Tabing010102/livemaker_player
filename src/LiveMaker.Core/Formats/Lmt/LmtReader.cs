using System.Text;
using LiveMaker.Core.Formats.Lcm;

namespace LiveMaker.Core.Formats.Lmt;

public static class LmtReader
{
    /// <summary>LiveMotion uses the same versioned track serialization as LiveCinema.</summary>
    public static CinemaDocument Read(ReadOnlyMemory<byte> bytes, Encoding? encoding = null) =>
        LcmReader.ReadContainer(bytes, "LiveMotion", encoding);
}
