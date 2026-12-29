using System.Globalization;
using System.Runtime.InteropServices;
using LiveMaker.Player.Control;
using LiveMaker.Player.Diagnostics;

namespace LiveMaker.Player.Shell;

internal sealed unsafe partial class Win32DebugWindows
{
    internal sealed class AgentControlDialog : ToolDialog
    {
        private const int StatusId = 300, PauseId = 301, ReadOnlyId = 302, CliGroupId = 303, CliEnableId = 304, CliCommandId = 305,
            CliCopyId = 306, McpGroupId = 307, McpEnableId = 308, HttpEnableId = 309, PortLabelId = 310, PortId = 311, ApplyId = 312,
            HttpStatusId = 313, AddressId = 314, StdioId = 315, HttpCopyId = 316, LogTitleId = 317, ClearId = 318, ListId = 319,
            FeedbackId = 320, CloseId = 321;
        private readonly AgentControlHost host;
        private nint status, pause, readOnly, cliGroup, cliEnable, cliCommand, cliCopy, mcpGroup, mcpEnable, httpEnable, portLabel, apply,
            httpStatus, address, stdio, httpCopy, logTitle, clear, list, feedback, close, portEdit;
        private bool updating, columnsCreated, feedbackError;
        private string? displayedLanguage;
        private int displayedRequestCount = -1;
        private long displayedAuditSequence = -1;
        private IReadOnlyList<AgentRequestLog> displayedRequests = [];

        internal AgentControlDialog(DebugCommandQueue commands, PlayerLog log, nint anchor, AgentControlHost host, bool activate)
            : base(commands, log, anchor, activate, "AgentControl", 640, 520, resizable: true, minimumWidth: 580, minimumHeight: 440)
        {
            this.host = host; Start(wait: true);
        }

        internal void Show() => PostMessageW(hwnd, Open, 0, 0);

        protected override void CreateControls()
        {
            var controls = new CControls { Size = sizeof(CControls), Classes = 8 }; InitCommonControlsEx(ref controls);
            status = ChildWindow("STATIC", StatusId, 0x200 | 0x4000); pause = ChildWindow("BUTTON", PauseId, TabStop);
            readOnly = ChildWindow("BUTTON", ReadOnlyId, TabStop | 3);
            cliGroup = ChildWindow("BUTTON", CliGroupId, 0x00000007); cliEnable = ChildWindow("BUTTON", CliEnableId, TabStop | 3);
            cliCommand = ChildWindow("EDIT", CliCommandId, TabStop | 0x80 | 0x800, 0x200); cliCopy = ChildWindow("BUTTON", CliCopyId, TabStop);
            mcpGroup = ChildWindow("BUTTON", McpGroupId, 0x00000007); mcpEnable = ChildWindow("BUTTON", McpEnableId, TabStop | 3);
            httpEnable = ChildWindow("BUTTON", HttpEnableId, TabStop | 3); portLabel = ChildWindow("STATIC", PortLabelId, 0x200 | 0x4000);
            portEdit = ChildWindow("EDIT", PortId, TabStop | 0x80 | 2, 0x200); apply = ChildWindow("BUTTON", ApplyId, TabStop);
            httpStatus = ChildWindow("STATIC", HttpStatusId, 0x200 | 0x4000); address = ChildWindow("EDIT", AddressId, TabStop | 0x80 | 0x800, 0x200);
            stdio = ChildWindow("BUTTON", StdioId, TabStop); httpCopy = ChildWindow("BUTTON", HttpCopyId, TabStop);
            logTitle = ChildWindow("STATIC", LogTitleId, 0x200); clear = ChildWindow("BUTTON", ClearId, TabStop);
            list = ChildWindow("SysListView32", ListId, 0x50000001 | 0x0001, 0x200); feedback = ChildWindow("STATIC", FeedbackId, 0x200 | 0x4000);
            close = ChildWindow("BUTTON", CloseId, TabStop);
            SetWindowTheme(list, "Explorer", null); SendMessageW(list, 0x1036, 0x00010020, 0x00010020); // full row select + double buffer
            AddColumns(); Translate();
        }

