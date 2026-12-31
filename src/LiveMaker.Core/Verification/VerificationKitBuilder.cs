using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Verification;

public sealed record VerificationKitOptions(string OutputDirectory, string RuntimePath, string SampleGame, string? OfficialDirectory = null,
    string? ModernRuntimePath = null, string? MediaDirectory = null, string? NativeLogPath = null);

public static partial class VerificationKitBuilder
{
    public static VerificationManifest Build(VerificationKitOptions options)
    {
        var output = Path.GetFullPath(options.OutputDirectory);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new IOException("Kit output must be empty: " + output);
        var runtime = File.ReadAllBytes(options.RuntimePath);
        if (runtime.Length != 1_977_856 || !runtime.AsSpan(0, 2).SequenceEqual("MZ"u8))
            throw new InvalidDataException("Expected the runtime-only 1,977,856-byte sample stub.");
        var dll = File.ReadAllBytes(Path.Combine(options.SampleGame, "live.dll"));
        byte[]? log = options.NativeLogPath is null ? null : File.ReadAllBytes(options.NativeLogPath);
        using var source = GameFileSystem.Open(options.SampleGame);
        var template = LpbProject.Read(source.ReadAllBytes("live.lpb"), LmEncoding.Cp932);
        var scripts = new VerificationScripts(); scripts.Build();
        var payload = new Dictionary<string, byte[]>(scripts.Files, StringComparer.Ordinal);
        LsbString Text(string text) => LsbString.FromText(text, LmEncoding.Cp932);
        LpbProject Project(string initial, byte? stopOnDeactive) => new()
        {
            Version = template.Version, ProjectName = Text("LiveMaker Verification Kit v1"), Width = 640, Height = 480,
            SecondaryWidth = 640, SecondaryHeight = 480, InitialScript = Text(initial), ExitScript = Text(""),
            ProjectDirectory = Text(""), Unknown3 = template.Unknown3, Flag1 = template.Flag1, Flag2 = template.Flag2,
            AudioFormats = template.AudioFormats, Flag3 = stopOnDeactive, Flag4 = 0, Flag5 = template.Flag5,
            InsertDiskPrompt = Text("Verification media missing"), ExitPrompt = Text("Exit verification kit?")
        };
        // Flag4 enables a media/disk-presence prompt; this kit is a self-contained single-volume archive.
        payload.Add("live.lpb", Project("main.lsb", template.Flag3).WriteLinked(payload.Keys, [new(Text(""), 0)]));
        AddSyntheticAssets(payload);
        AddExtendedAssets(payload);
        if (options.MediaDirectory is not null)
        {
            foreach (string name in new[] { "timecode.mpg", "timecode.avi", "timecode.wmv", "tone.wma", "tone.mp3" })
                payload.Add(name, File.ReadAllBytes(Path.Combine(options.MediaDirectory, name)));
            string raw = Path.Combine(options.MediaDirectory, "timecode.rgb.avi");
            if (File.Exists(raw)) payload.Add("timecode.rgb.avi", File.ReadAllBytes(raw));
        }
        using var archive = VfArchive.Open(Path.Combine(options.SampleGame, "Game.exe"));
        VfEntry ByFileName(string name) => archive.Entries.Single(e =>
            Path.GetFileName(e.Name.Replace('\\', '/')).Equals(name, StringComparison.OrdinalIgnoreCase));
        var ogg = ByFileName("DS-ba12o.ogg");
        var cursor = archive.Entries.First(e => e.Name.EndsWith(".cur", StringComparison.OrdinalIgnoreCase));
        payload.Add("tail.ogg", archive.Read(ogg)); payload.Add("probe.cur", archive.Read(cursor));
        foreach (var (name, sourceName) in new[] { ("listen-ds.mid", "DS-ba04.mid"), ("listen-deep.mid", "bgm_mysterious_fountain_in_Am.mid") })
            payload.Add(name, archive.Read(ByFileName(sourceName)));
        var install = source.ReadAllBytes("INSTALL.DAT");
        ValidateInstall(install); payload.Add("INSTALL.DAT", install);
        Directory.CreateDirectory(output);
        var loose = Path.Combine(output, "loose"); var native = Path.Combine(output, "native");
        Directory.CreateDirectory(loose); Directory.CreateDirectory(native);
        var assets = new List<VerificationAsset>();
        using (var writer = new VfWriter(Path.Combine(native, "Verify.exe"), new VfWriterOptions { ExecutablePrefixPath = options.RuntimePath }))
        {
            foreach (var (name, bytes) in payload.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                File.WriteAllBytes(Path.Combine(loose, name), bytes);
                // Source is shipped beside the generated game, but the native archive needs only compiled scripts.
                if (!name.EndsWith(".lsc", StringComparison.Ordinal)) writer.Add(name, bytes, NativeAssetStorage.ForPath(name));
                assets.Add(Asset(name, bytes, name switch
                {
                    "tail.ogg" => "LM_SAMPLE_GAME/Game.exe:" + ogg.Name,
                    "probe.cur" => "LM_SAMPLE_GAME/Game.exe:" + cursor.Name,
                    "listen-ds.mid" => "LM_SAMPLE_GAME/Game.exe:DS-ba04.mid",
                    "listen-deep.mid" => "LM_SAMPLE_GAME/Game.exe:bgm_mysterious_fountain_in_Am.mid",
                    "INSTALL.DAT" => "LM_SAMPLE_GAME/Game.exe:INSTALL.DAT (required startup metadata)",
                    "live.lpb" => "sample LPB header flags; synthetic settings and folder table",
                    _ => "synthetic verification source"
                }));
            }
            writer.Write();
        }
        File.WriteAllBytes(Path.Combine(native, "live.dll"), dll);
        NativeCommandMap.Write(Path.Combine(native, "command-map.json"), payload);
        if (log is not null)
        {
            File.WriteAllBytes(Path.Combine(native, "LiveLog.dll"), log);
            assets.Add(Asset("native/LiveLog.dll", log, "verification/native-log/LiveLog.c (32-bit Delphi register ABI)"));
        }
        assets.Add(Asset("native/live.dll", dll, "LM_SAMPLE_GAME/live.dll"));
        assets.Add(Asset("runtime-prefix", runtime, "runtime-only sample stub"));
        var manifest = new VerificationManifest(VerificationManifest.CurrentVersion, VerificationCatalog.KitId, VerificationCatalog.Experiments, assets, scripts.Screenshots);
        using var check = VfArchive.Open(Path.Combine(native, "Verify.exe"));
        foreach (var entry in check.Entries)
        {
            var data = check.Read(entry, verifyChecksum: true);
            if (!data.AsSpan().SequenceEqual(payload[entry.Name])) throw new InvalidDataException("Archive payload mismatch: " + entry.Name);
        }
        var lpb = LpbProject.Read(payload["live.lpb"], LmEncoding.Cp932);
        if (!lpb.Write().AsSpan().SequenceEqual(payload["live.lpb"]) || lpb.InitialScript.Text != "main.lsb" || lpb.ReadFolders().Count != 1)
            throw new InvalidDataException("LPB verification failed.");
        var focus0 = Project("entry-focus.lsb", 0).WriteLinked(payload.Keys, [new(Text(""), 0)]);
        var focus1 = Project("entry-focus.lsb", 1).WriteLinked(payload.Keys, [new(Text(""), 0)]);
        var delta = Enumerable.Range(0, focus0.Length).Where(i => focus0[i] != focus1[i]).ToArray();
        if (delta.Length != 1 || focus0[delta[0]] != 0 || focus1[delta[0]] != 1) throw new InvalidDataException("Focus variants must differ by exactly the StopOnDeactive byte.");
        var variants = new[] { new VerificationFocusVariant("focus-continue", 0, delta[0]), new VerificationFocusVariant("focus-pause", 1, delta[0]) };
        foreach (var variant in variants)
        {
            var variantRoot = Path.Combine(output, variant.Directory);
            var variantFiles = new Dictionary<string, byte[]>(payload, StringComparer.Ordinal) { ["live.lpb"] = variant.StopOnDeactive == 0 ? focus0 : focus1 };
            WriteVariant(variantRoot, variantFiles, options.RuntimePath, dll, log);
            var variantAssets = assets.Select(a => a.Path == "live.lpb" ? Asset("live.lpb", variantFiles["live.lpb"], "REL-M2: native Flag3 StopOnDeactive=" + variant.StopOnDeactive) : a).ToArray();
            VerificationCatalog.WriteManifest(Path.Combine(variantRoot, "kit-manifest.json"), manifest with { KitId = manifest.KitId + "-" + variant.Directory, Assets = variantAssets });
            File.WriteAllText(Path.Combine(variantRoot, "focus-variant.json"), System.Text.Json.JsonSerializer.Serialize(variant, VerificationJson.Readable.VerificationFocusVariant));
        }
        var entries = new List<VerificationEntryPoint>();
        foreach (var id in VerificationCatalog.Experiments.Select(e => e.Id).Append("automatic"))
        {
            string directory = "cases/" + id;
            string? prefix = id == "named-cinema" ? options.ModernRuntimePath : options.RuntimePath;
            var caseFiles = new Dictionary<string, byte[]>(payload, StringComparer.Ordinal)
            { ["live.lpb"] = Project("entry-" + id + ".lsb", template.Flag3).WriteLinked(payload.Keys, [new(Text(""), 0)]) };
            // Loose-only cases remain usable for a Player baseline when the optional modern stub is absent.
            WriteVariant(Path.Combine(output, directory), caseFiles, prefix ?? options.RuntimePath, dll, log);
            if (id is "video" or "video-wmp")
                File.WriteAllText(Path.Combine(output, directory, "native", "game.ini"), "[Video]\r\nUseWMP=" + (id == "video-wmp" ? "1" : "0") + "\r\n", Encoding.ASCII);
            if (prefix is null) File.Delete(Path.Combine(output, directory, "native", "Verify.exe"));
            var caseAssets = assets.Select(a => a.Path == "live.lpb" ? Asset("live.lpb", caseFiles["live.lpb"], "direct experiment entry")
                : a.Path == "runtime-prefix" && prefix is not null ? Asset("runtime-prefix", File.ReadAllBytes(prefix), "explicit runtime stub") : a).ToArray();
            VerificationCatalog.WriteManifest(Path.Combine(output, directory, "kit-manifest.json"), manifest with { Assets = caseAssets });
            entries.Add(new(id, directory, prefix is not null, prefix is null ? "Missing --modern-runtime; sample runtime lacks functions 169/170." : null));
        }
        manifest = manifest with { FocusVariants = variants, EntryPoints = entries };
        VerificationCatalog.WriteManifest(Path.Combine(output, "kit-manifest.json"), manifest);
        if (options.OfficialDirectory is not null)
            OfficialVerificationBuilder.Build(Path.Combine(output, "official-mes-control"), options.OfficialDirectory, options.RuntimePath, dll, install, log);
        return manifest;
    }

