using System.Globalization;
using System.Security.Cryptography;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.SaveDat;

namespace LiveMaker.Core.Verification;

public sealed record VerificationSaveSelection(int SourceSlot, int TargetSlot, string InputSha256, string SlotSha256, string OutputSha256);

public static class VerificationSaveInput
{
    /// <summary>Expose a checkpoint in the first UI slot without changing any native state or companion bytes.</summary>
    public static VerificationSaveSelection SelectSlot(string input, string output, int slot)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        string suffix = slot.ToString(CultureInfo.InvariantCulture), native = "GAMESAVEDATA" + suffix, companion = "LMPLAYER_VM_" + suffix;
        using var source = VfArchive.Open(input);
        var selected = source.Entries.Single(e => e.Name.Equals(native, StringComparison.OrdinalIgnoreCase));
        var data = source.Read(selected, verifyChecksum: true);
        var target = new SaveDatFile();
        foreach (var entry in source.Entries)
        {
            string name = entry.Name;
            if (SaveDatFile.TryGetSlotNumber(name, out _) && !name.Equals(native, StringComparison.OrdinalIgnoreCase)) continue;
            if (name.StartsWith("LMPLAYER_VM_", StringComparison.OrdinalIgnoreCase) && !name.Equals(companion, StringComparison.OrdinalIgnoreCase)) continue;
            if (name.Equals(native, StringComparison.OrdinalIgnoreCase)) name = "GAMESAVEDATA0";
            if (name.Equals(companion, StringComparison.OrdinalIgnoreCase)) name = "LMPLAYER_VM_0";
            target.Entries.Add(new() { Name = name, Data = source.Read(entry, verifyChecksum: true) });
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!); target.Write(output);
        return new(slot, 0, Hash(File.ReadAllBytes(input)), Hash(data), Hash(File.ReadAllBytes(output)));
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
