using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal enum PathPurpose { Translation, Game, Screenshot, SaveLocation, AssetPack }
internal sealed record PathRequest(PathPurpose Purpose, bool Chinese, string? InitialFolder = null, string? FileName = null);

internal interface IPathDialog : IDisposable
{
    string? Show(nint owner);
    nint Window();
    void Close();
    void LabelTranslation(bool chinese);
}

/// <summary>One STA-scoped COM reference. Explicit Windows SDK vtable slots; no RCWs or reflection-dependent marshalling.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class ShellFileDialog : IPathDialog
{
    private const int Cancelled = unchecked((int)0x800704c7);
    private static readonly Guid OpenClass = new("dc1c5a9c-e88a-4dde-a5a1-60f82a20aef7"), OpenId = new("d57c7288-d4ad-4768-be02-9d969532d960"),
        SaveClass = new("c0b4e2f3-ba21-4773-8dba-335ec946eb8b"), SaveId = new("84bccd23-5fde-4cdb-aea4-af64b83d78ab"), ShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private static readonly Guid[] Clients = [new("18652a20-da47-45c5-88eb-7da553846209"), new("89259084-ae7d-4734-a121-f92423208292"), new("1af0556e-8b78-4226-ada9-b39e58c164ef"), new("ba6c2e44-1ea8-4f3a-9a80-f0b3bbd0f407")];
    private static readonly Guid AssetPackClient = new("4f8c2a19-6c3e-4b7d-9a41-3e8d7f5b2c10");
    private nint dialog;
    private bool initialized;
    private readonly PathPurpose purpose;
    private static nint* Table(nint obj) => *(nint**)obj;
    private static void Check(int hr) { if (hr < 0) throw new COMException(Marshal.GetExceptionForHR(hr)?.Message, hr); }
    private static void Release(nint obj) { if (obj != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Table(obj)[2])(obj); }

    internal ShellFileDialog(PathRequest request)
    {
        purpose = request.Purpose;
        Check(CoInitializeEx(0, 2)); initialized = true; // COINIT_APARTMENTTHREADED (S_FALSE also needs balancing)
        try
        {
            bool save = request.Purpose == PathPurpose.Screenshot;
            Check(CoCreateInstance(save ? SaveClass : OpenClass, 0, 1, save ? SaveId : OpenId, out dialog));
            var ui = new ConsoleLocale(request.Chinese);
            var client = request.Purpose == PathPurpose.AssetPack ? AssetPackClient : Clients[(int)request.Purpose]; Check(((delegate* unmanaged[Stdcall]<nint, Guid*, int>)Table(dialog)[24])(dialog, &client));
            uint flags; Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Table(dialog)[10])(dialog, &flags));
            flags |= 0x40 | 8; // FOS_FORCEFILESYSTEM | FOS_NOCHANGEDIR
            flags |= request.Purpose switch { PathPurpose.Translation or PathPurpose.SaveLocation or PathPurpose.AssetPack => 0x20u, PathPurpose.Game => 0x1000u, _ => 2u }; // PICKFOLDERS, FILEMUSTEXIST, OVERWRITEPROMPT
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Table(dialog)[9])(dialog, flags));
            if (request.Purpose is PathPurpose.Translation or PathPurpose.AssetPack or PathPurpose.SaveLocation) LabelTranslation(request.Chinese);
            else
            {
                Text(17, ui[save ? UiText.PathSaveShot : UiText.PathChooseGame]);
                fixed (char* name = ui[save ? UiText.PathPng : UiText.PathGameFilter], mask = save ? "*.png" : "*.exe;*.ext;*.dat", all = ui[UiText.PathAllFiles], any = "*.*")
                {
                    Filter* filters = stackalloc Filter[] { new(name, mask), new(all, any) };
                    Check(((delegate* unmanaged[Stdcall]<nint, uint, Filter*, int>)Table(dialog)[4])(dialog, save ? 1u : 2u, filters));
                }
            }
            if (save) Text(22, "png");
            if (request.FileName is { } file) Text(15, file);
            if (Directory.Exists(request.InitialFolder))
            {
                Check(SHCreateItemFromParsingName(Path.GetFullPath(request.InitialFolder), 0, ShellItem, out var folder));
                try { Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Table(dialog)[save ? 12 : 11])(dialog, folder)); } // SetFolder / SetDefaultFolder (honors MRU)
                finally { Release(folder); }
            }
        }
        catch { Dispose(); throw; }
    }
    private void Text(int slot, string value)
    { fixed (char* p = value) Check(((delegate* unmanaged[Stdcall]<nint, char*, int>)Table(dialog)[slot])(dialog, p)); }
    public void LabelTranslation(bool chinese)
    {
        var ui = new ConsoleLocale(chinese);
        var labels = LabelsFor(purpose); Text(17, ui[labels.Title]); if (labels.Button is { } button) Text(18, ui[button]);
    }

    internal static (UiText Title, UiText? Button) LabelsFor(PathPurpose purpose) => purpose switch
    {
        PathPurpose.AssetPack => (UiText.AssetsChooseFolder, UiText.PathLoad),
        PathPurpose.SaveLocation => (UiText.SaveLocChooseFolder, null),
        _ => (UiText.PathChooseTranslation, UiText.PathLoad)
    };

    public string? Show(nint owner)
    {
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint, int>)Table(dialog)[3])(dialog, owner);
        if (hr == Cancelled) return null;
        Check(hr); nint item; Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Table(dialog)[20])(dialog, &item));
        try
        {
            char* text; Check(((delegate* unmanaged[Stdcall]<nint, uint, char**, int>)Table(item)[5])(item, 0x80058000, &text)); // SIGDN_FILESYSPATH
            try { return new string(text); } finally { Marshal.FreeCoTaskMem((nint)text); }
        }
        finally { Release(item); }
    }
    public void Close() => _ = ((delegate* unmanaged[Stdcall]<nint, int, int>)Table(dialog)[23])(dialog, Cancelled);
    public nint Window()
    {
        Guid iid = new("00000114-0000-0000-c000-000000000046"); nint windowInterface; // IOleWindow
        if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Table(dialog)[0])(dialog, &iid, &windowInterface) < 0) return 0;
        try { nint hwnd; return ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Table(windowInterface)[3])(windowInterface, &hwnd) >= 0 ? hwnd : 0; }
        finally { Release(windowInterface); }
    }
    public void Dispose() { if (initialized) { initialized = false; Release(dialog); dialog = 0; CoUninitialize(); } }

    [StructLayout(LayoutKind.Sequential)] private struct Filter(char* name, char* spec) { public char* Name = name, Spec = spec; }
    [DllImport("ole32")] private static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("ole32")] private static extern void CoUninitialize();
    [DllImport("ole32")] private static extern int CoCreateInstance(in Guid cls, nint outer, uint context, in Guid iid, out nint result);
    [DllImport("shell32", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int SHCreateItemFromParsingName(string path, nint bind, in Guid iid, out nint item);
}
