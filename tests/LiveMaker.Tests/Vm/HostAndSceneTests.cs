using System.Buffers.Binary;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Vm;

namespace LiveMaker.Tests.Vm;

public sealed class HostAndSceneTests
{
    [Fact]
    public void PropertyDefaultsPreserveTypedFallbacksAndSpecialGetters()
    {
        foreach (var property in Enum.GetValues<PropertyType>().Concat([(PropertyType)(-1), (PropertyType)int.MaxValue]))
        {
            string name = property.ToString();
            bool text = name.StartsWith("PR_ON", StringComparison.Ordinal) || name.Contains("SOURCE", StringComparison.Ordinal)
                || name is "PR_NAME" or "PR_PARENT" or "PR_TEXT" or "PR_FONTNAME" or "PR_TAG" or "PR_CURSOR" or "PR_MAPTEXT";
            Assert.Equal(text ? LmValue.Empty : LmValue.Zero, PropertyDefaults.Value(property));
        }
        var scene = new SceneGraph();
        foreach (var kind in new[] { SceneObjectKind.Edit, SceneObjectKind.Memo, SceneObjectKind.Button })
        {
            var obj = scene.Create(kind.ToString(), kind, SceneGraph.BackSurface);
            obj.Set(PropertyType.PR_NAME, "stored"); obj.Set(PropertyType.PR_PARENT, "stored"); obj.Set(PropertyType.PR_HANDLEKEY, false);
            Assert.Equal(kind.ToString(), obj.Get(PropertyType.PR_NAME).AsString());
            Assert.Equal(SceneGraph.BackSurface, obj.Get(PropertyType.PR_PARENT).AsString());
            Assert.Equal(kind != SceneObjectKind.Button, obj.Get(PropertyType.PR_HANDLEKEY).AsBool());
            Assert.Equal(LmValue.Zero, obj.Get((PropertyType)(-1)));
            obj.Set((PropertyType)(-1), "extension"); Assert.Equal("extension", obj.Get((PropertyType)(-1)).AsString());
        }
    }

