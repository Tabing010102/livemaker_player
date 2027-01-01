using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;

namespace LiveMaker.Tests.Vm;

public sealed class SceneIndexTests
{
    [Theory]
    [InlineData("append")]
    [InlineData("reparent")]
    [InlineData("priority")]
    public void OnlySortingTheDestinationParentPicksUpRenamedSiblings(string trigger)
    {
        var scene = new SceneGraph();
        var middle = scene.Create("middle", SceneObjectKind.Image, "FRONTSURFACE");
        var last = scene.Create("z", SceneObjectKind.Box);
        var child = scene.Create("child", SceneObjectKind.Image, "Z");
        var original = scene.Children("");
        Assert.Equal(new[] { middle, last, child }, scene.DrawOrder());
        scene.Rename(last, "a");
        Assert.Same(original, scene.Children("FRONTSURFACE"));
        Assert.Empty(scene.Children("Z"));
        Assert.Same(child, Assert.Single(scene.Children("A")));
        Assert.Equal("a", child.Parent);
        var other = scene.Create("other", SceneObjectKind.Image, "BACKSURFACE");
        last.Set(PropertyType.PR_PRIORITY, 0);
        scene.Reparent(last, "");
        Assert.Equal(new[] { middle, last, child }, scene.DrawOrder());
        switch (trigger)
        {
            case "append": scene.Create("zz", SceneObjectKind.Box); break;
            case "reparent": scene.Reparent(other, "FRONTSURFACE"); break;
            case "priority": middle.Set(PropertyType.PR_PRIORITY, 1); middle.Set(PropertyType.PR_PRIORITY, 0); break;
        }
        Assert.Equal(new[] { last, child, middle }, scene.DrawOrder().Take(3));
        Assert.Equal(new[] { middle, last }, original);
    }

    [Fact]
    public void SurfaceAndCabinetMovesValidateCyclesBeforeUpdatingEitherIndex()
    {
        var scene = new SceneGraph();
        var box = scene.Create("box", SceneObjectKind.Box, "BACKSURFACE");
        var child = scene.Create("child", SceneObjectKind.Timer, "BOX");
        var cabinet = scene.Create("bag", SceneObjectKind.Cabinet, "\x03");
        Assert.False(scene.InPrimary(child));
        Assert.True(scene.InCabinet(cabinet));
        var rear = scene.DrawOrder(SceneGraph.BackSurface);
        Assert.Equal("Scene parent cycle.", Assert.Throws<InvalidOperationException>(() => scene.Reparent(box, "CHILD")).Message);
        Assert.Same(rear, scene.DrawOrder("BACKSURFACE"));
        Assert.Equal(new[] { box, child }, rear);
        scene.Reparent(box, "BAG");
        Assert.True(scene.InCabinet(child));
        Assert.Empty(scene.Children(SceneGraph.BackSurface));
        Assert.Equal(rear, scene.DrawOrder("bag"));
        scene.Reparent(box, SceneGraph.FrontSurface);
        Assert.Null(scene.Find("bag"));
        Assert.False(cabinet.Alive);
        Assert.True(scene.InPrimary(child));
        Assert.False(scene.InCabinet(child));
        Assert.Equal(rear, scene.DrawOrder());
        scene.Create("bag", SceneObjectKind.Cabinet, "\x03");
        scene.Reparent(box, "bag");
        scene.Delete("BoX");
        Assert.Empty(scene.Objects);
        Assert.Empty(scene.OrderedObjects());
        Assert.Empty(scene.Children("\x03"));
    }