    private static void WriteVariant(string root, Dictionary<string, byte[]> files, string runtime, byte[] dll, byte[]? log)
    {
        Directory.CreateDirectory(Path.Combine(root, "native")); Directory.CreateDirectory(Path.Combine(root, "loose"));
        var exe = Path.Combine(root, "native", "Verify.exe");
        using (var writer = new VfWriter(exe, new VfWriterOptions { ExecutablePrefixPath = runtime }))
        {
            foreach (var (name, bytes) in files.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                File.WriteAllBytes(Path.Combine(root, "loose", name), bytes);
                if (!name.EndsWith(".lsc", StringComparison.Ordinal)) writer.Add(name, bytes, NativeAssetStorage.ForPath(name));
            }
            writer.Write();
        }
        File.WriteAllBytes(Path.Combine(root, "native", "live.dll"), dll);
        NativeCommandMap.Write(Path.Combine(root, "native", "command-map.json"), files);
        if (log is not null) File.WriteAllBytes(Path.Combine(root, "native", "LiveLog.dll"), log);
        using var archive = VfArchive.Open(exe);
        foreach (var entry in archive.Entries)
            if (!archive.Read(entry, verifyChecksum: true).AsSpan().SequenceEqual(files[entry.Name])) throw new InvalidDataException("Variant VF mismatch.");
    }