        protected override bool PreTranslate(ref Message msg)
        {
            if (msg.Id is not (KeyDown or 0x104)) return false;
            if (msg.W is 9 or 13 or 27 or >= 0x25 and <= 0x28 && Composing(msg.Window)) { DispatchNormally(ref msg); return true; }
            if (msg.W == 27) { Hide(); return true; }
            if (msg.W == 13 && msg.Window == portEdit) { ApplyPort(); return true; }
            if (msg.W == 'C' && (GetKeyState(17) < 0) && msg.Window == list) { CopySelection(); return true; }
            return false;
        }

        protected override nint? MessageForWindow(uint msg, nuint w, nint l)
        {
            switch (msg)
            {
                case Open: Layout(); EnsureOnScreen(); ShowWindow(hwnd, activate ? 5 : 4); if (activate) { SetForegroundWindow(hwnd); SetFocus(hwnd); } SetTimer(hwnd, 1, 500, 0); Refresh(force: true); return 0;
                case Close: Hide(); return 0;
                case Timer: Refresh(); return 0;
                case Size: Layout(); return 0;
                case Command when !updating: CommandFor((int)(w & 0xffff), (int)(w >> 16)); return 0;
                case 0x138 when l is var control && control != 0 && (control == status || control == httpStatus || control == feedback):
                    SetAgentStaticColor((nint)w, control); return GetSysColorBrush(15);
                case 0x4e when (int)(w & 0xffff) == ListId: return CustomDraw(l);
                case 0x7b when (nint)w == list: ContextMenu(l); return 0;
            }
            return null;
        }

        private void CommandFor(int id, int notification)
        {
            if (notification != 0) return;
            switch (id)
            {
                case PauseId: host.TogglePaused(); break;
                case ReadOnlyId: host.SetReadOnly(Check(readOnly)); break;
                case CliEnableId: host.SetCli(Check(cliEnable)); break;
                case CliCopyId: Copy(Text(cliCommand)); break;
                case McpEnableId: try { host.SetMcp(Check(mcpEnable)); } catch (Exception e) { Feedback(LocalizedAgentError(e), true); } break;
                case HttpEnableId: try { host.SetHttp(Check(httpEnable), ParsePort()); } catch (Exception e) { Feedback(LocalizedAgentError(e), true); } break;
                case ApplyId: ApplyPort(); break;
                case StdioId: Copy(StdioConfiguration()); break;
                case HttpCopyId: Copy(HttpConfiguration()); break;
                case ClearId: host.ClearAudit(); break;
                case CloseId: Hide(); break;
            }
            Refresh(force: true);
        }

        private void Refresh(bool force = false)
        {
            var snapshot = host.Snapshot();
            if (force || displayedLanguage != Ui.Code) Translate();
            string statusText = snapshot.Paused ? "○ " + Ui.Format(UiText.AgentPaused, snapshot.Pid) :
                !snapshot.CliEnabled && !snapshot.McpEnabled ? "○ " + Ui.Format(UiText.AgentStopped, snapshot.Pid) :
                snapshot.CliEnabled && snapshot.McpEnabled ? "● " + Ui.Format(UiText.AgentRunningBoth, snapshot.Pid) :
                snapshot.CliEnabled ? "● " + Ui.Format(UiText.AgentRunningCli, snapshot.Pid) :
                "● " + Ui.Format(UiText.AgentRunningMcp, snapshot.Pid);
            SetTextIfChanged(status, statusText);
            SetTextIfChanged(pause, snapshot.Paused ? Ui[UiText.AgentResumeBtn] : Ui[UiText.AgentPauseBtn]);
            updating = true;
            try
            {
                SetCheck(cliEnable, snapshot.CliEnabled); SetCheck(mcpEnable, snapshot.McpEnabled); SetCheck(httpEnable, snapshot.HttpEnabled); SetCheck(readOnly, snapshot.ReadOnly);
                SetTextIfChanged(cliCommand, snapshot.CliEnabled ? $"lmplayer ctl status --pid {snapshot.Pid}" : Ui[UiText.AgentHttpOff]);
                if (GetFocus() != portEdit) SetTextIfChanged(portEdit, snapshot.HttpPort.ToString(CultureInfo.InvariantCulture));
                SetTextIfChanged(httpStatus, snapshot.HttpEnabled ? Ui[UiText.AgentHttpListening] : Ui[UiText.AgentHttpOff]);
                string addressText = !snapshot.McpEnabled ? Ui[UiText.AgentHttpOff] : snapshot.HttpEnabled ? snapshot.HttpUrl ?? "" : $"lmplayer mcp --pid {snapshot.Pid}";
                SetTextIfChanged(address, addressText);
                EnableWindow(httpEnable, snapshot.McpEnabled); EnableWindow(apply, snapshot.McpEnabled); EnableWindow(portEdit, snapshot.McpEnabled); EnableWindow(stdio, snapshot.McpEnabled);
                EnableWindow(httpCopy, snapshot.McpEnabled && snapshot.HttpEnabled); EnableWindow(cliCopy, snapshot.CliEnabled);
                SetTextIfChanged(logTitle, Ui.Format(UiText.AgentLogTitle, snapshot.Requests.Count));
            }
            finally { updating = false; }
            if (force || displayedRequestCount != snapshot.Requests.Count || displayedAuditSequence != snapshot.AuditSequence)
            { displayedRequestCount = snapshot.Requests.Count; displayedAuditSequence = snapshot.AuditSequence; FillRows(snapshot.Requests); }
        }

