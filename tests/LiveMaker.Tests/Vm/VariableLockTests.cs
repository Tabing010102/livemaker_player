using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;

namespace LiveMaker.Tests.Vm;

public sealed class VariableLockTests
{
    [Fact]
    public void ReleasingADormantCoordinateDoesNotReleaseItsFormerOffset()
    {
        var a = new LmVariable(OperandType.Integer); a.Resize(2, 3); var dormant = a.Hold([1, 2], 91);
        a.Resize(3, 2); var survivor = a.Hold([2, 1], 72); // same flat offset, different coordinate
        a.Release(dormant); a.Set(10, 5); Assert.Equal(72, a.Get(5).AsInt()); Assert.Equal(1, survivor.BlockedWrites);
        a.Release(survivor); a.Set(10, 5); Assert.Equal(10, a.Get(5).AsInt());
    }
    [Fact]
    public void LogicalCoordinatesSurviveShapeAndBulkWritesWithoutLockingAdjacentValues()
    {
        var store = new VariableStore();
        var a = store.Declare("a", OperandType.Integer, VariableScope.Global, () => 1); a.Resize(2, 3);
        store.PushValues(["a"]); // PopValues -> CopyFrom, back to the old shape/values
        var held = a.Hold([1, 1], 90); ValueReference.For(a).Element([1, 1]).Set(42);
        Assert.Equal(90, a.Get(4).AsInt()); Assert.Equal(1, held.BlockedWrites);
        a.Resize(2, 5); a.Set(23, 4); // The old flat offset is no longer protected.
        Assert.Equal(90, a.Get(6).AsInt()); Assert.Equal(23, a.Get(4).AsInt()); Assert.Equal(2, held.BlockedWrites);
        a.Replace([1, 2, 3]); a.Set(17, 1); Assert.Equal(17, a.Get(1).AsInt()); Assert.Equal(2, held.BlockedWrites);
        store.PopValues(); Assert.Equal(90, a.Get(4).AsInt()); Assert.Equal(3, held.BlockedWrites);
        var held2 = a.Hold([0, 1], 11); a.Release(held); a.Set(9, 4); a.Set(3, 1);
        Assert.Equal(9, a.Get(4).AsInt()); Assert.Equal(11, a.Get(1).AsInt()); Assert.Equal(1, held2.BlockedWrites);
        a.Release(held2); a.Replace([2, 3]); var one = a.Hold([1], 99); a.Replace([7, 8]);
        Assert.Equal(99, a.Get(1).AsInt()); Assert.Equal(1, one.BlockedWrites);
        a.Release(one); a.Replace([7, 8]); Assert.Equal(8, a.Get(1).AsInt());
    }
}
