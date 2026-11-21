using System.Security.Cryptography;
using System.Text.Json.Nodes;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Verification;

/// <summary>Offline evidence for the sample's post-credits pose. Only examines native wire data.</summary>
public static class NativePortraitEvidence
{
    public const string FeedbackHash = "65229c97182575cc6350488f4bf68cfe290bc36cd322fc0c3e33e142245d767a";
    private const string Owner = "主人公HPMP", Handler = "000000FD.lsc:00000A82";

    private static SaveRecord ReadSlot(SaveDatEntry entry, GameFileSystem files) => SaveDataCodec.ReadGame(entry.Data, new()
    {
        ResolveCommand = (page, pc) => LsbScript.Read(files.ReadAllBytes(page), LmEncoding.Cp932).Commands[pc].Type switch
        {
            CommandType.Wait => SaveCommandKind.Wait, CommandType.Flip => SaveCommandKind.Flip,
            CommandType.TextIns => SaveCommandKind.TextIns, CommandType.MovieStop => SaveCommandKind.MovieStop, _ => SaveCommandKind.None
        }
    });

    private static SaveRecord Front(SaveRecord slot) => slot.Record("Scene").Get<int>("Native_044") switch
    {
        0 => slot.Record("Scene").Record("Base0"), 1 => slot.Record("Scene").Record("Base1"),
        _ => throw new InvalidDataException("Invalid physical front surface in portrait evidence")
    };

    // The historical positive-control copy differs in ONE native field. Take its value from
    // the current writer's actual route slot. The immutable returned input is the negative control.
    public static string MakePairedSeed(string feedback, string current, string game, string output)
    {
        var options = new SaveReadOptions { ParseGames = false };
        var archive = SaveDatFile.Read(feedback, options);
        var entry = archive.Entries.Single(e => e.Name == "GAMESAVEDATA0");
        if (Convert.ToHexStringLower(SHA256.HashData(entry.Data)) != FeedbackHash) throw new InvalidDataException("Wrong historical portrait slot");
        using var files = GameFileSystem.Open(game);
        var old = ReadSlot(entry, files);
        SaveRecord Driver(SaveRecord slot) => Front(slot).Records("Children").Single(c => c.Text("Name") == Owner && (c.Get<byte>("Type") & 127) == 8);
        var authored = Driver(ReadSlot(SaveDatFile.Read(current, options).Entries.Single(e => e.Name == "GAMESAVEDATA0"), files));
        var target = Driver(old);
        if (authored.Text("Native_180") != Handler || target.Text("Native_180") != "" || !SaveDataCodec.Write(old).AsSpan().SequenceEqual(entry.Data))
            throw new InvalidDataException("Cannot isolate the image Idle field between the two checkpoints");
        target["Native_180"].Value = authored["Native_180"].Value;
        entry.Record = old; archive.Entries.RemoveAll(e => e.Name.StartsWith("LMPLAYER_", StringComparison.Ordinal)); archive.Write(output);
        return Convert.ToHexStringLower(SHA256.HashData(entry.GetBytes()));
    }

    public static JsonObject Inspect(string save, string game, string canvasPng, string directory)
    {
        Directory.CreateDirectory(directory);
        var archive = SaveDatFile.Read(save, new() { ParseGames = false });
        using var files = GameFileSystem.Open(game);
        var slot = ReadSlot(archive.Entries.Single(e => e.Name == "GAMESAVEDATA52"), files);
        var front = Front(slot); var objects = front.Records("Children");
        var layers = new JsonArray(); bool pose = true, allVisible = true, allHidden = true;
        foreach (var (name, token, anchor) in new[] { ("NPC1", "エルザ通常憂い.gal", true), ("表情", "立ち【表情普】とまどい.gal", true),
            ("素体", "【素体】", false), ("後髪", "【後髪】", false), ("前髪", "【前髪】", false), ("服", "【服】", false) })
        {
            var obj = objects.SingleOrDefault(c => c.Text("Name") == name && (c.Get<byte>("Type") & 127) == 8);
            var source = obj?.Text("Source") ?? ""; bool visible = obj is not null && obj.Get<byte>("Native_030") != 0;
            bool asset = source.Contains(token, StringComparison.Ordinal) && files.Resolve(source) is not null;
            pose &= asset; if (anchor) pose &= visible; else { allVisible &= visible && obj?.Get<int>("Opacity") > 0; allHidden &= !visible; }
            layers.Add(new JsonObject { ["name"] = name, ["source"] = source, ["asset"] = asset, ["onFront"] = obj is not null,
                ["visible"] = visible, ["alpha"] = obj?.Get<int>("Opacity"), ["priority"] = obj?.Get<int>("Native_010") });
        }
        string? idle = objects.SingleOrDefault(c => c.Text("Name") == Owner)?.Text("Native_180");
        var logical = GalDecoder.Decode(archive.Entries.Single(e => e.Name == "save:true-portrait.gal").Data).Frames[0].Composite;
        if (logical.Width != 800 || logical.Height != 600) throw new InvalidDataException("Unexpected logical portrait frame size");
        using (var png = File.Create(Path.Combine(directory, "true-portrait.png"))) StandardImageCodec.WritePng(logical, png);
        var gal = Coverage(logical); var window = Coverage(StandardImageCodec.Decode(File.ReadAllBytes(canvasPng)));
        bool whole = pose && allVisible && idle == Handler && gal.Whole && window.Whole;
        bool eyesOnly = pose && allHidden && idle == "" && gal.Empty && window.Empty;
        return new() { ["observation"] = whole ? "whole" : eyesOnly ? "eyes-only" : "inconclusive", ["activeBase"] = slot.Record("Scene").Get<int>("Native_044"),
            ["idle"] = idle, ["pose"] = pose, ["layers"] = layers, ["logical"] = gal.Report, ["windowCanvas"] = window.Report };
    }

    private static (bool Whole, bool Empty, JsonArray Report) Coverage(RgbaImage image)
    {
        if (Math.Abs(image.Width / (double)image.Height - 4.0 / 3) > .02) throw new InvalidDataException("Portrait evidence must be the game canvas, without window chrome");
        var report = new JsonArray(); bool whole = true, empty = true;
        foreach (var (name, left, top, width, height) in new[] { ("hair", 570, 158, 48, 29), ("skin", 585, 289, 34, 21), ("dress", 570, 356, 45, 34) })
        {
            var colors = new HashSet<int>(); int lit = 0, count = width * height;
            for (int y = top; y < top + height; y++) for (int x = left; x < left + width; x++)
            {
                int px = (2 * x + 1) * image.Width / 1600, py = (2 * y + 1) * image.Height / 1200;
                int p = 4 * (py * image.Width + px), r = image.Pixels[p], g = image.Pixels[p + 1], b = image.Pixels[p + 2];
                colors.Add(r << 16 | g << 8 | b); if (Math.Max(r, Math.Max(g, b)) > 92) lit++;
            }
            whole &= lit > count / 3 && colors.Count >= 8; empty &= lit < count / 50 && colors.Count <= 4;
            report.Add(new JsonObject { ["region"] = name, ["count"] = count, ["bright"] = lit, ["colors"] = colors.Count });
        }
        return (whole, empty, report);
    }
}
