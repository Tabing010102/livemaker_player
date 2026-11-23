# 发布、窗口外壳与场景验收（P5-REL）

## 1. 发布入口

对最终用户分发 `build/package-dist.ps1` 生成的发行 ZIP，并提供同提交源码 ZIP、清单和 SHA-256；详见 [README](../../README.md#run-and-publish)。下文的 `publish.ps1` 是底层发布步骤。

在仓库根目录执行 `./build/publish.ps1`。工作区默认输出到
`tmp/p5-rel/publish/`；独立检出时使用 `-OutputDirectory <绝对路径>`。
产物分别位于 `LiveMaker.Player/LiveMaker.Player.exe` 和 `LiveMaker.Cli/lmplayer.exe`，
每个目录附 GPL 许可证，根目录 `manifest.json` 记录字节数、SHA-256、ReadyToRun 开关。
默认没有游戏素材、字体或 SoundFont 随包。音色库可用以下显式开关加入：

```powershell
./build/publish.ps1 -OutputDirectory 'D:/Releases/lmplayer-with-bank' `
  -SoundFont 'D:/Fonts/GeneralUser-GS.sf2' -SoundFontLicense 'D:/Fonts/LICENSE.txt'
```

只接受 RIFF `sfbk` 的 `.sf2`，两个参数必须同时给出。SF2 和 `<名称>.LICENSE.txt` 放进
`LiveMaker.Player/soundfonts/`，根清单另记这两个文件的字节数及 SHA-256。请使用新的输出目录，
避免复用目录中旧的人工文件混入分发包。系统 `gm.dls` 及其内存转换结果不参与打包。

三种运行方式：Windows 无参数自动发现/读取系统 `gm.dls`（或 `--midi-bank system` 强制系统）；
`--soundfont FILE.sf2` / `LM_SOUNDFONT` / 包旁 `soundfonts/*.sf2` 使用自带库；
`--midi-bank none` 仅静音 MIDI，保留音频时钟和 OGG/WAV。日志记录成功来源；无可用来源时只发一次静音说明。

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
不要对 AOT 目录只复制 EXE，旧 `smoke-publish.ps1` 的单文件复制假设仅适用于默认包。

Player 为 `WinExe`，错误和结果写到 UTF-8 日志：默认
`%LOCALAPPDATA%/LiveMakerPlayer/logs/player.log`，`--log` 可覆盖；自动化时指定独立路径。
退出码 0 表示运行目标完成，1 表示异常、VM fault、页数目标未满足或场景失败。
`--report` 写结构化 JSON；错误不弹模态对话框。

### 发布验证

`build/smoke-publish.ps1` 仅复制两个 EXE 到干净目录，设置空的 `DOTNET_ROOT[_X64]`、
只含 Windows 系统目录的 PATH 和独立 bundle 缓存，检查 CLI 的反射命令目录、Player 的 PE GUI 子系统，
再用隐藏 Player 到首句对话和后一页，核对文字、文字像素及 PNG。
同时验证 EXE 内嵌 PerMonitorV2 清单，以及错误游戏路径退出 1 并写入可读日志。
它记录首轮/再次启动的进程耗时和 Player 的 `startupMs`（进入首帧，包含 VFS/字体/窗口初始化）、
`wallMs`（整个游戏循环）以及原生解包文件。此验证仍使用系统 GPU 驱动和系统 CJK 字体。

初轮 `main@dd4a70d` 的 ReadyToRun 对照尺寸（字节）：

| 配置 | Player（裁剪） | CLI（未裁剪） |
| --- | ---: | ---: |
| 默认 ReadyToRun | 37,524,169 | 90,982,639 |
| `-NoReadyToRun` 对照 | 21,022,359 | 75,369,669 |

ReadyToRun 增加包体，以减少首次方法执行的 JIT 工作；保留可重现实测开关。
`startupMs` 从进入 GameApplication 起算，不包含 OS 创建进程、CLR 启动及 bundle 首次解包。
外部 `ProcessMs` 包含这些开销和整个三页流程，不能当作纯首帧启动时间。

上一轮 `main@d17f152`（P4-FX + P5-L10N）的发布包大小为 Player 37,798,601 字节、
CLI 91,212,015 字节，清单和 EXE 已保留在 `tmp/p5-rel/publish-smoke-d17f152/`。
该轮干净目录两次首帧初始化分别 **1077.0 / 1346.3ms**，完整三页流程 **32.136 / 31.461s**，
虚拟时间均为 23968ms，首句对话差分文字像素均为 2164。CLI help 进程耗时 251.6ms。
提取缓存包含 1,905,152 字节的 `raylib.dll`。
证据：`tmp/p5-rel/publish-smoke-d17f152/smoke.json`、`run-1/page-002.png`、`run-2/page-002.png`；
PE GUI 子系统、DPI manifest、无开发 PATH、错误路径日志均通过。这是功能冒烟及两次观测，不是严格的冷启动基准。

初轮 dd4a70d 不启用 ReadyToRun 的同源对照也通过：首帧初始化 **1233.4 / 1329.6ms**，三页流程
**30.922 / 31.377s**，CLI help 226.3ms；见 `tmp/p5-rel/no-r2r-smoke/smoke.json`。
样本很少，不能把这些数值外推成通用性能比例。

最终发布包包含 `main@84fce65`（追加 P4-ACC），代码合并提交为 `504caaa`：
**Player 37,905,097 字节，CLI 91,654,383 字节**。产物仍位于 `tmp/p5-rel/publish/`，
SHA-256 见该目录 `manifest.json`；Player 裁剪与 ReadyToRun 配置相同。
最终干净目录两轮冒烟均通过：首帧初始化 **2387.0 / 1216.1ms**，完整三页流程 **32.271 / 31.848s**，
虚拟时间均为 23968ms，首句差分文字像素均为 2164；CLI help 537.3ms。
证据为 `tmp/p5-rel/publish-smoke-84fce65/smoke.json`，同目录含首句截图、错误路径日志及干净 EXE 副本。
PE GUI 子系统、DPI manifest、反射命令发现与原生解包检查全部通过。首轮与自动化测试存在并行负载，
这些时间是功能冒烟观测，不用于判断相对旧版本的启动性能变化。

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

### 交给用户统一实机验收包的最小实验

以下只是实验设计，本任务未执行原版游戏、真实 IME、音频设备对照或跨显示器实验。
协调者将它们并入统一验收工具，用户操作后回传日志和截图；可见 Player 始终带自动退出上限。

| 编号 | 准备与步骤 | 记录内容与可区分的结果 |
| --- | --- | --- |
| REL-M1：DPI / 全屏 / 缩放 | 两台显示器分别 100% 与 150%/200%；Player `--timeout-ms 30000 --wall-timeout-ms 45000`；拖动跨屏，依次 F11、Alt+Enter、Ctrl+Plus/Minus，并点击同一菜单及编辑框 | 记录 HWND 客户区、framebuffer、GetWindowScaleDPI、Viewport、逻辑鼠标位置、全屏前后尺寸；截图文字和 IME caret。正确结果为逻辑位置不变、无二次放大、返回原尺寸；异常分为 bitmap 模糊、命中偏移、缩放重复、候选位置偏移 |
| REL-M2：离焦与 LPB 开关 | 用户在官方工程制作仅 StopOnDeactive 不同的两份构建，在原版副本与 Player 各播放一段有声音/渐显的内容，失焦 5 秒再返回；Player 分别 project/pause/continue | 保存两份 LPB 的字节差分以定位未知字段；记录切换时间、前后文字/动画帧、可观测音频或录音，Player 另记 VM/音频位置。开关 1 应冻结且恢复不补跑，0 应继续；区分声音独自继续、恢复跳帧、输入捕获残留 |
| REL-M3：原生光标热点 | 原版副本与 Player 的系统菜单/存读档界面，在不同 DPI 下将 hand.cur 移到菜单边界，再移到标题栏；全部点击由用户完成 | 截图须包含系统光标（GPU 游戏截图不含光标）；记 CursorSource、原生 cursor handle/hotspot、屏幕和逻辑坐标。区分正确手形/箭头切换、热点偏移、缩放差异和离开控件后未恢复 |

完整存档与原版的双向互通、现代 IME 组字、音频设备差异的其它项目沿用各模块文档，不以本任务的
隐藏窗口/Unicode 提交测试代替实机结论。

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

## 5. 两款工程验收

场景文件位于 `build/scenarios/`，最终证据位于工作区 `tmp/p5-rel/scenarios/84fce65/<场景名>/`。
手册/任务里的名称与 LPM 的命名项不完全一致：mes-control 的可点击名实际为「はじめから」、
「続きから」、「シーン回想」，画面可显示「初めから」「つづきから」「回想モード」。场景以命名项为准。

最终使用上述裁剪 + ReadyToRun **发布 EXE** 执行，三个外部资源路径保持只读，SoundFont 为工作区
`tmp/soundfonts/GeneralUser-GS-1.471.sf2`。`suite.json` 汇总 10 个场景：**9 通过、1 失败**，
无进程 watchdog 强制终止。场景通过只说明步骤条件通过，画面缺口仍列在下一节。

| 场景文件 | 实际覆盖 | 结果与主要截图 |
| --- | --- | --- |
| `sample-story` | 标题 → スタート → 首句 → 第一个地图选择 `00` → 继续 → SAVE 第 8 槽，编辑备注 → 返回标题 → LOAD 第 8 槽 → 尝试继续 | 第 36 步失败（索引从 0 开始）；`first-dialogue.png`、`first-choice.png`、`save-confirm.png`、`saved-slot.png`、`title-return.png`、`failure.png` |
| `sample-recollection` | 标题 → シーン回想 → 回想菜单 → タイトルに戻る | 通过；`scene-recollection.png`、`title-return.png` |
| `sample-settings` | システム → テキスト設定 → 通常テキスト速度 → 实际拖动滑块 → 返回标题 | 通过；`settings-before.png`、`settings-after.png`、`title-return.png` |
| `sample-password` | パスワード → 点击 Edit → Unicode 提交/全文断言 → キャンセル → 标题 | 通过；`password-entered.png`、`title-return.png` |
| `official-story` | はじめから → 对话 → 学校/玩具屋等选择 → 学校 → 继续 | 通过；`dialogue.png`、`choice.png`、`continued.png` |
| `official-continue` | 続きから → 第 1 槽 → 实际点击确认 → 原版「無論！」存档恢复 → 推进至地点选择 | 通过；`load-confirm.png`、`loaded.png`、`loaded-continued.png` |
| `official-cg` | ＣＧモード → 等缩略图准备完成 → 右键返回标题 | 输入流程通过，缩略图异常；`cg-mode.png`、`title-return.png` |
| `official-recollection` | シーン回想 → 回想列表 → 右键返回标题 | 输入流程通过，缩略图异常；`recollection.png`、`title-return.png` |
| `official-options` | オプション → 实际选项菜单 → Escape → 菜单消失断言 → 标题 | 通过；`options.png`、`title-return.png` |
| `sample-toolbar` | 页完成回调 → 稳定等待 → LOAD 悬停/离开 → 下一页重复 → F6 本地化面板 → F10 布局 → 返回 | 通过；14 张截图及逐项控件状态，详见 REL-07 |

样例 SAVE 会先出现「セーブメモ」输入框，保存后仍停留存档列表，需要右键返回；返回标题的确认是
普通「タイトルに戻る」菜单，LOAD 确认才是「ダイアログOK」。CG 模式的命名菜单出现时缩略图准备
仍可能运行，过早右键会被准备阶段消耗。因此脚本使用真实名字、状态后置断言和有限准备等待。
早期脚本定位过程保留在 `tmp/p5-rel/scenarios/iterations/`，旧 dd4a70d 基线在 `scenarios/final/`，
上一轮 P4-FX + P5-L10N 基线在 `scenarios/d17f152/`；它们不计入上述 84fce65 最终结果。
本轮合入 P4-ACC 后重新发布并重放全部 10 条场景，REL-01–07 的失败位置、几何和工具栏时序均复现。
最终构建、两轮测试、发布清单、冒烟和场景报告的索引为 `tmp/p5-rel/validation-summary.json`。

### 构建与测试（合并后）

基线为 `main@84fce65`，合并提交 `504caaa`，在 `wt/p5-rel` 执行。`LM_TEST_OUTPUT`、`LM_EVIDENCE_DIR`、
`TEMP/TMP` 都指向工作区 `tmp/p5-rel/` 的各轮子目录。

| 命令/环境 | 结果 | 日志（`tmp/p5-rel/` 下） |
| --- | --- | --- |
| `dotnet build` | 0 警告、0 错误 | `build-84fce65.log` |
| 三资源变量 + `LM_GPU_TESTS=1` + 指定 GeneralUser-GS 1.471，`dotnet test --no-build` | 430 通过，0 失败，0 跳过；362.0 秒 | `test-all-84fce65.log` |
| 清除上述五个变量，`dotnet test --no-build` | 361 通过，69 跳过，0 失败；8.1 秒 | `test-no-resources-84fce65.log` |

上一轮 d17f152 的 418/350 通过记录保留在 `*-l10n-final.log`；本轮新增 P4-ACC 的 12 项用例，
其中 1 项受样例资源环境变量门控。测试期间曾并行发布/运行场景，墙钟耗时只用于本次执行记录。

新增测试覆盖 JSON 默认值/错误字段、每步时钟、自动推进停止、失败/阻塞报告、拒绝读档、
旧参数别名、暂停恢复时间线、LPR 失焦策略、DPI 缩放几何，以及隐藏 Windows 标题、全屏往返、
CUR 成功/失败缓存和恢复。本地化合并后增加统一选项/动作 JSON、场景每帧只经过一次覆盖层过滤、
F6/F10 不穿透游戏的回归。没有运行原版游戏、桌面自动化或手动修改游戏素材。

复现时在本 worktree 设置资源环境变量后执行：

```powershell
$out = '../../tmp/p5-rel'
$env:LM_SAMPLE_GAME = 'D:/OpenSourceProjects/livemaker_player/exapmle/G-RJ124341-Ver1.07'
$env:LM_SAMPLE_EXTRACT = 'D:/OpenSourceProjects/livemaker_player/tmp/game_pylm'
$env:LM_OFFICIAL_DIR = 'D:/OpenSourceProjects/livemaker_player/tmp/official'
$env:LM_GPU_TESTS = '1'
$env:LM_SOUNDFONT = 'D:/OpenSourceProjects/livemaker_player/tmp/soundfonts/GeneralUser-GS-1.471.sf2'
$artifacts = [IO.Path]::GetFullPath("$out/replay-tests")
New-Item -ItemType Directory -Force $artifacts | Out-Null
$env:LM_TEST_OUTPUT = $artifacts
$env:LM_EVIDENCE_DIR = $artifacts
$env:TEMP = $artifacts
$env:TMP = $artifacts
$env:HTTP_PROXY = 'http://127.0.0.1:10808'
$env:HTTPS_PROXY = $env:HTTP_PROXY
dotnet build
dotnet test --no-build
./build/publish.ps1
./build/smoke-publish.ps1 -PublishDirectory "$out/publish" -OutputDirectory "$out/replay-smoke" -Runs 2
./build/run-scenarios.ps1 -Player "$out/publish/LiveMaker.Player/LiveMaker.Player.exe" -OutputDirectory "$out/scenarios/replay"
```

无资源轮次清除 `LM_SAMPLE_GAME`、`LM_SAMPLE_EXTRACT`、`LM_OFFICIAL_DIR`、`LM_GPU_TESTS`、
`LM_SOUNDFONT` 后再次执行 `dotnet test --no-build`。场景整套退出码 1 对应报告中的真实失败，不能据此
丢弃其余场景的结果；以 `suite.json` 和各自 `result.json` 核对。

## 6. 已知问题

表中原始现象来自 P5-REL，旧证据相对于 `tmp/p5-rel/scenarios/84fce65/`。
REL-02～06 已由 P5-FIX 修复/核实；下表标注的新证据相对于 `tmp/p5-fix/scenarios/`，
根因、来源和实机对照设计见 [captions.md](captions.md)，重跑结果见[第 7 节](#p5-fix)。

| 编号 / 优先级 | 场景、步骤与现象 | 证据 | 疑似区域 / 建议 |
| --- | --- | --- | --- |
| REL-01 / 已修复（P4-ACC2） | 原84fce65在 `sample-story` 第36步的 `セーブ.lsb:46 [pc=39]` 数组越界；修复版真实往返38步全部通过 | 旧证据保持；新证据 `tmp/p4-acc2/scenarios-final/sample-story/` | 根因是GameSave在活动事件内部过早提交，读档回调删菜单后又执行保存事件尾部；现移到自然调度出口。详见COMP-ACC2-02 |
| REL-02 / 已修复 | 原 CG/回想缩略图宽仅 0.453/1.418px；现为 **116×89 / 363×101** | 新 `official-cg/cg-mode.png`、`official-recollection/recollection.png`、`geometry.json` | 空名称表达式被转成共同名称 `"0"`，两轴匿名 PropMotion 互相替换；改为空串缺省值。原有 256↔1.0 换算正确 |
| REL-03 / 已修复 | 原 Caption 零宽并逐字换行；官方 LOAD 说明现为 **135×18**，保存备注/密码标题均可见 | 新 `official-continue/load-confirm.png`、`sample-story/save-confirm.png`、`sample-password/password-before.png` | Caption 自然尺寸用于 VM 查询和呈现，取消伪造 1px 换行/零宽裁剪，保留显式/祖先 clip |
| REL-04 / 已修复 | 页码现为 **1/2**；状态栏 HP/MP 高 **26**、MP top=**27**，字图恢复 | 新 `official-cg/cg-mode.png`、`sample-story/first-choice.png` | CGCaption 原来误走 TTF 且把 atlas 高度 104 当组件高度；现按字格裁片。页码另因源码 Plus 被折叠到字符串目标而算出 `"10"`，已按原生 IR 保留计算→赋值边界 |
| REL-05 / 已核实 | 原生槽位只保存 `mem:__workscr.gal` 引用，没有像素；加载回调清理菜单后正常续行 | 新 `official-continue/result.json`、`loaded-continued.png`；`tmp/p5-fix/tests-all/native-resources/restoration.json` | 记入 `resourceNotices/restored-transient-missing`；本槽位无需重建，未用当前标题截图冒充保存时背景。其它游戏持续依赖瞬态图仍需对照 |
| REL-06 / 已分类 | 三条已证实缺失可选层仍保留 Missing；空槽缩略图改为独立说明 | 新 `sample-recollection/result.json`、`sample-story/result.json` | 仅模板路径且对应 GAMESAVEDATA 不存在时记 `empty-save-thumbnail`；已占用槽位缺图/其它路径/坏文件仍为实际失败，无路径改写 |
| REL-07 / 已核实状态 | 样例页完成快照中工具栏全空白，随后恢复文字 | `sample-toolbar/page-003.png` → `next-page-boundary.png`、`hover-load.png`、`unhover.png`，详见下表 | 根因是脚本暂时禁用全部项，绘制 `小ボタン無効.gal`；稳定截图与页完成回调截图应分别解释 |

### P4-ACC2 续验收：REL-01及场景覆盖率

在合并 `main 176ed60` 后完成REL-01修复，并合并 `main fb3c369` 的P5-FIX后，使用 `build/run-scenarios.ps1 -Coverage` 重放原有全部10个场景：
**10通过、0失败、0 watchdog**。样例主流程38步含保存第8槽、返回标题、读取确认及后续推进，错误数组访问不再出现。
产物在 `tmp/p4-acc2/scenarios-final/`，逐项退出码和耗时见 `suite.json`；场景步骤及截图条件未改写。
REL-02–06沿用P5-FIX的修复及诊断分类；输入步骤通过不等同于原版视觉一致。

Player新增 `--coverage` 开关，将与CLI trace相同的 `VmCoverageReport` 放进结果JSON的 `coverage` 字段；
分母枚举完整VFS脚本而非仅已加载脚本。批量脚本的 `-Coverage` 负责传入该开关。
CLI字段为PascalCase、Player字段为camelCase，合并工具在属性名层归一，不改变脚本/页段键。
最终动态/冒烟/静态结果及测试数字见 [`../research/phase4-acceptance.md`](../research/phase4-acceptance.md#8-p4-acc2逐脚本冒烟与最终验收)。

### REL-07：工具栏多时刻核对

`sample-toolbar.json` 启用 `capturePages`，保留与旧 `page-003.png` 同一时机的页完成快照；
同时在等待、悬停、离开和下一页截图。报告内每张图的 `controls` 是其对应时刻的不可变状态。
以下为虚拟毫秒，全部工具栏动画帧均为 **0**，菜单阶段一直是 **Open**：

| 时刻/截图 | Enabled 项 | Active 项 / 状态图 |
| --- | --- | --- |
| 21872 `page-002.png` | 0/7 | 无；全部 `小ボタン無効.gal` |
| 21920 `page-boundary.png` | 6/7 | 无；AUTO/SAVE/LOAD/SISTEM/LOG/CLOSE 已换回各自 B 图 |
| 22976 `settled-outside.png` | 6/7 | 鼠标在逻辑 (0,0)，文字仍正常 |
| 23232 `hover-load.png` | 6/7 | 仅 LOAD 切 `小ボタンロードA.gal` |
| 23488 `unhover.png` | 6/7 | LOAD 回 `小ボタンロードB.gal` |
| 25392 `page-003.png` | 0/7 | 无；全部禁用图，复现协调者给出的空白现象 |
| 25424 `next-page-boundary.png` | 6/7 | 无悬停即恢复，距页完成快照 32ms |
| 26464–27552 下一页稳定/悬停/离开 | 6/7 | 持续正常，悬停只改变 LOAD 的 A/B 图 |

SKIP 保持禁用，符合未读状态。这里观察到的是状态切换，不是 GAL 动画逐帧补字；悬停没有决定其它
按钮的可见文字。依据为实际截图、状态源/帧号，以及样例
`メッセージボックス/プレビューメニュー処理.lsb` 第 147–175 行的 SetEnabled 条件（消息光标、
文本停止、已读、选项和历史状态）。静态摘录在 `tmp/p5-rel/toolbar-sources.json`，汇总在
`tmp/p5-rel/scenarios/84fce65/toolbar-state-summary.json`。该时序结论限于本播放器的这两页，不冒充原版帧级对照。
最终 84fce65 与 d17f152 的 `page-003.png`、`next-page-boundary.png`、`hover-load.png`、
`localization-panel.png`、`overlay-return.png` 的文件 SHA-256 全部一致；记录见同目录
`toolbar-image-comparison.json`。旧汇总 `tmp/p5-rel/toolbar-state-summary.json` 对应 d17f152 轮次。

发布边界：CLI 裁剪仍因反射发现失败而关闭；LPB 离焦设置映射未确认。实机 DPI、光标热点、真实 IME、
音频设备及原版存档互通按第 2 节与相关模块文档交给统一用户验收包。

<a id="p5-fix"></a>
## 7. P5-FIX 修复验收（2026-11-14）

代码提交 `93d9b63`、`3113347`、`ed96fff`、`ee3866c`。在 `wt/p5-fix` 执行 `git merge main`，
最新 main 为 `176ed60`，返回 Already up to date；随后执行下表检查。文档追加不改变受测二进制。
证据均位于 `tmp/p5-fix/`。

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| 合并后 `dotnet build` | **0 警告，0 错误** | `build-merged.log` |
| 三资源环境变量 + `LM_GPU_TESTS=1` + GeneralUser-GS 1.471，`dotnet test --no-build` | **443 通过，0 失败，0 跳过**；362.041 秒 | `test-all.log`、`tests-all/` |
| 清除三资源变量、GPU、SoundFont，`dotnet test --no-build` | **370 通过，73 跳过，0 失败**；9.696 秒 | `test-no-resources.log`、`tests-no-resources/` |
| `build/run-scenarios.ps1` 全量 | **9 通过，1 阻塞**；无 watchdog 超时 | `scenarios/suite.json`、`scenarios/summary.json` |
| 原文/简体中文各运行到第 3 页 | 两者退出 0；状态栏 270×74、幸运字图 36×40 裁区 RGBA 字节均完全相同 | `luck-{original,zh-Hans}/page-003.png`、`luck-comparison.json` |

新增 13 项回归（Theory 展开计数）：匿名两轴、算术/赋值、自然文字尺寸、字图几何与对齐、实际状态栏、
资源分类/缓存与原生槽位、GPU 文本像素与 atlas 裁片、官方 CG 终态。所有测试/场景均自动退出隐藏窗口。
全资源测试期间并行运行场景和两次语言截图，耗时仅作此次记录。

### 十个场景逐项结果

每个场景的完整步骤、bounds、来源位置及截图清单见 `scenarios/<名称>/result.json`。

| 场景 | 通过步骤 / 总步骤 | 结果及重点观察 |
| --- | --- | --- |
| `official-cg` | 7/7 | 通过；缩略图 116×89、页码 1/2，正常回标题 |
| `official-continue` | 13/13 | 通过；LOAD 说明 135×18，原生续行/地点选择完成；仅一条 restored-transient-missing 说明 |
| `official-options` | 7/7 | 通过；选项界面往返，无 Missing |
| `official-recollection` | 7/7 | 通过；首缩略图 363×101、页码 1/3，正常回标题 |
| `official-story` | 10/10 | 通过；主流程与选择，无 Missing |
| `sample-password` | 10/10 | 通过；密码说明/输入/取消均正常 |
| `sample-recollection` | 6/6 | 通过；保留三条已知可选层缺图 |
| `sample-settings` | 14/14 | 通过；设置操作/往返，无 Missing |
| `sample-story` | 36/38 | REL-01 仍阻塞：第 36 个零基步骤在读档后 Faulted，`Array index out of range`；地图/状态栏/备注/保存/回标题截图已修复 |
| `sample-toolbar` | 29/29 | 通过；禁用/恢复/悬停/覆盖层往返正常，保留三条已知可选层缺图 |

`sample-story` 的槽位 8 已成功写入独立 save.dat。此轮空槽预览 4、7、10 进入
`resourceNotices/empty-save-thumbnail`，不再混入 Missing；实际三条缺层保留。
`sample-story` 的数组越界由 P4-ACC2 负责，本分支没有修改其存档/调用帧缺陷。

### 原版对照边界

画面修复已有 Player 像素和实际场景证据；原版的精确 TTF 基线、字图边界、未知字符/尾空行及
加载时瞬态背景的逐帧差异仍交统一实机包。最小实验 FIX-VIS-01～03、FIX-SAVE-01 见
[captions.md §4](captions.md#4-交给统一实机包的最小实验)。IDA 分配会话不可用，查询及保存失败已记录，
本轮没有新的 IDA 地标。
