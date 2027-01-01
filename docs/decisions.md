# 工程决策

本文记录现行选择、理由和取代关系；原版行为及可信度查[兼容性登记](compatibility.md)。早期备选与历史测量按编号查[冻结决策记录](archive/docs/decisions.md)。

### D-P2-UX-01：全局音量与快捷键引导保持在播放器层（2026-12-30）

全局主音量和静音属于用户输出偏好，由 `AudioMixer` 在最终混音后统一应用。单个声道的
`Voice.Gain`、游戏存档和会话快照不受影响；静音仍推进声道消费时钟，恢复后从当前播放位置
继续输出。交互模式将 `masterVolume` 与 `muted` 保存在全局 `settings.json`，自动化、场景、
隐藏和无头模式使用默认的 100%/未静音状态。可见且启用音频的 Demo 也读取全局偏好并支持
`Ctrl+M`；Demo 的 `--hidden` 和 `--no-audio` 路径都跳过偏好读写。单独 `--hidden` 仍可能发声。

`Ctrl+M` 在触发帧消费文本，并持续过滤 M 的按下、保持和释放事件至松键。控制台的 `mute` / `volume` 命令、F3「游戏 → 声音」
菜单和启动器速览条使用同一组本地化文本。普通交互首帧在没有面板或现有 Toast 时显示一次
快捷键提示；调试控制台、隐藏运行和自动化运行不显示，以保持回归场景和截图基线稳定。

### D-P2-AUDIO-01：主音量控制、写盘时机与输出平滑（2026-12-31）

`PerformanceSettings` 持有跨会话的 `MasterAudioController`。游戏线程统一更新内存偏好、当前混音器和供菜单与工具窗口读取的版本号。`volume` 设为正数时解除静音，设为 0 时保留原静音标志；`mute` 和 `Ctrl+M` 保留音量。离散命令及 `settings reset` 先清除尚未消费的旧预览，再立即提交；重置和其它设置合并写盘，重复设置相同音量与静音状态不会额外写盘。

工具线程通过 `SubmitLiveVolume` 向单个原子槽提交最新值和提交标志，绕开调试命令队列。每帧 `FlushPendingSave` 最多取一次，实际变更立即应用到混音器，并从最后一次变更起用单调时钟计时 300 ms。松手提交、期限到达、退出或替换会话时，将与上次保存不同的状态原子写入全局文件。其它全局设置若已一并保存预览，取消待写任务。退出和替换前强制取走最后一次提交，替换时先 `Rebind` 再切换设备流，恢复快照沿用当前用户偏好。

