using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;

namespace LiveMaker.Tests.Vm;

public sealed class VariableStoreTests
{
    [Fact]
    public void LocalShadowsGlobalOnlyAtItsOwningDepthAndAutoDestroyIsInherited()
    {
        var store = new VariableStore();
        store.Declare("n", OperandType.Integer, VariableScope.Global, () => 1);
        store.Depth = 1;
        store.Declare("n", OperandType.Integer, VariableScope.Local, () => 2);
        store.Declare("a", OperandType.String, VariableScope.AutoDestroy, () => "caller");
        Assert.Equal(2, store.Find("n")!.Variable.Get().AsInt());
        store.Depth = 2;
        Assert.Equal(1, store.Find("n")!.Variable.Get().AsInt());
        Assert.Equal("caller", store.Find("a")!.Variable.Get().AsString());
        store.Declare("a", OperandType.String, VariableScope.AutoDestroy, () => "callee");
        store.ReturnFrom(2); store.Depth = 1;
        Assert.Equal("callee", store.Find("a")!.Variable.Get().AsString());
        store.ReturnFrom(1); store.Depth = 0;
        Assert.Null(store.Find("a")); Assert.Equal(1, store.Find("n")!.Variable.Get().AsInt());
    }
    [Fact]
    public void StatusVariableSkipsInitializerAndSurvivesReset()
    {
        var store = new VariableStore();
        store.Declare("status", OperandType.Integer, VariableScope.Status, () => 42);
        store.Declare("STATUS", OperandType.Integer, VariableScope.Global, () => throw new InvalidOperationException());
        store.Clear();
        Assert.Equal(42, store.Find("status")!.Variable.Get().AsInt());
    }
}
