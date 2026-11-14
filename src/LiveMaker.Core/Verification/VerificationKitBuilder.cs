using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Verification;

public sealed record VerificationKitOptions(string OutputDirectory, string RuntimePath, string SampleGame);

public static class VerificationKitBuilder
{
    public static VerificationManifest Build(VerificationKitOptions options)
    {
        var output = Path.GetFullPath(options.OutputDirectory);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new IOException("Kit output must be empty: " + output);
        var runtime = File.ReadAllBytes(options.RuntimePath);
        if (runtime.Length != 1_977_856 || !runtime.AsSpan(0, 2).SequenceEqual("MZ"u8))
            throw new InvalidDataException("Expected the runtime-only 1,977,856-byte sample stub.");
        var dll = File.ReadAllBytes(Path.Combine(options.SampleGame, "live.dll"));
        using var source = GameFileSystem.Open(options.SampleGame);
        var template = LpbProject.Read(source.ReadAllBytes("live.lpb"), LmEncoding.Cp932);
        var scripts = new VerificationScripts(); scripts.Build();
        var payload = new Dictionary<string, byte[]>(scripts.Files, StringComparer.Ordinal);
        LsbString Text(string text) => LsbString.FromText(text, LmEncoding.Cp932);
        var project = new LpbProject
        {
            Version = template.Version, ProjectName = Text("LiveMaker Verification Kit v1"), Width = 640, Height = 480,
            SecondaryWidth = 640, SecondaryHeight = 480, InitialScript = Text("main.lsb"), ExitScript = Text(""),
            ProjectDirectory = Text(""), Unknown3 = template.Unknown3, Flag1 = template.Flag1, Flag2 = template.Flag2,
            AudioFormats = template.AudioFormats, Flag3 = template.Flag3, Flag4 = 0, Flag5 = template.Flag5,
            InsertDiskPrompt = Text("Verification media missing"), ExitPrompt = Text("Exit verification kit?")
        };
        // Flag4 enables a media/disk-presence prompt; this kit is a self-contained single-volume archive.
        payload.Add("live.lpb", project.Write([new(Text(""), 0)]));
        AddSyntheticAssets(payload);
        using var archive = VfArchive.Open(Path.Combine(options.SampleGame, "Game.exe"));
        var ogg = archive.Entries.Single(e => Path.GetFileName(e.Name).Equals("DS-ba12o.ogg", StringComparison.OrdinalIgnoreCase));
        var cursor = archive.Entries.First(e => e.Name.EndsWith(".cur", StringComparison.OrdinalIgnoreCase));
        payload.Add("tail.ogg", archive.Read(ogg)); payload.Add("probe.cur", archive.Read(cursor));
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
                if (!name.EndsWith(".lsc", StringComparison.Ordinal)) writer.Add(name, bytes);
                assets.Add(Asset(name, bytes, name switch
                {
                    "tail.ogg" => "LM_SAMPLE_GAME/Game.exe:" + ogg.Name,
                    "probe.cur" => "LM_SAMPLE_GAME/Game.exe:" + cursor.Name,
                    "INSTALL.DAT" => "LM_SAMPLE_GAME/Game.exe:INSTALL.DAT (required startup metadata)",
                    "live.lpb" => "sample LPB header flags; synthetic settings and folder table",
                    _ => "synthetic verification source"
                }));
            }
            writer.Write();
        }
        File.WriteAllBytes(Path.Combine(native, "live.dll"), dll);
        assets.Add(Asset("native/live.dll", dll, "LM_SAMPLE_GAME/live.dll"));
        assets.Add(Asset("runtime-prefix", runtime, "runtime-only sample stub"));
        var manifest = new VerificationManifest(1, VerificationCatalog.KitId, VerificationCatalog.Experiments, assets, scripts.Screenshots);
        VerificationCatalog.WriteManifest(Path.Combine(output, "kit-manifest.json"), manifest);
        using var check = VfArchive.Open(Path.Combine(native, "Verify.exe"));
        foreach (var entry in check.Entries)
        {
            var data = check.Read(entry, verifyChecksum: true);
            if (!data.AsSpan().SequenceEqual(payload[entry.Name])) throw new InvalidDataException("Archive payload mismatch: " + entry.Name);
        }
        var lpb = LpbProject.Read(payload["live.lpb"], LmEncoding.Cp932);
        if (!lpb.Write().AsSpan().SequenceEqual(payload["live.lpb"]) || lpb.InitialScript.Text != "main.lsb" || lpb.ReadFolders().Count != 1)
            throw new InvalidDataException("LPB verification failed.");
        return manifest;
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
        Image("bg.gal", 640, 400, (_, _) => (255, 0, 255, 255));
        files.Add("probe.lpm", Encoding.ASCII.GetBytes("""
            <?xml version="1.0" encoding="shift_jis"?><PrevMenu><Version>106</Version><BGFile>bg.gal</BGFile><Width>640</Width><Height>400</Height><Button><Item><Name>probe</Name><Path>button.gal</Path><Left>60</Left><Top>60</Top><Group>-1</Group><InImagePath/><OutImagePath/><DownImagePath/><DisImagePath/><SettleImagePath/></Item></Button></PrevMenu>
            """));
        files.Add("markers.mid", Midi());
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
