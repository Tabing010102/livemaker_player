using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Formats.Lsc;

/// <summary>
/// Editor v117 component rows for sources without an explicit parameter table.
/// A missing mask bit is not a native default: it leaves a nil TLiveParser pointer.
/// These are format metadata, derived from the modal rows of 261 sample LSBs and
/// independently matched against the official XML Param tables. See docs/formats/lsc.md.
/// </summary>
public static class NativeComponentProperties
{
    private static readonly IReadOnlyDictionary<CommandType, IReadOnlyList<PropertyType>> Rows = Create();

    public static IEnumerable<CommandType> Commands => Rows.Keys;
    public static IReadOnlyList<PropertyType> ForCommand(CommandType command) => Rows.GetValueOrDefault(command) ?? [];
    /// <summary>Union of all 261 sample header rows and 172 official source tables (not just the mode).</summary>
    public static IEnumerable<PropertyType> ObservedForCommand(CommandType command) => command == CommandType.MesNew
        ? ForCommand(command).Concat([PropertyType.PR_PADDINGLEFT, PropertyType.PR_PADDING_RIGHT])
        : ForCommand(command);

    private static Dictionary<CommandType, IReadOnlyList<PropertyType>> Create()
    {
        // Twenty-two little-bit-order bytes: bit zero = PR_NAME (PropertyType 1).
        var masks = new (CommandType Command, string Hex)[]
        {
            (CommandType.BoxNew,       "7f7f0028fc8b0000800001008800f2004000bf001800"),
            (CommandType.ImgNew,       "9f7800acfc9f0000800001019880f3005000bf009807"),
            (CommandType.MesNew,       "7bf87d0effcb000000000700a800f20000e0bf012000"),
            (CommandType.Timer,        "0100000c020000008000000000000000000080000000"),
            (CommandType.Movie,        "9f7800fcfc9b0000800001009880f3005008ff408003"),
            (CommandType.Cinema,       "1f700038fc9b0000800001008800f2004008bf400000"),
            (CommandType.Caption,      "9ff80faafc8b2400800001009800f2005000bf008003"),
            (CommandType.Menu,         "1b9fef0ffc83feffff3f01008a03f200c0e1bf1e0000"),
            (CommandType.Button,       "9ff80b8a0e8c04008000f9019880f3007000bf009807"),
            (CommandType.ParticleNew,  "7f78000cfc930000000001f0c900f2014000bf000000"),
            (CommandType.FireNew,      "9b700008fc8300000000010e9800f2005000bf000003"),
            (CommandType.Sound,        "0500007c001800008000000000000000000880400400"),
            (CommandType.EditNew,      "7be10b08028004000000000004000000000080004000"),
            (CommandType.MemoNew,      "7be10b08028024000000000004000000000080004000"),
            (CommandType.MapImgNew,    "1f780008fc870000800309008807f2004000bf000000"),
            (CommandType.WaveNew,      "7b70000cfc830000000001008818f2004000bf000000"),
            (CommandType.TileNew,      "ff180008fc8700000000010088e0ff005000bf001803"),
            (CommandType.SliderNew,    "1f780008fe830000000001018800f2fe8001bf200004"),
            (CommandType.ScrollbarNew, "1f780008fe830000000001018800f2fe8101bf200004"),
            (CommandType.GaugeNew,     "1f78000cfc830000000001008800f2790002bf200000"),
            (CommandType.CGCaption,    "1f780408fc832400000001008800f2004e00bf000000"),
            (CommandType.PrevMenuNew,  "1f70000800880000800301000803f2004000bf000000"),
            (CommandType.SaveCabinet,  "01000000000000000000000000000000000000000000"),
            (CommandType.LoadCabinet,  "01000000000000000000000000000000000000000000")
        };
        return masks.ToDictionary(row => row.Command, row =>
        {
            byte[] bytes = Convert.FromHexString(row.Hex);
            return (IReadOnlyList<PropertyType>)Array.AsReadOnly(Enumerable.Range(0, bytes.Length * 8)
                .Where(bit => (bytes[bit / 8] & (1 << (bit % 8))) != 0).Select(bit => (PropertyType)(bit + 1)).ToArray());
        });
    }
}
