using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;

namespace LiveMaker.Tests.Vm;

public sealed class SceneOrderTests
{
    [Theory]
    [InlineData("our_image", "sample_image")]
    [InlineData("Z_upper", "a_lower")]
    [InlineData("_mark", "alpha")]
    [InlineData("愛", "悪")]
    [InlineData("a", "aa")]
    public void EqualPriorityUsesCaseSensitiveUnsignedCp932Bytes(string behind, string front)
    {
        var scene = new SceneGraph(); scene.Create(front, SceneObjectKind.Image); scene.Create(behind, SceneObjectKind.Box);
        Assert.Equal(new[] { behind, front }, scene.DrawOrder().Select(o => o.Name));
        scene.Delete(behind); scene.Create(behind, SceneObjectKind.Menu);
        Assert.Equal(new[] { behind, front }, scene.DrawOrder().Select(o => o.Name));
    }

    [Fact]
    public void PriorityRenameReparentAndSurfaceTransfersRecomputeSiblingOrder()
    {
        var scene = new SceneGraph(); var z = scene.Create("z", SceneObjectKind.Box); var a = scene.Create("a", SceneObjectKind.Caption);
        a.Set(PropertyType.PR_PRIORITY, 1); Assert.Equal(new[] { z, a }, scene.Children(""));
        a.Set(PropertyType.PR_PRIORITY, 0); Assert.Equal(new[] { a, z }, scene.Children(""));
        scene.Rename(z, "_z"); Assert.Equal(new[] { a, z }, scene.Children(""));
        scene.Reparent(z, SceneGraph.BackSurface); Assert.Equal(new[] { z }, scene.Children(SceneGraph.BackSurface));
        scene.Reparent(z, ""); Assert.Equal(new[] { z, a }, scene.Children(""));
        var child = scene.Create("zz-child", SceneObjectKind.Image, z.Name); child.Set(PropertyType.PR_PRIORITY, 999);
        Assert.Equal(new[] { z, child, a }, scene.DrawOrder()); // A child cannot escape the parent's layer.
    }

    [Fact]
    public void UnicodeOnlyNamesHaveDistinctDeterministicExtensionKeys()
    {
        Assert.NotEqual(0, SceneNameOrder.Compare("😀", "😁"));
        Assert.True(SceneNameOrder.Compare("悪", "😀") < 0);
        var native = LmEncoding.Cp932.GetString([0xff, 0xf0, 0x9f, 0x99, 0x82]);
        Assert.True(SceneNameOrder.Compare(native, "🙂") < 0); // FF + UTF-8 alone could collide with valid CP932.
    }
}