        private void Translate()
        {
            displayedLanguage = Ui.Code; SetWindowTextW(hwnd, Ui[UiText.AgentTitle]); SetWindowTextW(pause, host.Snapshot().Paused ? Ui[UiText.AgentResumeBtn] : Ui[UiText.AgentPauseBtn]);
            SetWindowTextW(readOnly, Ui[UiText.AgentReadOnly]); SetWindowTextW(cliGroup, Ui[UiText.AgentCliGroup]); SetWindowTextW(cliEnable, Ui[UiText.AgentCliEnable]); SetWindowTextW(cliCopy, Ui[UiText.AgentCopyCmd]);
            SetWindowTextW(mcpGroup, Ui[UiText.AgentMcpGroup]); SetWindowTextW(mcpEnable, Ui[UiText.AgentMcpEnable]); SetWindowTextW(httpEnable, Ui[UiText.AgentHttpEnable]); SetWindowTextW(portLabel, Ui[UiText.AgentHttpPort]); SetWindowTextW(apply, Ui[UiText.AgentHttpApply]);
            SetWindowTextW(stdio, Ui[UiText.AgentCopyStdio]); SetWindowTextW(httpCopy, Ui[UiText.AgentCopyHttp]); SetWindowTextW(clear, Ui[UiText.AgentLogClear]); SetWindowTextW(close, Ui[UiText.SnapClose]);
            feedbackError = false; SetWindowTextW(feedback, ""); AddColumns(); Layout();
        }

        private void FillRows(IReadOnlyList<AgentRequestLog> requests)
        {
            IReadOnlyList<AgentRequestLog> rows = requests.Reverse().ToArray();
            int selected = (int)SendMessageW(list, 0x100c, -1, 2), top = (int)SendMessageW(list, 0x1027, 0, 0);
            AgentRequestLog? selectedRequest = selected >= 0 && selected < displayedRequests.Count ? displayedRequests[selected] : null;
            int newSelection = -1;
            if (selectedRequest is not null)
                for (int i = 0; i < rows.Count; i++)
                    if (ReferenceEquals(rows[i], selectedRequest) || rows[i] == selectedRequest) { newSelection = i; break; }
            SendMessageW(list, SetRedraw, 0, 0);
            try
            {
                SendMessageW(list, 0x1009, 0, 0);
                foreach (var item in rows)
                {
                    string[] columns = [item.Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture), item.Source, item.Action, item.DurationMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms", ResultLabel(item.Result)];
                    InsertRow(columns);
                }
            }
            finally { SendMessageW(list, SetRedraw, 1, 0); }
            displayedRequests = rows;
            int count = (int)SendMessageW(list, 0x1004, 0, 0);
            if (count > 0 && top >= 0) SendMessageW(list, 0x1013, Math.Min(top, count - 1), 0);
            if (newSelection >= 0 && newSelection < count)
            {
                var item = new ListViewItem { Mask = 8, Item = newSelection, State = 3, StateMask = 3 };
                SendMessageW(list, 0x102b, newSelection, (nint)(&item));
            }
            InvalidateRect(list, 0, true);
        }