    [Fact]
    public void DuplicateNameMovesChildrenToBackupAndPreservesUnresolvedParentLinks()
    {
        var scene = new SceneGraph();
        var old = scene.Create("face", SceneObjectKind.Image);
        var attached = scene.Create("a", SceneObjectKind.Button, "FACE");
        var waiting = scene.Create("b", SceneObjectKind.Box, "face_2");
        var before = scene.DrawOrder();
        var current = scene.Create("FACE", SceneObjectKind.Image, SceneGraph.BackSurface);
        Assert.Same(old, scene.Find("face_2"));
        Assert.Same(current, scene.Find("face"));
        Assert.Equal("face_2", attached.Parent);
        Assert.Empty(scene.Children("face"));
        Assert.Equal(new[] { old, attached }, before);
        Assert.Equal(new[] { old, attached, waiting }, scene.DrawOrder());
        scene.Rename(old, "FACE_2");
        Assert.Equal("FACE_2", waiting.Parent);
        scene.Delete("face_2");
        Assert.Same(current, Assert.Single(scene.Objects));
        Assert.Empty(scene.DrawOrder());
    }

    [Fact]
    public void RestoreInvalidatesCreationAndSiblingOrderIndependentlyOfRenames()
    {
        var scene = new SceneGraph();
        var z = scene.Create("z", SceneObjectKind.Box);
        var a = scene.Create("a", SceneObjectKind.Box);
        var first = scene.OrderedObjects();
        var oldKey = a.SiblingNameOrderKey;
        Assert.Equal(new[] { a, z }, scene.DrawOrder());
        scene.RestoreSiblingKey(a, SceneNameOrder.Key("zz"));
        Assert.Equal(new[] { z, a }, scene.DrawOrder());
        Assert.Same(first, scene.OrderedObjects());
        scene.RestoreSiblingKey(a, oldKey);
        var siblings = scene.Children("");
        scene.RestoreOrder(z, 77);
        Assert.NotSame(siblings, scene.Children(""));
        var restored = scene.OrderedObjects();
        Assert.Equal(new[] { z, a }, first);
        Assert.Equal(new[] { a, z }, restored);
        scene.Rename(a, "zz");
        scene.Reparent(z, SceneGraph.BackSurface);
        z.Set(PropertyType.PR_PRIORITY, 5);
        Assert.Same(restored, scene.OrderedObjects());
        Assert.Equal(78, scene.Create("next", SceneObjectKind.Timer).Order);
        scene.Clear();
        Assert.All(restored, item => Assert.False(item.Alive));
        Assert.Empty(scene.OrderedObjects());
        Assert.Empty(scene.DrawOrder());
        Assert.Empty(scene.Children(SceneGraph.BackSurface));
    }

    [Fact]
    public void ExistingWalksKeepTheirMembersWhenCallbacksDeleteCreateMoveAndReorder()
    {
        var scene = new SceneGraph();
        var a = scene.Create("a", SceneObjectKind.Box);
        var b = scene.Create("b", SceneObjectKind.Box);
        var c = scene.Create("c", SceneObjectKind.Box);
        var nested = scene.Create("nested", SceneObjectKind.Box, "b");
        var walk = scene.DrawOrder();
        var updates = scene.OrderedObjects();
        List<SceneObject> visited = [];
        foreach (var child in scene.Children(""))
        {
            visited.Add(child);
            if (child != a) continue;
            scene.Delete("b");
            scene.Create("b", SceneObjectKind.Box);
            scene.Reparent(c, "a");
            a.Set(PropertyType.PR_PRIORITY, 10);
        }
        Assert.Equal(new[] { a, b, c }, visited);
        Assert.Equal(new[] { a, b, nested, c }, walk);
        Assert.Equal(new[] { a, b, c, nested }, updates);
        Assert.False(b.Alive); Assert.False(nested.Alive);
        var replacement = scene.Find("b")!;
        Assert.True(replacement.Alive); Assert.NotSame(b, replacement);
        Assert.Equal(new[] { replacement, a, c }, scene.DrawOrder());
        Assert.Equal(new[] { a, c, replacement }, scene.OrderedObjects());
    }