    private static VerificationAsset Asset(string name, byte[] bytes, string origin) => new(name, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.LongLength, origin);

    private static void ValidateInstall(byte[] bytes)
    {
        // Native 0x79EC8 loads this schema; 0x18E7BC requires the embedded-media flag at object +0x7A.
        using var stream = new MemoryStream(bytes, false); using var reader = new BinaryReader(stream);
        if (!reader.ReadBytes(5).AsSpan().SequenceEqual("is108"u8)) throw new InvalidDataException("Expected sample INSTALL.DAT is108.");
        void Skip(int length)
        { if (length < 0 || length > stream.Length - stream.Position) throw new InvalidDataException("Truncated INSTALL.DAT."); stream.Position += length; }
        void Text() => Skip(reader.ReadInt32());
        Skip(4); for (int i = 0; i < 4; i++) Text(); Skip(1); Text(); Skip(1);
        int disks = reader.ReadInt32(); if (disks < 0 || disks > bytes.Length / 32) throw new InvalidDataException("Invalid INSTALL.DAT disk table.");
        Text(); Skip(6); Text(); Text(); Skip(disks * 32 + 32 + 2);
        int paths = reader.ReadInt32(); if (paths < 0 || paths > bytes.Length / 4) throw new InvalidDataException("Invalid INSTALL.DAT path table.");
        for (int i = 0; i < paths; i++) Text();
        if (reader.ReadByte() != 1) throw new InvalidDataException("INSTALL.DAT does not enable embedded archive media; native startup would request a disk.");
    }

