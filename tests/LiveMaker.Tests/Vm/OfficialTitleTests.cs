using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Formats.SaveDat;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Vm;

public sealed class OfficialTitleTests
{
    private const string Menu = "選択メニュー";

    private static void ReachTitle(LmVm vm)
    {
        for (long t = 0; t < 30000; t += 16)
        {
            vm.Update(t);
            if (vm.Scene.Find(Menu)?.MenuItems.Any(i => i.Name == "ＣＧモード") == true &&
                vm.GetExecutionStack().LastOrDefault()?.WaitKind == "Wait") return;
        }
        Assert.Fail("Official script did not reach the title menu: " + vm.Location);
    }

    [Theory]
    [InlineData("ＣＧモード", "CGモードメニュー")]
    [InlineData("シーン回想", "シーン回想メニュー")]
    public void ModeFlipKeepsTheExistingTitleSoundAndItsBookmark(string choice, string destination)
    {
        using var files = GameFileSystem.Open(Path.Combine(TestResources.OfficialDirectory, "mes-control", "runimage"));
        using var vm = LmVm.FromGame(files); ReachTitle(vm);
        SceneObject? atRepeat = null; double positionAtRepeat = -1; bool removedByFlip = false;
        vm.Scene.Removed += item => removedByFlip |= item.Name == "BGM" && vm.Location?.Script.EndsWith(@"\■開始.lsb", StringComparison.Ordinal) == true;
        vm.Options.TraceInstructions = true;
        vm.Diagnostics.Trace += entry =>
        {
            if (entry is { Kind: "cmd", Detail: "SetProp", Location.Line: 30 } && entry.Location.Script.EndsWith("■関数.lsb", StringComparison.Ordinal))
            { atRepeat = vm.Scene.Find("BGM"); positionAtRepeat = vm.Audio.GetPlayback("BGM").PositionMs; }
        };
        int index = vm.Scene.Find(Menu)!.MenuItems.FindIndex(i => i.Name == choice);
        Assert.True(vm.ActivateMenuItem(Menu, index));
        long until = vm.Now + 7500; while (vm.Now < until) vm.Update(vm.Now + 16);
        Assert.NotNull(vm.Scene.Find(destination)); Assert.False(removedByFlip);
        Assert.NotNull(atRepeat); Assert.Same(atRepeat, vm.Scene.Find("BGM")); Assert.True(positionAtRepeat > 0);
        var sound = vm.Audio.GetPlayback("BGM"); Assert.True(sound.Playing); Assert.True(sound.PositionMs > positionAtRepeat + 1000);
    }

    [Fact]
    public void OfficialMessageWireUsesTheNativeTitleLayoutAndDelayFields()
    {
        string? path = Environment.GetEnvironmentVariable("LM_STEP4C_NATIVE_TITLE");
        if (string.IsNullOrEmpty(path)) Assert.Skip("Set LM_STEP4C_NATIVE_TITLE to the original title-native-write save.dat.");
        var file = SaveDatFile.Read(path, new() { ParseGames = false });
        var native = SaveDataCodec.ReadGame(file.Entries.Single(e => e.Name == "GAMESAVEDATA54").Data!, new()
        { ResolveCommand = (page, pc) => page == "title-snapshot.lsb" && pc == 4 ? SaveCommandKind.Wait : throw new InvalidDataException($"Unexpected native probe: {page}@{pc}") });
        using var files = GameFileSystem.Open(Path.Combine(TestResources.OfficialDirectory, "mes-control", "runimage"));
        using var vm = LmVm.FromGame(files); ReachTitle(vm);
        var player = vm.CaptureGame();
        static SaveRecord Message(SaveRecord game)
        {
            var scene = game.Record("Scene"); var front = scene.Record($"Base{scene.Get<int>("Native_044")}");
            return front.Records("Children").Single(c => c.Text("Name") == "メッセージボックス土台").Records("Children").Single(c => c.Text("Name") == "メッセージボックス");
        }
        var original = Message(native); var written = Message(player);
        Assert.Equal(1, original.Record("TextPlayback").Get<byte>("Native_038"));
        foreach (string field in new[] { "Native_014", "Native_018", "Native_028", "Native_038", "Native_05C", "Native_07C", "Native_080", "Native_088", "Native_08C", "Native_09C" })
            Assert.Equal(original.Record("TextPlayback")[field].Value, written.Record("TextPlayback")[field].Value);
        Assert.Equal(original.Get<int>("Native_0F8"), written.Get<int>("Native_0F8"));
        Assert.Equal(original.Text("OnNotify"), written.Text("OnNotify"));
        var nativeBgm = native.Record("Scene").Records("NonVisualComponents").Single(o => o.Text("Name") == "BGM");
        var playerBgm = player.Record("Scene").Records("NonVisualComponents").Single(o => o.Text("Name") == "BGM");
        foreach (var field in new[] { "Native_024", "Native_02C", "Native_030", "PlayState", "Native_04E", "Native_04F" })
            Assert.Equal(nativeBgm[field].Value, playerBgm[field].Value);
    }
}
