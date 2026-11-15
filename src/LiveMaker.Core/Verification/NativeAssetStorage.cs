using LiveMaker.Core.Archive;

namespace LiveMaker.Core.Verification;

/// <summary>Native streaming opens a raw ranged/TScramble stream (197268), without zlib decoding.</summary>
internal static class NativeAssetStorage
{
    public static VfCompressionMethod ForPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".ogg" or ".wav" or ".wma" or ".mp3" or ".mpg" or ".mpeg" or ".wmv" or ".asf" or ".avi" => VfCompressionMethod.None,
        _ => VfCompressionMethod.Zlib // MIDI is parsed in memory; sample MID entries use EncryptedZlib.
    };
}
