using System.Text;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Formats.Lpb;

public sealed record LpbSetting(LsbString Name, Operand Value);

/// <summary>Project settings. Both header dimension pairs are exposed because their distinction is unconfirmed.</summary>
public sealed class LpbProject
{
    public required uint Version { get; init; }
    public required LsbString ProjectName { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int SecondaryWidth { get; init; }
    public required int SecondaryHeight { get; init; }
    public required LsbString InitialScript { get; init; }
    public LsbString? ExitScript { get; init; }
    public required LsbString ProjectDirectory { get; init; }
    public uint Unknown3 { get; init; }
    public byte Flag1 { get; init; }
    public byte? Flag2 { get; init; }
    public LsbString? AudioFormats { get; init; }
    public byte? Flag3 { get; init; }
    /// <summary>Native v113+ StopOnDeactive flag (project +0x34); older runtimes default to false.</summary>
    public bool StopOnDeactive => Flag3 is not (null or 0);
    public byte? Flag4 { get; init; }
    public byte? Flag5 { get; init; }
    public required LsbString InsertDiskPrompt { get; init; }
    public required LsbString ExitPrompt { get; init; }
    public List<LpbSetting> SystemSettings { get; } = [];
    /// <summary>Data after the reference-defined settings table; its layout is not yet established.</summary>
    public ReadOnlyMemory<byte> UnparsedTail { get; private set; }
    public int UnparsedTailOffset { get; private set; }

    public static LpbProject Read(ReadOnlyMemory<byte> data, Encoding encoding)
    {
        var r = new LsbBinaryReader(data, encoding);
        var version = r.UInt32();
        LsbScript.ValidateVersion(version);
        var project = new LpbProject
        {
            Version = version, ProjectName = r.String(), Width = r.Int32(), Height = r.Int32(),
            SecondaryWidth = r.Int32(), SecondaryHeight = r.Int32(), InitialScript = r.String(),
            ExitScript = version > 109 ? r.String() : null, ProjectDirectory = r.String(), Unknown3 = r.UInt32(),
            Flag1 = r.Byte(), Flag2 = version >= 106 ? r.Byte() : null, AudioFormats = version >= 109 ? r.String() : null,
            Flag3 = version >= 113 ? r.Byte() : null, Flag4 = version >= 114 ? r.Byte() : null, Flag5 = version >= 116 ? r.Byte() : null,
            InsertDiskPrompt = r.String(), ExitPrompt = r.String()
        };
        var count = r.Count(6);
        for (var i = 0; i < count; i++)
        {
            var type = (OperandType)r.Byte();
            if (type == OperandType.Variable) throw new InvalidDataException("LPB setting cannot have a variable-reference value.");
            var name = r.String();
            project.SystemSettings.Add(new(name, Operand.ReadValue(r, type)));
        }
        project.UnparsedTailOffset = r.Position;
        project.UnparsedTail = r.Take(r.Remaining).ToArray();
        return project;
    }
}
