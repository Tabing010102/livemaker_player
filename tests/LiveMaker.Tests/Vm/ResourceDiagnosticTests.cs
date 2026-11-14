using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Vm;

public sealed class ResourceDiagnosticTests
{
    [Fact]
    public void EmptySlotPreviewsAreNotMissingAssetsButOccupiedSlotsAndOtherSourcesAre()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("resource-empty"));
        using var vm = new LmVm(new MemoryScriptSource()) { Files = files };
        vm.AttachSaves(new(new())); vm.Scene.Create("preview", SceneObjectKind.Image);
        vm.SetProperty("preview", PropertyType.PR_SOURCE, "save:__savescr7.gal");
        Assert.Empty(vm.Diagnostics.Unimplemented);
        Assert.Equal("empty-save-thumbnail", Assert.Single(vm.Diagnostics.ResourceNotices).Kind);
        Assert.False(files.Exists("save:__savescr7.gal"));
        Assert.True(vm.SaveGame(7, "occupied"));
        vm.SetProperty("preview", PropertyType.PR_SOURCE, "save:__savescr7.gal");
        Assert.Contains(vm.Diagnostics.Unimplemented, i => i.Name == "save:__savescr7.gal");
        vm.SetProperty("preview", PropertyType.PR_SOURCE, "save:other.gal");
        vm.SetProperty("preview", PropertyType.PR_SOURCE, "mem:__workscr.gal");
        Assert.Contains(vm.Diagnostics.Unimplemented, i => i.Name == "save:other.gal");
        Assert.Contains(vm.Diagnostics.Unimplemented, i => i.Name == "mem:__workscr.gal");
    }

    [Fact]
    public void MissingTransientIsClassifiedOnlyWhenRestoringItsSavedReference()
    {
        using var files = GameFileSystem.Open(TestArtifacts.DirectoryFor("resource-empty"));
        files.WriteAllBytes("mem:work.gal", GalEncoder.Encode(new RgbaImage(2, 1, [255, 0, 0, 255, 0, 255, 0, 255])));
        using var original = new LmVm(new MemoryScriptSource()) { Files = files };
        original.Scene.Create("image", SceneObjectKind.Image); original.SetProperty("image", PropertyType.PR_SOURCE, "mem:work.gal");
        original.SaveGame(0, "test"); files.RemoveMemoryFile("mem:work.gal");
        using var restored = new LmVm(new MemoryScriptSource()) { Files = files }; restored.AttachSaves(original.Saves!);
        Assert.True(restored.LoadGame(0)); Assert.Empty(restored.Diagnostics.Unimplemented);
        Assert.Equal("restored-transient-missing", Assert.Single(restored.Diagnostics.ResourceNotices).Kind);
        var media = new GameMediaCache(files, LmEncoding.Cp932) { Diagnostic = restored.ReportMissingResource };
        Assert.All(media.Image("mem:work.gal")!.Pixels, b => Assert.Equal(0, b));
        files.WriteAllBytes("mem:work.gal", GalEncoder.Encode(new RgbaImage(1, 1, [0, 0, 255, 255])));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, media.Image("mem:work.gal")!.Pixels);
        files.RemoveMemoryFile("mem:work.gal");
        restored.SetProperty("image", PropertyType.PR_SOURCE, "mem:work.gal");
        Assert.Contains(restored.Diagnostics.Unimplemented, i => i.Name == "mem:work.gal");
    }

    [Fact]
    public void OfficialNativeWorkScreenIsDiscardedByTheAfterLoadScriptBeforeContinuation()
    {
        string game = Path.Combine(TestResources.OfficialDirectory, "mes-control", "runimage");
        string saves = TestArtifacts.DirectoryFor("native-resources/saves-" + Guid.NewGuid().ToString("N"));
        using var files = GameFileSystem.Open(game, saveDirectory: saves);
        using var vm = LmVm.FromGame(files, new() { TraceInstructions = true });
        vm.AttachSaves(new(new(), saves, game)); Assert.True(vm.LoadGame(0));
        Assert.DoesNotContain(vm.Saves!.File.Entries, e => e.Name.StartsWith("mem:", StringComparison.OrdinalIgnoreCase));
        var before = vm.Scene.Objects.Where(o => o.Get(PropertyType.PR_SOURCE).AsString().StartsWith("mem:", StringComparison.OrdinalIgnoreCase))
            .Select(o => new { o.Name, o.Parent, InCabinet = vm.Scene.InCabinet(o), Primary = vm.Scene.InPrimary(o), Source = o.Get(PropertyType.PR_SOURCE).AsString() }).ToArray();
        Assert.Equal("mem:__workscr.gal", Assert.Single(before).Source);
        var removals = new List<object>();
        vm.Scene.Removed += o => { if (o.Get(PropertyType.PR_SOURCE).AsString() == "mem:__workscr.gal") removals.Add(new { vm.Now, vm.Location, o.Name }); };
        var trace = new List<VmTraceEntry>(); vm.Diagnostics.Trace += e => { if (e.Kind == "cmd" && e.TimeMs < 16) trace.Add(e); };
        for (long now = 0; now < 2000 && vm.State != VmState.Faulted; now += 16) vm.Update(now);
        var options = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        File.WriteAllText(Path.Combine(TestArtifacts.DirectoryFor("native-resources"), "restoration.json"), JsonSerializer.Serialize(new { Before = before,
            After = vm.Scene.Objects.Where(o => o.Get(PropertyType.PR_SOURCE).AsString().StartsWith("mem:", StringComparison.OrdinalIgnoreCase)).Select(o => new { o.Name, o.Parent }), Trace = trace,
            Notices = vm.Diagnostics.ResourceNotices, Removals = removals }, options));
        Assert.Empty(vm.Diagnostics.Errors);
        Assert.DoesNotContain(vm.Scene.Objects, o => o.Get(PropertyType.PR_SOURCE).AsString() == "mem:__workscr.gal");
        Assert.Contains(vm.Diagnostics.ResourceNotices, n => n.Kind == "restored-transient-missing" && n.Source == "mem:__workscr.gal");
        Assert.DoesNotContain(vm.Diagnostics.Unimplemented, i => i.Name == "mem:__workscr.gal");
        Assert.Single(removals);
    }
}
