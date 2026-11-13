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
        var errors = new List<string>();
        foreach (var directory in new[] { Path.Combine(root, "adv-type1", "ADV-TYPE1"), Path.Combine(root, "mes-control", "runimage") })
        {
            var project = LprProject.Read(File.ReadAllBytes(Path.Combine(directory, "live.lpr")));
            var settings = project.ToProject(); Assert.Equal((640, 480), (settings.Width, settings.Height)); Assert.Equal(15, settings.SystemSettings.Count);
            foreach (var path in Directory.EnumerateFiles(directory, "*.lsc", SearchOption.AllDirectories))
            {
                try
                {
                    var script = LscReader.Read(File.ReadAllBytes(path), project: project);
                    var bytes = script.Write(); var restored = LsbScript.Read(bytes, LmEncoding.Cp932);
                    Assert.Equal(bytes, restored.Write()); count++; commands += script.Commands.Count; texts += script.Commands.Count(c => c.Text is not null);
                }
                catch (Exception ex) { errors.Add(Path.GetRelativePath(root, path) + ": " + ex.Message); }
            }
        }
        output.WriteLine($"Read {count} scripts, {commands} commands, {texts} TextIns.");
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors)); Assert.Equal(172, count);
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
            Assert.Contains(vm.Diagnostics.Unimplemented, u => u.Kind == "media" && u.Name.Contains("タイトル", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void MesControlScenarioCanDisplayDialogueAfterTitleBootstrap()
    {
        using var files = GameFileSystem.Open(Path.Combine(TestResources.OfficialDirectory, "mes-control", "runimage"));
        var vm = LmVm.FromGame(files, new() { InstantText = true });
        var pages = new List<VmTraceEntry>(); vm.Diagnostics.Trace += entry => { if (entry.Kind == "page") pages.Add(entry); };
        long now = 0;
        for (; now < 10000; now += 16) { if (now % 160 == 0) vm.AutoInput(); vm.Update(now); }
        Assert.Empty(vm.Diagnostics.Errors);
        // The headless baseline has no Cinema title-menu hit testing. Enter its first scenario explicitly.
        vm.Start("00000001.lsc");
        for (; now < 60000 && pages.Count == 0 && vm.State != VmState.Faulted; now += 16)
        { if (now % 160 == 0) vm.AutoInput(); vm.Update(now); }
        output.WriteLine($"Scenario: {vm.State}, {vm.InstructionCount} instructions, {pages.Count} pages, {vm.Location}");
        foreach (var error in vm.Diagnostics.Errors) output.WriteLine(error.ToString());
        Assert.Empty(vm.Diagnostics.Errors); Assert.NotEmpty(pages);
        Assert.Contains("眠い", pages[0].Detail, StringComparison.Ordinal);
    }
}
