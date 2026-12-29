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

        internal AgentControlDialog(DebugCommandQueue commands, PlayerLog log, nint anchor, AgentControlHost host, bool activate)
            : base(commands, log, anchor, activate, "AgentControl", 640, 520, resizable: true, minimumWidth: 580, minimumHeight: 440)
        {
            this.host = host; Start(wait: true);
        }

        internal void Show() => PostMessageW(hwnd, Open, 0, 0);

        protected override void CreateControls()
        {
            var controls = new CControls { Size = sizeof(CControls), Classes = 8 }; InitCommonControlsEx(ref controls);
            status = ChildWindow("STATIC", StatusId, 0x200 | 0x4000); pause = ChildWindow("BUTTON", PauseId, TabStop | 1);
            readOnly = ChildWindow("BUTTON", ReadOnlyId, TabStop | 3);
            cliGroup = ChildWindow("BUTTON", CliGroupId, 0x00000007); cliEnable = ChildWindow("BUTTON", CliEnableId, TabStop | 3);
            cliCommand = ChildWindow("EDIT", CliCommandId, TabStop | 0x80 | 0x800, 0x200); cliCopy = ChildWindow("BUTTON", CliCopyId, TabStop | 1);
            mcpGroup = ChildWindow("BUTTON", McpGroupId, 0x00000007); mcpEnable = ChildWindow("BUTTON", McpEnableId, TabStop | 3);
            httpEnable = ChildWindow("BUTTON", HttpEnableId, TabStop | 3); portLabel = ChildWindow("STATIC", PortLabelId, 0x200);
            portEdit = ChildWindow("EDIT", PortId, TabStop | 0x80 | 2, 0x200); apply = ChildWindow("BUTTON", ApplyId, TabStop | 1);
            httpStatus = ChildWindow("STATIC", HttpStatusId, 0x200 | 0x4000); address = ChildWindow("EDIT", AddressId, TabStop | 0x80 | 0x800, 0x200);
            stdio = ChildWindow("BUTTON", StdioId, TabStop | 1); httpCopy = ChildWindow("BUTTON", HttpCopyId, TabStop | 1);
            logTitle = ChildWindow("STATIC", LogTitleId, 0x200); clear = ChildWindow("BUTTON", ClearId, TabStop | 1);
            list = ChildWindow("SysListView32", ListId, 0x50000001 | 0x0001, 0x200); feedback = ChildWindow("STATIC", FeedbackId, 0x200 | 0x4000);
            close = ChildWindow("BUTTON", CloseId, TabStop | 1);
            SetWindowTheme(list, "Explorer", null); SendMessageW(list, 0x1036, 0x00010020, 0x00010020); // full row select + double buffer
            AddColumns(); SetTimer(hwnd, 1, 500, 0); Translate();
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
                case Open: Layout(); ShowWindow(hwnd, activate ? 5 : 4); if (activate) { SetForegroundWindow(hwnd); SetFocus(hwnd); } Refresh(force: true); return 0;
                case Close: Hide(); return 0;
                case Timer: Refresh(); return 0;
                case Size: Layout(); return 0;
                case Command when !updating: CommandFor((int)(w & 0xffff), (int)(w >> 16)); return 0;
                 case 0x138 when l is var control && control != 0 && (control == status || control == httpStatus || control == feedback):
                     SetAgentStaticColor((nint)w, control); return GetSysColorBrush(15);
                case 0x111 when (int)(w & 0xffff) == ListId: return 0;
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
                 case McpEnableId: try { host.SetMcp(Check(mcpEnable)); } catch (Exception e) { Feedback(e.Message, true); } break;
                 case HttpEnableId: try { host.SetHttp(Check(httpEnable), ParsePort()); } catch (Exception e) { Feedback(e.Message, true); } break;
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
             SetWindowTextW(status, snapshot.Paused ? "○ " + Ui.Format(UiText.AgentPaused, snapshot.Pid) : snapshot.CliEnabled || snapshot.McpEnabled ? "● " + Ui.Format(UiText.AgentRunning, snapshot.Pid) : "○ " + Ui.Format(UiText.AgentStopped, snapshot.Pid));
             SetWindowTextW(pause, snapshot.Paused ? Ui[UiText.AgentResumeBtn] : Ui[UiText.AgentPauseBtn]);
            updating = true;
            try
            {
                SetCheck(cliEnable, snapshot.CliEnabled); SetCheck(mcpEnable, snapshot.McpEnabled); SetCheck(httpEnable, snapshot.HttpEnabled); SetCheck(readOnly, snapshot.ReadOnly);
                 SetWindowTextW(cliCommand, snapshot.CliEnabled ? $"lmplayer ctl status --pid {snapshot.Pid}" : Ui[UiText.AgentHttpOff]);
                if (GetFocus() != portEdit) SetWindowTextW(portEdit, snapshot.HttpPort.ToString(CultureInfo.InvariantCulture)); SetWindowTextW(httpStatus, snapshot.HttpEnabled ? Ui[UiText.AgentHttpListening] : Ui[UiText.AgentHttpOff]);
                SetWindowTextW(address, snapshot.HttpEnabled ? snapshot.HttpUrl ?? "" : $"lmplayer mcp --pid {snapshot.Pid}");
                EnableWindow(httpEnable, snapshot.McpEnabled); EnableWindow(apply, snapshot.McpEnabled); EnableWindow(httpCopy, snapshot.HttpEnabled);
                EnableWindow(cliCopy, snapshot.CliEnabled); SetWindowTextW(logTitle, Ui.Format(UiText.AgentLogTitle, snapshot.Requests.Count));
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
             feedbackError = false; SetWindowTextW(feedback, ""); AddColumns();
        }

        private void FillRows(IReadOnlyList<AgentRequestLog> requests)
        {
            SendMessageW(list, 0x1009, 0, 0);
            foreach (var item in requests)
            {
                string[] columns = [item.Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture), item.Source, item.Action, item.DurationMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms", ResultLabel(item.Result)];
                InsertRow(columns);
            }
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
             int[] widths = [72, 96, 230, 92, 110];
             for (int i = 0; i < headers.Length; i++) { var column = new ListViewColumn { Mask = 7, Fmt = i == 3 ? 1 : 0, Width = S(widths[i]), Text = Marshal.StringToCoTaskMemUni(headers[i]) }; try { SendMessageW(list, columnsCreated ? 0x1060u : 0x1061u, (nint)i, (nint)(&column)); } finally { Marshal.FreeCoTaskMem(column.Text); } }
            columnsCreated = true;
        }

        private void InsertRow(string[] values)
        {
            nint firstText = Marshal.StringToCoTaskMemUni(values[0]);
            var item = new ListViewItem { Mask = 1, Item = 0, SubItem = 0, Text = firstText };
            try
            {
                int row = (int)SendMessageW(list, 0x104D, 0, (nint)(&item));
                for (int i = 1; i < values.Length; i++)
                {
                    nint text = Marshal.StringToCoTaskMemUni(values[i]); item.Item = row; item.SubItem = i; item.Text = text;
                    try { SendMessageW(list, 0x1074, 0, (nint)(&item)); } finally { Marshal.FreeCoTaskMem(text); }
                }
            }
            finally { Marshal.FreeCoTaskMem(firstText); }
        }

        private void ApplyPort()
        {
             try { int selected = ParsePort(); host.SetHttp(Check(httpEnable), selected); Feedback($"{Ui[UiText.AgentHttpListening]}: {selected}", false); } catch (Exception e) { Feedback(e.Message, true); }
            Refresh(force: true);
        }
        private int ParsePort() => int.TryParse(Text(portEdit), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value is >= 0 and <= 65535 ? value : throw new FormatException(Ui[UiText.AgentPortError]);
        private string StdioConfiguration()
        {
            string command = FindCliPath() ?? "lmplayer";
            return AgentControlJson.StdioConfiguration(command, host.Snapshot().Pid);
        }
        private string HttpConfiguration() => AgentControlJson.HttpConfiguration(host.Snapshot().HttpUrl ?? "", host.Instance.Token);
        private void CopySelection()
        {
             int selected = (int)SendMessageW(list, 0x100C, -1, 2); // LVM_GETNEXTITEM/LVNI_SELECTED
            if (selected < 0) { SetWindowTextW(feedback, Ui[UiText.AgentCopied]); return; }
            var request = host.Snapshot().Requests.Reverse().ElementAtOrDefault(selected);
            Copy(request is null ? "" : string.Join("\r\n", request.Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture), request.Source, request.Action,
                request.DurationMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms", ResultLabel(request.Result)));
        }
        private void Copy(string text) { if (!OpenClipboard(hwnd)) return; nint memory = 0, locked = 0; try { EmptyClipboard(); memory = GlobalAlloc(0x42, (nuint)((text.Length + 1) * 2)); locked = GlobalLock(memory); Marshal.Copy(text.ToCharArray(), 0, locked, text.Length); Marshal.WriteInt16(locked, text.Length * 2, 0); GlobalUnlock(memory); locked = 0; SetClipboardData(13, memory); memory = 0; Feedback(Ui[UiText.AgentCopied], false); } finally { if (locked != 0) GlobalUnlock(memory); if (memory != 0) GlobalFree(memory); CloseClipboard(); } }
        private void Feedback(string text, bool error) { feedbackError = error; SetWindowTextW(feedback, text); InvalidateRect(feedback, 0, true); }
        private void Hide() => ShowWindow(hwnd, 0);
        private static bool Check(nint control) => SendMessageW(control, 0xf0, 0, 0) != 0;
        private static void SetCheck(nint control, bool value) => SendMessageW(control, 0xf1, value ? 1 : 0, 0);
        private static string Text(nint control) { int length = GetWindowTextLengthW(control); if (length == 0) return ""; char[] chars = new char[length + 1]; fixed (char* p = chars) return new string(p, 0, GetWindowTextW(control, p, chars.Length)); }

        protected override void Layout()
        {
            if (close == 0) return; GetClientRect(hwnd, out var r); int w = r.Right, h = r.Bottom; void Put(nint c, int x, int y, int cw, int ch = 26) => Move(c, S(x), S(y), S(cw), S(ch));
             int logicalWidth = (int)Math.Round(w * 96d / dpi), logicalHeight = (int)Math.Round(h * 96d / dpi);
             int right = logicalWidth - 10, buttonW = Math.Max(124, MeasureButton(Ui[UiText.AgentCopyCmd]));
             Put(status, 10, 10, Math.Max(1, logicalWidth - 170)); Put(pause, logicalWidth - 130, 8, 120); Put(readOnly, 10, 42, Math.Max(1, logicalWidth - 20));
             Put(cliGroup, 10, 76, Math.Max(1, logicalWidth - 20), 88); Put(cliEnable, 20, 101, 260); Put(cliCommand, 20, 132, Math.Max(1, right - 20 - buttonW - 6)); Put(cliCopy, right - buttonW, 132, buttonW);
             Put(mcpGroup, 10, 174, Math.Max(1, logicalWidth - 20), 130); Put(mcpEnable, 20, 199, 260); Put(httpEnable, 20, 231, 210); Put(portLabel, 238, 231, 45); Put(portEdit, 285, 231, 72); Put(apply, 363, 231, 64); Put(httpStatus, 435, 231, Math.Max(1, right - 435));
             int copyW = 125; Put(address, 20, 267, Math.Max(1, right - 20 - copyW * 2 - 12)); Put(stdio, right - copyW * 2 - 6, 267, copyW); Put(httpCopy, right - copyW, 267, copyW);
             Put(logTitle, 10, 314, Math.Max(1, logicalWidth - 130)); Put(clear, right - 90, 310, 90);
             Put(list, 10, 344, Math.Max(1, logicalWidth - 20), Math.Max(1, logicalHeight - 344 - 46)); Put(feedback, 10, logicalHeight - 36, Math.Max(1, logicalWidth - 120)); Put(close, logicalWidth - 90, logicalHeight - 40, 80);
        }

        private int MeasureButton(string text) => Math.Max(80, text.Replace("&", "", StringComparison.Ordinal).Length * S(8) / Math.Max(1, S(1)) + S(24));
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
    }
}
