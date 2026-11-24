# 发布、窗口外壳与场景验收（P5-REL）

## 1. 发布入口

对最终用户分发 `build/package-dist.ps1` 生成的发行 ZIP，并提供同提交源码 ZIP、清单和 SHA-256；详见 [README](../../README.md#run-and-publish)。下文的 `publish.ps1` 是底层发布步骤。

用户 ZIP 自包含、无需 SDK，把同提交项目源码 ZIP、FFmpeg 对应源码 ZIP、清单与 SHA256SUMS 同址提供；已验过的旧版本可并存。默认不包含游戏、系统字体或音色库。底层发布按需添加 SF2 时须同时提供 `-SoundFont` 和 `-SoundFontLicense`；系统 `gm.dls` 不落盘/不随包。

`media/` 的白名单为 FFmpeg 8.1.3 的 `avcodec-62`、`avformat-62`、`avutil-60`、`swresample-6`、`swscale-9` 五个 DLL，放在 bundle 外以便独立替换。FFmpeg.AutoGen 8.1.0 的 MIT 正文并入 `THIRD-PARTY-NOTICES.txt`。`licenses/ffmpeg/build.txt` 取每库导出的版本、configure 配置和许可；同址源码 ZIP 附未修改源码、签名、工具链运行库源码、探针和构建脚本。见[视频设计](video.md)。

两个 `Properties/PublishProfiles/win-x64.pubxml` 固定 win-x64、自包含、单文件和原生库自解包。
需要落盘的原生 raylib 文件由 .NET bundle loader 解包；默认缓存位置由 .NET 决定，
可用 `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 覆盖。发布后的可执行文件不依赖开发目录、NuGet 缓存或已安装 SDK。
嵌入调试符号避免散落 PDB。`-NoReadyToRun` 可生成不预编译的对照包。

裁剪结论按应用分别配置：Player 启用 `PublishTrimmed=true`，Raylib-cs、FontStashSharp 和本项目
在详细裁剪探针中无 IL 告警，裁剪后的单文件已通过干净目录首句/翻页/文字像素冒烟。
CLI 保持 `false`：反射 `Assembly.GetTypes()` / `Activator.CreateInstance` 产生 IL2026/IL2067，
实测裁剪包执行 help 返回 `Unknown command 'help'`。后续换成源生成命令目录后才能开启。
两者启用 ReadyToRun；不是 Native AOT，仍保留 JIT 和所需泛型代码。
P5-PERF 另提供 `build/publish.ps1 -NativeAot` 可选开关：仅 Player 使用 Native AOT，
发布为 EXE＋同目录 `raylib.dll`，CLI 仍使用原先的未裁剪自包含包。
默认保持 ReadyToRun 单文件；AOT 的体积/启动测量和验证范围见 [`performance.md`](performance.md)。
媒体加载器通过具名导出和 AutoGen 强类型委托绑定，不枚举程序集类型；AVIO 使用静态非托管函数指针，不需要为 AutoGen 整程序集关闭裁剪。`--media-probe` 可复核单文件或 AOT Player 内实际解码出的 PCM 与像素。
不要对 AOT 目录只复制 EXE，旧 `smoke-publish.ps1` 的单文件复制假设仅适用于默认包。

WinExe 写 UTF-8 日志，默认 `%LOCALAPPDATA%/LiveMakerPlayer/logs/player.log`，`--log` 可覆盖；退出 1 表示异常/VM fault/目标未完成，自动化写 JSON report。普通无时限交互若 VM 无法继续，关闭前弹一次中英错误框，确认后仍退出 1；依据 [D-P6-RJ035854](../decisions.md#d-p6-rj035854)。

### 发布验证

`build/smoke-publish.ps1` 仅复制两个 EXE 到干净目录，设置空的 `DOTNET_ROOT[_X64]`、
只含 Windows 系统目录的 PATH 和独立 bundle 缓存，检查 CLI 的反射命令目录、Player 的 PE GUI 子系统，
再用隐藏 Player 到首句对话和后一页，核对文字、文字像素及 PNG。
同时验证 EXE 内嵌 PerMonitorV2 清单，以及错误游戏路径退出 1 并写入可读日志。
它记录首轮/再次启动的进程耗时和 Player 的 `startupMs`（进入首帧，包含 VFS/字体/窗口初始化）、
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

- `--inactive project` 读 LPR `StopOnDeactive` 或 LPB v113+ 的 Flag3（COMP-KIT-02）；`pause/continue` 可覆盖。暂停冻结时钟与设备，恢复不补跑；隐藏/虚拟/脚本驱动继续。

自动检查 Unicode HWND 标题、DPI 比例为正、全屏往返尺寸、归档 CUR 原生加载和销毁、时钟恢复不跳跃。
实机手动检查步骤：使用 `--timeout-ms 30000 --wall-timeout-ms 45000` 启动可见 Player，
分别在 100%/150%/200% 显示器间移动窗口；检查文字、鼠标命中、编辑框候选位置；按 F11 / Alt+Enter 往返；
按 Ctrl+Plus/Minus；在系统菜单悬停观察手形热点，移到标题栏观察系统光标；
使用 `--inactive pause` 离焦 5 秒再返回，检查文字/声音不跳跃。多显示器 DPI 与真实热点观感属于手动验收项。

REL-M1/2/3 分别核混合 DPI、仅 LPB Flag3 差一字节的离焦暂停、真实客户区光标热点；步骤与返回证据见[实机指南](../verification/README.md)。

## 3. 集中的命令行注册表

`GameOptions.cs / PlayerCommandLine` 汇总唯一选项表，名称、别名、说明和解析器放在同一条定义中。
本地化定义仍由 `Overlay/LocalizationPlayerOptions.cs` 提供，通过共享的 `PlayerOption` 合入主表；
其原 `TryParse` API 保留，并使用同一份定义。`GameApplication` 负责装配，不再内嵌参数 switch。
`--lang`、`--translations`、`--font`、`--l10n-actions` 的解析、帮助和验证入口均可统一查到。
本地化动作 JSON 改用源生成元数据，保留大小写不敏感及现有验证规则，避免发布裁剪依赖反射反序列化。
F6–F10 继续由本地化覆盖层独占；全屏 F11 / Alt+Enter 与窗口缩放 Ctrl+Plus/Minus 不与其冲突。

| 规范名称 | 向后兼容别名 | 说明 |
| --- | --- | --- |
| `--timeout-ms` | `--exit-ms` | 播放时钟上限；交互游玩默认不限，自动化默认 60000ms，场景自身的上限优先，0 关闭此选项 |
| `--max-frames` | `--frames` | 帧数上限 |
| `--click-interval-ms` | `--click-ms` | 自动点击间隔，默认 160 |
| `--captures` | `--capture-dir` | PNG 输出目录 |
| `--capture-at-ms` | `--capture-times` | 逗号分隔的播放时间 |
| `--stop-after-pages` | `--exit-after-pages` | 可见页完成数上限 |
| `--soundfont FILE` | `LM_SOUNDFONT` 环境变量 | auto 模式的最高优先 SF2；命令行覆盖环境 |
| `--midi-bank auto\|system\|none\|FILE` | 无 | 默认 auto；非 auto 模式覆盖 soundfont 参数和环境来源，FILE 可为 SF2/DLS |

auto 的固定次序：显式 SF2 → Player 旁 `soundfonts/*.sf2` → 游戏 `soundfonts/*.sf2` → 游戏目录 `*.sf2`
→ Windows `%WINDIR%/System32/drivers/gm.dls` → 静音。同一目录按序数排序、相同路径去重；坏库记原因后继续下一候选。
system/FILE 只尝试指定来源，失败后静音。来源枚举集中在 `LiveMaker.Media/Audio/MidiBank.cs`，自动发现不搜索当前工作目录。
`--no-audio` 仍是全格式离线时钟/不打开设备，和仅关闭 MIDI 库不同。

`--screenshot-ms` 保留一次截图后退出的旧行为；`--auto-click-after-ms`、`--load-slot`、
`--lang`、`--translations`、`--font`、`--l10n-actions`、`--encoding`、`--soundfont`、`--no-audio`、`--hidden`、`--virtual-time`、
`--frame-ms`、`--width/--height`、`--save-dir` 均保留。完整表见[仓库 README](../../README.md#player-options) 或 `--help --log help.txt`。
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
场景总播放时限采用 JSON 的 `timeoutMs`；普通运行才使用 `--timeout-ms` / `--exit-ms`。
整套执行器 `build/run-scenarios.ps1` 另有进程级 watchdog，并为每次运行创建新存档目录。

| action | 字段与行为 |
| --- | --- |
| `click` / `move` | `target` 为组件名或菜单项名；可 `prefix:true`、`index` 原始索引；或指定逻辑 `x/y`；click 的 `button` 为 left/right |
| `key` | `key` 支持 Enter、Escape、Space、方向/Home/End/PageUp/PageDown、Tab、Backspace/Delete、F6–F11、字母数字及 Ctrl/Shift/Alt 组合 |
| `text` | `text` 向已聚焦 Edit 提交 Unicode 文本；通过 SceneInput，覆盖提交路径，非 IME 组字模拟 |
| `wait` / `advance` | 可同时给 `ms`（此步相对时间）、`page`（全局页完成数）、`text`（可见文本包含）、`target`、`component`、`menu:true`（普通选择菜单）；条件全部满足后结束 |
| `advance` | 等待期间每 `intervalMs`（默认 160）推进消息，不自动选择分支；达到条件即释放按键 |
| `assert` | 同 wait 条件，立即判定失败；`component` 支持 `visible:false`，或 `property:"PR_TEXT", value:"..."` 等属性相等 |
| `capture` | `name` 为不带路径/扩展名的证据名称，输出 PNG |
| `drag` | 命名 `target` 的滑块真实按下/拖动/释放，`fraction:0..1` 为轨道位置 |
| `save` / `load` | `slot`；save 还需 `caption`。宿主存档接口，用于可重复检查点；真实 SAVE/LOAD UI 验收使用 click 步骤 |

wait/assert 还可指定 `slot` 检查非空存档标题，并用 `caption` 检查标题子串。样例流程通过真实 SAVE
备注框写入 `P5-REL slot8`，以此确认第 8 槽确实由本次运行生成，而非误认从游戏导入的已有存档。

命名点击先等转场结束，查真实可用项并通过最上层命中测试；遮挡、透明 mask、禁用项不会被绕过。
普通鼠标下/上、按键下/上分帧执行。运行器不修改 VM 语义，不用表达式注入来绕过游戏流程。
截图场景默认不捕获每个完成页，避免长流程累计图像；`capturePages:true` 可额外保留页完成回调的原始快照。
GPU 每四个虚拟帧交换一次，截图强制渲染当前帧。场景每帧先汇集输入，再通过本地化输入过滤器交给游戏；
打开覆盖层时不会把点击/字符/按键穿透到游戏。报告保留 `localizationChanges`。

报告包含每步 passed/failed/blocked、虚拟时间、脚本位置、文本、命中对象/菜单名/原始索引/几何、
所有截图路径、VM 错误和未实现项。每张截图及每步还记录菜单 Enabled/Visible/Active/Settled、
实际状态源、普通/禁用图源、动画源与帧号；页完成截图同时保存该回调时刻的控件快照。
失败自动生成 `failure.png`；未到达的步骤不会计作通过。
场景失败退出 1。输入 JSON 使用源生成、拒绝未知字段，DTO 使用 setter 保留未指定字段的默认值。

### 准备、覆盖与结果

[场景脚本](../../build/scenarios)中的 `prepareRoute/prepareUntil/prepareVariant` 生成检查点，`restarts` 用新进程基于隔离存档验证。准备默认最多两路、每条 1800s；Player 依次跑、每阶段 180s。缓存键包含路线/参数、整个 CLI 输出和游戏目录逐文件内容；命中只复用准备，不缓存窗口结果。详见[路线、缓存与证据边界](../research/playthrough.md)。`-Coverage` 使用完整 VFS 分母；CLI 字段 PascalCase，Player camelCase，汇总只归一字段名，不改脚本/页段键。

真实界面按 LPM **命名项**选（mes-control「はじめから」「続きから」「シーン回想」），不按图片上的近似文字猜。页完成与稳定等待分别采；场景成功不等于资源无诊断或原版画面一致。

<a id="p5-fix"></a>
### 已核对的场景差异

REL-01 是 GameSave 在活动事件中提前提交，见 [COMP-ACC2-02](../compatibility.md#comp-acc2-02)。REL-02–06 是匿名运动、自然尺寸/字图、算术赋值、瞬态资源与空槽，见[画面与资源诊断](captions.md)。REL-07：样例页完成7项皆禁用；过32–48ms六项恢复，未读 SKIP 仍禁，LOAD 悬停只改自身图。依据脚本和同时刻的图/控件状态，非原版逐帧结论。

[原始证据与阶段记录](../archive/docs/design/release.md)。
