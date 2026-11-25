# 工程决策

本文保留已采用的选择、依据与取代关系；原版行为及可信度见[兼容性登记](compatibility.md)。按编号可在[完整决策记录](archive/docs/decisions.md)找回当时的方案、测量、许可来源及变更条件。

[平台、依赖与开发接口](#平台依赖与开发接口) · [运行时、存档与翻译](#运行时存档与翻译) · [呈现、设备与宿主](#呈现设备与宿主) · [窗口、性能与发布](#窗口性能与发布) · [验证与原版证据](#验证与原版证据)

## 平台、依赖与开发接口

<a id="d-p6-vars-01"></a>
### D-P6-VARS-01：会话锁按地址迁移，变量窗口只消费分离的可见区间

- 普通变量的锁在 `LmVariable` 的四条写路径生效：标量或多维坐标映射到当前偏移；重新定形、整体替换和 PopVar 复制后重新绑定仍有效的坐标。无锁写路径只多一个空判断，克隆和存档只复制值。调试会话每帧在游戏线程重新解析完整地址，释放旧对象并迁移到兼容的新对象；不存在或类型不符时保留登记。系统项和表单元格走帧间恢复，同一帧可短暂看到脚本写入。修改器特权写入沿用类型、字段字节上限、身份/上下文及审计校验。
- 分类、搜索和排序生成地址/逻辑下标计划。无条件自然顺序元素视图不物化一百万个下标；owner-data ListView 只请求可见区间。导航栈保存完整查询、顶行、地址/Identity、网格列。返回与隐藏不丢位置；快照间草稿不随游戏值覆盖。变化采样仅在可见时进行，超预算的整个容器跳过，不把变化追踪当作脚本写入日志。
- 原译对照只使用当前语言的只读 catalog、独立打开的原始游戏资源及有效名字表。后台用正文、PR_TEXT、LCM 的导出锚点和导入校验配对，跳过无效锚点；按图片键配对名字。正文去掉控制记号与 Ruby 注音，保留基字和换行。规范化后双向索引；歧义值保留所有候选供搜索，显示/填入采用稳定的第一个。切换或重载译包以新包身份重建，不读取活动 VM 脚本。

<a id="d-platform-01"></a><a id="d-platform-01linux--macos-预留支持路径暂不实现2026-11-21"></a>
### D-PLATFORM-01：Linux / macOS 预留支持路径，暂不实现

- 按用户决定只交付 Windows x64。Core/Media 不依赖 Windows 专属 API；IME、对话框/壁纸、WASAPI、原版采集等在 Player 平台层/验证宿主。音色库的系统来源可替换，非 Windows 可供 SF2；将来移植须新增 RID 和平台实现，当前未实现/测试 Linux/macOS。

<a id="d001"></a><a id="d001工程基线2026-11-14已采用"></a>
### D001：工程基线

- `global.json` 固定 .NET SDK 10.0.404、rollForward=latestFeature；slnx、net10.0、Nullable/ImplicitUsings、TreatWarningsAsErrors，分析器 10.0/Default。CLI/Player invariant globalization，框架 `CodePagesEncodingProvider`，UTF-8 无 BOM 控制台。Core 无设备依赖、Media 引 Core、应用引二者；unsafe 仅在原生边界。不额外引入 CodePages 包。项目 GPL-3.0-or-later。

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
| StbImageSharp | 2.30.16 | Core | Unlicense 或 MIT，NuGet nuspec |
| StbImageWriteSharp | 1.16.7 | Core | Public Domain，上游 README 的 License 小节；nuspec 无许可字段 |
| NVorbis | 0.10.5 | Media | MIT，包内 `LICENSE` |
| FFmpeg.AutoGen | 8.1.0 | Media | MIT，包内 `LICENSE.txt`，随二进制列入第三方声明 |
| MeltySynth | 2.4.1 | Media | MIT，包内 `LICENSE.txt` |
| xunit.v3 | 4.0.3 | Tests | Apache-2.0，NuGet nuspec |
| Microsoft.Testing.Platform.MSBuild | 2.5.3 | Tests | MIT，NuGet nuspec |

- 传递许可：FontStashSharp.Base/Rasterizers.StbTrueTypeSharp 1.2.9 Zlib；Cyotek.Drawing.BitmapFont 2.0.4 MIT、StbTrueTypeSharp 1.26.13 Unlicense 或 MIT；xUnit 4.0.3 runner/断言及 analyzers 2.3.0 Apache-2.0。MTP 2.5.3、扩展2.5.2、ApplicationInsights、Bcl.AsyncInterfaces、Win32.Registry、System.Security.AccessControl 均 MIT。测试依赖 PrivateAssets=all。[StbImageWriteSharp 许可](https://github.com/StbSharp/StbImageWriteSharp#license)。FFmpeg 和可选音色库分别见 [D-P6-MEDIA-04](#d-p6-media-04)、D011。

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

- 按本地化字体名索引 TTC 路径和 face，在内存拆成独立 sfnt 后 AddFont；只读系统原件，缓存选中 face。保留表、改相对偏移、4字节补齐、去 DSIG，重算表/`head.checkSumAdjustment`（整文件和 `0xB1B0AFBA`）。替代默认 loader 的 offset 0；[五 face 验证](archive/docs/research/phase0-spikes.md#ttc)，不外推其它 CFF/可变字体。

<a id="d008"></a><a id="d008指定帧截图与离屏-alpha2026-11-14已采用"></a>
### D008：指定帧截图与离屏 alpha

- 隐藏窗口创建真实 GL，指定帧回读离屏纹理、翻 Y、解码 PNG 断言像素，需桌面/GPU。不透明目标用 CustomSeparate：RGB=SRC_ALPHA/ONE_MINUS_SRC_ALPHA，alpha=ONE/ONE_MINUS_SRC_ALPHA，防后续合成二次变暗。透明中间层单独标直通/预乘。[像素验证](archive/docs/research/phase0-spikes.md#render)。

<a id="d009"></a><a id="d009音频回调格式与缓冲2026-11-14已采用"></a>
### D009：音频回调、格式与缓冲

- 单 Raylib AudioStream，48kHz float32 交错双声道，静态 UnmanagedCallersOnly Cdecl 回调传入帧数，样本数=frames×2；按消耗帧推进，不靠 UI 推送。请求1024不是实测延迟；回调绕过推送双缓冲，本机480帧/10ms，物理延迟未测。[回调证据](archive/docs/research/phase0-spikes.md#audio)。

<a id="d010"></a><a id="d010midi-合成与循环2026-11-14已采用循环待实现"></a>
### D010：MIDI 合成与循环

- MIDI 用 MeltySynth 2.4.1；按消耗帧而非 block 的 EndOfSequence 确定对象时长，尾音另计。依据样例全量时间线和 COMP-FX-04/MIDI-01–03：默认 FirstEvent，取代早期按所见 CC111 推定的循环点；FirstCc111/LastCc111/WholeFile 明确作为扩展。多标记和 Meta06 不等于原版循环；seek 追溯控制器、不回放旧 notes。

<a id="d011"></a><a id="q11"></a><a id="d011--q11音色库来源与分发2026-11-14p6-midi-采用"></a>
### D011 / Q11：音色库来源与分发

- `MidiBank.Candidates`：用户 SF2→程序旁/游戏 soundfonts 及游戏根目录 SF2→Windows `gm.dls`→静音但保时钟。auto/system/none/FILE 可覆盖；系统库只读内存转 SF2，不落盘或分发；原版 winmm mapper 不保证特定用户设备。[DLS 映射与听感边界](design/audio.md#p6-midi)。默认不带 SoundFont；`publish.ps1 -SoundFont … -SoundFontLicense …` 两者同包、记 SHA-256，不自动下载。

- 可选 GeneralUser GS 1.471（31,281,186 字节，[固定来源](https://github.com/ROCKNIX/generaluser-gs/tree/8fe2798d527f1dfa2d58baf78ac7b1820a575703)，SHA-256 `F45B6B4A68B6BF3D792FCBB6D7DE24DC701A0F89C5900A21EF3AAECE993B839A`）为作者 License v2.0，非 MIT/GPL；允许音乐/软件/修改，可自托管或链接作者页、不直链下载。保留完整许可和历史采样来源披露。

<a id="d012"></a><a id="d012原生库发布边界2026-11-14方案已采用发布待验"></a>
### D012：原生库发布边界

- win-x64 选配套 raylib 6.0 PE x64，无需额外 GLFW，不混 RID/系统 DLL。默认 R2R 自包含单文件，`IncludeNativeLibrariesForSelfExtract=true`，默认 `%TEMP%/.net`，可设 `DOTNET_BUNDLE_EXTRACT_BASE_DIR`。依赖系统驱动/字体，不随包复制；保留 raylib/GLFW 等声明。发布已实测，AOT 例外见 D-P5-REL-01。[原生库依据](archive/docs/research/phase0-spikes.md#distribution)。

## 运行时、存档与翻译

<a id="q1"></a><a id="q1带前缀文本事件的派发规则2026-11-14已解决"></a>
### Q1：带前缀文本事件的派发规则

- 保留原字节、去 `\x01` 的载荷、EndBatch；等渐显完成后按序入 ONNOTIFY，空 END 只分批，按 Delphi SetTextStr 拆参数。无绑定时原版不派发，PAUSE/WAIT/MOTION 通常由小说系统处理，无绑定兜底是额外策略。依据 [COMP-0001–0006](compatibility.md#comp-0001)。

<a id="d-p2-vm-01"></a><a id="d-p2-vm-01统一-ir确定性宿主和可观察的缺口2026-11-14"></a>
### D-P2-VM-01：统一 IR、确定性宿主和可观察的缺口

- 文本表达式生成既有 LiveParser IR，求值共享、左值与值分开；函数分纯/DB 与 VM/宿主。VM 仅 `Update(now)` 接时钟，显式随机种子、日历默认2000-01-01加虚拟时间；同步帧/队列/计时器。ITextMeasurer/IAudioHost/IScreenCapture/ISystemHost 可注入，缺设备仍有确定性时间线；声音单位 ms。`unimpl:*` 计数/首位置，未知函数默认/未知指令跳过，非法表达式/越界/缺脚本保留 Faulted。trace 自动选择可用项，不触常驻工具栏，区分每帧预算和总步数。[VM 设计](design/vm.md)。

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

<a id="p4-save"></a><a id="p4-save原生存档与-vm-的边界2026-11-14"></a>
### P4-SAVE：原生存档与 VM 的边界

- Q2：原生 VF/Status103/有证据的游戏快照138、200、202；有序字段树保 CP932 字节、padding、Extended80，不虚造带标签格式或 JSON 替代原生槽。glyph/命令块依外部布局；活动命令须 `SaveReadOptions.ResolveCommand(script,pc)`；v202 需素材轨数。未知版本/无依据的边界拒绝猜测。未改原块复用、改项重建，`save:` 键经 staging/AddRaw；格式层显式写新文件，按普通/持久变量与 DB 分区。[字段](formats/savedat.md)。

<a id="d-p4-saveint-01"></a><a id="d-p4-saveint-01原生条目与播放器续行补充2026-11-14待完整互通验收"></a>
### D-P4-SAVEINT-01：原生条目与播放器续行补充

- 同 VF 的 `LMPLAYER_VM_<n>`/`LMPLAYER_STATUS`（源生成 JSON）保存 Unicode、精确时钟/未对齐状态，绑定最终原生 entry 字节的 SHA-256。取代早期遇到错配即拒绝整槽：无效/版本或 hash 错忽略补充并告警，原生错误不忽略（COMP-KIT6-SAVE）。只读导入原档，对 Player 文件同目录临时原子替换；Status 启动/保存/退出接线，`--save-dir` 可覆盖。符号回调存数值 PC；TSV 名字表在 DB 前注入、显式覆盖优先。自身往返、原版解析、原版继续执行须分证。[恢复矩阵](design/save.md)。

<a id="d-p4-text-01"></a><a id="d-p4-text-01完整布局与源身份分离2026-11-14"></a>
### D-P4-TEXT-01：完整布局与源身份分离

- 预求值 token 分 SourceIndex/LayoutIndex；TextIns 插入时求变量/条件，冻结历史，不改 TpWord/翻译锚点。完整段落排版后裁取自动页，保 Ruby/跨页缩进/揭示映射，替代只按已揭前缀重排。命名像素历史与 DisplayOnly 服务游戏自有 UI；原生写范围/GlyphState，已完成页按源尾，半页校验布局，补充保精确时钟/Unicode，不从页首重放。[文字设计](design/text.md)。

<a id="d-p5-saveflow-01"></a>
### D-P5-SAVEFLOW-01：恢复验收使用有界就绪和真实重启

- COMP-SAVEFLOW-01–03：按有效虚方法执行 While，不改脚本/跳秒。原生控件对齐字段单列，`IsAfterLoad` 限定瞬态图诊断，不设全局输入锁。矩阵检查同帧多目标可用/明确禁用/文本历史已读，sidecar 只做断言；`restarts` 用新进程经标题 LOAD、同一隔离存档，每阶段独立 watchdog。宿主半页/历史快照标诊断，真实 GameSave 走 UI。[状态/断言](design/save.md#p5-saveflow恢复时序与流程矩阵)。

<a id="d-p6-step4"></a><a id="d-p6-step4按原生可恢复状态取样分别证明解析与续行2026-11-21"></a>
### D-P6-STEP4：按原生可恢复状态取样，分别证明解析与续行

- 哈希匹配的旧 companion 才兼容旧 caller 布局；真实 caller 属 Frames 非 BaseFrame。历史源延至 CallHist 再展开，v202 由宿主供素材轨数，格式层不自己开文件。选择前合法取槽，不拿中途确认动画当地图互通；分开原版自读、Player 非空栈和新槽的实际续行。鼠标逻辑坐标、Memo 的呈现/命中统一；VCL 文本/OCR 只在验证宿主，留原图/来源。依据 COMP-STEP4-SAVE/INPUT。

<a id="d-p6-step4b"></a><a id="d-p6-step4b可恢复的检查点与独立的呈现命中范围2026-11-21"></a>
### D-P6-STEP4B：可恢复的检查点与独立的呈现/命中范围

- 本页完成按源尾，半页恢复行列/opacity/待发事件；布局失配仅相应消息框退至重排页显示全文，报告对象/页/位置，不重发未知事件。呈现、命中都与祖先几何相交，仅绘制再叠显式 clip。`when.waitPc` 指实际挂起 Wait，勿取已删除旧面的中途 Flip。

- **P6-STEP4B 标题/互通**：发行槽23 在官方预览菜单入口 PC0，另存等待57 对原生54；不以看得见代替可点。14 留同次原生自读负对照；嵌套 Push 前写48→原版重存24→Player 读24；保留暂停音乐两代书签、调用深度、回调 Push/Pop、DB/Timer。**P6-STEP4B F4**：type8 保存 Idle，按物理活动面读写树；保留作者脚本显隐决定，用原回传阴性＋单字段/真实路线双阳性。[实验](archive/docs/research/p6-step4b.md)。

<a id="d-p6-rj035854"></a><a id="d-p6-rj035854交互脚本故障须在关闭窗口前说明原因2026-11-23"></a>
### D-P6-RJ035854：交互脚本故障须在关闭窗口前说明原因

- Windows 无正时限的普通交互游玩真正 Faulted，在销毁游戏 HWND 前显示一次归属它的中英错误框：用刚写的脚本/行/PC、原始错误、实际打开的日志路径，确认后保失败退出码。有界/隐藏/自动/场景/捕获/报告/嵌入/验证不阻塞。2007 原生局部表达式异常可放弃剩余操作，不能当所有 VM、资源或存档错误均可跳过的依据。[调查与原版实验](archive/docs/research/p6-rj035854.md#真正的脚本错误与交互提示)。

## 呈现、设备与宿主

### D-P6-PREV：复用菜单项投影其内部图像名

- LPM 项在 VM 已有独立标志、图片和动画，原生构建器又给其分配可查的内部名。为这些名字建立到「菜单实例、原始索引」的查找表，复用同一取图/几何，避免二份对象重复绘制、命中和序列化。名称与赋源阶段随 Player 补充条目恢复；原生存档仍取 LPM 和三个逻辑标志数组。实现边界是已见的查询/可见性操作，不推断未用到的全部内部图像 setter。依据 [COMP-PREV-IMAGE](compatibility.md#comp-prev-image)。

<a id="p2-m"></a><a id="p2-m媒体与呈现基础设施2026-11-14"></a>
### P2-M：媒体与呈现基础设施

- Media 的 AudioClip/AudioMixer、TextFragment/TextLayoutResult 不引用 VM；Player 接后→前 PresentationList。混音整数相位按消费帧推进，解码/合成在回调外；长曲整 PCM 已由 D-P6-MEDIA-01 的窗口取代。TTC 按 face、系统字体名/fallback，atlas NonPremultiplied，字形按输出分辨率画。Win32 输入隔离在 Player，GPU 测试以 `LM_GPU_TESTS=1` 门控。GAL 夹具的两组帧尾矩形已补，生成器保来源；NVorbis 单样本短2048帧用 PaddedFrames 显示。[媒体接口](design/audio.md)。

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

- 独立非可视 PropMotion 延迟捕获初值，用虚拟 ms 和目标身份走统一 setter；Flip/Cinema 共用0–38号 GLSL。DifferenceOnly 同位置像素比较、空遮罩退基础效果为推测。亮度默认/夹取/着色器统一255中性，旧加性存档近似迁移。缺图透明8×8有来源诊断；同名可视旧对象改 `_2` 等后缀，保子树与 motion（非可视不推广）。MIDI FirstEvent 取代 FirstCc111 默认。[特效](design/effects.md)。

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

**历史决定**：2026-11-24 起，[D-P6-MEDIA-04](#d-p6-media-04) 取代子进程、9.1 锁、PATH 发现、固定 30fps 和临时文件；保留随包可替换的 LGPL 后端、音频主钟和缺后端降级。

- FFprobe 取时间线/原始尺寸；FFmpeg 子进程音频入混音器，30fps RGBA 最多3帧，以音频消费为主钟。2026-11-23 用户决定 Windows dist **自带**（取代默认不带）；显式环境→程序旁 media→PATH，配套 ffprobe 优先，无后端降为零时长/停止/继续。首次启动/远 seek 的欠载如实记录；VFR/流偏移/设备唇同步待 MEDIA-M2。

- 当时锁定 FFmpeg 9.1 / n9.1 与工具链：官方签名验证，固定 w64devkit/NASM 自建 LGPL-2.1-or-later，共享六 DLL，仅系统依赖，保软件解码/管道/PCM/RGBA，不开外部库自动检测、硬件加速、网络、GPL/nonfree。校验下载物、两 EXE/六 DLL、许可/构建记录；哈希错、缺/多件即停。配套源码 ZIP 含 FFmpeg/GCC/MinGW 源码、w64devkit 配方/补丁/构建脚本；升级重新审核，不追 latest，二进制不入 git。

<a id="d-p6-media-03"></a>
### D-P6-MEDIA-03：`.lft` 静态证据实现

- 依静态原生 loader/注册键实现 LivePixelFont v100，按内部名/字号/粗体/斜体匹配、复用布局/纹理。真实 `.lft` 仍缺；结构有原生证据，灰阶、行向与复杂基线需真样本，不把合成像素当原版验收。[格式](formats/lft.md)。

<a id="d-p6-media-04"></a>
### D-P6-MEDIA-04：进程内媒体解码与 FFmpeg 8.1 系列（2026-11-24）

- 用户决定：老引擎不要求最新 FFmpeg。选 MIT 绑定 **FFmpeg.AutoGen 8.1.0** 和 ABI 兼容的 **FFmpeg 8.1.3** 五个可替换 LGPL 共享库。签名、工具链、源码与二进制 SHA-256 见[构建锁](../build/dist/ffmpeg/lock.psd1)。只按 `LM_FFMPEG_DIR` 或程序旁 `media/` 载入，验证每库大版本相同、小版本不低于绑定。
- 取代 D-P6-MEDIA-02 的写临时文件、ffprobe/ffmpeg 管道、超时、重开进程追帧及 30fps 重采样。每个工作线程用独立 AVIO/解码上下文，关键帧定位后按真实帧时间戳追到消费时钟；音频仍走原渐进混音器。用户接受原生解码器崩溃可终止 Player。保留无后端/ABI 不符时记录原因、零时长、停止、脚本继续，以及同址对应源码发行。[同步与边界](design/video.md)。
- Movie 每实例复用一张显示图和一张纹理：只在交付完整的新帧时递增修订，回卷/seek 期间保留上次已呈现的图；输出窗口尺寸不参与源帧分配。[帧交接、截图所有权与循环点实验](design/video.md#movie-如何交付一帧)。

## 窗口、性能与发布

<a id="d-p6-debug-01"></a><a id="d-p6-debug-01独立调试窗口与帧间命令2026-11-22"></a>
### D-P6-DEBUG-01：独立调试窗口与帧间命令

- 同进程两个 Win32 顶层窗口共用专属消息线程，Rich Edit/系统控件支持 Unicode/IME；WM_CLOSE 隐藏，随游戏退出回收。Core 只给游戏线程上的快照，UI 经 DebugCommandQueue 帧间执行（暂停亦消费）；修改时复核对象身份/类型防误写，不求值表达式或自动存档。`AllowsDeveloperWindows` 优先，非交互不启用，首次切换前不分配线程/窗口/队列。PlayerLog 分级 UTF-8 文件和有界回看。

- Windows 使用普通 F3，消费首次按下和释放；游戏 HWND 和工具线程在子控件处理前登记，帧间切换，取代易漏同帧短按的组合键轮询。[F3 样例范围](archive/docs/research/p6-debug-f3.md)。其它平台可实现 IDebugWindows、共用命令与日志。AOT 的 Core 不编只由 CLI 用的离线 Verification 反射 JSON；普通构建/CLI 保全。[用户说明](debug-console.md)。

<a id="d-p6-perf-01"></a><a id="d-p6-perf-01f4-分页性能标题2026-11-22"></a>
### D-P6-PERF-01：F4 分页性能标题

- 仅交互普通 F4 切帧/VM/.NET 三页再回游戏标题，按至释放屏蔽游戏，不占修饰 F4/Alt+F4。WindowCaption 保原游戏标题、合成诊断后缀，不反读 ANSI 标题或改 `@Title`。在真正 Update/呈现点计数，以墙钟每秒采样；600个完整帧间隔估算1% low/P99，不开 coverage/trace/枚举栈，不强 GC。关闭时不读时钟/历史，自动化不建采样器。[指标](debug-console.md#f4性能标题)。

<a id="d-p6-ux-01"></a><a id="d-p6-ux-01交互控制显示比例与播放时基2026-11-23"></a>
### D-P6-UX-01：交互控制、显示比例与播放时基

- F8 游戏内字体列表只排可见页，确认与 Shift+F8 共用应用/重排，Esc 取消。标题取 Viewport.Fit 的物理 framebuffer 比例，不计信箱或重复 DPI；仅变化时合成游戏标题、非100%比例（0.1百分点，极近用 </>100%）、非1倍速、F4 页。双语帮助和短命令同源；UI LANGID 可在 invariant AOT 选择语言。`shot` 读最后呈现帧至游戏存档，F12 沿原行为。

- fps/vsync 仅请求目标；speed 以1/4ms整数余数累计 0.25/0.5/1/2/4 倍，换速不追溯、失焦不积债。只变给 VM/渲染的游戏时刻；设备音频/外部影片保持节拍，无设备随游戏时钟消费。视图/文件/raylib 阈值独立 info/trace/info，屏幕回看512行，改文件阈值仅对后续生效。自动化不用交互适配器。[操作说明](debug-console.md)。

<a id="d-p6-ux-02"></a>
### D-P6-UX-02：交互字体窗口与按游戏语言记忆

- Windows 交互运行用独立 STA 的 Win32 字体对话框替代 D-P6-UX-01 的游戏内列表；不依赖 F3，不与游戏窗口共享 owner/输入队列。游戏在线程内生成字体、当前页与语言快照，在帧间消费带本次打开编号的预览/确定/取消。预览不落盘；切换语言或重载前先还原。非 Windows 或窗口创建失败仍可在游戏画面选择。
- 每个传统族一行，以本地化名和英文名展示；按 cmap 的实际探测字形筛选，GDI 核对映射到的族，必要时仅在本进程私有注册，不能预览时标注。`fonts-v2.json` 跳过旧缓存。同族多个非粗非斜字面优先取最接近 400 的字重。确定或显式改字体才原子更新本游戏的 `player-settings.json`；原文以空串为键，自动化不受用户设置影响。详见 [F8 操作](debug-console.md)。
- 实机核验：在 100%/150% 两屏间拖动窗口，观察行高、边界、最小尺寸和焦点；有未注册但位于索引目录的字体时，确认列表用自身字形或标注“无法预览”，关闭后无系统安装。用真实 IME 在搜索框组字，Enter/Esc/方向键应先作用于候选框，结束组字后才作用于窗口。分别在两种游戏语言确定不同字体，重启验证恢复；取消预览应不改设置文件。

### D-P6-TEXT-METRICS：保留脚本字格，字号独立于字体选择

- 原字体按 GDI 正字高还原 em 和基线，替换字体沿用这两项；布局在逻辑空间按字格、边、影、行距计算。页按源 token 选行，保留只有 Return 没有可画元素的行。见 [原版证据与边界](research/p6-text-metrics.md)。
- 用户字号是按游戏和游戏文字语言保存的 50–200 整数百分比。F8 分离快照同时携带字体与字号，预览仅重排，取消恢复二者；确定一次原子写。沿用 v2 偏好文件/兼读 v1，可选 `fontScales` 的 100% 不落盘，CLI 覆盖不会因只换字体而落盘。缩放游戏矢量字号及其行距/效果，LFT 按作者原字号匹配，CGCaption、LiveCinema 文字和工具 UI 有独立度量。

<a id="d-p6-ux-03"></a>
### D-P6-UX-03：F3 菜单、回显与状态快照

- 菜单中的游戏操作与一条已注册命令一一对应，键盘加速键进入同一入口；菜单不直接改变游戏，用户可以从 `> 命令` 学会对应写法。查找、清屏、换行、复制、显隐、打开目录等窗口操作留在 STA。退出游戏菜单先确认，控制台的 Alt+F4 只隐藏窗口。
- 命令回显和回复都用 `Console` 来源，始终穿过窗口级别和来源过滤；文件阈值独立。紧凑时间、对齐续行、清屏序号仅属于显示层，不截断文件或共享历史。
- 游戏线程在帧间消费 `Status()` 请求，返回不可变 `DebugStatus`（窗口、播放、本地化、VM 位置、日志和语言），不把 VM、字体或窗口对象交给工具线程。F3 可见时约每 500 ms 刷新四栏状态；展开菜单使用最近快照，过期时异步请求而不等待。无交互宿主时玩家字段为空，相应菜单禁用。动态补全也走队列，同前缀共用请求并短时缓存。[操作说明](debug-console.md#f3调试控制台)。

<a id="d-p5-perf-01"></a><a id="d-p5-perf-01按字节回收与确定性边界2026-11-14"></a>
### D-P5-PERF-01：按字节回收与确定性边界

- CPU 图/GPU 纹理/PCM/atlas 默认 256/256/128/32 MiB。包含动画帧/派生裁片；场景、隐藏/裏/Cabinet、Cinema、行内图、预览和活动声音 pin，帧边界只淘汰闲置，可超预算并报告 pinnedBytes。PCM 计动态驻留，已取代整曲方案。字体 Reset 后显式毁纹理，最近重建帧所需字集可超额；系统索引以路径/长度/时间校验。无截图请求不逐页回读，选择保最近1024项及总数。JSONL 含 GC/进程/缓存/启动/阶段，帧长含帧率等待。[统计口径](design/performance.md)。

<a id="d-p5-rel-01"></a><a id="d-p5-rel-01单文件外壳与可重放验收2026-11-14"></a>
### D-P5-REL-01：单文件、外壳与可重放验收

- win-x64 自包含 R2R 单文件、原生自解包，Player 裁剪，CLI 反射发现不裁剪（实测裁剪后 help 丢失）。Native AOT 仅 Player，需旁放 raylib.dll。WinExe 写 UTF-8 日志/report；交互 VM fault 按 D-P6-RJ035854。无边框全屏与 `@FullScr` 同步，PerMonitorV2、逻辑尺寸不变；CUR 从 VFS 内存钩客户区。LPB/LPR 的离焦暂停冻结时钟及 PCM，隐藏/虚拟继续。PlayerCommandLine 集中别名/本地化定义，动作 JSON 源生成；场景输入每帧一次过滤，按下/释放分帧，步骤/总/墙钟/watchdog 均有界，failed 与 blocked 分报。[场景规范](design/release.md)。

<a id="d-p6-dist-01"></a><a id="d-p6-dist-01windows-用户发行与桌面启动2026-11-22"></a>
### D-P6-DIST-01：Windows 用户发行与桌面启动

- `build/package-dist.ps1` 从干净提交取版本和 RID，EXE/build-info/manifest 绑定完整 SHA；项目源码用同提交 git archive，构建时间为 UTC，非逐字节可复现 ZIP 承诺。用户 ZIP 顶层同名目录，Player EXE 在根，未裁剪 CLI 在 tools，另含中文 UTF-8 BOM/CRLF 说明、GPL/第三方声明与 media 中 LGPL FFmpeg。解包白名单、三个 ZIP（用户/项目源/FFmpeg 源）和清单 SHA 同址；复用同提交完好发行，加入新版前验旧 SHA256SUMS，拒覆盖同版本不同提交/改动产物。

- `PrepareForBundle`→`GenerateSingleFileBundle` 间从 FilesToBundle 和即将嵌入的 deps 双向核 DLL/R2R composite、PE/upstream/runtime pack 许可。无参数显示双语拖放提示，免弹窗帮助/自动化；交互默认不限时。Player/trace 写 `%LOCALAPPDATA%/LiveMakerPlayer`，按游戏目录摘要分槽、`--save-dir` 可覆盖。依据[用户与打包入口](../README.md#run-and-publish)。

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

- PlayRoute 只调玩家输入、只读观察不执行表达式，未知项失败列出候选。正式 `trace --fresh` 以新存档目录禁止旁载已有 Status。`prepareRoute/prepareUntil/prepareVariant` 重放，`restarts` 另进程；样例四路线共享合法前缀。`--route-after` 是研究续跑不可冒充 fresh。剧情页、永久标志和回标题共同证明结局，反向互通要原版新槽。见[路线与准备缓存](research/playthrough.md)。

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

<a id="d-p6-l10n-02"></a>
### D-P6-L10N-02：共享表达式字面量与启动语言的呈现

- 动态菜单、比较、赋值跨脚本共享同一序数原文，单独导出 VNTT，不改变旧页段/属性目录。运行时和离线从实际操作数的消费者判定能否替换；按名字查询、对象、资源和静态文字属性不能由全局字典改写。可移植匹配不依赖命令位置；精确位置仅供审计或显式保留旧补丁未译处。依据：样例 2,498 处文本改动、40 处同名字键及同一菜单在旧汉化中部分未译的逐操作数对照。
- 窗口基础标题取活动 manifest，F4/缩放/速度仍由窗口维护。开场图是启动时的呈现阶段，不把署名图插进游戏脚本或存档。虚拟与实时输入共用渐变状态机，开场结束后才启动 VM 和游戏时钟；无开场时沿用原有时序。格式、范围与译者说明见[译文设计](design/localization.md)。

<a id="d-p6-paths-01"></a>
### D-P6-PATHS-01：游戏与译文的路径选择

- 内置译文来源在前，其后按添加顺序注册外部包。ID 取包目录名，忽略大小写去重完整路径；不同目录重名追加 `#2`、`#3`。VFS 只读资源、名字表、脚本和热重载都解析到同一包目录。每个游戏的 v2 设置继续读取 v1 字体；最后主动选择记为「来源路径（内置为 null）＋包目录名」，不依赖会话 ID。可选的 `sourcePackages` 缓存已见过的包名/显示名，使拔掉外置盘、重启后仍可识别和移除离线包。
- 系统选择框用 Common Item Dialog 的手写 COM vtable，无 RCW；每种用途独立 ClientGuid。启动器/控制台使用自己的 STA 和 owner。游戏请求复用延迟启动的 STA，1×1 隐藏 owner 对齐游戏窗口中心，取消、提到前台只投递消息，结果在帧间消费；字体与路径窗口共用一个占用位。toast 仅交互游玩绘制，信息/错误同时记录 Info/Warn，自动化可重复生成相同的游戏画面。
- 服务 STA 在 `Show` 的模态循环里收到 Esc 时，`IFileDialog::Close(ERROR_CANCELLED)` 实测可返回 `S_OK` 却不让 `Show` 返回。通过 `IOleWindow::GetWindow` 向对话框本身投递 `WM_COMMAND/IDCANCEL`；若 HWND 尚未就绪，先尝试 `Close`，在本次 `Show` 内重试投递，返回时撤销重试。
- raylib 6.0 的 [`EndDrawing`](https://github.com/raysan5/raylib/blob/6.0/src/rcore.c) 在轮询输入后用编译开关 `SUPPORT_SCREEN_CAPTURE` 检测 F12，`TakeScreenshot` 自行拼接 `screenshotNNN.png`；没有运行时按键开关。Windows 窗口过程在 GLFW 前截住 F12 按下、重复和释放，只将首个按下交给 Player。其他后端在 `EndDrawing` 期间用 raylib 的保存回调丢弃内置帧导出。Player 的 F12 与 `shot` 共用上一呈现帧、PNG 写出和存档下的命名规则，无需更改工作目录。
- 无参数启动器只负责选择、试读与最近记录；选好后同进程启动一次，游戏结束即退出。游戏内切换先试读目标，再以独立参数启动后继 Player 并正常退出；后继等前一进程释放默认日志。菜单/拖放会确认，直接输入 `open` 与 `quit` 一样不确认。[操作说明](debug-console.md)
- v1 场景支持显式回放 F6 并捕获已打开的面板。它没有系统路径选择器，继续提供四项可回放操作，保留按游戏语言显示的原布局；不能让 Windows 界面语言或新增的交互入口改变既有场景证据。交互游玩及隐藏 GPU 的路径 UI 验收使用六行面板。

<a id="d-p6-perf-settings-01"></a>
### D-P6-PERF-SETTINGS-01：F3 性能设置与限时记录

- 用户选定 F3「游戏」「日志」和等价命令，不增加独立窗口或 F4 页。帧率是省电首选：样例地图 60→30 FPS 每秒分配约 27→14 MiB，每次更新并未减半。保留标准预算，低内存预设不是进程硬上限。菜单只消费分离快照；缓存改动在帧间交给原 LRU、声音 pin 和图集工作集规则。
- `settings.json` 全局共用；`windowScale` 复用游戏自己的 v2 字体/译文设置。持久值与显式启动覆盖分离，即使显式参数等于默认也有优先权，保存另一项不会抄回命令行。原子替换、保留未知字段；恢复默认不清除其他用途。自动化无用户偏好，单给诊断输出 `--perf-log` 不改变运行分类。
- F3 短录使用独立 JSONL、单调墙钟和现有性能样本格式，启动/结束读取累计值之差，整段呈现间隔计算 nearest-rank p95，不平均各秒的 p95，不强制 GC。文件通过 CreateNew 新建，极短时间内停止又开始导致同名时追加序号。最小化只临时修改目标帧率，焦点策略、游戏时基与音频设备时基独立。[操作与设置路径](debug-console.md#帧率与运行速度)。
