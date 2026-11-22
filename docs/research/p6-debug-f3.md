# P6-DEBUG-F3：为什么按键到了，控制台却没打开？（2026-11-23）

**可复现的故障在 Player 读取帧快照这一层。** 0.1.0 要求同一帧既看见 F3 刚按下，又看见 Ctrl 仍按住。只去掉 Ctrl 条件并不足够：F3 自身的按下和释放也可能落在同一次事件轮询里。

## 基线与证据

样例游戏由 `f23f309` 对应的 0.1.0 发行 Player 打开，未运行原版。等日志出现 `Target time per frame` 后，向此进程的 GLFW HWND 投递有扫描码的 Win32 按键消息；用 `IsWindowVisible` 检查同进程、标题为 `LiveMaker · Debug Console` 的窗口。测试进程未获得前台权限；为避免把 `SendInput` 发到用户正在使用的窗口，改用有确定目标的 `PostMessageW`。发行版短按未打开、长按打开。另在同提交的 Debug 构建临时读取 `GetKeyPressed` 队列并记录帧快照，原切换条件不变（下表；探针未保留在产品代码中）。

| 投递顺序 | raylib 按下队列 | Player 的 `PressedKeys` / `DownKeys` / `ReleasedKeys` | 旧版结果 |
| --- | --- | --- | --- |
| 左 Ctrl、F3 都在两帧间按下并释放 | `341,292` | `[] / [] / []` | 无窗口，无 ready/error 日志 |
| 先按住左 Ctrl，再按 F3 并在采样前松开 Ctrl | `292` | `[292] / [292] / [341]` | 同上 |
| 两键保持重叠约 110 ms | `292` | `[292] / [292,341] / []` | 窗口可见，记录 `Debug console ready` |

三个条件下 `AllowsDeveloperWindows` 都为真。`PlayerWindow.ReadInput` 看的是 `IsKeyPressed/IsKeyDown/IsKeyReleased`；它们反映帧边界的状态，不等于按下事件队列。Ctrl 与 F3 的键码确实到达了 GLFW/raylib：现有 `Win32Cursor` 只接管客户区光标，基线的 `Win32TextInput` 处理字符及 IME 消息，不截普通按键；调试器的判断又先于游戏脚本、翻译面板及其它快捷键。长按的阳性对照也表明本机可以正常创建窗口。交互默认 `ExitMs=0` 和旧的 `60000` 都允许调试窗口。

**可信度：上述两条漏键路径已确认；对用户那一次的归因是推断。** 02:51 的 DreamPlayer 日志记录了约 105 秒运行、两次选择、无场景和错误；既无 ready 也无 `Developer UI:`，与未触发 Toggle 一致。它不记录启动参数、版本、物理按键或当时的焦点，不能由此证明其确切时序，也不能判定系统热键或特定输入法是否在进程之外截键。

## F3 占用核查

- Player：`KeyboardKey.F3`（292）/ `VK_F3`（114）没有其它专用绑定。游戏通用 VK 映射会将 292 转成 114；F4 属于性能标题，F6–F10 属于翻译面板，F11 切全屏，F12 是 raylib 截图。
- 分别用 `lmplayer script-map <路径> <输出> --show-text` 导出样例归档（261 LSB）、`final-bdf41d4/official-mes-control/loose`（81 LSB）、`LM_OFFICIAL_DIR/mes-control/runimage`（81 LSC）、`adv-type1/ADV-TYPE1`（91 LSC）。`@KeyClick/Push/Repeat` 的显式索引并集是 13、17、27、32、38、40、256、257。没有针对 114 的键数组访问、按键回调分支或 `@ParamStr` 检查；消息框检查的是 27（Esc）。沿 `PR_ONKEYDOWN/UP` 及 `ObjProp=144` 的回调查验，样例 `00000C78:00000C83`、`00000CBB:00000CC2`、`00000FC3:00000FC6` 是收到任意键便置 `キー入力=1`，并非专用 F3。
- 将 `ref/livenyan/docs/livenovel` 的 72 页 HTML 按 CP932 解码，去标签、解 HTML 实体、做 NFKC 后查正文（包括全角键名）。没有 F3 的默认操作；阳性对照是 `faq_project.html` 明确写有 Alt 加 F4 退出。结论限于已检查的作品及手册。

## 0.1.1 的输入路径

交互游戏窗口的既有 Win32 子类在消息到达 GLFW 前消费 F3 的 `WM_KEYDOWN/UP`、`WM_SYSKEYDOWN/UP`。利用 [WM_KEYDOWN 的前一键态位 30](https://learn.microsoft.com/windows/win32/inputdev/wm-keydown) 只计首次按下；计数留到帧间处理，即使一帧内连续点按两次也不会合并。修饰键和其它输入继续原有路径。调试控制台和变量修改器共用的消息线程在 `IsDialogMessage`/`TranslateMessage` 之前使用同样规则，按住不会反复切换，输入框不产生字符。自动化未安装此快捷键处理器。

修复后的 Debug Player 在同帧短按下显示控制台，控制台编辑框 F3 隐藏，带 Ctrl 的短按重新显示；修改器的搜索框也能隐藏/显示控制台，原搜索文字及窗口保留。实验原始记录位于工作区 `tmp/p6-debug-f3/`：`baseline/windows.txt`、`baseline-probe/player.log`、`conflicts.txt`、`fixed-debug-verified/windows.txt`。没有对实际键盘、特定 IME 候选窗口或其它作品做普遍兼容性推断。
