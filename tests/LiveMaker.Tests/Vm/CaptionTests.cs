using System.Text.Json;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Vm;

public sealed class CaptionTests
{
    [Fact]
    public void CaptionUsesItsLongestRowAndRemeasuresAfterTextOrFontChanges()
    {
        using var vm = new LmVm(new MemoryScriptSource());
        var owner = vm.Scene.Create("caption", SceneObjectKind.Caption);
        vm.SetProperty(owner.Name, PropertyType.PR_FONTHEIGHT, 20);
        vm.SetProperty(owner.Name, PropertyType.PR_LINESPACE, 4);
        vm.SetProperty(owner.Name, PropertyType.PR_TEXT, "長い説明\r\n短い");
        Assert.Equal(80, vm.GetProperty(owner.Name, PropertyType.PR_WIDTH).AsInt());
        Assert.Equal(44, vm.GetProperty(owner.Name, PropertyType.PR_HEIGHT).AsInt());
        vm.SetProperty(owner.Name, PropertyType.PR_FONTHEIGHT, 30);
        Assert.Equal(120, vm.GetProperty(owner.Name, PropertyType.PR_WIDTH).AsInt());
        vm.SetProperty(owner.Name, PropertyType.PR_TEXT, "");
        Assert.Equal(0, vm.GetProperty(owner.Name, PropertyType.PR_WIDTH).AsInt());
        Assert.Equal(0, vm.GetProperty(owner.Name, PropertyType.PR_HEIGHT).AsInt());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 10)]
    [InlineData(2, 20)]
    public void ImageCaptionMeasuresCellsInsteadOfTheAtlasAndAlignsRows(int align, int secondRowX)
    {
        using var vm = new LmVm(new MemoryScriptSource());
        var owner = vm.Scene.Create("digits", SceneObjectKind.CgCaption);
        owner.Set(PropertyType.PR_WIDTH, 300); owner.Set(PropertyType.PR_HEIGHT, 104);
        owner.Set(PropertyType.PR_ORIGWIDTH, 300); owner.Set(PropertyType.PR_ORIGHEIGHT, 104);
        owner.Set(PropertyType.PR_MAPTEXT, "0123幸"); owner.Set(PropertyType.PR_TEXT, "2 幸\r\n3");
        owner.Set(PropertyType.PR_GLYPHWIDTH, 10); owner.Set(PropertyType.PR_GLYPHHEIGHT, 16);
        owner.Set(PropertyType.PR_LINESPACE, 3); owner.Set(PropertyType.PR_HALIGN, align);
        var layout = CgCaptionLayout.Create(owner);
        Assert.Equal(30, vm.GetProperty(owner.Name, PropertyType.PR_WIDTH).AsInt());
        Assert.Equal(35, vm.GetProperty(owner.Name, PropertyType.PR_HEIGHT).AsInt());
        Assert.Equal(300, vm.GetProperty(owner.Name, PropertyType.PR_ORIGWIDTH).AsInt());
        Assert.Equal([new(2, 0, 0), new(4, 20, 0), new CaptionCell(3, secondRowX, 19)], layout.Cells);
        owner.Set(PropertyType.PR_TEXT, "1");
        Assert.Equal(10, vm.GetProperty(owner.Name, PropertyType.PR_WIDTH).AsInt());
        Assert.Equal(16, vm.GetProperty(owner.Name, PropertyType.PR_HEIGHT).AsInt());
    }

    [Fact]
    public void SampleStatusCaptionsFitThePanelAndLuckHasThreeSourceCells()
    {
        using var files = GameFileSystem.Open(TestResources.SampleGameDirectory);
        using var vm = LmVm.FromGame(files, new() { InstantText = true });
        for (long now = 0; now < 90000 && vm.PageCount < 3 && vm.State != VmState.Faulted; now += 16)
        { if (now % 160 == 0) vm.AutoInput(); vm.Update(now); }
        Assert.Empty(vm.Diagnostics.Errors); Assert.True(vm.PageCount >= 3);
        var captions = vm.Scene.Objects.Where(o => o.Kind == SceneObjectKind.CgCaption && vm.Scene.InPrimary(o)).ToArray();
        Assert.NotEmpty(captions);
        var evidence = captions.Select(o => new { o.Name, o.Parent, o.Origin, Text = o.Get(PropertyType.PR_TEXT).AsString(),
            Map = o.Get(PropertyType.PR_MAPTEXT).AsString(), Source = o.Get(PropertyType.PR_SOURCE).AsString(),
            Left = o.Get(PropertyType.PR_LEFT).AsInt(), Top = o.Get(PropertyType.PR_TOP).AsInt(), Layout = CgCaptionLayout.Create(o) }).ToArray();
        File.WriteAllText(Path.Combine(TestArtifacts.DirectoryFor("captions"), "sample-status.json"), JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.All(evidence, item => { Assert.InRange(item.Top, 0, 100); Assert.InRange(item.Layout.Height, 1, 40); });
        var luck = Assert.Single(captions, o => o.Get(PropertyType.PR_TEXT).AsString().Contains('幸', StringComparison.Ordinal));
        Assert.Equal("幸幸幸", luck.Get(PropertyType.PR_TEXT).AsString());
        Assert.Equal(3, CgCaptionLayout.Create(luck).Cells.Count);
    }
}
