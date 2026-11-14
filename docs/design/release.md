# 发布、窗口外壳与场景验收（P5-REL）

## 1. 发布入口

在仓库根目录执行 `./build/publish.ps1`。工作区默认输出到
`tmp/p5-rel/publish/`；独立检出时使用 `-OutputDirectory <绝对路径>`。
产物分别位于 `LiveMaker.Player/LiveMaker.Player.exe` 和 `LiveMaker.Cli/lmplayer.exe`，
每个目录附 GPL 许可证，根目录 `manifest.json` 记录字节数、SHA-256、ReadyToRun 开关。
没有游戏素材、字体或 SoundFont 随包。

两个 `Properties/PublishProfiles/win-x64.pubxml` 固定 win-x64、自包含、单文件和原生库自解包。
原生 raylib/.NET 文件由 .NET bundle loader 解包；默认缓存位置由 .NET 决定，
可用 `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 覆盖。发布后的可执行文件不依赖开发目录、NuGet 缓存或已安装 SDK。
嵌入调试符号避免散落 PDB。`-NoReadyToRun` 可生成不预编译的对照包。

裁剪结论按应用分别配置：Player 启用 `PublishTrimmed=true`，Raylib-cs、FontStashSharp 和本项目
在详细裁剪探针中无 IL 告警，裁剪后的单文件已通过干净目录首句/翻页/文字像素冒烟。
CLI 保持 `false`：反射 `Assembly.GetTypes()` / `Activator.CreateInstance` 产生 IL2026/IL2067，
实测裁剪包执行 help 返回 `Unknown command 'help'`。后续换成源生成命令目录后才能开启。
两者启用 ReadyToRun；不是 Native AOT，仍保留 JIT 和所需泛型代码。

Player 为 `WinExe`，错误和结果写到 UTF-8 日志：默认
`%LOCALAPPDATA%/LiveMakerPlayer/logs/player.log`，`--log` 可覆盖；自动化时指定独立路径。
退出码 0 表示运行目标完成，1 表示异常、VM fault、页数目标未满足或场景失败。
`--report` 写结构化 JSON；错误不弹模态对话框。

### 发布验证

`build/smoke-publish.ps1` 仅复制两个 EXE 到干净目录，设置空的 `DOTNET_ROOT[_X64]`、
只含 Windows 系统目录的 PATH 和独立 bundle 缓存，检查 CLI 的反射命令目录、Player 的 PE GUI 子系统，
再用隐藏 Player 到首句对话和后一页，核对文字、文字像素及 PNG。
它记录首次/缓存后进程耗时和 Player 的 `startupMs`（进入首帧，包含 VFS/字体/窗口初始化）、
`wallMs`（整个游戏循环）以及原生解包文件。此验证仍使用系统 GPU 驱动和系统 CJK 字体。

## 2. 窗口外壳

- 初始标题：LPB `ProjectName`，或 LPR `[Setting] Title`；空值回退 `LiveMaker Player`。
- F11 / Alt+Enter：当前显示器无边框全屏，返回时恢复窗口尺寸；宿主与可写 `@FullScr` 双向同步。
  游戏的全屏菜单也走同一变量，不另做 VM 分支。
- Ctrl+Plus / Ctrl+Minus 与 `--scale`：50%、75%、100%、150%、200% 档位；`--width/--height`
  覆盖初始客户区尺寸。逻辑分辨率、黑边和命中坐标仍使用 `Viewport`。
- `app.manifest`：PerMonitorV2、回退 true/pm、asInvoker、长路径；raylib 请求 HighDpiWindow。
  字体输出比例、IME caret 继续由 framebuffer/client 比例转换。
- 光标：鼠标命中对象 `PR_CURSOR` 优先，其次 `@Cursor`，空值用系统箭头。
  从 VFS 读取 CUR，构造 RT_CURSOR 数据，`CreateIconFromResourceEx` 保留热点，`WM_SETCURSOR`
  只覆盖客户区；窗口关闭前销毁自建句柄，退出 hover 恢复箭头。无需释放到游戏目录。
- 手册 `calc.html` 的 `@Cursor` 和 `graphic/interface/text.html` 的 `PR_CURSOR` 是语义依据。
  样例 `ノベルシステム/システムメニュー/初期化.lsb` 的 Menu 以及存读档/选项脚本显式设置
  `ノベルシステム\\画像\\hand.cur`；它是归档唯一 `.cur`。官方 ADV-TYPE1 同名 `.lsc` 亦可核对。
- 手册 `option1.html`「非アクティブ時の動作」说明“動作停止”包含声音。
  `--inactive project` 读取 LPR `[Setting] StopOnDeactive`；**LPB 对应未命名字节尚未确认**，
  没有 LPR 时默认继续，可明确传 `--inactive pause`。暂停时冻结宿主时钟并暂停输出流，
  恢复时不补跑离焦时间。隐藏/虚拟时钟/脚本驱动固定继续，避免隐藏窗口永不前进。

自动检查 Unicode HWND 标题、DPI 比例为正、全屏往返尺寸、归档 CUR 原生加载和销毁、时钟恢复不跳跃。
实机手动检查步骤：使用 `--timeout-ms 30000 --wall-timeout-ms 45000` 启动可见 Player，
分别在 100%/150%/200% 显示器间移动窗口；检查文字、鼠标命中、编辑框候选位置；按 F11 / Alt+Enter 往返；
按 Ctrl+Plus/Minus；在系统菜单悬停观察手形热点，移到标题栏观察系统光标；
使用 `--inactive pause` 离焦 5 秒再返回，检查文字/声音不跳跃。多显示器 DPI 与真实热点观感属于手动验收项。

## 3. 集中的命令行注册表

`GameOptions.cs / PlayerCommandLine` 是唯一选项表，名称、别名、说明和解析器放在同一条定义中。
`GameApplication` 负责装配，不再内嵌参数 switch。后续语言/字体覆盖选项可在这张表增补。

| 规范名称 | 向后兼容别名 | 说明 |
| --- | --- | --- |
| `--timeout-ms` | `--exit-ms` | 播放时钟上限，默认 60000，0 关闭 |
| `--max-frames` | `--frames` | 帧数上限 |
| `--click-interval-ms` | `--click-ms` | 自动点击间隔，默认 160 |
| `--captures` | `--capture-dir` | PNG 输出目录 |
| `--capture-at-ms` | `--capture-times` | 逗号分隔的播放时间 |
| `--stop-after-pages` | `--exit-after-pages` | 可见页完成数上限 |

`--screenshot-ms` 保留一次截图后退出的旧行为；`--auto-click-after-ms`、`--load-slot`、
`--lang`、`--font`、`--encoding`、`--soundfont`、`--no-audio`、`--hidden`、`--virtual-time`、
`--frame-ms`、`--width/--height`、`--save-dir` 均保留。完整表见 README 或 `--help --log help.txt`。
新增 `--fullscreen`、`--scale`、`--inactive`、`--scenario`、`--report`、`--log`、`--wall-timeout-ms`。

## 4. JSON 场景格式 v1

```json
{
  "version": 1,
  "name": "first-dialogue",
  "timeoutMs": 90000,
  "stepTimeoutMs": 20000,
  "steps": [
    { "action": "click", "target": "スタート" },
    { "action": "advance", "text": "用意はよろしいですか", "timeoutMs": 60000 },
    { "action": "assert", "text": "用意はよろしいですか" },
    { "action": "capture", "name": "dialogue" }
  ]
}
```

运行：`LiveMaker.Player.exe <游戏> --scenario flow.json --captures <目录> --report result.json --log player.log`。
隐含 hidden、virtual-time、no-audio；不能同时指定 auto-click 或 FrameDriver。
场景默认总上限 600000ms、单步 20000ms、另有真实时间 120000ms 上限，可由 `--wall-timeout-ms` 调整。
整套执行器 `build/run-scenarios.ps1` 另有进程级 watchdog，并为每次运行创建新存档目录。

| action | 字段与行为 |
| --- | --- |
| `click` / `move` | `target` 为组件名或菜单项名；可 `prefix:true`、`index` 原始索引；或指定逻辑 `x/y`；click 的 `button` 为 left/right |
| `key` | `key` 支持 Enter、Escape、Space、方向/Home/End/PageUp/PageDown、Tab、Backspace/Delete、F11、字母数字及 Ctrl/Shift/Alt 组合 |
| `text` | `text` 向已聚焦 Edit 提交 Unicode 文本；通过 SceneInput，覆盖提交路径，非 IME 组字模拟 |
| `wait` / `advance` | 可同时给 `ms`（此步相对时间）、`page`（全局页完成数）、`text`（可见文本包含）、`target`、`component`、`menu:true`（普通选择菜单）；条件全部满足后结束 |
| `advance` | 等待期间每 `intervalMs`（默认 160）推进消息，不自动选择分支；达到条件即释放按键 |
| `assert` | 同 wait 条件，立即判定失败；`component` 支持 `visible:false`，或 `property:"PR_TEXT", value:"..."` 等属性相等 |
| `capture` | `name` 为不带路径/扩展名的证据名称，输出 PNG |
| `drag` | 命名 `target` 的滑块真实按下/拖动/释放，`fraction:0..1` 为轨道位置 |
| `save` / `load` | `slot`；save 还需 `caption`。宿主存档接口，用于可重复检查点；真实 SAVE/LOAD UI 验收使用 click 步骤 |

命名点击先等转场结束，查真实可用项并通过最上层命中测试；遮挡、透明 mask、禁用项不会被绕过。
普通鼠标下/上、按键下/上分帧执行。运行器不修改 VM 语义，不用表达式注入来绕过游戏流程。
截图场景默认不捕获每个完成页，避免长流程累计图像；GPU 每四个虚拟帧交换一次，截图强制渲染当前帧。

报告包含每步 passed/failed/blocked、虚拟时间、脚本位置、文本、命中对象/菜单名/原始索引/几何、
所有截图路径、VM 错误和未实现项。失败自动生成 `failure.png`；未到达的步骤不会计作通过。
场景失败退出 1。输入 JSON 使用源生成、拒绝未知字段，DTO 使用 setter 保留未指定字段的默认值。

## 5. 两款工程验收

场景文件位于 `build/scenarios/`，证据位于工作区 `tmp/p5-rel/scenarios/<场景名>/`。
手册/任务里的名称与 LPM 的命名项不完全一致：mes-control 的可点击名实际为「はじめから」、
「続きから」、「シーン回想」，画面可显示「初めから」「つづきから」「回想モード」。场景以命名项为准。

## 6. 已知问题

完成实际运行后在本节逐项记录失败步骤、截图、现象和疑似区域。LPB 离焦设置映射与多显示器 DPI
仍沿用第 2 节的验证边界。
