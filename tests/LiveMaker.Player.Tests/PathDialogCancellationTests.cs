using System.Runtime.Versioning;
using LiveMaker.Player.Shell;

namespace LiveMaker.Player.Tests;

[SupportedOSPlatform("windows")]
public sealed class PathDialogCancellationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelReachesTheDialogWindowInsideTheModalLoop(bool windowReady)
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows STA message pump.");
        var fake = new PumpedDialog(windowReady); var slot = new DialogSlot();
        using var service = new Win32PathDialogs(0, slot, _ => fake);
        service.Request(new(PathPurpose.Translation, false));
        try
        {
            var token = TestContext.Current.CancellationToken;
            var hwnd = await fake.Opened.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            service.CancelRequest();
            var message = await fake.Command.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(hwnd, message.Window); Assert.Equal((nuint)2, message.W); Assert.Equal(0, message.L); // WM_COMMAND IDCANCEL
            PathResult? result = null;
            Assert.True(SpinWait.SpinUntil(() => service.Take(out result), TimeSpan.FromSeconds(5)));
            Assert.Equal(new PathResult(null, null), result); Assert.False(service.Pending); Assert.False(slot.Busy);
            Assert.Equal(windowReady ? 0 : 1, fake.CloseCalls);
        }
        finally { fake.Abort(); }
    }

    // Show owns a hidden HWND and pumps messages on the real service STA. Like the reported shell
    // dialog, its COM Close can return normally without dismissing it. Only its window accepts Cancel.
    private sealed class PumpedDialog(bool windowReady) : IPathDialog
    {
        private nint window;
        internal readonly TaskCompletionSource<nint> Opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<PathNative.Message> Command = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int CloseCalls { get; private set; }
        public nint Window() => windowReady || CloseCalls > 0 ? window : 0;
        public void Close() => CloseCalls++;
        public void LabelTranslation(bool chinese) { }
        public string? Show(nint owner)
        {
            nint h = PathNative.CreateWindowExW(0, "STATIC", "", 0x80000000, 0, 0, 1, 1, owner, 0, 0, 0);
            if (h == 0) throw new InvalidOperationException("Could not create test dialog window.");
            Volatile.Write(ref window, h); Opened.SetResult(h);
            try
            {
                while (PathNative.GetMessageW(out var msg, 0, 0, 0) > 0)
                {
                    if (msg.Window == h && msg.Id == 0x111) { Command.SetResult(msg); return null; }
                    if (msg.Window == h && msg.Id == 0x8010) return null; // independent teardown on an assertion failure
                    PathNative.TranslateMessage(ref msg); PathNative.DispatchMessageW(ref msg);
                }
                return null;
            }
            finally { Volatile.Write(ref window, 0); PathNative.DestroyWindow(h); }
        }
        internal void Abort() { nint h = Volatile.Read(ref window); if (h != 0) PathNative.PostMessageW(h, 0x8010, 0, 0); }
        public void Dispose() { }
    }
}
