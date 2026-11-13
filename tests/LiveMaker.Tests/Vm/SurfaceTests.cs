using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class SurfaceTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NativeBackLiteralIsHiddenUntilFlipAndChildrenFollowTheirRoot(bool stay, bool delete)
    {
        var source = new MemoryScriptSource();
        source.Add("main.lsb", Script(Command(CommandType.Flip,
            ("Act", ExpressionParser.Parse(stay ? "1" : "0")),
            ("Delete", ExpressionParser.Parse(delete ? "TRUE" : "FALSE")),
            ("Targets", new List<LiveParser> { ExpressionParser.Parse("\"keep\"") }))));
        var vm = new LmVm(source);
        var keep = vm.Scene.Create("keep", SceneObjectKind.Box);
        var old = vm.Scene.Create("old", SceneObjectKind.Image);
        var next = vm.Scene.Create("next", SceneObjectKind.Image, "\x01");
        var child = vm.Scene.Create("child", SceneObjectKind.Image, "next");
        Assert.Equal("\x01", vm.Expressions.Evaluator.Evaluate("BACKSURFACE").AsString());
        Assert.Equal("", vm.Expressions.Evaluator.Evaluate("FRONTSURFACE").AsString());
        Assert.False(vm.Scene.InPrimary(child));
        Assert.Equal(["keep", "old"], vm.Scene.DrawOrder().Select(o => o.Name));
        vm.Start("main.lsb"); vm.Update(0);
        Assert.Empty(vm.Diagnostics.Errors);
        Assert.True(vm.Scene.InPrimary(next)); Assert.True(vm.Scene.InPrimary(child));
        Assert.Equal("next", child.Parent);
        if (delete) Assert.Null(vm.Scene.Find("old"));
        else Assert.Equal(!stay, vm.Scene.InPrimary(old));
        Assert.Equal(stay, vm.Scene.InPrimary(keep));
        Assert.Empty(vm.Diagnostics.Errors);
    }
}
