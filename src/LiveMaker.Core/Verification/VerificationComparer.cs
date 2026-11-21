using System.Globalization;
using System.Text;
using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Image;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Verification;

public sealed record VerificationDifference(string Key, string Reference, string Player, double? Delta = null);
public sealed record VerificationImageComparison(string Key, int Width, int Height, long DifferentPixels, int MaximumChannelDelta, string? DiffPath);
public sealed record VerificationComparison(string KitId, bool Equal, bool Complete, int ComparedValues,
    IReadOnlyList<VerificationDifference> Differences, IReadOnlyList<VerificationImageComparison> Images, IReadOnlyList<string> Errors);

public static class VerificationComparer
{
    /// <summary>Compares observations, never the VM supplement or native scheduling/OS fields.</summary>
    public static VerificationComparison Compare(string referenceDirectory, string playerDirectory, string kitDirectory, string outputDirectory, int? selectedSlot = null, bool allVariables = false)
    {
        var output = Path.GetFullPath(outputDirectory);
        foreach (var input in new[] { referenceDirectory, playerDirectory, kitDirectory })
            if (Path.GetFullPath(input).Equals(output, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Report directory must differ from input directories.");
        Directory.CreateDirectory(output);
        var manifest = JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(kitDirectory, "kit-manifest.json")), VerificationJson.Default.VerificationManifest)
            ?? throw new InvalidDataException("Missing kit manifest.");
        if (manifest.Schema != 1) throw new InvalidDataException("Unsupported verification manifest schema.");
        var errors = new List<string>(); var differences = new List<VerificationDifference>(); var images = new List<VerificationImageComparison>(); int compared = 0;
        var referenceValues = new Dictionary<string, string>(StringComparer.Ordinal); var playerValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var reference = ReadResults(referenceDirectory, kitDirectory, errors, "reference");
        var player = ReadResults(playerDirectory, kitDirectory, errors, "player");
        IEnumerable<int> slots = selectedSlot is { } selected ? [selected] : manifest.Experiments.Where(e => e.Automatic).Select(e => e.Slot).Prepend(0);
        foreach (var slot in slots)
        {
            var key = "slot/" + slot.ToString(CultureInfo.InvariantCulture);
            if (!reference.Slots.TryGetValue(slot, out var a)) errors.Add("reference missing " + key);
            if (!player.Slots.TryGetValue(slot, out var b)) errors.Add("player missing " + key);
            if (a is null || b is null) continue;
            var left = Variables(a, allVariables); var right = Variables(b, allVariables);
            foreach (var (name, value) in left) referenceValues.Add(key + "/" + name, value);
            foreach (var (name, value) in right) playerValues.Add(key + "/" + name, value);
            if (left.Count == 0 || right.Count == 0) errors.Add("No observations in " + key);
            foreach (var name in left.Keys.Union(right.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                left.TryGetValue(name, out var x); right.TryGetValue(name, out var y); compared++;
                if (x == y) continue;
                double? delta = double.TryParse(x, CultureInfo.InvariantCulture, out var nx) && double.TryParse(y, CultureInfo.InvariantCulture, out var ny) ? ny - nx : null;
                differences.Add(new(key + "/" + name, x ?? "<missing>", y ?? "<missing>", delta));
            }
            if (slot == 0 && !allVariables)
            {
                if (!a.Records("Variables").Any(v => v.Text("Name") == "vk_done" && v.Record("Value").Records("Elements").Any(e => e.Get<int>("Value") == 1))) errors.Add("reference did not complete the automatic suite");
                if (!b.Records("Variables").Any(v => v.Text("Name") == "vk_done" && v.Record("Value").Records("Elements").Any(e => e.Get<int>("Value") == 1))) errors.Add("player did not complete the automatic suite");
            }
        }
        if (allVariables)
        {
            if (reference.Status is null || player.Status is null) errors.Add("Missing STATUSSAVEDATA for full-variable comparison.");
            else
            {
                var left = Variables(reference.Status, true); var right = Variables(player.Status, true);
                foreach (var (name, value) in left) referenceValues.Add("status/" + name, value);
                foreach (var (name, value) in right) playerValues.Add("status/" + name, value);
                foreach (var name in left.Keys.Union(right.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
                {
                    compared++; left.TryGetValue(name, out var x); right.TryGetValue(name, out var y);
                    if (x != y) differences.Add(new("status/" + name, x ?? "<missing>", y ?? "<missing>"));
                }
            }
        }
        IEnumerable<string> expectedImages = allVariables ? [] : selectedSlot is null ? manifest.ExpectedScreenshots : selectedSlot == 18 ? ["save:input-final.gal"]
            : selectedSlot == 30 ? ["save:transient-load.gal", "save:transient-cleanup.gal", "save:transient-story.gal"]
            : selectedSlot == 31 ? ["save:movie-missing.gal"]
            : selectedSlot == 33 ? ["save:named-before.gal", "save:named-after.gal", "save:named-chain.gal"]
            : selectedSlot == 35 ? ["save:restore-0016.gal", "save:restore-0250.gal", "save:restore-1000.gal"]
            : selectedSlot == 36 ? ["save:visual-input.gal"] : selectedSlot == 38 ? ["save:cabinet-restored.gal"]
            : selectedSlot == 40 ? new[] { "mpg", "avi" }.SelectMany(format => new[] { "normal", "overlay" }.Select(mode => $"save:video-{format}-{mode}.gal"))
            : selectedSlot == 47 ? new[] { "wmv" }.SelectMany(format => new[] { "normal", "overlay" }.Select(mode => $"save:video-{format}-{mode}.gal"))
            : selectedSlot == 41 ? ["save:host-functions.gal"] : selectedSlot == 42 ? ["save:memo-restored.gal"] : [];
        foreach (var key in expectedImages)
        {
            if (!reference.Images.TryGetValue(key, out var a)) errors.Add("reference missing " + key);
            if (!player.Images.TryGetValue(key, out var b)) errors.Add("player missing " + key);
            if (a is null || b is null) continue;
            ComparePixels(key, Path.GetFileNameWithoutExtension(key[5..]), a, b, output, differences, images);
        }
        var result = new VerificationComparison(manifest.KitId, errors.Count == 0 && differences.Count == 0 && images.All(i => i.DifferentPixels == 0),
            errors.Count == 0, compared, differences, images, errors);
        File.WriteAllText(Path.Combine(output, "reference-values.json"), JsonSerializer.Serialize(referenceValues, VerificationJson.Readable.DictionaryStringString));
        File.WriteAllText(Path.Combine(output, "player-values.json"), JsonSerializer.Serialize(playerValues, VerificationJson.Readable.DictionaryStringString));
        WriteReport(output, result); return result;
    }

    /// <summary>Compares a deliberately paired external frame without inferring timing or resizing pixels.</summary>
    public static VerificationComparison CompareImageFiles(string reference, string player, string outputDirectory)
    {
        var output = Path.GetFullPath(outputDirectory); Directory.CreateDirectory(output);
        var differences = new List<VerificationDifference>(); var images = new List<VerificationImageComparison>();
        ComparePixels("paired-frame", "paired-frame", StandardImageCodec.Decode(File.ReadAllBytes(reference)),
            StandardImageCodec.Decode(File.ReadAllBytes(player)), output, differences, images);
        var result = new VerificationComparison("manual-frame-pair", differences.Count == 0 && images.All(i => i.DifferentPixels == 0), true, 0, differences, images, []);
        WriteReport(output, result); return result;
    }

    private static void ComparePixels(string key, string stem, RgbaImage a, RgbaImage b, string output,
        List<VerificationDifference> differences, List<VerificationImageComparison> images)
    {
        if (a.Width != b.Width || a.Height != b.Height)
        { differences.Add(new(key + "/size", $"{a.Width}x{a.Height}", $"{b.Width}x{b.Height}")); return; }
        var diff = new byte[a.Pixels.Length]; long count = 0; int max = 0;
        for (int p = 0; p < diff.Length; p += 4)
        {
            bool changed = false;
            // Native SaveScreen is 24bpp. Compare visible RGB rather than container alpha encodings.
            for (int c = 0; c < 3; c++)
            { int d = Math.Abs(a.Pixels[p + c] - b.Pixels[p + c]); max = Math.Max(max, d); diff[p + c] = (byte)d; changed |= d != 0; }
            diff[p + 3] = 255; if (changed) count++;
        }
        string? diffPath = null;
        WriteImage(Path.Combine(output, "reference", stem + ".png"), a); WriteImage(Path.Combine(output, "player", stem + ".png"), b);
        if (count != 0) { diffPath = "diff/" + stem + ".png"; WriteImage(Path.Combine(output, diffPath), new(a.Width, a.Height, diff)); }
        images.Add(new(key, a.Width, a.Height, count, max, diffPath));
    }

    private static void WriteReport(string output, VerificationComparison result)
    {
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(result, VerificationJson.Readable.VerificationComparison));
        var markdown = new StringBuilder($"# 实机验证比较\n\n套件：{result.KitId}\n\n结果：{(result.Equal ? "一致" : "有差异或未完成")}；完整性：{result.Complete}；比较值：{result.ComparedValues}。\n\n");
        markdown.AppendLine("默认比较 vk_ 观测变量和脚本截图；--all-variables 同时导出普通变量及持久状态，用于真实游戏往返。转场中间帧、随机粒子、IME、设备听感另按清单审阅；非零差异不自动等同语义错误。\n");
        foreach (var error in result.Errors) markdown.AppendLine("- 缺失/错误：" + error);
        markdown.AppendLine("\n## 变量差异\n\n|键|原版/参考|播放器|数值差|\n|---|---|---|---|");
        foreach (var difference in result.Differences) markdown.AppendLine(CultureInfo.InvariantCulture, $"|{Cell(difference.Key)}|{Cell(difference.Reference)}|{Cell(difference.Player)}|{difference.Delta?.ToString("R", CultureInfo.InvariantCulture)}|");
        markdown.AppendLine("\n## 截图\n\n|键|不同像素|最大通道差|差异图|\n|---|---:|---:|---|");
        foreach (var image in result.Images) markdown.AppendLine(CultureInfo.InvariantCulture, $"|{image.Key}|{image.DifferentPixels}|{image.MaximumChannelDelta}|{(image.DiffPath is null ? "" : "[PNG](" + image.DiffPath + ")")}|");
        File.WriteAllText(Path.Combine(output, "report.md"), markdown.ToString());
    }

    private static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).Replace("\r", "", StringComparison.Ordinal).Replace("\n", "<br>", StringComparison.Ordinal);
    private static void WriteImage(string path, RgbaImage image)
    { Directory.CreateDirectory(Path.GetDirectoryName(path)!); using var stream = File.Create(path); StandardImageCodec.WritePng(image, stream); }

    private static Dictionary<string, string> Variables(SaveRecord slot, bool all = false)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal); var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var variable in slot.Records("Variables"))
        {
            var name = variable.Text("Name"); if (!all && !name.StartsWith("vk_", StringComparison.Ordinal)) continue;
            var identity = name + "@" + variable.Get<int>("CallDepth").ToString(CultureInfo.InvariantCulture) + ":" + variable.Get<byte>("Local").ToString(CultureInfo.InvariantCulture);
            int ordinal = occurrences.GetValueOrDefault(identity); occurrences[identity] = ordinal + 1;
            var key = identity + "/" + ordinal.ToString(CultureInfo.InvariantCulture);
            var value = variable.Record("Value"); result[key + "/type"] = variable.Get<byte>("Type").ToString(CultureInfo.InvariantCulture);
            result[key + "/shape"] = string.Join(',', value.Records("Dimensions").Select(d => d.Get<int>("Value").ToString(CultureInfo.InvariantCulture)));
            if ((variable.Get<byte>("Type") & 0x7f) == 0)
            { result[key + "/expression"] = value.Text("Expression"); result[key + "/target"] = value.Text("TargetName"); continue; }
            var elements = value.Records("Elements");
            for (int i = 0; i < elements.Count; i++) result[key + "/" + i.ToString(CultureInfo.InvariantCulture)] = elements[i]["Value"].Value switch
            { LsbString s => s.Text, Extended80 f => f.Value.ToString("R", CultureInfo.InvariantCulture), IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => throw new InvalidDataException("Unexpected observation value.") };
        }
        if (result.Count != 0 || all)
        {
            if (slot.Kind == "Game")
            {
                result["@state/pushed-groups"] = slot.Fields.Any(f => f.Name == "VariableStack") ? slot.Records("VariableStack").Count.ToString(CultureInfo.InvariantCulture) : "0";
                result["@state/return-frames"] = slot.Record("Project").Records("Frames").Count.ToString(CultureInfo.InvariantCulture);
                if (all)
                {
                    result["@state/script"] = slot.Record("Project").Text("Script");
                    result["@state/pc"] = slot.Record("Project").Get<int>("PC").ToString(CultureInfo.InvariantCulture);
                }
            }
            else if (all) result["@state/read-mark-groups"] = slot.Records("ReadMarks").Count.ToString(CultureInfo.InvariantCulture);
            foreach (var table in slot.Record("Database").Records("Tables").Where(t => all || t.Text("Name").StartsWith("vk_", StringComparison.Ordinal)))
            {
                var key = "@state/db/" + table.Text("Name");
                result[key + "/columns"] = table.Records("Columns").Count.ToString(CultureInfo.InvariantCulture);
                result[key + "/rows"] = table.Records("Rows").Count.ToString(CultureInfo.InvariantCulture);
                for (int row = 0; row < table.Records("Rows").Count; row++)
                    foreach (var field in table.Records("Rows")[row].Fields)
                        result[key + "/" + row.ToString(CultureInfo.InvariantCulture) + "/" + field.Name] = Convert.ToHexString((byte[])field.Value);
            }
        }
        return result;
    }

    private sealed record Results(Dictionary<int, SaveRecord> Slots, Dictionary<string, RgbaImage> Images)
    { public SaveRecord? Status { get; set; } }
    private static Results ReadResults(string directory, string kit, List<string> errors, string side)
    {
        var result = new Results([], new(StringComparer.OrdinalIgnoreCase)); var path = Path.Combine(directory, "save.dat");
        if (!File.Exists(path)) { errors.Add(side + " missing save.dat"); return result; }
        using var archive = VfArchive.Open(path);
        var loose = Path.Combine(kit, "loose"); var executable = Path.Combine(kit, "native", "Verify.exe");
        using var files = Directory.Exists(loose) ? GameFileSystem.Open(loose) : File.Exists(executable) ? GameFileSystem.Open(executable) : null;
        foreach (var entry in archive.Entries)
        {
            try
            {
                var bytes = archive.Read(entry, verifyChecksum: true);
                if (SaveDatFile.TryGetSlotNumber(entry.Name, out var slot))
                    result.Slots.Add(slot, SaveDataCodec.ReadGame(bytes, new SaveReadOptions { ResolveCommand = Resolve,
                        ResolveTrackCount = source => SaveCinemaTracks.Count(files, source, LiveMaker.Core.Text.LmEncoding.Cp932) }));
                else if (entry.Name.Equals("STATUSSAVEDATA", StringComparison.OrdinalIgnoreCase)) result.Status = SaveDataCodec.ReadStatus(bytes);
                else if (entry.Name.StartsWith("save:", StringComparison.OrdinalIgnoreCase) && entry.Name.EndsWith(".gal", StringComparison.OrdinalIgnoreCase))
                    result.Images.Add(entry.Name, GalDecoder.Decode(bytes).Frames[0].Composite);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or ArgumentException)
            { errors.Add(side + " " + entry.Name + ": " + ex.Message); }
        }
        return result;

        SaveCommandKind Resolve(string script, int pc)
        {
            if (files is null) throw new InvalidDataException($"Cannot resolve suspended command without the game: {script}@{pc}.");
            var parsed = new LiveMaker.Core.Vm.VfsScriptSource(files, new()).Load(script);
            if ((uint)pc >= parsed.Commands.Count) return SaveCommandKind.None;
            return parsed.Commands[pc].Type switch
            { CommandType.Wait => SaveCommandKind.Wait, CommandType.Flip => SaveCommandKind.Flip, CommandType.MovieStop => SaveCommandKind.MovieStop, CommandType.TextIns => SaveCommandKind.TextIns, _ => SaveCommandKind.None };
        }
    }
}
