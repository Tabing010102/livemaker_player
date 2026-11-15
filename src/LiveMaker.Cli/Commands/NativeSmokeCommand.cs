using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Verification;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Formats.Gal;

namespace LiveMaker.Cli.Commands;

public sealed class NativeSmokeCommand : ICliCommand
{
    public string Name => "native-smoke";
    public string Description => "Build short native reference processes or read their save inventory; never run native code.";
    public string Usage => "lmplayer native-smoke build KIT OUTPUT RUNTIME MODERN SAMPLE | inventory SAVE [OUTPUT] | fixture SAVE";
    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            if (arguments.Length == 6 && arguments[0] == "build")
                NativeSmokeBuilder.Build(arguments[1], arguments[2], arguments[3], arguments[4], arguments[5]);
            else if (arguments.Length == 2 && arguments[0] == "fixture")
            {
                var save = new SaveDatFile();
                save.Entries.Add(new() { Name = "GAMESAVEDATA0", Record = SaveDataCodec.CreateGame() });
                save.Entries.Add(new() { Name = "save:smoke.gal", Data = GalEncoder.Encode(new(1, 1, [20, 40, 60, 255])) });
                save.Write(arguments[1]);
            }
            else if (arguments.Length is 2 or 3 && arguments[0] == "inventory")
            {
                using var buffer = new MemoryStream(); using var json = new Utf8JsonWriter(buffer);
                json.WriteStartArray();
                if (File.Exists(arguments[1]))
                {
                    using var archive = VfArchive.Open(arguments[1]);
                    foreach (var entry in archive.Entries) { _ = archive.Read(entry, verifyChecksum: true); json.WriteStringValue(entry.Name); }
                }
                json.WriteEndArray(); json.Flush();
                if (arguments.Length == 3) File.WriteAllBytes(arguments[2], buffer.ToArray());
                else context.Output.WriteLine(System.Text.Encoding.UTF8.GetString(buffer.ToArray()));
            }
            else throw new ArgumentException(Usage);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException)
        { context.Error.WriteLine(ex.Message); return 1; }
    }
}
