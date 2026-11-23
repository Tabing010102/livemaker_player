# 工程决策记录

本文件记录工程选择、依据、验证结果与后续修改条件。运行时语义及证据记录在
[`compatibility.md`](compatibility.md)。日期使用核实日期，不把待研究事项写成已确认结论。

## D-P6-RJ035854：交互脚本故障须在关闭窗口前说明原因（2026-11-23）

- Windows 普通交互游玩进入 `Faulted` 后，在游戏窗口销毁之前显示一次受该窗口拥有的中英双语错误框。使用刚写入日志的 VM 错误位置（脚本、行、PC）和原始错误内容；日志路径取自实际打开的文件，默认位置和 `--log` 自定义位置都有效。确认后退出，保留失败退出码。
- 使用现有交互判定，并要求没有正的播放时限。自动点击、有界、隐藏、虚拟时间、捕获、报告、场景、嵌入和验证运行不等待人工确认，继续写原有日志和报告。
- 这是 Player 在**无法可靠恢复**时的处理。2007 版在一些表达式错误后舍弃余下的表达式操作，未在该路径发现统一的报错对话框；不同指令的 PC、输出参数和已产生的副作用并不相同。没有把这种局部异常处理套到所有 VM/资源/存档错误，也没有用跳过失败指令来通过启动测试。[原版证据与实机实验](research/p6-rj035854.md#真正的脚本错误与交互提示)。

## D-P6-DIST-01：Windows 用户发行与桌面启动（2026-11-22）

- 沿用 `Directory.Build.props` 的 `Version`（首包 0.1.0），文件名使用版本和 RID，`build-info.json`、外部清单和两个 EXE 的产品版本都绑定完整 Git SHA。同一版本不在原目录静默覆盖其他提交。打包来自干净检出，源码用 `git archive <同一提交>`，含构建脚本和带出处的合成测试夹具。构建时间为本次生成的 UTC 时间，不承诺不同时间的 ZIP 逐字节相同。
- 用户 ZIP 顶层为同名目录，保留 `LiveMaker.Player.exe`，将未裁剪的翻译/资源 CLI 放在 `tools/lmplayer.exe`；两者默认自包含、ReadyToRun、原生自解包。白名单另含 GPL 全文、UTF-8 BOM/CRLF 中文说明及第三方声明。按用户 2026-11-23 要求，新增 `media/` 下的 LGPL FFmpeg 及 `licenses/ffmpeg/`，不含游戏、官方素材、系统字体或音色库。外部 manifest 记录解包文件、用户 ZIP、同版项目源码 ZIP 和 FFmpeg 对应源码 ZIP 的大小/哈希；SHA256SUMS 另覆盖 manifest，避免自引用。三个 ZIP 同址发布，旧版两 ZIP 清单仍可核对。
- 从 0.1.1 起，新版本可以放到已有发行目录旁。打包器先用共用的 `SHA256SUMS.txt` 核对旧包和解包文件，再加入新版本的条目；同版本不同提交或已改动的发行物仍拒绝覆盖。
- 利用 SDK `PrepareForBundle` → `GenerateSingleFileBundle` 间的 `FilesToBundle` 与将要嵌入的 `.deps.json` 双向核对每个 DLL（另识别应用的 R2R composite）。发现未审核包、额外 DLL 或外置运行文件即停止。依据还包括实际 raylib DLL 的 PE 版本、上游嵌入组件声明、对应 runtime pack 内原样复制的 LICENSE/THIRD-PARTY-NOTICES。NuGet 的测试、构建工具和其他 RID 不列入产品清单。
- 无参数启动 WinExe 原先只写日志，现显示简短双语拖放说明，保留最近游戏的日志；`--help --log FILE` 仍免弹窗。交互游玩取消默认一分钟上限，保留显式时限和自动化原有预算。Player 与 `trace` 的默认写入根迁至 `%LOCALAPPDATA%/LiveMakerPlayer`，沿用按游戏目录取摘要的存档布局，支持 `--save-dir` 指向已有进度。启动不再要求安装目录可写；未改 VM 或原版存档格式。

## D-P6-PERF-01：F4 分页性能标题（2026-11-22）

- 仅在 `AllowsDeveloperWindows` 允许的交互窗口处理普通 F4；吞掉该次按下直到释放，与 F6–F10 一样不触发游戏的“任意键”处理。带修饰键的 F4 不占用，尤其是手册明确用于退出的 Alt+F4。已核范围见 [COMP-REL-01](compatibility.md#comp-rel-01窗口标题自定义光标与离焦设置)。
- 帧、VM、进程数据分三页，切页重用最新完整样本，不把按键间隔当采样周期。`WindowCaption` 分开保存游戏标题和诊断后缀，同一帧合成一次；不从操作系统读回或拆解标题。沿用 Raylib-cs 8.1 的 `InitWindow(string)` / `SetWindowTitle(string)`：两者先 `ToUtf8Buffer()`，不依赖 ANSI 代码页，也不把诊断文字写回 `@Title`。
- 在 Player 的实际 `Update` 和呈现位置计数，复用 `InstructionCount`、`State`、`Location`；不打开 coverage、逐指令 trace 或枚举执行栈。真实单调时钟独立于游戏时间。一秒采一组 .NET GC / `Process` 计数，既不强制 GC 也不开后台线程。1% low 保存最近 600 个完整呈现间隔；环形缓冲与排序副本首次开启时分配，P99 每秒只算一次。关闭时不读时钟、进程计数或建立帧历史。自动化不创建采样器。指标口径见[用户说明](debug-console.md#f4性能标题)。

## D-P6-DEBUG-01：独立调试窗口与帧间命令（2026-11-22）

- 选择**同进程的两个 Win32 顶层窗口，共用专属消息线程**。Unicode Rich Edit 显示带色日志，系统编辑框/列表显示 CJK 并支持 IME。工具不属于游戏的 raylib framebuffer，也没有 `AllocConsole` 的进程关闭事件；`WM_CLOSE` 隐藏对应 HWND，只有游戏退出才回收窗口/线程。没有额外 exe、IPC 端点、第三方依赖或新的许可证；沿用 `net10.0`、裁剪与 Native AOT 发布配置。
- 比较过：独立进程也能隔离窗口，但要打包/定位第二个可执行文件并维护 IPC 生命周期；WinForms/WPF 会引入 WindowsDesktop TFM、裁剪/AOT 限制；游戏内面板会进入截图且无法在游戏窗口外使用。直接使用 Windows 自带的控件满足本次需求。
- Native AOT 发布只编译 Player 运行时依赖。Core 在该配置排除只被 CLI 调用的 `Verification/` 离线套件工具，以免其反射式 JSON 调用触发 IL2026/IL3050；保留 AOT/裁剪分析。CLI、常规构建和测试继续编译全部离线工具。
- `PlayerLog` 负责每行分级、排序、UTF-8 文件和有限的屏幕回看；窗口过滤与文件无关。`GameOptions.AllowsDeveloperWindows` 优先于开关及热键，覆盖有界自动化、隐藏、场景及验证。普通模式在首次切换之前不创建调试线程、窗口、变量快照或命令队列。
- **2026-11-23，0.1.1：** 交互 Windows Player 保留 F3 切换控制台，无需修饰键。样例、两份 mes-control、ADV-TYPE1 和手册未见专用 F3；仍须吞掉 F3，以免推进“任意键”脚本。旧版用帧快照判断组合键，会漏掉同帧短按或已松开的修饰键。现在游戏 HWND 记录首次按下，在帧间切换；两个工具窗口在子控件处理前使用同一规则。详见[复现和冲突调查](research/p6-debug-f3.md)。
- `DebugCommandQueue` 是平台无关端口：UI/测试提交命令、快照请求或修改，`DebugSession.RunPending()` 在游戏线程的帧间消费；暂停播放时也消费。UI 仅收到有界、脱离 VM 的数据。修改器按选中时的对象身份、字段与类型重新查找，防止调用栈返回、加载存档或表行替换后的误写；不通过表达式求值，也不触发存档。
- 其它平台在 Player 实现 `IDebugWindows` 的 `ToggleConsole` / `OpenInspector` / `Dispose`，在 `GameDebugger` 选择对应后端，复用同一日志和命令队列。Core 只暴露游戏线程上的系统项和帧参数查询；没有平台 API。详细用法见[调试控制台](debug-console.md)。

## D-P6-UX-01：交互控制、显示比例与播放时基（2026-11-23）

- F8 使用已有 CJK 文本渲染器在游戏画面内画出非阻塞字体选择框。与浮层共享逻辑坐标、输入隔离和按游戏语言保存的字体覆盖，不依赖原生字体对话框。列表只排版可见页，位置或倍率变化时更新缓存；确认走与 Shift+F8 循环相同的字体应用和当前页重排路径，取消不改字体。
- 标题使用 `Viewport.Fit` 的**物理帧缓冲**比例，不计信箱、不重复折算 DPI。仅交互游戏按「游戏标题、非 100% 比例、非 1 倍速、F4」合成；不变时不格式化、不发布。比例精度 0.1 个百分点，极接近但不等于原尺寸以 `<100%` / `>100%` 区分。VM 页补充帧率上限、同步请求及游戏速度，以区分目标和实测值。
- `ConsoleHelp` 同时定义命令名、参数数量、分类、双语说明/示例和快捷键。`ConsoleLocale` 为编译入程序的中英文本表，短命令及 VM 值/地址不翻译；Windows 用用户 UI LANGID，即使 invariant-globalization 的 Native AOT 也可选对默认语言。Win32 UI 仅读日志视图、发布队列请求；显隐、字体、游戏语言、全屏、缩放和截图在各自所有者线程执行。`shot` 读最后呈现的游戏帧缓冲，默认写到该游戏的存档目录，保留 raylib F12 原有位置和命名。
- `fps` / `vsync` 只请求主循环的目标帧率和驱动同步。`speed` 以 1/4 毫秒整数余数累计墙钟增量，支持 0.25、0.5、1、2、4 倍；换速不回算过去的时间，失焦暂停不积累欠时。只改 Player 提供给 VM/渲染的游戏时刻，不修改 VM 的调度、媒体采样或存档格式。设备音频正常速率，外部影片跟随混音器；无设备模式按原有游戏时钟消费 PCM。没有调试暂停/单步。自动化/验证不创建交互控制适配器，不影响虚拟时间或窗口标题。
- 控制台视图、文件输出以及 raylib 日志产生端的下限相互独立（默认 `info` / `trace` / `info`）；视图在 512 行内可回看，文件下限对**后续**写入生效。阈值在日志锁或游戏线程中变更。没有改 CLI 独立的机器可读输出。各项操作和边界见[控制台使用说明](debug-console.md)。

## D-P6-STEP4B：可恢复的检查点与独立的呈现/命中范围（2026-11-21）

- 识别本页原生完成位后直接恢复其源码页尾；有效的部分播放仍恢复行列、透明度和待发事件。遇到不能与当前重排匹配的字形流，仅该消息框退到最接近的重排页并显示全文，等待用户继续。诊断带对象名、页号、原因与脚本位置，发到使用者的 VM。未知的旧事件不重新执行。
- 官方长路线在可操作 Wait 取标题检查点。互通边界不是“第一次出现同名图元”；不为中途 Flip 构造已删除的旧面。`when.waitPc` 区分实际挂起的 Wait 与显示消息的来源 PC，等待中的目标菜单不提前选择。
- ScenePresenter 分别带入绘制、命中范围，两者都与父几何边界相交；只有绘制再叠加 `PR_CLIP*`。使用呈现器已有的窗口无关坐标，不引入平台依赖。
- 保留 automatic 槽14及同次原版自读负对照。另在嵌套调用里、Push 之前存48；真正的双向互通读48→由原版写24→Player读24。回调在读完空栈后 Push/改值/Pop，原有观察项不删。详见[调查](research/p6-step4b.md)。

## D-P6-KIT5-01：原生兄弟排序与显式套件层级（2026-11-15，用户probe v3确认，已合入main）

- 普通兄弟组件的优先级tie-break改为原生CompareStr：无符号CP932字节、区分大小写、短前缀在前；
  同一SceneGraph顺序驱动绘制、鼠标命中、键盘候选。每个对象缓存编码键，避免逐帧编码分配。
  改名不立即重排，追加/换父/不同优先级刷新同父键，匹配TList的排序触发点。
- Unicode-only名字没有原生表示，采用`1 + UTF-8`后置扩展键；原生键为`0 + CP932`，不依赖机器locale。
  不能用FF单独作分隔符，因为CP932自身允许FF字节；编码标签保证两域不碰撞。
  现有对象查找大小写语义和属性动画更新的创建序不是绘制tie-break，不随本轮修改。
- 原版内部拖影、菜单项及转场保留对象存在专门比较分支，保留其专用呈现路径；本次提交的直接证据范围为普通脚本组件。
- kit对编辑器支持PR_PRIORITY的可视对象显式分配递增层级，stage固定-100000；defaults探针保留空优先级、逐个创建。
  Edit/Memo不含该构造字段，采用无重叠布局。
  构造属性只允许样例261页与官方172表的观察并集；Menu宽高、Cinema缩放、PrevMenu构造鼠标回调、Timer父字段不再发出。
  通用LSC编译器仍保留作者扩展（KIT4规则），严格约束位于合成kit生成器和独立审计，不破坏历史源码。
- 用户`results-20261115-132802285`确认全部五项预测；协调者已将`238c01b`快进合入main并授权Phase B。
  正式全kit从新提交生成，历史kit及答卷保留；Menu自动宽度差异仅记录并通过主菜单对照采集，见COMP-MENU-AUTO-01。
  运行记录见`tmp/p6-kit5/phase-b/`。

## D001：工程基线（2026-11-14，已采用）

- SDK：`global.json` 固定 `10.0.404`，`rollForward=latestFeature`；解决方案为
  `LiveMakerPlayer.slnx`，全部项目为 `net10.0`（SDK 默认 C# 14）。
- `Directory.Build.props` 开启 `Nullable`、`ImplicitUsings`、`TreatWarningsAsErrors`；
  采用 SDK 自带分析器，固定 `AnalysisLevel=10.0`、`AnalysisMode=Default`，具体区域规则由
  `.editorconfig` 逐条启用。版本基线为 `0.1.0`。
- CLI 与 Player 都开启 `InvariantGlobalization`，入口注册框架内置
  `CodePagesEncodingProvider`，控制台输出使用无 BOM 的 UTF-8。
- Core 为格式与 VM 的无设备依赖层；Media 引用 Core；CLI、Player 分别引用 Core 和 Media；
  测试引用 Core 和 Media。
- 按计划不全局开启不安全代码，也不添加 `System.Text.Encoding.CodePages` 包。
- 项目以 GPL-3.0-or-later 发布；`LICENSE` 是 GNU GPL v3 全文，与参考仓库的许可正文一致。

## D002：区域无关规则的构建验证（2026-11-14，已验证）

`.editorconfig` 将 CA1304、CA1305、CA1307、CA1309、CA1310、CA1311 全部设为 `error`。
在 Core 中临时添加 `CultureAnalyzerProbe.cs`，分别调用无区域参数的 `ToUpper()`、
`double.Parse(string)`、无比较参数的 `string.Equals`、带 `CurrentCulture` 的字符串比较及
`StartsWith(string)`，执行：

```powershell
dotnet build src/LiveMaker.Core/LiveMaker.Core.csproj --no-restore
```

结果：构建按预期失败，六个规则均实际报告错误，共 7 条错误、0 条警告。探针随后删除，
正常构建恢复为 0 警告、0 错误。工作区验证日志为 `tmp/ca13xx-negative-build.log`。
这证明规则会在命令行构建中执行，而不只是编辑器提示。

## D003：依赖版本与许可（2026-11-14，已采用）

通过 NuGet V3 的 `https://api.nuget.org/v3-flatcontainer/<id>/index.json` 查询稳定版本，
以下版本统一写入 `Directory.Packages.props`；包引用预先放在各层项目中，避免 Phase 1
并行添加命令时竞争共享文件。

| 包 | 最新稳定版本 | 引用项目 | 许可与核实出处 |
| --- | --- | --- | --- |
| Raylib-cs | 8.1.0 | Player | Zlib，NuGet nuspec |
| FontStashSharp.PlatformAgnostic | 1.6.2 | Media | Zlib，NuGet nuspec |
| StbImageSharp | 2.30.16 | Core | Unlicense 或 MIT，NuGet nuspec |
| StbImageWriteSharp | 1.16.7 | Core | Public Domain，上游 README 的 License 小节；nuspec 无许可字段 |
| NVorbis | 0.10.5 | Media | MIT，包内 `LICENSE` |
| MeltySynth | 2.4.1 | Media | MIT，包内 `LICENSE.txt` |
| xunit.v3 | 4.0.3 | Tests | Apache-2.0，NuGet nuspec |
| Microsoft.Testing.Platform.MSBuild | 2.5.3 | Tests | MIT，NuGet nuspec |

`xunit.v3` 是包名；其当前稳定发布版本确实是 **4.0.3**，默认元包依赖 MTP v2 变体，
不能因包名中的 v3 而固定到旧的 3.x 版本。测试依赖都设置 `PrivateAssets=all`。

已检查的传递依赖许可：

- `FontStashSharp.Base`、`FontStashSharp.Rasterizers.StbTrueTypeSharp` 1.2.9：Zlib。
- `Cyotek.Drawing.BitmapFont` 2.0.4：MIT；`StbTrueTypeSharp` 1.26.13：Unlicense 或 MIT。
- xUnit 4.0.3 系列核心、断言及 runner 包，`xunit.analyzers` 2.3.0：Apache-2.0。
- Microsoft.Testing.Platform 2.5.3、测试扩展 2.5.2，以及 ApplicationInsights、
  Bcl.AsyncInterfaces、Win32.Registry、System.Security.AccessControl：MIT（各包 nuspec）。

出处：[StbImageWriteSharp README](https://github.com/StbSharp/StbImageWriteSharp#license)，
其余许可字段来自对应版本的 NuGet 包。后端选择及 Phase 0 验证见 D007。

## D004：CLI 命令发现（2026-11-14，已采用）

- 每条命令独立一个文件，放在 `src/LiveMaker.Cli/Commands/`，实现 `ICliCommand`。
- 接口包含 `Name`、`Description`、`Usage` 和
  `int Execute(CommandContext context, string[] arguments)`；参数不包含命令名。
- `CliApplication` 反射扫描自身程序集中的非抽象实现类，调用公开无参构造函数。
  命令名须唯一，使用 `StringComparer.Ordinal`；帮助列表按序数排序。
- SDK 自动包含新增 `.cs` 文件，不需要修改入口、注册表或 `.csproj`。命令构造函数应无副作用。
- `CommandContext` 提供标准输出、错误输出和命令目录；命令自己解析参数。
  退出码约定：成功 0、执行失败 1、用法错误 2。
- 当前实现 `help`、`version`，支持 `--help/-h`、`--version/-v` 和命令级帮助。
- 通过临时添加一个独立命令文件，验证自动发现与帮助列表更新；严格按 UTF-8 解码子进程
  标准输出及错误输出，确认日文与中文完整。共 13 项 CLI 检查通过，临时命令已删除。
- 反射扫描以未裁剪程序集为前提。当前单文件发布不要求裁剪；未来 Native AOT 阶段再评估
  源生成目录，保留“一条命令一个文件”的开发方式。

## D005：测试运行与资源辅助类（2026-11-14，已采用）

- `global.json` 的 `test.runner` 设为 `Microsoft.Testing.Platform`，测试项目开启
  `UseMicrosoftTestingPlatformRunner`，直接执行 .NET 10 的 `dotnet test`。
- 使用原生 MTP 集成，无需 VSTest 适配器或 `Microsoft.NET.Test.Sdk`。配置依据：
  [xUnit MTP 文档](https://xunit.net/docs/getting-started/v3/microsoft-testing-platform)。
- `LiveMaker.Tests.TestSupport.TestResources` 提供：
  - `SampleGameDirectory`：`LM_SAMPLE_GAME`。
  - `OfficialDirectory`：`LM_OFFICIAL_DIR`。
  - `SampleExtractDirectory`：`LM_SAMPLE_EXTRACT`。
  - `RequireEnvironmentDirectory(name)`：读取指定环境变量；未设置或目录不存在时调用
    `Assert.Skip`，测试报告为动态跳过。应在测试方法体内使用。
  - `FixturesDirectory`、`FixturePath(params string[] segments)`：定位测试输出目录的
    `fixtures/`，不依赖当前工作目录；合成夹具由 MSBuild 自动复制。
- 夹具源自 livenyan 提交 `7b898829e69c9ab5e03df41d65057b57085738d5`，共 47 个文件、
  81,530 字节；日文文件名及二进制原样保留，全部通过源文件 SHA-256 对照。
  出处见 `tests/fixtures/README.md`。
- 冒烟测试覆盖夹具定位、CP932 解码、三类可选外部资源。已验证：未配置环境变量或
  路径不存在时均为 2 通过、3 动态跳过；三类资源均配置正确时为 5 通过。

## D006：外部测试资源基线（2026-11-14，已准备）

工作区脚本 `tool/prepare_test_resources.py` 使用 `ZipFile(metadata_encoding="cp932")`
读取官方自解压 ZIP，使用 pylivemaker 1.2.1 的 `LMArchive.read` 解密、解压 VF。
脚本和产物均位于主仓库之外；源文件只读。命令：

```powershell
uv run --with pylivemaker tool/prepare_test_resources.py
```

| 语料 | 归档条目 | 解出文件 | 核对结果 |
| --- | ---: | ---: | --- |
| ADV-TYPE1 | 190 | 171 | 91 LSC、58 GAL、1 LCM、live.lpb、live.lpr，符合预期 |
| mes-control | 604 | 555 | 53 LNS、81 LSC、304 GAL、14 LCM、4 LPM、6 LMT、18 WAV、11 OGG、save.dat，符合预期 |
| 样例 VF v102 | 2,875 | 2,875 | 261 LSB、2,319 GAL、24 JPG、27 LPM、12 LCM、2 LMT、46 MID、175 OGG，符合预期 |

官方包条目数包含目录，因此条目数与文件数不同。ADV-TYPE1 保留归档内顶层 `ADV-TYPE1/`，
例如 `tmp/official/adv-type1/ADV-TYPE1/live.lpb`；mes-control 的 `save.dat` 位于
`tmp/official/mes-control/runimage/`。VF 输出固定在 `tmp/game_pylm/`，供后续差分及 MIDI spike 使用。
三份报告分别是 `tmp/adv-type1-extraction-report.json`、`tmp/mes-control-extraction-report.json`、
`tmp/game-pylm-extraction-report.json`，失败条目与数量偏差均为空。

工作区已有 `tmp/Game_runtime.exe`；已核实长度为 1,977,856 字节，SHA-256 与
`Game.exe` 的对应前缀相同，可直接供 IDA 使用。

<a id="d007"></a>
## D007：后端选型（2026-11-14，已采用）

- 选择 **Raylib-cs 8.1.0 / raylib 6.0**，窗口、渲染和单条 PCM 输出留在 Player。
  Windows 编辑框使用平台文本输入桥接（Q4），Core/Media 保持平台无关。
- Windows x64 / .NET 10 / RTX 5060 / OpenGL 3.3 / WASAPI 上，窗口、离屏纹理、shader、
  黑边缩放、加算、隐藏截图与 C# 原生音频回调均通过；九个自动场景退出码均为 0，Release 构建无警告或错误。
- 裸 `GetCharPressed()` 不满足无损文本输入，桥接工作量纳入 Player。SDL3 的五方面接口已作文档/源码评估，
  尚未运行验证；若以后需要统一跨平台 IME，再重新评估后端。
- 依据：`tool/spike/RESULTS.md` §1、§3–§6；入库摘要见
  [Phase 0 spike](research/phase0-spikes.md)。证据为 `tmp/spike_results/run-summary.json`、
  `build.log`、`render-{visible,hidden}.json`、`audio-sine.json`、`ime-burst.json`。
  这些是已完成的 spike，不表示 Player 功能已全部移植。

<a id="q1"></a>
## Q1：带前缀文本事件的派发规则（2026-11-14，已解决）

- 事件模型采用“原始字节 + 去前缀载荷 + `EndBatch`”。`\x01` 是 `<EVENT END>` 的磁盘编码，
  加载时剥离；它结束当前连续事件批次，不表示引擎内置事件。
- 播放器按顺序收集事件，等已显示文字渐显结束后提交非空载荷到 ONNOTIFY 脚本队列。
  空 END 只保留批次边界。参数复现 Delphi `TStrings.SetTextStr`，不能简单按 CRLF Split 后保留尾空项。
- PAUSE、WAIT、MOTION 等仍交给游戏小说系统；原版无 ONNOTIFY 时不派发。
  计划中的最小内置兜底属于播放器额外策略，不算已证实的原版行为。
- 依据：官方 `text.html` 的 EVENT/END、模板事件脚本，以及
  **`tmp/Game_runtime.exe`（ImageBase `0x10000`）** 的加载 `0x15A4C0`、播放 `0x1559DC`、
  通知 `0x130830` → 队列 `0x17150C` → 调度 `0x18C34C`。
  详见 [Q1/Q13 研究](research/ida-q1-q13.md#q1) 和 [COMP-0001 起](compatibility.md#comp-0001)。
- 数据核对：再次执行 `tmp/notes/verify_q1_q13_data.py`，所有断言通过，三份派生报告 SHA-256 均未改变。
  历史返回、快进、读档恢复的全部状态组合仍需后续验证，不影响 END 用途的确认。

<a id="q4"></a>
## Q4：中文 IME（2026-11-14，方案已解决）

- 决定在 Player 实现 Win32 文本输入适配器：获取 HWND、子类化 WndProc、维护完整提交队列，
  读取 IMM 组字和光标，关闭前恢复窗口过程。原生 `GetCharPressed()` 每帧最多保留 **16 个字符**；
  一次送入 34 个 Unicode scalars 时只保留前 16 个，桥接保留全部 34 个。
- 普通提交从 WM_CHAR/WM_UNICHAR 收集并处理代理对；自绘组字从 GCS_RESULTSTR 接收结果，
  不再把对应 WM_CHAR 重复入队。组字文本与提交文本分开，`ImmGetCompositionStringW` 长度按字节处理。
- 使用 CFS_RECT/CFS_EXCLUDE 定位，逻辑 caret 经黑边、缩放、DPI 转为客户区坐标。
  本机微软拼音仅移动 caret 时，已显示的候选条不会立即移动；下一次组字编辑才刷新。
  API 成功及回读坐标正确不等于候选 UI 已移动；无输入时的实时定位仍待后续验证。
- 真实微软拼音“你好”提交与组字已验证；非 BMP 字符通过 Unicode 注入验证。
  多 DPI、窗口缩放、长句、其它 IME 与真实扩展汉字候选尚未覆盖。
- 依据：`tool/spike/RESULTS.md` §6；[输入研究](research/phase0-spikes.md#ime)。证据：
  `tmp/spike_results/ime-{inject,burst,pinyin}.json/.jsonl`、`ime-pinyin-custom-refresh.json/.jsonl`、
  `ime-custom-refresh-{first,second}-position.png`，延迟对照 `ime-custom-{first,second}-position.png`。

<a id="q5"></a>
## Q5：TTC 字体 face 选择（2026-11-14，方案已解决）

- FontStashSharp.PlatformAgnostic 1.6.2 默认 loader 对本机 `msgothic.ttc`、`msyh.ttc` 均报
  `stbtt_InitFont failed`；`CreateFont(data, 0)` 中 0 是 sfnt 偏移，默认 loader 没有按 face 求偏移。
- 采用“系统字体名称 → TTC 路径/face index → 内存独立 sfnt → AddFont”的加载链，按需缓存选中 face。
  后续将 **`tool/spike/TtcSplitter.cs` 移植到 `LiveMaker.Media`**，系统 TTC 仅在原位置读取。
- 拆分保留该 face 各表，重写相对单字体的表偏移、4 字节补齐，删除失效 DSIG，
  重算表校验和及 `head.checkSumAdjustment`（整文件和 `0xB1B0AFBA`）。
- 两个 TTC 共五个 face 全部通过校验和、原 TTC glyph index 对照、缺字检查、PNG 非空及 RGBA 往返检查。
  其它 TTC、CFF、可变字体与完整 Unicode 排版仍需后续覆盖。
- 依据：`tool/spike/RESULTS.md` §7；[TTC 研究](research/phase0-spikes.md#ttc)。证据：
  `tmp/spike_results/fonts.json`、`msgothic-face-{0,1,2}.png`、`msyh-face-{0,1}.png`。

<a id="d008"></a>
## D008：指定帧截图与离屏 alpha（2026-11-14，已采用）

- 图像回归采用隐藏窗口创建真实 GL 上下文，渲染到指定帧后回读最终离屏纹理，
  翻转 OpenGL Y 方向、导出 PNG、重新解码断言像素。spike 在第 60 帧验证黑边、shader、加算、方向；
  可见/隐藏两份 PNG 的 SHA-256 相同。测试环境仍需要桌面会话与 GPU。
- 不透明场景目标采用 `BlendMode.CustomSeparate`：RGB 为 `SRC_ALPHA/ONE_MINUS_SRC_ALPHA`，
  alpha 为 `ONE/ONE_MINUS_SRC_ALPHA`。默认混合把目标 alpha 降至约 0.75，后续合成二次变暗；
  修正后亮度块由 `52,41,40` 变为预期 `70,55,53`。
- 后续透明中间纹理须明确直通/预乘 alpha 约定；本次不透明场景结果不能代替所有合成路径验证。
- 依据：`tool/spike/RESULTS.md` §4；[渲染研究](research/phase0-spikes.md#render)。证据：
  `tmp/spike_results/render-visible.png/.json`、`render-hidden.png/.json` 及 console 日志。

<a id="d009"></a>
## D009：音频回调、格式与缓冲（2026-11-14，已采用）

- 软件混音器向一条 Raylib AudioStream 输出 **48 kHz / float32 / 交错双声道**。
  采用 `SetAudioStreamCallback`、静态 `[UnmanagedCallersOnly]` Cdecl 回调，
  `delegate* unmanaged[Cdecl]<void*, uint, void>` 的 uint 为帧数，缓冲样本数为 `frames * 2`。
  不依赖 UI 每帧推送供数。
- `SetAudioStreamBufferSizeDefault(1024)` 是请求值：半缓冲 21.33 ms、双缓冲 42.67 ms。
  本机 WASAPI period 为 1440 帧（30 ms），推送式子缓冲会至少扩大到该 period；
  **回调路径直接供数，绕过推送双缓冲**，本次实际每次请求 480 帧（10 ms）。不能把双缓冲时长当实测输出延迟。
- 5 秒正弦收到 500 次回调、240,000 帧，回调耗时 P95 0.0167 ms、最大 0.0284 ms；
  无异常或超预算回调。未测物理播放延迟，亦无公共 underrun 计数。
- 播放位置按实际消耗的 PCM 帧推进；MIDI spike 是离线合成后回调读出，未验证回调内即时合成。
- 依据：`tool/spike/RESULTS.md` §5、§8 与 raylib 6.0 `raudio.c`；
  [音频研究](research/phase0-spikes.md#audio)。证据：`tmp/spike_results/audio-sine.json`、
  `audio-midi.json`、`audio-sine-console.log`、`midi-console.log`。

<a id="d010"></a>
## D010：MIDI 合成与循环（2026-11-14，已采用，循环待实现）

- 采用 MeltySynth 2.4.1。GeneralUser GS 1.471 下，DS-ba04 的 74.560625 秒 PCM 用时 1.5411 秒，
  **48.38 倍实时**（不含 JIT 预热、音色库加载）；RMS 0.084747、peak 0.562326、削波样本 0。
  独立 tempo-map 与库时长相差 0.256 ms；音色库加载约 64.4 ms。
- 全部 46 个 MIDI 中 **43 个含 CC111 循环点标记，共 46 条事件**，循环支持是样例必需项。
  实现要保存并使用循环点；多标记、起点选择与控制器状态恢复等精确行为再按原版核对。
  本次 `Play(..., false)` 未启用循环，Meta06 标记也不能全部当循环点。
- block size 为 64，到时间线尾 EndOfSequence 仍为 false，补两个 block 后才为 true；
  不以 block 级 sequencer position 代替声音对象的消耗帧位置。尾音策略与时间线长度分开处理。
- 依据：`tool/spike/RESULTS.md` §8；[MIDI 研究](research/phase0-spikes.md#midi)。证据：
  `tmp/spike_results/midi.json`、`midi-survey.json`、`audio-midi.json`、`sample-midi.wav`。
  性能限本机单曲；未与原版 Windows MIDI 音色逐采样或听感对照。

<a id="q11"></a>
## D011 / Q11：音色库来源与分发（2026-11-14，P6-MIDI 采用）

- 默认来源链为用户 SF2 → 自动发现 SF2 → Windows 系统 `gm.dls` → 保持时间线的静音。
  `MidiBank.Candidates` 集中定义顺序；`--midi-bank auto|system|none|FILE` 可直接覆盖来源策略，便于后续调整。
- Windows 的 `gm.dls` 只读，以内存 SF2 接入 MeltySynth；不缓存到磁盘，不分发系统文件或其转换结果。
  原版自己音序并向 winmm MIDI 设备发送消息；默认 mapper 并不保证所有用户都选中 Microsoft GS Wavetable Synth。
  DLS 包络/控制器与驱动声音并非严格相同，近似范围及实机实验见 [`audio.md`](design/audio.md#p6-midi)。
- **发布默认不带音色库**。显式 `build/publish.ps1 -SoundFont FILE.sf2 -SoundFontLicense FILE` 将用户 SF2 和完整许可放进包的
  `LiveMaker.Player/soundfonts/`，清单记录两者 SHA-256；不自动下载。已验证 **GeneralUser GS 1.471** 可作此可选来源。
- 文件为 31,281,186 字节；固定镜像提交 `8fe2798d527f1dfa2d58baf78ac7b1820a575703`；
  SHA-256 `F45B6B4A68B6BF3D792FCBB6D7DE24DC701A0F89C5900A21EF3AAECE993B839A`。
- 作者 License v2.0 允许私人/商业音乐创作、用于软件项目及修改音色库或包装；网站转载可链接作者页面
  或自托管，不直链作者下载文件。原文同时披露部分历史采样来源无法完全确认。
  这是自定义许可，不能沿用 MeltySynth 的 MIT 或播放器 GPL 标签；若随包分发，保留完整许可和来源。
- 依据：`tool/spike/RESULTS.md` §8“SoundFont 与许可”；
  `tmp/soundfonts/GeneralUser-GS-1.471-LICENSE.txt`、同前缀 README、`tmp/spike_results/midi.json`，
  [固定镜像](https://github.com/ROCKNIX/generaluser-gs/tree/8fe2798d527f1dfa2d58baf78ac7b1820a575703)。

<a id="d012"></a>
## D012：原生库发布边界（2026-11-14，方案已采用，发布待验）

- 发布指定 `win-x64`，保持 Raylib-cs 8.1.0 与 raylib 6.0 配对；包内已有
  `runtimes/win-x64/native/raylib.dll`，无需另下 GLFW，不混用其它 RID 的库。
- 当前 DLL 为 PE `0x8664`，静态导入 KERNEL32/USER32/GDI32/WINMM/SHELL32；未发现独立 VC runtime
  静态导入，仍依赖操作系统图形、音频与驱动。Windows 系统 DLL 不复制到分发包。
- 自包含单文件若要包含 native，需 `IncludeNativeLibrariesForSelfExtract=true`；
  Windows 默认释放到 `%TEMP%/.net`，可用 `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 指定位置。
  本次仅核对发布文档，尚未做自包含 publish 运行验证。
- 保留包内 Raylib/GLFW、FontStashSharp、MeltySynth 等第三方声明；系统 TTC 不随包复制，SoundFont 依 Q11 处理。
- 依据：`tool/spike/RESULTS.md` §9；[分发研究](research/phase0-spikes.md#distribution)、
  `tmp/spike_results/native-imports.json`、NuGet 包资源清单及
   [.NET 单文件文档](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)。

## D-P3-01 / Q12：Unicode LSB v1（2026-11-14，已采用）

- 采用文件级 `LMU8` 魔数，后接原版 LSB 头；长度字符串严格 UTF-8，TWdChar 为小端 UTF-16 码元。
- 代理对占连续两个 glyph；读取保留文件模式，默认写回沿用模式；显式转扩展不修改原模型。
- 共用既有指令/TpWord 布局，只在读写上下文中选择编码，原版逐字节往返行为保持。
- 定义与限制见 [`formats/lsb-extended.md`](formats/lsb-extended.md)；验收覆盖全部 15 个指令版本与 7 个 glyph 版本的独立夹具。

## D-P3-02：页段样式与锚点交换协议（2026-11-14，已采用）

- VNTT JSON 只使用 name/names/message；旁车保存资源相对路径、指令索引/行号、页序号、源 SHA-256 和名字映射依据。
- Style/EndStyle 明确标记完整 Decorator、链接、速度、条件区间；Ruby/EndRuby 将注音随页导出。
  所有控制/样式标记恰好一次；身份回填复用原 glyph，Ruby 改动复制局部表项。
- 页哈希只包含该页 glyph 与实际引用表项，不包含全块引用计数，避免其他页的独立修改使此页无故失效。
- 译文与锚点数量不同不能可靠推断顺序错位位置，因此整份脚本目录跳过；其他脚本照常应用。
  其他校验按条目拒绝；离线与内存路径共用实现。
- 纯运行时名字表由 `CreateNameTableOverride` 在源锚点验证后生成内存字节；离线名字表用 UTF-8 BOM。
- LCM 当前只定稿文字轨目录及内存替换，没有另创 Unicode LCM 二进制；样例/官方 LCM 无文字轨，使用合成文件验证接口。
- 协议、manifest、统计与 Phase 4 接口见 [`design/localization.md`](design/localization.md)。VNTT 验证采用严格对照 JsonScript.cs 的独立格式/字符串枚举测试。

## P2-M：媒体与呈现基础设施（2026-11-14）

- Media 采用独立 `AudioClip/AudioMixer` 与 `TextFragment/TextLayoutResult` API；
  Player 接受已经按后→前顺序排列的 `PresentationList`，不引用 VM 或抢占 Core/Host 接口。
  VM 场景树、TpWord 样式字段、声音属性单位和 IScreenCapture 由之后的集成适配器连接。
- 混音器按消耗帧用整数相位推进，音频线程仅混音；OGG/WAV 解码和 MeltySynth MIDI
  离线合成在回调外，优先可预测性，代价为 PCM 内存。缺 SoundFont 使用无样本缓冲的静音时间线。
- 已迁入 TTC 拆分器、系统字体多语言 name 表索引、FontStashSharp fallback；
  字形与场景直接在最终输出分辨率绘制，atlas 明确使用 NonPremultiplied。
- Win32 文本输入桥接隔离在 Player，IME/完整 Unicode 队列由自有 HWND 接收，
  不依赖 Raylib 每帧最多 16 个字符的队列。候选条延迟刷新仍沿用 Q4 边界。
- Player 的原生边界局部启用 unsafe；新增独立 `LiveMaker.Player.Tests` 加入 slnx，
  GPU/窗口/设备测试由 `LM_GPU_TESTS=1` 门控，默认动态跳过。
- livenyan 生成器已复制到 `tests/fixtures/tools/gen_fixtures.py`（保留来源/GPL），
  补帧尾两个矩形计数，删除人为 junk；只更新五个 GAL 与两个包含 bg.gal 的归档。
  所有生成的 LSB 都逐字节核对，原有 LSB 保持不变；C 线临时修正代码已去掉。
  这取代 `docs/formats/gal.md`“夹具问题及处理”里当时的临时方案。
- CC111、多标记、OGG 标签和禁则的证据边界见 COMP-MEDIA-01–04；
  NVorbis 0.10.5 单个样例的 2048 帧尾部短读显式记录为 PaddedFrames，后续需修复或升级核对。
- 设计/API/复现说明：[`audio.md`](design/audio.md)、[`text-rendering.md`](design/text-rendering.md)、
  [`presentation.md`](design/presentation.md)。不新增依赖包、不分发系统字体或 SoundFont。
- 验收：全解决方案构建 0 警告/0 错误；三个资源变量 + GPU + SoundFont 下 180/180 通过，
  无外部资源变量时 159 通过/21 跳过；OGG、MIDI 演示各 90 帧截图并自动退出。

## D-P2-VM-01：统一 IR、确定性宿主和可观察的缺口（2026-11-14）

- 文本表达式生成既有 LiveParser 操作，运行时共用同一求值器；左值引用独立于值，保留数组元素、
  变更函数与输出参数。函数库分为纯函数/DB 与 VM/宿主两层。
- VM 唯一时间入口为 `Update(now)`；随机数显式种子，日历默认 2000-01-01 加虚拟时间。
  调用栈、通知队列、计时器、页游标全是同步状态，无设备和系统时钟依赖。
- Core/Host 的 ITextMeasurer、IAudioHost、IScreenCapture 加上 ISystemHost 可注入；默认无头实现
  使用确定性估算、静音媒体时间线和无外部副作用的返回值。真实混音器和布局由后续集成适配。
- IDA/样例指出 Sound 毫秒与手册 100 ns 存在冲突（COMP-VM-09）；当前接口明确毫秒，
  不在集成时无条件转换成脚本 100 ns。
- `unimpl:*` 聚合次数和首次位置；未知已编号函数返回默认，未实现指令跳过；表达式非法、数组越界、
  找不到脚本等仍进入 Faulted，避免靠吞异常伪造成功轨迹。
- `trace` 的自动选择只针对可用普通菜单/键盘预览菜单，避免点击常驻工具栏；它是测试输入策略，
  不属于原版事件语义。常规预算耗尽提示疑似死循环，用户指定总步数耗尽正常返回。
- main 的 P3/P2-M 已合并（b5dd57a），复用其修正后的 GAL 夹具；运行时翻译和实际呈现留给集成任务。
- 详细 API、证据边界和未决事项见 [`design/vm.md`](design/vm.md)。

## D-P4-CM-01 / Q3：设备无关 Cinema 与组件动作（2026-11-14，已采用）

- Q3 的 LMT 格式和普通组件动作求值已完成，复用 LCM 模型；不依赖 VM、Player 或音频设备。
- Core 返回类型化可视状态和区间声音事件，资源元数据由回调提供；实际资源路径/像素、字体、混音和转场合成由宿主适配。
- `CinemaTimeline` 是确定性随机访问，重复播放按逐帧语义展开；`CinemaPlayback` 另保留原版大步跨循环时的取模/时钟重设差异，避免隐藏步长依赖。
- `MotionSource` 明确单宿主属性替换、锚点、保持终态与不同组件的属性所有权；宿主不得再次叠乘自身 Alpha 等被忽略的属性。
- 原格式字段保留：OpacityCurve 加 RotationCurve 正名别名，ExtraPosition 加 BlurSpan/BlurDelay，Parameter 加 Priority；不破坏原字节与格式层调用方。
- 粒子/火焰先输出参数、范围及明确未实现状态；拖影/转场输出已求值参数。这些不阻塞 35 个真实文件的全时长求值。
- 设计、出处、验证统计与集成提示见 [`design/cinema.md`](design/cinema.md)；图片/报告仅存 worktree 的 `tmp/cinema/`。

## D-P6-LSC-01：提前支持直接工程加载（2026-11-14）

- 172 个官方 LSC 中 42 个 XML v200、130 个 LiveMakerB101–104；两个入口统一编译为现有 LSB v117 / LMU8 模型。
  复用 ExpressionParser、LiveParser、TpWord、VM；不生成游戏目录内的中间 LSB，也不安装编辑器。
- `LprProject` 提供常量、标签宏、启动设置；LPB 优先，缺失时由 `VmProjectLoader` 将 LPR 映射为启动设置。
  VFS 各层 `.lsb` 优先、同名 `.lsc` 回退；Transform/翻译缓存接口继续适用。
- 符号标签保留在 Page 字符串，由 VM 现有引用解析器处理；源 GameSave 的 Page 也可带标签，
  后续存档宿主应使用同一引用解析规则，不能假定 Label 数值非零。
- `.lns`/`.prj` 是编辑器二进制，runimage 已包含生成的运行流程和富文本；只实现 TextIns 标记编译。
  pylivemaker 的读取入口和标记编译器不足以直接加载原生工程，采用独立的语料驱动实现。
- Q9 的替代目标部分达成：mes-control 可以直接初始化至标题，显式进入首场景后首句验证通过；
  ADV-TYPE1 是缺少游戏专属生成脚本的模板，直接加载将准确报告缺失标签，不能作为完整测试游戏。
- 86 个同名小说系统脚本的逐文件对照、修正项、trace 阻塞和后续样式证据边界见
  [`formats/lsc.md`](formats/lsc.md)、[`lpr.md`](formats/lpr.md)、[`lns.md`](formats/lns.md)。
- 已合并 main `d33281b`；图形入口复用 VmProjectLoader。依据合入的 COMP-INT-02/03 校正原生字体样式槽位和 IM_LCLICK，
  合并后构建、资源/无资源全量测试均通过，证据统一保存到工作区 `tmp/p6-lsc/`。

## P4-SAVE：原生存档与 VM 的边界（2026-11-14）

- 实现 Status103、slot v138/v200 的有序通用字段树，保留未命名 native 字段、结构 padding、
  CP932 原字节和 Extended80。格式模块不引用 VM，也不另创 JSON 游戏快照代替原版格式。
- 对象/调用帧/变量不是无结构的 entry blob；原版明确有长度且依赖外部布局的 glyph 状态、
  暂停命令帧、定宽 DB 单元则保留原始块及结构边界。
- 活动指令没有 opcode 标签，因此 `SaveReadOptions.ResolveCommand(script, pc)` 是必要的格式上下文，
  由宿主查询 LSB，缺失时明确报错；不通过扫描 magic 猜后续变量表位置。
- 只支持有证据的内部版本 138/200 和 Status103，其它版本拒绝。外层仍使用 VfArchive/VfWriter；
  未改条目重用原压缩块，改条目重建。`save:` 原生键通过 staging + AddRaw 保留，不放宽实际磁盘路径规则。
- VM 需要普通/持久变量与 DB 分区、两个场景 base、Cabinet 作为父子移动、完整帧/队列/文本状态；
  先原生恢复、后调用脚本回调。生成新的“可恢复字形布局状态”是 VM 集成工作，不能由格式层虚构。
- 存档输出路径显式传入，格式层只创建新文件。Player 依计划选择自己的存档目录。
- 证据、布局和后续原版样本请求见 [`savedat.md`](formats/savedat.md)、
  [`save-and-cabinet.md`](research/save-and-cabinet.md)。Q2 核心设计已解决，PushVar 非空栈的原版加载疑点保留。

## D-P2-INT-01：Player 适配层与验收（2026-11-14）

- `GameApplication` 负责 VFS/LPB/翻译包、窗口及宿主生命周期；`ScenePresenter` 展平对象树，
  `SceneInput` 共用呈现命中区域。Core 只增量暴露已求值 glyph/版本号、真实测量请求与音频控制，
  保留小说系统事件和虚拟时钟模型。
- 文本变量在 VM 求值一次，Media 排版重用其结果；不在绘制时求值未来表达式。布局和消息光标
  共用 `VmTextMeasurer`；逐字期按已揭示前缀重排，Ruby 的更精确稳定布局留待后续。
- IDA 将声音单位冲突落实为此目标的毫秒接口（COMP-INT-01）；TimeSpan.TotalMilliseconds
  是唯一边界换算。交互播放按声卡 PCM 消耗推进，快速自动化按虚拟时间离线消费同一混音器。
- 窗口默认限时 60 秒，自动化可按页、时间、帧退出；隐藏截图的文本断言采用“有文字/去文字”
  两幅画面的像素差。页完成先保存呈现列表快照，避免同轮通知清屏影响证据。
- 正式游戏入口继续保留 `--demo`。`--lang` 接库层锚点替换、资源覆盖与字体名字；不新增包。
- 此阶段几何默认值为zoom256/float1、brightness0（brightness已由D-P4-FX-01改为目标运行时的255）；父alpha不乘子文字，鼠标忽略值按枚举解释。
  这些来自实际集成发现，证据与限制见 COMP-INT-02/03。
- 当前验收及命令见 [`design/player.md`](design/player.md)，资源、截图、探针、DLL 副本和 IDB
  均保存在工作副本 tmp，不进入仓库。

## D-P4-CMINT-01：Cinema 状态接线与透明转场（2026-11-14）

- 单个 SceneCinema 管理组件的 Timeline / Playback / MotionState / 声音根轨；VM 只接虚拟时间、VFS 元数据与 IAudioHost。
  内容呈现放在独立 ScenePresenter.Cinema / PresentationRenderer.Cinema，保持格式、调度与 GPU 的边界。
- Motion 求值后的属性不与宿主原值二次叠乘；显式改坐标只刷新该轴锚点。表面常量统一为表空串、裏 U+0001。
- 中间转场表面使用透明预乘 RGB，最终再合成到场景。普通源继续使用直通 alpha；两者在渲染边界明确区分。
  时间轴加算强度不夹到255，GPU shader 在 RGB 上放大以保留 Opacity600。
- mes-control 暴露的 PR_COUNT、确认图 LMT 完成和 ONIDLE 返回饥饿属于标题接通的必要修复；其余预览菜单动画交给后续组件任务。
- 新增可多时间点截图及延后自动点击参数。测试产物改到工作区 tmp/p4-cmint（或 LM_TEST_OUTPUT），合成/真实资源均有隐藏窗口回归。
- 粒子、火焰、拖影、非基础转场仅保留数据并报告；不把本次截图当作这些效果已完整实现的证据。
- 合并 `main b738b38` 后扩展 SavedObject：Cinema / Motion 的精确时钟、锚点、完成/循环状态与预览确认图进度进入现有播放器补充条目。
  资源和音频句柄重建，完成事件不重放；非 Timer 的无效 TimerRemaining 固定为0，保证 Cabinet 保存/恢复的续行指纹稳定。

## D-P4-TEXT-01：完整布局与源身份分离（2026-11-14）

- 预求值 token 保存 SourceIndex 与 LayoutIndex；分页/揭示不更改原 TpWord 和翻译锚点。
  完整显式段落排版后裁取自动页，保留 Ruby 组、跨页缩进和 source→reveal 对应。
- 变量和条件在 TextIns 插入时求值，历史冻结结果；这是确定性播放器策略，原版变量变更导致历史错位的行为不仿制。
- 历史核心不创建固定引擎菜单；注册格式、像素范围、DisplayOnly 作为游戏 LOG 界面的底层接口。
- 已完成原生字形页采用有验证的源状态计数恢复，避免被现代字体改变分页阻断官方存档。
  半页使用重建布局的严格校验；补充条目保留精确时间/Unicode，不用页首重放替代恢复。
- 原生字形块和历史源范围现在写入 VF；通用原版运行时反向读取仍待受控实验。
  设计、测试与已知容量边界见 [`design/text.md`](design/text.md)。

## D-P4-SAVEINT-01：原生条目与播放器续行补充（2026-11-14，待完整互通验收）

- 原生 VF、Status103、v200 slot 作为结构入口；原生字段树和未知值保持可编辑/可回写。
  尚未对齐的运行态使用同 VF 的 `LMPLAYER_VM_<n>` / `LMPLAYER_STATUS` 补充条目，源生成 JSON，
  以原生条目 SHA-256 绑定，拒绝错配。Unicode 字符串也在此保留，不伪造 UTF-8 原生格式。
- 此方案使当前 VM 的精确续行可独立验证，但**尚不满足原版槽位完整互通**。官方 v138 的
  4,049 字节 GlyphState 在重建布局前不能消费；无补充条目的此类原生槽位明确拒绝，不能从页首重放。
- Player/trace 最初默认写程序目录 `saves/<游戏目录路径摘要>/save.dat`（发行版位置见 D-P6-DIST-01），允许 `--save-dir`；
  原游戏存档只读导入，同目录临时文件原子替换播放器文件。Status 在启动加载、存档和正常退出写入。
- 新 VM 的指纹校验覆盖原生结构与补充续行数据；原版可读性必须另作互通验收，不能拿解析器往返替代。
- 已合并 P6-LSC，符号 GameSave 回调解析后写数值 PC；统一原生 BACKSURFACE 的 `\x01`，修复 Cabinet 的后台边界。
- Q6 在 TSV 导入边界落地，语言包名字表在 DB 加载前内存注入，显式资源覆盖优先。
- 设计、已覆盖状态及下一步见 [`design/save.md`](design/save.md)。本阶段实现与原计划的偏离需协调者审阅。

## D-P4-FX-01：独立属性运动与共用效果光栅（2026-11-14）

- PropMotion是SceneGraph中的独立非可视对象，使用虚拟毫秒、延迟初值捕获和目标身份；经统一setter更新，保存扩展补齐精确续行。
- Flip/Cinema共用独立GLSL光栅入口，编号保持原生0–38；参数链与几何策略分离，后续对照只需替换效果公式。
  DifferenceOnly暂按同位置像素差，空遮罩退相应基础效果，均明确标为推测。
- 亮度联合修改属性默认/夹取、Motion拥有值、普通组件/文字/Cinema和shader，统一255中性；旧加性保存值有模型标记和近似迁移。
- 缺图采用透明8×8并保留资源来源诊断，不增加游戏专属路径别名；三个已知路径在原始归档和散文件均实际缺失。
- 追查フィーナ无脸后，按原生可视SetName改为冲突时保留旧对象为`_2`及递增后缀；CHANGECG随后能继承旧几何/Z。
  正确表情SOURCE本来已加载；三条缺图诊断与眼睛表情层不同。Create/Rename保留子树和motion身份，非可视替换语义维持。
- MIDI默认由FirstCc111改为FirstEvent，依据普通repeat/TLoops/CC7插入链；显式CC111作为扩展，离线PCM的控制器累积差异保留。
- 合并main的P4-TEXT后继续使用稳定布局和逐字opacity；文字与行内图参加亮度及转场，不增加前缀重排。
- 全部证据写工作区`tmp/p4-fx/`，未执行原版或桌面自动化；粒子/火焰/拖影历史留待后续。设计和对照实验见 [`effects.md`](design/effects.md)。

## D-P4-UI-01：状态、身份和用户通知（2026-11-14）

- 控件状态放在 Core 的 `SceneObject.Control`，Player 只生成与绘制相同几何的命中区、转交输入。
  原始菜单索引不因隐藏/禁用而改变；活动项、PrevMenu selected、Menu checked 分开。
- 程序 VALUE setter 不产生用户通知；拖动/按键经 `ChangeControlValue` 夹取、判变化后通知。
  历史模块据此接 CallHist，避免程序同步滑块时形成递归反馈。
- 数字控件的状态图片为横向拼接格，与 GAL 时间帧独立。按原图身份缓存裁片，使截图资源替换自动失效。
- 单焦点、左右键独立捕获、虚拟时钟 repeat；400/50ms、Tab 顺序、祖先命中限制和拖出取消为明确的当前策略，
  不冒充已完成原版动态对照。Escape 交回游戏，自动化依旧受退出时限约束。
- Edit 的提交和组字分离；Unicode 字素编辑、只读复制、焦点 caret/IMM 适配全部经过 SceneInput。
- 合入 P4-SAVEINT 后在版本 1 补充条目添加可选控件与返回数组字段，保留旧字段兼容；Cabinet 冻结专用时钟。
  设备捕获、按住键和未提交组字不跨读档恢复。原生控件字段的完全互通仍沿用 save.md 的边界。
- 合入 P4-CMINT 后复用 SceneCinema 的 LMT 状态播放及 PreviewSelection 的确认图完成链；保留 BACKSURFACE、
  PrevMenu 计数和根 Wait 调度修正。控件补充仅为真实控件写入，避免非控件的无效时钟破坏 Cabinet 续行指纹。
- 合入 P4-TEXT 后通过游戏已有的历史创建/通知/滚轮/返回脚本接通两套界面；隐藏窗口驱动只发送输入，
  先实际推进到历史高度超过视口再操作滚动条，检验返回前后的正文/已读/历史身份。
  保留脚本拥有的正文推进与原版 GlyphState 恢复。测试产物统一尊重 `LM_TEST_OUTPUT`。
- 样例ロード路径揭示 @Result 必须能作为可写数组返回；最小修复及含挂起/存读档的合成回归同批提交。
- API、语义边界、自动化入口见 [`design/controls.md`](design/controls.md)。

## D-P5-REL-01：单文件、外壳与可重放验收（2026-11-14）

- 发布按应用分 profile：win-x64、自包含、单文件、原生自解包、ReadyToRun、内嵌符号。
  Player 启用裁剪；详细裁剪探针无警告，干净目录首句和翻页像素验收通过。
  CLI 保持不裁剪：IL2026/IL2067 指向反射命令发现，裁剪后实测 `help` 命令消失。
- Player 使用 WinExe 和 UTF-8 文件日志，不依赖控制台或模态错误框。显式 report 用于自动化结果。
  单文件独立运行仍依赖 Windows GPU 驱动和系统字体，SoundFont 继续由用户提供。
- 全屏采用无边框窗口，与 `@FullScr` 同步；PerMonitorV2 清单和 raylib HighDPI 负责设备缩放，
  游戏逻辑尺寸不变。CUR 通过 VFS 内存读取和 Win32 客户区光标钩子加载，避免解包游戏文件。
- 失焦策略读取已知 LPR StopOnDeactive，LPB 未命名字节不作猜测；可命令行覆盖。
  暂停冻结宿主时间并暂停 PCM 输出，隐藏/虚拟/脚本验收继续运行。
- 所有 Player 参数集中在 `PlayerCommandLine` 注册表，保留旧拼写；已纳入
  `LocalizationPlayerOptions.Definitions`，语言模块仍拥有其四项定义。动作 JSON 使用源生成，保持裁剪可用。
- 场景输入每帧经一次本地化输入过滤，F6–F10 保留给覆盖层，F11/Alt+Enter 用于全屏；
  页完成截图保存同时刻的菜单状态，用于区分临时禁用图与稳定等待画面。
- JSON 场景分调度器和 GameFrame 适配器：真实输入命中、分帧按下/释放、等待/断言、截图、检查点存读档，
  单步/整场景/真实时间/进程 watchdog 限制。失败和被阻塞步骤分别报告，场景成功不代表所有资源诊断为空。
- 细节、脚本、产物数据与问题清单见 [`design/release.md`](design/release.md)。

## D-P4-ACC-01：执行覆盖率与无头探索（2026-11-14）

- 覆盖率为可选 VM 观察器；CLI trace 启用。静态分母复用 `GameSurvey.AnalyzeScripts`，只统计真正执行的指令/函数、实际派发的文本事件；加载脚本不计执行。
- 源码求值与编译 IR 的函数调用分别计数；动态 Calc 新函数列为静态 survey 以外项。空 END 不算事件名，普通组件事件另列。
- 页段以规范脚本路径、指令索引、显式 Page/Clear 段序号标识。完成布局页里出现至少一个原字符才记“显示过”；自动分页和重看增加次数、不增加唯一源页段覆盖。该指标不是整段字符全部显示率。
- 固定、轮换、种子随机是输入策略，独立于脚本 Random 状态；拒绝选择不消费策略状态。前缀序列和优先正则可重复执行特定路线；它们不写剧情变量。
- `--fast` 保持 CTRL、瞬显文字、默认每帧交替按下/释放；沿用游戏的快进许可和等待。不给 VM 改时钟语义，不绕过脚本 Wait/NotUpdate。
- 自动选择每个菜单呈现只发一次，避免确认动画完成到脚本清理间隙重复选择。真实用户输入入口仍由控件管理。
- 采样先定位资源路径查找为首要热点，随后减少重复解析/解压、改为按名目录枚举、索引变量及缓存左值。实时覆盖层仍每次重新检查，mem/save 资源仍重读。性能与验收边界见 [`research/phase4-acceptance.md`](research/phase4-acceptance.md)。

## D-P5-L10N-01：外置译文与不重放事件的会话切换（2026-11-14）

- Player/trace 共用 GameFileSystem 的可配置译文根，默认仍为游戏目录的 translations；
  语言挂载、JSON、名字表、字体和图片缓存采用统一会话修订，不修改原游戏目录。
- 每次切换从原脚本重新校验锚点。活动帧只重绑定同结构脚本，文本原地重排，保留条件/变量结果，
  以稳定控制 glyph 映射进度和消费集合；移到游标后的已消费事件也不会再次执行。
  此集合加入现有可选存档补充字段，旧存档默认空集合。
- 重新排版、当前名字表替换及源字符比例映射是播放器扩展策略，历史冻结记录不事后改写；
  没有依据把这些行为归为原版功能。合成测试覆盖事件移动后的存读档、当前/后页热替换和通知数不变。
- 本地化菜单采用独立 Overlay 和 F6–F10，合入 P4-UI 后通过 Suspend 释放设备输入所有权，
  保留游戏焦点，避免拖动、按键重复或 IME 提交穿透。CLI 参数定义集中给后续窗口外壳复用。
- Phase 6 的名字图片生成提前：使用原图尺寸/边框、译名字体、CPU FontStashSharp 纹理适配、二倍采样，
  输出 PNG 覆盖。没有新增绘图库、字体包或系统区域依赖。
- 真实验收译文 330 页、80 名字键及 91 张衍生名字牌只保存在 `tmp/p5-l10n/`。
  证据、限制及命令见 [`design/localization.md`](design/localization.md)、[`player.md`](design/player.md)。

## D-P6-KIT-01：统一原版验证程序与显式证据通道（2026-11-14）

- 采用代码生成ASCII LSC XML→既有LscReader→Legacy v117的路径；所有字符串为CP932子集，链接内部符号跳转。
  不向原版脚本写UTF-8扩展，也不依赖编辑器。增加LPB对称写回，未知尾部/原始字符串不变时保留；新目录表可显式替换。
- 归档使用VfWriter的EXE前缀能力；生成时从用户样例读取LPB、INSTALL.DAT、OGG、光标和live.dll。
  合成图/MIDI/LPM和源码由生成器创建。manifest记录来源及SHA-256，输出目录必须为空。
- 变量、媒体时间序列、原生槽位和save:截图共用save.dat。外部Win32采集器由用户运行，记录窗口显示面及时间戳，
  补足SaveScreen不含转场混合的限制。采集器不注入、不合成用户输入。
- 比较器按vk_变量身份及维度/元素、PushVar/返回帧数量、测试DB和RGB截图比较；缺失两侧同样失败。
  时间/随机效果/字体光栅仍须人工判读。IME、多DPI、音频设备以及录音用结果模板记录。
- 第一批最终为11个自动项目顺序全跑、7个人工项目单独选择；所有未知结果继续作为待确认，不因基线自比较一致而提升可信等级。
  基线VM暴露的PushVar/DB及程序化效果缺项在套件说明中列出，本任务未修改VM语义。

### D-P6-KIT-02：追加离焦、光标与重复选择实验

- REL-M2以IDA确认的Flag3替代“安装编辑器再构建”步骤；生成同脚本/素材、LPB恰好一个字节不同的0/1版本。
  字段定位与原版动态对照分开，Player的LPB策略接入仍交协调者。
- REL-M1/M3采集器增加Win32客户区/窗口/DPI/前景/鼠标/光标热点，并把系统光标绘入截图；标题栏可选整窗采集。
  只有推导viewport/逻辑坐标时明确标为Derived，不冒充逐帧renderer遥测。
- P4-ACC的暂停淡出加入自动slot25；重复选择用合成标题式PrevMenu及确认动画，slot26记录事件/调用深度。
  新Player复用P5-REL JSON场景运行器，真实原版仍由用户操作并记录实际间隔。

### D-P6-KIT-03：官方源码构建与追加视觉/缺失视频观测

- FIX-VIS/FIX-SAVE同时提供合成探针与完整官方mes-control构建。后者从LPR合成LPB，81份LSC显式转为CP932，
  跨脚本符号标签解析为目标指令索引；原始v138存档另作输入。资源保持原字节，构建无需官方编辑器。
- `LsbScript.Write(format, legacyEncoding)`仅在调用方显式指定时转码源IR的字符串和TpWord字符；默认往返继续保留原始字节。
  这允许同一Unicode源IR输出原生CP932与UTF-8扩展，两次写回互不污染。
- 原生GameSave/Load的自然调度提交沿用main；套件的普通保存命令使用NotUpdate=0形成检查点，Timer中的保存等事件返回提交。
  隐藏Player复测slot14/24、29/30与官方Continue，观测本身保留已知PushVar/DB缺项。
- COMP-ACC2-01用独立人工项目：创建前slot31、创建后即时属性、ONPLAYEND、最多5秒的PR_PLAYING条件等待及最终截图。
  既保留弹窗/中止前证据，也通过等待耗时与最终PLAYING区分立即继续和到时返回；没有原版执行证据时不提升兼容性结论。

## D-P5-FIX-01：内容尺寸、图片字体与可解释的资源说明（2026-11-14）

- Caption 的脚本尺寸查询和 Player 几何共用 `ITextMeasurer` 的自然尺寸；消息框保持限宽分页。
  CGCaption 使用 Core 固定字格布局与 Player atlas 裁片，普通字体覆盖不再改变图片字体。
- 匿名 PropMotion 的缺省名称用空串；源码解析保留数值运算结果到赋值的边界，依据原生 LSB 修复页码。
- 缺失图片仍采用透明占位；`resourceNotices` 区分没有槽位的模板缩略图与恢复时缺失的 mem 引用，
  保留路径、时间和来源。真正缺失、已占用槽位缺缩略图及坏文件继续报告，不做游戏专属路径别名。
- 官方 `__workscr` 不含持久化像素且加载脚本会清理菜单；不捕获当前标题/LOAD 画面充当保存时截图。
  其它游戏持续依赖瞬态图的情况保留为明确的恢复边界。
- 证据、原生源依据、旧“幸”图标差异与统一实机验证项目见 [`design/captions.md`](design/captions.md)。

## D-P5-PERF-01：按字节回收与确定性边界（2026-11-14）

- 默认 CPU 图像/GPU 纹理/PCM/字体图集预算为 256/256/128/32 MiB，命令行可调。
  图像、动画帧和派生裁片共同计费；前后台、隐藏组件、Cabinet、预览状态、Cinema、行内图及当前合成列表保留引用。
  只在帧边界淘汰闲置项；活动工作集大于预算时显式报告 pinnedBytes，绝不销毁仍使用的资源来凑预算。
- 音频保留整段 PCM 和原混音时间线，使用字节 LRU、共享只读 SoundFont、转移解码数组所有权。
  不把文件读取/合成搬进音频回调，也不通过异步资源就绪改变 VM 帧序；OGG 流式与 MIDI 实时合成暂未启用。
- FontStashSharp 的平台无关 Reset 不替宿主销毁纹理，回收必须由适配器显式完成；布局只含样式/度量，可安全重建字形。
  atlas 预算允许一帧必要字形集超额，避免固定大页每帧触发 Reset。系统字体目录索引缓存以元数据校验，冷扫只读名称和样式表。
- 普通游玩不再隐式生成每页 GPU 截图/文字差分；显式截图和场景验收继续保留证据。选择历史保留最近 1024 项及总数。
  可选 JSONL 记录进程/GC/缓存/分段启动/帧分布及耗时操作，帧时间包含 60 FPS 等待。
- 验证命令、长跑曲线、启动数据及未决问题见 [`design/performance.md`](design/performance.md)。

## D-P4-ACC2-01：独立冒烟与检查点语料库（2026-11-14）

- 新增 `trace-smoke` 与 `trace-explore`。正常启动到第一显示页且事件帧退出后建立基线；冒烟每个目标都恢复该基线，
  清理旧调用帧的临时变量/文字播放，再进入脚本或 `脚本:标签`。`--param` 按顺序提供调用参数。
  这种直接进入只检验当前前置状态下的有界执行，不能替代游戏路线或假定所有脚本都是独立入口。
- `VmCheckpoint` 复用现有原生存档和 VM 补充条目，另复制状态变量、所有存档槽、`mem:` 资源及自动输入的呈现身份；
  捕获不写磁盘、不占用游戏槽，恢复使用独立内存存档。覆盖率和指令计数保留为本次观察器状态。
  已删除对象的名字不能关联到新同名实例；保存自动输入标记前验证对象引用仍是场景中的当前实例。
  诊断暂用的最大槽号若已被游戏占用，单独保留原始条目，恢复完成后放回；不限制游戏的合法槽号范围。
- 探索在菜单选择前保存检查点，把其余索引放入有限语料库。优先级来自该轮新增脚本/源页段/指令/函数/事件，
  每八轮取最老候选，同一菜单调用位置最多保留有限次状态变化，队列默认64项。新的内容提高派生分支的调度优先级；
  报告包含保留/裁剪量、每轮增量、停止原因和真实墙钟曲线。此策略不依赖剧情变量名或手工开启解锁标记。
- 60秒虚拟时间没有新增本轮覆盖记 `coverage-stall`；连续三个整帧指令预算耗尽记 `suspected-nonyielding-loop`。
  二者都是分流调查信号，不能自动断言为解释器缺陷。JSON保存异常、栈、位置和未实现项，保留直接进入的失败证据。
- 附录完整性由独立清单驱动真实分派测试，而非新增一份手工维护的“已支持”布尔表。
  文本事件仍由游戏脚本实现：测试42种模板载荷的统一派发，并核对样例20种载荷在实际事件脚本中有分支常量。
  静态/合成用例的覆盖不计入真实游戏剧情页段。详见 [`research/phase4-acceptance.md`](research/phase4-acceptance.md#8-p4-acc2逐脚本冒烟与最终验收)。

## D-P4-ACC2-02：存档指令请求与宿主检查点分开（2026-11-14）

- 依照原版主循环，把脚本GameSave/GameLoad请求提交移到VM自然调度出口；事件尾部先完成，显式等待仍可保存活动事件。
  人为指令预算截断保留请求，直到自然出口；普通NotUpdate=0命令仍从下一行恢复。依据见COMP-ACC2-02与IDA地标。
- 宿主 `SaveGame` 和诊断 `CaptureCheckpoint` 仍立即保存调用时状态；它们是明确的宿主检查点入口，不能用来替代脚本指令的调度语义。
  不修改数组边界或保存UI脚本来掩盖错误快照；旧错误中间态保存需要在修复版重新建立。
- Player/场景报告可选 `--coverage`，复用Core的全语料枚举和执行观察器；批量入口提供 `-Coverage`。
  整套原场景保持步骤不变，覆盖并入同分母的trace/冒烟报告。

## D-P5-SAVEFLOW-01：恢复验收使用有界就绪和真实重启

- 按原版虚方法修正 WhileInit/WhileLoop 调度，不以快进、改游戏脚本、删除 Cabinet 或固定跳过若干秒解决空地图。
- 原生控件的已核字段在 `LmVm.NativeControls.cs` 单独映射；源流 schema 不变，播放器补充仅新增可选 `IsAfterLoad`。
  此字段用于回调中的临时资源诊断，不制造新的全局输入屏障。PushVar 栈不在本任务内。
- 场景新增同时命中多目标、明确禁用、文本进度和保存预期断言。仅保存不含资源像素的测试 sidecar，
  用于比较文本/历史/已读，不允许它补回 VM 丢失的状态。
- `restarts` 由套件启动新 OS 进程，共用本轮隔离目录，经过游戏标题的 LOAD；与同一 VM 的 LoadGame 区分。
  每阶段有独立报告、截图、stdout/stderr 和进程 watchdog。失败保留证据并阻止后续阶段。
- 半页、完整页、选择、菜单、系统、历史使用宿主精确检查点；历史游戏 UI 不提供保存入口时标记“诊断”，
  实际脚本 GameSave 的提交/回调由 sample-story UI 流程单独覆盖。原版毫秒级和首帧输入由 SF-01–03 验证。

## D-P6-MEDIA-01：有界渐进音频与可观察欠载

- 默认播放从整曲 PCM 改为每 voice 24×4096 帧的窗口，长度来自头部/事件表，位置沿用混音器的整数消费时钟。
- 同步只读首块；SoundFont 提前后台加载。回调只混合已发布 PCM，不阻塞、不解码、不分配；欠载输出静音并计数。
- seek 在 worker 从头重建，优先保证已就绪 PCM 与离线基线逐样本相等；MIDI 合成历史与 NVorbis EOS 补零不依赖库的快速 seek 差异。
  这是主线程延迟和随机 seek 首音延迟的取舍，不能据此宣称原生 MIDI 驱动无限循环混响相同。
- PCM LRU 按动态 resident bytes 计费，活动窗口是可超预算的必要工作集；源数据/合成器内部状态另计。
  测试和性能日志同时记录位置与欠载，见 `design/audio.md`、`design/performance.md`。

## D-P6-MEDIA-02：可选外部进程媒体组件

- 采用 `ffmpeg`/`ffprobe` 子进程，避免为首版视频引入庞大的原生 ABI 绑定与平台 codec 依赖。
  ffprobe 提供时间线/原始尺寸；音频进入现有混音器，视频为 30fps RGBA，最多 3 帧预取，以音频消费位置为主时钟。
- 2026-11-23 用户明确要求 dist 自带最新稳定版，替代原先「默认不带」的决定。运行时顺序仍是显式环境变量 → 程序旁 `media/` → PATH；ffprobe 优先用同目录配套版本。没有后端时零时长、停止、继续执行。
- 锁定 [FFmpeg 9.1](https://ffmpeg.org/download.html)（11-20 发布，标签 `n9.1`）。核对时 BtbN 的固定 LGPL autobuild 只有 8.1/9.0 稳定分支和 master，Gyan 的 9.1 为 GPL。故从验过官方签名的原版源码、固定 w64devkit/NASM 自建 LGPL-2.1-or-later，共享六个 DLL，避免两个静态 EXE 重复携带解码器；只依赖 Windows 自带的系统 DLL。保留原生软件解码、文件/管道及 PCM/RGBA 输出，不启用自动探测的外部库、硬件加速、网络、GPL 或 nonfree。
- [版本与 SHA-256 锁](../build/dist/ffmpeg/lock.psd1)校验下载物、两 EXE、六 DLL、许可及构建记录；缺件、额外文件或哈希不符都中止。源码 ZIP 含实际 FFmpeg/GCC/MinGW 源码包、w64devkit 配方/补丁及本项目构建脚本。每次升级在官网核实正式版本并重新审核，不在打包时追踪 `latest`。二进制不进 git；早期 P6-MEDIA 的 BtbN master 仅用于实验。见 [`design/video.md`](design/video.md)。
- 首次外部进程启动和远 seek 可能有短暂欠载；记录而不隐藏。复杂 VFR/非零 A/V 流偏移和真实设备唇音同步留给 MEDIA-M2。

## D-P6-MEDIA-03：`.lft` 静态证据实现

- 按原生 loader 和注册 key 实现 LivePixelFont v100，匹配内部名、字号、粗体、斜体，复用现有 TextLayout 与纹理合成。
- 原生解析结构有 IDA 证据，实际语料仍为空；本机 installer 静态解包也没有 `.lft`。
  合成夹具只验证解析、边界与管线像素，灰阶值域/行方向/复杂基线标为待真实样本核对，详见 `formats/lft.md`。

## D-P6-FUNC-01：完整函数分派、独立值栈和受限宿主（2026-11-14）

- 用171项逐函数语义用例约束完整性，未知数值枚举继续使用诊断回退；五种图形指令例外已由P6-VISUAL后续补齐并删除。
- PushVar 值组单独建模，不绑定 Call 返回；v200 写入原生自描述组，旧 v138 的新增值栈进入哈希绑定 companion。
  DB 新建字符串列保存容量+1，普通/持久分区沿用 Q2；DBDelete 的返回值冲突优先采用官方手册。
- `Core/Host/SystemInteractions.cs` 承载文件对话框、Alert、IME 和标题枚举，Windows P/Invoke 隔离在 Player；
  隐藏/无头不打开外部应用，实际导出局限播放器存档根。选中文件只读挂载 VFS，不放开任意绝对路径读取。
- 为 Get/SetCinemaProp 最小扩展 LCM/LMT v113 名称读取；命名属性采用每组件写时复制，保留共享时间轴的不可变缓存约束。
  属性修改以 companion 恢复，未将该扩展声称为原版可读的属性修改快照。
- 研究只用分配的 p4_text；新官方运行时仅离线解包并静态读取，未启动或新开 IDA。
  语义、完整清单、真机实验与验收证据见 [functions.md](design/functions.md)。

## D-P6-VIS-01：共用特效模拟、独立随机流与有界呈现（2026-11-14）

- 五种原生图形类型使用独立SceneObjectKind；删除静态指令测试的五项例外，完整64项分派受测试约束。
- 独立组件和Cinema共用无设备粒子/火焰模拟，以虚拟时间推进；视觉LCG从VM种子派生，保留剧情随机顺序。
- Fire复用CPU缓冲及GPU纹理，粒子共享批次；Wave为子树一个复用离屏面；粒子/缓冲/历史设显式有界预算。
- 原生存档只写核实的属性/Parser；可选companion存精确时钟/池/热量/历史，和P6-FUNC的片段属性覆盖一起恢复。
- 动作公式和火焰表来自手册/IDA，调色板、随机细节及粗时钟采样属于可替换外观近似；交给统一kit的实验见particles.md §6。

## D-P6-KIT2-01：数据驱动的用户引导与可恢复证据（2026-11-14）

- 第一批18项保留，补函数/存档/媒体/视觉/MIDI探针；自动流程15项，59张逻辑图。每项有独立入口，避免用户在长英文菜单中定位。
- 新版运行时只用于v113命名Cinema：样例旧版没有函数169/170；轨道由独立合成写出器生成，不要求编辑器。
- `guide-steps.json`与`guide-midi.json`定义短步骤，生成物可附加`guide-extra.json`。
  原子进度、每次尝试独立目录、manifest哈希与独占锁支持中断续做；冷启动必须看到boot时间变化。
- DryRun把原版请求改为隐藏Player并自动回答“未观察”，不调用LE、不启动原版。开发验收不据此宣布实机通过。
- 用户选择允许后用Windows自带WASAPI共享loopback，自己编写COM绑定，无额外音频/GPL依赖；记录默认输出的全系统声音，
  明确要求关闭其它发声程序。WAV保存mix format及QPC静音间隙，JSON记录peak/RMS/格式/不连续包与错误；无设备回退为主观题。
  接口依据：Microsoft `IAudioCaptureClient::GetBuffer/ReleaseBuffer`、`IAudioClient::Initialize` 文档；停止和COM释放在工作线程finally。
- 壁纸恢复使用IDesktopWallpaper，保留各显示器图片、颜色、布局、启用状态、幻灯片列表/间隔/随机顺序；
  恢复文件只留kit/work、不进反馈ZIP。正常/异常finally恢复，下次启动先恢复强制关闭留下的记录。
  幻灯片配置可以恢复，但Windows接口不提供精确的剩余换片计时；恢复后从配置重新开始。
- 反馈ZIP只取结果文件白名单，排除资源/程序/缓存与壁纸私有路径；分析器不解压未知路径，逐项汇总缺件、比较、答卷、实际MIDI bank及录音电平。
  随机效果、字体、时间量化的原始差异不自动裁定为语义失败；真实LFT缺语料时明确跳过。
- PLAY检查点由套件生成器用Release CLI从空白Status重放，官方使用套件自身编译LSB；不依赖研究目录现成存档。
  只重命名所选原生槽与companion归档键到第一格，状态/永久解锁/资源字节不改，源/路线/资源清单/输出均记SHA-256。
  普通/真保留分支前未解锁输入，视觉基线另合法续行；堕落/生贄采用合法战斗解锁后末段，实机结论限制为末段及解锁保持。
  所有指定输入要求原版在新槽重存，Player自动读回并推进；完整变量/Status差异只作观测，不把正常时间/局部栈变化自动判为互通失败。
  结局视觉基线隐藏快进，以剧情页/片尾/标题/回想命名；原版帧由协调者按同逻辑位置人工配对，禁止按启动毫秒直接配对。

## D-P6-PLAY-01：合法输入路线、空白 Status 与生成式检查点（2026-11-14）

- PlayRoute 的顺序步骤与上下文规则仅调用玩家输入 API；变量观察不求值表达式。未知选择严格失败并记录可用项。
- `trace --fresh` 要求新的保存目录并禁用资源旁 `save.dat` 的自动导入；正式通关不能混入已有永久解锁。
- 章节检查点由正常路线产生，场景通过 `prepareRoute/prepareUntil` 重建，不提交原游戏资源或存档。
  样例四结局共享普通路线前缀，由 `new-sample-routes.ps1` 生成完整 JSON；`prepareVariant` 选择分支，
  `restarts` 验证新进程中的结局回想条目。
- 研究续跑支持 `--route-after`，报告保留本次指令/时间与新增显示页；验收路线须另做空白完整重放。
- 隐藏 Player 每次有虚拟/真实 timeout，进程外 watchdog 兜底。页段条件、永久标志与返回标题共同判定结局。
- 实机反向互通仍由用户套件验证；完整复现与证据见 [playthrough.md](research/playthrough.md)。

## D-P6-STEP4：按原生可恢复状态取样，分别证明解析与续行（2026-11-21）

- 新 companion 加可选调度布局标志。仅在哈希匹配的旧 Player companion 下解释旧 caller 布局；真实原版不从临时 `BaseFrame` 虚构 caller。历史原生范围延迟到 CallHist，不因已退出局部变量破坏 GameLoad。v202 解析器接收素材轨数解析函数，格式层不自行打开 OS 文件。
- 路线允许在指定的合法菜单选择**之前**取槽，给原版一个可交互的中章地图，而非半截确认动画；路线仍实际选择同一项。原 `interop` 非空值栈和 DB 都保留。三项独立正控必须在剧情/调用栈中取得新槽及终点；原版自读和 Player 非空栈对照单列。
- 鼠标事件使用逻辑坐标；Memo 使用同一呈现/命中几何，平台输入继续通过 Player 的提交/预编辑接口。Win32 静态控件、VCL 绘制文字和裁区 OCR 只在验证宿主，报告标记来源，保存按钮和原图。Linux/macOS 可另接平台文本输入和对话框采集，Core 无窗口系统依赖。

## D-PLATFORM-01：Linux / macOS 预留支持路径，暂不实现（2026-11-21）

- 用户决定：当前只交付 Windows 版；Linux / macOS 暂不实现、不测试（本机没有 WSL），但不堵死以后的移植。
- 约束：Core 不引入只能在 Windows 上使用的依赖。平台相关部分留在 Player 的平台层或验证宿主，包括：MIDI 发声与系统 `gm.dls` 查找（其它平台改用 `--soundfont` 或 exe 旁的 `.sf2`）、宿主对话框、IME 提交 / 预编辑、壁纸、WASAPI 回环录音、Locale Emulator 与原版验证工具。
- 发布：`publish.ps1` 维持 Windows 目标；Native AOT 开关（P5-PERF）已评估可用，移植时再加其它 RID 与对应的平台层实现。

### P6-STEP4B：分开保存发行标题和直接恢复对照

发行槽23放在官方预览菜单页 PC0；等候中的菜单另存57，与原版自写54对照。不从“看得见”倒推“可接收输入”。interop 保存两代同一暂停音乐书签；读档标记回调立即返回后再测，保留真实调用深度、Push/Pop、DB 和 Timer。见 [证据](research/p6-step4b.md#73566ba-原版复测与第二轮修订)。

### P6-STEP4B：F4 保留作者脚本的显隐决定

通用 type8 图像读写 Idle 字段、按物理活动面读写对象树。不要在读档或片尾强制显示某个角色。以未改动的原回传作为阴性，只替换一个原生字段的副本与正式新路线作为双阳性；保存逻辑图/画布像素与结构判据。见[证据](research/p6-step4b-portrait.md)。