    [Fact]
    public void MidiTempoMapRepeatPointAndPausedClockAreDeterministic()
    {
        byte[] track = [0, 0xff, 0x51, 3, 7, 0xa1, 0x20, 0x81, 0x70, 0xb0, 111, 0,
            0x81, 0x70, 0xff, 0x51, 3, 15, 0x42, 0x40, 0x83, 0x60, 0xff, 0x2f, 0];
        byte[] data = new byte[22 + track.Length]; "MThd"u8.CopyTo(data); BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), 6);
        data[11] = 1; data[12] = 1; data[13] = 0xe0; "MTrk"u8.CopyTo(data.AsSpan(14));
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(18), track.Length); track.CopyTo(data, 22);
        Assert.Equal(new AudioDuration(1500), AudioDuration.Read(data));
        var audio = new HeadlessAudioHost(); audio.Load("bgm", "synthetic.mid", data, 0); audio.Play("bgm", true, 0);
        audio.Update(1750); Assert.Equal(250, audio.GetPlayback("bgm").PositionMs);
        audio.SetPaused("bgm", true, 1750); audio.Update(10000); Assert.Equal(250, audio.GetPlayback("bgm").PositionMs);
        audio.SetPaused("bgm", false, 10000); audio.Update(10500); Assert.Equal(750, audio.GetPlayback("bgm").PositionMs);
    }
    [Fact]
    public void OggGranuleLengthAndWaveLengthUseSampleRates()
    {
        byte[] ogg = new byte[58]; "OggS"u8.CopyTo(ogg); BinaryPrimitives.WriteInt64LittleEndian(ogg.AsSpan(6), 96000);
        ogg[26] = 1; ogg[27] = 30; "\x01vorbis"u8.CopyTo(ogg.AsSpan(28)); BinaryPrimitives.WriteInt32LittleEndian(ogg.AsSpan(40), 48000);
        Assert.Equal(2000, AudioDuration.Read(ogg).Milliseconds);
        byte[] wave = new byte[44 + 8000]; "RIFF"u8.CopyTo(wave); "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16), 16); BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), 8000);
        "data"u8.CopyTo(wave.AsSpan(36)); BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40), 8000);
        Assert.Equal(1000, AudioDuration.Read(wave).Milliseconds);
    }
    [Fact]
    public void SceneOrderingReparentRenameAndCascadeDeletionPreserveHierarchy()
    {
        var scene = new SceneGraph(); var parent = scene.Create("parent", SceneObjectKind.Box);
        parent.Set(PropertyType.PR_LEFT, 5); parent.Set(PropertyType.PR_TOP, 6);
        var child = scene.Create("child", SceneObjectKind.Image, "parent"); child.Set(PropertyType.PR_LEFT, 10);
        Assert.Equal((15, 6), scene.Position(child)); Assert.True(scene.InPrimary(child));
        scene.Rename(parent, "renamed"); Assert.Equal("renamed", child.Parent);
        Assert.Throws<InvalidOperationException>(() => scene.Reparent(parent, child.Name));
        scene.Reparent(parent, SceneGraph.BackSurface); Assert.False(scene.InPrimary(child));
        Assert.Equal(["renamed", "child"], scene.DrawOrder(SceneGraph.BackSurface).Select(o => o.Name));
        scene.Delete("renamed"); Assert.Empty(scene.Objects);
    }
    [Fact]
    public void SettingAMissingParentKeepsTheCurrentSurfaceOrContainer()
    {
        using var vm = new LmVm(new MemoryScriptSource());
        var box = vm.Scene.Create("box", SceneObjectKind.Box); var child = vm.Scene.Create("label", SceneObjectKind.Caption, box.Name);
        vm.SetProperty(child.Name, PropertyType.PR_PARENT, false);
        Assert.Equal(box.Name, child.Parent); Assert.True(vm.Scene.InPrimary(child));
        vm.SetProperty(child.Name, PropertyType.PR_PARENT, "BACKSURFACE");
        vm.SetProperty(child.Name, PropertyType.PR_PARENT, "unknown");
        Assert.Equal(SceneGraph.BackSurface, child.Parent);
        vm.SetProperty(child.Name, PropertyType.PR_PARENT, ""); Assert.True(vm.Scene.InPrimary(child));
    }

    [Fact]
    public void PropertyAndComponentConstantsUseNativeNumericIdsAndMenuParametersUseNameFirst()
    {
        var source = new MemoryScriptSource(); source.Add("main.lsb", ExecutionTests.Script(ExecutionTests.Wait("TRUE", 100)));
        source.Add("select.lsb", ExecutionTests.Script(ExecutionTests.Calc("chosen = @ParamStr[0] ++ @ParamStr[1]")));
        var vm = new LmVm(source); vm.Expressions.Variables.Declare("chosen", OperandType.String, VariableScope.Global, () => "");
        vm.Start("main.lsb"); var menu = vm.Scene.Create("choices", SceneObjectKind.Menu);
        vm.SetProperty(menu.Name, PropertyType.PR_TEXT, "first\r\nsecond"); vm.SetProperty(menu.Name, PropertyType.PR_ONSELECT, "select.lsc");
        Assert.Equal(50, vm.Expressions.Evaluator.Evaluate("PR_TEXT").AsInt());
        Assert.Equal(17, vm.Expressions.Evaluator.Evaluate("LT_SOUND").AsInt());
        Assert.Equal("\x01", vm.Expressions.Evaluator.Evaluate("BACKSURFACE").AsString());
        Assert.Equal(SceneGraph.BackSurface, SceneGraph.NormalizeRoot("\x01"));
        Assert.Equal("\x02", SceneGraph.NormalizeRoot("\x02"));
        vm.Expressions.Evaluator.Evaluate("SetProp(\"choices\", PR_LEFT, 23)"); Assert.Equal(23, menu.Get(PropertyType.PR_LEFT).AsInt());
        Assert.True(vm.SelectMenu(menu.Name, 1)); vm.Update(0);
        Assert.Equal("second1", vm.Expressions.Evaluator.Evaluate("chosen").AsString());
    }
}
