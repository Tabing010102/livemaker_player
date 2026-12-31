using System.Security.Cryptography;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lpr;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsc;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Verification;

/// <summary>Compiles the official mes-control source for native-runtime visual/save experiments.</summary>
internal static class OfficialVerificationBuilder
{
    public static void Build(string root, string officialDirectory, string runtime, byte[] dll, byte[] install, byte[]? log = null)
    {
        var source = Path.Combine(officialDirectory, "mes-control", "runimage");
        var settings = LprProject.Read(File.ReadAllBytes(Path.Combine(source, "live.lpr")));
        var scripts = new Dictionary<string, LsbScript>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(source, "*.lsc", SearchOption.AllDirectories))
            scripts.Add(GamePath.Normalize(Path.ChangeExtension(Path.GetRelativePath(source, path), ".lsb")), LscReader.Read(File.ReadAllBytes(path), project: settings));
        foreach (var (name, script) in scripts)
            foreach (var command in script.Commands)
            {
                if (command.Arguments.GetValueOrDefault("Page") is LabelReference reference)
                {
                    var (target, label) = Resolve(name, reference.Page.Text, reference.Label);
                    command.Arguments["Page"] = new LabelReference(LsbString.FromText(target, LmEncoding.Cp932), label);
                }
                else if (command.Type == CommandType.GameSave && command.Get<LsbString>("Page").Text.Length > 0)
                {
                    var (target, label) = Resolve(name, command.Get<LsbString>("Page").Text, command.Get<uint>("Label"));
                    command.Arguments["Page"] = LsbString.FromText(target, LmEncoding.Cp932); command.Arguments["Label"] = label;
                }
            }
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = GamePath.Normalize(Path.GetRelativePath(source, path));
            if (relative.EndsWith(".lsc", StringComparison.OrdinalIgnoreCase) || relative.Equals("save.dat", StringComparison.OrdinalIgnoreCase)) continue;
            files.Add(relative, File.ReadAllBytes(path));
        }
        foreach (var (name, script) in scripts)
        {
            var bytes = script.Write(LsbFileFormat.Legacy, LmEncoding.Cp932);
            if (!LsbScript.Read(bytes, LmEncoding.Cp932).Write().AsSpan().SequenceEqual(bytes)) throw new InvalidDataException("Official native LSB roundtrip failed: " + name);
            files[name] = bytes;
        }
        var sourceProject = files.TryGetValue("live.lpb", out var lpb) ? LpbProject.Read(lpb, LmEncoding.Cp932) : settings.ToProject();
        LsbString Text(string text) => LsbString.FromText(text, LmEncoding.Cp932);
        var project = new LpbProject
        {
            Version = 117, ProjectName = Text("LiveMaker Verification Official"), Width = sourceProject.Width, Height = sourceProject.Height,
            SecondaryWidth = sourceProject.SecondaryWidth, SecondaryHeight = sourceProject.SecondaryHeight,
            InitialScript = Text(CompiledPage(sourceProject.InitialScript.Text)), ExitScript = Text(CompiledPage(sourceProject.ExitScript?.Text ?? "")),
            ProjectDirectory = Text(sourceProject.ProjectDirectory.Text), Unknown3 = sourceProject.Unknown3, Flag1 = sourceProject.Flag1, Flag2 = sourceProject.Flag2 ?? 0,
            AudioFormats = Text(sourceProject.AudioFormats?.Text ?? ".wav.wma.ogg.mid"), Flag3 = settings.Get("Setting", "StopOnDeactive", "0") == "1" ? (byte)1 : (byte)0,
            Flag4 = 0, Flag5 = 1, InsertDiskPrompt = Text(sourceProject.InsertDiskPrompt.Text), ExitPrompt = Text(sourceProject.ExitPrompt.Text)
        };
        foreach (var setting in sourceProject.SystemSettings)
            project.SystemSettings.Add(new(Text(setting.Name.Text), setting.Value is Operand.String text ? new Operand.String(Text(text.Value.Text)) : setting.Value));
        var folders = files.Keys.Select(name => name[..(name.LastIndexOf("\\", StringComparison.Ordinal) + 1)]).Append("").Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal).Select(path => new LpbFolder(Text(path), 0)).ToArray();
        files["live.lpb"] = project.WriteLinked(files.Keys, folders); files["INSTALL.DAT"] = install;
        Directory.CreateDirectory(Path.Combine(root, "native")); Directory.CreateDirectory(Path.Combine(root, "loose"));
        using (var writer = new VfWriter(Path.Combine(root, "native", "Verify.exe"), new VfWriterOptions { ExecutablePrefixPath = runtime }))
        {
            foreach (var (name, bytes) in files.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var output = GamePath.GetContainedPath(Path.Combine(root, "loose"), name); Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                File.WriteAllBytes(output, bytes); writer.Add(name, bytes, NativeAssetStorage.ForPath(name));
            }
            writer.Write();
        }
        File.WriteAllBytes(Path.Combine(root, "native", "live.dll"), dll);
        NativeCommandMap.Write(Path.Combine(root, "native", "command-map.json"), files);
        if (log is not null) File.WriteAllBytes(Path.Combine(root, "native", "LiveLog.dll"), log);
        Directory.CreateDirectory(Path.Combine(root, "native-input"));
        File.Copy(Path.Combine(source, "save.dat"), Path.Combine(root, "native-input", "save.dat"));
        var assets = files.Select(p => Asset(p.Key, p.Value, "LM_OFFICIAL_DIR/mes-control/runimage (LSC compiled and linked)")).ToList();
        assets.Add(Asset("native/live.dll", dll, "LM_SAMPLE_GAME/live.dll")); assets.Add(Asset("runtime-prefix", File.ReadAllBytes(runtime), "sample runtime prefix"));
        if (log is not null) assets.Add(Asset("native/LiveLog.dll", log, "verification/native-log/LiveLog.c"));
        assets.Add(Asset("native-input/save.dat", File.ReadAllBytes(Path.Combine(source, "save.dat")), "official original slot v138"));
        VerificationCatalog.WriteManifest(Path.Combine(root, "kit-manifest.json"), new(VerificationManifest.CurrentVersion, "lm3-official-mes-control", [], assets, []));
        File.WriteAllText(Path.Combine(root, "recording-settings.json"), """
            {"logicalWidth":640,"logicalHeight":480,"gameSource":"loose","instructions":"FIX-VIS-01 / FIX-SAVE-01: use CG / recollection, or Continue and slot 0. Import native-input/save.dat for the original supplied slot. See README."}
            """);
        using var archive = VfArchive.Open(Path.Combine(root, "native", "Verify.exe"));
        foreach (var entry in archive.Entries)
            if (!archive.Read(entry, verifyChecksum: true).AsSpan().SequenceEqual(files[entry.Name])) throw new InvalidDataException("Official VF mismatch: " + entry.Name);

        (string Path, uint Label) Resolve(string owner, string value, uint label)
        {
            int colon = value.IndexOf(':', StringComparison.Ordinal); string page = colon < 0 ? value : value[..colon];
            string target = page.Length == 0 ? owner : GamePath.Normalize(Path.ChangeExtension(page, ".lsb"));
            if (!scripts.TryGetValue(target, out var script)) throw new InvalidDataException("Official script target is missing: " + target);
            if (colon >= 0)
            {
                string text = value[(colon + 1)..]; int index = script.Commands.FindIndex(c => c.Type == CommandType.Label && c.Get<LsbString>("Name").Text == text);
                if (index < 0) throw new InvalidDataException("Official label is missing: " + value); label = (uint)index;
            }
            return (target, label);
        }
    }

    private static VerificationAsset Asset(string name, byte[] bytes, string origin) => new(name, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length, origin);
    private static string CompiledPage(string page) => page.Length == 0 ? "" : GamePath.Normalize(Path.ChangeExtension(page, ".lsb"));
}