    [Fact]
    public void CascadingRemovalPreservesRegistryOrderAfterSlotReuseAndReparenting()
    {
        var scene = new SceneGraph();
        scene.Create("hole", SceneObjectKind.Box);
        var parent = scene.Create("parent", SceneObjectKind.Box);
        var moved = scene.Create("a", SceneObjectKind.Image);
        scene.Create("b", SceneObjectKind.Image, "parent");
        scene.Reparent(moved, "parent");
        scene.Delete("hole");
        scene.Create("z", SceneObjectKind.Image, "parent");
        var expected = scene.Objects.Where(o => o.Parent == "parent").Append(parent).ToArray();
        List<SceneObject> removed = [];
        scene.Removed += removed.Add;
        scene.Delete("parent");
        Assert.Equal(expected, removed);
    }

    [Fact]
    public void UpdateSkipsAnObjectReplacedBeforeItsTurnUntilNextFrame()
    {
        var source = new MemoryScriptSource();
        source.Add("main.lsb", ExecutionTests.Script(ExecutionTests.Wait("TRUE", 1000)));
        using var vm = new LmVm(source); vm.Start("main.lsb");
        var first = vm.Scene.Create("first", SceneObjectKind.Timer);
        var second = vm.Scene.Create("second", SceneObjectKind.Timer);
        first.Set(PropertyType.PR_AUTOSCRAP, true); second.Set(PropertyType.PR_AUTOSCRAP, true);
        vm.Scene.Removed += item =>
        {
            if (item == first) vm.Scene.Create("second", SceneObjectKind.Timer).Set(PropertyType.PR_AUTOSCRAP, true);
        };
        vm.Update(0);
        Assert.False(first.Alive); Assert.False(second.Alive);
        Assert.True(Assert.Single(vm.Scene.Objects).Alive);
        vm.Update(1);
        Assert.Empty(vm.Scene.Objects);
    }

    [Fact]
    public void AutomaticFocusAndTabUseCurrentVisibleDrawOrder()
    {
        var source = new MemoryScriptSource();
        source.Add("main.lsb", ExecutionTests.Script(ExecutionTests.Wait("TRUE", 1000)));
        using var vm = new LmVm(source); vm.Start("main.lsb");
        var first = vm.Scene.Create("a", SceneObjectKind.Edit);
        var preferred = vm.Scene.Create("m", SceneObjectKind.Memo);
        var last = vm.Scene.Create("z", SceneObjectKind.Slider);
        vm.Scene.Create("zz", SceneObjectKind.Edit).Set(PropertyType.PR_VISIBLE, false);
        vm.Update(0); Assert.Same(preferred, vm.FocusedControl);
        vm.Input.KeysClicked.Add(9); vm.Update(1); Assert.Same(last, vm.FocusedControl);
        vm.Input.KeysClicked.Add(9); vm.Update(2); Assert.Same(first, vm.FocusedControl);
        last.Set(PropertyType.PR_PAUSED, true);
        vm.Input.KeysDown.Add(16); vm.Input.KeysClicked.Add(9); vm.Update(3); Assert.Same(preferred, vm.FocusedControl);
    }

    [Fact]
    public void WarmChildrenDrawAndUpdateWalksAllocateNothing()
    {
        var scene = new SceneGraph();
        var root = scene.Create("parent", SceneObjectKind.Box);
        scene.Create("leaf", SceneObjectKind.Box, "parent");
        scene.Create("sibling", SceneObjectKind.Box);
        int Visit()
        {
            int count = 0;
            foreach (var item in scene.Children("FRONTSURFACE")) count += scene.Children(item.Name).Length;
            foreach (var item in scene.DrawOrder()) if (!scene.InCabinet(item)) count++;
            foreach (var item in scene.OrderedObjects()) if (item.Alive) count++;
            return count;
        }
        Assert.Same(Array.Empty<SceneObject>(), scene.Children("leaf"));
        for (int i = 0; i < 100; i++) Visit();
        int total = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++) total += Visit();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(70_000, total);
        Assert.Equal(0, bytes);
        Assert.True(root.Alive);
    }
}
