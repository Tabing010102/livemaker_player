using LiveMaker.Core.Archive;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;
using LiveMaker.Core.Vm.Automation;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Vm;

public sealed class DrillOpeningTests
{
    [Theory]
    [InlineData("RJ146346", "00004994.lsb", 199, 2)]
    [InlineData("RJ102113", "000016AC.lsb", 288, 2)]
    [InlineData("RJ01230478", "00007F7A.lsb", 228, 0)]
    public void FreshGamePassesTitleAndDisplaysThreeStoryPages(string id, string script, int command, int page)
    {
        // No save mount: fresh project state, all writes in memory. Enter through the actual runtime EXE.
        using var files = GameFileSystem.Open(TestResources.DrillGame(id));
        using var vm = LmVm.FromGame(files, new() { InstantText = true });
        var pages = new HashSet<(int, int)>();
        vm.Diagnostics.Trace += e =>
        {
            if (e.Kind == "page" && e.Location?.Script == script && !string.IsNullOrWhiteSpace(e.Detail) &&
                (e.Location.Instruction == command || id == "RJ01230478" && e.Location.Instruction is 220 or 224))
                pages.Add((e.Location.Instruction, e.Page!.Value));
        };
        long now = 0;
        if (id == "RJ102113")
        {
            bool AtTitle() => vm.Scene.Find("ムービー")?.Get(PropertyType.PR_SOURCE).AsString() == @"movie\タイトル.wmv" &&
                vm.GetProperty("メッセージボックス", PropertyType.PR_TEXTPAUSED).AsBool();
            while (now < 10000 && !AtTitle()) { vm.Update(now); now += 16; }
            Assert.True(AtTitle(), "The title's movie-only page must reach the PAUSE handler.");
            for (int frame = 0; frame < 100; frame++, now += 16) vm.Update(now);
            Assert.True(AtTitle(), "The title must remain until a player clicks.");
        }
        List<RouteStep> steps = [];
        void Select(string item, string menu) => steps.Add(new() { Id = menu, Action = "select", Select = item, When = new() { MenuSource = menu } });
        void InputName(string target, string value) => steps.Add(new() { Id = target, Action = "text", Target = target, Text = value });
        if (id == "RJ01230478") Select("NEW GAME", @"グラフィック\インターフェース\タイトルメニュー\タイトルメニュー01.lpm");
        else
        {
            if (id == "RJ146346")
            {
                Select("Button00", @"グラフィック\インターフェース\画像選択-小\解像度.lpm");
                Select("Button00", @"グラフィック\インターフェース\アイコン\TOP\TOPメニュー01.lpm");
            }
            steps.Add(new() { Id = "name-dialog", Action = "wait", When = new() { Component = "エディット0" } });
            InputName("エディット0", "太郎");
            if (id == "RJ102113") InputName("エディット1", "学");
            steps.Add(new() { Id = "submit", Action = "button", Target = "文字列入力ダイアログOK" });
            if (id == "RJ102113") steps.Add(new() { Id = "confirm-name", Select = "はい" });
        }
        var runner = new PlayRouteRunner(new() { Steps = steps.ToArray() });
        for (long nextInput = now; now < 120000 && !pages.Contains((command, page)); now += 16)
        {
            runner.Observe(vm);
            if (now >= nextInput) { if (runner.Completed) vm.AutoInput(); else runner.Input(vm); nextInput = now + 100; }
            vm.Update(now);
            if (runner.Failure is not null || vm.State == VmState.Faulted) break;
        }
        Assert.Empty(vm.Diagnostics.Errors);
        Assert.True(runner.Completed, runner.Failure ?? $"Route stopped at step {runner.NextStep}: {vm.Location}");
        Assert.Contains((command, page), pages);
        Assert.True(pages.Count >= 3);
    }
}
