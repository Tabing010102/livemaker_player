using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class ObjectNamingTests
{
    [Fact]
    public void DuplicateImagePreservesOldGeometryBeforeEvaluatingNewParameters()
    {
        var create = Command(CommandType.ImgNew);
        foreach (var (property, expression) in new (PropertyType, string)[] {
            (PropertyType.PR_NAME, "\"face\""), (PropertyType.PR_PARENT, "\"BACKSURFACE\""),
            (PropertyType.PR_LEFT, "GetProp(\"face_2\", PR_LEFT)"), (PropertyType.PR_TOP, "GetProp(\"face_2\", PR_TOP)"),
            (PropertyType.PR_PRIORITY, "GetProp(\"face_2\", PR_PRIORITY)"), (PropertyType.PR_TAG, "GetProp(\"face_2\", PR_TAG)") })
            create.Components.Add(new(property, ExpressionParser.Parse(expression)));
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(create));
        using var vm = new LmVm(scripts);
        var original = vm.Scene.Create("face", SceneObjectKind.Image);
        original.Set(PropertyType.PR_LEFT, 300); original.Set(PropertyType.PR_TOP, 50);
        original.Set(PropertyType.PR_PRIORITY, 250); original.Set(PropertyType.PR_TAG, "expression");
        var child = vm.Scene.Create("child", SceneObjectKind.Box, "face");
        var removed = new List<SceneObject>(); vm.Scene.Removed += removed.Add;
        vm.Start("main.lsb"); vm.Update(0);
        Assert.Empty(vm.Diagnostics.Errors); Assert.Empty(removed);
        Assert.Same(original, vm.Scene.Find("face_2")); Assert.Equal("face_2", child.Parent);
        var current = vm.Scene.Find("face")!; Assert.NotSame(original, current);
        Assert.Equal(SceneGraph.BackSurface, current.Parent); Assert.Equal(SceneGraph.FrontSurface, original.Parent);
        foreach (var property in new[] { PropertyType.PR_LEFT, PropertyType.PR_TOP, PropertyType.PR_PRIORITY, PropertyType.PR_TAG })
            Assert.Equal(original.Get(property), current.Get(property));
        vm.Scene.Delete("face"); Assert.Same(child, vm.Scene.Find("child"));
        vm.Scene.Delete("face_2"); Assert.Null(vm.Scene.Find("child"));
    }

    [Theory]
    [InlineData("face", "face_3", "face_2")]
    [InlineData("face_2", "face_4", "face_3")]
    [InlineData("face_1", "face_1_2", "face_2")]
    [InlineData("face_02", "face_2", "face_3")]
    [InlineData("face_x", "face_x_2", "face_2")]
    [InlineData("_2", "_2_2", "_3")]
    public void VisualRenameUsesTheFirstAvailableNativeNumericSuffix(string oldName, string backupName, string occupied)
    {
        var scene = new SceneGraph();
        var previous = scene.Create(oldName, SceneObjectKind.Box); var reserved = scene.Create(occupied, SceneObjectKind.Image);
        var current = scene.Create("incoming", SceneObjectKind.Message);
        var child = scene.Create("child", SceneObjectKind.Box, oldName);
        scene.Rename(current, oldName);
        Assert.Same(previous, scene.Find(backupName)); Assert.Equal(backupName, child.Parent);
        Assert.Same(current, scene.Find(oldName)); Assert.Same(reserved, scene.Find(occupied));
        scene.Rename(current, oldName.ToUpperInvariant()); Assert.Equal(4, scene.Objects.Count);
        Assert.Same(current, scene.Find(oldName));
    }

    [Theory]
    [InlineData(SceneObjectKind.Timer)]
    [InlineData(SceneObjectKind.Sound)]
    [InlineData(SceneObjectKind.PropMotion)]
    public void NonvisualObjectsRetainReplacementSemantics(SceneObjectKind kind)
    {
        var scene = new SceneGraph(); var previous = scene.Create("same", kind);
        var removed = new List<SceneObject>(); scene.Removed += removed.Add;
        var current = scene.Create("same", kind);
        Assert.Same(previous, Assert.Single(removed)); Assert.Same(current, Assert.Single(scene.Objects));
    }
}