为减少调音量和切换静音时的咔哒声，最终混音限幅后对主增益做约 8 ms 的线性平滑。首次非空 `Render` 直接对齐目标，避免启动或恢复时漏音；播放中每个缓冲读取一次目标，左右声道共用每采样帧的增益。在 `采样率 × 8 / 1000` 帧内到达目标（48 kHz 为 384 帧，4 Hz 为 0 帧）；途中改值从上一帧实际增益重新起算。稳定静音跳过样本累加，位置、循环和声道淡出仍推进。设备听感验证见[声音设计](design/audio.md#统一实机包最小实验)。

脚本声道的音量独立处理：Cinema 在 `Load` 与 `Play` 之间设置轨道与宿主的合成音量及声像，避免首个回调抢用默认值。`MovieStop` 带时长淡出期间，时间轴同步保留停止包络。Sound 和 Movie 更换 `PR_SOURCE` 后向新轨道重应用对象音量与平衡，正在停止的 Movie 除外。依据与验证范围见 [COMP-MEDIA-01](compatibility.md#comp-media-01)。

### D-P2-AUDIO-02：非模态声音设置与菜单（2026-12-31）

F3「游戏 → 声音」用「音量设置…」打开 `volume edit`，保留静音、预设、自定义值和恢复 100%；相对调整留给命令行。打开窗口只取音量、静音、版本号和 `SubmitLiveVolume` 委托，不改变偏好或弹出音量提示。Windows 的独立 STA 与 macOS 工具页都复用窗口。连续调节走原子槽，松开或关闭时提交最后的位置；静音和恢复默认走调试命令队列，沿用命令回显和保存逻辑。

窗口每 100 ms 检查游戏线程返回的 `AudioVersion`，拖动中保留本地预览，切换语言和主题也不移动滑块。Windows 复用 `ToolDialog` 的每窗口 DPI 与主题处理。离屏验证中，`NM_CUSTOMDRAW` 路径曾漏画轨道和滑块，切回浅色后还残留深色底图。深色滑条改由 `Win32Theme` 在 `WM_PAINT` 和 `WM_PRINTCLIENT` 中直接绘制，沿用原生轨道和滑块矩形、命中测试与键盘操作；静音态保存在子类回调数据中。切回浅色或高对比度时刷新控件主题与缓存，恢复系统绘制。

实机复核：播放一段持续有声的场景，打开窗口用方向键调音，静音后拖到正值，松开并重开。核对听感、菜单勾选和百分比一致；跨不同 DPI 的显示器移动窗口并切换深浅色，检查文字、轨道和滑块无裁切或残影。macOS 同样核对拖动、关闭和再次打开后的数值。

### D-AGENT-CONTROL-01：本地 Agent 控制复用一套认证协议与工具目录（2026-12-28）

Player、`lmplayer ctl`、stdio MCP 和本地 HTTP MCP 共用 `LiveMaker.Core/Control` 的实例注册表、NDJSON JSON-RPC 传输和 MCP 工具目录。Windows 使用 `PipeOptions.CurrentUserOnly` Named Pipe；Unix 使用本地 Socket 并设为 `0600`。HTTP 使用 loopback `TcpListener`，主动校验 Bearer token 与 Origin，避免 `HttpListener` URL ACL 和浏览器跨域风险。请求进入 Player 后只排入游戏线程队列，VM、输入和截图在帧边界执行；工具窗口只读取不可变快照。

控制偏好保存在 `data/settings.json` 的 `agentControl` 对象中，并保留其它未知 JSON 字段。交互模式只默认打开 CLI，MCP/HTTP 明确 opt-in；隐藏和自动化模式默认关闭，减少测试和场景运行的外部干扰。只读与暂停分别表示长期安全偏好和用户临时接管状态。

### D-P1-UI-01：工具窗口按自身 DPI 和工作区布局，状态仍走统一本地化（2026-12-30）

P1 的 Win32 工具窗口继续使用独立 STA 消息线程和分离快照。每个窗口在 `WM_DPICHANGED` 时重建自己的 `Microsoft YaHei UI` 字体，并以自身客户区重新计算列宽和按钮宽度；首次显示根据可见控制台或光标所在显示器的 `rcWork` 居中并钳制，截图用 `activate=false` 时保留离屏位置。工具窗口消息循环消费 F3 后向控制台投递切换消息，避免跨线程 owner 关系。

启动器语言按钮切换共享 `ConsoleLocale`，列表文本和列头一起刷新；右键动作使用当前行的分离 `RecentGame` 快照，复制路径通过 Win32 剪贴板 API 完成。快照预览使用中性深灰画布，损坏状态在 ListView 子项绘制阶段使用错误红色。场景和交互共用六行 F6 面板，使用相同的界面语言、鼠标悬停和关闭命中区。

[平台、依赖与开发接口](#平台依赖与开发接口) · [运行时、存档与翻译](#运行时存档与翻译) · [呈现、设备与宿主](#呈现设备与宿主) · [窗口、性能与发布](#窗口性能与发布) · [验证与原版证据](#验证与原版证据)

## 平台、依赖与开发接口

<a id="d-session-snapshot"></a>
### 会话快照恢复到原窗口，继续沿用正常存档（2026-11-27）

用户选择把快照当成回到某一游戏帧的入口。Player 私有 `.lmsnap` 只含会话状态和 `mem:`；已读、解锁、持久变量/表和其它原生槽仍用最新正常 `save.dat`。不把诊断检查点的内存存档视图用于玩家恢复，不分支或回退 Status。相同构建、游戏/译包/字体内容校验后，在独立会话重建首帧，完成 `before-restore` 后接到原窗口和音频设备。不重放 `GameLoad` 回调。[状态、身份、格式与实验](design/snapshot.md)。

### D-SNAPSHOT-01：备注保存在 v1 清单，自动保存按用途分槽（2026-12-31）

备注随 `.lmsnap` 文件移动。把 `Note` 和 `AutoKind` 设为可选字段，旧文件按编号识别自动槽，继续沿用原来的恢复身份校验。修改备注只需验证并复制压缩块，重写清单和前缀后原子替换，避免重新压缩转场画面，也保留原保存时间与排序。恢复前和重启前的备份各有固定编号，互不覆盖。

窗口在本地筛选分离的行，按编号保留选择和草稿，避免筛选时重新读取全部文件，或在目录通知打乱行序后把修改发给另一条快照。备注框和筛选框优先处理键盘输入，快照恢复与删除保留在列表。详见[格式与操作](design/snapshot.md)。

<a id="d-game-restart"></a>
### D-GAME-RESTART：同进程重启按正常退出交接永久进度（2026-12-31）

`restart` 保留窗口、音频设备、日志、工具窗口和 Agent 端点，重新建立整个 `GameWorld`。脚本 `Reset` 与 `Start` 都会留下部分运行状态；用户要求重启时，旧场景、脚本缓存、普通变量与表、`mem:` 和媒体线程都应退出。存档位置及省内存模式在下次启动播放器进程时生效。多媒体包沿用当前挂载顺序，运行时移除的命令行包不会在同进程重启时重新加入。外部译包以来源路径与目录名重选，避免重扫后同名包的 `#2` 编号改变造成误选。

`GameDebugger` 持有交互确认回调。首次打开 F3 之前也可在帧间消费窗口请求；已有会话时命令和快捷键共用队列。远程 `cmd` 无权打开重启确认框；Agent 快照恢复也排到下一帧边界，防止在渲染器使用期间更换会话。重绑时递增 `SessionGeneration`，两端修改器均丢弃旧草稿与异步结果，游戏线程拒绝旧代编辑。快照恢复会重建文件中记录的锁，冷启动使用空修改器。

预构建期间 `WriteExitStatus` 只更新候选存档。重启前快照失败允许继续，正常 `save.dat` 提交失败则保留旧世界；这样播放视频时仍能重启，永久进度写回失败时也能重试。已写成的 `before-restart` 与正常存档分别原子替换。详见[重启交接和实机复核](design/snapshot.md#同进程重启)。

<a id="d-p6-vars-01"></a>
### D-P6-VARS-01：会话锁按地址迁移，变量窗口只消费分离的可见区间

- `LmVariable` 在四条写路径拦截；锁存坐标，重定形/整体替换/PopVar 后重绑，不进入克隆或存档。每帧游戏线程重解完整地址，迁移兼容身份，缺项/异型保登记。系统/表单元仅帧间恢复。特权写核类型、字段字节上限和上下文并审计。
- owner-data 列表按查询计划只取可见区，不物化自然顺序全数组；导航和草稿保留规则见下一条。后台以当前包、独立源文件、有效锚点/图片键作原译双向索引；正文留基字/换行，去控制/Ruby。歧义全供搜索、显示取稳定首项，换包重建，不读活动 VM 脚本。[操作](debug-console.md#找到并修改一个值)。

### D-P6-VARS2-01：选择按地址，写入与撤销按安全点的当前状态

- 根视图按完整地址、元素视图按扁平下标保持选区和焦点。选区存有序区间，全选是「当前查询全部」标记。列表不按对象 Identity 取消选中。草稿保存起始目标；提交时允许同址新 Identity，只在类型或 Context 改变时拒绝。父数组/表暂缺时显示空视图并保留路径和位置，不自动返回。
- 值刷新不重放窗口布局；即使需要布局，组合框也按含下拉高度的上次请求矩形比较。可见行的脏区与查询排序版本独立。自动刷新开关只控制定时取数；主动操作仍取快照。
- 批量操作在一个游戏线程安全点重新计算并提交，一次上限 200,000 个目标；元素视图按下标直接访问。每步按地址记录值、锁状态和锁值，最多 100 步。撤销只在当前值仍等于修改后值时恢复；重做对称，跳过项不进入反向步骤，避免覆盖后续的游戏写入。

### D-P6-VARS3-01：排序不依赖界面语言，快照比较按地址和坐标

- 以作用域、类型、原始标量、容器大小和锁数作排序键，不比较翻译后的 UI 标签。降序只反转主键；同键时的自然名称、分类或下标仍升序，空位置/对照/译名始终在后。表头点击与右键菜单共用排序路径；显示列决定排序能否随导航保留。
- 元素的名称包含父级完整地址及下标，表另按字段名查找，译名也能命中。按父名进入大数组、没有逐元素条件时仍使用隐式索引，不因搜索上限丢掉末尾。数值条件只解析完整的十进制写法，未完成的输入按原字面量查找。
- 用户快照独立于「最近变化」的定时取样。在一个游戏线程安全点读取最多 200,000 个**值**（标量也占预算）。以根地址分组保存当时的形状；完整容器用连续值数组，缩小后的零散单元只存命中下标。比较时用旧形状还原坐标，映射到现形状，不依赖对象 Identity 或重定形后的扁平偏移。仅当前结果取上次查询的完整成员集、读取记录时的值，然后才替换基线；滚动和自动刷新不重算数值条件。新游戏不继承快照。[操作示例](debug-console.md#找到并修改一个值)。

<a id="d-platform-01"></a><a id="d-platform-01linux--macos-预留支持路径暂不实现2026-11-21"></a>
### D-PLATFORM-01：Linux / macOS 预留支持路径，暂不实现

- 只交付 Windows x64。IME、对话框/壁纸、WASAPI、原版采集留在 Player/验证宿主；Media 在 Windows 用 GDI 核脚本字体度量，其它平台有 sfnt 回退。系统音色库可换 SF2。移植须新增 RID/平台实现，Linux/macOS 未交付或测试。

<a id="d001"></a><a id="d001工程基线2026-11-14已采用"></a>
### D001：工程基线

- `global.json` 固定 .NET SDK 10.0.404、rollForward=latestFeature；slnx、net10.0、Nullable/ImplicitUsings、TreatWarningsAsErrors，分析器 10.0/Default。CLI/Player 在 Windows 使用 invariant globalization，在 macOS 使用系统 Unicode 规范化，让解压到磁盘的分解形式文件名与 CP932 资源名匹配。框架 `CodePagesEncodingProvider`，UTF-8 无 BOM 控制台。Core 无设备依赖、Media 引 Core、应用引二者；unsafe 仅在原生边界。不额外引入 CodePages 包。项目 GPL-3.0-or-later。

<a id="d002"></a><a id="d002区域无关规则的构建验证2026-11-14已验证"></a>
### D002：区域无关规则的构建验证

- `.editorconfig` 令 CA1304/1305/1307/1309/1310/1311 为 error：解析/格式化显式 culture，路径/标识符序数比较。负向构建探针验证这些规则在命令行实际生效。

<a id="d003"></a><a id="d003依赖版本与许可2026-11-14已采用"></a>
### D003：依赖版本与许可

- `Directory.Packages.props` 锁直接依赖；下表是核过的包版本和许可，出处为对应 nuspec 或包内许可。发布时再按 D-P6-DIST-01 核对实际装入的二进制。

| 包 | 项目锁定版本 | 引用项目 | 许可与核实出处 |
| --- | --- | --- | --- |
| Raylib-cs | 8.1.0 | Player | Zlib，NuGet nuspec |
| FontStashSharp.PlatformAgnostic | 1.6.2 | Media | Zlib，NuGet nuspec |
| StbTrueTypeSharp | 1.26.13 | Media | Unlicense 或 MIT，NuGet nuspec；共享字体源直接使用原有依赖的 stb API |
| StbImageSharp | 2.30.16 | Core | Unlicense 或 MIT，NuGet nuspec |
| StbImageWriteSharp | 1.16.7 | Core | Public Domain，上游 README 的 License 小节；nuspec 无许可字段 |
| NVorbis | 0.10.5 | Media | MIT，包内 `LICENSE` |
| FFmpeg.AutoGen | 8.1.0 | Media | MIT，包内 `LICENSE.txt`，随二进制列入第三方声明 |
| MeltySynth | 2.4.1 | Media | MIT，包内 `LICENSE.txt` |
| xunit.v3 | 4.0.3 | Tests | Apache-2.0，NuGet nuspec |
| Microsoft.Testing.Platform.MSBuild | 2.5.3 | Tests | MIT，NuGet nuspec |

- 传递许可：FontStashSharp.Base/Rasterizers.StbTrueTypeSharp 1.2.9 Zlib；Cyotek.Drawing.BitmapFont 2.0.4 MIT；xUnit 4.0.3 runner/断言及 analyzers 2.3.0 Apache-2.0。MTP 2.5.3、扩展2.5.2、ApplicationInsights、Bcl.AsyncInterfaces、Win32.Registry、System.Security.AccessControl 均 MIT。测试依赖 PrivateAssets=all。[StbImageWriteSharp 许可](https://github.com/StbSharp/StbImageWriteSharp#license)。FFmpeg 和可选音色库分别见 [D-P6-MEDIA-04](#d-p6-media-04)、D011。

<a id="d004"></a><a id="d004cli-命令发现2026-11-14已采用"></a>
### D004：CLI 命令发现

- CLI 一个命令一个文件，实现 `ICliCommand`（Name/Description/Usage、Execute(context,arguments)）；公开无副作用无参构造。扫描未裁剪的自身程序集，名称唯一，序数比较/排序，不改共享注册表。命令自己解析不含命令名的参数，区分 Output/Error，退出 0 成功、1 失败、2 用法错。支持 `-h/--help/-v/--version` 与命令级帮助；区别于 Player 选项表。

<a id="d005"></a><a id="d005测试运行与资源辅助类2026-11-14已采用"></a>
### D005：测试运行与资源辅助类

- xUnit v3 + .NET 10 `dotnet test` 原生 MTP（`global.json`、UseMicrosoftTestingPlatformRunner），无 VSTest 适配器。测试体内用 TestResources：FixturePath 定位输出目录，MSBuild 复制；三种 `LM_*` 资源未设/目录不存在动态 Skip，目录存在但内容错应失败。[夹具来源及再生成](../tests/fixtures/README.md)。

<a id="d006"></a><a id="d006外部测试资源基线2026-11-14已准备"></a>
### D006：外部测试资源基线

- 测试游戏、官方包、VF 解包均在工作区不入库。`tool/prepare_test_resources.py` 按 CP932 读自解压 ZIP，以 pylivemaker 解 VF；ADV-TYPE1 保留内层同名目录，mes-control 存档在 runimage；环境变量见仓库 README。IDA 用样例 EXE 前 1,977,856 字节。基线清单/源数量见[静态普查](formats/survey.md)。

<a id="d007"></a><a id="d007后端选型2026-11-14已采用"></a>
### D007：后端选型

- 选 Raylib-cs 8.1.0/raylib 6.0，窗口/GPU/单 PCM 输出在 Player、Media 无设备。依据 [Windows x64/OpenGL/WASAPI spike](archive/docs/research/phase0-spikes.md)；裸 GetCharPressed 不足以无损输入，采用 Q4。SDL3 仅接口调查，未验证，跨平台 IME 需求变化再评估。

<a id="q4"></a><a id="q4中文-ime2026-11-14方案已解决"></a>
### Q4：中文 IME

- Win32 HWND 子类化＋完整提交队列＋IMM 组字/光标；关闭前恢复 WndProc。WM_CHAR/UNICHAR 组代理对，GCS_RESULTSTR 提交不再从 WM_CHAR 重入；读取长度为字节。CFS_RECT/EXCLUDE 用经 DPI/黑边/缩放换算的客户区 caret。原队列最多16字符；桥接34 scalars 不丢。微软拼音实测仅挪 caret 可能延至下次编辑才刷新候选，API 成功不是视觉证据；多 DPI/其它 IME 未穷举。[证据](archive/docs/research/phase0-spikes.md#ime)。

<a id="q5"></a><a id="q5ttc-字体-face-选择2026-11-14方案已解决"></a>
### Q5：TTC 字体 face 选择

- 按本地化字体名索引 TTC 路径和 face，而非总用 offset 0。[五 face 验证](archive/docs/research/phase0-spikes.md#ttc)。早期「先拆 sfnt」仅保留为导出/测试工具；渲染见 D-P6-FONTMAP-01。

<a id="d-p6-fontmap-01"></a>
### D-P6-FONTMAP-01：字体系统共享只读文件，按 TTC 原偏移借用

- 独立 sfnt + 默认 stb loader 会保留每个 face 的托管数组，并为每个系统/源再次分配和复制完整字体；多个样式命中同一个字库仍然重复。改为按文件共享视图、按源租用，度量与光栅化共用字节；档案/内存输入仅保留一份固定快照。Windows 禁止原地写，F9 重新打开已替换文件，映射长度/实际驻留/托管 payload 分账。校验原视图的目录和度量/字形表边界，独立 sfnt 校验和留给导出。[存储、生命周期和平台约定](design/text-rendering.md#font-storage)。

<a id="d008"></a><a id="d008指定帧截图与离屏-alpha2026-11-14已采用"></a>
### D008：指定帧截图与离屏 alpha

- 隐藏窗口创建真实 GL，指定帧回读离屏纹理、翻 Y、解码 PNG 断言像素，需桌面/GPU。不透明目标用 CustomSeparate：RGB=SRC_ALPHA/ONE_MINUS_SRC_ALPHA，alpha=ONE/ONE_MINUS_SRC_ALPHA，防后续合成二次变暗。透明中间层单独标直通/预乘。[像素验证](archive/docs/research/phase0-spikes.md#render)。

<a id="d009"></a><a id="d009音频回调格式与缓冲2026-11-14已采用"></a>
### D009：音频回调、格式与缓冲

- `Render` 和控制操作继续串行修改声道。每次控制操作或一块 PCM 混完时，声道用奇偶序列号发布相位、播放/暂停、循环和增益；读取只在复制期间遇到写入才重试。按名并发查询和按原顺序混音分开，保留会话恢复后的浮点累加顺序。回调及 VM 的值类型读取无需分配；公开 `GetState` 仍返回原有的 `PlaybackState` 对象。
- 单 Raylib AudioStream，48kHz float32 交错双声道，静态 UnmanagedCallersOnly Cdecl 回调传入帧数，样本数=frames×2；按消耗帧推进，不靠 UI 推送。请求1024不是实测延迟；回调绕过推送双缓冲，本机480帧/10ms，物理延迟未测。[回调证据](archive/docs/research/phase0-spikes.md#audio)。

<a id="d010"></a><a id="d010midi-合成与循环2026-11-14已采用循环待实现"></a>
### D010：MIDI 合成与循环

- MIDI 用 MeltySynth 2.4.1；按消耗帧而非 block 的 EndOfSequence 确定对象时长，尾音另计。依据样例全量时间线和 COMP-FX-04/MIDI-01–03：默认 FirstEvent，取代早期按所见 CC111 推定的循环点；FirstCc111/LastCc111/WholeFile 明确作为扩展。多标记和 Meta06 不等于原版循环；seek 追溯控制器、不回放旧 notes。

<a id="d011"></a><a id="q11"></a><a id="d011--q11音色库来源与分发2026-11-14p6-midi-采用"></a>
### D011 / Q11：音色库来源与分发

- `MidiBank.Candidates`：用户 SF2→程序旁/游戏 soundfonts 及游戏根目录 SF2→Windows `gm.dls`→静音但保时钟。auto/system/none/FILE 可覆盖；系统库只读内存转 SF2，不落盘或分发；原版 winmm mapper 不保证特定用户设备。[DLS 映射与听感边界](design/audio.md#p6-midi)。默认不带 SoundFont；`publish.ps1 -SoundFont … -SoundFontLicense …` 两者同包、记 SHA-256，不自动下载。

- 可选 GeneralUser GS 1.471（31,281,186 字节，[固定来源](https://github.com/ROCKNIX/generaluser-gs/tree/8fe2798d527f1dfa2d58baf78ac7b1820a575703)，SHA-256 `F45B6B4A68B6BF3D792FCBB6D7DE24DC701A0F89C5900A21EF3AAECE993B839A`）为作者 License v2.0，非 MIT/GPL；允许音乐/软件/修改，可自托管或链接作者页、不直链下载。保留完整许可和历史采样来源披露。

<a id="d-p6-midi-prep"></a>
### D-P6-MIDI-PREP：按资源名预热，按内容确保首块就绪

- Windows `gm.dls` 准备在三个新 Release 进程内首次用时 226–384 ms（中位 228），同进程再转换 15 次为 72–124 ms（中位 87；未清 OS 文件缓存）。每次分配约 88.6 MiB。每个游戏无条件加载浪费内存，而总等首曲再转换可能停顿数百毫秒。
- 挂好译包后对目录名短路查询：RJ102113 无 MIDI，查找 1.85 ms；RJ124341 样例归档有 46 首，0.20 ms 即命中。前者隐藏实钟空白首帧分配 94.74→6.07 MiB、WS 167.29→112.09 MiB；后者仍在窗口初始化时完成准备，两次首帧均分配 94.58 MiB。单次 WS 会随 GC/驱动浮动。
- 目录是提示，不是格式限制。错过提示或预热未完时，按 `MThd` 在首次加载等待库并预生成首块，避免用静音跳过开头；显式选库和无可用库的静音时钟保留。[实现与边界](design/audio.md#p6-midi)。

<a id="d012"></a><a id="d012原生库发布边界2026-11-14方案已采用发布待验"></a>
### D012：原生库发布边界

- win-x64 选配套 raylib 6.0 PE x64，无需额外 GLFW，不混 RID/系统 DLL。保留 raylib/GLFW 等声明，依赖系统驱动/字体。原 R2R 单文件解包方案已由 [D-DATA-PATHS](#d-data-paths) 取代。[原生库依据](archive/docs/research/phase0-spikes.md#distribution)。

## 运行时、存档与翻译

### D-VM-EVAL：临时值按求值深度复用，外部引用独立存活

- `ExpressionEvaluator` 的 64 层调用各自按需创建帧，退出时在 `finally` 清除引用。前 8 个名字按 `OrdinalIgnoreCase` 线性查找，更多名字才建立可复用索引。标量保留首次写入的类型，普通数组元素保留变量和扁平下标，每次写入后回读，沿用类型转换和元素锁。
- 先解析全部操作数，再按原顺序调用 getter；数组下标全部读完才检查维数和边界。普通运算复用短缓冲区。函数可重入且可保留参数，故参数数组独立，临时左值按需物化并回写原槽。自定义数组回调也独享下标数组。只缓存固定常量的只读引用，动态拼写不进入全局缓存。

### D-VM-SCENE：分开缓存同父顺序、绘制顺序和更新顺序

- `SceneGraph` 按不区分大小写的父名维护直接子项。`Children` 按优先级、上次重排时的名称字节键、`Order` 排序，`DrawOrder` 深度优先展开。改名只迁移子表、更新直接子项的父名；追加、换入或实际改变优先级才刷新同父名称键（[COMP-KIT5-01](compatibility.md#comp-kit5-01)）。恢复会话中的旧键要使对应快照失效。
- 绘制、命中、键盘和更新借用快照数组，调用方只读。结构变化后重新发布数组，正在遍历的旧数组保持原有成员及次序。更新和属性运动共用按 `Order` 排列的快照，仅创建、删除、恢复序号或清空时失效。删除先清除对象的 `Alive`，同名替换在下一次遍历生效；级联删除沿用对象注册表的枚举顺序。

### D-RJ-SAVE：原生字符串的字节身份

- 存档字符串与固定宽 DB 单元允许非规范 CP932。只对异常拼写按托管字符串**身份**弱关联原字节；两种不同的残字节即使显示相同也可分别重存。在 DB 赋值边界保留被切断的首字节，VM 的字节计数及显式 `FixStr` 仍识别已有占位符。LSB、外部资源和长度/结构校验保持各自的规则。

### D-RJ-FLIP：界定读档回调的过渡起点

- 只在 AfterLoad 回调还在栈上时取指令处的逻辑前景，保留同批建立的截图。普通 Flip 沿用最后合成帧：重新绘制可能把刚结束的菜单确认动画换成下一状态的首帧；这不是需要重新派发鼠标事件的证据。[依据与对照](design/effects.md#2-转场)。

### D-RJ-TEXT：播放时按正文指令展开大章节

- Player 只为有长度边界、且无内嵌编译表达式的 TpWord 102–105 保留不可变源字节片段。访问对应 `TextIns` 时才构造其可编辑字形树，并按该指令的原目录序号验证/应用页翻译。全局表头、计数与非页属性仍在装入时处理；旧式 TpWord、离线读写和 trace 默认完整解析。运行时导出整个脚本仍物化所有正文，以确定输出格式。
- JPEG-GAL 的独立帧也按请求解码；只在原生块引用不跨帧时这样处理。预算计待解压缩源和驻留 RGBA，保留完整编辑/导出解码器作为像素参照。切换特效与读槽分别测量，见[性能记录](design/performance.md#3-启动深层恢复与边界)。

<a id="q1"></a><a id="q1带前缀文本事件的派发规则2026-11-14已解决"></a>
### Q1：带前缀文本事件的派发规则

- 保留原字节、去 `\x01` 的载荷、EndBatch；等渐显完成后按序入 ONNOTIFY，空 END 只分批，按 Delphi SetTextStr 拆参数。无绑定时原版不派发，PAUSE/WAIT/MOTION 通常由小说系统处理，无绑定兜底是额外策略。依据 [COMP-0001–0006](compatibility.md#comp-0001)。

<a id="d-p2-vm-01"></a><a id="d-p2-vm-01统一-ir确定性宿主和可观察的缺口2026-11-14"></a>
### D-P2-VM-01：统一 IR、确定性宿主和可观察的缺口

- 文本编既有 LiveParser IR，保左值。VM 只收 `Update(now)`、显式随机种子和日历（默认2000-01-01＋虚拟时间）；注入测量/媒体/截图/系统宿主，脚本声音用 ms。`unimpl:*` 留次数/首位置，未知函数给默认、未知指令跳过；非法表达式、越界、缺脚本保持 Faulted。trace 只选可用剧情项，区别每帧与总预算。[接口](design/vm.md)。

<a id="d-p6-lsc-01"></a><a id="d-p6-lsc-01提前支持直接工程加载2026-11-14"></a>
### D-P6-LSC-01：提前支持直接工程加载

- 官方 42 XML v200、130 B101–104 直接编为 LSB v117/LMU8 共用模型，不向游戏写中间文件。每层 LSB 优先，同名 LSC 回退；LPB 优先，LPR 提供启动、常量、标签宏。符号 Page/存档回调共用 VM 引用解析，不假设数值 Label 非零。LNS/PRJ 为编辑器二进制，runimage 已含生成流程；仅编译 TextIns 标记。Q9：mes-control 可完整运行；ADV-TYPE1 是缺生成脚本的模板。[源码格式](formats/lsc.md)。

<a id="d-p3-01"></a><a id="q12"></a><a id="d-p3-01--q12unicode-lsb-v12026-11-14已采用"></a>
### D-P3-01 / Q12：Unicode LSB v1

- Q12：`LMU8` 魔数加原 LSB 头，长度串严格 UTF-8，TWdChar 为 UTF-16LE 码元、代理对两个 glyph；读保模式，默认按原模式写，显式转换不改原模型，原版路径仍逐字节往返。[规范与版本范围](formats/lsb-extended.md)。

<a id="d-p3-02"></a><a id="d-p3-02页段样式与锚点交换协议2026-11-14已采用"></a>
### D-P3-02：页段样式与锚点交换协议

- VNTT 只含 name/names/message，旁车记相对路径、PC/行、页序、源 SHA-256/人名依据。Style/EndStyle、Ruby/EndRuby 与控制标记恰一次，恒等复用原 glyph，Ruby 变动局部复制表项。页 hash 只含本页引用，不含全块计数；条数错整脚本拒绝，其它错误按条。校验后生成运行时名字表内存字节，离线写 UTF-8 BOM；LCM 只做文字轨目录/内存替换，无 Unicode LCM 新二进制。见[翻译设计](design/localization.md)。

<a id="d-p5-l10n-01"></a><a id="d-p5-l10n-01外置译文与不重放事件的会话切换2026-11-14"></a>
### D-P5-L10N-01：外置译文与不重放事件的会话切换

- Player/trace 共用可配置 translations 根/会话修订，语言、字体、图像、名字表不改原游戏。切换从原脚本重验锚点、只重绑定同结构活动帧；以不变控制 glyph 保持求值、等待与已消费集合（随可选补充字段保存），不重放事件/不改冻结历史。浮层独占 F6–F10、不泄露捕获、repeat 或 IME。名字牌用 CPU FontStashSharp 二倍采样保留原图尺寸/边框，长名缩小输出 PNG。[协议](design/localization.md)。

<a id="d-p6-l10n-02"></a>
### D-P6-L10N-02：共享表达式字面量与启动语言的呈现

- 动态菜单、比较与赋值共享序数原文，单独导出 VNTT。按实际消费者保护对象/资源/静态文字；位置只供审计或显式保留旧补丁的未译处。依据：样例旧汉化中同字既作菜单又作名字键。
- 活动 manifest 只覆盖基础标题。开场图用共用实时/虚拟渐变，不插游戏脚本或存档；开场结束才启动 VM 与游戏时钟，无图时照常启动。[译文协议](design/localization.md)。

### D-RJ-L10N：只改 message 的根目录译文按同一导出器重建

- 从当前原游戏重建缺失的锚点，逐文件核对条数；不搜索相邻目录、不按译文内容猜键，已有坏旁车仍报错。RJ01017228 的 1,978 个字面量对齐；旧变量目录 836 变量＋29 表＋500 字段，当前重导为相同变量/表＋530 字段，强行错位会给修改器显示错误别名。要保留这份译名，可在 `meta/` 提供**同一次导出**的变量旁车。按当前用途校验在绑定之后进行，不改变 v1 编号或导出分母。
- 译者可能把所有 LF 当作显示换行；对原为纯 CRLF 的普通字符串在消费处恢复分隔，不改 TpWord 页段语法。标题图片的 LPM 按钮传回原始 Name，不能把比较串单独翻译；普通文字选项和对应比较应一起译。把游戏的静态分支与中/日两次隐藏场景对照：全剧情概要选项均进入 `00000001.lsb@2406:0`。[交换规则](design/localization.md)。
- 同作开头的随机语音前缀与光标 Tag 是两种反例：脚本用 1～4 拼文件名（本次为 `logo4.ogg`），Tag 原值由对象保存而不是字面量翻译的产物。保留拼接该文件名和比较该 Tag 的位置后，用 CLI 常速从标题选中/日文简易概要，均到 `00000001.lsb@2518:0`；跳过概要均进入 `00001643.lsb@0`。

### D-L10N-LAYOUT：翻译软件只接触 VNTT 数组

- 翻译软件可能把目录内的所有 JSON 都当作译文。写包时 `translate/` 放 VNTT 数组，`meta/` 放旁车和报告，根 manifest 放设置。读取时若无 `translate/`，可直接从包根取译文；旁车只读 `meta/`。无 manifest 时按文件夹名选择。缺失锚点只扫一遍游戏，同长重排仍须译者核对。[使用方式与边界](design/localization.md#锚点与拒绝策略)。
- 译文中页段的字面 `\n` 与 LF 同义；转义在页段解析器内逐个处理，保留 `\\` 与 `\{`，不改路径、名字或普通字符串。正文树仍按 D-RJ-TEXT 延迟展开，字面量保护只需提取当前原章的事件名。
- RJ01017228 的纯译文和标准包回填的 112 份脚本、名字表及选项截图逐一相同。Release 隐藏 Player，各用新进程，按 `vfs-project-translations` 启动阶段 / 首帧工作集计：纯译文 2.06 秒 / 394 MiB，含旁车的标准包 0.58 秒 / 308 MiB。单次实测，工作集含窗口等首帧资源。

<a id="d-p6-varnames-01"></a>
### D-P6-VARNAMES-01：变量名只作显示别名，变量值对照以实际替换为准

- 标识符改写会破坏动态寻址、DB 查询和存档互通。用独立的 VNTT/旁车保存变量、表、各表字段的译名；修改器单列显示和检索，脚本、地址与控制台仍用原名。按声明证据收集，不从所有表达式/TSV 猜名字。
- 对照索引复用字面量 Apply 的逐用途筛选，避免把已失效/明确保留的译文当成变量实际可用的对应值。七份语料（含一个只有 LPR 的官方源工程）的持久字符串初值与可译字面量交集全为零，保留原初始化规则。[目录格式与调查](design/localization.md#变量名目录)。

<a id="p4-save"></a><a id="p4-save原生存档与-vm-的边界2026-11-14"></a>
### P4-SAVE：原生存档与 VM 的边界

- Q2：原生 VF/Status103/有证据的游戏快照138、200、202；有序字段树保 CP932 字节、padding、Extended80，不虚造带标签格式或 JSON 替代原生槽。glyph/命令块依外部布局；活动命令须 `SaveReadOptions.ResolveCommand(script,pc)`；v202 需素材轨数。未知版本/无依据的边界拒绝猜测。未改原块复用、改项重建，`save:` 键经 staging/AddRaw；格式层显式写新文件，按普通/持久变量与 DB 分区。[字段](formats/savedat.md)。

<a id="d-p4-saveint-01"></a><a id="d-p4-saveint-01原生条目与播放器续行补充2026-11-14待完整互通验收"></a>
### D-P4-SAVEINT-01：原生条目与播放器续行补充

- 原生 VF 中的可选 `LMPLAYER_VM_<n>`/`LMPLAYER_STATUS` 用 camelCase JSON（`"version": 1`）保存 Unicode 和精确续行状态，`nativeHash` 绑定对应原生条目。补充无效时告警并回退原生，原生损坏仍失败（COMP-KIT6-SAVE）。只读导入、原子写独立档，符号回调存 PC；名字表在 DB 前注入。自身往返、原作解析和原作继续执行分证。[状态分区与恢复矩阵](design/save.md)。

<a id="d-p4-text-01"></a><a id="d-p4-text-01完整布局与源身份分离2026-11-14"></a>
### D-P4-TEXT-01：完整布局与源身份分离

- 预求值 token 分 SourceIndex/LayoutIndex；TextIns 插入时求变量/条件，冻结历史，不改 TpWord/翻译锚点。完整段落排版后裁取自动页，保 Ruby/跨页缩进/揭示映射，替代只按已揭前缀重排。命名像素历史与 DisplayOnly 服务游戏自有 UI；原生写范围/GlyphState，已完成页按源尾，半页校验布局，补充保精确时钟/Unicode，不从页首重放。[文字设计](design/text.md)。

<a id="d-p5-saveflow-01"></a>
### D-P5-SAVEFLOW-01：恢复验收使用有界就绪和真实重启

- COMP-SAVEFLOW-01–03：按有效虚方法执行 While，不改脚本/跳秒。原生控件对齐字段单列，`IsAfterLoad` 限定瞬态图诊断，不设全局输入锁。矩阵检查同帧多目标可用/明确禁用/文本历史已读，sidecar 只做断言；`restarts` 用新进程经标题 LOAD、同一隔离存档，每阶段独立 watchdog。宿主半页/历史快照标诊断，真实 GameSave 走 UI。[状态/断言](design/save.md#p5-saveflow恢复时序与流程矩阵)。

<a id="d-p6-step4"></a><a id="d-p6-step4按原生可恢复状态取样分别证明解析与续行2026-11-21"></a>
### D-P6-STEP4：按原生可恢复状态取样，分别证明解析与续行

- 待返回的调用帧只取 `Project.Frames`，`BaseFrame` 是上次出栈的临时对象。历史源延至 CallHist 再展开，v202 由宿主供素材轨数，格式层不自己开文件。选择前合法取槽，不拿中途确认动画当地图互通；分开原版自读、Player 非空栈和新槽的实际续行。鼠标逻辑坐标、Memo 的呈现/命中统一；VCL 文本/OCR 只在验证宿主，留原图/来源。依据 COMP-STEP4-SAVE/INPUT。

<a id="d-p6-step4b"></a><a id="d-p6-step4b可恢复的检查点与独立的呈现命中范围2026-11-21"></a>
### D-P6-STEP4B：可恢复的检查点与独立的呈现/命中范围

- 本页完成按源尾，半页恢复行列/opacity/待发事件；布局失配仅相应消息框退至重排页显示全文，报告对象/页/位置，不重发未知事件。呈现、命中都与祖先几何相交，仅绘制再叠显式 clip。`when.waitPc` 指实际挂起 Wait，勿取已删除旧面的中途 Flip。

- 标题选取可输入/可重存状态；空栈正向链与原生14自读负向分测。type8 存 Idle，按物理活动面读写树，显隐由作者脚本决定；用单字段槽与真实路线区分。见[互通与标题实验](verification/README.md#实验索引)。

<a id="d-p6-rj035854"></a><a id="d-p6-rj035854交互脚本故障须在关闭窗口前说明原因2026-11-23"></a>
### D-P6-RJ035854：交互脚本故障须在关闭窗口前说明原因

- Windows 无正时限的普通交互游玩真正 Faulted，在销毁游戏 HWND 前显示一次归属它的中英错误框：用刚写的脚本/行/PC、原始错误、实际打开的日志路径，确认后保失败退出码。有界/隐藏/自动/场景/捕获/报告/嵌入/验证不阻塞。2007 原生局部表达式异常可放弃剩余操作，不能当所有 VM、资源或存档错误均可跳过的依据。[调查与原版实验](archive/docs/research/p6-rj035854.md#真正的脚本错误与交互提示)。

## 呈现、设备与宿主

### D-RJ-MENU-01：菜单先执行开前脚本，取消先于命中

- 保留 VM 原有事件队列与 StopEvent，不在渲染器里解释脚本，也不临时改写 VISIBLE。准备中的菜单可由脚本测量，首次提交与输入使用同一门槛；开前脚本主动 Wait 时允许从已经设置的位置呈现，指令预算耗尽则不是呈现边界。
- 右取消按注册先后和当前表分配，由控件消耗按下边沿；与按像素选择行、按住/抬起及后台消息 idle 分开。每个 PrevMenu 确认完成保留自己的 `ONPLAYEND` 即可解除工具栏，不引入读档专用输入冷却或修改游戏脚本。见 [COMP-MENU-OPENING-INPUT](compatibility.md#comp-menu-opening-input)。

<a id="d-p6-prev"></a>
### D-P6-PREV：复用菜单项投影其内部图像名

- 内部名索引到「菜单实例、原始索引」，复用现有图/几何，不另造对象重复绘制/命中/存档。补充项保名字与赋源阶段；原生用 LPM 和三标志数组。仅实现已见查询/显隐，不推断所有 setter。[状态与来源](design/controls.md#prevmenu-images)。

<a id="p2-m"></a><a id="p2-m媒体与呈现基础设施2026-11-14"></a>
### P2-M：媒体与呈现基础设施

- Media 的音频与布局不引用 VM，Player 消费后→前列表。混音以消费帧/整数相位推进，解码/合成在回调外；长曲按 D-P6-MEDIA-01 预取。[字形](design/text-rendering.md)按最终分辨率、直通 alpha 和 TTC face 绘制。Win32 输入在 Player，GPU 测试用 `LM_GPU_TESTS=1` 门控。

<a id="d-p2-int-01"></a><a id="d-p2-int-01player-适配层与验收2026-11-14"></a>
### D-P2-INT-01：Player 适配层与验收

- GameApplication 管 VFS/设置/翻译/宿主生命周期；ScenePresenter 展平对象树，SceneInput 共用几何。文本变量仅在 VM 求值一次，布局/光标共用 measurer；现行是 D-P4-TEXT-01 的稳定整段布局。Sound 以毫秒/TimeSpan 单边界换算；设备按消费 PCM，自动化按虚拟时钟离线消费。页完成捕获同刻列表，文本像素差分。`--demo` 保留。无时限交互和255中性亮度已取代早期60秒/0默认。[Player](design/player.md)。

<a id="d-p4-cm-01"></a><a id="q3"></a><a id="d-p4-cm-01--q3设备无关-cinema-与组件动作2026-11-14已采用"></a>
### D-P4-CM-01 / Q3：设备无关 Cinema 与组件动作

- Q3：LCM/LMT 共用模型，Core 输出求值后可视状态和区间声音，资源元数据由宿主给。CinemaTimeline 确定性随机访问，CinemaPlayback 保留原版大步取模/时钟重设差异。MotionSource 单宿主属性替换/锚点/终态，不能再乘自身 Alpha。保留旧字段，以 RotationCurve、BlurSpan/Delay、Priority 正名。[公式与证据](design/cinema.md)。

<a id="d-p4-cmint-01"></a><a id="d-p4-cmint-01cinema-状态接线与透明转场2026-11-14"></a>
### D-P4-CMINT-01：Cinema 状态接线与透明转场

- 每 SceneCinema 管时间轴/Playback/Motion/根声轨，虚拟时间和 VFS/音频走宿主；渲染器隔离。移动宿主只刷新该轴锚点，表/裏为空串/U+0001。中间转场透明预乘，普通源直通；加算不夹255。PrevMenu 确认 LMT 独立完成。Cinema tick、锚点、完成 latch、循环及确认进度进补充项，重建句柄、不重放事件；无效非 Timer 的 TimerRemaining=0。粒子/火焰/拖影已由 D-P6-VIS-01 接入。

<a id="d-p4-fx-01"></a><a id="d-p4-fx-01独立属性运动与共用效果光栅2026-11-14"></a>
### D-P4-FX-01：独立属性运动与共用效果光栅

- 独立非可视 PropMotion 延迟捕获初值，用虚拟 ms 和目标身份走统一 setter；Flip/Cinema 共用0–38号 GLSL。DifferenceOnly 同位置像素比较、空遮罩退基础效果为推测。亮度默认值、存档和着色器统一以 255 为中性。缺图透明8×8有来源诊断；同名可视旧对象改 `_2` 等后缀，保子树与 motion（非可视不推广）。MIDI FirstEvent 取代 FirstCc111 默认。[特效](design/effects.md)。
- 对已有[整屏原生证据的 12/13/25/26](design/effects.md#screen-tones)不用通用像素差遮罩。25/26 仅在转场期间持有两张模糊面；借用每帧重绘的目标面做横向中转，保留最后呈现帧供中断转场。纹理不回读到 CPU，也不按游戏名或图名加透明色。

<a id="d-p4-ui-01"></a><a id="d-p4-ui-01状态身份和用户通知2026-11-14"></a>
### D-P4-UI-01：状态、身份和用户通知

- Core 的 SceneObject.Control 持状态，Player 从呈现几何产生命中区。原始 index、active、selected、checked 分开；程序 setter 不发用户通知，用户改值夹取后变化才发。状态图按横向格与原图身份缓存。单焦点、左右独立捕获、虚拟 repeat，组字/提交分离；设备捕获/按住键/未提交组字不跨档。版本1可选控件/返回数组、Cabinet 时钟冻结；脚本 LOG 界面沿 FormatHist/CallHist，复用 PreviewSelection 的确认图完成语义。[控件](design/controls.md)。

<a id="d-p5-fix-01"></a><a id="d-p5-fix-01内容尺寸图片字体与可解释的资源说明2026-11-14"></a>
### D-P5-FIX-01：内容尺寸、图片字体与可解释的资源说明

- Caption 用同一自然尺寸测量服务供脚本与绘制；CGCaption 固定字格，字体覆盖不改图集；Mes 仍限宽分页。匿名 motion 缺省名空，数字临时算完再赋字符串。精确模板空槽/恢复缺 mem 为 resourceNotices，其它缺图/坏文件仍诊断；不伪造 `__workscr`。[出处/实机边界](design/captions.md)。

<a id="d-p6-vis-01"></a><a id="d-p6-vis-01共用特效模拟独立随机流与有界呈现2026-11-14"></a>
### D-P6-VIS-01：共用特效模拟、独立随机流与有界呈现

- 五图形类型有独立 SceneObjectKind，64条指令均有分派检查。独立组件和 Cinema 共用虚拟时间粒子/火焰与派生视觉 LCG，不消耗剧情随机；Fire 复用 CPU/GPU，粒子批次、Wave 子树离屏面，池/缓冲/历史有界。原生只写已证属性/parser，companion 存精确时钟/池/热量/历史。[公式、近似与设备实验](design/particles.md)。

<a id="d-p6-func-01"></a><a id="d-p6-func-01完整函数分派独立值栈和受限宿主2026-11-14"></a>
### D-P6-FUNC-01：完整函数分派、独立值栈和受限宿主

- 171 个语义用例约束分派，未知枚举仍诊断。PushVar 独立于 Call，v200 写自描述组、v138 用 hash companion。DB 字符容量+1，删除返回冲突按手册。Windows 对话框/Alert/IME/标题等在 Player；隐藏无头不启动外部程序，选中文件只读挂 VFS、导出限存档根。v113 命名轨按组件写时复制，原生 v202 覆盖见 COMP-STEP4-SAVE。[完整函数](design/functions.md)。

<a id="d-p6-media-01"></a>
### D-P6-MEDIA-01：有界渐进音频与可观察欠载

- 替代整曲缓存：每 voice 24×4096 帧窗口，头/事件表给长度，整数消费时钟给位置；同步至多首块、SoundFont 后台加载，回调只混合已发布 PCM，不阻塞/分配/解码，欠载补静音并计数。OGG 从头重建，MIDI 显式 seek 按事件追溯取代重合成；普通播放与离线对照。PCM LRU 按动态驻留字节，活动窗口可超预算，源/合成器另计。[音频](design/audio.md)。

<a id="d-p6-media-02"></a>
### D-P6-MEDIA-02：可选外部进程媒体组件

**已由 [D-P6-MEDIA-04](#d-p6-media-04) 取代。** 原方案用 ffprobe/FFmpeg 子进程、临时文件、PATH 和30fps输出；保留的是可替换的 LGPL 随包后端、音频主钟、无后端降级和同址源码发行。旧锁不用于现行发布。

<a id="d-p6-media-03"></a>
### D-P6-MEDIA-03：`.lft` 静态证据实现

- 依静态原生 loader/注册键实现 LivePixelFont v100，按内部名/字号/粗体/斜体匹配、复用布局/纹理。真实 `.lft` 仍缺；结构有原生证据，灰阶、行向与复杂基线需真样本，不把合成像素当原版验收。[格式](formats/lft.md)。

<a id="d-p6-media-04"></a>
### D-P6-MEDIA-04：进程内媒体解码与 FFmpeg 8.1 系列（2026-11-24）

- 为精确 PTS、可 seek 的 VFS 与可替换后端，锁 MIT AutoGen 8.1.0＋五个 LGPL FFmpeg 8.1.3 DLL（[版本、签名及哈希](../build/dist/ffmpeg/lock.psd1)）。仅显式 `LM_FFMPEG_DIR` 或程序旁 media/，每库核 ABI；不符合则记原因、零时长停止、脚本继续。进程内原生故障可终止 Player。
- 每 worker 独立 AVIO 与解码器，关键帧定位后跟随消费主钟。每 Movie 一张显示图/纹理，完整新帧才增修订，回卷/seek 保上次已呈现帧，不按窗口大小分配。[交接与截图所有权](design/video.md#movie-如何交付一帧)。

<a id="d-p6-media-assets"></a>
### D-P6-MEDIA-ASSETS：媒体导出保持原格式，替换层使用一次扫描索引

- 导出命令把专有 GAL 交给纯 C# 解码/写出；单帧 PNG/BMP 和多帧 PNG+`frames.json` 不依赖 FFmpeg 编码器。PNG/JPEG/BMP、音频和视频按原始字节复制，避免在随包 FFmpeg 仅含解码器时产生有损转码。
- 资源替换包索引在挂载时建立精确路径和（目录、主干、媒体类别）哈希表。独立包按添加顺序先匹配，语言包 `files/` 次之；散文件和 VF 归档的旧解析语义保持不变。`ResolveOriginal` 明确绕过覆盖层，避免用替换图尺寸破坏脚本坐标。
- 替换图像/视频的逻辑尺寸默认锚定原资源。Contain 和 Cover 通过同一 `MediaFit` 数学函数产生目标/源矩形，分别实现留空居中和居中裁切；Native 才使用替换尺寸。渲染层保留高清原纹理，直接在目标矩形采样，不先降采样。
- `assets.json` 的 fit 选项和每游戏 `player-settings.json.assetPacks` 是资源选择元数据，不进入翻译目录的 VNTT 数据。F9 与文件轮询都重建索引并递增媒体修订，缓存以修订失效；快照 LocaleHash 纳入包文件内容。FFmpeg 图像测试与视频测试遵循 `LM_FFMPEG_DIR` 门控，未提供 DLL 时动态跳过。

## 窗口、性能与发布

<a id="d-data-paths"></a>
### D-DATA-PATHS：全局数据根、可写性检查与原生库布局

- Windows 便携发行的 Player 与 `tools/lmplayer.exe trace` 共用 Player 旁的 `data/`。macOS 的 app bundle 带签名且更新时整体替换，Player 与 CLI 默认使用 `~/Library/Application Support/LiveMakerPlayer/`。`LM_DATA_DIR` 可直接指定绝对根目录。启动时实际创建临时文件检查可写性；Windows 首选目录不可写时回退到 `%LOCALAPPDATA%\LiveMakerPlayer\`，Player 告警一次。启动前的省内存模式检查与正式会话读取同一数据根，缺少设置文件时使用默认值。[写入点与例外](design/release.md#data-paths)。
- 保留自包含托管单文件和 ReadyToRun，将唯一额外原生依赖 `raylib.dll` 放在 Player EXE 旁，用 SDK/系统正常装载，无需额外 DLL 解析器或写 `%TEMP%\.net`。CLI 无需该 DLL；五个 FFmpeg DLL 仍放 `media/`。打包按发布白名单收件，核对旁置 DLL 与许可审计输入的 SHA-256。
- 文件和 F3 标准预设均改为 info；显式 CLI、保存的阈值、环境覆盖及会话 `filelevel` 仍可保留细节。VM `save`/`load` 是 info，资源警告、真正的异常可见，逐指令与正文页调试不进入默认文件。

<a id="d-perf-idle"></a>
### D-PERF-IDLE：在一帧内共享目录检查，保留实时呈现

- `GameFileSystem.ReadBatch` 每批检查挂载根，按需枚举每个直接父目录一次。译包与 VF 共用「グラフィック」时，缺少的下级目录和扩展名候选都在内存中判断。只沿实际子项下降；命中重解析点或重名冲突时每次都报错。版本直接取目录项的长度和 UTC 时间，外部 `save:` 仍比较内容，帧序列仍检查 `frames.json`。
- 跨帧只复用路径解析结果、媒体包的扩展名优先级索引和清空后的字典容量。索引命中也要逐段验证本批次的物理路径。独立批次可嵌套，归还后旧引用失效；未显式归还的批次由 GC 回收。
- Player 在输入处理后打开批次，供该帧的 VM 更新、控件测量和场景构造共用。独立 `LmVm.Update` 自行管理批次。`mem:` 写入、删除和恢复只清解析结果，保留只读目录；`save:` 写入和挂载变更使所有活跃批次在下次读取前丢弃快照。回调存档允许宿主直接编辑，故每次重新查询。
- 实时译包监听和逐帧 VFS 解析分开。`FileSystemWatcher` 只通知变动，后台以单遍目录摘要确认变化，主线程负责重载。直接构造及虚拟时间模式按播放时钟同步检测，保持写完文件后推进一帧即可断言的行为。见[译包检测与重载](design/localization.md)。
- 静候时保留原有更新、输入、音频和帧率；低帧率或 VSync 仍由用户选择。[线程、调用栈与设置对照](design/performance.md#perf-idle)。窗口交换策略见下节。

<a id="d-perf-render"></a>
### D-PERF-RENDER：复用静态画面，按窗口需要交换缓冲（2027-01-01）

- `TransitionShader` 在无转场和转场终点原样输出下一帧，此时直接绘入 `final`。屏幕层与纯游戏层各自保留对应的画面快照，按绘制顺序递归比较，浮点按位、图像与布局按引用比较，动态图像还要匹配 `TextureRevision`。命中时延续字形图集使用时间和像素字体纹理引用。尺寸变化、开始转场、恢复画面或转场时失效；图像失效、纹理逐出、图集重建或闲置释放时两层一起失效。
- Windows 实时播放关闭 Raylib 内置限速，按 `Stopwatch` 绝对截止时间用高精度可等待计时器阻塞，依次回退到普通计时器、`Thread.Sleep`。已花在 VSync 的时间计入本帧；切换上限或落后超过两个周期时重排节拍。虚拟时钟不等待，其他平台沿用 Raylib 限速。
- Windows 有帧率上限时，画面更新、窗口重绘或形态变化、输入、截图、切换会话或结束开场均触发连续三次 `Present`。静止后每帧由 `PollInputEvents` 代替交换，VM、音频、输入和统计仍按原节拍运行；F4 的 FPS 统计游戏帧，TPS 统计 VM 更新。无限帧率、虚拟时间、场景自动化、`Presented` 回调和指定截图任务保留原交换策略。
- `RenderCacheTests` 对照直绘与着色器像素；`OnDemandPresentTests` 向隐藏 HWND 投递消息，核对交换次数、VM 更新、输入边沿、拖放和截图。真机复核：以 60 FPS 打开静止菜单，分别开关 VSync，遮挡后恢复、最小化后还原并跨 DPI 移动窗口；检查首帧无黑屏或旧图、按键只响应一次、F4 在正常速度下维持约 60 FPS / TPS，再切换无限帧率确认 VSync 仍生效。

<a id="d-mem-rj"></a>
### D-MEM-RJ：复用尚未收回的静图像素，完整 GC 由用户发起

- Player 的图片消费者只读缓存像素；缓存逐出时只记录最近四项 ≥8 MiB 的**单帧、只读 VF 图片**的键、版本、尺寸和像素数组的短弱引用。下次仍先做完整 VFS 解析，键和版本都相同、缓冲仍存活才重新纳入正常预算。大数组而非小包装对象是弱引用目标：前者在 Gen2 才回收。不会延长它的生命周期，也不保留 GL 句柄；显式失效/换语言清记录。动画的第一张已解帧不算静图，外部可写像素的缓存调用者不默认启用。
- F3 `gc` 进入已有游戏线程帧间命令队列；一次 `GCCollectionMode.Aggressive` 完整阻塞压缩回收，要求 CLR 归还可释放的页，不强行修剪系统工作集。自动在翻页或淘汰时做同样回收会把暂停带到剧情中；保留现有预算、默认 GC 和音频/呈现节奏。[存活图、地址空间与帧时对照](design/performance.md#perf-mem-rj)。
- 单进程启动时设 `GCConserveMemory=4` 在这个重场景有可测的额外驻留收益，同时增加完整 GC 与长帧次数。这是后来选择全局可选级别 4 的依据，见 [D-MEMSAVER](#d-memsaver)。

<a id="d-p6-memsaver-01"></a>
### D-P6-MEMSAVER-01：暂缓发布 GC 省内存选项（已由用户要求取代）

- .NET 10 的 `GC.RefreshMemoryLimit()` 未能切换 GC 节约级别；单文件与 `dotnet run` 都能通过启动前一次带环境变量的自重启生效，但为传递退出码会留下一个等待进程。
- 字体映射与媒体内存修正合入后，候选级别 4 在 RJ102113 姓名表单上的实际驻留收益仅 4.4 MiB，对照自身波动 5.5 MiB。邻档 3 在表单和样例存档列表的收益也未超出各自波动，当时据此暂缓发布。[两版实测、额外进程的独占页和提交](design/performance.md#perf-gc-conserve)。2026-11-27 用户基于 RJ01017228 槽 22 的重场景实测要求发布可选开关，取代此决定。

<a id="d-memsaver"></a>
### D-MEMSAVER：全局省内存偏好在下次交互启动时生效

- 默认关，只保存 `settings.json` 中为真的 `memorySaver`。MEM-RJ 同一路线用级别 4 的单游戏进程稳态 WS / GC 提交中位数少 69 / 116 MiB，Gen2 从 12 增至 17 次，整程 >50 ms 帧数从 9 增至 10；轻场景的收益不稳定，所以由玩家选择。
- 单文件的 runtimeconfig 已打包，CLR 在托管入口前初始化 GC。独立 Player 在打开游戏日志和窗口前检查偏好；普通游玩和无参启动器可用，帮助、演示、离线工具、限时及其它自动化、嵌入宿主不重启。调用者已通过 `DOTNET_` / `COMPlus_` 环境变量或 runtimeconfig 指定级别（包括显式 0）时直接使用。只有 Player 自己注入的 `DOTNET_GCConserveMemory=4` 在子进程进入托管入口后清除，后续 F3 换游戏重新读偏好。F3 的勾选读保存值，待重启提示用它与 CLR 报告的 `GCConserveMem > 0` 比较。
- 父进程等待并原样返回子进程退出码，保留命令行、工作目录和标准流。若无法创建子进程则记录启动错误为警告，在本进程继续。早期原型的等待成本约 19.3 MiB WS，其中约 3.2 MiB 独占驻留、6.7 MiB 私有提交；两个进程的 WS 不能直接相加。[当前单文件实测](design/performance.md#perf-memsaver-relaunch)。

<a id="d-p6-debug-01"></a><a id="d-p6-debug-01独立调试窗口与帧间命令2026-11-22"></a>
### D-P6-DEBUG-01：独立调试窗口与帧间命令

- 同进程两个 Win32 顶层窗口共用专属消息线程，Rich Edit/系统控件支持 Unicode/IME；WM_CLOSE 隐藏，随游戏退出回收。Core 只给游戏线程上的快照，UI 经 DebugCommandQueue 帧间执行（暂停亦消费）；修改时复核对象身份/类型防误写，不求值表达式或自动存档。`AllowsDeveloperWindows` 优先，非交互不启用，首次切换前不分配线程/窗口/队列。PlayerLog 分级 UTF-8 文件和有界回看。

- Windows 使用普通 F3，消费首次按下和释放；游戏 HWND 和工具线程在子控件处理前登记，帧间切换，取代易漏同帧短按的组合键轮询。[F3 样例范围](archive/docs/research/p6-debug-f3.md)。其它平台可实现 IDebugWindows、共用命令与日志。AOT 的 Core 不编只由 CLI 用的离线 Verification 反射 JSON；普通构建/CLI 保全。[用户说明](debug-console.md)。

<a id="d-p6-perf-01"></a><a id="d-p6-perf-01f4-分页性能标题2026-11-22"></a>
### D-P6-PERF-01：F4 分页性能标题

- 仅交互普通 F4 切帧/VM/.NET 三页再回游戏标题，按至释放屏蔽游戏，不占修饰 F4/Alt+F4。WindowCaption 保原游戏标题、合成诊断后缀，不反读 ANSI 标题或改 `@Title`。在真正 Update/呈现点计数，以墙钟每秒采样；600个完整帧间隔估算1% low/P99，不开 coverage/trace/枚举栈，不强 GC。关闭时不读时钟/历史，自动化不建采样器。[指标](debug-console.md#f4性能标题)。
- 第三页 CPU 按单核计：进程 CPU 秒 / 经过秒 × 100%，不除逻辑处理器数，也不按处理器频率加权。多线程可以超过 100%，同一工作量在不同核数的机器上仍以相同单位表示。

<a id="d-p6-ux-01"></a><a id="d-p6-ux-01交互控制显示比例与播放时基2026-11-23"></a>
### D-P6-UX-01：交互控制、显示比例与播放时基

- 物理 framebuffer 的 Viewport.Fit 比例不计信箱/重复 DPI，标题仅变化时合成。双语命令/帮助同源，UI LANGID 兼容 invariant AOT。游戏内字体列表只排可见页；Windows F8 与 F12 的现行入口分别见 D-P6-UX-02、D-P6-PATHS-01。
- fps/vsync 是请求；播放倍率、子步预算和实测速度按 [D-P6-UX-PLAYBACK-SPEED](#d-p6-ux-playback-speed) 执行。仅游戏时钟变速，设备 PCM/外部视频保持节拍，无设备按游戏时钟消费。日志三阈值独立，自动化不接交互适配器。[时钟与操作](debug-console.md#帧率与运行速度)。

<a id="d-p6-ux-playback-speed"></a>
### D-P6-UX-PLAYBACK-SPEED：任意倍率、最高速子步与实测标题

- `PlaybackClock` 使用 double 小数残差，目标范围为 0.01–100，并以 `IsMax` 表示最高速；`.lmsnap` 继续接受旧的 `Remainder`，新快照可写 `Fraction` 与 `IsMax`。
- 交互播放在 1× 或更慢时，每个未暂停的游戏帧只更新一次 VM，长帧也完整推进。高于 1× 且单帧目标增量超过 16ms 时，按每步最多 16ms 更新 VM；每帧约 12ms 预算，未执行部分通过 `ClampNow` 清除。`max` 在 VM 运行或有活动时间推进时按同一预算连续执行 16ms 子步，纯等待输入时按墙钟增量单步推进，最多 16ms。`max` 下译包开场图按 1× 墙钟播放，暂停恢复不追赶；淡出结束帧以当前播放时间为游戏零点。
- 实测速度只使用非暂停、非开场区间的游戏时间/活动墙钟差值，目标切换和暂停恢复清空采样窗。标题、F3 状态栏、F4 VM 页共用 ±1% 满速判定和数值格式化：目标 1× 隐藏标题后缀，最高速静止显示 `max`。音频设备与外部视频仍由消费时钟驱动，不跟随逻辑倍率。
- `speed edit` 的 Win32 窗口在独立 STA 上运行，倍率框保留小数点输入能力；UI 只收分离的速度快照，确定操作以 `speed` 命令投递回游戏线程。切换语言不重置草稿，窗口始终无跨线程 owner。macOS 使用同一命令端口和结构化快照。

<a id="d-p6-ux-02"></a>
### D-P6-UX-02：交互字体窗口与按游戏语言记忆

- Windows 交互运行用独立 STA 的 Win32 字体对话框替代 D-P6-UX-01 的游戏内列表；不依赖 F3，不与游戏窗口共享 owner/输入队列。游戏在线程内生成字体、当前页与语言快照，在帧间消费带本次打开编号的预览/确定/取消。预览不落盘；切换语言或重载前先还原。非 Windows 或窗口创建失败仍可在游戏画面选择。
- 每个传统族一行，以本地化名和英文名展示；按 cmap 的实际探测字形筛选，GDI 核对映射到的族，必要时仅在本进程私有注册，不能预览时标注。同族多个非粗非斜字面优先取最接近 400 的字重。确定或显式改字体才原子更新本游戏的 `player-settings.json`；原文以空串为键，自动化不受用户设置影响。详见 [F8 操作](debug-console.md)。
- [F8 双屏、私有字体、IME 与语言偏好实验](verification/README.md#text-metrics-probe)。

<a id="d-p6-text-metrics"></a>
### D-P6-TEXT-METRICS：保留脚本字格，字号独立于字体选择

- 替换字体保脚本原脸 GDI 正字高换得的 em 和字格，逻辑布局仍按字格/边/影/行距。`DrawingFont` 对每个 `(TextStyle, outputScale)` 采用统一 `targetBaseline`：脚本字体或同一主字面直接使用 `cell.Baseline`；发生替换时以主字体 source 0 的 CJK 参考字形包络为先、拉丁参考字形包络为后，按 `clamp(cell.Baseline, min(-refTop, room-refBottom), max(-refTop, room-refBottom))` 计算单一基线。每个主字体或回退字形以该基线减去自身 ascent 定位，保留 FixedPitch 描边和水平居中规则。极高重音、深下伸部沿同一基线自然溢出并由容器裁切，行高、字宽、换行、光标、Ruby 与页段几何保持不变。按源 token 选行才保页首无可画元素的 Return。[原生图判据与换算](design/text-rendering.md#font-metrics)。
- 用户字号按游戏和文字语言保存为 50–200 的整数百分比。F8 快照同时携带字体与字号，预览仅重排，取消恢复二者，确定时原子写入。`player-settings.json` 的 `fontScales` 省略 100%，只换字体不会保存 CLI 覆盖。缩放游戏矢量字号及其行距/效果，LFT 按作者原字号匹配，CGCaption、LiveCinema 文字和工具 UI 有独立度量。

<a id="d-p6-ux-03"></a>
### D-P6-UX-03：F3 菜单、回显与状态快照

- 菜单/加速键共用游戏命令入口，回显/回复来自 Console、始终过**窗口**过滤；纯窗口操作、清屏序号只在 STA，不截文件/共享历史。游戏线程在帧间返回不可变 DebugStatus，不泄露 VM/字体/HWND。F3 可见时约500ms刷新；菜单用最近快照、过期异步更新，没有相应宿主则禁用。动态补全同前缀合并请求/短时缓存。[操作](debug-console.md#f3调试控制台)。

<a id="d-p5-perf-01"></a><a id="d-p5-perf-01按字节回收与确定性边界2026-11-14"></a>
### D-P5-PERF-01：按字节回收与确定性边界

- CPU/GPU/PCM/atlas 按字节给预算，帧边界回收闲置，所有活动引用（含隐藏/裏/柜内）优先于预算。PCM 计动态驻留；atlas 重建工作集可超额、显式释纹理。无截图请求不逐页回读，选择只留最近1024项及总数。[默认值、保护集合与 JSONL 口径](design/performance.md)。

<a id="d-p5-rel-01"></a><a id="d-p5-rel-01单文件外壳与可重放验收2026-11-14"></a>
### D-P5-REL-01：单文件、外壳与可重放验收

- 默认 win-x64 自包含 R2R 单文件，Player 裁剪、反射发现命令的 CLI 不裁剪；AOT 仅 Player、旁置 raylib.dll。窗口与 `@FullScr` 同步，DPI 不改逻辑尺寸，CUR 仅客户区、离焦按工程。集中选项和源生成场景 JSON：每帧一次过滤、按放分帧、步骤/总/墙钟有界，failed 与 blocked 分报。[发布与场景规范](design/release.md)。

<a id="d-p6-dist-01"></a><a id="d-p6-dist-01windows-用户发行与桌面启动2026-11-22"></a>
### D-P6-DIST-01：Windows 用户发行与桌面启动

- `build/package-dist.ps1` 从干净提交取版本和 RID，EXE/build-info/manifest 绑定完整 SHA；项目源码用同提交 git archive，构建时间为 UTC，非逐字节可复现 ZIP 承诺。用户 ZIP 顶层同名目录，Player EXE 在根，未裁剪 CLI 在 tools，另含中文 UTF-8 BOM/CRLF 说明、GPL/第三方声明与 media 中 LGPL FFmpeg。解包白名单、三个 ZIP（用户/项目源/FFmpeg 源）和清单 SHA 同址；复用同提交完好发行，加入新版前验旧 SHA256SUMS，拒覆盖同版本不同提交/改动产物。

- 在 PrepareForBundle→GenerateSingleFileBundle 间从 FilesToBundle 与 deps 双向核 DLL/R2R composite、PE/upstream/runtime pack 许可。无参数进入启动器（D-P6-PATHS-01），帮助/自动化不弹窗。Player/trace 共用[存档位置规则](#d-save-locations-01)。[打包入口](../README.md#run-and-publish)。

<a id="d-p6-paths-01"></a>
### D-P6-PATHS-01：游戏与译文的路径选择

- 来源先内置再按添加顺序，完整路径忽略大小写去重；包目录名冲突用 `#2` 等作会话 ID。`player-settings.json` 用「来源路径（内置 null）＋目录名」保存选择；`sourcePackages` 缓存显示名，离线也可识别/移除。名字表、资源、脚本和热重载同源。
- Common Item Dialog 用手写 COM vtable、独立用途 ClientGuid。启动器/控制台各自 STA 与 owner；游戏复用延迟 STA、窗口中心1×1隐藏 owner，字体/路径共占用位，帧间消费结果。Esc 在 `Show` 内用 `IOleWindow::GetWindow` 给框发 WM_COMMAND/IDCANCEL；无 HWND 先 Close 并在本次 Show 内重试，返回即撤销。仅 Close 可回 S_OK 而不退出。提示条只画交互窗口并记 Info/Warn。
- [raylib 6.0](https://github.com/raysan5/raylib/blob/6.0/src/rcore.c) 的 EndDrawing 内置 F12 截图无运行时开关。Windows 在 GLFW 前拦按下/重复/释放，只传首按，其余后端保存回调丢内置导出；F12/shot 共用上一呈现帧、存档文件名，不改工作目录。
- 启动器选好在同一进程运行一次；游戏内换游戏先试读，再启后继并正常退出，后继等默认日志释放。菜单/拖放确认，显式 open 不确认。[操作](debug-console.md#游戏窗口快捷键)。

<a id="d-p6-perf-settings-01"></a>
### D-P6-PERF-SETTINGS-01：F3 性能设置与限时记录

- F3「游戏」「日志」与命令共用入口；降帧减少单位时间更新次数，优先于缩缓存。缓存预设不是进程硬上限。菜单取快照，帧间按原 LRU、声音 pin、图集工作集规则调整。
- 全局 `settings.json` 与每游戏 `player-settings.json`（含 `windowScale`）只接受 camelCase、`"version": 1`，损坏或版本不符时保留原文件。`GlobalSettingsStore` 在进程内加锁，重读磁盘、合并修改后原子替换，保留未知字段和其他模块的设置。显式 CLI 优先，只保存主动调整项；自动化忽略偏好，单给 `--perf-log` 不改变分类。
- 限时 JSONL 用单调墙钟、累计值差，整段呈现间隔取 nearest-rank p95，不平均各秒分位数、不强 GC。CreateNew 同名加序号。最小化只暂改目标 FPS，与焦点、游戏和设备时钟独立。[设置与指标](debug-console.md#帧率与运行速度)。

<a id="d-p6-cache-01"></a>
### D-P6-CACHE-01：五档比例预算，默认 128 MiB 与 30 秒闲置淘汰

- 用用户选定的 32/64/128/256/512 档取代开发版的两档。按图片/纹理 N、音频 N/2、字形图集 clamp(N/8,8,64) 分配；较小的默认 128 档减少可长期滞留的资源，256 档保留原较大配置。仍保护必需工作集；固定字节计入上限，绝不因预算或闲置驱逐。
- 闲置时间独立于档位。默认 30 秒，0 关闭，预算内也能释放离场资源。每个 LRU 节点原地记时与固定状态，复用现有修剪时机；真实时间不受暂停/倍率影响，虚拟模式使用帧时钟。FontStashSharp 不支持独立丢弃仍有字形映射的 GPU 页，故整个图集无绘字才重置。[规则](design/performance.md#1-预算与引用规则)。
- F3 子菜单与非模态 STA 窗口共用控制台命令；窗口只收帧间分离快照，统计刷新不消耗 `cache` 的计数差值，确认前不写偏好。[控件、命令与优先级](debug-console.md#游戏--缓存)。

## 验证与原版证据

<a id="d-p4-acc-01"></a><a id="d-p4-acc-01执行覆盖率与无头探索2026-11-14"></a>
### D-P4-ACC-01：执行覆盖率与无头探索

- 可选 VM 观察器，trace 启用；静态分母枚举完整 VFS，只计真实执行指令/函数/已派文本事件（空 END 不算名），源码 Calc 动态函数与编译 IR 分列。源页段=规范路径/PC/显式 Page 或 Clear 段号；完成布局页含原字符算显示过，重看不增唯一数，不是全字符覆盖。固定/轮换/种子随机独立于游戏 Random，拒绝选择不消耗策略，前缀/正则不改剧情变量。`--fast` 走 CTRL/瞬显/按放不绕过 Wait；每个菜单呈现只自动选一次。缓存仍复查 live 覆盖与 mem/save。[VM](design/vm.md)。

<a id="d-p4-acc2-01"></a><a id="d-p4-acc2-01独立冒烟与检查点语料库2026-11-14"></a>
### D-P4-ACC2-01：独立冒烟与检查点语料库

- `trace-smoke` 每脚本从启动首个显示页且事件退出的基线重入，可带标签/`--param`，不等于自然可达。`VmCheckpoint` 复制原生/补充、持久/槽/mem/自动输入身份，不占游戏槽，最大诊断槽若已占须还原；计数/覆盖不回滚。`trace-explore` 在选择前存，默认队列64、每八轮选最老；新脚本/页段/指令/函数/事件决定优先级。60s 无新增 coverage-stall，连续3帧耗尽预算 suspected-nonyielding-loop，均是调查信号。实际分派测试与真实路线分开，不维护第二张“已支持”布尔表。[口径和原始验收](archive/docs/research/phase4-acceptance.md)。

<a id="d-p4-acc2-02"></a><a id="d-p4-acc2-02存档指令请求与宿主检查点分开2026-11-14"></a>
### D-P4-ACC2-02：存档指令请求与宿主检查点分开

- 脚本 GameSave/Load 请求等 VM 自然调度出口；事件尾先完成，显式 Wait 可保存，诊断切分不算出口。宿主 SaveGame/CaptureCheckpoint 立即取样，不能代替脚本语义。旧中间态需重建，不放宽下标。Player `--coverage` 与 trace 共用分母，批量 `-Coverage`。依据 COMP-ACC2-02。

<a id="d-p6-play-01"></a><a id="d-p6-play-01合法输入路线空白-status-与生成式检查点2026-11-14"></a>
### D-P6-PLAY-01：合法输入路线、空白 Status 与生成式检查点

- 只读观察＋玩家输入，未知菜单失败；正式 `--fresh` 不旁载 Status。重放可缓存合法前缀，但每次仍跑 Player；恢复 `restarts` 另进程，研究续跑不计 fresh。以剧情页、永久标志、回标题共同证明结局，反向互通另用原版新槽。[路线、缓存与检查点](design/release.md#route-preparation)。

<a id="d-p6-kit-01"></a><a id="d-p6-kit-01统一原版验证程序与显式证据通道2026-11-14"></a>
### D-P6-KIT-01：统一原版验证程序与显式证据通道

- ASCII XML LSC→LscReader→Legacy v117/CP932、链接符号 PC，LPB 对称写未改尾部/字符串；复制用户提供的运行时前缀、LPB/INSTALL、OGG/光标/DLL，其余素材合成，空输出目录、manifest 记来源及 SHA。变量/序列/槽/save:图在 VF；外采窗口帧补逻辑面不能观察的转场。比较 vk_ 变量含维度、帧/栈、DB/RGB、两侧缺件也失败；时间/随机/字形/IME/DPI/音频设备另判。[实机指南](verification/README.md)。

<a id="d-p6-kit-02"></a>
### D-P6-KIT-02：追加离焦、光标与重复选择实验

- REL-M2 用脚本/素材相同、LPB Flag3 差一字节的两包，不用编辑器。REL-M1/3 外采客户区/窗口/DPI/光标热点，推算逻辑坐标标 Derived。暂停淡出槽25、重复选择26记录真实事件/调用深度；虚拟输入不是设备时序证据。依据 COMP-KIT-02、用户指南。

<a id="d-p6-kit-03"></a>
### D-P6-KIT-03：官方源码构建与追加视觉/缺失视频观测

- 视觉/瞬态截图探针与完整 mes-control 构建并存：LPR 合 LPB、81 LSC 显式转 CP932/链接，v138 原档独立输入；只有显式 LsbScript.Write(format,legacyEncoding) 转码，默认往返保字节。保存检查点依自然调度；缺失影片实验先写槽31，再问属性/结束通知/5秒等待与截图，区分弹框/停滞/立即结束。[实验索引](verification/README.md)。

<a id="d-p6-kit2-01"></a><a id="d-p6-kit2-01数据驱动的用户引导与可恢复证据2026-11-14"></a>
### D-P6-KIT2-01：数据驱动的用户引导与可恢复证据

- guide-steps/guide-midi/extra 用稳定 ID、有界步骤、原子进度、独占锁、双哈希，冷启动检查 boot 时间。DryRun 用隐藏 Player/未观察答卷，非原版。用户同意后 WASAPI loopback 录默认设备全部声音，记 mix format、QPC、峰值/RMS/不连续、finally 释放；壁纸经 IDesktopWallpaper 备份/恢复每屏/幻灯配置，剩余计时不可恢复。反馈白名单排除资源、程序、壁纸私有路径；分析器不释放未知路径。真实 LFT 缺则跳过。[引导合同](verification/guide.md)。

- 命名 Cinema 用新版 v113 运行时；PLAY 检查点 fresh 重放，原生槽/companion 只改归档键，不改剧情/Status/资源；来源链 SHA 可追。普通/真分支前、堕落/生贄战斗解锁后末段区分证据。原版重存→Player 读回，按剧情位置配帧，不以正常时钟/局部栈差判失败。

<a id="d-p6-kit5-01"></a><a id="d-p6-kit5-01原生兄弟排序与显式套件层级2026-11-15用户probe-v3确认已合入main"></a>
### D-P6-KIT5-01：原生兄弟排序与显式套件层级

- 以样例静态＋用户 probe v3 确认普通同父 CP932 字节排序；场景绘制/逆命中/键盘用同表，缓存编码键，改名延后至追加/换父/不同优先级重排。原生键前置0、Unicode-only 前置1再 UTF-8（不能单用 FF）。内部拖影/菜单另有规则，不改查名或动画创建序。合成 kit 显式优先级、stage=−100000；默认探针保空值，Edit/Memo 不发不存在的构造项。仅合成生成器/审计按观察到的构造字段并集；通用 LSC 保手写扩展。Menu 自动宽度独立开放（COMP-MENU-AUTO-01）。
<a id="d-save-locations-01"></a>
### D-SAVE-LOCATIONS-01：按游戏隔离 Player 数据并保护原生存档（2026-12-28）

- 交互默认使用 `game-data`，存档位于 `<GameDir>/lmplayer_data/save/save.dat`。`player-data` 按游戏目录摘要在 `data/saves/<hash>/` 分开存放，`--save-dir` 可指定独立目录。目标存档缺失时只读导入 `<GameDir>/save.dat`，`trace --fresh` 跳过导入。`game-native` 直接读写 `<GameDir>/save.dat`，首次覆盖前保存 `lmplayer_data/save.dat.orig.bak`。
- `LM_DATA_DIR` 在没有命令行覆盖时强制 `player-data`，用于测试、场景和 trace 的只读隔离。不可写目标统一回退到 LocalApplicationData 的每游戏目录；自动化只记日志，普通交互显示一次警告。
- 每游戏数据根下的 `cache/` 集中存放 `fonts.json` 和 `snapshot-sha256.json`。两份索引使用 camelCase JSON，以 `"version": 1` 标识格式，版本不符或文件损坏时按需重建。`--font-cache` 只覆盖字体索引目录。`lmplayer_data`、每游戏数据目录和存档目录从 loose VFS 与快照哈希中排除，避免写入缓存或存档改变游戏内容身份。
<a id="d-ui-p0-agent-and-paths"></a>
### D-UI-P0：工具窗口按窗口 DPI 测量并隔离审计/文件夹状态（2026-12-30）

- Agent 控制窗口只在首次打开时创建，显示期间才运行审计刷新定时器；隐藏或关闭立即停止定时器。窗口线程消费不可变 Agent 快照，列表重建时按请求记录恢复选区和顶部可见项。
- Agent 控件的按钮、复选框和静态标签宽度使用当前窗口字体的 GDI 度量，并以窗口自己的 DPI 缩放。媒体替换包在菜单中使用二级子菜单，文件夹选择框为媒体包分配独立的 Shell Client GUID，避免与译文目录共享 MRU。

<a id="d-ui-theme"></a>
### D-UI-THEME：Windows 界面主题（2026-12-30）

- `UiTheme` 发布进程内的模式、系统应用颜色、高对比度和版本。`WM_THEMECHANGED`、`ImmersiveColorSet` 或高对比度通知触发重读；探测失败按浅色处理。窗口线程只接收唤醒消息，在本线程按各自版本更新。游戏循环只更新 DWM 窗框，工具窗口保留控件、焦点和编辑草稿。
- 启动器通过 `GlobalSettingsStore` 只改 `theme`。游戏内由 `PerformanceSettings` 管理已保存值和本次启动覆盖。跟随系统省略字段；`settings reset` 立即跟随系统，即使本次指定了 `--theme`。
- Windows 10 1809 的 UxTheme 序号 135 使用布尔签名，1903 起使用应用模式签名；133、135、136 都按可选导出解析。标题栏属性 20 失败时退到 19。高对比度优先，浅色恢复系统画刷、列表色及原生主题。
- 静态文字和输入框由父窗口提供文字色及同色背景画刷，原生控件处理输入、选区、IME 和滚动。深色子类绘制限于复选框/单选框、分组框、表头、状态栏和微调器。F3 菜单栏复用当前 DPI 的控制台字体和系统菜单矩形。离屏验收通过 `PrintWindow` 由系统合成窗口。
- 跨版本验收：在 Windows 10 1809、1903、2004+ 和 Windows 11 上打开启动器、F3、变量修改器及 F8，保留输入草稿，在不同 DPI 的屏幕间移动窗口。切换深浅色、系统应用模式和高对比度，检查标题栏、展开的菜单、表头、滚动条、输入选区和草稿是否同步更新或保留；记录系统版本、DPI 与截图。
