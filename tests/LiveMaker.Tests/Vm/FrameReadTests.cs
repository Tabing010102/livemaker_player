using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;
using LiveMaker.Core.Vm;
using LiveMaker.Media;
using LiveMaker.Tests.Archive;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Vm;

public sealed class FrameReadTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IdleRecreatesGaugeAndObservesWritesInsideTheUpdate(bool shared)
    {
        using var temp = new ArchiveTemporaryDirectory();
        string game = Directory.CreateDirectory(temp.File("game")).FullName;
        string folder = Directory.CreateDirectory(Path.Combine(game, "グラフィック", "部品")).FullName;
        const string path = "グラフィック/部品/ゲージ.gal";
        static byte[] Image(int width) => GalEncoder.Encode(new(width, 1, new byte[width * 4]));
        using var files = GameFileSystem.Open(game, saveDirectory: temp.File("saves"));
        var media = new GameMediaCache(files, LmEncoding.Cp932);
        var scripts = new MemoryScriptSource();
        scripts.Add("main.lsb", Script(Wait("TRUE", 1000)));
        scripts.Add("idle.lsb", Script(Command(CommandType.ObjDel, ("Name", ExpressionParser.Parse("\"gauge\""))),
            CinemaIntegrationTests.New(CommandType.GaugeNew, "gauge", path)));
        using var vm = new LmVm(scripts) { Files = files };
        vm.Start("main.lsb"); vm.Update(0);
        vm.Scene.Create("driver", SceneObjectKind.Image).Set(PropertyType.PR_ONIDLE, "idle.lsb");
        var memory = vm.Scene.Create("memory", SceneObjectKind.Image);
        var save = vm.Scene.Create("save", SceneObjectKind.Image);
        int width = 0;
        vm.Diagnostics.Trace += entry =>
        {
            if (entry.Kind != "dispatch") return;
            files.WriteAllBytes("mem:sample.gal", Image(width + 1));
            vm.SetProperty(memory.Name, PropertyType.PR_SOURCE, "mem:sample.gal");
            files.WriteAllBytes("save:sample.gal", Image(width + 2));
            vm.SetProperty(save.Name, PropertyType.PR_SOURCE, "save:sample.gal");
        };
        SceneObject? previous = null;
        for (int i = 1; i <= 3; i++)
        {
            width = i * 10;
            string physical = Path.Combine(folder, "ゲージ.gal");
            File.WriteAllBytes(physical, Image(width));
            File.SetLastWriteTimeUtc(physical, DateTime.UnixEpoch.AddDays(i));
            using var frame = shared ? media.BeginBuild() : null;
            var reads = frame?.For(files);
            if (reads is null) vm.Update(i * 16);
            else
            {
                reads.Resolve("mem:sample.gal"); reads.Resolve("save:sample.gal");
                vm.Update(i * 16, null, reads);
                Assert.Equal(4, reads.DirectoryCount); // save root plus game/グラフィック/部品
                using (var presentation = media.BeginBuild())
                {
                    Assert.Same(reads, presentation.For(files));
                    Assert.Equal(width, media.Image(path)!.Width);
                }
                Assert.Equal(4, reads.DirectoryCount);
            }
            Assert.Empty(vm.Diagnostics.Errors);
            var gauge = Assert.IsType<SceneObject>(vm.Scene.Find("gauge"));
            Assert.NotSame(previous, gauge); previous = gauge;
            Assert.Equal(width, gauge.Get(PropertyType.PR_ORIGWIDTH).AsInt());
            Assert.Equal(width + 1, memory.Get(PropertyType.PR_ORIGWIDTH).AsInt());
            Assert.Equal(width + 2, save.Get(PropertyType.PR_ORIGWIDTH).AsInt());
        }
    }
}
