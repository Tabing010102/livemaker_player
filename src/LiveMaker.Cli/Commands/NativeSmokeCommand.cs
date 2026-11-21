using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Verification;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;

namespace LiveMaker.Cli.Commands;

public sealed class NativeSmokeCommand : ICliCommand
{
    public string Name => "native-smoke";
    public string Description => "Build short native reference processes or read their save inventory; never run native code.";
    public string Usage => "lmplayer native-smoke build KIT OUTPUT RUNTIME MODERN SAMPLE | inventory SAVE [OUTPUT] | frames SAVE OUTPUT | portrait SAVE GAME CANVAS_PNG OUTPUT | fixture SAVE";
    public int Execute(CommandContext context, string[] arguments)
    {
        try
        {
            if (arguments.Length == 6 && arguments[0] == "build")
                NativeSmokeBuilder.Build(arguments[1], arguments[2], arguments[3], arguments[4], arguments[5]);
            else if (arguments.Length == 5 && arguments[0] == "portrait")
            {
                var report = NativePortraitEvidence.Inspect(arguments[1], arguments[2], arguments[3], arguments[4]);
                File.WriteAllText(Path.Combine(arguments[4], "portrait.json"), report.ToJsonString(new() { WriteIndented = true }));
            }
            else if (arguments.Length == 2 && arguments[0] == "fixture")
            {
                var save = new SaveDatFile();
                save.Entries.Add(new() { Name = "GAMESAVEDATA0", Record = SaveDataCodec.CreateGame() });
                save.Entries.Add(new() { Name = "save:smoke.gal", Data = GalEncoder.Encode(new(1, 1, [20, 40, 60, 255])) });
                save.Write(arguments[1]);
            }
            else if (arguments.Length == 3 && arguments[0] == "frames")
            {
                Directory.CreateDirectory(arguments[2]);
                using var buffer = new MemoryStream(); using var json = new Utf8JsonWriter(buffer);
                json.WriteStartObject();
                using var archive = VfArchive.Open(arguments[1]);
                var entry = archive.Entries.SingleOrDefault(e => e.Name == "save:smoke-video.gal");
                json.WriteBoolean("present", entry is not null);
                if (entry is not null)
                {
                    var image = GalDecoder.Decode(archive.Read(entry, verifyChecksum: true)).Frames[0].Composite;
                    var colors = new HashSet<uint>(); int nonBlack = 0;
                    for (int p = 0; p < image.Pixels.Length; p += 4)
                    {
                        uint rgb = (uint)(image.Pixels[p] << 16 | image.Pixels[p + 1] << 8 | image.Pixels[p + 2]);
                        colors.Add(rgb); if (rgb != 0) nonBlack++;
                    }
                    string png = Path.Combine(arguments[2], "smoke-video.png");
                    using (var stream = File.Create(png)) StandardImageCodec.WritePng(image, stream);
                    json.WriteString("png", png); json.WriteNumber("width", image.Width); json.WriteNumber("height", image.Height);
                    json.WriteNumber("colors", colors.Count); json.WriteNumber("nonBlackPixels", nonBlack);
                    json.WriteBoolean("frameVisible", colors.Count > 16 && nonBlack > 1000);
                }
                json.WriteEndObject(); json.Flush(); File.WriteAllBytes(Path.Combine(arguments[2], "frames.json"), buffer.ToArray());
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