    private static void AddSyntheticAssets(Dictionary<string, byte[]> files)
    {
        void Image(string name, int width, int height, Func<int, int, (byte R, byte G, byte B, byte A)> pixel)
        {
            var data = new byte[width * height * 4];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                var (r, g, b, a) = pixel(x, y); int p = (y * width + x) * 4;
                data[p] = r; data[p + 1] = g; data[p + 2] = b; data[p + 3] = a;
            }
            files.Add(name, GalEncoder.Encode(new(width, height, data)));
        }
        (byte, byte, byte, byte) Old(int x, int y) => (x / 32 + y / 32) % 2 == 0 ? ((byte)180, (byte)40, (byte)40, (byte)255) : ((byte)40, (byte)180, (byte)40, (byte)255);
        Image("old.gal", 640, 400, Old);
        Image("new.gal", 640, 400, (x, y) => x is >= 160 and < 480 && y is >= 100 and < 300
            ? (x / 32 + y / 32) % 2 == 0 ? ((byte)40, (byte)40, (byte)240, (byte)255) : ((byte)220, (byte)220, (byte)220, (byte)255) : Old(x, y));
        Image("color.gal", 90, 80, (_, _) => (127, 129, 251, 255));
        Image("grid.gal", 64, 64, (x, y) => (x + y) % 2 == 0 ? ((byte)255, (byte)255, (byte)255, (byte)255) : ((byte)0, (byte)0, (byte)0, (byte)255));
        Image("dot.gal", 12, 12, (x, y) => (255, 220, 60, (byte)((x - 6) * (x - 6) + (y - 6) * (y - 6) <= 25 ? 255 : 0)));
        Image("button.gal", 110, 50, (x, y) => x < 2 || y < 2 || x >= 108 || y >= 48 ? ((byte)255, (byte)255, (byte)255, (byte)255) : ((byte)40, (byte)120, (byte)220, (byte)255));
        Image("button-hover.gal", 110, 50, (x, y) => x < 3 || y < 3 || x >= 107 || y >= 47 ? ((byte)255, (byte)235, (byte)80, (byte)255) : ((byte)30, (byte)100, (byte)160, (byte)255));
        Image("button-down.gal", 110, 50, (x, y) => x < 3 || y < 3 || x >= 107 || y >= 47 ? ((byte)255, (byte)255, (byte)255, (byte)255) : ((byte)20, (byte)60, (byte)100, (byte)255));
        Image("bg.gal", 640, 400, (_, _) => (255, 0, 255, 255));
        Image("atlas.gal", 48, 52, (x, y) =>
        {
            int cell = x / 12 + y / 26 * 4;
            if (x % 12 == 0 || y % 26 == 0 || x % 12 == 11 || y % 26 == 25) return (255, 255, 255, 255);
            return ((byte)(40 + cell * 25), (byte)(210 - cell * 20), (byte)(30 + cell * 15), 255);
        });
        files.Add("probe.lpm", Encoding.ASCII.GetBytes("""
            <?xml version="1.0" encoding="shift_jis"?><PrevMenu><Version>200</Version><BGFile>bg.gal</BGFile><Width>640</Width><Height>400</Height><Button><Item><Name>probe</Name><Path>button.gal</Path><Left>60</Left><Top>60</Top><Group>-1</Group><InImagePath/><OutImagePath/><DownImagePath/><DisImagePath/><SettleImagePath/></Item></Button></PrevMenu>
            """));
        files.Add("markers.mid", Midi());
        files.Add("tone.wav", Tone());
        files.Add("confirm.gal", ConfirmationAnimation(files["button.gal"]));
        files.Add("repeat.lpm", Encoding.ASCII.GetBytes("""
            <?xml version="1.0" encoding="shift_jis"?><PrevMenu><Version>200</Version><BGFile/><Width>640</Width><Height>400</Height><Button>
            <Item><Name>A</Name><Path>button.gal</Path><Left>60</Left><Top>60</Top><Group>0</Group><SettleImagePath>confirm.gal</SettleImagePath></Item>
            <Item><Name>B</Name><Path>button.gal</Path><Left>250</Left><Top>60</Top><Group>0</Group><SettleImagePath>confirm.gal</SettleImagePath></Item>
            </Button></PrevMenu>
            """));
    }

    private static byte[] Tone()
    {
        const int rate = 44100, frames = rate * 2;
        using var output = new MemoryStream(); using var w = new BinaryWriter(output);
        w.Write("RIFF"u8); w.Write(36 + frames * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(frames * 2);
        for (int i = 0; i < frames; i++) w.Write((short)(6000 * Math.Sin(i * 440.0 * Math.Tau / rate)));
        return output.ToArray();
    }

    private static byte[] ConfirmationAnimation(byte[] first)
    {
        var image = GalDecoder.Decode(first).Frames[0].Composite;
        var pixels = (byte[])image.Pixels.Clone();
        for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        var second = GalEncoder.Encode(new(image.Width, image.Height, pixels));
        static (XElement Xml, byte[] Planes) Parts(byte[] data)
        {
            using var input = new MemoryStream(data); using var reader = new BinaryReader(input); input.Position = 8;
            int length = reader.ReadInt32(); using var header = new MemoryStream(reader.ReadBytes(length));
            using var zlib = new ZLibStream(header, CompressionMode.Decompress); var xml = XElement.Load(zlib);
            return (xml, reader.ReadBytes(checked((int)(input.Length - input.Position))));
        }
        var a = Parts(first); var b = Parts(second); a.Xml.SetAttributeValue("Count", 2);
        a.Xml.Element("Frame")!.SetAttributeValue("Delay", 500); b.Xml.Element("Frame")!.SetAttributeValue("Delay", 500);
        a.Xml.Add(b.Xml.Element("Frame")!);
        using var output = new MemoryStream(); using var w = new BinaryWriter(output); w.Write("GaleX200"u8);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, true)) zlib.Write(Encoding.UTF8.GetBytes(a.Xml.ToString(SaveOptions.DisableFormatting)));
        w.Write(checked((int)compressed.Length)); w.Write(compressed.ToArray()); w.Write(a.Planes); w.Write(b.Planes);
        return output.ToArray();
    }

    private static byte[] Midi()
    {
        using var track = new MemoryStream();
        void Event(int delta, params byte[] data)
        {
            Span<byte> value = stackalloc byte[4]; int p = 3; value[p] = (byte)(delta & 127);
            while ((delta >>= 7) != 0) value[--p] = (byte)((delta & 127) | 128);
            track.Write(value[p..]); track.Write(data);
        }
        Event(0, 0xff, 0x51, 3, 7, 0xa1, 0x20); Event(0, 0xc0, 0); Event(0, 0xb0, 7, 100);
        Event(0, 0x90, 60, 90); Event(1920, 0x80, 60, 0); Event(0, 0xb0, 111, 0);
        Event(0, 0xc0, 10); Event(0, 0x90, 64, 90); Event(1920, 0x80, 64, 0); Event(0, 0xb0, 111, 1);
        Event(0, 0xb0, 7, 40); Event(0, 0xb0, 64, 127); Event(0, 0x90, 67, 90);
        Event(960, 0x80, 67, 0); Event(960, 0xff, 0x2f, 0);
        using var output = new MemoryStream(); output.Write("MThd"u8); output.Write([0, 0, 0, 6, 0, 0, 0, 1, 1, 0xe0]); output.Write("MTrk"u8);
        Span<byte> size = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(size, checked((int)track.Length)); output.Write(size); track.Position = 0; track.CopyTo(output);
        return output.ToArray();
    }
}
