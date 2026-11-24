using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace LiveMaker.Player.Shell;

/// <summary>All Player pickers share one slot. Its callbacks only post messages to the owning STA.</summary>
internal sealed class DialogSlot
{
    private readonly Lock gate = new();
    private Action? active;
    public bool Busy { get { lock (gate) return active != null; } }
    public bool RaiseIfBusy() { Action? raise; lock (gate) raise = active; raise?.Invoke(); return raise != null; }
    public bool Enter(Action raise)
    {
        Action previous;
        lock (gate) { if (active is null) { active = raise; return true; } previous = active; }
        previous(); return false;
    }
    public void Leave(Action raise) { lock (gate) { if (active == raise) active = null; } }
}

internal sealed record PathResult(string? Path, string? Error);

[SupportedOSPlatform("windows")]
internal sealed unsafe class Win32PathDialogs(nint game, DialogSlot slot, Func<PathRequest, IPathDialog>? createDialog = null) : IDisposable
{
    private const uint Begin = 0x8150, Raise = Begin + 1, Cancel = Begin + 2, Stop = Begin + 3, Relabel = Begin + 4;
    private const uint WmCommand = 0x111, WmTimer = 0x113;
    private const nuint IdCancel = 2, CancelRetry = 1;
    private readonly ConcurrentQueue<PathResult> results = new();
    private readonly ConcurrentQueue<PathRequest> requests = new();
    private readonly ManualResetEventSlim ready = new();
    private Thread? thread;
    private Exception? failed;
    private nint helper;
    private bool stopping;
    internal bool Pending { get; private set; }
    private bool chinese;

    // This receiver exists on the calling apartment, including while IFileDialog::Show runs its nested message loop.
    [ThreadStatic] private static IPathDialog? current;
    [ThreadStatic] private static nint currentOwner;
    [ThreadStatic] private static bool retryCancel;
    private static nint Receiver()
    {
        nint hwnd = PathNative.CreateWindowExW(0x80, "STATIC", "", 0x80000000, 0, 0, 1, 1, 0, 0, 0, 0);
        if (hwnd == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (SetWindowSubclass(hwnd, &Relay, 1, 0)) return hwnd;
        PathNative.DestroyWindow(hwnd); throw new Win32Exception("Could not create file dialog receiver.");
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Relay(nint hwnd, uint msg, nuint w, nint l, nuint id, nuint data)
    {
        if (msg == Cancel || msg == WmTimer && w == CancelRetry && retryCancel)
        {
            if (current is { } dialog)
            {
                // Close() can report S_OK during Show's modal loop without dismissing the window.
                // Deliver Cancel to that dialog just as its own Cancel button does, after this callback returns.
                nint target = dialog.Window();
                if (target != 0 && PathNative.PostMessageW(target, WmCommand, IdCancel, 0)) StopRetry(hwnd);
                else if (!retryCancel)
                {
                    // Esc or shutdown can race shell initialization, before IOleWindow has an HWND.
                    retryCancel = SetTimer(hwnd, CancelRetry, 50, 0) != 0;
                    dialog.Close();
                }
            }
            return 0;
        }
        if (msg == Raise && currentOwner != 0) { nint h = current?.Window() ?? 0; PathNative.SetForegroundWindow(h != 0 ? h : GetLastActivePopup(currentOwner)); return 0; }
        if (msg == Relabel) { try { current?.LabelTranslation(w != 0); } catch (COMException) { /* The shell may already be closing. */ } return 0; }
        return DefSubclassProc(hwnd, msg, w, l);
    }
    private static void StopRetry(nint receiver)
    {
        if (retryCancel) { retryCancel = false; KillTimer(receiver, CancelRetry); }
    }
    private static string? Show(nint owner, nint receiver, IPathDialog dialog)
    {
        using (dialog)
        {
            try { current = dialog; currentOwner = owner; return dialog.Show(owner); }
            finally { StopRetry(receiver); current = null; currentOwner = 0; }
        }
    }
    // Called by the launcher or console STA, with an HWND on *that* thread.
    internal static string? Modal(nint owner, PathRequest request, DialogSlot slot, Action<nint>? receiverChanged = null)
    {
        nint receiver = Receiver(); void Foreground() => PathNative.PostMessageW(receiver, Raise, 0, 0);
        try
        {
            if (!slot.Enter(Foreground)) return null;
            receiverChanged?.Invoke(receiver); return Show(owner, receiver, new ShellFileDialog(request));
        }
        finally { slot.Leave(Foreground); receiverChanged?.Invoke(0); PathNative.DestroyWindow(receiver); }
    }
    internal static void CancelModal(nint receiver) { if (receiver != 0) PathNative.PostMessageW(receiver, Cancel, 0, 0); }

    internal void Request(PathRequest request)
    {
        if (slot.RaiseIfBusy()) return;
        if (thread is null)
        {
            thread = new(Run) { Name = "LiveMaker file dialogs", IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); ready.Wait();
        }
        if (failed is not null) throw new InvalidOperationException(failed.Message, failed);
        if (!slot.Enter(Foreground)) return;
        Pending = true; chinese = request.Chinese; requests.Enqueue(request); PathNative.PostMessageW(helper, Begin, 0, 0);
    }
    internal void TranslationLocale(bool value)
    { if (Pending && chinese != value) { chinese = value; PathNative.PostMessageW(helper, Relabel, value ? 1u : 0u, 0); } }
    internal void Foreground() => PathNative.PostMessageW(helper, Raise, 0, 0);
    internal void CancelRequest() => CancelModal(helper);
    internal bool Take(out PathResult? result)
    {
        if (!results.TryDequeue(out result)) return false;
        Pending = false; slot.Leave(Foreground); return true;
    }
    private void Run()
    {
        try
        {
            PathNative.SetThreadDpiAwarenessContext(-4); helper = Receiver(); ready.Set();
            while (PathNative.GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                if (Volatile.Read(ref stopping)) break;
                if (msg.Window == helper && msg.Id == Begin && requests.TryDequeue(out var request))
                {
                    try
                    {
                        if (PathNative.GetWindowRect(game, out var r)) PathNative.SetWindowPos(helper, 0, (r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2, 1, 1, 0x14);
                        results.Enqueue(new(Show(helper, helper, createDialog?.Invoke(request) ?? new ShellFileDialog(request)), null));
                    }
                    catch (Exception e) { results.Enqueue(new(null, e.Message)); }
                }
                else { PathNative.TranslateMessage(ref msg); PathNative.DispatchMessageW(ref msg); }
                if (Volatile.Read(ref stopping)) break;
            }
        }
        catch (Exception e) { failed = e; results.Enqueue(new(null, e.Message)); }
        finally { ready.Set(); if (helper != 0) PathNative.DestroyWindow(helper); }
    }
    public void Dispose()
    {
        if (thread != null) { Volatile.Write(ref stopping, true); CancelRequest(); PathNative.PostMessageW(helper, Stop, 0, 0); thread.Join(); slot.Leave(Foreground); }
        ready.Dispose();
    }
    [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint hwnd, delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc, nuint id, nuint data);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("user32")] private static extern nint GetLastActivePopup(nint hwnd);
    [DllImport("user32")] private static extern nuint SetTimer(nint hwnd, nuint id, uint ms, nint callback);
    [DllImport("user32")] private static extern bool KillTimer(nint hwnd, nuint id);
}
