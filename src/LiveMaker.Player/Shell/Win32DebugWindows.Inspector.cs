using System.Globalization;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    private nint editor, searchLabel, search, matchLabel, match, textLabel, textMode, typeLabel, typeMode, refresh,
        categories, back, breadcrumb, pathTail, gridButton, listButton, range, list,
        detail, gameValue, editLabel, number, boolean, multiline, recentValues, original, translation, apply, hold, copy, status,
        automatic, batchButton, undoButton, redoButton, snapshotRule, snapshotTitle, snapshotState, recordSnapshot, withinResults, compareLabel, compare;
    private readonly nint[] steps = new nint[4];
    private readonly Dictionary<nint, UiText> editorLabels = [];
    private readonly List<nint> editorControls = [];
    private readonly List<nint> parentLinks = [];
    private nint editorFont, editorBold, editorSmall;
    private int editorDpi = 96, gridColumn;
    private bool filling, dirty, rebuild, editorInitializing, snapshotMode;
    private BrowserQuery browser = new();
    private readonly VariableNavigation navigation = new();
    private BrowserPosition? restore;
    private BrowserSlice? slice;
    private BrowserItem? bound;
    private string? editBase;
    private VariableRow? draftTarget;
    private RowSet chosen = RowSet.Empty;
    private SelectionSummary? multi;
    private bool autoRefresh = true, layoutDirty = true;
    private bool? textOptionsAvailable, pendingTextOptions;
    private long displayedRevision, paintedAt, editorSession;
    private readonly Dictionary<nint, (int X, int Y, int W, int H)> placements = [];
    private readonly Dictionary<nint, string> captions = [];
    private Task<string>? copying;
    private string? EditorType => multi is not null ? multi.CommonType : (dirty ? draftTarget?.Type : null) ?? bound?.Row.Type;
    private string[] editorOptions = [];
    private readonly Dictionary<int, BrowserLine> cache = [];
    private Task<BrowserSlice>? browsing;
    private BrowserRequest? requested;
    private int generation, requestedGeneration;
    private long refreshAfter, searchAfter;
    private Task<DebugReply>? editing;
    private Task<SnapshotInfo>? recording;
    private long draftRevision, submittedDraft = -1;
    private void SubmitEdit(Task<DebugReply> reply, bool consumesDraft = false)
    { editing = reply; submittedDraft = consumesDraft && dirty ? draftRevision : -1; }
    private string? resultText;
    private bool resultSuccess;

    // Tests show this same window off-screen without focus or a cross-thread owner.
    internal void OpenInspector(bool activate) => PostMessageW(console, Inspect, activate ? 0u : 1u, 0);
    internal nint InspectorHandle => Volatile.Read(ref editor);

    private void ShowEditor(bool activate = true)
    {
        if (editor == 0)
        {
            snapshotMode = !activate; editorInitializing = true; editorSession = commands.SessionGeneration;
            var init = new Pair { A = sizeof(Pair), B = 1 }; InitCommonControlsEx(ref init);
            editor = Top(Ui[UiText.InspectorTitle], 1040, 680); editorDpi = (int)GetDpiForWindow(editor);
            SetWindowPos(editor, 0, -20000, 0, E(1040), E(680), activate ? 0x16u : 0x14u);
            searchLabel = Label(201, UiText.VarFind); search = C(202, "EDIT", TabStop | 0x80, true);
            matchLabel = Label(203, UiText.VarMatch); match = Combo(204); textLabel = Label(205, UiText.VarText); textMode = Combo(206);
            typeLabel = Label(207, UiText.VarTypeFilter); typeMode = Combo(208); automatic = Button(235, UiText.VarAutoRefresh, 3);
            SendMessageW(automatic, 0xf1, 1, 0); refresh = Button(209, UiText.VarRefresh);
            categories = C(210, "LISTBOX", TabStop | VScroll | 0x161, true); // NOTIFY | OWNERDRAWVARIABLE | HASSTRINGS | NOINTEGRALHEIGHT
            snapshotRule = C(239, "STATIC", 0x10); snapshotTitle = Label(240, UiText.VarSnapshot); snapshotState = C(241, "STATIC", 0x200);
            recordSnapshot = Button(242, UiText.VarRecordSnapshot); withinResults = Button(243, UiText.VarWithinResults, 3);
            compareLabel = Label(244, UiText.VarCompare); compare = Combo(245); EnableWindow(compare, false);
            back = Button(211, UiText.VarBack); breadcrumb = C(212, "STATIC", 0x100 | 0x200); pathTail = C(213, "STATIC", 0x4000 | 0x200);
            gridButton = Button(214, UiText.VarGrid, 0x20009 | 0x1000); listButton = Button(215, UiText.VarList, 0x1009);
            range = C(216, "STATIC", 0x202); list = C(217, "SysListView32", TabStop | 0x20000 | 0x1000 | 0x8 | 1, true);
            SendMessageW(list, Lv + 54, 0, 0x10000 | 0x20 | 0x10); SetWindowTheme(list, "Explorer", null);
            SetWindowSubclass(SendMessageW(list, LvHeader, 0, 0), &SortHeaderProc, 1, 0);
            detail = C(218, "STATIC", 0x4200); gameValue = C(219, "STATIC", 0x4202);
            editLabel = Label(220, UiText.VarEditValue); number = Combo(221, true); boolean = Combo(222);
            multiline = C(223, "EDIT", TabStop | VScroll | 4 | 0x40 | 0x1000, true); SendMessageW(multiline, 0xc5, 0x7ffffffe, 0);
            SetWindowSubclass(multiline, &MultilineCueProc, 1, 0);
            for (int i = 0; i < steps.Length; i++) { steps[i] = C(224 + i, "BUTTON", TabStop); SetWindowTextW(steps[i], new[] { "−10", "−1", "+1", "+10" }[i]); }
            recentValues = Button(228, UiText.VarHistory); original = Button(229, UiText.VarFillOriginal); translation = Button(230, UiText.VarFillTranslation);
            apply = Button(231, UiText.VarApply); batchButton = Button(236, UiText.BatchEdit); hold = Button(232, UiText.VarLock); copy = Button(233, UiText.VarCopyAddress); status = C(234, "STATIC", 0x4200);
            undoButton = Button(237, UiText.VarUndo); redoButton = Button(238, UiText.VarRedo); EnableWindow(undoButton, false); EnableWindow(redoButton, false);
            EditorFonts(); TranslateEditor(); editorInitializing = false; LayoutEditor(); BindEditor(null, false);
            Win32Theme.SetDividerStyle(snapshotRule);
            Win32Theme.RefreshIfChanged(editor, ref editorThemeVersion);
            restore = new(browser); rebuild = true;
        }
        if (batchWindow != 0) { if (activate) SetForegroundWindow(batchWindow); return; }
        if (activate) { ShowWindow(editor, 5); SetForegroundWindow(editor); SetFocus(search); }
        else ShowWindow(editor, 4); // SW_SHOWNOACTIVATE
        refreshAfter = 0; RefreshEditor();
    }

    private nint C(int id, string cls, uint style = 0, bool border = false)
    { var hwnd = Control(editor, id, cls, "", style, border); editorControls.Add(hwnd); return hwnd; }
    private nint Label(int id, UiText key) { var h = C(id, "STATIC", 0x200); editorLabels[h] = key; return h; }
    private nint Button(int id, UiText key, uint flags = 0) { var h = C(id, "BUTTON", TabStop | flags); editorLabels[h] = key; return h; }
    private nint Combo(int id, bool editable = false) => C(id, "COMBOBOX", TabStop | VScroll | (editable ? 0x42u : 3u));
    private int E(int logical) => (int)Math.Round(logical * editorDpi / 96.0);
    private void EditorFonts()
    {
        var old = new[] { editorFont, editorBold, editorSmall };
        nint Font(int size, int weight) => CreateFontW(-E(size), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, "Microsoft YaHei UI");
        editorFont = Font(14, 400); editorBold = Font(14, 700); editorSmall = Font(12, 400);
        foreach (var h in editorControls) SendMessageW(h, SetFont, h == breadcrumb || h == detail || h == snapshotTitle ? editorBold : editorFont, 1);
        foreach (var h in old) if (h != 0) DeleteObject(h);
    }
    private static void Items(nint combo, IEnumerable<string> values, int selected)
    { SendMessageW(combo, 0x14b, 0, 0); foreach (var s in values) SendText(combo, ComboAdd, 0, s); SendMessageW(combo, ComboSelect, selected, 0); }
    private void TranslateEditor()
    {
        filling = true; layoutDirty = true; captions.Clear(); textOptionsAvailable = null;
        SetWindowTextW(editor, Ui[UiText.InspectorTitle]); foreach (var (h, key) in editorLabels) SetWindowTextW(h, Ui[key]);
        SendText(search, 0x1501, 1, Ui[UiText.VarCue]);
        Items(match, new[] { UiText.VarBoth, UiText.VarNameOnly, UiText.VarValueOnly }.Select(key => Ui[key]), (int)browser.Match);
        TextOptions(slice?.HasTranslations == true);
        Items(typeMode, VariableLabels.Types.Select(key => Ui[key]), (int)browser.Type); Items(boolean, ["TRUE", "FALSE"], -1);
        Items(compare, new[] { UiText.VarAll, UiText.VarChanged, UiText.VarUnchanged, UiText.VarIncreased, UiText.VarDecreased }.Select(key => Ui[key]), (int)browser.Compare);
        SnapshotCaption(slice?.Snapshot);
        SendMessageW(categories, ListClear, 0, 0);
        for (int i = 0; i < 11; i++) SendText(categories, ListAdd, 0, i == 8 ? "" : VariableLabels.Category(Ui, CategoryAt(i)));
        SyncControls(); filling = false;
        SetWindowTextW(hold, Ui[bound is { Locks: > 0, Row.Expandable: false } ? UiText.VarUnlock : UiText.VarLock]);
        columnKey = null;
    }
    private void TextOptions(bool has)
    {
        if (textOptionsAvailable == has) { pendingTextOptions = null; return; }
        if (SendMessageW(textMode, 0x157, 0, 0) != 0) { pendingTextOptions = has; return; }
        Items(textMode, has ? new[] { UiText.VarCurrent, UiText.VarOriginal, UiText.VarTranslation, UiText.VarTexts }.Select(k => Ui[k]) : [Ui[UiText.VarNoTranslation]], has ? (int)browser.Text : 0);
        EnableWindow(textMode, has); textOptionsAvailable = has; pendingTextOptions = null;
    }
    private void SyncControls()
    {
        if (Text(search) != browser.Search) SetWindowTextW(search, browser.Search);
        SendMessageW(match, ComboSelect, (int)browser.Match, 0); SendMessageW(textMode, ComboSelect, slice?.HasTranslations == true ? (int)browser.Text : 0, 0);
        SendMessageW(typeMode, ComboSelect, (int)browser.Type, 0); SendMessageW(categories, ListSelect, CategoryIndex(browser.Category), 0);
        SendMessageW(compare, ComboSelect, (int)browser.Compare, 0);
    }
    private void SnapshotCaption(SnapshotInfo? info) => Caption(snapshotState, info is null ? Ui[UiText.VarNoSnapshot] : Ui.Format(UiText.VarSnapshotState, info.Time, info.Count));
    private static VarCategory CategoryAt(int index) => (VarCategory)(index > 8 ? index - 1 : index);
    private static int CategoryIndex(VarCategory cat) => (int)cat + (cat >= VarCategory.Locked ? 1 : 0);
    private int Measure(string text, nint fontHandle = 0)
    {
        var dc = GetDC(editor); var old = SelectObject(dc, fontHandle == 0 ? editorFont : fontHandle); var r = new Rect();
        DrawTextW(dc, text, -1, ref r, 0x400 | 0x20); SelectObject(dc, old); ReleaseDC(editor, dc); return r.Right - r.Left;
    }

    private void Caption(nint h, string value, bool widthMatters = false)
    {
        if (captions.TryGetValue(h, out var old) && old == value) return;
        if (widthMatters && (old is null || Measure(old) != Measure(value))) layoutDirty = true;
        captions[h] = value; SetWindowTextW(h, value);
    }
    private void LayoutEditor()
    {
        if (editorInitializing || status == 0 || !layoutDirty) return;
        layoutDirty = false;
        void Move(nint h, int x, int y, int w, int height)
        {
            var r = (x, y, Math.Max(w, 1), Math.Max(height, 1)); if (placements.TryGetValue(h, out var prev) && prev == r) return;
            placements[h] = r; Win32DebugWindows.Move(h, x, y, w, height);
        }
        GetClientRect(editor, out var client);
        int pad = E(10), gap = E(6), line = E(26), width = client.Right - 2 * pad, x = pad, y = pad;
        int LabelWidth(nint h) => Measure(Text(h)) + E(3);
        int ButtonWidth(nint h) => Math.Max(E(80), Measure(Text(h)) + E(24));
        void Place(nint h, int w, int height) { Move(h, x, y, w, height); x += w + gap; }
        int labels = LabelWidth(searchLabel) + LabelWidth(matchLabel) + LabelWidth(textLabel) + LabelWidth(typeLabel), refreshW = ButtonWidth(refresh);
        int mw = E(Ui.Chinese ? 99 : 136), tw = E(Ui.Chinese ? 116 : 148), fw = E(84);
        int automaticW = Measure(Text(automatic)) + E(24);
        int available = width - labels - refreshW - automaticW - 9 * gap, shrink = Math.Max(0, E(200) + mw + tw + fw - available);
        mw -= shrink / 3; tw -= shrink / 3; fw -= shrink - 2 * (shrink / 3);
        Place(searchLabel, LabelWidth(searchLabel), line); Place(search, available - mw - tw - fw, line); Place(matchLabel, LabelWidth(matchLabel), line);
        Place(match, mw, E(156)); Place(textLabel, LabelWidth(textLabel), line); Place(textMode, tw, E(180)); Place(typeLabel, LabelWidth(typeLabel), line); Place(typeMode, fw, E(236)); Place(automatic, automaticW, line); Place(refresh, refreshW, line);
        SendMessageW(match, 0x160, E(148), 0); SendMessageW(textMode, 0x160, E(180), 0);
        int navY = pad + line + gap, left = pad + E(170) + gap, listTop = navY + line + gap;
        bool str = EditorType == "String", isBool = EditorType == "Boolean", ints = EditorType == "Integer";
        int editH = E(str ? 66 : 26), resultY = client.Bottom - pad - line, editY = resultY - gap - editH, detailY = editY - E(22) - gap;
        int compareY = detailY - gap - line, panelY = compareY - E(126);
        Move(categories, pad, navY, E(170), panelY - gap - navY); Move(list, left, listTop, client.Right - pad - left, detailY - gap - listTop);
        Move(snapshotRule, pad, panelY, E(170), E(2)); Move(snapshotTitle, pad, panelY + E(6), E(170), E(20));
        Move(snapshotState, pad, panelY + E(26), E(170), E(20)); Move(recordSnapshot, pad, panelY + E(50), E(170), line);
        Move(withinResults, pad, panelY + E(80), E(170), line); Move(compareLabel, pad, panelY + E(106), E(170), E(20));
        Move(compare, pad, compareY, E(170), E(180));
        int backW = ButtonWidth(back), right = client.Right - pad; Move(back, left, navY, backW, line);
        int rangeW = Math.Max(E(95), Measure(Text(range)) + E(8)); Move(range, right - rangeW, navY, rangeW, line);
        bool toggle = slice?.CanGrid == true && browser.Parent is not null; int toggleW = toggle ? E(160) + gap : 0;
        Shown(gridButton, toggle); Shown(listButton, toggle);
        if (toggle) { Move(gridButton, right - rangeW - toggleW, navY, E(80), line); Move(listButton, right - rangeW - toggleW + E(80), navY, E(80), line); }
        int crumbX = left + backW + gap, crumbW = Math.Min(Math.Max(0, right - rangeW - toggleW - crumbX), Measure(Text(breadcrumb), editorBold) + E(5));
        Move(breadcrumb, crumbX, navY, crumbW, line); crumbX += crumbW;
        for (int i = 0; i < navigation.Depth - 1 && i < parentLinks.Count; i++)
        {
            int w = Math.Min(Math.Max(0, right - rangeW - toggleW - crumbX), Measure(Text(parentLinks[i])) + E(4));
            Move(parentLinks[i], crumbX, navY, w, line); crumbX += w;
        }
        Move(pathTail, crumbX, navY, right - rangeW - toggleW - crumbX, line);
        int changedW = string.IsNullOrEmpty(Text(gameValue)) ? 0 : Math.Min(width / 3, Measure(Text(gameValue)) + gap);
        Move(detail, pad, detailY, width - changedW, E(22)); Move(gameValue, right - changedW, detailY, changedW, E(22));
        y = editY; x = pad;
        Place(editLabel, LabelWidth(editLabel), line);
        int actionsW = ButtonWidth(apply) + ButtonWidth(batchButton) + ButtonWidth(hold) + ButtonWidth(copy) + 3 * gap;
        int extra = str ? Math.Max(ButtonWidth(original), ButtonWidth(translation)) + gap : ints ? 4 * (E(44) + gap) : 0;
        int inputW = Math.Max(E(75), right - x - actionsW - extra - 2 * gap); if (!str) inputW = Math.Min(E(220), inputW);
        Shown(number, !str && !isBool); Shown(boolean, isBool); Shown(multiline, str);
        Place(str ? multiline : isBool ? boolean : number, inputW, str ? editH : E(285));
        for (int i = 0; i < steps.Length; i++) { Shown(steps[i], ints); if (ints) Place(steps[i], E(44), line); }
        for (int i = 0; i < 3; i++) { var h = i == 0 ? recentValues : i == 1 ? original : translation; Shown(h, str); if (str) Move(h, x, y + i * E(22), extra - gap, E(22)); }
        x = right - actionsW; if (str) y += (editH - line) / 2;
        Place(apply, ButtonWidth(apply), line); Place(batchButton, ButtonWidth(batchButton), line); Place(hold, ButtonWidth(hold), line); Place(copy, ButtonWidth(copy), line);
        int historyX = right - ButtonWidth(undoButton) - gap - ButtonWidth(redoButton); Move(status, pad, resultY, historyX - gap - pad, line);
        x = historyX; y = resultY; Place(undoButton, ButtonWidth(undoButton), line); Place(redoButton, ButtonWidth(redoButton), line);
    }
    private static void Shown(nint h, bool show) => ShowWindow(h, show ? 8 : 0); // SW_SHOWNA

    private nint? EditorMessage(uint msg, nuint w, nint l)
    {
        switch (msg)
        {
            case Size: layoutDirty = true; LayoutEditor(); return 0;
            case Command: if (!filling && !editorInitializing) EditorCommand(l, (int)(w >> 16)); return 0;
            case WmNotify: return ListNotify(l);
            case WmMeasureItem: if (((MeasureItem*)l)->Id == 210) { ((MeasureItem*)l)->Height = (uint)E(((MeasureItem*)l)->Item == 8 ? 10 : 28); return 1; } break;
            case WmDrawItem: if (((DrawItem*)l)->Id == 210) { DrawCategory((DrawItem*)l); return 1; } break;
            case 0x24: ((MinMax*)l)->MinTrack = new Pair { A = E(760), B = E(480) }; return 0;
            case 0x2e0:
                editorDpi = (int)(w & 0xffff); EditorFonts(); columnKey = null; var r = *(Rect*)l;
                SetWindowPos(editor, 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x14); TranslateEditor(); RefreshQuery(); return 0;
            case 0x18: if (w == 0) _ = commands.HideBrowser(); break; // WM_SHOWWINDOW
            case 2: foreach (var h in new[] { editorFont, editorBold, editorSmall }) if (h != 0) DeleteObject(h); break;
            case WmContextMenu:
                if (l != -1 && (nint)w == SendMessageW(list, LvHeader, 0, 0)) { HeaderMenu(l); return 0; }
                if ((nint)w == list) { ContextMenu(l); return 0; } break;
            case 0x20b: if (w >> 16 == 1) { Back(); return 1; } break;
            case BrowserUpdate: if (IsWindowVisible(editor)) RefreshEditor(); return 0;
            case 0x138: // WM_CTLCOLORSTATIC
                if (l == snapshotRule && UiTheme.IsDark) return Win32Theme.BrushBorder;
                if (l == status || l == gameValue || l == snapshotState)
                {
                    uint color = l == snapshotState ? Win32Theme.MutedText : l == gameValue ? Win32Theme.Warning : noticeColor;
                    return Win32Theme.StaticColor((nint)w, color);
                }
                break;
        }
        return null;
    }

    private void EditorTick(bool languageChanged)
    {
        if (editor == 0 || editorInitializing) return;
        CheckEditorSession();
        BatchTick(languageChanged);
        if (languageChanged) { TranslateEditor(); resultText = null; RefreshQuery(); }
        if (IsWindowVisible(editor)) RefreshEditor();
    }
    private void CheckEditorSession()
    {
        var currentSession = commands.SessionGeneration;
        if (editorSession == currentSession) return;
        CloseBatch(false);
        browsing = null; requested = null; recording = null; editing = null; copying = null;
        submittedDraft = -1; resultText = null; editorOptions = []; pendingTextOptions = null;
        navigation.Clear(); cache.Clear(); slice = null; restore = null; columnKey = null;
        filling = true;
        SendMessageW(list, LvCount, 0, 0); SendMessageW(withinResults, 0xf1, 0, 0);
        SetWindowTextW(multiline, ""); SendMessageW(boolean, ComboSelect, -1, 0);
        Items(number, [], -1); displayedOptions = [];
        foreach (var h in parentLinks) Shown(h, false);
        Caption(pathTail, ""); Caption(breadcrumb, Ui[UiText.VarAllRoots]); Caption(range, "");
        foreach (var h in new[] { compare, back, undoButton, redoButton }) EnableWindow(h, false);
        SnapshotCaption(null); TextOptions(false); filling = false;
        editorSession = currentSession;
        Navigate(new()); restore = null; // Do not auto-select the first row in a different game session.
        layoutDirty = true; LayoutEditor(); UpdateNotice(); InvalidateRect(categories, 0, false);
    }
    private BrowserSelection? Selection() => slice is not { MissingParent: false } s ? null : new(s.Rows, chosen, (int)SendMessageW(list, LvNext, -1, 1), gridColumn);
    private int Horizontal() { var info = new ScrollInfo { Size = (uint)sizeof(ScrollInfo), Mask = 4 }; GetScrollInfo(list, 0, ref info); return info.Position; }
    private BrowserPosition CapturePosition() => restore ?? new(browser, (int)SendMessageW(list, LvTop, 0, 0), bound?.Row.Address, Column: gridColumn, Selection: Selection(), Horizontal: Horizontal());
    private void RefreshQuery(int delay = 0)
    {
        generation++; rebuild = true; refreshAfter = 0; searchAfter = Environment.TickCount64 + delay;
        if (delay > 0) SetTimer(editor, 2, (uint)delay, 0);
        else PostMessageW(editor, BrowserUpdate, 0, 0);
    }
    private void Navigate(BrowserQuery q, BrowserPosition? position = null, int delay = 0)
    {
        browser = q; gridColumn = position?.Column ?? 0; filling = true; SyncControls(); filling = false;
        if (position is null) { filling = true; SelectIndex(-1); chosen = RowSet.Empty; multi = null; BindEditor(null, false); filling = false; }
        restore = position ?? new(browser); RefreshQuery(delay);
    }
    private void Back() { if (navigation.Back() is { } parent) Navigate(parent.Query, parent); }
    private void BackTo(int level) { if (navigation.BackTo(level) is { } parent) Navigate(parent.Query, parent); }
    private void EnterRow()
    {
        if (bound is not { } item || !item.Row.Expandable && !CanEnterHit(item)) { FocusEditor(); return; }
        navigation.Enter(CapturePosition());
        var q = browser with { Parent = item.Row.Address[..^item.Index.Length], Grid = null };
        Navigate(q, item.Index.Length == 0 ? null : new(q, Top: -1, Address: item.Row.Address));
    }
    private bool CanEnterHit(BrowserItem item) => browser.Parent is null && item.Index.Length != 0 && (browser.Search.Length != 0 || browser.Compare != VarCompare.All) && !item.Missing;
    private void FocusEditor() { if (bound is { Row.Writable: true } && !snapshotMode) SetFocus(ActiveInput()); }
    private nint ActiveInput() => EditorType switch { "String" => multiline, "Boolean" => boolean, _ => number };
    private void RefreshEditor()
    {
        CheckEditorSession();
        long now = Environment.TickCount64;
        if (recording is { IsCompleted: true } recorded)
        {
            recording = null;
            if (recorded.IsFaulted) { resultSuccess = false; resultText = recorded.Exception!.GetBaseException().Message; UpdateNotice(); }
            else if (!recorded.IsCanceled) { resultText = null; RefreshQuery(); }
        }
        if (copying is { IsCompleted: true } copied) { copying = null; if (copied.IsCompletedSuccessfully) CopyInspectorText(copied.Result); }
        if (pendingTextOptions is bool available) TextOptions(available);
        if (commands.VariableRevision != displayedRevision) { displayedRevision = commands.VariableRevision; generation++; refreshAfter = 0; }
        if (editing is { IsCompleted: true } edit)
        {
            editing = null;
            if (!edit.IsCanceled)
            {
                var reply = edit.IsFaulted ? new(false, edit.Exception!.GetBaseException().Message) : edit.Result;
                string message = reply.Text.ReplaceLineEndings(" · ");
                if (reply.Success && Ui.Chinese && bound is { } b && message.StartsWith(b.Row.Address + ": ", StringComparison.Ordinal)) message = b.Row.Address + "：" + message[(b.Row.Address.Length + 2)..];
                resultSuccess = reply.Success; resultText = $"{(reply.Success ? "✓" : "✗")} {DateTime.Now:HH:mm:ss}  {message}";
                if (reply.Success && submittedDraft == draftRevision) { dirty = false; draftTarget = null; } UpdateNotice();
            }
            refreshAfter = 0;
        }
        if (browsing is { IsCompleted: true } done)
        {
            browsing = null;
            if (requestedGeneration == generation && !done.IsCanceled)
            {
                if (done.IsFaulted)
                {
                    resultSuccess = false; resultText = $"✗ {DateTime.Now:HH:mm:ss}  {done.Exception!.GetBaseException().Message}"; UpdateNotice();
                }
                else Display(done.Result, requested!);
            }
        }
        // An off-screen or occluded owner-data control need not send a cache hint when its
        // scroll position moves. Inspecting the viewport is local; fetch only if data is absent.
        if (!autoRefresh && browsing is null && restore is null && slice is { Total: > 0 } view)
        {
            int first = (int)SendMessageW(list, LvTop, 0, 0);
            int last = Math.Min(view.Total - 1, first + (int)SendMessageW(list, LvPage, 0, 0));
            if (!cache.ContainsKey(first) || !cache.ContainsKey(last)) refreshAfter = 0;
        }
        if (browsing is not null || now < refreshAfter || now < searchAfter || !autoRefresh && refreshAfter != 0) return;
        KillTimer(editor, 2);
        int top = restore?.Top ?? Math.Max(0, (int)SendMessageW(list, LvTop, 0, 0));
        requested = new(browser, top, Math.Max(4, (int)SendMessageW(list, LvPage, 0, 0) + 2), rebuild,
            restore?.Address ?? bound?.Row.Address, Selection: restore is null ? Selection() : restore.Selection);
        requestedGeneration = generation; browsing = commands.Browse(requested, editorSession); rebuild = false; refreshAfter = now + 350;
    }
    private void Display(BrowserSlice data, BrowserRequest req)
    {
        filling = true;
        var old = slice;
        int previousTop = (int)SendMessageW(list, LvTop, 0, 0), previousX = Horizontal();
        if (data.MissingParent && restore is null) restore = CapturePosition();
        slice = data;
        // Only the game thread knows the destination schema (e.g. translated fields on this table).
        // It returns the effective query with an unavailable sort column reset to the default.
        if (browser.Compare != data.Rows.Query.Compare) SendMessageW(compare, ComboSelect, (int)data.Rows.Query.Compare, 0);
        browser = data.Rows.Query;
        if (old?.Version != data.Version || cache.Count > Math.Max(128, data.Lines.Length * 6))
            foreach (int i in cache.Keys.Where(i => i < data.Offset || i >= data.Offset + data.Lines.Length).ToArray()) cache.Remove(i);
        TextOptions(data.HasTranslations);
        if (!data.MissingParent) EnsureColumns(data);
        if (old?.CanGrid != data.CanGrid) layoutDirty = true;
        if (old?.Total != data.Total) SendMessageW(list, LvCount, data.Total, 3);
        long now = Environment.TickCount64;
        for (int n = 0; n < data.Lines.Length; n++)
        {
            int i = data.Offset + n; var line = data.Lines[n];
            cache.TryGetValue(i, out var prev); cache[i] = line;
            if (prev is null || old is null || old.Rows.Query.Parent != data.Rows.Query.Parent || old.Grid != data.Grid || old.HasTranslations != data.HasTranslations)
                SendMessageW(list, Lv + 21, i, i);
            else RedrawChanges(i, prev, line, old, data, now);
        }
        paintedAt = now;
        if (data.MissingParent)
        {
            chosen = RowSet.Empty; Caption(detail, ""); Caption(gameValue, "", true);
            if (!dirty && old?.MissingParent != true)
            { if (ActiveInput() == boolean) SendMessageW(boolean, ComboSelect, -1, 0); else SetWindowTextW(ActiveInput(), ""); }
            foreach (var h in new[] { apply, hold, batchButton, copy }) EnableWindow(h, false);
            foreach (var h in steps) EnableWindow(h, false);
        }
        else
        {
            var mapped = data.Mapped;
            if (mapped is null && restore is not null)
            {
                int index = req.Locate is null && data.Total > 0 ? Math.Clamp(restore.Top, 0, data.Total - 1) : data.Located;
                if (data.Grid && data.Selection is { } cell && cell.Index.Trim('[', ']').Split(',') is [_, var c] && int.TryParse(c, CultureInfo.InvariantCulture, out int col)) gridColumn = col;
                else if (data.Grid && cache.TryGetValue(index, out var row) && row.Cells.ElementAtOrDefault(gridColumn) is null) gridColumn = Math.Max(0, Array.FindIndex(row.Cells, v => v is not null));
                mapped = new(data.Rows, RowSet.One(index), index, gridColumn);
            }
            if (mapped is not null) { RestoreSelection(mapped, old?.Total != data.Total); gridColumn = mapped.Column; }
            if (restore is { } pos)
            {
                SetTop(pos.Top < 0 ? Math.Max(0, SelectedIndex()) : pos.Top);
                int delta = pos.Horizontal - Horizontal(); if (delta != 0) SendMessageW(list, LvScroll, delta, 0);
                restore = null;
            }
            else if (old?.Version != data.Version)
            {
                if ((int)SendMessageW(list, LvTop, 0, 0) != previousTop) SetTop(previousTop);
                int delta = previousX - Horizontal(); if (delta != 0) SendMessageW(list, LvScroll, delta, 0);
            }
            var selected = data.Selection ?? ItemAt(SelectedIndex()); bool same = SameTarget(bound, selected);
            bool wasMulti = multi is not null; string? oldType = EditorType; multi = data.Summary;
            if (wasMulti != (multi is not null) || oldType != EditorType) layoutDirty = true;
            if (multi is not null) editorOptions = [];
            else if (selected is not null && selected.Row.Address == data.Selection?.Row.Address) editorOptions = data.Options;
            else if (!same) editorOptions = selected is null ? [] : [selected.Row.Value];
            BindEditor(selected, multi is not null && wasMulti || same);
        }
        string crumb = browser.Category == VarCategory.All ? Ui[UiText.VarAllRoots] : VariableLabels.Category(Ui, browser.Category);
        int level = 0;
        foreach (var ancestor in navigation.Ancestors.Skip(1))
        {
            if (level == parentLinks.Count) { var link = C(500 + level, "STATIC", 0x4300); SendMessageW(link, SetFont, editorFont, 0); parentLinks.Add(link); }
            var h = parentLinks[level++]; Caption(h, " ›  " + ancestor.Query.Parent, true); Shown(h, true);
        }
        for (; level < parentLinks.Count; level++) Shown(parentLinks[level], false);
        Caption(breadcrumb, crumb, true);
        if (!data.MissingParent || old?.Rows.Query.Parent != browser.Parent) Caption(pathTail, data.MissingParent ? " ›  " + browser.Parent : data.Parent is { } p ? " ›  " + p.Name + "   " + p.Type : "");
        Caption(range, Ui.Format(UiText.VarCount, data.Total.ToString("N0", CultureInfo.InvariantCulture)), true);
        EnableWindow(back, navigation.Depth > 0); SendMessageW(gridButton, 0xf1, data.Grid ? 1 : 0, 0); SendMessageW(listButton, 0xf1, data.Grid ? 0 : 1, 0);
        EnableWindow(undoButton, data.CanUndo); EnableWindow(redoButton, data.CanRedo);
        if (old is null || old.Snapshot != data.Snapshot) { SnapshotCaption(data.Snapshot); EnableWindow(compare, data.Snapshot is not null); }
        filling = false; LayoutEditor(); if (old is null || old.Rows.Query.Filtered != browser.Filtered || !old.Counts.AsSpan().SequenceEqual(data.Counts)) InvalidateRect(categories, 0, false); UpdateNotice();
        if (!cache.ContainsKey((int)SendMessageW(list, LvTop, 0, 0)) && data.Total != 0) refreshAfter = 0;
    }
    private static bool SameTarget(BrowserItem? a, BrowserItem? b) => a is not null && b is not null && a.Row.Address.Equals(b.Row.Address, StringComparison.OrdinalIgnoreCase);
    private uint noticeColor;
    private void UpdateNotice()
    {
        string? notice = slice is { IndexProgress: < 100 } s ? Ui.Format(UiText.VarIndexing, s.IndexProgress) : slice?.IndexError is { } error ? Ui.Format(UiText.VarIndexFailed, error) :
            slice?.Limited == true ? Ui[UiText.VarScanLimit] : browser.Category == VarCategory.Recent && slice?.RecentLimited == true ? Ui[UiText.VarRecentLimit] : null;
        noticeColor = slice?.MissingParent == true ? Win32Theme.MutedText : resultText is null || notice is not null ? Win32Theme.Text : resultSuccess ? Win32Theme.Success : Win32Theme.Error;
        Caption(status, slice?.MissingParent == true ? Ui.Format(UiText.VarUnavailable, browser.Parent!) : string.Join("   ·   ", new[] { resultText, slice?.Snapshot?.Limited == true ? Ui[UiText.VarSnapshotLimit] : null, notice }.OfType<string>()));
    }
}