        private string ResultLabel(string result) => result switch
        {
            "成功" or "OK" or "ok" => Ui[UiText.AgentResultOk], "只读拒绝" or "Blocked (read-only)" or "read_only" => Ui[UiText.AgentResultDenied],
            "暂停拒绝" or "Blocked (paused)" or "paused" => Ui[UiText.AgentResultPaused],
            "timeout" => Ui[UiText.AgentResultTimeout],
            "invalid_params" => Ui[UiText.AgentResultInvalid],
            "not_found" => Ui[UiText.AgentResultNotFound],
            var failed when failed.StartsWith("failed:", StringComparison.OrdinalIgnoreCase) => Ui[UiText.AgentResultFailed] + failed[7..],
            _ => result
        };

        private void AddColumns()
        {
            if (list == 0) return;
            string[] headers = [Ui[UiText.AgentColTime], Ui[UiText.AgentColSource], Ui[UiText.AgentColAction], Ui[UiText.AgentColDuration], Ui[UiText.AgentColResult]];
            for (int i = 0; i < headers.Length; i++)
            {
                var column = new ListViewColumn { Mask = 7, Fmt = i == 3 ? 1 : 0, Width = S(80), Text = Marshal.StringToCoTaskMemUni(headers[i]) };
                try { SendMessageW(list, columnsCreated ? 0x1060u : 0x1061u, (nint)i, (nint)(&column)); }
                finally { Marshal.FreeCoTaskMem(column.Text); }
            }
            columnsCreated = true; SizeColumns();
        }

        private void SizeColumns()
        {
            if (list == 0 || !columnsCreated || !GetClientRect(list, out var client)) return;
            int time = S(72), source = S(88), duration = S(76), result = S(120);
            int action = Math.Max(S(160), client.Right - time - source - duration - result);
            int[] widths = [time, source, action, duration, result];
            for (int i = 0; i < widths.Length; i++)
            {
                var column = new ListViewColumn { Mask = 2, Width = widths[i] };
                SendMessageW(list, 0x1060, i, (nint)(&column));
            }
        }

        private void InsertRow(string[] values)
        {
            nint firstText = Marshal.StringToCoTaskMemUni(values[0]);
            var item = new ListViewItem { Mask = 1, Item = int.MaxValue, SubItem = 0, Text = firstText };
            try
            {
                SendMessageW(list, 0x104D, 0, (nint)(&item));
                int row = Math.Max(0, (int)SendMessageW(list, 0x1004, 0, 0) - 1);
                for (int i = 1; i < values.Length; i++)
                {
                    nint text = Marshal.StringToCoTaskMemUni(values[i]); item.Item = row; item.SubItem = i; item.Text = text;
                    try { SendMessageW(list, 0x1074, row, (nint)(&item)); } finally { Marshal.FreeCoTaskMem(text); }
                }
            }
            finally { Marshal.FreeCoTaskMem(firstText); }
        }

