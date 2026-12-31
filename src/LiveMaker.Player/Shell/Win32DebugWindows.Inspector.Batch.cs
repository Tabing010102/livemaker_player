using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private nint batchWindow, batchFont, batchTargets, operationLabel, operation, operandLabel, operand, alsoLock, allColumns, previewList, batchSummary, batchOK, batchCancel;
    private readonly List<nint> batchChildren = [];
    private int batchDpi, batchGeneration, previewGeneration, validPreviewGeneration = -1;
    private long previewAt;
    private bool creatingBatch;
    private BrowserSelection? batchSelection;
    private Task<BatchResult>? previewTask;
    private BatchResult? preview;
    internal nint BatchHandle => Volatile.Read(ref batchWindow);

    private void OpenBatch()
    {
        if (batchWindow != 0 || Selection() is not { Count: > 0 } selected) return;
        batchSelection = selected; creatingBatch = true;
        GetWindowRect(editor, out var owner);
        batchWindow = Checked(CreateWindowExW(0x80, className, Ui[UiText.BatchTitle], 0xcc0000, owner.Left, owner.Top, E(560), E(440), editor, 0, instance, 0));
        batchDpi = (int)GetDpiForWindow(batchWindow);
        SetWindowPos(batchWindow, 0, snapshotMode ? -20000 : (owner.Left + owner.Right - B(560)) / 2, snapshotMode ? 0 : (owner.Top + owner.Bottom - B(440)) / 2,
            B(560), B(440), 0x14);
        nint ChildControl(int id, string cls, uint flags, bool border = false)
        { var h = Control(batchWindow, id, cls, "", flags, border); batchChildren.Add(h); return h; }
        batchTargets = ChildControl(601, "STATIC", 0x4200); operationLabel = ChildControl(602, "STATIC", 0x200);
        operation = ChildControl(603, "COMBOBOX", TabStop | VScroll | 3); operandLabel = ChildControl(604, "STATIC", 0x200); operand = ChildControl(605, "EDIT", TabStop | 0x80, true);
        alsoLock = ChildControl(606, "BUTTON", TabStop | 3); allColumns = ChildControl(607, "BUTTON", TabStop | 3);
        previewList = ChildControl(608, "SysListView32", TabStop | 0x1000 | 4 | 1, true);
        SendMessageW(previewList, Lv + 54, 0, 0x10000 | 0x20); SetWindowTheme(previewList, "Explorer", null);
        batchSummary = ChildControl(609, "STATIC", 0x4200); batchOK = ChildControl(1, "BUTTON", TabStop | 1); batchCancel = ChildControl(2, "BUTTON", TabStop);
        BatchFont(); BatchLabels(); Shown(allColumns, selected.Rows.Grid); creatingBatch = false;
        batchThemeVersion = UiTheme.Version; Win32Theme.ApplyWindow(batchWindow);
        BatchLayout(); ChangePreview(0); EnableWindow(editor, false); ShowWindow(batchWindow, snapshotMode ? 4 : 5);
        if (!snapshotMode) SetFocus(operation);
    }
    private int B(int size) => (int)Math.Round(size * batchDpi / 96d);
    private void BatchFont()
    {
        nint old = batchFont; batchFont = CreateFontW(-B(14), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Microsoft YaHei UI");
        foreach (var c in batchChildren) SendMessageW(c, SetFont, batchFont, 1); if (old != 0) DeleteObject(old);
    }
    private void BatchLabels()
    {
        SetWindowTextW(batchWindow, Ui[UiText.BatchTitle]); SetWindowTextW(operationLabel, Ui[UiText.BatchOperation]); SetWindowTextW(operandLabel, Ui[UiText.VarEditValue]);
        int selected = Math.Max(0, (int)SendMessageW(operation, ComboSelection, 0, 0));
        Items(operation, new[] { UiText.BatchSet, UiText.BatchAdd, UiText.BatchSubtract, UiText.BatchMultiply, UiText.BatchInvert }.Select(k => Ui[k]), selected);
        SetWindowTextW(alsoLock, Ui[UiText.BatchAlsoLock]); SetWindowTextW(allColumns, Ui[UiText.BatchColumns]);
        SetWindowTextW(batchOK, Ui[UiText.FontOk]); SetWindowTextW(batchCancel, Ui[UiText.FontCancel]);
        UiText[] keys = [UiText.BatchAddress, UiText.BatchCurrent, UiText.BatchNew];
        // A width-only insertion leaves the native header without HDF_STRING, even if its
        // text is set afterwards. Insert complete columns as in the inspector's report view.
        for (int i = (int)SendMessageW(SendMessageW(previewList, LvHeader, 0, 0), 0x1200, 0, 0) - 1; i >= 0; i--) SendMessageW(previewList, Lv + 28, i, 0);
        for (int i = 0; i < keys.Length; i++) fixed (char* p = Ui[keys[i]])
        { var col = new ColumnInfo { Mask = 0xf, Text = p, Sub = i, Width = B(120) }; SendMessageW(previewList, Lv + 97, i, (nint)(&col)); }
    }
    private void BatchLayout()
    {
        if (creatingBatch || batchCancel == 0) return;
        GetClientRect(batchWindow, out var rect); int p = B(10), gap = B(6), h = B(26), right = rect.Right - p, width = right - p, y = p;
        Move(batchTargets, p, y, width, h); y += h + gap;
        int label = B(Ui.Chinese ? 64 : 76), combo = B(128), x = p;
        Move(operationLabel, x, y, label, h); x += label + gap; Move(operation, x, y, combo, B(180)); x += combo + gap;
        Move(operandLabel, x, y, B(48), h); x += B(48) + gap; Move(operand, x, y, right - x, h); y += h + gap;
        Move(alsoLock, p, y, width, h); y += h + gap;
        if (batchSelection?.Rows.Grid == true) { Move(allColumns, p, y, width, h); y += h + gap; }
        int buttonsY = rect.Bottom - p - h, summaryY = buttonsY - gap - h;
        Move(previewList, p, y, width, summaryY - gap - y); Move(batchSummary, p, preview?.Limited == true ? y : summaryY, width, h);
        int usable = width - B(22); int a = usable * 44 / 100, c = usable * 23 / 100;
        SendMessageW(previewList, Lv + 30, 0, a); SendMessageW(previewList, Lv + 30, 1, c); SendMessageW(previewList, Lv + 30, 2, usable - a - c);
        Move(batchCancel, right - B(80), buttonsY, B(80), h); Move(batchOK, right - 2 * B(80) - gap, buttonsY, B(80), h);
    }
    private BatchInput BatchDraft() => new((BatchOperation)Math.Max(0, (int)SendMessageW(operation, ComboSelection, 0, 0)), Text(operand),
        SendMessageW(alsoLock, 0xf0, 0, 0) != 0, batchSelection!.Rows.Grid && SendMessageW(allColumns, 0xf0, 0, 0) != 0);
    private void ChangePreview(int delay = 250)
    {
        batchGeneration++; previewAt = Environment.TickCount64 + delay; EnableWindow(batchOK, false);
        EnableWindow(operand, BatchDraft().Operation != BatchOperation.Invert);
        SetTimer(batchWindow, 1, (uint)Math.Max(1, delay), 0);
    }
    private void BatchTick(bool languageChanged)
    {
        if (batchWindow == 0 || creatingBatch) return;
        if (languageChanged) { BatchLabels(); BatchLayout(); ChangePreview(0); }
        if (previewTask is { IsCompleted: true } done)
        {
            previewTask = null;
            if (done.IsCompletedSuccessfully && previewGeneration == batchGeneration)
            {
                bool changedLimit = (preview?.Limited == true) != done.Result.Limited; preview = done.Result; validPreviewGeneration = previewGeneration;
                if (changedLimit) { Shown(previewList, !preview.Limited); BatchLayout(); }
                SetWindowTextW(batchTargets, preview.Targets); SetWindowTextW(batchSummary, preview.Summary);
                SendMessageW(previewList, LvCount, preview.Lines.Length, 3); InvalidateRect(previewList, 0, false);
                EnableWindow(batchOK, !preview.Limited && (preview.Changed > 0 || BatchDraft().AlsoLock));
            }
            else if (done.IsFaulted) SetWindowTextW(batchSummary, done.Exception!.GetBaseException().Message);
        }
        if (previewTask is null && Environment.TickCount64 >= previewAt)
        {
            KillTimer(batchWindow, 1); previewAt = long.MaxValue; previewGeneration = batchGeneration;
            previewTask = commands.Preview(batchSelection!, BatchDraft(), editorSession);
        }
    }
    private void CloseBatch(bool applyChanges)
    {
        if (batchWindow == 0) return;
        if (applyChanges)
        {
            var input = BatchDraft(); if (validPreviewGeneration != batchGeneration || preview is null || preview.Limited || preview.Changed == 0 && !input.AlsoLock) return;
            SubmitEdit(commands.Batch(batchSelection!, input, editorSession));
        }
        EnableWindow(editor, true); DestroyWindow(batchWindow); batchWindow = 0; batchSelection = null; previewTask = null; preview = null;
        batchChildren.Clear(); batchCancel = 0; if (!snapshotMode) SetFocus(list);
    }
    private bool BatchPreTranslate(ref Message msg)
    {
        if (msg.Id is not (KeyDown or 0x104)) return false;
        if (msg.W is 9 or 13 or 27 or >= 0x25 and <= 0x28 && Composing(msg.Window)) { DispatchNormally(ref msg); return true; }
        if (msg.W is 13 or 27) { CloseBatch(msg.W == 13); return true; } return false;
    }
    private nint? BatchMessage(uint msg, nuint w, nint l)
    {
        switch (msg)
        {
            case Close: CloseBatch(false); return 0;
            case 2: if (batchFont != 0) { DeleteObject(batchFont); batchFont = 0; } break;
            case Size: BatchLayout(); return 0;
            case Timer: BatchTick(false); return 0;
            case 0x24: ((MinMax*)l)->MinTrack = new Pair { A = B(480), B = B(360) }; return 0;
            case 0x2e0: batchDpi = (int)(w & 0xffff); BatchFont(); var r = *(Rect*)l; SetWindowPos(batchWindow, 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x14); BatchLayout(); return 0;
            case Command when !creatingBatch:
                if (l == batchOK || l == batchCancel) CloseBatch(l == batchOK);
                else if (l == operation && w >> 16 == 1 || l == operand && w >> 16 == 0x300 || (l == alsoLock || l == allColumns) && w >> 16 == 0) ChangePreview();
                return 0;
            case WmNotify when l != 0 && ((NotifyHeader*)l)->From == previewList && ((NotifyHeader*)l)->Code == DispInfo:
                var item = &((DisplayInfo*)l)->Item;
                if ((item->Mask & 1) != 0 && item->Text != null && item->Capacity > 0 && preview?.Lines.ElementAtOrDefault(item->Item) is { } row)
                {
                    string text = item->Sub switch { 0 => row.Address, 1 => row.Current, _ => row.New };
                    int n = Math.Min(text.Length, item->Capacity - 1); text.AsSpan(0, n).CopyTo(new Span<char>(item->Text, n)); item->Text[n] = '\0';
                }
                return 0;
        }
        return Win32Theme.HandleWindowMessage(batchWindow, msg, w, l);
    }
}
