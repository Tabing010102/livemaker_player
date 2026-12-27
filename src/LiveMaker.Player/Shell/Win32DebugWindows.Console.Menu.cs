using System.ComponentModel;
using System.Diagnostics;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private nint consoleMenu, accelerators;
    private readonly Dictionary<string, ushort> consoleIds = new(StringComparer.Ordinal);
    private readonly Dictionary<int, ConsoleMenuItem> consoleItems = [];
    private readonly Dictionary<nint, string> popupIds = [];
    private readonly Dictionary<nint, ConsoleMenuItem[]> menuContents = [];
    private bool menuTracking, rebuildOnMenuExit;

    private ushort IdFor(string id)
    {
        if (!consoleIds.TryGetValue(id, out var value)) consoleIds.Add(id, value = checked((ushort)(2000 + consoleIds.Count)));
        return value;
    }
    private void CreateConsoleAccelerators()
    {
        var keys = ConsoleMenu.Keys.Select(k => new CAccel { Flags = (byte)(1 | k.Modifiers), Key = k.Key, Id = IdFor(k.Id) }).ToArray();
        fixed (CAccel* p = keys) accelerators = Checked(CreateAcceleratorTableW(p, keys.Length));
    }
    private void SetConsoleMenu()
    {
        if (menuTracking) { rebuildOnMenuExit = true; return; }
        var old = consoleMenu; consoleMenu = Checked(CreateMenu()); popupIds.Clear(); consoleItems.Clear(); menuContents.Clear();
        FillMenu(consoleMenu, ConsoleMenu.Build(Ui, snapshot, autoScroll, wordWrap));
        SetMenu(console, consoleMenu); DrawMenuBar(console);
        if (old != 0) DestroyMenu(old);
    }
    private void FillMenu(nint menu, ConsoleMenuItem[] items)
    {
        menuContents[menu] = items;
        foreach (var item in items)
        {
            if (item == ConsoleMenuItem.Separator) { AppendMenuW(menu, CSeparator, 0, null); continue; }
            uint flags = item.Enabled ? 0 : CDisabled;
            if (item.Checked) flags |= CChecked;
            if (item.Items is { } children)
            {
                var sub = Checked(CreatePopupMenu()); popupIds.Add(sub, item.Id); FillMenu(sub, children);
                AppendMenuW(menu, flags | CPopup, (nuint)sub, item.Text);
            }
            else
            {
                ushort id = IdFor(item.Id); consoleItems[id] = item;
                AppendMenuW(menu, flags, id, ConsoleMenu.Caption(item));
                if (item.Radio && item.Checked) CheckMenuRadioItem(menu, id, id, id, 0);
            }
        }
    }
    private void RefreshPopup(nint menu)
    {
        RequestStatus(); // Never wait on the STA, even inside the menu's modal loop.
        if (!popupIds.TryGetValue(menu, out var id)) return;
        var items = ConsoleMenu.Build(Ui, snapshot, autoScroll, wordWrap);
        if (Find(items)?.Items is not { } children) return;
        var before = menuContents[menu];
        // Keep native submenu handles stable while Windows tracks a menu or translates an accelerator.
        // Only a changing language list / custom cap needs native insertions or deletions.
        if (before.Length == children.Length && before.Zip(children).All(pair => pair.First.Id == pair.Second.Id && pair.First.Text == pair.Second.Text))
        {
            for (int i = 0; i < children.Length; i++)
            {
                var child = children[i]; if (child == ConsoleMenuItem.Separator) continue;
                if (child.Items is null) consoleItems[IdFor(child.Id)] = child;
                if (child.Enabled != before[i].Enabled) EnableMenuItem(menu, (uint)i, CByPosition | (child.Enabled ? 0 : CDisabled));
                if (child.Checked == before[i].Checked) continue;
                if (child.Radio && child.Checked) CheckMenuRadioItem(menu, (uint)i, (uint)i, (uint)i, CByPosition);
                else CheckMenuItem(menu, (uint)i, CByPosition | (child.Checked ? CChecked : 0));
            }
            menuContents[menu] = children; return;
        }
        ForgetChildren(menu);
        for (int i = GetMenuItemCount(menu) - 1; i >= 0; i--) DeleteMenu(menu, (uint)i, CByPosition);
        FillMenu(menu, children);

        ConsoleMenuItem? Find(ConsoleMenuItem[] nodes)
        {
            foreach (var node in nodes)
                if (node.Id == id) return node;
                else if (node.Items is { } sub && Find(sub) is { } found) return found;
            return null;
        }
        void ForgetChildren(nint parent)
        {
            for (int i = 0; i < GetMenuItemCount(parent); i++)
                if (GetSubMenu(parent, i) is var child && child != 0) { ForgetChildren(child); popupIds.Remove(child); menuContents.Remove(child); }
        }
    }
    private void LogContext(nint point)
    {
        var sel = LogSelection(); var items = ConsoleMenu.Context(Ui, sel.A != sel.B, autoScroll, wordWrap, snapshot?.LogPath is not null);
        var menu = Checked(CreatePopupMenu());
        try
        {
            // The popup shares actions with the bar, but its selection-dependent enabled state is local.
            foreach (var item in items) AppendMenuW(menu, item == ConsoleMenuItem.Separator ? CSeparator : (item.Enabled ? 0 : CDisabled) | (item.Checked ? CChecked : 0),
                IdFor(item.Id), item.Text);
            Pair pos = new() { A = (short)(long)point, B = (short)((long)point >> 16) };
            if (point == -1) { pos = new() { A = ConsoleScale(12), B = ConsoleScale(12) }; ClientToScreen(output, ref pos); }
            int picked = TrackPopupMenuEx(menu, 0x102, pos.A, pos.B, console, 0); // TPM_RETURNCMD | TPM_RIGHTBUTTON
            if (items.FirstOrDefault(i => IdFor(i.Id) == picked) is { } action) RunMenu(action);
        }
        finally { DestroyMenu(menu); }
    }
    private void RunMenu(ConsoleMenuItem item)
    {
        if (!item.Enabled) return;
        if (item.Command is { } cmd)
        {
            if (cmd == "quit" && MessageBoxW(console, Ui[UiText.CConfirmQuit], Ui[UiText.ConsoleTitle], 0x124) != 6) return; // Yes/No; default No
            if (item.OpenTitle is { } title && (!CanOpenDialog() || !GameOpening.Confirm(console, title, Ui))) return;
            SubmitConsoleCommand(cmd);
            if (item.SecondCommand is { } second) SubmitConsoleCommand(second);
            return;
        }
        switch (item.Id)
        {
            case nameof(UiText.PathOpen):
                if (Choose(new(PathPurpose.Game, Ui.Chinese, snapshot?.Player?.GameDirectory)) is { } game && GameOpening.Confirm(console, Path.GetFileName(game), Ui))
                    SubmitConsoleCommand("open " + CompletionWord.Quote(game, true)); break;
            case nameof(UiText.PathAddMenu):
                if (Choose(new(PathPurpose.Translation, Ui.Chinese, snapshot?.Player?.GameDirectory)) is { } folder)
                    SubmitConsoleCommand("language add " + CompletionWord.Quote(folder, true)); break;
            case nameof(UiText.AssetsAddMenu):
                if (Choose(new(PathPurpose.AssetPack, Ui.Chinese, snapshot?.Player?.GameDirectory)) is { } pack)
                    SubmitConsoleCommand("assets add " + CompletionWord.Quote(pack, true)); break;
            case nameof(UiText.PathShotAs):
                if (!CanOpenDialog()) break;
                var shots = Directory.CreateDirectory(Path.Combine(snapshot!.Player!.DataDirectory, "screenshots"));
                if (Choose(new(PathPurpose.Screenshot, Ui.Chinese, shots.FullName, GameScreenshots.NextName())) is { } shot)
                    SubmitConsoleCommand("shot " + CompletionWord.Quote(shot, true)); break;
            case nameof(UiText.CHide): ShowWindow(console, 0); break;
            case nameof(UiText.CFind): SetFocus(findBox); SendMessageW(findBox, EditSel, 0, -1); break;
            case nameof(UiText.CFindNext): SelectFind(1); break;
            case nameof(UiText.CFindPrevious): SelectFind(-1); break;
            case nameof(UiText.CCopy): SendMessageW(output, 0x301, 0, 0); break;
            case nameof(UiText.CCopyAll): CopyAllLog(); break;
            case nameof(UiText.CSelectAll): SendMessageW(output, EditSel, 0, -1); break;
            case nameof(UiText.CFindSelection): FindSelection(); break;
            case nameof(UiText.CClear): ClearDisplay(); break;
            case nameof(UiText.CScroll): autoScroll = !autoScroll; ApplyLogOptions(applyWrap: false); break;
            case nameof(UiText.CWrap): wordWrap = !wordWrap; ApplyLogOptions(); break;
            case nameof(UiText.CShotFolder): OpenLogTarget(Path.Combine(snapshot!.Player!.DataDirectory, "screenshots"), directory: true); break;
            case nameof(UiText.CSaveFolder): OpenLogTarget(snapshot!.Player!.SaveDirectory, directory: true); break;
            case nameof(UiText.SaveLocMenu): SubmitConsoleCommand("savedir edit"); break;
            case nameof(UiText.CLogFolder): OpenLogTarget(Path.GetDirectoryName(snapshot!.LogPath!)!, directory: true); break;
            case nameof(UiText.PsFolder): OpenLogTarget(PerformanceRecording.DirectoryForLog(snapshot?.LogPath), directory: true); break;
            case nameof(UiText.CLogFile): OpenLogTarget(snapshot!.LogPath!, directory: false); break;
        }
        bool CanOpenDialog() => !dialogs.RaiseIfBusy();
        string? Choose(PathRequest request) => shuttingDown ? null : Win32PathDialogs.Modal(console, request, dialogs, h =>
        {
            Volatile.Write(ref modalReceiver, h);
            if (shuttingDown) { if (h != 0) Win32PathDialogs.CancelModal(h); else PostMessageW(console, Shutdown, 0, 0); }
        });
    }
    private void OpenLogTarget(string path, bool directory)
    {
        try
        {
            path = Path.GetFullPath(path);
            if (directory) Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        { log.Write(LogLevel.Error, LogSource.Console, Ui.Format(UiText.Failure, e.Message)); }
    }
}
