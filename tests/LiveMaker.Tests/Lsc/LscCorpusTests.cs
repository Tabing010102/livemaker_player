using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lpr;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Lsc;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Lsc;

public sealed class LscCorpusTests(ITestOutputHelper output)
{
    [Fact]
    public void AllOfficialSourcesCompileAndRoundTripThroughLsb()
    {
        var root = TestResources.OfficialDirectory; var count = 0; var commands = 0; var texts = 0;
        var parameterTypes = new Dictionary<byte, int>();
        var errors = new List<string>();
        foreach (var directory in new[] { Path.Combine(root, "adv-type1", "ADV-TYPE1"), Path.Combine(root, "mes-control", "runimage") })
        {
            var project = LprProject.Read(File.ReadAllBytes(Path.Combine(directory, "live.lpr")));
            var settings = project.ToProject(); Assert.Equal((640, 480), (settings.Width, settings.Height)); Assert.Equal(15, settings.SystemSettings.Count);
            foreach (var path in Directory.EnumerateFiles(directory, "*.lsc", SearchOption.AllDirectories))
            {
                try
                {
                    var source = File.ReadAllBytes(path);
                    string text = new LmEncoding().DecodeText(source);
                    string declared = text.StartsWith("LiveMakerB", StringComparison.Ordinal) ? text.Split('\n')[1].Trim()
                        : System.Text.RegularExpressions.Regex.Match(text, @"<ParamType>(\d+)</ParamType>").Groups[1].Value;
                    byte expected = byte.Parse(declared, System.Globalization.CultureInfo.InvariantCulture);
                    var script = LscReader.Read(source, project: project);
                    AssertDeclaredMasks(text, script);
                    foreach (var type in NativeComponentProperties.Commands)
                        Assert.Empty(script.ComponentProperties(type).Except(NativeComponentProperties.ObservedForCommand(type)));
                    Assert.Equal(expected, script.ParamType);
                    Assert.Equal(expected, script.Write(LsbFileFormat.Legacy, LmEncoding.Cp932)[4]);
                    parameterTypes[expected] = parameterTypes.GetValueOrDefault(expected) + 1;
                    var bytes = script.Write(); var restored = LsbScript.Read(bytes, LmEncoding.Cp932);
                    Assert.Equal(bytes, restored.Write()); count++; commands += script.Commands.Count; texts += script.Commands.Count(c => c.Text is not null);
                }
                catch (Exception ex) { errors.Add(Path.GetRelativePath(root, path) + ": " + ex.Message); }
            }
        }
        output.WriteLine($"Read {count} scripts, {commands} commands, {texts} TextIns.");
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors)); Assert.Equal(172, count);
        Assert.Equal(167, parameterTypes[1]); Assert.Equal(3, parameterTypes[3]); Assert.Equal(2, parameterTypes[4]);
    }

    private static void AssertDeclaredMasks(string text, LsbScript script)
    {
        if (text.StartsWith("LiveMakerB", StringComparison.Ordinal))
        {
            var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            int version = int.Parse(lines[0].AsSpan(10), System.Globalization.CultureInfo.InvariantCulture);
            int first = version == 104 ? 5 : 4, last = int.Parse(lines[first - 1], System.Globalization.CultureInfo.InvariantCulture);
            for (int i = 0; i <= last; i++)
            {
                string row = lines[first + i];
                if (version == 104 && i == last) row = LmEncoding.Cp932.GetString(Convert.FromHexString(row).Select(b => (byte)(b ^ 0x77)).ToArray());
                var expected = row.Split('\t', StringSplitOptions.RemoveEmptyEntries).Select(p => (PropertyType)(int.Parse(p, System.Globalization.CultureInfo.InvariantCulture) + 1)).Order();
                Assert.Equal(expected, script.ComponentProperties((CommandType)i));
            }
        }
        else
        {
            string param = System.Text.RegularExpressions.Regex.Match(text, @"<Param>.*?</Param>", System.Text.RegularExpressions.RegexOptions.Singleline).Value;
            var table = System.Xml.Linq.XElement.Parse(param);
            foreach (var row in table.Elements())
            {
                var expected = row.Elements().Where(p => p.Value == "1").Select(p => Enum.Parse<PropertyType>(p.Name.LocalName switch
                { "PR_PARAM1" => "PR_PARAM", "PR_PADDINGRIGHT" => "PR_PADDING_RIGHT", _ => p.Name.LocalName })).Order();
                Assert.Equal(expected, script.ComponentProperties(Enum.Parse<CommandType>(row.Name.LocalName)));
            }
        }
    }

    [Theory]
    [InlineData("adv-type1/ADV-TYPE1")]
    [InlineData("mes-control/runimage")]
    public void OfficialProjectTrace(string relative)
    {
        using var files = GameFileSystem.Open(Path.Combine(TestResources.OfficialDirectory, relative));
        var vm = LmVm.FromGame(files, new() { InstantText = true });
        long click = 0;
        for (long now = 0; now <= 60000 && vm.InstructionCount < 70000; now += 16)
        {
            if (now >= click) { vm.AutoInput(); click = now + 160; }
            vm.Update(now); if (vm.State is VmState.Faulted or VmState.Terminated or VmState.Completed) break;
        }
        output.WriteLine($"{relative}: {vm.State}, {vm.InstructionCount} instructions, {vm.PageCount} pages, {vm.Location}");
        foreach (var error in vm.Diagnostics.Errors) output.WriteLine(error.ToString());
        foreach (var missing in vm.Diagnostics.Unimplemented.Take(10)) output.WriteLine($"{missing.Kind}: {missing.Name} ({missing.Count})");
        if (relative.StartsWith("adv-type1", StringComparison.Ordinal))
        {
            Assert.Contains("履歴初期化", Assert.Single(vm.Diagnostics.Errors).Detail, StringComparison.Ordinal);
            Assert.Empty(new VfsScriptSource(files, new()).Load("メッセージボックス作成.lsc").Commands);
            Assert.False(files.Exists("0000006D.lsc"));
        }
        else
        {
            Assert.Empty(vm.Diagnostics.Errors); Assert.True(vm.InstructionCount > 1000);
            Assert.True(vm.PageCount > 0);
            Assert.DoesNotContain(vm.Diagnostics.Unimplemented, u => u.Kind == "media" && u.Name.StartsWith("timeline:", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void MesControlDefaultTraceDisplaysDialogue()
    {
        using var files = GameFileSystem.Open(Path.Combine(TestResources.OfficialDirectory, "mes-control", "runimage"));
        var vm = LmVm.FromGame(files, new() { InstantText = true });
        var pages = new List<VmTraceEntry>(); vm.Diagnostics.Trace += entry => { if (entry.Kind == "page") pages.Add(entry); };
        long now = 0;
        for (; now < 60000 && pages.Count == 0 && vm.State != VmState.Faulted; now += 16)
        { if (now % 160 == 0) vm.AutoInput(); vm.Update(now); }
        output.WriteLine($"Scenario: {vm.State}, {vm.InstructionCount} instructions, {pages.Count} pages, {vm.Location}");
        foreach (var error in vm.Diagnostics.Errors) output.WriteLine(error.ToString());
        Assert.Empty(vm.Diagnostics.Errors); Assert.NotEmpty(pages);
        Assert.Contains("眠い", pages[0].Detail, StringComparison.Ordinal);
    }
}
