using System.ComponentModel;
using System.Runtime.InteropServices;
using LiveMaker.Core.Imaging;
using LiveMaker.Player.Diagnostics;
using LiveMaker.Player.Snapshots;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    internal sealed class SnapshotDialog : ToolDialog
    {
        internal const int ListId = 100, PreviewId = 101, SaveId = 102, RestoreId = 103, DeleteId = 104, StatusId = 105, CloseId = 2;
        internal const int FilterLabelId = 106, FilterId = 107, CountId = 108, NoteLabelId = 109, NoteId = 110, SaveNoteId = 111;
        private static readonly UiText[] Columns = [UiText.SnapColTime, UiText.SnapColNote, UiText.SnapColText, UiText.SnapColStatus];
        private nint list, preview, save, restore, delete, close, status;
        private nint filterLabel, filter, count, noteLabel, noteEdit, saveNote;
        private SnapshotRow[] allRows = [], visibleRows = [];
        private SnapshotFilter mode;
        private string? editingId;
        private bool noteDirty;
        private (string Id, string Note)? submittedNote;
        private RgbaImage? thumbnail;
        private byte[]? dibPixels;
        private Task<SnapshotRow[]>? reading;
        private Task<DebugReply>? operation;
        private bool rebuilding, confirming, chinese, refreshNeeded;
        private readonly string directory;
        private FileSystemWatcher? watcher;
        private long nextWatchCheck;
        private int changed, watchFailed;
        private string? opening;

        internal SnapshotDialog(DebugCommandQueue port, PlayerLog log, nint anchor, bool activate, string directory)
            : base(port, log, anchor, activate, "SessionSnapshots", 1040, 410, resizable: true, minimumWidth: 760, minimumHeight: 340)
        {
            this.directory = directory;
            Start(wait: false);
        }
        internal Task Show(string reply) { Interlocked.Exchange(ref opening, reply); return PostOpenWhenReady(); }

        protected override void CreateControls()
        {
            var common = new CControls { Size = sizeof(CControls), Classes = 1 }; // ICC_LISTVIEW_CLASSES
            if (!InitCommonControlsEx(ref common)) throw new Win32Exception();
            filterLabel = ChildWindow("STATIC", FilterLabelId, 0x200);
            filter = ChildWindow("COMBOBOX", FilterId, TabStop | VScroll | 3); // CBS_DROPDOWNLIST
            count = ChildWindow("STATIC", CountId, 0x282); // SS_RIGHT | CENTERIMAGE | NOPREFIX
            list = ChildWindow("SysListView32", ListId, TabStop | 1 | 4 | 8 | 0x8000, 0x200); // report, single selection, no sorting
            SendMessageW(list, Lv + 54, 0, 0x14020); // full row, label tips, double buffering
            SetWindowTheme(list, "Explorer", null);
            SetColumns(insert: true);
            preview = ChildWindow("STATIC", PreviewId, 0x0d, 0x200); // SS_OWNERDRAW
            noteLabel = ChildWindow("STATIC", NoteLabelId, 0x200);
            noteEdit = ChildWindow("EDIT", NoteId, TabStop | 0x80, 0x200); // ES_AUTOHSCROLL
            SendMessageW(noteEdit, 0xc5, SnapshotMetadata.NoteLimit, 0); // EM_SETLIMITTEXT
            saveNote = ChildWindow("BUTTON", SaveNoteId, TabStop);
            save = ChildWindow("BUTTON", SaveId, TabStop); restore = ChildWindow("BUTTON", RestoreId, TabStop);
            delete = ChildWindow("BUTTON", DeleteId, TabStop); close = ChildWindow("BUTTON", CloseId, TabStop);
            status = ChildWindow("STATIC", StatusId, 0x4280); // SS_ENDELLIPSIS | CENTERIMAGE | NOPREFIX
        }

        protected override nint? MessageForWindow(uint msg, nuint w, nint l)
        {
            switch (msg)
            {
                case Open:
                    if (Interlocked.Exchange(ref opening, null) is not { } reply) return 0;
                    if (!IsWindowVisible(hwnd))
                    {
                        Labels(); Layout(); EnsureOnScreen(); RebuildList();
                        ShowWindow(hwnd, activate ? 5 : 4); SetTimer(hwnd, 1, 100, 0);
                        if (activate) SetFocus(list);
                    }
                    if (activate) SetForegroundWindow(GetLastActivePopup(hwnd));
                    SetWindowTextW(status, reply); refreshNeeded = true; Tick(); return 0;
                case Close: Hide(); return 0;
                case Size: Layout(); return 0;
                case Timer: Tick(); return 0;
                case Command when l == filter && (w >> 16) == 1: // CBN_SELCHANGE
                    mode = (SnapshotFilter)(int)SendMessageW(filter, ComboSelection, 0, 0);
                    RebuildList(); return 0;
                case Command when l == noteEdit && (w >> 16) == 0x300: // EN_CHANGE
                    UpdateDraft(Selection); return 0;
                case Command when (w >> 16) == 0: RunAction((int)(w & 0xffff)); return 0;
                case 0x138 when l == count: return Win32Theme.StaticColor((nint)w, Win32Theme.MutedText);
                case WmDrawItem when (int)w == PreviewId: DrawPreview((DrawItem*)l); return 1;
                case WmNotify when l != 0 && ((NotifyHeader*)l)->From == list && !rebuilding:
                    var notification = (ListNotification*)l;
                    if (notification->Header.Code == ItemChanged) UpdateSelection();
                    else if (notification->Header.Code == -3 && notification->Item >= 0) RunAction(RestoreId); // NM_DBLCLK
                    else if (notification->Header.Code == CustomDraw) return SnapshotCustomDraw((ListDraw*)l);
                    break;
            }
            return null;
        }

        protected override bool PreTranslate(ref Message msg)
        {
            if (msg.Id != KeyDown) return false;
            if (msg.W is 9 or 13 or 27 or 0x2e or >= 0x25 and <= 0x28 && Composing(msg.Window))
            { DispatchNormally(ref msg); return true; }
            if (msg.Window == noteEdit)
            {
                if (msg.W == 13) { RunAction(SaveNoteId); return true; }
                if (msg.W == 27 && noteDirty)
                {
                    SetWindowTextW(noteEdit, Selection.Row?.Note ?? "");
                    if (activate) SetFocus(list);
                    return true;
                }
                if (msg.W != 27) return false; // Delete belongs to the native edit.
            }
            if (msg.Window == filter && (msg.W is 13 or 0x2e || msg.W == 27 && SendMessageW(filter, 0x157, 0, 0) != 0))
            { DispatchNormally(ref msg); return true; } // Let the combo close its own drop-down.
            switch (msg.W)
            {
                case 13: RunAction(msg.Window == saveNote ? SaveNoteId : RestoreId); return true;
                case 0x2e: RunAction(DeleteId); return true;
                case 27: Hide(); return true;
                default: return false;
            }
        }

        private void Hide()
        {
            KillTimer(hwnd, 1); ShowWindow(hwnd, 0); StopWatching(); SetRows([]); reading = null; nextWatchCheck = 0;
        }
        protected override void Closed() => StopWatching();
        private void StopWatching() { watcher?.Dispose(); watcher = null; }

        private long sessionGeneration;
        private void Tick()
        {
            if (!IsWindowVisible(hwnd)) return;
            if (sessionGeneration != port.SessionGeneration) { sessionGeneration = port.SessionGeneration; refreshNeeded = true; }
            if (chinese != Ui.Chinese) { Labels(); Layout(); RebuildList(); }
            if (operation is { IsCompleted: true } reply)
            {
                operation = null;
                if (reply.IsCompletedSuccessfully)
                {
                    SetWindowTextW(status, reply.Result.Text);
                    if (reply.Result.Success && submittedNote is { } saved)
                    {
                        // A later edit may already be in the field when the worker replies.
                        if (editingId == saved.Id && Draft == saved.Note) noteDirty = false;
                        int index = Array.FindIndex(allRows, r => r.Id == saved.Id);
                        if (index >= 0) { allRows[index] = allRows[index] with { Note = saved.Note }; RebuildList(); }
                    }
                }
                else if (reply.Exception is { } error) SetWindowTextW(status, error.GetBaseException().Message);
                submittedNote = null;
                refreshNeeded = true; UpdateSelection();
            }
            long now = Environment.TickCount64;
            if (now >= nextWatchCheck) { WatchDirectory(); nextWatchCheck = now + 1000; }
            if (Interlocked.Exchange(ref changed, 0) != 0) refreshNeeded = true;
            if (reading is { IsCompleted: true } result)
            {
                reading = null;
                if (result.IsCompletedSuccessfully && !refreshNeeded) SetRows(result.Result);
                else if (result.Exception is { } error) log.Write(LogLevel.Debug, LogSource.Save, error.GetBaseException().Message);
            }
            if (refreshNeeded && reading is null && operation is null)
            {
                refreshNeeded = false; reading = port.SessionSnapshots();
            }
        }

        // Watch for publications by other windows/processes without repeatedly verifying every file.
        // The directory may not exist until the first save. Notifications are hints; only the queue supplies rows.
        private void WatchDirectory()
        {
            bool exists = Directory.Exists(directory);
            if (Interlocked.Exchange(ref watchFailed, 0) != 0 || watcher is not null && !exists) { StopWatching(); refreshNeeded = true; }
            if (!exists || watcher is not null) return;
            try
            {
                watcher = new(directory, "*.lmsnap") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
                watcher.Created += Changed; watcher.Deleted += Changed; watcher.Changed += Changed; watcher.Renamed += Changed;
                watcher.Error += (_, _) => Interlocked.Exchange(ref watchFailed, 1);
                watcher.EnableRaisingEvents = true;
                refreshNeeded = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Some filesystems do not support notifications. Poll once the previous read is finished.
                StopWatching(); if (reading is null) refreshNeeded = true;
            }
            void Changed(object sender, FileSystemEventArgs e) => Interlocked.Exchange(ref changed, 1);
        }

        private SnapshotActions Selection
        {
            get
            {
                int index = (int)SendMessageW(list, LvNext, -1, 2); // LVNI_SELECTED
                return new((uint)index < visibleRows.Length ? visibleRows[index] : null, operation is not null || confirming);
            }
        }
        private void RunAction(int id)
        {
            var selection = Selection;
            switch (id)
            {
                case CloseId: Hide(); return;
                case SaveId when selection.CanSave: operation = port.Submit("snapshot save"); break;
                case SaveNoteId when !selection.Busy && selection.Row is { CanEditNote: true } row && noteDirty:
                    string note = Draft;
                    submittedNote = (row.Id, note);
                    operation = port.Submit(SnapshotCommands.NoteCommand(row.Id, note)); break;
                case RestoreId when selection.CanRestore: operation = port.Submit("snapshot restore " + selection.Row!.Id); break;
                case DeleteId when selection.CanDelete:
                    confirming = true;
                    try
                    {
                        if (MessageBoxW(hwnd, Ui[UiText.SnapConfirmDelete], Ui[UiText.SnapTitle], 0x124) == 6) // Yes/No, default No
                            operation = port.Submit("snapshot delete " + selection.Row!.Id);
                    }
                    finally { confirming = false; }
                    break;
                default: return;
            }
            UpdateSelection();
        }
        private string Draft => SnapshotMetadata.NormalizeNote(Text(noteEdit));
        private void UpdateDraft(SnapshotActions selection)
        {
            noteDirty = selection.Row is { CanEditNote: true } row && Draft != row.Note;
            EnableWindow(saveNote, !selection.Busy && noteDirty);
        }
        private void UpdateSelection()
        {
            var selection = Selection;
            EnableWindow(save, selection.CanSave); EnableWindow(restore, selection.CanRestore); EnableWindow(delete, selection.CanDelete);
            var editable = selection.Row is { CanEditNote: true } row ? row : null;
            EnableWindow(noteEdit, editable is not null);
            if (editable is null || editingId != editable.Id || !noteDirty)
            {
                string value = editable?.Note ?? "";
                if (Text(noteEdit) != value) SetWindowTextW(noteEdit, value);
            }
            editingId = editable?.Id;
            UpdateDraft(selection);
            var image = selection.Row?.Preview;
            if (image == thumbnail) return;
            thumbnail = image; dibPixels = image?.Pixels.ToArray();
            if (dibPixels is { } pixels)
                for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]); // RGBA -> BGRX on this STA
            InvalidateRect(preview, 0, true);
        }
        private void SetRows(SnapshotRow[] next)
        {
            allRows = next;
            RebuildList();
        }
        private void RebuildList()
        {
            string? selected = Selection.Row?.Id;
            rebuilding = true; SendMessageW(list, SetRedraw, 0, 0);
            try
            {
                SendMessageW(list, Lv + 9, 0, 0);
                visibleRows = SnapshotRow.Filter(allRows, mode);
                SetWindowTextW(count, mode == SnapshotFilter.All ? Ui.Format(UiText.SnapCountAll, allRows.Length) :
                    Ui.Format(UiText.SnapCountFiltered, visibleRows.Length, allRows.Length));
                for (int i = 0; i < visibleRows.Length; i++)
                {
                    var row = visibleRows[i];
                    Cell(i, 0, row.TimeLabel(Ui)); Cell(i, 1, row.Note); Cell(i, 2, row.Text); Cell(i, 3, row.StatusLabel(Ui));
                    if (row.Id == selected)
                    {
                        var state = new LvItem { State = 3, StateMask = 3 };
                        SendMessageW(list, LvSetState, i, (nint)(&state)); SendMessageW(list, LvEnsure, i, 0);
                    }
                }
            }
            finally { SendMessageW(list, SetRedraw, 1, 0); rebuilding = false; }
            InvalidateRect(list, 0, true); UpdateSelection();

            void Cell(int i, int sub, string value)
            {
                fixed (char* text = value)
                {
                    var item = new LvItem { Mask = 1, Item = i, Sub = sub, Text = text };
                    SendMessageW(list, Lv + (sub == 0 ? 77u : 116u), i, (nint)(&item)); // INSERTITEMW / SETITEMTEXTW
                }
            }
        }

        private nint SnapshotCustomDraw(ListDraw* draw)
        {
            if (draw->Draw.Stage == 0x10001 && Win32Theme.ListSelection(list, draw->Draw.Item, ref draw->Draw.State, ref draw->Color, ref draw->Background)) return 0x22;
            if (draw->Draw.Stage is 1 or 0x10001) return 0x20; // notify item and subitem drawing
            if (draw->Draw.Stage == 0x30001 && draw->Sub == 3 && draw->Draw.Item < (nuint)visibleRows.Length &&
                visibleRows[(int)draw->Draw.Item].Reason is not null)
                draw->Color = Win32Theme.Error;
            return 0;
        }

        private void Labels()
        {
            if (Text(status) == new ConsoleLocale(chinese)[UiText.SnapOpened]) SetWindowTextW(status, Ui[UiText.SnapOpened]);
            chinese = Ui.Chinese; SetWindowTextW(hwnd, Ui[UiText.SnapTitle]);
            SetWindowTextW(filterLabel, Ui[UiText.SnapFilterLabel]);
            Items(filter, [Ui[UiText.SnapFilterAll], Ui[UiText.SnapFilterManual], Ui[UiText.SnapFilterAuto]], (int)mode);
            SetWindowTextW(noteLabel, Ui[UiText.SnapNoteLabel]); SendText(noteEdit, 0x1501, 1, Ui[UiText.SnapNoteCue]);
            SetWindowTextW(saveNote, Ui[UiText.SnapNoteSave]);
            SetColumns(insert: false);
            SetWindowTextW(save, Ui[UiText.SnapSave]); SetWindowTextW(restore, Ui[UiText.SnapRestore]);
            SetWindowTextW(delete, Ui[UiText.SnapDelete]); SetWindowTextW(close, Ui[UiText.SnapClose]);
        }
        private void SetColumns(bool insert)
        {
            for (int i = 0; i < Columns.Length; i++) fixed (char* text = Ui[Columns[i]])
            {
                var col = new ColumnInfo { Mask = 0xd, Text = text, Sub = i };
                SendMessageW(list, Lv + (insert ? 97u : 96u), i, (nint)(&col));
            }
        }
        protected override void Layout()
        {
            if (status == 0) return;
            GetClientRect(hwnd, out var r);
            int pad = S(10), gap = S(8), width = r.Right - 2 * pad;
            int h = S(26), labelWidth = MeasureText(Text(filterLabel)) + S(8), filterX = pad + labelWidth;
            Move(filterLabel, pad, pad, labelWidth, h);
            SendMessageW(filter, 0x153, -1, h - S(6));
            Move(filter, filterX, pad, S(170), S(120));
            int countX = filterX + S(170) + gap;
            Move(count, countX, pad, r.Right - pad - countX, h);

            int statusY = r.Bottom - pad - S(22), buttonsY = statusY - gap - h, bodyY = pad + h + gap, body = buttonsY - gap - bodyY;
            int rightWidth = Math.Max(S(210), (width - gap) * 27 / 100), listWidth = width - rightWidth - gap;
            int rightX = pad + listWidth + gap, previewHeight = Math.Max(S(110), body - S(84) - gap);
            Move(list, pad, bodyY, listWidth, body); Move(preview, rightX, bodyY, rightWidth, previewHeight);
            int noteY = bodyY + previewHeight + gap, saveNoteWidth = ButtonWidth(saveNote);
            Move(noteLabel, rightX, noteY, rightWidth, S(20));
            Move(noteEdit, rightX, noteY + S(26), rightWidth, h);
            Move(saveNote, r.Right - pad - saveNoteWidth, bodyY + body - h, saveNoteWidth, h);
            GetClientRect(list, out var left);
            int savedWidth = Math.Clamp(left.Right * 39 / 100, S(240), S(320));
            int noteWidth = Math.Clamp(left.Right * 19 / 100, S(100), S(200));
            int statusWidth = Math.Clamp(left.Right * 19 / 100, S(130), S(185));
            // The native report view also reserves cell padding. Use spare Text width for
            // localized labels, keeping the same column bounds and a stable layout across filters.
            int spare = Math.Max(0, left.Right - savedWidth - noteWidth - statusWidth - S(100));
            const string timestamp = "0000-00-00 00:00:00";
            FitLabel(ref savedWidth, S(320), Math.Max(MeasureText(timestamp + Ui[UiText.SnapAuto]), MeasureText(timestamp + Ui[UiText.SnapAutoRestart])));
            FitLabel(ref statusWidth, S(185), MeasureText(Ui[UiText.SnapWhyDamaged]));
            int textWidth = Math.Max(S(100), left.Right - savedWidth - noteWidth - statusWidth);
            SendMessageW(list, Lv + 30, 0, savedWidth); SendMessageW(list, Lv + 30, 1, noteWidth);
            SendMessageW(list, Lv + 30, 2, textWidth); SendMessageW(list, Lv + 30, 3, statusWidth);
            int x = pad;
            int ButtonWidth(nint control) => Math.Max(S(84), MeasureText(Text(control)) + S(24));
            foreach (var button in new[] { save, restore, delete })
            { int w = ButtonWidth(button); Move(button, x, buttonsY, w, S(26)); x += w + gap; }
            int closeWidth = ButtonWidth(close); Move(close, r.Right - pad - closeWidth, buttonsY, closeWidth, S(26)); Move(status, pad, statusY, width, S(22));

            void FitLabel(ref int column, int maximum, int measured)
            {
                int extra = Math.Clamp(measured + S(16) - column, 0, Math.Min(spare, maximum - column));
                column += extra; spare -= extra;
            }
        }
        private int MeasureText(string text)
        {
            string plain = text.Replace("&", "", StringComparison.Ordinal); nint dc = GetDC(hwnd); if (dc == 0) return 0;
            nint old = SelectObject(dc, uiFont);
            try { return GetTextExtentPoint32W(dc, plain, plain.Length, out var size) ? size.A : 0; }
            finally { SelectObject(dc, old); ReleaseDC(hwnd, dc); }
        }
        private void DrawPreview(DrawItem* draw)
        {
            var box = draw->Rect;
            nint background = CreateSolidBrush((uint)Rgb(34, 38, 46));
            FillRect(draw->Dc, ref box, background); DeleteObject(background);
            if (thumbnail is not { } image || dibPixels is null)
            {
                SetBkMode(draw->Dc, 1); SetTextColor(draw->Dc, (uint)Rgb(170, 178, 190));
                nint old = SelectObject(draw->Dc, uiFont);
                DrawTextW(draw->Dc, Ui[UiText.SnapNoPreview], -1, ref box, 0x25); // centered, vertically centered, single line
                SelectObject(draw->Dc, old); return;
            }
            int w = box.Right - box.Left, h = box.Bottom - box.Top;
            double scale = Math.Min((double)w / image.Width, (double)h / image.Height);
            int width = Math.Max(1, (int)Math.Round(image.Width * scale)), height = Math.Max(1, (int)Math.Round(image.Height * scale));
            var info = new BitmapHeader { Size = sizeof(BitmapHeader), Width = image.Width, Height = -image.Height, Planes = 1, Bits = 32 };
            fixed (byte* pixels = dibPixels) StretchDIBits(draw->Dc, box.Left + (w - width) / 2, box.Top + (h - height) / 2, width, height,
                0, 0, image.Width, image.Height, pixels, ref info, 0, 0xcc0020); // SRCCOPY, top-down source
        }
        [StructLayout(LayoutKind.Sequential)] private struct BitmapHeader
        { public int Size, Width, Height; public ushort Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important; }
        [DllImport("gdi32")] private static extern nint CreateSolidBrush(uint color);
        [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
        [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
        [DllImport("gdi32")] private static extern uint SetTextColor(nint dc, uint color);
        [DllImport("gdi32")] private static extern int SetBkMode(nint dc, int mode);
        [DllImport("gdi32", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32W(nint dc, string text, int length, out Pair size);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int DrawTextW(nint dc, string text, int length, ref Rect rect, uint format);
        [DllImport("gdi32")] private static extern int StretchDIBits(nint dc, int x, int y, int width, int height, int fromX, int fromY,
            int fromWidth, int fromHeight, byte* bits, ref BitmapHeader info, uint usage, uint rasterOp);
    }
}
