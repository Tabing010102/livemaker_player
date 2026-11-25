using System.Text;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;
using LiveMaker.Core.Imaging;
using LiveMaker.Core.Vm;
using LiveMaker.Tests.Cinema;
using LiveMaker.Tests.TestSupport;
using LiveMaker.Tests.Vm;
using static LiveMaker.Tests.Vm.ExecutionTests;

namespace LiveMaker.Tests.Expressions;

internal sealed class FunctionFixture : IDisposable
{
    internal GameFileSystem Files { get; } = GameFileSystem.Open(TestResources.FixturePath("render"));
    internal RecordingFunctionHost Host { get; } = new();
    internal LmVm Vm { get; }
    internal FunctionFixture()
    {
        var scripts = new MemoryScriptSource(); scripts.Add("main.lsb", Script(Call("sub.lsb", ""))); scripts.Add("sub.lsb", Script(Wait("TRUE", 100000)));
        Vm = new(scripts, screenCapture: new StubCapture(), system: Host) { Files = Files };
        foreach (var name in new[] { "n", "w", "z", "hz" }) Vm.Expressions.Variables.Declare(name, OperandType.Integer, VariableScope.Global, () => 41);
        Vm.Expressions.Variables.Declare("flag", OperandType.Boolean, VariableScope.Global, () => false);
        Vm.Expressions.Variables.Declare("s", OperandType.String, VariableScope.Global, () => "あいうえお");
        Vm.Expressions.Variables.Declare("a", OperandType.String, VariableScope.Global, () => "").Replace(new[] { "b", "", "a", "b" }.Select(LmValue.From));
        Vm.Expressions.Variables.Declare("b", OperandType.String, VariableScope.Global, () => "").Replace(new[] { "X", "Y", "Z", "W" }.Select(LmValue.From));
        const string table = "name char 12\tHP int\trate float\tmale bool\r\nTaro\t100\t1.25\tTRUE\r\nHanako\t80\t0.5\tFALSE\r\n";
        // Loading selects the last row; these cases start from the first row.
        Vm.Expressions.Database.Create("db", false); Vm.Expressions.Database.Active!.LoadTsv(table, Vm.Expressions.Bytes); Vm.Expressions.Database.Active.Select(0);
        Vm.Expressions.Database.Create("other", false); Vm.Expressions.Database.Active!.LoadTsv(table, Vm.Expressions.Bytes); Vm.Expressions.Database.Active.Select(0); Vm.Expressions.Database.Activate("db");
        Vm.Scene.Create("message", SceneObjectKind.Message); Vm.SetProperty("message", PropertyType.PR_LEFT, 10); Vm.SetProperty("message", PropertyType.PR_TOP, 20);
        Vm.Scene.Create("menu", SceneObjectKind.Menu); Vm.SetProperty("menu", PropertyType.PR_TEXT, "first\r\nsecond");
        Vm.Scene.Create("edit", SceneObjectKind.Edit); Vm.Scene.Create("cabinet", SceneObjectKind.Cabinet, "\x03"); Vm.Scene.Create("stored", SceneObjectKind.Box, "cabinet");
        Files.WriteAllBytes("mem:data.txt", "one\r\n\r\ntwo\r\n"u8);
        Files.WriteAllBytes("mem:table.tsv", "number int\r\n7\r\n"u8);
        var pixel = new RgbaImage(1, 1, [255, 0, 0, 255]);
        Files.SetTranslationOverride("original.gal", GalEncoder.Encode(pixel)); Files.SetTranslationOverride("new.gal", GalEncoder.Encode(pixel));
        Files.SetTranslationOverride("named.lcm", NamedCinema());
        Vm.Scene.Create("cinema", SceneObjectKind.Cinema); Vm.SetProperty("cinema", PropertyType.PR_SOURCE, "named.lcm");
        Vm.Start("main.lsb"); Vm.Update(0);
    }
    internal static byte[] NamedCinema()
    {
        var document = CinemaFixture.Document(new CinemaFixture.Track(CinemaFixture.Image(source: "original.gal"), 600));
        var original = document.OriginalBytes.ToArray(); original[12] = (byte)'3';
        using var output = new MemoryStream(); using var writer = new BinaryWriter(output, Encoding.UTF8, true);
        var insertion = document.Tracks[0].Offset + 28;
        writer.Write(original.AsSpan(0, insertion)); writer.Write(5); writer.Write("chara"u8); writer.Write(original.AsSpan(insertion));
        return output.ToArray();
    }
    public void Dispose() { Vm.Dispose(); Files.Dispose(); }
    private sealed class StubCapture : IScreenCapture
    {
        public RgbaImage? Capture(int width, int height, bool backSurface) => new(width, height, new byte[width * height * 4]);
    }
}

internal sealed class RecordingFunctionHost : ISystemHost
{
    internal string Last { get; private set; } = "";
    internal bool Cancel { get; set; }
    private bool ime;
    public IReadOnlyList<DisplayMode> DisplayModes => [new(640, 480)];
    public string GetSaveCaption(int slot) => slot == 3 ? "chapter" : "";
    public IReadOnlyList<SaveCaption> ListSaveCaptions() => [new(3, "chapter"), new(8, "later")];
    public string? SelectPath(PathDialogKind kind, string initialPath, string filter)
    { Last = $"dialog:{kind}:{initialPath}:{filter}"; return Cancel ? null : kind == PathDialogKind.Directory ? @"C:\selected" : @"C:\selected\file.txt"; }
    public bool OpenUrl(string url) { Last = "url:" + url; return true; }
    public bool SetWallPaper(string source, int placement) { Last = $"wall:{source}:{placement}"; return true; }
    public bool ExtractFile(IReadOnlyList<string> sources, bool confirmOverwrite, string destination) { Last = $"extract:{string.Join('|', sources)}:{confirmOverwrite}:{destination}"; return true; }
    public bool CopyFile(GameFileSystem files, string source, string destination) => false;
    public bool Alert(string message) { Last = "alert:" + message; return true; }
    public bool GetImeOpened(string component) => ime;
    public bool SetImeOpened(string component, bool opened) { ime = opened; return true; }
}
