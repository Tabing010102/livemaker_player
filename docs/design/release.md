# Windows 发布、窗口与场景验收

## 1. 发布入口

[发行步骤](../../README.md#run-and-publish)：`build/package-dist.ps1` 发布 win-x64 用户 ZIP、同提交项目源码 ZIP、对应 FFmpeg 源码 ZIP、清单与 SHA256SUMS，同址提供。用户无需 SDK。包不含游戏、字体或系统 `gm.dls`；给底层 `build/publish.ps1` 可选 SF2 时必须同时给 `-SoundFont` 和 `-SoundFontLicense`。

- 默认 R2R 自包含单文件、内嵌调试符号。`raylib.dll` 随 Player EXE 旁置；CLI 没有需要解包的原生依赖。两个宿主都不向 `%TEMP%\.net` 解包。`-NoReadyToRun` 仅关预编译。Player 可裁剪，CLI 靠 `Assembly.GetTypes/Activator.CreateInstance` 发现命令，必须不裁剪。`-NativeAot` 只对 Player，需要 Windows C++ 工具链。
- FFmpeg 8.1.3 的 avcodec-62、avformat-62、avutil-60、swresample-6、swscale-9 五 DLL 置于 bundle 外 `media/`。具名导出/强类型委托和静态 AVIO 回调支持裁剪/AOT。AutoGen 的 MIT 声明、各库实际版本/configure/许可、源码签名、工具链运行库源码与构建脚本随发行，见[锁](../../build/dist/ffmpeg/lock.psd1)及 [D-P6-DIST-01](../decisions.md#d-p6-dist-01)。
- `smoke-publish.ps1` 针对默认包：干净目录只拷两 EXE 和 `raylib.dll`，空 `DOTNET_ROOT[_X64]`、系统 PATH，核 CLI help、GUI/PerMonitorV2、错误路径退出1、首句/下一页文字像素及未创建 bundle 缓存。`--media-probe` 验发行版 PCM/图像；GPU 与系统字体仍需本机提供。
- WinExe 默认写 `data/logs/player.log`（`--log` 可改）；异常、VM fault 或目标未完成退出1。无正时限交互 VM fault 在销毁游戏 HWND 前显示一次含原因/日志的中英框，自动化写 report（[D-P6-RJ035854](../decisions.md#d-p6-rj035854)）。

<a id="data-paths"></a>
### 数据目录与文件写入点

每游戏存档位置由 `--save-dir`、`--save-mode`、`LM_DATA_DIR` 隔离规则、单游戏设置和全局设置按此顺序决定。默认交互模式是 `game-data`；设置 `LM_DATA_DIR` 且没有命令行覆盖时强制使用 `player-data`，避免测试、场景和 trace 向只读游戏目录写入。目标不可写时记录 Warn 并回退到 `%LOCALAPPDATA%/LiveMakerPlayer/saves/<hash>/`；普通交互启动显示一次系统警告，自动化、隐藏、场景、测试和离屏运行只写日志。

| 模式 | 每游戏数据根 | save.dat | `save:` 资源和导出 |
|---|---|---|---|
| `game-data` | `<GameDir>/lmplayer_data/` | `lmplayer_data/save/save.dat` | `lmplayer_data/save/` |
| `player-data` | `data/saves/<hash>/` | 同根目录 | 同根目录 |
| `game-native` | `<GameDir>/lmplayer_data/` | `<GameDir>/save.dat` | `lmplayer_data/` |

VFS 枚举和 loose 覆盖解析始终排除 `lmplayer_data`、当前每游戏数据目录和存档目录；快照哈希也跳过这些 Player 文件，因此保存、截图、缓存和快照不会改变游戏资源身份。

以下 `data/` 原为 `%LOCALAPPDATA%\LiveMakerPlayer\`，现以 `LiveMaker.Player.exe` 所在目录为准，不随工作目录变化。只有 `lmplayer` 位于 `tools/` 且上一级有 Player EXE 时才与其共用 `data/`；单独放置的 CLI 使用自己旁边的 `data/`。macOS 的 Player 与 CLI 不写入程序目录（app bundle 带签名，更新时整体替换），`data/` 即 `~/Library/Application Support/LiveMakerPlayer/`。开发/测试可用 `LM_DATA_DIR` **直接指定数据根的绝对路径**（不再追加 `data`）。测试和场景运行器使用自己的证据目录。

| 写入者与时机 | 默认位置、内容与覆盖方式 |
|---|---|
| 启动器；普通游玩开始/结束、删除最近条目 | `data/recent-games.json`。打开后取消不会截断上次游戏日志；启动器诊断按需追加。 |
| F3 调整全局设置；主动改本游戏窗口、F6 译包来源/所选语言、F8 字体/字号 | `data/settings.json`；每游戏 `player-settings.json` 位于当前模式的数据根。设置、最近列表及索引用同目录唯一临时文件替换，预览/取消不落盘。 |
| VM 游戏存读、持久变量/已读/DB、`save:` 资源、正常退出；CLI `trace` | 按上表的当前模式写入；`--save-dir` 直接改每游戏目录。VF 写入的暂存文件与目的文件同目录；游戏随附 `save.dat` 只读。[哈希与存档](save.md#cabinet目录与截图)不变。 |
| 系统字体索引；F12、`shot`、打开截图目录 | 当前模式数据根的 `cache/fonts-v2.json`（`--font-cache` 可改）和 `screenshots/shot-*.png`。F3 另存/`shot PATH` 用所选路径。变量修改器的快照、锁、撤销和窗口过滤在内存，命令回显走普通日志。 |
| 脚本 `CopyFile` / `ExtractFile` 的物理导出、`SetWallPaper` | 限当前模式的数据根；壁纸在该根 `wallpaper.bmp`。`mem:` 只在内存，`save:` 进当前模式的 Player VF。壁纸样式和平铺写 `HKCU\Control Panel\Desktop`，再调用 `SystemParametersInfoW` 应用壁纸。 |
| Player 标准流、诊断、F3 的 `perf record` | 启动游戏覆盖 `data/logs/player.log`，UTF-8、默认 info；`--log FILE` 改位置。录制在**实际日志目录**的 `perf/*.jsonl`；`--perf-log FILE` 单列输出。 |
| 自动化场景、演示、离线媒体探针 | `--captures` 写 PNG（含失败帧），`--report` 写结果，场景 save 在当前模式数据根写状态断言 JSON；demo 的 `--screenshot`、`--media-probe FILE OUTDIR` 使用指定目的地。FFmpeg 播放直接读 VFS；MIDI 转换、PCM/视频缓存、进程私有字体和 GPU 图集均不写临时媒体。 |
| CLI 离线产物（不是 Player 运行数据） | `extract`、`script-map`、`export-vntt`、`render-names`、验证/冒烟/比较/选槽命令、trace 系列的覆盖/路线/探索报告都写命令选定的文件或目录。`gal2png` 省略输出时按输入推导相邻 PNG/`-png` 目录；`import-vntt` 省略 `--output` 时回填选定语言包。`help/version/info/list/dump-lsb/survey` 仅写标准流；重定向目标由调用者打开。 |

首次创建数据根时只从旧位置复制 `settings.json`、`recent-games.json` 以及 `saves/*/` 下除 `cache/` 和 `*.tmp` 以外的全部文件（`save.dat`、`player-settings.json`、`screenshots/`，以及游戏脚本自己写在存档目录里的备份、导出和壁纸图）；日志、字体索引和中断的临时文件不迁移。先在同级临时目录完成扫描与复制，再改名发布。单项不能读取时跳过并汇总；已有数据根（即使为空）不再导入。不可创建/不能写入时退回旧位置。原始文件始终保留。见[工程决策](../decisions.md#d-data-paths)。

Windows 文件对话框/Explorer 的最近位置与 Recent 链接、桌面主题的壁纸缓存、输入法和显卡驱动的字体/着色器缓存由系统或驱动管理；`OpenUrl` 调用的浏览器也有自己的配置。这些不属于 Player 持久数据，不能用工作目录没有新文件推断整台机器没有系统写入。

## 2. 窗口外壳

LPB ProjectName / LPR Title 为空回退 `LiveMaker Player`；译包可覆盖基础标题。F11/Alt+Enter 与 `@FullScr` 同步当前屏无边框全屏，退出恢复窗口；Ctrl+主键盘 ± 调 50/75/100/150/200%，`--width/--height` 可覆盖初始客户区。逻辑尺寸、信箱和命中统一用 Viewport。PerMonitorV2（回退 true/pm）、asInvoker、长路径、HighDpiWindow，按 framebuffer/client 换算字体与 IME caret。

`PR_CURSOR` 优先于 `@Cursor`，空用系统箭头（`calc/graphic/interface/text.html`、模板 `hand.cur`）。VFS 内存构造 RT_CURSOR，用 `CreateIconFromResourceEx` 保热点，`WM_SETCURSOR` 只改客户区；退出悬停恢复，关闭销毁。`--inactive project` 按 LPB v113+ Flag3 或 LPR StopOnDeactive；pause/continue 可覆盖。暂停冻结时钟/音频，恢复不补跑；隐藏、虚拟或脚本驱动继续。REL-M1/M2/M3 的 DPI、离焦、光标对照见[实机索引](../verification/README.md#实验索引)。

## 3. 集中的命令行注册表

`PlayerCommandLine` 按 `PlayerOption` 统一名称、别名、说明、解析；`LocalizationPlayerOptions.TryParse` 用同一表，动作 JSON 源生成、字段忽略大小写。完整选项见 [Player options](../../README.md#player-options)。`--timeout-ms`（旧 `--exit-ms`）交互默认不限、自动化默认60000、0关闭，场景用自己的时限；`--max-frames/--frames`、`--click-interval-ms/--click-ms`（默认160）、`--captures/--capture-dir`、`--capture-at-ms/--capture-times`、`--stop-after-pages/--exit-after-pages` 兼容，`--screenshot-ms` 拍后退出。

`--midi-bank auto|system|none|FILE`：auto 依次试 `--soundfont FILE` 或 `LM_SOUNDFONT`、Player `soundfonts/*.sf2`、游戏 `soundfonts/*.sf2`、游戏根 SF2、系统 `gm.dls`，最后静音。每目录序数排序、同路径去重，不搜工作目录；坏库记原因继续。system/FILE（SF2/DLS）失败即静音。`--no-audio` 是所有格式离线时钟，不等于禁 MIDI 库。

## 4. JSON 场景格式 v1

```json
{"version":1,"name":"dialogue","timeoutMs":90000,"stepTimeoutMs":20000,"steps":[
  {"action":"click","target":"スタート"},
  {"action":"advance","text":"用意はよろしいですか"},
  {"action":"capture","name":"dialogue"}]}
```

`LiveMaker.Player.exe <游戏> --scenario flow.json --captures <目录> --report result.json --log player.log` 隐含 hidden/virtual-time/no-audio，不能混 auto-click 或 FrameDriver。JSON 拒未知字段，缺字段保默认；总600000ms、单步20000ms、墙钟120000ms（`--wall-timeout-ms`）。每帧输入先过本地化过滤，下/上分帧。每四个虚拟帧交换、截图强制绘制；`capturePages:true` 另取页完成时的原快照。

| action | 参数和判定 |
|---|---|
| click / move / drag | `target` 为组件或 LPM **命名项**（支持 `prefix:true`、原始 `index`），或逻辑 `x/y`；`button:left/right`。等转场结束并经真实前景/遮罩命中。drag 以 `fraction:0..1` 按住滑块再释放。 |
| key / text | Enter/Escape/Space、方向、Home/End/PageUp/PageDown、Tab/Backspace/Delete、F6–F11、字母数字与 Ctrl/Shift/Alt；text 经 SceneInput 提交 Unicode 给焦点 Edit，不模拟组字。 |
| wait / advance / assert | `ms` 本步相对时间、`page` 全局完成数、`text` 子串、`target/component/menu:true`、`slot/caption` 的非空标题与子串须同时满足。advance 等待中按 `intervalMs`（默认160）推文字，不代选分支；assert 立即查，可指定 visible、property/value 等。[恢复断言](save.md#p5-saveflow恢复时序与流程矩阵)。 |
| save / load / capture | `slot`、保存需 `caption`；这是宿主检查点，游戏真实存读靠 UI 点击。capture 的 `name` 不带目录/扩展名，输出 PNG。 |

报告按步列 passed/failed/blocked、虚拟时间、PC/正文、命中索引与几何、菜单 enabled/visible/active/settled/状态图源/动画帧、截图、localizationChanges、异常和未实现项。失败取 `failure.png`、退出1；未到达不算通过。

<a id="route-preparation"></a>
### 合法路线与准备缓存

- [路线 JSON](../../build/routes) 的 steps 优先于重复规则 rules；只允许玩家可做的选择/点击/按键/提交，wait/stop/watches 只读，不能写变量、求表达式或跳转。未知菜单列候选并失败。`run-playthroughs.ps1` 默认官方路线；样例用 `new-sample-routes.ps1` 生成四条，再给 `-RoutesDirectory`、`-Filter 'sample-*'`。正式 `--fresh` 新存档目录，不导入随游戏 Status；种子 1280127745、16ms 帧，`--fast` 用合法 CTRL/瞬显。600万指令基线是普通文字时序、50ms 点击，不能与 fast 混比。
- `slot` 在动作被接受后的稳定帧采样；菜单确认回调可能仍活动。`--route-until ID` 截前缀；`--load-slot N --route-after ID` 是研究续跑，时钟/新增计数从本次启动，不计入 fresh 路线并集。
- [场景执行器](../../build/run-scenarios.ps1) 的 `prepareRoute/prepareUntil/prepareVariant` 先重放 CLI，默认并发2、每条1800s；Player 串行、每阶段180s，各进程外限再加15s。`-Cli` 优先，否则 Release 运行配置齐且 EXE/DLL（含 Core/Media）均不旧于 Debug 才优先；runtimeconfig 时间戳不判新旧。Player 默认本树 Debug。`-SampleGame`/`-OfficialDirectory` 默认对应 `LM_*`，`-Filter` 按不含扩展名的场景名。`-OutputDirectory` 用新的工作区临时目录；`-PrepareConcurrency`/`-PrepareWallSeconds`/`-WallSeconds` 可调。
- `-CacheDirectory` 默认从 git common directory 定位到工作区 `tmp/p6-play/scenario-cache-v1`。键含规范 JSON（字段排序、数组保序）、prepareUntil、固定 trace 参数、CLI 全输出目录及游戏入口/全目录的逐文件 SHA-256；每次重算，重放用路线快照，发布前复核。成功退出、路线完成、无 VM 异常/语义 unimpl 且有 save.dat 才发布：先完整新代次，再原子切换 manifest；读取复核每件哈希。损坏/缺件视作未命中；`-ForcePrepare` 失败则该场景失败、旧成功代次仍可读。旧代次保留供并发读，可删整个缓存重建。
- 每个 Player 取独立存档副本，仅 `restarts` 与前阶段共用；**不缓存输入、断言、截图或场景结果**。`suite.json` 逐场景列 Preparation，`preparation.json` 记键与报告来源，`timing.json` 记耗时/预算/命中；命中 `Preparation.WallMs=0`，哈希/复制计入整套准备时间。`-Coverage` 增加 Player 覆盖，CLI 准备始终记录；汇总归一 PascalCase/camelCase 字段，不改键。`test-scenario-preparation.ps1` 核失效、损坏和隔离。

<a id="route-checkpoints"></a>
### 检查点与覆盖边界

`script-map` 的 VFS 分支图是静态线索。官方 `00000048`：学校传单→商店街/玩具屋硬币→神社招募ネルネ→電気街→公園；PC35 置 scope3 `ステータス１回目クリア`，39:0..5 短结局；新周目公园「もうちょっと公園で休む」→43:0..55、PC78 片尾。官方槽10/20/23 分别短/长/回标题。样例 `000030CF`：

| 结局 | 分支 → 证据 |
|---|---|
| 真 / 普通 | PC385 聖性≥90「自分がデメアになる」→422/425（シナリオ=150、回想51）；386「答えられない」→436/439（120、回想50）。 |
| 堕落 / 生贄 | PC387 聖性≤40「拒否して戦う」；589 リィン战胜→616 回想52，败→659 回想53。返回后 `[50..53]` 对应 10/10/1/10，门槛≥1。 |

样例槽1/2 初始神殿/聖域、3 世界、4～7 妖精丘出口/港町/盗賊街道/聖都、8/9 地下南/中央、14～19 北洞/神殿/最终聖域/整备/池/BOSS、29 生命之火；20 末分支、21 解锁、22 标题。真另24 聖性，堕落25～27 冰技/两瓶 Elixir。应在 `【ストーリー/NPC】` 滚两次 PageDown 核目标实际可见并冷重启。`00002FC3`→`0000395F` 战败重置有诊断续档，不计主结局；`00002814` 冰眠仅静态入口。

正式覆盖只并六条 fresh 报告的 `Coverage.PageSegments.Executed.Keys`（脚本@TextIns PC:显式段号），与同资源 Available.Keys 比；`DisplayedPages` 含重复/续档累计、`NewPages` 只计本次。官方并328/364段，样例2,203/9,279段；零命令/函数/事件缺口不等于零资源诊断或原版画面相同。六主结局不代表支线、失败或全部脚本，原版重存另见 [PLAY-M1/M2](../verification/README.md#实验索引)。

<a id="p5-fix"></a>
**场景差异**：REL-01 存档的自然提交出口见 [COMP-ACC2-02](../compatibility.md#comp-acc2-02)；REL-02～06 见[字图/临时图](captions.md)；REL-07 工具栏须分开拍页完成与稳定等待（COMP-REL-02）。
