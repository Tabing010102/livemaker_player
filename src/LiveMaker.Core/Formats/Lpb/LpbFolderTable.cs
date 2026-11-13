using System.Buffers.Binary;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Formats.Lpb;

public sealed record LpbFolder(LsbString Path, uint Disk);

/// <summary>LPB's trailing TFolderDiskList, identified at runtime VA 0x18CD67 / 0x7989C.</summary>
public static class LpbFolderTable
{
    public static IReadOnlyList<LpbFolder> ReadFolders(this LpbProject project)
    {
        var data = project.UnparsedTail.Span;
        if (data.IsEmpty) return [];
        if (data.Length < 4) throw new InvalidDataException("Truncated LPB folder table.");
        var count = BinaryPrimitives.ReadUInt32LittleEndian(data); var p = 4;
        if (count > (data.Length - 4) / 8) throw new InvalidDataException("Invalid LPB folder count.");
        var folders = new List<LpbFolder>();
        for (var i = 0; i < count; i++)
        {
            if (p + 4 > data.Length) throw new InvalidDataException("Truncated LPB folder name.");
            var length = BinaryPrimitives.ReadUInt32LittleEndian(data[p..]); p += 4;
            if (length > data.Length - p - 4) throw new InvalidDataException("Truncated LPB folder entry.");
            var name = LsbString.FromBytes(data.Slice(p, (int)length), project.ProjectName.Encoding); p += (int)length;
            var disk = BinaryPrimitives.ReadUInt32LittleEndian(data[p..]); p += 4;
            folders.Add(new(name, disk));
        }
        if (p != data.Length) throw new InvalidDataException("Unexpected data after LPB folder table.");
        return folders;
    }
}
