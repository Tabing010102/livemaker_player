using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LiveMaker.Core.Host;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

[SupportedOSPlatform("macos")]
internal static class MacDialogs
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    // The launcher can open a panel before GLFW has loaded AppKit.
    static MacDialogs() => NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");

    internal static string? ChooseGame(ConsoleLocale ui) =>
        Choose(ui[UiText.PathChooseGame], null, true, true, ["exe", "ext", "dat"]);
    internal static string? ChooseTranslation(ConsoleLocale ui, string directory) =>
        Choose(ui[UiText.PathChooseTranslation], directory, false, true);
    internal static string? ChooseDirectory(string? directory) => Choose("Select a folder", directory, false, true);

    internal static string? Select(PathDialogKind kind, string initial, string filter, string directory)
    {
        var path = initial.Replace('\\', '/');
        var extensions = filter.Split('|').Where((_, i) => i % 2 == 1)
            .SelectMany(mask => mask.Split(';', StringSplitOptions.RemoveEmptyEntries)).ToArray();
        var types = extensions.All(e => e.StartsWith("*.", StringComparison.Ordinal) && e.Length > 2 && e[2..].IndexOfAny(['*', '?']) < 0)
            ? extensions.Select(e => e[2..]).ToArray() : [];
        return Choose("LiveMaker Player", directory, kind == PathDialogKind.OpenFile, kind == PathDialogKind.Directory,
            types, kind == PathDialogKind.SaveFile ? Path.GetFileName(path) : null);
    }

    private static string? Choose(string title, string? directory, bool files, bool folders, string[]? types = null, string? saveName = null)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            Activate();
            var panel = saveName is null ? Get(objc_getClass("NSOpenPanel"), "openPanel") : Get(objc_getClass("NSSavePanel"), "savePanel");
            Set(panel, "setTitle:", String(title));
            if (saveName is null)
            {
                SetBool(panel, sel_registerName("setCanChooseFiles:"), files);
                SetBool(panel, sel_registerName("setCanChooseDirectories:"), folders);
            }
            else Set(panel, "setNameFieldStringValue:", String(saveName));
            if (types is { Length: > 0 })
            {
                var allowed = Get(objc_getClass("NSMutableArray"), "array");
                foreach (var extension in types) Set(allowed, "addObject:", String(extension));
                Set(panel, "setAllowedFileTypes:", allowed);
            }
            if (directory is not null) Set(panel, "setDirectoryURL:", Send(objc_getClass("NSURL"), sel_registerName("fileURLWithPath:"), String(directory)));
            if (Get(panel, "runModal") != 1) return null; // NSModalResponseOK
            return Marshal.PtrToStringUTF8(Get(Get(Get(panel, "URL"), "path"), "UTF8String"));
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    internal static void Alert(string title, string message) => Message(title, message, "OK", null);
    internal static bool Alert(string message) => Message("LiveMaker Player", message, "OK", null);
    internal static bool Confirm(string message, ConsoleLocale ui, string title = "LiveMaker Player") =>
        Message(title, message, ui[UiText.FontOk], ui[UiText.FontCancel]);

    private static bool Message(string title, string message, string ok, string? cancel)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            Activate();
            var alert = Get(Get(Get(objc_getClass("NSAlert"), "alloc"), "init"), "autorelease");
            Set(alert, "setMessageText:", String(title));
            Set(alert, "setInformativeText:", String(message));
            if (cancel is not null) Send(alert, sel_registerName("addButtonWithTitle:"), String(cancel));
            Send(alert, sel_registerName("addButtonWithTitle:"), String(ok));
            return Get(alert, "runModal") == (cancel is null ? 1000 : 1001);
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    private static void Activate()
    {
        var app = Get(objc_getClass("NSApplication"), "sharedApplication");
        Send(app, sel_registerName("setActivationPolicy:"), 0); // NSApplicationActivationPolicyRegular
        var current = Get(objc_getClass("NSRunningApplication"), "currentApplication");
        if (!GetBool(current, sel_registerName("isFinishedLaunching"))) SendVoid(app, sel_registerName("finishLaunching"));
        SetBool(app, sel_registerName("activateIgnoringOtherApps:"), true);
    }

    private static nint String(string text) => SendString(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), text);
    private static nint Get(nint target, string name) => Send(target, sel_registerName(name));
    private static void Set(nint target, string name, nint value) => SetObject(target, sel_registerName(name), value);

    [DllImport(ObjC)] private static extern nint objc_autoreleasePoolPush();
    [DllImport(ObjC)] private static extern void objc_autoreleasePoolPop(nint pool);
    [DllImport(ObjC)] private static extern nint objc_getClass(string name);
    [DllImport(ObjC)] private static extern nint sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint target, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SendVoid(nint target, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] [return: MarshalAs(UnmanagedType.I1)] private static extern bool GetBool(nint target, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint target, nint selector, nint argument);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint SendString(nint target, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SetObject(nint target, nint selector, nint value);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SetBool(nint target, nint selector, [MarshalAs(UnmanagedType.I1)] bool value);
}