        private void ApplyPort()
        {
            try
            {
                int selected = ParsePort(); bool enabled = Check(httpEnable); host.SetHttp(enabled, selected);
                var actual = host.Snapshot();
                Feedback(enabled ? Ui.Format(UiText.AgentHttpApplied, actual.HttpUrl ?? actual.HttpPort.ToString(CultureInfo.InvariantCulture)) :
                    Ui.Format(UiText.AgentPortSaved, selected), false);
            }
            catch (Exception e) { Feedback(LocalizedAgentError(e), true); }
            Refresh(force: true);
        }
        private int ParsePort() => int.TryParse(Text(portEdit), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value is 0 or >= 1024 and <= 65535 ? value : throw new FormatException(Ui[UiText.AgentPortError]);
        private string StdioConfiguration()
        {
            string command = FindCliPath() ?? "lmplayer";
            return AgentControlJson.StdioConfiguration(command, host.Snapshot().Pid);
        }
        private string HttpConfiguration() => AgentControlJson.HttpConfiguration(host.Snapshot().HttpUrl ?? "", host.Instance.Token);
        private void CopySelection()
        {
            int selected = (int)SendMessageW(list, 0x100C, -1, 2); // LVM_GETNEXTITEM/LVNI_SELECTED
            if (selected < 0) return;
            var request = displayedRequests.ElementAtOrDefault(selected);
            Copy(request is null ? "" : string.Join("\r\n", request.Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture), request.Source, request.Action,
                request.DurationMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms", ResultLabel(request.Result)));
        }
        private void Copy(string text) { if (!OpenClipboard(hwnd)) return; nint memory = 0, locked = 0; try { EmptyClipboard(); memory = GlobalAlloc(0x42, (nuint)((text.Length + 1) * 2)); locked = GlobalLock(memory); Marshal.Copy(text.ToCharArray(), 0, locked, text.Length); Marshal.WriteInt16(locked, text.Length * 2, 0); GlobalUnlock(memory); locked = 0; SetClipboardData(13, memory); memory = 0; Feedback(Ui[UiText.AgentCopied], false); } finally { if (locked != 0) GlobalUnlock(memory); if (memory != 0) GlobalFree(memory); CloseClipboard(); } }
        private void Feedback(string text, bool error) { feedbackError = error; SetWindowTextW(feedback, text); InvalidateRect(feedback, 0, true); }
        private void Hide() { KillTimer(hwnd, 1); ShowWindow(hwnd, 0); }
        private static bool Check(nint control) => SendMessageW(control, 0xf0, 0, 0) != 0;
        private static void SetCheck(nint control, bool value) => SendMessageW(control, 0xf1, value ? 1 : 0, 0);
        private static string Text(nint control) { int length = GetWindowTextLengthW(control); if (length == 0) return ""; char[] chars = new char[length + 1]; fixed (char* p = chars) return new string(p, 0, GetWindowTextW(control, p, chars.Length)); }

        protected override void Layout()
        {
            if (close == 0 || !GetClientRect(hwnd, out var client)) return;
            int width = client.Right, height = client.Bottom, pad = S(10), gap = S(6), right = width - pad, innerLeft = S(20), innerRight = width - S(20);
            void Put(nint control, int x, int y, int controlWidth, int controlHeight = 26) => Move(control, x, y, controlWidth, S(controlHeight));
            int pauseWidth = Math.Max(S(100), ButtonWidth(Text(pause))); int pauseLeft = right - pauseWidth;
            Put(status, pad, S(10), Math.Max(1, pauseLeft - gap - pad)); Put(pause, pauseLeft, S(10), pauseWidth);
            Put(readOnly, pad, S(42), Math.Max(1, width - 2 * pad));

            Put(cliGroup, pad, S(76), Math.Max(1, width - 2 * pad), 88);
            int cliEnableWidth = Math.Min(innerRight - innerLeft, CheckBoxWidth(Text(cliEnable))); Put(cliEnable, innerLeft, S(101), cliEnableWidth);
            int cliCopyWidth = ButtonWidth(Text(cliCopy)), cliCopyLeft = innerRight - cliCopyWidth;
            Put(cliCommand, innerLeft, S(132), Math.Max(1, cliCopyLeft - gap - innerLeft)); Put(cliCopy, cliCopyLeft, S(132), cliCopyWidth);

            Put(mcpGroup, pad, S(174), Math.Max(1, width - 2 * pad), 130);
            int mcpEnableWidth = Math.Min(innerRight - innerLeft, CheckBoxWidth(Text(mcpEnable))); Put(mcpEnable, innerLeft, S(199), mcpEnableWidth);
            int httpEnableWidth = Math.Min(innerRight - innerLeft, CheckBoxWidth(Text(httpEnable)));
            int portLabelWidth = StaticWidth(Text(portLabel)), portEditWidth = S(72), applyWidth = Math.Max(S(64), ButtonWidth(Text(apply)));
            int portLabelLeft = innerLeft + httpEnableWidth + gap * 2, portEditLeft = portLabelLeft + portLabelWidth + gap, applyLeft = portEditLeft + portEditWidth + gap;
            Put(httpEnable, innerLeft, S(231), httpEnableWidth); Put(portLabel, portLabelLeft, S(231), portLabelWidth); Put(portEdit, portEditLeft, S(231), portEditWidth);
            Put(apply, applyLeft, S(231), applyWidth); Put(httpStatus, applyLeft + applyWidth + gap, S(231), Math.Max(1, innerRight - applyLeft - applyWidth - gap));
            int httpCopyWidth = ButtonWidth(Text(httpCopy)), stdioWidth = ButtonWidth(Text(stdio)), httpCopyLeft = innerRight - httpCopyWidth, stdioLeft = httpCopyLeft - gap - stdioWidth;
            Put(address, innerLeft, S(267), Math.Max(1, stdioLeft - gap - innerLeft)); Put(stdio, stdioLeft, S(267), stdioWidth); Put(httpCopy, httpCopyLeft, S(267), httpCopyWidth);

            int clearWidth = ButtonWidth(Text(clear)), clearLeft = right - clearWidth;
            Put(logTitle, pad, S(314), Math.Max(1, clearLeft - gap - pad)); Put(clear, clearLeft, S(310), clearWidth);
            Put(list, pad, S(344), Math.Max(1, width - 2 * pad), Math.Max(1, height - S(46) - S(344))); SizeColumns();
            int closeWidth = ButtonWidth(Text(close)), closeLeft = right - closeWidth, bottomY = height - S(36);
            Put(feedback, pad, bottomY, Math.Max(1, closeLeft - gap - pad)); Put(close, closeLeft, bottomY, closeWidth);
        }

        private int ButtonWidth(string text) => Math.Max(S(80), MeasureText(text) + S(24));
        private int CheckBoxWidth(string text) => MeasureText(text) + S(24);
        private int StaticWidth(string text) => MeasureText(text) + S(4);
        private int MeasureText(string text)
        {
            string plain = text.Replace("&", "", StringComparison.Ordinal); nint dc = GetDC(hwnd); if (dc == 0) return 0; nint old = SelectObject(dc, uiFont);
            try { return GetTextExtentPoint32W(dc, plain, plain.Length, out var size) ? size.A : 0; }
            finally { SelectObject(dc, old); ReleaseDC(hwnd, dc); }
        }

        private void SetTextIfChanged(nint control, string text) { if (Text(control) != text) SetWindowTextW(control, text); }
        private string LocalizedAgentError(Exception error) => error switch
        {
            InvalidOperationException when error.Message == "Enable MCP before enabling HTTP." => Ui[UiText.AgentEnableMcpFirst],
            FormatException when error.Message.StartsWith("Port must be", StringComparison.Ordinal) => Ui[UiText.AgentPortError],
            _ => error.Message
        };

        private void ContextMenu(nint packed)
        {
            nint menu = CreatePopupMenu(); if (menu == 0) return;
            try
            {
                bool hasSelection = (int)SendMessageW(list, 0x100c, -1, 2) >= 0, hasRows = displayedRequests.Count > 0;
                AppendMenuW(menu, hasSelection ? 0u : CDisabled, 1, Ui[UiText.AgentCopyDetails]);
                AppendMenuW(menu, CSeparator, 0, null);
                AppendMenuW(menu, hasRows ? 0u : CDisabled, 2, Ui[UiText.AgentLogClear]);
                int x = (short)(long)packed, y = (short)((long)packed >> 16);
                if ((long)packed == -1) { GetWindowRect(list, out var rect); x = rect.Left + S(12); y = rect.Top + S(12); }
                int picked = TrackPopupMenuEx(menu, 0x102, x, y, hwnd, 0);
                if (picked == 1 && hasSelection) CopySelection(); else if (picked == 2 && hasRows) { host.ClearAudit(); Refresh(force: true); }
            }
            finally { DestroyMenu(menu); }
        }

        private nint CustomDraw(nint pointer)
        {
            if (pointer == 0) return 0;
            var draw = Marshal.PtrToStructure<AgentCustomDraw>(pointer);
            if (draw.Header.Code != -12) return 0;
            if (draw.Stage == 1) return 0x10; // CDRF_NOTIFYPOSTPAINT
            if (draw.Stage != 2 || displayedRequests.Count != 0) return 0;
            GetClientRect(list, out var client); int headerHeight = 0; nint header = SendMessageW(list, 0x101f, 0, 0);
            if (header != 0 && GetClientRect(header, out var headerRect)) headerHeight = headerRect.Bottom;
            var rect = new DrawRect { Left = 0, Top = headerHeight, Right = client.Right, Bottom = client.Bottom };
            nint oldFont = uiFont == 0 ? 0 : SelectObject(draw.Hdc, uiFont);
            try
            {
                SetTextColor(draw.Hdc, (int)GetSysColor(17)); SetBkMode(draw.Hdc, 1);
                DrawTextW(draw.Hdc, Ui[UiText.AgentEmptyLog], -1, ref rect, 0x25); // centered, vertically centered, single line
                return 0;
            }
            finally { if (oldFont != 0) SelectObject(draw.Hdc, oldFont); }
        }

        protected override void Closed() => KillTimer(hwnd, 1);
        private void SetAgentStaticColor(nint dc, nint control)
        {
            int color = control == status ? (host.Snapshot().Paused || !host.Snapshot().CliEnabled && !host.Snapshot().McpEnabled ? (int)GetSysColor(17) : Rgb(16, 124, 16)) :
                control == httpStatus ? (host.Snapshot().HttpEnabled ? Rgb(16, 124, 16) : (int)GetSysColor(17)) : feedbackError ? Rgb(196, 43, 28) : (int)GetSysColor(17);
            SetTextColor(dc, color); SetBkColor(dc, (int)GetSysColor(15));
        }
        private string? FindCliPath()
        {
            string[] candidates = [Path.Combine(AppContext.BaseDirectory, "lmplayer.exe"), Path.Combine(AppContext.BaseDirectory, "tools", "lmplayer.exe")];
            return candidates.FirstOrDefault(File.Exists);
        }

        [StructLayout(LayoutKind.Sequential)] private struct ListViewColumn { public uint Mask; public int Fmt; public int Width; public nint Text; public int TextMax; public int SubItem; public int Image; public int Order; }
        [StructLayout(LayoutKind.Sequential)] private struct ListViewItem { public uint Mask; public int Item; public int SubItem; public uint State; public uint StateMask; public nint Text; public int TextMax; public int Image; public nint Param; public int Indent; public int GroupId; public uint Columns; public nint ColumnFormat; public int Group; }
        [StructLayout(LayoutKind.Sequential)] private struct AgentCustomDraw { public NotifyHeader Header; public uint Stage; public nint Hdc; public DrawRect Rect; }
        [StructLayout(LayoutKind.Sequential)] private struct NotifyHeader { public nint Window; public nuint Id; public int Code; }
        [StructLayout(LayoutKind.Sequential)] private struct DrawRect { public int Left, Top, Right, Bottom; }
        [DllImport("uxtheme", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(nint hwnd, string? subAppName, string? subIdList);
        [DllImport("user32")] private static extern bool OpenClipboard(nint hwnd);
        [DllImport("user32")] private static extern bool EmptyClipboard();
        [DllImport("user32")] private static extern nint SetClipboardData(uint format, nint data);
        [DllImport("user32")] private static extern bool CloseClipboard();
        [DllImport("kernel32")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
        [DllImport("kernel32")] private static extern nint GlobalLock(nint memory);
        [DllImport("kernel32")] private static extern bool GlobalUnlock(nint memory);
        [DllImport("kernel32")] private static extern nint GlobalFree(nint memory);
        [DllImport("user32")] private static extern nint GetFocus();
        [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out DrawRect rect);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int DrawTextW(nint dc, string text, int count, ref DrawRect rect, uint format);
        [DllImport("gdi32")] private static extern int SetBkMode(nint dc, int mode);
    }
}
