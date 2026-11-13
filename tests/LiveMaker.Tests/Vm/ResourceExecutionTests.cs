using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lpb;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Vm;

public sealed class ResourceExecutionTests
{
    [Fact]
    public void LivenyanNestedEventFixtureRestoresCallArguments()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("evt3"));
        var vm = LmVm.FromGame(files);
        vm.Expressions.Variables.Declare("first_ok", OperandType.Integer, VariableScope.Global, () => 1);
        vm.Expressions.Variables.Declare("restored_ok", OperandType.Integer, VariableScope.Global, () => 0);
        for (var now = 0; now < 100 && vm.State != VmState.Completed; now++) vm.Update(now);
        Assert.Empty(vm.Diagnostics.Errors); Assert.Equal(VmState.Completed, vm.State);
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("first_ok").AsInt());
        Assert.Equal(1, vm.Expressions.Evaluator.Evaluate("restored_ok").AsInt());
    }
    [Fact]
    public void LivenyanRenderFixtureCreatesParentedImageAndWaitsOnVirtualClock()
    {
        using var files = GameFileSystem.Open(TestResources.FixturePath("render"));
        var vm = LmVm.FromGame(files); vm.Update(0); vm.Update(1); vm.Update(2);
        Assert.Empty(vm.Diagnostics.Errors);
        var image = Assert.Single(vm.Scene.Objects, o => o.Kind == SceneObjectKind.Image);
        Assert.Equal("土台", image.Parent); Assert.Equal((10, 10), vm.Scene.Position(image));
        Assert.True(image.Get(PropertyType.PR_WIDTH).AsInt() > 0); Assert.Equal(VmState.Waiting, vm.State);
        vm.Update(100001); Assert.Equal(VmState.Waiting, vm.State);
        vm.Update(100002); vm.Update(100003); Assert.Equal(VmState.Completed, vm.State);
    }
    [Fact]
    public void SampleTraceReachesDialogueAndFollowingPagesWithoutFaults()
    {
        using var files = GameFileSystem.Open(TestResources.SampleGameDirectory);
        var vm = LmVm.FromGame(files, new() { InstantText = true }); var pages = new List<VmTraceEntry>();
        vm.Diagnostics.Trace += e => { if (e.Kind == "page") pages.Add(e); };
        long click = 0;
        for (long now = 0; now <= 60000 && vm.InstructionCount < 70000 && vm.PageCount < 11; now += 16)
        {
            if (now >= click) { vm.AutoInput(); click = now + 160; }
            vm.Update(now); if (vm.State == VmState.Faulted) break;
        }
        Assert.Empty(vm.Diagnostics.Errors);
        Assert.True(pages.Count >= 11, $"Only {pages.Count} pages at {vm.Location}.");
        Assert.Contains(pages, p => p.Page == 1 && p.Location!.Instruction == 135);
        Assert.Contains(pages, p => p.Page == 2 && p.Location!.Instruction == 135);
        Assert.DoesNotContain(vm.Diagnostics.Unimplemented, u => u.Kind == "func");
    }
    [Fact]
    public void RealProjectFolderTailsAndAllSampleAudioHeadersAreReadable()
    {
        using var files = GameFileSystem.Open(TestResources.SampleGameDirectory);
        var encoding = new LmEncoding(); var sample = LpbProject.Read(files.ReadAllBytes("live.lpb"), encoding.GameEncoding);
        Assert.Equal(112, sample.ReadFolders().Count);
        var official = LpbProject.Read(File.ReadAllBytes(Path.Combine(TestResources.OfficialDirectory, "adv-type1", "ADV-TYPE1", "live.lpb")), encoding.GameEncoding);
        Assert.Equal(11, official.ReadFolders().Count);
        var audio = files.Archive!.Entries.Where(e => e.Name.EndsWith(".mid", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.Equal(221, audio.Length);
        foreach (var entry in audio)
        {
            var duration = AudioDuration.Read(files.ReadAllBytes(entry.Name));
            Assert.True(duration.Milliseconds > 0, entry.Name);
            Assert.InRange(duration.RepeatPositionMs, 0, duration.Milliseconds);
        }
    }
}
