# 兼容性语义与证据记录

### COMP-RJ035854：ListCompo 的零匹配输出（2026-11-23）

- `ListCompo(names, kind, parent)` 的**返回值是匹配数**。没有匹配项时返回 `0`，但字符串输出变量中有 **1 个可读元素**：`GetArraySize(names) == 1`、`names[0] == ""`。有匹配项时才按匹配数填入组件名。返回 `0` 和输出零长度数组不是同一件事。
- **高可信**：官方手册 `calc.html` 说明返回匹配数、数组从 0 起、标量与 `[0]` 同义，但没有规定空输出；RJ035854 的 2007 EXE 在 `17364A..1736F8` 先返回计数，空分支把输出元素数设为 1，再写空字符串。样例运行时 `182BF3..182C0B` 有相同分支。
- RJ035854 的 `CHANGECG` 用标量循环变量 `i` 的大小作上限，首轮会读空枚举的 `ss[0]`；ADV-TYPE1 对应循环用 `GetArraySize(ss)`。这不是数组普遍容许越界：2007 的字符串元素 getter/setter 对无效下标都抛出异常。原生求值器如何截获它与变量自身的边界是两个问题。[脚本、原生调用链及对照实验](research/p6-rj035854.md)。

### COMP-STEP4C：标题存档、曲目生命周期、音量和 Memo（2026-11-22）

- **消息分页（高）**：普通 Mes 的 `TTpWord+38h=1`；为零时，原版排版跳过对消息高度的检查。它不是既读/快进位。`PR_TEXTDELAY` 要同时写 Mes `+F8h` 和 Word `+7Ch`；抗锯齿 TRUE 在 Word `+88h` 是 3。官方消息框高 105。读入后能否完成整段 `00000001(7)`，仍须用新种子在原版上签收。
- **音乐（高）**：`Flip` 换可视面，不销毁非可视 Sound。`MovieStop` 的渐停针对当时的实例；同名新音源不继承旧曲的销毁期限。官方两个模式有脚本明确要求的 `op2 → op1`，已是 `op1` 后的 `PR_REPEAT=TRUE` 不应再重播。官方两份标题槽中的 `BGM.PR_MUTEONLOAD` 都为 TRUE，原版载入时确实把音量置零。
- **音量（高：sample PE、手册及对齐录音）**：`media.html` 的 Sound/Movie 音量为 0–1000。对 PCM 音源及 Movie，正值 `v` 产生 `min(0, 5 × (v−1000))` 个百分之一 dB，振幅增益为 `10^(dB/20)`；`v≤0` 发 −10000（静音）。500 对应 **−25 dB / 0.05623**，不是半振幅。MIDI 另走 CC7；这条 PCM 公式不用于 MIDI。套件 Movie 未指定音量，原版实测两种视频后端在默认值都是单位增益，单声道复制到左右声道。
- **Memo（高：存档＋布局代码）**：末尾的每个 CRLF 是一个真实空行；内容、插入点、点击和滚动上限须使用相同的实际行高。末行可以是空行，滑到底仍可定位该插入点。原生 VCL 的外观和闪烁相位不作为像素相等的要求。

逐字段对照、波形配准、静态地址和用户复验见 [P6-STEP4C](research/p6-step4c.md)。

### COMP-STEP4B：原版重存、Flip 中途与子树裁剪（2026-11-21）

- **确认，099caed 原版回传**：两种恢复标题均可点；嵌套裁剪通知 IN/NOTIFY/NOTIFY/OUT，印证几何裁输入、显式 clip 另裁绘制。真结局 type8 的 Idle 页必须进原生 `+180h`；活动面由 Scene `+44h` 选择，不能假定 Base0。缺少图像 Idle 会令脚本在片尾隐藏后不再重显角色。见[两份原版52、线路与像素](research/p6-step4b-portrait.md)。

- **确认，字节＋IDA**：TWdPage 的 `Reported` 是本页完成通知位；零基行/列属于原生排版，行数本身可以是已到页尾的游标。官方10/20的页0均为 `4:0 / Reported=1 / 42×255`，页1为 `0:0 / 0 / 29×0`。其余页未完成不影响当前已完成页。读档显示整页，不按本机字体的行数截断，也不重放文本事件。
- **确认，同一运行时反汇编＋原版 LiveLog**：挂起的 Flip 在完成阶段交换活动面，并按已保存的 Delete 位清空旧面。`BeginFlip` 的场景树此时在 Player 已是换面完成后的状态；这个树与原生 Flip 中间 PC 并不配对。标题在 `■選択実行(71)` 的 Wait 稳定显示，未选项，`0000006D@61` caller 仍在；发行槽23位于该同一调用的入口，由游戏自身建立菜单，57保留 Wait 对照。
- **确认，官方手册＋真实图与事件＋反汇编**：普通可视父控件矩形约束所有后代，逐层取交集；右、下边不包含。绘制在祖先几何矩形上再叠加每层正宽高 `PR_CLIP*`（`graphic.html` 175、`interface.html` 125：“子も含めて”；任一维为零不启用显式裁剪）。`16B744` 用该控件的绝对绘制原点加 clip 左/上；普通定位先叠加父原点、位置和 plus，减去按 zoom 调整的 offset。空**几何矩形**没有后代可绘制，这和未设显式 clip 不同。
- **命中**：普通 Box/Menu/Wave 的 `TLiveControl` 以及 Image/Button 的专门实现均先以自身绝对矩形过滤，再从后往前检查子树；不把祖先透明像素当成孩子的遮罩。普通几何命中没有绘制的 `PR_CLIP*` 测试。PrevMenu/Cinema 同样先检查自身矩形，再进入内部专门分派。原版 input 在线内/线外各点一次只有一次 B 通知。显式 clip 内外、负 offset 的组合另有 `clip-nested` 对照。Cabinet 的内容不作为普通可见子树；Flip 对两个面的场景各自裁剪。旋转图像的父矩形是变换后的外包矩形；特殊运动、遮罩及像素边缘不由矩形实验推定。
- **原版限制，已由原版自读对照确认**：带非空 PushVar 和普通 DB 的 slot14 并非正向互通基准。空栈读档后仍可在回调中 Push/Pop，并观测变量、可见性、DB、音频和 Timer。见[根因、证据与原版实验](research/p6-step4b.md)。

<a id="comp-kit6-ui"></a>
### COMP-KIT6-UI：验证页面反馈与原版参考边界（2026-11-16）

- **套件问题确认**：旧focus/input/host等Button只有底图，无PR_TEXT；visual-input的地图/Wave回调只写日志，
  用户无法从屏幕判断操作是否生效。KIT6统一明确合成文本控件的字体/颜色，按钮补标签及状态图，交互增加状态/计数。
  隐藏Player已验证真实坐标命中、地图SELECT、Memo中文文本、Wave计数和Fade恢复，截图见`tmp/p6-kit6/tests/kit6-page-review/`。
- **原版提交边界**：套件直接入口改为Call→Wait1200→Terminate，终点保存及恢复回调保留≥1200ms提交间隔；
  focus原先以返回Exit的页直接启动，现使用有Terminate的入口。采用已在P6-NATIVE确认的时序，新增页面仍由协调者复核。
- **MEDIA-M2参考**：MPG/AVI完整页使用DirectShow，WMV完整页单独以WMP运行；normal/overlay、暂停、重播、淡出均保留。
  完整页及点击控制没有预期限制豁免；仅旧两个短DS WMV控制继续使用COMP-NATIVE-P6-R4的窄匹配规则。
- **不外推**：B跨父框的绘制/命中以新页面两处坐标和日志对照为准；旧黑屏答卷不能单独证明原版裁剪语义。
  `Length`返回编码字节长度，Memo计数明确标bytes；隐藏输入不证明真实IME候选行为。
- **第四步开放项**：COMP-MENU-AUTO-01、soak内存、原生v202槽读取以及其它明确的Player缺陷。
  协调者预跑照常记failed并注明已知问题，不改成成功，也不让用户反复重做；STATUS改变后的附加数据规则已由D项处理。

逐条用户备注、计划与证据边界见[KIT6交付说明](verification/kit6.md)。

<a id="comp-kit6-save"></a>
### COMP-KIT6-SAVE：VM附加存档与原生槽的兼容规则（2026-11-16）

- 原生槽（`GAMESAVEDATA<n>`/`STATUSSAVEDATA`）是唯一恢复依据；`LMPLAYER_VM_<n>`和`LMPLAYER_STATUS`
  只保存Player额外的场景、栈、历史、数据库字符串等信息，并以对应原生槽最终序列化字节的SHA-256绑定。
- 读取时若附加JSON无效、版本不支持或`NativeHash`与当前原生槽不一致，Player现在忽略该附加数据，
  继续使用原生槽恢复，并写入warning，包含key、原因、expected/actual hash；不再因旧附加数据启动崩溃。
  匹配时原有附加恢复路径不变。
- 写入端现在先将槽放入`SaveDatEntry`，再对该条目实际写出的字节计算hash后写 companion，避免内存record与最终VF序列化字节之间产生绑定漂移。
- P6-KIT5旧结果中的`sample-save/restart-player`和`play-true/player-return`均在启动阶段触发旧异常；
  这些外部存档通过`LM_KIT6_REGRESSION_SAVES`可选测试读取，不进入仓库。因旧包日志只保留异常、未保留写入时record快照，
  无法从历史文件证明某个具体字段先被改写；可复查的根因是旧读取端把hash mismatch当成致命格式错误，且写入端没有以最终entry bytes作明确绑定。
- 规则不把原生槽损坏伪装成成功：原生槽本身解析失败、脚本PC越界或恢复逻辑错误仍失败；只有额外数据被丢弃并记录warning。

<a id="comp-native-p6-r4"></a>
### COMP-NATIVE-P6-R4：WMV原版专用集成路径限制与WMP参考（2026-11-16）

- **原生确认**：`ddf0164`默认集约206秒、Sweep约247秒；真正cold/warm、输入、保存和MPG/AVI均通过。
  归档None和EXE旁散文件的同一WMV、`UseWMP=0`均停在`smoke.lsb(0)` Movie，无弹框/崩溃、无后续存档帧；
  同文件`UseWMP=1`执行完成。适用范围是此次样例runtime/live.dll及协调者本机，不能推广到所有WMV或所有DirectShow。
- **标题采集确认**：协调者`dd5efe9`以截图同源的BitBlt+GetDIBits像素取代跨进程窗口DC的GetPixel；
  两种官方完整标题重跑complete，非白样本8343/9512、exit0。该修复及`8aa5a7c`共享日志修复保留。
- **离线排除文件/通用解码问题**：独立I386程序对原WMV、24个编码/音轨/GOP/ASF头及索引变体、
  MPG/MPEG4-AVI/RGB-AVI做RenderFile、强制AsyncReader、强制RGB24/VideoInfo连接。
  原文件SHA256与原版包payload一致；完整结果、过滤器CLSID和HRESULT见[第4轮记录](research/native-p6-round4.md)。
  通用32位DirectShow及RGB24转换可用，离线成功不等于原版成功。
- **静态确认**：样例`live.dll`的合成WMV路径显式创建WM ASF Reader，安装旧式`CKeyProvider/IObjectWithSite`，
  `IFileSourceFilter.Load`后逐输出pin Render，并使用仅接受RGB24/24bit BI_RGB的自定义渲染器；
  MPG/AVI等扩展名走自定义源。它不是简单RenderFile，也不是已确认使用标准SampleGrabber的实现。
  未动态定位原版挂起的具体调用，不能断言KeyProvider或RGB24是根因。
- **套件决定**：保留原WMV字节，默认以已获原生确认的`video-wmp`作执行参考。
  `video-wmv`与`video-wmv-loose`留Sweep、声明精确预期限制；仅匹配Movie(0)静止、达到停滞阈值、
  强制结束、exit0、有截图且所有后续产物仍缺失，同时无崩溃/弹框/启动或证据错误，才标`expected-limit`。
  保留`observedStatus=stopped`与原始reason/尾行/缺产物；其它异常仍为失败，实际完成仍记complete。
- **参考边界**：WMP原生GAL不包含视频表面，执行完成与可见画面分别记录。尚无任何新编码经原版确认成功，
  不把离线编码变体包装成原版修复。Player的FFmpeg/VFS路径不继承这条专用DirectShow限制。

证据根`tmp/p6-native/round4/`；原生证据仍在`tmp/native-smoke/ddf0164/`。
下述第3轮“散文件/ASF源”假设已由本轮对照收敛，历史记录保留。

<a id="comp-native-p6-r3"></a>
### COMP-NATIVE-P6-R3：原版第2轮确认与剩余采集修复（2026-11-15）

- **原生确认**：`eefdf96`默认集231秒、Sweep308秒。设备点击、focus离焦5秒、slot38/memo恢复、
  归档None的MPG/AVI/RGB-AVI画面、两种官方完整标题及11项轮询识别均成功。
  标题的stopped是采样落在白色过渡期：第5秒后的PNG已有背景、logo和6个菜单项，关窗均exit0。
- **标题采集修复**：到菜单第71行、仅在选择页/idle页内至少3次命中且稳定≥1200ms后，
  才保存`title-ready.png`、取非白样本并关窗；不能仅凭第一次访问Wait后的固定延时采样。
- **Menu写出错误**：transient漏写FONTCOLOR，缺省黑字落在黑底。现在显式写普通/悬停对比色、字体、边距和行距，
  采用短标签，点击移至行内。旧“warm complete”日志其实未进入预热页；新warm强制要求该分支，cold禁止该分支。
  其它合成Menu已审计：main有白色正文，补明确悬停色；defaults的空Menu专用于测缺省属性。
- **WMV局部限制仍需判别**：相同WMV在归档None+DirectShow仍停Movie，在WMP下完成。
  默认项改为仅散文件WMV+显式UseWMP=0，归档WMV移Sweep对照，payload和LSB一致。
  “本机DirectShow ASF源要求真实文件”目前是待验证假设，不能推广为原版一律禁止归档WMV。
- **手册边界**：`ref/livenyan/docs/livenovel/option8.html`及安装器`help/Novel/option8.html`
  提供“ムービーファイルをアーカイブ化”选项（勾选才放归档）；同页规定WMV/WMA需要WindowsMediaPlayer。
  `menu_scenario.html`明确默认DirectShow及`[Video]UseWMP=1`回退；查阅处未规定WMV必须散放。
- **Player无需对应格式限制**：`FfmpegBackend.Prepare`接收VFS解压后的bytes，写入真实临时`.media`文件再交给
  FFprobe/FFmpeg，不走原版自定义DirectShow流源。无需要求Player用户将WMV散放，或复制原版后端限制。
- **WMP/overlay截图边界**：原版WMP GAL为1色/0非黑像素，overlay为9色/10非黑像素；这两种模式的
  视频表面没有进入本次原生SaveScreen。保留窗口截图供目视，不能用黑GAL否定播放，也不能用exit0证明画面。

证据与实验判读：[第3轮记录](research/native-p6-round3.md)，证据根`tmp/p6-native/round3/`。
以下保留前两轮发现；第2轮标为待验的标题/点击/提交/MPG与AVI现已获得上述原生确认。

<a id="comp-native-p6"></a>
### COMP-NATIVE-P6：原版参考优先与套件输入修复（2026-11-15）

- **确认并修复**：官方LPB的exit_lsb错误保留`.lsc`，归档实际只有`.lsb`；现在init/exit均正规化并链接检查。
- **确认并修复**：合成XML LPM错误使用二进制版本106。原版`10E180`的XML分支在`10E256`拒绝<200；
  样例27个XML全为200，两个合成LPM已改200。协调者`b46310e`冒烟中automatic完整完成（16槽/59图），
  repeat及4个LPM控制均正常显示；official-sample出口确认exit0。
- **确认编译错误，原生效果待第2轮**：普通文本/事件被统一写成TpWord105。样例`1587E4`只读装饰表后直接读glyph数，
  将空条件表的0误当glyph数；官方标题6个背景/音乐事件因此全部跳过。新版`161D44`支持104/105，
  但glyph条件`-1`会进入`15C580 → 1588F8 → TList.Get`的非法索引路径，与TextIns停留吻合。
  编译器现在选最老无损布局102/103/104/105；104+补合法TRUE默认条件，105+补空链接并重映射引用。
  两种完整标题、精确TextIns、显式背景和MesNew透明性探针见[第2轮调查](research/native-p6-round2.md)。
- **确认流接口限制**：原版`198104 → 197268`返回range/file或TScramble流，未做zlib解压；
  样例175个OGG是Encrypted(2)，46个MID是EncryptedZlib(3)。套件原先所有媒体Zlib(0)，现流媒体使用None(1)，
  MIDI仍可压缩。此规则仅应用于原版构建层，通用VF writer默认不变；不能以普通归档读取能解压推断流接口也能。
- **区分完成和有效视频帧**：旧原生GAL中散文件MPG有11044种颜色，归档AVI/RGB-AVI及WMP-WMV均纯黑；
  旧exit0不构成画面证据。默认视频新增GAL帧检查，WMP/overlay单列统计（外部表面可能不可捕获）。
  Movie默认DirectShow，`Video/UseWMP`可走WMP；仍依赖本机32位解码器。未压缩归档的实播效果待协调者确认。
- **原版输入/保存**：窗口消息点击未被接受，运行器改用前台+真实光标定位+120ms悬停+SendInput按住至少100ms；
  focus离焦5秒后切回。cabinet的GameSave与Terminate同刻度曾丢slot38，所有活跃合成保存终点留出至少1200ms。
  这是原生参考采集规则，可靠性须由下一轮原版产物确认。
- **开放Player问题**：`VM save supplement does not match the native slot`启动崩溃及COMP-MENU-AUTO-01继续延期，
  原版参考完整后统一处理。本轮不将exit0或LiveLogFinal独立作为成功标准。
- 交付与判定：[native-smoke](verification/native-smoke.md)。IDA会话`p6-native-sample`及`p6-native-modern`，证据根`tmp/p6-native/round2/`。

<a id="comp-kit5-01"></a>
### COMP-KIT5-01：普通兄弟组件的名称字节排序（2026-11-15，静态及用户probe v3确认）

- **确认**：父控件`+3Ch`是子对象TList，追加后调用`16D0A4 → 20FF8`，比较器为`16CE48`。
  普通有名组件在`16D037..16D047`比较`+10h（PR_PRIORITY）+14h（内部偏移）`；相等时
  `16D065 → 18824`逐个比较无符号字节，最后比较长度。它是区分大小写的CompareStr，**没有**AnsiCompareText、CompareString或locale折叠。
  日语游戏因此按CP932字节序，而非UTF-16码点序；`愛=88 A4`先于`悪=88 AB`。
- **确认**：绘制`16CB58..16CC6F`从子列表0向末尾递归；几何命中`16CDB0..16CE3B`从末尾向0找首个命中，
  子对象仍受父对象的整体层级约束。没有“Box永远在Img/Menu上面”的普通类分支。
- **确认**：Box `120EF0`、Img `124F44/122464`、Caption `12D4B4`、Menu `13DF14/13A5BC`的构造链保留优先级零初值；
  通用空优先级在`1904BE..1904CE`传默认0，写入共同setter `16A8D8`。这四类无nil/empty产生不同优先级的证据。
- **确认**：重建/换父追加并重排；改成不同PR_PRIORITY会清内部偏移并重排父列表（`16A8D8..16A90D`）。
  单独改名`16DA58..16DBBF`不重排，下一次追加/换父/不同优先级才使用新名；实现缓存排序时的名字键。
  TList QuickSort本身不稳定（`20F74`），普通唯一名称不产生相等键，因此重建不以创建序决定层级。
- **确认，内部对象边界**：比较器前置处理拖影对象`TLiveBlurImage`（VMT `112B10`）、其宿主、保留名`01 01`及`01`前缀。
  `+14h`还被菜单内部项序号、Cinema/动作路径使用。这些内部图元继续由专用呈现器处理；本轮修复SceneGraph普通组件的名称tie-break，
  不是宣称所有内部图元均可仅靠PR_PRIORITY排序。极端i32优先级相减溢出不在本轮确认范围。
- **确认本探针路径**：BACKSURFACE是另一棵同型父树；Flip转移后的可见性由probe v3的下方绿→红且保持红色确认。
- 用户证据：`probe-392f02f/results-20261115-104640091`中两种创建顺序均为sample_image盖our_image，
  完整行P-MENU可见/可点；主菜单及棋盘格被名为stage的同优先级根Box遮挡，与上述比较器相符。
- 用户probe v3：`tmp/native-probe/probe-238c01b/results-20261115-132802285`，Z1十二格、Z2八格全部绿色；
  Z3的`00001603/00004101/00006686.png`分别为GGG/GRG/GGG，surface绿/红/红。三页LiveLog均到Terminate。
  automatic/main答卷均为1，棋盘与菜单恢复。截图布局与固定Player相符；命中反向、改名延迟重排及内部偏移边界仍以静态证据为准。
- 实现：`SceneNameOrder`缓存CP932键，`SceneGraph.Children`供绘制、命中和键盘候选共用；
  Unicode独有名称用`1 + UTF-8`扩展键，CP932键前置`0`编码标签，确保两域不碰撞；属于Player约定。
  对象查找的既有大小写规则与绘制排序不同。
  [静态证据和验收](research/native-kit5-ordering.md)，证据根`tmp/p6-kit5/`；开发侧只运行Player/自建工具。

<a id="comp-menu-auto-01"></a>
### COMP-MENU-AUTO-01：Menu自动宽度与滚动条（2026-11-15，原生现象确认，Player兼容项开放）

- 输入：KIT5的`main.lsb`，Menu省略`PR_WIDTH`，`PR_ROWCOUNT=20`，共34项。
- 用户原生截图：`tmp/native-probe/probe-238c01b/results-20261115-132802285/main-full/captures/00001482.png`。
  原版宽度随文字自动扩展，长标签完整显示，可见20行，没有绘制滚动条。
- Player当前省略宽度时使用220像素默认值，绘制滚动条并裁短长标签；对照
  `tmp/p6-kit5/cmd-frozen-check/main-full/gpu/timeline-001000.png`。这是尺寸/菜单呈现差异，独立于已修复的兄弟排序。
- **开放**：自动尺寸算法、边距/字体测量及超过ROWCOUNT的翻页/滚轮行为尚未完整确定；本任务不修改Player Menu尺寸。
  完整kit新增`menu-layout`对照步骤，原版/Player分别停留主菜单并留截图，记录长标签、20行及滚动条。

<a id="comp-kit4-01"></a>
### COMP-KIT4-01：组件完整属性行与 nil / 空解析器（2026-11-15）

- **确认，样例运行时**：掩码缺位留下 nil；置位且表达式为空则创建非 nil `TLiveParser`，操作数列表长度为0。
  `18FDA7..18FDC8`按掩码分配，`18FE34`只读取已分配项；二者在原版中不等价。
- **ImgNew根因确认**：`191772`读`command+80h`，即`18h + 26*4`，零基属性26为`PR_DELAY`；
  `19177E`无条件调用解析器复制`17D9F4`，后者`17DA03`读源指针`+8`。缺位会在读取GAL之前解引用nil。
  用户权威实跑`probe-8c9c0a6/results-20261115-024723282`的两种GAL顺序均停在第一条ImgNew，
  automatic/loose/unpacked均尾止`transitions.lsb(9)`，与静态路径相符。
- **Menu默认应用差异确认，具体致不可见字段未隔离**：公共应用`18FF8A`跳过nil，非nil空解析器进入类型默认值分支。
  用户截图确认两侧项目都不可见（旧答卷`menuVisible=1`误填不采用）。不能直接归咎`PR_VISIBLE`：
  `16BC8E`构造已置true，`1909B4`的空值默认也是true；Menu单字段因果关系仍待进一步证据。
  KIT5追加：用户probe v2已确认P-MENU-FULL两侧可见可点；main的剩余遮挡由COMP-KIT5-01解释。
- **规范集合确认**：样例261份LSB的全部头部行众数，独立匹配42份官方XML表众数；覆盖24种组件命令。
  无表源码用规范集合加显式扩展属性；有XML/B101–104表则精确保留其行，包括未使用行及启用但未赋值属性。
  不对读入LSB规范化；空表达式写`00 00 00 00`。选择与版本变体见[LSC格式](formats/lsc.md#component-rows)。
- **Player约定及修复**：组件属性empty==absent；原有应用循环已跳过空表达式，名字读取两处补上相同规则，
  避免空`PR_NAME`求成字符串`"0"`。24类全部属性的状态指纹/未命名对象测试、样例字节往返及Player基线比较见
  [KIT4验收](verification/acceptance-kit4.md)。原生恢复效果由probe v2用户确认。
- 来源：同一`tmp/Game_runtime.exe`的只读PE/Capstone反汇编，VA/ImageBase约定沿用[IDA地标](research/ida-landmarks.md)；
  汇编、独立表调查与原始空表达式偏移保存在`tmp/p6-kit4/`。

### COMP-KIT3-01：LSB ParamType与原生调用返回值（2026-11-15）

- **确认**：LSB版本后的u8为页面返回值`ParamType`，原生构造缺省1。源码XML及B101–104第2行必须保留；
  `Flags`是旧模型误命名，不是可忽略填充。正式样例261份LSB无0，官方172份LSC类型分布为1×167、3×3、4×2。
- 来源：`tmp/Game_runtime.exe`，imagebase=`10000h`，IDA会话`c6c57ab5`：`TPage`构造`18AFCC`、加载`18B4E8`、
  参数工厂`1742D8`、Call`18F42C`（读类型`18F5C3`）、取返回值`18C7C0`；汇编及RTTI交叉核实。
- **确认**：工厂0是`TParamVar`，1/2/3/4是`TParamInt/TParamFloat/TParamFlag/TParamStr`。
  `@Result`写入转到调用帧返回对象；类型0未绑定变量项，setter直接no-op，getter返回零/空值，因而不能替代原声明的标量返回类型。
  `@ParamStr`仍为独立入参数组。页面及参数布局见[LSB格式](formats/lsb.md)与[IDA地标](research/ida-landmarks.md)。
- **边界**：原版黑屏实机证据证明旧包失败，但不能把“通用构造函数”误认成“裸TObject”，也不能仅凭类型0断言全部页面无法执行。
  `TPage_ExecuteCurrentCommand`没有该分支；它能吞入命令异常并设置停止标志。此次修复已确认的头字段错误，黑屏唯一根因仍待用户复测。
- 二进制读写保留原始ParamType字节；新建脚本默认1、源码保留显式值，避免破坏原档/翻译的逐字节往返。
  VM暂沿用已有动态返回值模型，本轮未改指令/Player行为；单纯Player演练不能证明原生类型强制转换及显示兼容。

### COMP-PLAY-01：通关、永久状态与自动输入的证据边界（2026-11-14）

- 官方 `00000048.lsb` PC35 写 scope-3 `ステータス１回目クリア`；第二周目将它复制到剧情标志，
  公园才出现长结局选项。空白重放实际验证两次结局及返回标题，脚本条件与运行证据均确认。
- 样例四主结局分支与 `シーン回想A[50..53]` 的脚本依据见 [playthrough.md](research/playthrough.md)。
  页段覆盖、永久标志及流程结束共同作为通关证据，研究续档的计数不能代替 fresh 完整重放。
- 六条主结局 fresh 路线已通过；样例四路线返回标题后分别仅保留对应结局标志
  `10/10/1/10`。其中堕落首次写 1，回想菜单条件为 ≥1，不能套用其他结局的 10。
- 所有正式路线零 VM 异常与 cmd/func/event unimpl；样例仍有 9 种资源请求诊断并集，
  已在研究文档逐项列出，未据此假定原版画面一致。
- 路线输入只操作可用菜单/控件；负菜单选择表示放弃本次自动输入，未知项不回退到首项。
  这是本项目宿主 API 约定，回归 `PlayRouteTests.UnknownMenuStopsWithoutActivatingTheFirstItem`。
- `--fresh` 禁止导入资源旁的原生存档。CLI→隐藏 Player 的恢复已经验证；原版反向读档仍待
  PLAY-M1 用户实验，不能据此声称双向原生互通。

本文件只记录与 LiveMaker 原版兼容性有关的非显然语义。工程选择见
[`decisions.md`](decisions.md)。每条语义应带出处与可信等级；待研究事项不能作为确认结论。

## 来源优先级

1. 官方手册：工作区 `ref/livenyan/docs/livenovel/`，原文为 Shift_JIS HTML。
2. 官方模板 `.lsc` 源码：工作区 `tmp/official/`。
3. IDA 对原版运行时或 `live.dll` 的分析：记录目标文件、地址和调用路径。
4. 原版游戏的受控对照实验：记录环境、输入、预期与实际结果。
5. livenyan 等第三方实现：只作为格式线索，不能单独证明语义。

有冲突时，保留各方证据及适用版本，不把猜测覆盖为事实。

## 可信等级

| 等级 | 使用条件 |
| --- | --- |
| 确认 | 官方资料明确说明，或已有可复查的直接证据；写清适用版本和限制 |
| 较可信 | 多条间接证据一致，仍有边界条件或版本差异未验证 |
| 推测 | 为推进实现采用的假设，需注明验证方法与最迟确认阶段 |

## 记录模板

新增记录使用稳定编号，并说明该结论影响的格式、指令或组件。

```markdown
### COMP-0001：语义标题

- 语义：精确描述输入、状态变化与输出。
- 范围：适用版本、文件格式、指令或组件；未覆盖的边界条件。
- 出处：手册文件及小节 / 模板路径及行号 / IDA 地址 / 对照实验命令。
- 证据：必要摘录、调用路径或可复现实验结果。
- 可信等级：确认 / 较可信 / 推测。
- 实现与测试：代码位置、测试名称或待实现事项。
- 未决问题：反例、冲突证据、后续验证方式。
- 核实日期：YYYY-MM-DD。
```

## 已记录语义

以下 IDA 地址一律为 **`tmp/Game_runtime.exe`（32 位 Delphi，ImageBase = `0x10000`）的 VA**。
目标身份见 [运行时地图](research/ida-landmarks.md)。原研究未运行原版动态对照；静态数据复核见
[复核记录](research/ida-q1-q13.md#verification)。条目中“播放器设计”只确认本项目约定，不能当成原版行为已获证明。

<a id="comp-0001"></a>
### COMP-0001：Q1 的 `\x01` 是 EVENT END 批次结束标志

- 语义：事件字符串首字符 `\x01` 在加载时删除，另存 `EndBatch=true`；对应 `<EVENT END>`，
  结束当前连续事件批次，不是内置事件标志。脚本接收去前缀的名字。
- 范围：目标运行时 TWdOpeEvent；样例 LSB v117 / TpWord v102。
- 出处：官方 `text.html` 的 EVENT/END（HTML 第 2033–2048 行）；IDA `0x15A4C0`，
  关键分支 `0x15A523..0x15A55A`；markup 编译分支 `0x158148..0x1581C9`。
- 证据：加载将首字节转为对象 `+0x1C` 布尔值，载荷在 `+0x20`；markup END 正向产生该字节。
  [完整研究](research/ida-q1-q13.md#q1)。
- 可信等级：确认。
- 实现与测试：格式层保留原字节，暴露载荷与 EndBatch；VM 不依事件名前缀选两套处理器。
- 未决问题：完整播放状态组合另见 COMP-0006。
- 核实日期：2026-11-14。

<a id="comp-0002"></a>
### COMP-0002：连续事件收集、渐显完成与 ONNOTIFY 队列

- 语义：有 ONNOTIFY 时收集连续事件；当前事件 END 或下一个 glyph 非事件时停止本轮收集。
  待发串非空且已显示字符的待渐显列表为空时，按顺序提交各载荷，入 ONNOTIFY 脚本队列，随后调度执行。
  无 ONNOTIFY 时该路径不派发，也无按 PAUSE、WAIT、MOTION 等名字的原生兜底。
- 范围：正常 TLiveMes 文本播放；不能简化成遇到 glyph 即同步调用脚本。
- 出处：IDA `0x12FF88` → `0x1559DC` → `0x158700` → `0x130830` → `0x17150C` → `0x18C34C`；
  ONNOTIFY 设置 `0x130984`；官方 ADV-TYPE1 `ノベルシステム/メッセージボックス/イベント.lsc`。
- 证据：事件以 TAB 拼到 `TWdPage+0x40`，`0x155E9E..0x155F40` 检查待渐显列表；
  样例脚本 41 个无前缀分支，官方 42 个，仅多 REPLAYSND；四个官方 MesNew 绑定事件脚本。
- 可信等级：确认所追踪的收集与入队路径。
- 实现与测试：VM 保存批次/待发队列；后续用合成 `A, B(END), C`、前文渐显和脚本 Wait 验证时序。
  计划中的无 ONNOTIFY 最小兜底是播放器附加策略。
- 未决问题：END 还通过共用 glyph delay 路径影响推进；精确调度与等待组合不能仅凭分批结果外推。
- 核实日期：2026-11-14。

<a id="comp-0003"></a>
### COMP-0003：空 END 只形成批次边界

- 语义：原始事件串仅 `\x01` 时，去前缀载荷为空，不产生空名字 ONNOTIFY，但仍终止本轮收集。
- 范围：零载荷 END；不据此推断“首行空但仍含参数”的其它载荷。
- 出处：IDA `0x15A4C0`、`0x1559DC`、`0x78FF4`；`tmp/notes/q1-q13-data-evidence.json`。
- 证据：无已有载荷时待发串为空；有已有载荷时只追加末尾 TAB，拆批不生成末尾空项。
  样例 3,248 次空 END 后的完整尾部为 MESEND 2,822 次，或 NOREPAGE、MESEND 426 次。
- 可信等级：确认。
- 实现与测试：保存空 END 的调度作用，不将其当空事件、隐含 MESEND 或占位人名。
- 未决问题：其它空载荷形式未进行完整语料普查。
- 核实日期：2026-11-14。

<a id="comp-0004"></a>
### COMP-0004：事件参数复现 Delphi TStrings.SetTextStr

- 语义：单事件载荷按 CRLF、单 CR、单 LF 拆行；CR 后紧随的 LF 一并消耗。
  内部空行保留，终端分隔符不额外产生空参数；空输入为零项，遇 NUL 截止。
- 范围：ONNOTIFY 载荷到参数数组；与事件批次的 TAB 分隔不同。
- 出处：IDA `0x130830` 经 TStringList VMT `+0x2C` 调 `0x22920 RTL_TStrings_SetTextStr`。
- 证据：`NAMELABEL\r\n` 只有一个参数；合成例 `A\r\n\r\nB\n` 得到 `A`、空串、`B` 三项。
- 可信等级：确认。
- 实现与测试：独立实现该拆行规则；覆盖混合换行、内部空行、尾分隔符、空输入、NUL。
- 未决问题：不把 .NET 默认保留尾空项的 Split 行为套入原版参数计数。
- 核实日期：2026-11-14。

<a id="comp-0005"></a>
### COMP-0005：@ParamStr 越界、@ParamCount 与 @Sender

- 语义：`@ParamCount` 为当前参数数组长度；`@ParamStr[index]` 越界返回空串。
  文本通知 sender 为消息框，`@Sender` 返回其组件名；入队记录和执行上下文保存这些值。
- 范围：目标运行时事件参数；空参数值与不存在的参数必须通过 ParamCount 区分。
- 出处：IDA `0x130921`、`0x17150C`、`0x18C34C`；getter `0x18C744/0x18C750/0x18C788`。
- 证据：TProject `+0x24/+0x2C` 为参数/sender，派发时替换；ONNOTIFY 事件种类 `0x21 / 33`，
  属性 PR_ONNOTIFY 则是 `0x22 / 34`。见 [结构地图](research/ida-landmarks.md)。
- 可信等级：确认。
- 实现与测试：VM 使用事件上下文及参数栈，getter 不对越界抛异常。
- 未决问题：嵌套事件与等待恢复的全部状态组合仍待动态验证。
- 核实日期：2026-11-14。

<a id="comp-0006"></a>
### COMP-0006：END 与历史、已读和快进的边界

- 语义：END 自身只编码分批/延时，不是历史过滤、已读、快进忽略位。
  历史显示另走 CallHist 路径；“历史显示整体不重放文本事件”较可信，不能外推为所有回想都不执行事件。
- 范围：已追踪的普通播放与 CallHist；历史返回、GameLoad 中途恢复、场景回想和 skip/Wait 组合未穷举。
- 出处：IDA `0x1559DC`、`0x1946F4` → `0x11035C`、`0x12FF88`。
- 证据：CallHist 设置消息模式 `+0xFC=2`、播放页 `+0xC8=-1`，普通播放仅在页号非负时推进；
  END 分支没有依据其值查询历史或 skip 状态。
- 可信等级：前缀用途确认；历史不重放的整体结论较可信。
- 实现与测试：按播放状态控制事件，不依前缀过滤；Phase 2/4 补状态转移对照。
- 未决问题：上述状态组合的原版动态行为。
- 核实日期：2026-11-14。

<a id="comp-0007"></a>
### COMP-0007：Q13 表达式文本只识别三种转义

- 语义：双引号字符串只将 `\n` 转 CRLF（`0D 0A`）、`\\` 转一个反斜杠、`\"` 转一个双引号；
  其它组合原样保留反斜杠及后续字符，不解释八进制、十六进制或 Unicode 转义。
- 范围：表达式源码 lexer；未知例 `\301`、`\q`、`\r`、`\t` 均保持字面形式。
- 出处：官方 `calc.html`“文字列 / エスケープシーケンス”；IDA `0x1739F0`，
  `0x173A7D..0x173A8A` 只比较 `22/5C/6E`，CRLF 常量 `0x173AD8`。
- 证据：名字表 80 个键全部原样命中；其中 26 个带目录反斜杠、共 372 次引用，
  `モブ\301◆◆魔物A.gal` 的反斜杠不能删除或解八进制。[研究](research/ida-q1-q13.md#q13)。
- 可信等级：确认；三种转义来自手册，未知保留与 CRLF 由二进制补足。
- 实现与测试：文本解析器按该集合处理，覆盖已知/未知转义及转义引号。
- 后续结论：名字表值的字面 `\n` 在 TSV 导入时转换，见 COMP-Q6-02；不是表达式二次反转义。
- 核实日期：2026-11-14。

<a id="comp-0008"></a>
### COMP-0008：转义扫描以逻辑字符为单位

- 语义：原版 ANSI 字符串按 DBCS 逻辑字符扫描；日文 ACP 下 `ソ=83 5C`、`表=95 5C`
  的完整字符不等于 `005C`，不会把尾字节当反斜杠。
- 范围：原版采用系统 ACP 的 `IsDBCSLeadByte`；不代表其它宿主区域同样正确。
- 出处：IDA `0x173A33` → `0x6EF98 Legacy_JCharAt`，`0x6E9B8 Legacy_JLength`、
  `0x6E7E0 Legacy_CharIndexToByteOffset`。
- 证据：双字节字符返回 `(lead << 8) | trail`，扫描不会单独重访尾字节；
  样例名字键没有这种字符，证据来自算法而非名字键实测。
- 可信等级：确认原版算法。
- 实现与测试：播放器先按游戏编码解码，再按 Unicode 逻辑字符识别 ASCII 转义；覆盖 `ソ`、`表` 紧邻引号和反斜杠。
- 未决问题：Unicode 扩展是播放器方案，不继承原版系统 ACP 依赖。
- 核实日期：2026-11-14。

<a id="comp-0009"></a>
### COMP-0009：源码表达式与已编译字符串的边界

- 语义：TpWord 变量 glyph `<102` 保存编译表达式，`>=102` 保存源码；HistChar 继承该路径。
  v102 起的源码与 Calc() 一样运行时进入文本编译器。已编译 type 4 字符串按长度读取并直接赋值，不再转义。
- 范围：变量 glyph、HistChar、Calc()、LiveParser 操作数。
- 出处：IDA `0x15AAAC/0x15AB8C`、`0x17BE94`、Calc case `0x185B05/0x185B98`，
  写字符串 `0x17A5AC..0x17A647`，读字符串 `0x17ACFC..0x17AD54` → `0x176CD0`。
- 证据：写入只去外围引号，读取只做长度/字节赋值；编译串里字面的 `\n` 不会在加载时变换。
- 可信等级：确认。
- 实现与测试：保留两种输入模型，共用求值器；区分源码转义测试与二进制字符串逐字节往返。
- 未决问题：只有显式再交给文本解析入口时才重新适用字符串语法，资源中的 `\n` 不能一概展开。
- 核实日期：2026-11-14。

<a id="comp-0010"></a>
### COMP-0010：Q7 的 Call 经 @ParamStr[] 传参

- 语义：Call 参数表达式逐个求值并转字符串，目标经 `@ParamStr[0]...` 读取；
  返回值用 `@Result`，返回时恢复调用者参数，不写入 Param1..N 普通变量。
- 范围：Call 的参数通道；作用域见下一条。
- 出处：官方 `sequence.html`“コール”；IDA `0x18F42C`、`0x794F0`、`0x7952C`、`0x18C150`。
- 证据：临时数组逐项追加，旧参数入调用帧、新参数安装，返回恢复；
  [Q7 研究入口](research/ida-landmarks.md#q7)。
- 可信等级：确认。
- 实现与测试：Call/事件上下文保存参数，后续测试嵌套调用与返回值。
- 未决问题：本项确认不代表 Q7 的四种作用域全部解决。
- 核实日期：2026-11-14。

<a id="comp-0011"></a>
### COMP-0011：Q7 的自动销毁与局部不同，scope 3 的持久化已确认

- 语义：手册区分全局、自动销毁、局部；自动销毁变量可被进一步调用的例程看到，局部不可。
  自动销毁针对 Call/事件驱动的例程返回。scope 0/1/2 对应全局/自动销毁/局部较可信，不能把 1 和 2 等同。
- 范围：VarNew 类型与变量生命周期；scope 3 的持久化由 COMP-SAVE-02 补齐，可见性/遮蔽仍属 Q7。
- 出处：官方 `calccom.html`“変数作成 / 動作タイプ”；IDA `0x193074`、`0x17E28C`。
- 证据：类型 1/2 均在变量 `+0x28` 记录调用深度，2 另设 `+0x2C=1` 并走特殊查找；
  3 设 `+0x25=1`，同名已有项已带该标志时跳过初始化。
- 可信等级：手册所述可见性确认；0/1/2 数字映射较可信；3 的字段及 STATUSSAVEDATA 持久化确认。
- 实现与测试：Phase 2 前继续检查 `0x17E24C` 新建、`0x17E28C` 查找、`0x17E3F4` 返回清理。
- 未决问题：同名遮蔽、嵌套调用及清理边界由 P2-VM 继续验证。
- 核实日期：2026-11-14。

<a id="comp-0012"></a>
### COMP-0012：VFS 路径归一化是解码后的序数比较

- 语义：先按游戏编码解码名字，以 OrdinalIgnoreCase 比较；`/` 与 `\` 等价，忽略 `.` 段，
  解析内部 `..` 并拒绝越过根；散文件逐路径段遵循相同规则。
- 范围：播放器的 VF/散文件查找设计；不声称已复原原版所有文件系统边界。
- 出处：计划 §6.1；[归档文档 GameFileSystem](formats/archive.md#gamefilesystem)。
- 证据：样例引用 `名前.txt` 而归档为 `名前.TXT`；P1-A 合成测试覆盖归一化与大小写。
- 可信等级：确认播放器设计及该样例需求；其它原版边界未确认。
- 实现与测试：`src/LiveMaker.Core/Archive/`、`tests/LiveMaker.Tests/Archive/`；
  大小写折叠后散文件歧义报错，资源路径不跟随符号链接。
- 未决问题：这些边界处理属于播放器约定，不作为原版越界行为的证据。
- 核实日期：2026-11-14。

<a id="comp-0013"></a>
### COMP-0013：分层优先于图片扩展名回退，脚本标签与路径分离

- 语义：每层先请求原名，再在请求 `.gal` 且缺失时依 `.png/.jpg/.bmp` 回退，之后才去下一层；
  层序为语言覆盖 → 游戏散文件 → VF，所以上层 PNG 覆盖下层 GAL。
  `.lsc` 映射 `.lsb`，先识别 `mem:`/`save:` 前缀，再分离脚本的 `:标签`。
- 范围：播放器资源覆盖及引用解析；标签的执行由 VM 负责。
- 出处：计划 §6.1；[归档文档 GameFileSystem](formats/archive.md#gamefilesystem)。
- 证据：样例事件引用有 `.lsc:标签`；P1-A 测试验证层序及扩展名冲突。
- 可信等级：确认播放器设计；图片替代是本地化扩展，并非声称原版支持 PNG 覆盖。
- 实现与测试：GameFileSystem / GamePath；存档前缀只挂载独立播放器存档目录，普通资源写入被拒绝。
- 未决问题：原版 VF 存档内部内容留待 Phase 4；路径服务不会自行执行标签。
- 核实日期：2026-11-14。

<a id="comp-0014"></a>
### COMP-0014：VF 压缩方式、加密标志与 CRC 不等价

- 语义：方法 0/1/2/3 为 zlib/原字节/TScramble/TScramble 后 zlib，方法 3 先解密再解压。
  EncryptionFlag 是另一字段；CRC-32 在 flag=0 时覆盖存储数据，非 0 时覆盖解密解压后的数据。
  名字 RawNameBytes 是去目录 XOR 后、解码前的原字节。
- 范围：P1-A 已验证的 VF v100–103；样例 v102。
- 出处：pylivemaker `archive.py`、`scramble.py`，样例全量差分；
  [归档文档“条目编码与元数据”](formats/archive.md#条目编码与元数据)。
- 证据：样例 2,875 条目全部为加密方法，却有 flag=0 的 2,873 项及 flag=1 的 2 项；全部 CRC 通过。
- 可信等级：确认已测语料；格式解释由独立参考与数据交叉支持。
- 实现与测试：Archive 读取器、TScramble、CRC 测试；原始流保留回写，重新 zlib 压缩不承诺逐字节相同。
- 未决问题：大于当前有效逻辑偏移范围的布局见下一条。
- 核实日期：2026-11-14。

<a id="comp-0015"></a>
### COMP-0015：VF 来源改变偏移基准，分卷真实样本仍缺

- 语义：EXE 尾 `<u32 archiveOffset>lv` 定位 VF，条目偏移相对 VF 起点；独立 DAT 的目录在 0、
  偏移包含目录大小；EXT 为独立目录，同名 DAT 从数据偏移 0 起，后续 `.001/.002…` 分卷默认 1 GiB。
- 范围：EXE、DAT 已有真实样本；EXT/分卷按参考实现和可注入小卷夹具验证。
- 出处：pylivemaker `LMArchive`；[归档文档“来源与分卷”](formats/archive.md#来源与分卷)、
  “目录布局”。
- 证据：样例 VF 起点 1,977,856；官方 `mes-control/runimage/save.dat` 为无尾部的 VF v102，
  含 GAMESAVEDATA0/STATUSSAVEDATA，两条目原流重建逐字节相同；32/128 字节分卷夹具覆盖跨卷。
- 可信等级：真实来源与存档外层确认；真实分卷兼容性较可信。
- 实现与测试：Archive 来源解析与小分卷测试；当前只支持 `0…UInt32.MaxValue` 有效逻辑偏移。
- 未决问题：高字段保留符号信息，不能当普通 u64 高位；需真实大归档与分卷验证。
  原版 GameSave 内容尚未由 VF 外层往返证明。
- 核实日期：2026-11-14。

<a id="comp-0016"></a>
### COMP-0016：显式游戏编码与文本资源编码分开

- 语义：二进制内字符串严格按明确选择的游戏编码解码，默认 CP932，不逐字符串探测 UTF-8；
  TXT/TSV 有 BOM 用 BOM，否则用游戏编码；XML 按 BOM/声明读取，未声明按 XML 的 UTF-8 默认值。
- 范围：播放器编码策略；非法输入/不可编码写入报错；语言覆盖文本可用带 BOM 的 UTF-8。
- 出处：计划 §6.2；[编码文档 LmEncoding](formats/encoding.md#lmencoding)。
- 证据：`C2 A9` 同时是合法 UTF-8，但无 BOM 的 CP932 文本应解为半角 `ﾂｩ`；P1-A 测试覆盖此歧义。
- 可信等级：确认播放器设计；不将扩展资源编码策略归为原版格式事实。
- 实现与测试：`src/LiveMaker.Core/Text/LmEncoding.cs`、`tests/LiveMaker.Tests/Text/`。
- 未决问题：未修改的 LSB 字符串须由格式层保留原字节，避免 CP932 重复映射导致回写变化；Q12 的扩展格式已由 D-P3-01 定义，见 [`lsb-extended.md`](formats/lsb-extended.md)。
- 核实日期：2026-11-14。

<a id="comp-0017"></a>
### COMP-0017：Length/Copy/Delete/Insert/Pos 的单位是字节

- 语义：Length 计字节；Copy/Delete/Insert 的位置从 1 起、按字节；Pos 返回从 1 起的字节位置。
  JLength/JCopy/JDelete/JInsert/JPos 使用字符单位；FixStr 去掉末尾残留的双字节首字节。
  Delete/Insert 修改传入变量，函数库不能只计算新值而漏回写。
- 范围：原版 CP932 字符串，完整字符与手册明确的截断例。
- 出处：官方 `ref/livenyan/docs/livenovel/calc.html` 对应函数表；
  [编码文档“官方手册的字节规则”](formats/encoding.md#官方手册的字节规则)。
- 证据：`Length("あ")==2`；`Copy("あいうえお",3,2)=="い"`；
  **`Pos("うえ","あいうえお")==5`**，而 JPos 为 3；`FixStr(Copy("あい",1,3))=="あ"`。
  Pos 的示例足以确认单位，无需继续标注“暂按字节”。
- 可信等级：确认。
- 实现与测试：LegacyByteView 与 Text 测试覆盖手册例子，Phase 2 求值器负责 Delete/Insert 的变量回写。
- 未决问题：非法下标、任意尾字节匹配等不由这些例子证明，见下一条。
- 核实日期：2026-11-14。

<a id="comp-0018"></a>
### COMP-0018：Unicode 字符与字节残片是播放器扩展约定

- 语义：LegacyByteView 能编码的字符使用实际字节宽度，不能编码的 Unicode scalar 保留并计 2 字节；
  J* 按 scalar 计数，代理对不拆分。截断首/尾残片分别为 U+FDD0/U+FDD1，各计 1 字节；
  FixStr 仅删末尾首部残片。Pos 做完整字符序数搜索后换算前缀字节位置。
- 范围：播放器 Unicode 兼容模型，不模拟任意 CP932 原始字节数组。
- 出处：计划 §6.2；[编码文档“Unicode 内部字符串的映射”](formats/encoding.md#unicode-内部字符串的映射)。
- 证据：P1-A 测试覆盖半角片假名、CP932 私用区、不可编码汉字/补充平面字符及首尾残片。
- 可信等级：确认当前播放器设计；原版未定义 Unicode 扩展情形，越界约定未逐项原版对照。
- 实现与测试：LegacyByteView、Text 测试；不把残片用于未改字符串的序列化，也不自动拼回原字符。
- 未决问题：任意 DBCS 尾字节匹配、越界 Copy/Delete/Insert、空搜索串等宿主约定仍需区分原版与扩展。
- 核实日期：2026-11-14。

### COMP-ACC-01：声音结束自动销毁与无头淡出

- 语义：声音非循环且 `PR_AUTOSCRAP=TRUE` 时播放结束即销毁，不派发 `PR_ONPLAYEND`；非自动销毁声音才保留对象并发完成通知。重复播放不产生完成通知。
- 出处：官方手册 `ref/livenyan/docs/livenovel/media.html` 声音属性/完成事件（原文行746–752、828–834）；mes-control 的 `メッセージボックス/イベント.lsc` PLAYSND/WAITPLAY 明确等待 `Exists(sound)` 变假。
- 证据：未修复时官方路线在玩具屋的声音等待永久停留，而预算告警仍为0；补自动销毁后可继续。`TraceAcceptanceTests` 覆盖自动/非自动/循环三种组合。
- 可信等级：自动销毁和通知互斥为手册确认。无头淡出以可播放虚拟毫秒累减、暂停时冻结，跨大帧只推进到淡出终点；这是与混音宿主一致的确定性时间线模型，不声称音量曲线已原版逐样本对照。
- 无头 `FadeOut` 现在处理不存在的音轨为成功空操作，已存在音轨继续推进到终点再停止；MovieStop 原有组件删除/等待仍负责对象寿命。
- 核实日期：2026-11-14。

## 研究状态索引

| 问题 | 影响 | 当前状态 |
| --- | --- | --- |
| Q1 | TpWord / ONNOTIFY | 核心已解决，COMP-0001–0006；动态状态组合继续验证 |
| Q2 | 存档 / Cabinet | 核心设计已解决，COMP-SAVE-01–04；真实 v200、PushVar 与动态恢复边界待验证 |
| Q3 | LMT 格式与组件动作 | 已解决，COMP-CM-01–04；[时间轴设计](design/cinema.md)，程序化效果与后端像素边界单列 |
| Q4 | 后端输入 | [Win32 桥接方案](decisions.md#q4)已定，候选延后刷新等边界保留 |
| Q5 | TTC face | [内存拆分方案](decisions.md#q5)已迁入 Media，五个 face/本地化名称测试通过 |
| Q6 | 事件脚本 / 名字表换行 | 已解决，COMP-Q6-01–02：41/42 分支差异；TSV 导入反转义 |
| Q7 | Call / 作用域 | COMP-VM-01 补齐 0–3、同名复用/遮蔽、普通返回；scope 3 的持久化已确认（COMP-SAVE-02）；非常规栈重排仍待验证 |
| Q11 | 音色库 | 默认 SF2 优先、自动发现、系统 gm.dls、静音；默认不分发，用户 SF2 可选打包，见 [D011](decisions.md#q11) |
| Q13 | 表达式字符串 | 已解决，COMP-0007–0009；Q6 的名字表换行见 COMP-Q6-02 |

### COMP-P3-01：富文本表项计数与翻译后的重算

- 语义：Decorator、Condition、Link 的 Count 作为引用该表项的 glyph 数，在编辑正文后重新统计；恒等回填保持原表项和原始字节。
- 范围：播放器的翻译写回策略；旧版 LinkName 字符串原样继承，新版 Link 表计数按 ID 更新。
- 出处：`ref/pylivemaker/src/livemaker/lsb/novel.py` 的 TDecorate/TWdCondition/TWdLink 注释及 `replace_body`（854–909 行）。
- 证据：参考实现按具有相应字段的 glyph 累加计数；本项目合成测试验证修改字符数、局部 Ruby 副本与链接继承。
- 可信等级：较可信的格式解释；播放器重算约定确认，没有据此声称原版播放依赖计数的全部行为已核实。
- 实现与测试：`Localization/PageTextCodec.cs`、`PageTranslationTests`；样例恒等导入后所有 261 脚本逐字节相同。
- 未决问题：参考实现对旧版非空 LinkName 的处理有限；本播放器按 glyph 保留该字符串，原版运行时具体使用方式仍可后续验证。
- 核实日期：2026-11-14。

## P2-M 媒体语义补记（2026-11-14）

### COMP-MEDIA-01：声音时长、音量与循环位置

- 语义：`PR_COUNT` 以 100 ns 为单位；`PR_INDEX` 为媒体位置；`PR_REPEATPOS` 只对 OGG/WAV 有效。
  PR_VOLUME 为 0–1000，PR_PAN 为 -10000–10000；PR_DELAY 和媒体停止淡出为毫秒。
- 出处：官方 CP932 手册 `media.html`“サウンド再生 / メディア停止”；`script.html` SOUND 的
  REPEATPOS 参数则明确为毫秒，不能直接和组件属性混用。
- 可信等级：确认上述手册定义。AudioMixer 使用 TimeSpan 和 0–1 音量，换算在后续宿主适配器。
- 实现与测试：`Media/Audio`；样本精度、暂停、淡变、重采样和循环测试。

### COMP-MEDIA-02：MIDI CC111 和 OGG 标签没有足够原版规则证据

- 证据：样例 43/46 个 MIDI 含 CC111，共 46 条；两个文件有多点且时间不同。
  唯一含循环标签的 OGG 是 DS-ba12o，LOOPLENGTH 超出该文件 PCM 时间线。
- 出处：P2-M 独立 SMF tempo-map 与 NVorbis tags 全量普查；72 页本地手册未发现 CC111 定义，未使用 IDA。
- 可信等级：标记和标签的数据分布确认；“首次 CC111→结尾”的原版兼容性是推测。
- 实现：P4-FX已按COMP-FX-04将默认改为FirstEvent；FirstCc111/LastCc111/WholeFile为显式扩展。OGG默认采用宿主明确repeat position，
  可选标签扩展严格验证帧区间。MIDI 循环采用离线 PCM 段，不宣称复现原生控制器/尾音累积。
- 未决：原版多点选择、控制器恢复和 OGG 标签单位/是否读取，需后续原版实验或 IDA。
  详见 [音频设计](design/audio.md)。

### COMP-MEDIA-03：Alpha 范围与基础 Flip 含义

- 语义：0–254 alpha、255 不透明、256–511 加算；WHITE 表→白→裏，BLACK 表→黑→裏，
  FLASH 白→裏，FADE 裏淡入。出处为官方 `graphic.html`，可信等级确认。
- 实现：加算强度 `(value-256)/255`、线性淡变、WHITE/BLACK 各半时长；这些数值曲线是播放器策略，
  原版整数映射/舍入未确认。FADE 的起始位移参数尚未接入。
- 验证：隐藏窗口像素断言覆盖范围代表值、五种转场中点/终点、黑边和 alpha 保持。

### COMP-MEDIA-04：文字换行、禁则与揭示单位的边界

- 出处：本地手册没有查到禁则字表；TpWord 格式模型保留 DIV、Indent、Ruby、图片边距、链接和速度。
- 实现：字符级自动换行、Unicode text element 揭示单位；可选禁则为闭标点悬挂/开标点移行。
  Ruby 不可拆组，随首字揭示；Page/Clear 的状态效果由 VM 拆页后适配。
- 可信等级：确认播放器模型；禁则、Ruby 组揭示和扩展 Unicode 行为不作为原版语义结论。
- 未决：TextDecorator.Unknown2..11 仍不擅自命名；集成层需有证据后映射。
  详见 [文字设计](design/text-rendering.md)。

## P2-VM 语义补记（2026-11-14）

### COMP-VM-01：Q7 四种作用域、同名声明和返回清理

- 语义：0 全局；1 自动销毁且被调用者可见；2 仅当前调用深度的局部；3 状态变量。
  非局部声明只查非局部，局部声明只查当前深度局部。读取优先当前深度局部，再取非局部。
  已有非局部项会复用，初值重新执行而销毁归属不变；已有状态项不再执行初值（即使新指令 Scope 不是 3）。
  普通返回只删除 OwnerDepth 等于返回深度的项；根层没有“返回调用者”清理。
- 出处：官方 `calccom.html` 动作类型、`var.html` 同名变量注意；IDA `0x193074`、
  `0x17E28C`、`0x187B3C`、`0x17E3F4`、`0x18C150`。状态标志 `+0x25` 还出现在
  LPB 状态变量初始化 `0x18D741`、排除普通存档变量的 `0x17E49B` 和 STATUSSAVEDATA 加载链。
- 证据：局部标志 `+0x2C` 与当前集合深度 `+0x41C` 比较；清理精确比较项 `+0x28`。
  Scope 3 的 `+0x25` 与 LPB/状态存档共用。见追加 IDA 地图。
- 可信等级：目标运行时的字段操作与普通查找/返回确认；Scope 3 对应“状态”较可信，完整状态存档属 Q2。
- 实现与测试：VariableStore、ExecutionTests、VariableStoreTests。
- 未决：DeleteStack、事件内 PCReset 的异常嵌套、递归事件/读档组合没有动态对照。当前删除帧时重排
  剩余 OwnerDepth，以保持局部可见性；此边界是播放器策略。

### COMP-VM-02：表达式运算的左类型比较与转换

- 语义：比较由左操作数的 string/float/bool/int 类型决定右侧转换，`"02"==2` 为假而 `2=="02"` 为真。
  字符串按序数比较；`++` 始终连接；整数除法向零截断、余数跟随被除数符号。
  位运算返回整数，右移采用 x86 无符号 SHR；算术临时项在任一数值操作数为浮点时使用浮点。
- 出处：官方 `calc.html` 数值/字符串混用与运算符；IDA `0x17AFB4` 临时类型选择、
  `0x17B46C` 各运算分支；`0x175438→0x12AFC` 用控制字 `0x1F32` 截断；
  `0x176B5C` 对字符串精确匹配 TRUE/FALSE，否则整数转换，`"1.5"` 不是 true。
- 可信等级：目标汇编的选择/转换确认；Unicode 排序和 double 代替 Extended80 为播放器约定。
- 实现与测试：ExpressionParser/Evaluator/LmValue；独立编译操作、负数除余、字符串/数值非对称比较测试。
- 未决：80 位极端精度、非有限数、全部文本运算优先级边界未与原编辑器逐项对照。

### COMP-VM-03：运行时属性常量与格式属性枚举差一

- 语义：创建指令的 mask bit 0 对应格式 `PR_NAME=1`；Calc/GetProp/SetProp 中的整数常量
  `PR_NAME=0`、`PR_TEXT=50`、`PR_TEXTPAUSED=81`。两套编号不能直接强转。
  `LT_*` 表按 0–27 编号，Sound=17、Cinema=4、Images=8、Mes=13、Cabinet=27。
- 出处：官方模板 `イベント.lsc` 与对应样例编译指令交叉；IDA 名表 `0x1BB4F8`、
  组件类型名表 `0x1BAEC4`，`TLiveSound_GetComponentType_17` (`0x13524C`) 返回 17。
- 可信等级：确认目标运行时和样例使用的编号映射。
- 实现与测试：PropertyDefaults、ExpressionConstants、SceneObjectKind；菜单和属性往返测试。

### COMP-VM-04：流程控制、Wait 和通知调度

- 语义：Jump/Call 的数值标签、While 的 Start/End 是指令索引，不能以行号替代；
  样例 While.End 的 `0xFFFFFFFF` 表示越过末尾。If/Elseif/Else 依缩进跳过分支。
  Wait 条件真时等待，Time=0 无限，StopEvent 禁止等待期间派发。
- 出处：官方 `sequence.html`；样例 `終了待ち.lsb` 的循环和 `音量再設定.lsb` 末尾循环；
  IDA `0x18C5CC` 调度、`0x18C34C` 上下文、`0x171678` 查找未活动队列项。
- 可信等级：手册 Wait/条件语义和样例索引确认；精确帧调度为推测。
- 播放器策略：根 `NotUpdate=0` 让出；事件连续执行到等待/返回；Wait 可被后续事件嵌套打断。
  Timer 快进不补发每个跳过周期；普通同源同种事件去重，文本通知载荷不去重。
- 实现与测试：ExecutionTests 的 A、B(END)、C / Wait 合成时序，StopEvent 两种分支、虚拟 Timer。
- 未决：原版渐显、嵌套等待、事件禁止和历史模式的精确逐帧交错；本任务未运行原游戏。

### COMP-VM-05：文本状态、菜单参数和最小回退

- 语义：ONPLAYSTART 的未读参数为 `"0"`；ONPLAYING 参数为本轮显示字符（图片为 `*`）；
  Page/完成触发 ONPLAYEND，PR_INDEX 为页号，PR_COUNT 为页数，PR_TEXT 是已显示正文。
  PR_TEXTDELAY=256 等速，0 无等待。菜单 ONSELECT 参数依次是选项文字/名字、零基索引。
- 出处：官方 `text.html` 消息框属性/事件、`interface.html` 菜单；样例
  `ノベルシステム/選択メニュー/選択.lsb` 从 ParamStr[0]/[1] 分别写选择值/编号。
- 可信等级：上述手册规则确认；自动点击、没有 ONNOTIFY 的 PAUSE 回退是播放器扩展。
- 实现与测试：TextPlayback、HostAndSceneTests；页段与虚拟字速测试。
- 未决：自动装满框分页、Ruby/图片宽度、已读记录、FormatHist 的像素历史、CallHist、Q6 名字表换行。
  P4-SAVEINT 已保存已求值的历史文本/来源与已读页；FormatHist/CallHist 的完整呈现仍未实现。

### COMP-VM-06：首批函数的引用参数和 TSV

- 语义：Delete/Insert 修改目标；SetArray/FillMem/CopyMem/CopyArray、StringToArray 等修改传入变量。
  AddArray 追加整个源数组；CopyMem 要求同类型同大小；空数组的标量赋值恢复第一元素。
  TSV 首行为 `名称 [int|float|bool|char] [长度]`；省略类型为 char 80，长度按传统字节计算。
  DBCreateTable 创建并激活，DBDirectGetStr 支持数组条件、大小写/部分匹配及缺失默认值。
- 出处：官方 `calc.html` 各函数；样例名前表与初始化脚本。数组下标秩/范围检查另有
  IDA `0x17DE18`；样例 ListCompo 空结果之后直接 `s=""` 验证标量恢复的需求。
- 可信等级：手册定义确认；空数组恢复为样例需求支持的较可信行为；超限数组上限为播放器约定。
- 实现与测试：FunctionLibrary、MemoryDatabase、EvaluationTests、MemoryDatabaseTests。
- 未决：未使用的 DB 修改/排序函数仍走 unimpl:func；没有实现未经证实的 .ddb 格式。

### COMP-VM-07：Chr 生成表达式时必须保留不完整编码字节

- 语义：Chr 接收单字节值；模板以 `#` 分隔的整数序列拼出 CP932 表达式，再交给 Calc。
  单独 Chr(149) 尚不能解码成 Unicode，连接 Chr(92) 后为 `表`；Chr(131) 加 Chr(92) 为 `ソ`。
  完成拼接后再按 Q13 词法规则处理，不把 DBCS 尾字节当反斜杠。
- 出处：手册 `calc.html` Chr/Ord；样例 `ノベルシステム/■関数.lsb` 指令 66–80，
  第 75 行为 `@Result ++ Chr(__ss[__i])`，第 76 行再 Calc。
- 可信等级：样例静态代码与运行需求确认；低代理码元暂存方案是播放器实现约定。
- 实现与测试：LegacyChrCodec、ChrByteAssemblyProducesCp932TextBeforeCalcLexing。
- 未决：任意非法字节串与切片函数混合不等于通用 ANSI 字节数组模拟；未完成的临时标记不能输出为文件文本。

### COMP-VM-08：LPB 尾部是目录/盘号表

- 语义：SystemSettings 后为 u32 count，再重复 length-prefixed string 和 u32 disk。
- 出处：IDA `0x18CAB4` 末尾 `0x18CD67` 调 `TFolderDiskList` 的读取槽，
  `0x7989C` 按上述布局读，`0x797C4` 对称写；类名 `0x73860`。
- 证据：样例 112 项，恰好消费 3949 字节到 4623；官方 11 项，消费 394 字节到 989。
  可辨识内容均为资源目录，样本盘号为 0。
- 可信等级：布局和完整消费确认；跨盘定位细节未验证。
- 实现与测试：新增 `LpbFolderTable.ReadFolders`，保留原有 UnparsedTail API/字节；资源门控测试。

### COMP-VM-09：声音属性单位的冲突证据

- 手册 `media.html` 声音 PR_COUNT 写 **100 纳秒**（COMP-MEDIA-01），但样例
  `メッセージボックス/イベント.lsb` 第 15–18 行直接将 COUNT−INDEX 加到毫秒 Timer。
- IDA：`0x135204/0x135218` 将 INDEX 直接转发到媒体对象 position/seek；`0x134F2C`
  将 COUNT 直接转发到 length。软件 OGG/WAV 路径 `0x19CF04` 明确返回
  `round(bytePosition / bytesPerSecond * 1000)`。DLL 路径 `0x19C96C/0x19C97C` 仍转发函数指针。
- 可信等级：软件路径位置为毫秒确认；本样例统一采用毫秒较可信。所有后端 COUNT 和 MIDI 的最终单位
  尚未逐一追到底，不能简单宣布手册全文错误。
- 播放器决定：IAudioHost/当前 Sound 属性使用毫秒，保证脚本等待语义；音量 0–1000、平衡
  -10000–10000 在接口边界变为 0–1/-1–1。静音头信息时间线不依赖声卡。
- 实现与测试：HeadlessAudioHost、AudioDuration，全部 46 MIDI/175 OGG 头通过；合成 tempo-map、
  CC111、暂停、循环和结束位置测试。CC111 多点规则继续沿用 COMP-MEDIA-02 的推测限制。
- 未决：集成 P2-M 的 TimeSpan 时应先统一单位；后续核实 live.dll 的导出和其它媒体后端。

### COMP-VM-10：表/裏、Cabinet 与媒体停止的运行时边界

- 语义：Flip 的 FL_OUT 移走指定前景，FL_STAY 留下指定前景，原裏移到表；父子跟随；
  Delete 删除切换后的裏。Cabinet 保存裏的指定/排除对象，柜内无更新/idle；加载回裏，空柜销毁。
  MediaPlay 从头播放；MovieStop 到期停止并销毁，时间为毫秒。
- 出处：官方 `graphic.html` Flip、`object.html` Cabinet、`media.html` MediaPlay/MediaStop。
- 可信等级：手册规则确认；FADE 线性进度、快进时钟补偿、无头无声等待是播放器实现。
- 实现与测试：SceneGraph、LmVm.Commands/Objects；P4-SAVEINT 已接入 Cabinet 持久化和冻结时钟，
  完整媒体/动画的原版动态对照仍未完成。

## P4-CM 时间轴语义补记（2026-11-14）

### COMP-CM-01：前驱、曲线、端点与时间单位

- 语义：前驱决定 start 和动画通道起值；段可见区间半开。有后继时插值 n=duration+1，否则 n=duration。整数线性分母 n-1、浮点线性分母 n；曲线 1/2 用正弦，整数增量最近偶数舍入。详细公式和 Duration=1 规则见设计文档。
- 出处：`1472D4`、`1482A8/1482F4/1483FC/148478`、`147608`、`1473C0/14749C` 的汇编。`147490` 是 π/2，不能采用 Hex-Rays 的错误 80 位常量。<=106 时间乘 2，内部 60 Hz。
- 字段正名：OpacityCurve 实为旋转曲线；公共 Parameter 是 priority；ExtraPosition 是拖影跨度/间隔。证据 `148468`、`1489D2`、`12525B`、`180312`、`149494..1494A8`、`1810F3..181111`。
- 可信等级：确认。实现：`CinemaInterpolation`、`CinemaTimeline`、相应单元测试；35 文件全时长逐帧验证。

### COMP-CM-02：Opacity 零默认与超范围加算

- 语义：在插值前分别把 0 端点换成 255；插值固定线性，负结果 v 转成 256-v。Alpha>255 走加算，强度 Alpha-256，不先夹到 255。官方按钮 600 即加算 344。
- 出处：`148A15..148A9B`、`14AD4C`、`123614`；白闪的真实数据与 CPU 像素断言。
- 可信等级：确认数值求值及后端路由；超范围强度在不同原生绘图后端中的像素舍入/饱和仍待原版对照。
- 实现：`CinemaBlend`；6 帧白闪 Alpha 为 `1,128,255,255,255,1`。CPU 合成器在测试项目，图片仅存 worktree `tmp/cinema/`。

### COMP-CM-03：Period、重复起点和音轨根对象

- 语义：Period 是图像周期缓存，加载资源后被 GAL 各帧延时之和覆盖，不重复属性包络。容器 Parameter 是重复起始帧。非循环保持最终帧；声音在 min(end,总长-1) 前活动，前驱链共享同一个声音对象。
- 出处：`1490D4`、`1481B8`、`147270`、`1361B4`、`171858`、`14CF00`、`14D100`，手册 graphic.html PR_REPEAT/声音音量。
- 可信等级：确认静态路径。事件区间 `(after,through]` 和与步长无关的无限重复时间轴是播放器接口约定；`CinemaPlayback.Advance` 另保留原版大步 `min(frame%D+S,D-1)` 后重设时钟的行为。
- 未决：声音设备 >3s 偏差纠正由确定性混音器替代；粒子内部动作的循环与普通组件不同，随粒子模拟实现。

### COMP-CM-04：Q3 动作是单宿主属性替换

- 语义：LMT 与 LCM 同构，动作写入同一个组件；并发段按文件顺序后写胜出，段间空隙与非循环终止保留最近写入。AnchorEnabled 时加 capturedHostXY-Anchor；否则使用轨绝对本地坐标；父级平移只合成一次，宿主 priority 保留。
- 属性覆盖：Image/Button/Box/Text/Tile 分别按手册忽略自身缩放、翻转、Alpha、中心、裁剪、宽高/颜色/字体等适用属性；不能再把宿主 Alpha 叠乘到动作输出。
- 出处：官方 `graphic.html`、`interface.html`、`text.html` PR_SOURCE；`1479AC`、`149318`、`14AD4C`、`14BF3C`、`171858`。
- 可信等级：确认。Q3 格式和普通组件动作已解决；`MotionSource.GetOwnedProperties` 给出精确宿主类别掩码。粒子/火焰、转场、拖影光栅化是明确的后续呈现项。
- 亮度差异：手册描述 -255 黑/255 白，本目标 TLiveImage 构造 `124F44` 默认 255，setter `125150` 夹到 0–255，`12500C` 只在 <255 时处理。时间轴不含亮度通道，输出 NativeBrightness=255 表示源默认；不可把这个数直接传给加性亮度着色器。
- 实现与边界：`Core/Cinema/`；宿主显式移动时更新 capturedHostXY；不要把上一帧动作造成的位置写回再次累计为基准。详见 [时间轴设计](design/cinema.md)。

## P6-LSC 源编译语义补记（2026-11-14）

### COMP-LSC-01：两种源码存储与预处理

- 语义：XML v200 的 Param 是启用属性表；Params/Targets 可用 U+0002/CRLF 分隔文本。
  LiveMakerB101–104 的指令逐行 hex 解码、XOR 0x77 后按 CP932 解码；N 是最大指令编号，需 N+1 行属性表。
  B104 最后一行属性表也做 XOR；图形指令的完整槽序列必须按表过滤，不能执行残留非启用属性。
- IFDEF/IFNDEF/ENDIF 在源文件中可带 Mute=1，该标志不取消预处理；LPR Const 空 Value 为未定义。
  Comment 和普通静音指令/控制块不进入运行序列。
- 出处：172 个官方文件、86 个对应样例 LSB、pylivemaker 版本头与指令结构参考。
- 可信等级：当前语料确认；未对其它源码版本作推断。
- 实现/测试：`LscReader`、`LscReaderTests`、`LscCorpusTests`；完整统计在 [`lsc.md`](formats/lsc.md)。

### COMP-LSC-02：源 While 展开与连接运算优先级

- 语义：While 的 Init/Calc/Loop 展开为 WhileInit/While/体/WhileLoop；两个补充指令的磁盘 NotUpdate=0，
  但有效调度标志由派生类固定为 true，见 COMP-SAVEFLOW-01，不能据此逐迭代让出。
  Continue 转到更新式，Break 转到循环后；源序号与编译后索引分别保留。
- `"エディット" ++ i - 3` 的原版 IR 先做 `i-3` 再连接；`++` 的优先级低于加减，不能与加减同级左结合。
- 出处：官方 `メッセージボックス/イベント.lsc` 源序号 759 附近两个 ObjName，与样例对应 LSB；
  59 对循环补充指令的调度位对照；官方 `sequence.html` 的循环语义。
- 可信等级：上述实例与整批对应 IR 确认；所有运算符的完整优先级表仍未穷举。
- 实现/测试：只小改 `ExpressionParser` 优先级；合成循环 Break/Continue、字符串/算术测试与样例全套回归。

### COMP-LSC-03：原生常量编码与现有 VM 分歧

- 语义：对应源/LSB 确认 `BACKSURFACE="\x01"`、FL_STAY=1、FL_OUT=0、WP_NONE=0、WP_FADE=1、
  WP_BLINDV=3、IM_NONE=0、IM_ALL=1、IM_RCLICK=4、IM_DONTCARE=3、VkmWheelDown=256、VkmWheelUp=257。
  IM_DONTCARE 是文字输入的 IME 模式常量，不是鼠标透过位。
- 出处：START、システムメニュー/選択時、メッセージボックス/アイドル時、文字列入力及组件字段的源/LSB 对照。
  合并 main `d33281b` 后，COMP-INT-03 的原生名字数组证据进一步确认 IM_CLICK=2、IM_LCLICK=3，读取器已修正。
- 可信等级：上列实际命中值及 P2-INT 的枚举表确认；不再采用位掩码推定。
- P4-CMINT / P4-SAVEINT 已统一 ExpressionConstants 与 SceneGraph：`BACKSURFACE="\x01"`，表画面为空串；不再把 `"\x01"` 归为表画面。
  `"\x02"` 仅保留为旧播放器内部的后台别名，不是原生常量。
  `SurfaceTests` 覆盖原生字面值建于裏、子组件跟随、FL_STAY / FL_OUT 与切换后删除。Flip 的搬移规则依据
  官方 `graphic.html`：原裏移到表，FL_OUT 移走指定表对象，FL_STAY 保留指定表对象，其余移到裏。

### COMP-LSC-04：原生文本宏与样式证据界限

- 语义：`{CGNEW …}` 等是 `[Tag]` 模板宏，不是同名引擎事件；%N 实参替换后再编译原生标签。
  `<EVENT VALUE="…\n…" END>` 生成 CRLF 参数串和 EndBatch；`<CLEAR>` 为翻页，正文物理换行不直接产生 BR。
- 出处：官方 `text.html`、两个 live.lpr 的宏定义、52 个 TextIns；首场景额外执行测试到达第一文本页。
- 可信等级：宏、事件、换行/翻页和速度的语料行为较高；默认装饰记录、颜色/字体名/Ruby 的字段由样例佐证。
- 合并补记：main `d33281b` 的 COMP-INT-02 已确认字号/字体样式/边框/阴影槽位，LNS 编译改用该映射；
  Unknown6 是 AA，不是 NOBR。原先未覆盖的 NOBR 标签明确拒绝，避免生成错误语义。
- 未决：`%常量名%` 宏扩展、完整条件/链接排版和样式的原版逐像素等价不在本批文本的覆盖内。
  详细限制见 [`lns.md`](formats/lns.md)。

## P4-SAVE：Q2 与 Q6（2026-11-14）

### COMP-SAVE-01：原生 slot 是组件/执行状态快照

- 语义：GameSave 的 slot 保存两个 base、递归对象树、非可视对象、事件队列、命名历史组、
  当前脚本/PC/暂停状态、调用帧/参数/sender/返回值、非持久变量和普通 DB；不只是脚本位置与 globals。
- 出处：官方 `file.html`；IDA `0x18DD5C/0x18E000`；真实 mes-control 的 v138 slot 全结构解析。
- 证据：样本解压 18,281 字节全部消费并按模型重建相同字节，包含 73 个变量、Cabinet 和暂停 TextIns。
- 可信等级：确认格式与恢复主链；不代表全部音频/动画时序已做原版动态对照。
- 实现与测试：`Formats/SaveDat/`、`SaveDatTests`；[格式](formats/savedat.md)、[研究](research/save-and-cabinet.md)。
- 未决：真实 v200、非空 PushVar 栈加载的不对称路径、glyph 状态与重建布局的集成。

### COMP-SAVE-02：scope 3 与已读状态独立于 slot 回滚

- 语义：scope 3 的 `Persistent` 位为变量项 `+0x25`；写入 STATUSSAVEDATA，GameLoad 不回滚。
  Status 同时有已读记录和持久 DB 表；不是只含全局音量选项。
- 出处：官方 `calc.html` 持久变量说明；`0x193074`、`0x17E898`、`0x17E430/0x17E65C`、
  `0x18DB04`、`0x18D9F0`；样本 18 个持久变量和五组已读索引。
- 证据：GameSave 筛 `+0x25==0`，Status 反向筛选；启动加载、正常退出和 GameSave 提交时保存 Status。
- 可信等级：确认。变量值包含维度、数组、引用及 10 字节 Extended；不能用 livenyan 的 8 字节 float 替代。
- 实现：通用变量记录保留各 flag 和 CallDepth；实际作用域调度仍由 VM 接入。

### COMP-SAVE-03：Cabinet 是随快照持久化的内存容器

- 语义：SaveCabinet 把后台选中的组件移到同名柜，不复制对象；柜内不绘制/更新/idle。
  LoadCabinet 移回后台，空柜销毁；GameSave 将 type 27 柜及孩子保存到同一个 slot。
- 出处：官方 `object.html`；IDA `0x19358C/0x19375C`、对象工厂 `0x1708F8`；真实 slot 的 Cabinet 树。
- 可信等级：确认。
- 集成：原生重建对象后执行 AfterLoadScript；样例回调再 LoadCabinet、重设音量、清理菜单。
  脚本和引擎各承担恢复流程中的一部分，不能把后者省略。

### COMP-SAVE-04：存档资源键、caption、编号与文件位置

- 语义：编号无 0–29 限制（执行请求非负 i32）；caption 是脚本给出的首字符串。
  截图由脚本显式写入独立条目，**VF 键保留 `save:` 前缀**；`mem:` 资源不随 slot 自动保存。
- 出处：官方 `file.html` / `calc.html`；样例“セーブ.lsb”源行 41–54；
  IDA `0x18E514`、`0x185F50..0x1860C0`、`0x18D5BB..0x18D648`。
- 路径：`0x18E6E8/0xCEF84/0xCEE28` 确认 EXE 目录与不可写时 LocalAppData/清理后的项目标题/save.dat 回退；
  有启动参数时使用第一参数目录。播放器仍显式写到自己的目录。
- 可信等级：确认所述静态路径和键；所有 Windows 安装/权限组合未动态测试。

### COMP-Q6-01：样例事件脚本是较早版本的模板逻辑

- 语义：样例有 41 个事件分支；官方有 42 个，仅官方增加 REPLAYSND，样例无新增分支。
  NAMELABEL 已存在时样例只改 Source，官方还改 Left/Top；CREATECG/CHANGECG 的较新翻转、
  alpha、Cinema 属性更新等部分在样例缺失。
- 出处：`dump-lsb --show-text` 的样例 `ノベルシステム\メッセージボックス\イベント.lsb`，
  官方同路径 `.lsc`；[差异列表](research/save-and-cabinet.md#6-q6-补充事件脚本差异及名字表换行)。
- 可信等级：确认所列分支和参数差异；未声称所有其余表达式完全相同。
- 实现：继续派发给游戏自带脚本；WhileInit/WhileLoop 是编译展开，不能当成新增功能。

### COMP-Q6-02：名字表字面的反斜杠 n 在 TSV 导入时转换

- 语义：DBLoadTsvFile 逐数据行先将 `\n` 变 CRLF，再按 TAB 分列存 DB；同时识别 `\\` 和 `\"`，
  其它反斜杠组合原样保留，跳过 DBCS 尾字节。DBDirectGetStr 和 HistChar 不再解一次转义。
- 出处：官方 `option3.html`；IDA builtin 107 `0x1848BE/0x18497D` →
  `0x10B360` → `0x793B8` → `0x78FF4`；HistChar 展开 `0x15AB8C` 将 CR 变换行节点。
- 证据：样例“履歴呼出.lsb”只有 CallHist 路径，没有 StringReplace；NAMELABEL 处理图片。
- 可信等级：确认静态完整链。
- 集成建议：在 TSV 导入边界实现逻辑字符反转义，与 Q13 的表达式 lexer 共用规则但区分调用场合；
  不对全部字符串、已编译 LSB 操作数或每次 DB 取值统一反转义。
  P4-SAVEINT 已实现这一导入边界；表头不转义，数据行只转义一次，名字表/历史换行测试通过。

### COMP-SAVEINT-01：当前 VM 往返与原版互通的区别

- 语义依据：沿用 COMP-SAVE-01–04 的状态边界。GameLoad 不回滚当前持久变量、持久 DB 和已读；
  AfterLoadScript 先 Call，再回到已保存的下一条指令。符号回调先解析为脚本与指令索引。
- 播放器实现：原生条目 + hash 绑定补充条目；保存全部现有属性、文本进度/求值结果、队列/帧、
  菜单项、历史和相对时钟。Cabinet 中对象不接收自动输入，冻结媒体停止期限，空柜自动销毁。
- 可信等级：Status/回调/Cabinet 边界来自既有手册与 IDA；补充条目和剩余时钟重定位为播放器设计。
- 实测：合成与样例新 VM 往返通过；官方 v138 的 Status/caption 可导入，slot 0 在
  `00000001.lsb PC=7` 的原生 GlyphState 恢复处明确拒绝。不能宣称写出槽位可由原版正确继续。
- 未决：原生字形树、全部组件属性、Frame 标志和事件种类，以及现阶段未实现组件的专用状态。
  详见 [`save.md`](design/save.md)。

### COMP-SAVEINT-02：原生 Control 的基础字段对齐

- 对齐：共同头 `+10` 对应 priority、`+0C` 对应 tag；Control `+18/+1C` 为 left/top，
  `+20/+24` 为 width/height，`+28/+2C` 为 offsetX/offsetY，`+30` 为 visible。
- 出处：官方存档中消息框 `(20,29,418,105)`、土台、背景等与官方组件定义交叉；
  IDA `16C1A4` 的纵向合成使用 `+1C`、`+2C`；`16C99C/16C9D0/16C740` 为对应直接 getter。
- 可信等级：布局/偏移确认，语义对齐较可信；其它 `Native_*` 不按偏移猜 PR ID。
  这些 Control 字段不应用到非可视 Sound/Timer 的同偏移字段。

## P2-INT 集成语义补记（2026-11-14）

### COMP-INT-01：样例声音属性最终为毫秒，100 ns 是部分后端内部表示

- 结论：本次目标运行时的 Sound `PR_COUNT`、`PR_INDEX` 和 OGG/WAV 的 `PR_REPEATPOS`
  对脚本均为**毫秒**。`PR_DELAY`、MovieStop 时间也为毫秒；PR_VOLUME=0…1000、
  PR_BALANCE=-10000…10000。手册的 COUNT=100 ns 记录保留为版本/文档冲突，不能应用于此目标。
- EXE（ImageBase=0x10000）：`134F2C` COUNT 转媒体 VMT+40；`135204/135218` INDEX
  转 VMT+32/+36，无额外换算。软件 OGG/WAV `19CF04` 是字节位置/字节率×1000，
  `19CF80` seek 是毫秒×字节率/1000；COUNT `19CEC4→19CC00` 转 liveOggStrGetLen。
- MIDI：`19E25C` 从 TMidiPlayer+0x22C 取长度；`D5DA4` 把 tick 差乘
  `tempo_microseconds / division / 1000`，累计写事件+8 和该长度字段。
  `19E398→D8C98` 取播放位置+0x24C，`D8CF4` 设置该值；seek `19E3C4→D8290`
  使用相同事件毫秒时间线，并用 timeGetTime 重设起算点。
- live.dll（本地副本 `wt/p2-int/tmp/ida-audio/live.dll`，ImageBase=0x10000000）：
  `10002940→100044C0` length 和 `10002950→10004570` position 均为毫秒。
  短音频分支明确 `bytes/(bytesPerSecond*0.001)`；长音频分支使用 +456 的“流位置单位/毫秒”，
  `10003350` 由三秒缓冲大小除 3000 建立比例。`10004680` seek 用逆换算。
- `100029B0/100029C0` RepeatPos 原样读写 +44，`10003CF0` 的循环路径将它乘同一 +456
  比例再 seek，故其单位也是毫秒。`10002BF0→100054B0` 软件流长度来自 `100051A0`，
  同样按三秒缓冲的比例计算毫秒。
- WMP：`10002610 liveWmpGetLen` 明确将内部 64 位长度除 **10000**；
  `10002630→1000A330` 位置也将内部时间除 10000，再加缓冲字节数×1000/字节率。
  这解释了 100 ns 内部单位与脚本毫秒的区别；未据此断言所有历史 LiveMaker 版本相同。
- 可信等级：目标程序的单位与换算**确认**；MIDI CC111 多点选择、循环控制器状态仍沿用
  COMP-MEDIA-02 的未决状态。本轮只静态分析，没有执行原游戏或加载原生 DLL。
- 实现：`Media/Audio/MixerAudioHost.cs`，TimeSpan 与毫秒互转、回调/虚拟消耗模式；
  `MediaHostTests.MixerHostUsesMillisecondsForSeekPauseRepeatAndFade`。

### COMP-INT-02：Decorator 字段与继承值

- 磁盘 `Unknown2/3/4/5/6/7/8/10/11` 分别对应 TDecorate 的
  `+8/+12/+20/+24/+32/+40/+28/+44/+16`；`Ruby` 在 +36。
- 出处：`1529C0` 顺序读取各字段；`1579CC` FONT markup 分支 `157C89…157E16`
  明确读取 SIZE、COLOR、BCOLOR、SCOLOR、NAME、BORDER、SHADOW。
  `157B89…157C67` 经 TWdChar VMT 将它们交给 setter；VMT `151288`，
  setter `154824` 字号、`1548CC` 色、`154910` 边色、`154950` 影色、`1547D4` 字体名、
  `1549A4` 描边、`1549F8` 阴影，与读取偏移闭环。
- 映射：Unknown2 文字色、3 描边色、4 字号、5 字体样式位、6 AA 标志、7 描边宽度、
  8 字体名、10 阴影位移、11 阴影色。样式位 1/2/4/8 对应 Delphi 粗/斜/下划/删除线。
- 样例普通 Decorator 的字号为 0、字体空、各颜色/宽度/阴影为 0xFFFFFFFF，采用组件值；
  `15498C` 对负描边值明确回退至 TTpWord 默认值。手册 FONT 未指定字段沿用组件。
- 可信等级：上述字段对应关系**确认**；Ruby 的精确组宽/揭示曲线、非 AA 字体栅格效果未完成
  原版逐像素对照。本播放器始终使用现代抗锯齿字体，阴影按正向 X/Y 相同位移实现。
- 实现：`VmTextMeasurer`；格式层继续保留 Unknown 名称和原始字节，避免影响翻译交换协议。

### COMP-INT-03：几何、父子 alpha 与鼠标忽略枚举

- 官方 `graphic.html`：整型 zoom 256 等倍，浮点 zoom 1 等倍；中心 offset 是图像锚点，
  POSZOOMED 为真时 XY 也乘 zoom。手册brightness=255纯白、-255纯黑、0中性；本目标运行时的差异由COMP-FX-02覆盖。
  裁剪明确作用于子对象，宽/高任一为 0 不裁剪；优先级只在同父对象间比较。
- 样例 `00000001.lsb` 第 125 条的全屏消息父容器 alpha=1、消息 alpha=255、文字白色；
  首句对话的父消息背景 alpha=200。父 alpha 不传播到子文字，和官方模板的“背景透明度”用法一致。
  可信等级：手册数值**确认**；alpha 独立性由模板和样例支持，**较可信**，本轮未运行原版对照。
- `PR_IGNOREMOUSE` 是 IM_NONE/ALL/CLICK/LCLICK/RCLICK 的 0/1/2/3/4，而非 bool。
  手册定义各自忽略范围；IDA 名字数组 `1BA4BC` 含五项（从 `74724` 起）。样例消息设 4，
  应继续接收左键及移动。忽略某种点击时向下查找同位置的下一命中对象。
- Flip 名字数组 `1BA30C` 以 WP_NONE 开始，39 项；WHITE/BLACK/FLASH 在索引 12/13/14
  （名字 `73FA8/73FBC/73FD0`），不是 2/3/4。数组初始化见 `7B004`。
- P2-INT的RGB加性brightness策略已由P4-FX统一为本目标0…255乘性模型；同优先级排序现见COMP-KIT5-01（CP932名称字节序）。
  字体与图像缩放使用现代后端，不保证原版整数舍入逐像素一致。
- 验证：SceneHierarchyClipIndependentAlphaAndBackCaptureShareGeometry、样例三页 GPU 验收。

## P4-UI 控件实现补记（2026-11-14）

### COMP-UI-01：控件状态、分组与用户改值

- Button 的 clicked/pressed 不同，ONNOTIFY 与 ONPLAYEND 分开；非零组互斥，ALLOWALLUP 的最后显式设置同步同组。
  PrevMenu 的 Down 图是 selected，Settle 图是确认，Dis 图是禁用；Group=-1 独立 toggle，不能套 Button 组规则。
- Slider/Scrollbar 的程序 VALUE 设置不派 ONNOTIFY；用户操作只在值变化时以新值字符串通知。
  Slider 垂直向上增，Scrollbar 垂直向下增。Gauge 的全区间 DELAY 与损失等待 DURATION 分开计时。
- 出处：官方 interface/calc；P4-R [组件 §4–7](research/phase4/components.md#4-button19-条创建) 与其原生键表证据。
  确认公开事件和方向；Group=-1 为较可信。空状态源回退、像素取整和反向边界是当前策略。
- 实现：`Vm/Controls/`、`ScenePresenter.Controls.cs`；合成测试检查通知、独立 checked/selected、组、方向与时钟。

### COMP-UI-02：状态图拼接格与菜单几何

- Slider/Scrollbar/Gauge 的 SOURCE 两格、THUMBSOURCE 三格、BUTTONSOURCE 六格，Menu scroll 七格、check 两格，
  都是**图片横向等分**，不是 GAL 帧号。样例 slider bar 为 300×6（两格各150×6），thumb 39×16（三格），button 96×16（六格）。
- 出处：手册 interface 的“順に並べておくこと”；样例图像像素及上述尺寸，真实 Slider 拖动前后截图。
  确认该样例布局；其它布局方向未作原版动态对照。BARSIZE 作为条长另加两端按钮，来自样例历史脚本减去两个按钮高的表达式，较可信。
- Menu 原始项索引保持不变；ROWCOUNT/TOPINDEX 只影响行窗口。WIDTH 与 ORIGHEIGHT 必须在 ONOPENING 中可查询，
  样例 `選択メニュー/オープン前.lsb:3/11` 分别读取 runtime ID 5/91 居中。九宫格边/中心平铺，非拉伸。
- 几何与索引为手册/样例确认；本播放器的字体度量与行槽余白仍不声称逐像素等同原版。

### COMP-UI-03：焦点、捕获、编辑与输入快照

- @KeyPush 电平、@KeyClick 边沿、@KeyRepeat 首次/周期脉冲均不因读取而消费；键盘事件带同轮全部键号。
  Menu 不循环，PrevMenu 文件顺序循环；@ActiveCompo 为单焦点。来源：P4-R 输入/键盘原生链，确认。
- 玩家输入按 painter 次序反向命中，继承祖先裁剪、可见/暂停限制；mask 默认 alpha≥128，做逆变换采样。
  捕获对象接收区域外 release，区外 release 不确认；400/50ms repeat、Tab 导航属于实现策略，同优先级排序见COMP-KIT5-01，
  等待研究文档 §9 的受控原版实验，不冒充精确原生时序。
- Edit ONNOTIFY 仍是 `(键号, 当前提交文本)`，组字不写 PR_TEXT；Win32 完整提交队列连接到 Unicode 字素编辑。
  官方单行/只读/通知语义确认；IME 转换模式请求的现代系统效果有平台限制。
- Cabinet 冻结控件专用时钟；播放器补充条目保存活动项、选中/勾选、值、Edit 光标、Gauge 和动画剩余状态，
  读档取消设备捕获及未提交组字。此为播放器恢复策略；未新增未经证实的原生字段映射。
- CAPTURELINK=true 按链接文字命中；Menu/PrevMenu 在按下边沿确认并让脚本先禁用正文 idle，
  失效 idle 不派发。依据样例工具栏与高优先级消息矩形重叠，以及 `プレビューメニュー処理:選択時`
  清空消息 ONIDLE 的代码，较可信；完整原生鼠标时序仍待研究 §9 的受控实验。
- 页完成瞬间 AUTO/LOAD/CLOSE 的空格来自脚本禁用图；等待输入稳定后恢复。首句 SKIP 仍禁用，
  依据同脚本的 `既読` 条件和 `小ボタン無効.gal`，不是遗漏绘制普通图。

### COMP-UI-04：ロード菜单的数组返回前置条件

- 样例 `ノベルシステム/■関数.lsb:16 [pc18]` 对 `@Result` 执行 SetArray(50)，随后逐项填入存档标题；
  Call 的结果目标接收整张数组。旧标量 @Result 在此抛出“requires a writable variable argument”。
- 已为调用帧增加可写数组结果并复制返回维度/元素，挂起时进入保存补充字段。
  证据为样例编译指令与合成调用/存读档测试；确认该用法，不把它推广为任意表达式自动传引用。

### COMP-UI-05：历史滚动条与文本只展示接口

- 默认历史注册格式后，MAX/VALUE 使用像素而非记录下标；`MAX = @HistoryCount - 履歴用ボックス高さ`，
  首屏显示最新内容。用户改值的 ONNOTIFY 首参数传给 CallHist 的 Index，Count 为历史框高。
  滚轮脚本自行 SetProp(VALUE) 并 CallHist；程序 setter 不能再追加用户通知。
- 来源：样例 `ノベルシステム/シナリオ回想/初期化.lsb` 的创建、`履歴呼び出し`、`アイドル時`，
  mes-control 同名 `.lsc`，以及 `システムメニュー/選択時.lsc` 的「シナリオ回想」分支。可信等级：脚本契约确认。
- 样例由 LOG 直接进入；mes-control 由对话工具栏 SYSTEM →「シナリオ回想」进入，返回先回系统菜单。
  全部沿游戏脚本和通用控件输入执行，显示使用 P4-TEXT 的 `DisplayOnly`，不再播放正文事件或增加已读。
- mes-control 的键盘处理以 Exit 返回，历史滚轮处理在 ONIDLE；显式 Exit 返回后仍需处理本轮队列，
  否则滚轮边沿在下一轮前清除。这是 VM 的调度修正，合成测试同时检查 idle 仅读一次与根 Wait 正常续行。

### COMP-TEXT-01：稳定页、等待清空及已读提交

- 语义：消息装满与页结束产生 ONPLAYEND；COUNT 是布局后页数；TextIns.Wait 等到清空。
  页开始建立已读候选，完成后先提交再发 ONPLAYEND。快进和自动仍由小说系统控制。
- 来源：手册 `text.html:1706/1796`；IDA `13033C→135AD0`、`130103→135B10`；
  样例 `再生開始/アイドル時/終了.lsb`，详见 `research/phase4/text-history-motion.md` T01–T04。
- 等级：对外规则和已跟踪提交路径确认。完整页预求值/冻结变量、跨字体的具体行高是播放器实现策略。
- 实现：Core 稳定 token/页范围、Media 完整段落布局裁取、Player 揭示范围与逐字渐显。
  带 idle/click 处理的消息框只由脚本推进，同次 Activate 不再二次推进。
- 验证：自动分页、等清空、负 WAIT 与0/-1率、已读重播、实际样例 auto/read-skip/control-all 脚本链、
  Ruby 前缀/全页布局同一对象及隐藏窗口截图。精确原生渐显量化/超大单字形溢出未做原版动态对照。

### COMP-TEXT-02：命名历史与只展示模式

- FormatHist(Name,Target) 复制 Name 消息框的六项格式到 Target；SetHistoryMaxCount(name,max) 的第一个参数是名称。
  无格式历史按页查询；有格式历史按 Y/高度像素查询，容量仍按页数。HistChar 只加入历史。
- 来源：手册 `text.html:2204–2237`、`calc.html:524–566`；IDA `194A1A..194A69`、`11035C`；
  样例六个命名组与默认组。等级：主契约确认；清空保留格式、同名重注册不重排为显式策略。
- 实现：源脚本/命令/glyph 范围与冻结富文本并存；CallHist 的显示不播放事件、不提交已读。
  目前容量缩小按完整原消息记录淘汰，不承诺截断单记录的部分格式页与原版一致。

### COMP-TEXT-03：原生字形状态与官方存档续行

- 来源：专用 IDA `p4_text`，`15655C/1565E4` 写/读页头，`153E68/153EA0` 递归子节点，
  `154624/154658` 写/读普通字符/图像透明度，`15B06C/15B0B8` 变量只保存一个透明度。
  页头为3个i32、1个bool、长度字符串；没有页或节点计数，依赖源与布局树。
- 等级：字段结构与虚方法链确认；不同字体下的半页恢复仅在布局验证通过时支持。
- 实证：官方 v138 的4,049字节可完整解析/逐字节回写，29页均已完成，当前页28；
  显式页11的96个状态节点拆54/42。隐藏 Player 恢复「無論！」并继续到PC12，已消费事件未重发。
- 写档使用原生源格式引用、历史 Formats 与 GlyphState，已测去掉补充条目的半页文字恢复。
  Unicode、冻结变量、精确时间及事件帧继续使用补充；未运行原版验证新输出的完整可读性。

### COMP-CMINT-01：Cinema / Motion 完成、暂停和帧属性

- Cinema 的 INDEX / COUNT 是帧号 / 帧数；PAUSED 停整个组件，ANIPAUSED 只停动画；REPEAT=false 保持最末帧。
  最终帧显示完成后，AUTOSCRAP=true 自动删除且不触发 ONPLAYEND；否则非循环完成边沿触发一次。
- 出处：官方 `graphic.html`“シネマサーフェス作成” INDEX / COUNT / REPEAT / ONPLAYEND，矩形和图像的动作源说明；
  IDA `TLiveCinema_Update 1361B4` 的 `13627A..136346`（AUTOSCRAP 分支 `136292`、事件 id43 入队 `1362CD`、完成 latch `1362D2`）。
  `TComponentMotion_Update 171858` 对非循环返回完成并停在 duration-1。可信等级：确认；动态逐像素原版对照未做。
- Motion 内部旋转是度；宿主 ANGLE 为每周256、FLOATANGLE 为弧度，依据手册 graphic.html 和 P4-R 组件属性契约；写回时转换单位。
- 验证：无头测试覆盖创建、Wait、暂停、循环、seek、MediaPlay、删除、Cabinet 的时钟与音轨，以及短声音轨跨步起止。
  声音跨越许多完整循环时仅补首尾相关区间，超大步没有把每个循环的短声重放一遍，属于宿主策略。

### COMP-CMINT-02：预览菜单的确认图完成事件

- PR_COUNT 返回项目数；ONSELECT 在点击时触发，ONPLAYEND 在确认图显示至末帧后触发，参数都是 name/index。
  AUTOSCRAP=true 时删除而不发 ONPLAYEND。出处：官方 `interface.html`“プレビューメニュー作成”；可信等级：确认。
- mes-control `ノベルシステム/プレビューメニュー/■選択実行.lsc` 先枚举 PR_COUNT 检查可见项，ONSELECT 指向“クリック”，
  ONPLAYEND 指向“決定”。标题按钮 SettleImagePath 是 LMT；只发 ONSELECT 会永久等待 `プレビュー選択実行中`。
- P4-CMINT 接入 GAL/LMT 确认图的虚拟播放与完成。完整鼠标进入/离开和组动画不在本次实现范围。
  测试验证点击与完成事件分离，并确保每帧 ONIDLE 的 Exit 不会饿死已经满足条件的根 Wait；后者是本 VM 的调度修正。

### COMP-CMINT-03：Cinema 呈现和证据边界

- 图像、文字、矩形、平铺使用 Timeline 求得的变换与 Alpha；Motion 的宿主所有权沿用 COMP-CM-04。
  加算 RGB 乘 `(nativeAlpha-256)/255`，不在呈现边界夹到 511；GPU 测试验证 alpha600 的暗红像素为135而非100。
  原版的端点/强度范围已在 COMP-CM 由 IDA 确认；超范围 DirectDraw 饱和与舍入仍待原版逐像素比较。
- Cinema内部两表面使用透明预乘中间层；P4-FX已接共用0–38号转场，公式证据边界见COMP-FX-03。
  P6-VISUAL已接粒子/火焰及历史拖影，见COMP-VIS-01～04；文字特有对齐和抗锯齿尚未做原版画面对照。
- 真实证据：样例白闪6帧和地图5帧由其 CREATECG 事件在正常初始化的 Player 场景重放；来源脚本和指令记录在 JSON。
  mes-control 标题 LCM 不点击自然播放完成，再选择菜单到首句。所有窗口隐藏且自动退出；出处、复现和截图目录见 `design/cinema.md` §6。

### COMP-REL-01：窗口标题、自定义光标与离焦设置

- 标题取工程标题，依据手册 `option1.html`「タイトル」；LPB `ProjectName` 和 LPR `[Setting] Title`
  为已读取字段。`@Title` 只读（`calc.html:392–398`），`@FullScr` 可读写（`calc.html:402–408`）。可信等级：确认。
- `faq_project.html`「実行時に終了できない」明确用 **Alt+F4** 退出；在 Shift_JIS 手册正文中未找到普通 F4 的默认操作。用 `script-map --show-text` 核查样例归档 261 个脚本、官方 mes-control 81 个 LSC 及其验证包的 81 个 LSB，另对照 ADV-TYPE1 的 91 个 LSC：`@KeyPush/Click/Repeat` 的显式索引只用 13、17、27、32、38、40、256、257，没有 115。未见 `@KeyDown[115]`、非空 `PR_ONKEYUP` 或 `PR_ONKEYDOWN` 中针对 115 的判断；消息框用 `IndexOfStr(@ParamStr, 27)` 检查 Esc。样例 `00000C78:00000C83`、`00000CBB:00000CC2`、`00000FC3:00000FC6` 收到任意按下均置 `キー入力=1`。结论限于这些脚本：没有**专用** F4 绑定，不推断其它游戏一定不用它。
- 对上述三套项目和同一手册的 [F3 核查](research/p6-debug-f3.md#f3-占用核查)也未见专用 VK 114 或手册规定的默认动作。此处不排除其它作品自行绑定的可能。
- `@Cursor` 指定默认光标文件，组件设置优先；依据 `calc.html:476–482` 和组件 `PR_CURSOR` 表项。
  样例 `ノベルシステム/システムメニュー/初期化.lsb` 直接设为 `ノベルシステム\\画像\\hand.cur`，
  官方 ADV-TYPE1 同名 `.lsc` 一致；存读档和其它系统菜单也引用该文件。可信等级：确认。
- `option1.html`「非アクティブ時の動作」说明“動作停止”包括声音暂停，LPR 名称为 `StopOnDeactive`。
  语义确认；LPB 的字节映射尚待验证，因此播放器仅从 LPR 读取，或接受 `--inactive` 显式策略。
- 无边框全屏、窗口缩放快捷键、CUR 多图取最大项、隐藏自动化忽略失焦是本播放器宿主策略，
  不声称精确复刻原版窗口管理。多显示器 DPI/实际光标热点/IME 候选仍需实机人工对照。

### COMP-REL-02：样例工具栏页完成瞬间的禁用图

- 来源：样例 `メッセージボックス/プレビューメニュー処理.lsb` 第 147–175 行的 `SetEnabled` 条件，
  以及 `build/scenarios/sample-toolbar.json` 的隐藏 Player 输入与逐时刻截图/控件状态。
- 已观测：页完成回调时 7 项全部禁用，状态源为 `小ボタン無効.gal`；32–48ms 后无悬停即恢复 6 项，
  SKIP 因未读仍禁用。动画帧均为 0；LOAD 悬停仅将其 B 图切为 A 图，不负责恢复其它项的文字。
- 可信等级：确认本播放器这两页的状态与图源；原版帧级时序未对照。页完成原始快照与稳定等待截图
  应结合时刻解释。证据、状态源摘录及复现步骤见 [`design/release.md`](design/release.md) 的 REL-07。

### COMP-L10N-01：运行时校验和局部拒绝

- 依据：计划 §6.6、P3 锚点协议，属于本播放器扩展；不作为原版内置翻译功能的证据。
- 哈希、位置、名字数或占位符损坏按条目跳过；译文/旁车条目数不同则整份脚本跳过，其他脚本正常应用。
  仅按顺序的 VNTT 不能推断删项发生处，因此不猜测后续对齐。trace 和 Player 都输出诊断。
- 证据：`RuntimeSessionTests` 以合成源经真实 trace 命令验收；真实包故障副本含坏哈希、缺 Ruby 标记、72/73 条目数，
  输出保留坏条目的原文，同时相邻有效条目为中文。外置根、名字表优先级和源文件字节不变也有回归。
- 可信等级：确认播放器实现及样例验收。故障包与 trace 仅在 `tmp/p5-l10n/`。

### COMP-L10N-02：当前文本重排与设备输入隔离

- 来源：D-P4-TEXT-01 的预求值/历史冻结模型、D-P4-UI-01 的单焦点和捕获模型，以及本轮扩展设计。
- 热切换从控制 glyph 的不变身份和区间内相对文字位置映射当前页，保持变量值、条件判定、等待对象及事件消费状态。
  名字表按图片键更新，已知 HistChar 名字值同步映射；已记录历史保持冻结。静态组件文本仅在未被游戏更改时更新。
- F6–F10 由宿主先消费；覆盖层独占期间取消捕获与 repeat、停用 IME 提交，不派发游戏释放/按键通知；
  关闭后同一焦点恢复输入，已按住键释放前继续屏蔽。Escape 在覆盖层外交给游戏。
- 证据：隐藏 GPU 文本/像素回归、JSON 修改自动重载、原文/中文往返、字体按语言恢复；
  合并 P4-UI 后增加编辑焦点、鼠标捕获、组字和 held-key/repeat 穿透测试。
- 可信等级：确认播放器扩展。跨语言字符之间没有原生逐字对应关系，比例映射不承诺与原版帧级时序一致。

### COMP-L10N-03：名字牌 PNG 与原图样式

- 来源：计划 §6.6 / Phase 6；样例名字 TSV 与 GAL，以及 COMP-0013 的扩展名回退。
- CLI 保留原图边框/尺寸，内区以采样底色重绘，取亮色众数或指定文字色，长名字按墨迹边界缩小居中。
  CPU 渲染使用现有系统字体/TTC 路径。样例 130×30 的 91 张 PNG 由挂载层替代 `.gal`。
- 证据：合成边框/透明度/长中文名字测试，真实前两位说话者的中文名字牌和对白截图。
- 可信等级：确认已测名字牌。复杂底纹、非矩形原图及原版字体的逐像素一致性不在自动生成策略的保证范围。

### COMP-FX-01：PropMotion 的更新、取整与保存

- 来源：手册object.html、P4-R的P01/P02；本轮在`p4_cinema`复核`1440F8`，先捕获再求值、最后加delta的顺序确认。
  独立type26、目标身份检查、完成删除、Paused/Playing与匿名用法沿用静态语料证据。
- 新证据：`17FEC4`整数属性调用参数VMT+14；Float参数`175438→12AFC`临时加载x87控制字`1F32`，向零截断。
  不能套用Cinema整数曲线的RoundToEven。`144298`保存Target、属性、终值、时长、类型、初值、`+34`累计ms、`+42`暂停位。
- `16C454/123194`在缩放/中心计算之后加PLUSX/Y；`16E490/16E498/16E4CC`分别读写实例`+98/+9C`。
  该偏移用于样例震屏，不改变LEFT/TOP或再次乘zoom。
- 等级：上述路径确认；同属性多motion按创建序、负duration短路、Cabinet归属为显式策略，原版冲突边界未动态对照。
- 验证：确定性运动/等待/暂停/删除/存档测试、样例原缩略图指令和匿名alpha的隐藏截图。

### COMP-FX-02：亮度与缺图

- 亮度采用本目标`124F44/125150/12500C`的255默认、0…255夹取、255跳过处理；取代COMP-INT-03的加性模型。
  端点与范围确认，中间RGB乘`brightness/255`为呈现策略，未做原生逐像素舍入核对。
- 普通组件/文字/独立Cinema同模，Motion拥有亮度时仍忽略宿主值。旧补充存档有显式亮度模型迁移。
- 缺图依据`13F048/13F184..13F204`先释放旧图、建单帧8×8、零填充/透明色0；元信息确认、最终全透明较可信。
  VM清旧状态并更新8×8/COUNT1/INDEX0，Player用透明占位，普通VFS失败契约保持。
- 原始VF+散文件测试确认P4-R列出的`コマンド/0.gal`、带runimage前缀的ダミー、脸色ダミー三个路径均缺失。
  不添加未经证实的补零/剥前缀/别名。诊断保留请求脚本、SourceLine、pc；它们不是主角表情消失的根因，见COMP-FX-05。

### COMP-FX-03：共用转场与推测边界

- 39个编号和参数单位来自官方graphic.html及`1BA30C`；样例16种动态效果来自P4-R事件普查，接口确认。
  FlipState现传递两个参数、Source、DifferenceOnly，Cinema内部转场共用呈现器。
- 光栅形状按手册含义实现；条/块默认大小、时序裁剪、角度/随机排列、波纹/扭曲曲线是播放器策略。
  DifferenceOnly采用旧新整屏同位置像素比较；空/缺失mask退为相应普通淡入/白/黑，这两项为推测。
- 验证：所有编号正反向端点、中间帧、遮罩平铺/差分、透明层和文字渐显；样例16组各5帧，实际旧图准备事件记录在JSON。
  支持编号和截图变化不是原生逐像素一致性声明；原版对照设计见design/effects.md。

### COMP-FX-04：MIDI 普通循环、TLoops 与 OGG

- IDA主链：`19E114→D8290`播放/seek，`D7AD4`更新，普通repeat先`D77CC`发16通道CC123，再置游标0、位置为首事件时间。
  `D7D40/D84D8`对所有CC走控制器表，无CC111分支；加载`D7854`清TLoops。
- 对`+238`的全部MIDI代码引用只有构造、销毁、加载清空、重置flags和查询。TLoops getter`D86F4`仅被清空、重置、查询调用；
  未发现本目标向此表添加循环记录的入口/回调。因而普通Sound MIDI采用首事件，而不是首CC111，**较可信**；不外推其它版本。
- `D78D6..D79CC`额外确认无CC7时在首note类事件前插入16通道默认CC7，新增事件时间为0。
  `FirstEvent`默认策略考虑此首位置插入；显式CC111/WholeFile保留。PCM循环不模拟原生持续控制器/混响累积。
- OGG：离线DLL`1000339F`清RepeatPos+2C，`100029CC`导出setter写入，`10003E7A/10004012/1000418F`循环读取并seek。
  目标类扫描无其它直接写入点，也无LOOPSTART/END/LENGTH常量，支持显式RepeatPos主链，**较可信**。
  指定`p2_int_audio`会话已失效，未新建；DLL证据为PE/Capstone，所有decoder是否读取标签仍未完全闭环，扩展默认关闭。

### COMP-FX-05：可视组件同名创建/改名保留旧对象

- 来源：`p4_cinema` 的 `TLiveControl_SetName_PreserveDuplicate 16DA58`：命名冲突时从旧对象名生成可用的 `_2`、`_3`…，
  识别≥2数字后缀并从该值继续探测，直接改旧对象实例+8，再给新对象赋原名。基类`16A404`冲突路径不同，不能推广为所有非可视组件都保留。
- `TComImgNew_Execute 191750→TComObjectNew_ApplyParameters 18FF50` 先创建再逐项求值设置；`1C5130→1BB1A4`的171项顺序表以0/1/2开始，即NAME/PARENT/TAG。
  关键契约：新名生效后，后续参数可以读取旧对象的备份名。这里没有改为预先求值全部参数。
- 样例实证：`イベント.lsb` pc79/SourceLine87 从 `__nm ++ "_2"` 继承几何、Z和TAG；旧实现直接删除对象令フィーナ表情X300/Z250变为X0/Z0。
  正确SOURCE一直是`立ち【表情普】真面目.gal` / `考える.gal`；`顔色`的`ダミー`来自另一变量/层，详细脚本位置见`design/effects.md`。
- 实现：可视Create/Rename保留属性、Order、子树和Motion目标身份；无需删除通知。Timer/Sound/PropMotion沿用替换语义。
  可信等级：可视重名算法和此脚本依赖**确认**；没有执行原版逐像素对照。
- 验证：合成重名/数字后缀/父子/后续参数回归，样例逐指令轨迹与自然Player睁眼/闭眼截图。
  三条资源诊断仍保留且脸部恢复，不能用“归档确实缺三个路径”解释用户的无脸截图。

### COMP-KIT-01：独立验证归档的启动条件与观测边界

- 静态来源：指定 `p4_text` 会话，`CF3BC` 加载 `live.dll` 并要求 `liveVersion>=108`；`LiveLog.dll` 为可选。
  无工程目录参数时 `18D060→18E7BC` 必须找到 `install.dat`，`79EC8` 读取 is108，实例+122的内嵌标志
  配合已有VF归档绕过光盘搜索；样例该标志在文件偏移260，为1。生成器复制并校验此字段，不仅打包LPB/LSB。
- `18D060` 读取 `live.lpb`、检查版本、载入Status并检查初始脚本存在；LPB Flag4（实例+53）触发额外媒体检查，套件清零。
  保存位置沿用COMP-SAVE-04，截图沿用P4-S01的24bpp逻辑表/裏面重绘；不能证明转场显示混合帧。
- 可信等级：上述目标二进制静态路径**确认**；生成EXE的原版实际启动和输出仍待用户执行。
  `verification/Run-Native.ps1` 是用户操作入口，开发阶段只编译采集器并验证脚本语法。
- 套件设计/操作见[`verification/README.md`](verification/README.md)。比较器检测缺槽/缺截图、变量/数组与RGB像素差；
  自比较通过只证明结果通道与流程，不把程序化效果空画面、未实现PushVar等当作原生语义确认。

### COMP-KIT-02：LPB Flag3 是 StopOnDeactive

- 指定`p4_text`会话：`TProjectSettings_LoadLpb 18CAB4`在`18CBEF..18CBFD`对v113+读取字节到实例+52，旧版置0；
  `18D060`把它复制到TProject+52。它正是当前LPB模型AudioFormats后的Flag3。
- `1B40CC..1B4110`的方法表明确把`1B64F4`命名为ApplicationEventsDeactivate、`1B662C`命名为ApplicationEventsActivate。
  Deactivate检查`*off_1C4DBC+52`，非零时停主计时器`26400`和各媒体；Activate重启`26410`，并以`timeGetTime`重置帧基准。
- 可信等级：目标二进制的字段与停/启分支**确认**；真实设备、恢复不跳帧/声音同步仍由REL-M2对照。
  格式层新增只读语义别名`StopOnDeactive`，保留Flag3原始字节；未改Player.FocusPolicy的LPB接入策略。
- 验证套件生成focus-continue/focus-pause，LPB恰好一字节不同，全部脚本/素材相同，独立检查器也核对该约束。

### COMP-FIX-01：空表达式的匿名 PropMotion

- 来源：官方 mes-control `CGモード/サムネイル準備.lsc` 38–39、52–53 行及回想同类脚本。
  Name 字段为空表达式；每张缩略图先置整数 zoom=1，再用两个 400ms 的运动到 256。
- 语义：省略名称应进入匿名路径，各运动独立存在；不能把表达式默认整数 0 转为共同名称 `"0"`。
  `graphic.html` 明确整数 256=浮点 1，关联属性互相换算。可信等级：**手册/官方脚本确认**。
- 验证：两轴空表达式回归、官方隐藏窗口 CG/回想完整动画和自然尺寸截图。

### COMP-FIX-02：Caption 自然尺寸与 CGCaption 字图

- 来源：官方 `text.html` 的 Caption/画像キャプション表；官方对话框创建后用 WIDTH/HEIGHT 计算框体；
  样例 `イベント.lsb:840` 的 CGCHARNEW 按 GLYPHWIDTH/HEIGHT 与 MAPTEXT 创建状态栏。
- 语义：Caption 按显式换行测量最长行与总高，HA_* 对齐行；CGCaption 源为左→右、上→下的字符图集，
  MAPTEXT 映射字符，GLYPHWIDTH/HEIGHT 为字格。组件尺寸不能取整个 atlas；ORIGWIDTH/HEIGHT 保留源尺寸。
  可信等级：主语义**手册/脚本确认**；现代 TTF 的精确基线、字图未知字符/重复映射/尾空行属于当前策略，待原版对照。
- 样例实测 HP/MP 字格 12×26、MP top=27；LUK 固定初始化 3（`変数初期化.lsb:10–11`），第 3 页为
  `幸幸幸`，总宽 36。旧中日文两枚/三枚差异是误走 TTF 后越界裁剪，并非初始幸运值随机化。
- 实现/验证：`CgCaptionLayout`、`VmTextMeasurer`、`ScenePresenter`、CaptionTests/CaptionPresentationTests；
  [设计及实机方案](design/captions.md)。

### COMP-FIX-03：源码算术与赋值不能无条件折叠

- 来源：官方 CG 缩略图脚本 `s = 1 + CGモード表示番号 / num`；样例同模板原生 LSB 第 33 行
  为 `____0 = Divide(...); ____1 = Plus(1, ____0); s = Assign(____1)`。
- 语义：文本解析保留临时计算→赋值边界，数值先相加再转字符串；不把最终 Plus 的结果名称直接替换为字符串变量。
  这会改变 COMP-VM-02 已有的目标类型运算路径。首两页为 `1`、`2`，不是 `10`、`11`。
- 可信等级：**官方脚本和原生编译语料确认**。底层直接目标 IR 运算不变；极端数值与所有编译优化仍不外推。

### COMP-FIX-04：存档资源说明的范围

- 来源：官方存档条目清单、还原场景引用与 `システムメニュー/セーブ.lsc:ロード後コール`；
  官方模板 SaveScreen→CopyFile 保存缩略图及样例空槽预览流程。
- 官方槽位的 `メニュー背景` 引用 `mem:__workscr.gal`，像素不在 save.dat；后加载流程清理该菜单并续行。
  本槽位无需捏造保存时截图。可信等级：**静态存档/脚本和 Player 轨迹确认**，原版逐帧对照待统一实机包。
- 播放器诊断策略：恢复缺失 mem 引用记 `restored-transient-missing`；仅精确匹配模板缩略图名且
  对应 GAMESAVEDATA 条目不存在时记 `empty-save-thumbnail`。二者进 `ResourceNotices`；普通请求、
  已占用槽位缺图及其它资源保留 Missing/读取异常。三条已知可选图层仍保留资源诊断，无路径改写。

### COMP-ACC2-01：附录缺口的语义用例与缺失视频策略（2026-11-14）

- 语义依据：手册 `calc.html` 的 Abs、AssignTemp、CompareText、CopyArray、CopyFile、CopyMem、CreateObject、DeleteArray、
  DeleteStack、ExtractFile、FixStr、GetSelected、IndexOfMenu、Length、OpenUrl、Ord、SetCheck、SetVisible、SetWallPaper、Trim；
  `text.html`、`interface.html`、`media.html` 和既有控制流/存档研究中的 CallHist、Cinema、Continue、GameLoad、GameSave、MenuClose、ScrollbarNew。
- 验证：`AppendixAcceptanceTests` 有上述20函数、8指令各一个语义用例。字节计数与 FixStr 不完整双字节，临时别名写回，
  数组复制/删除与 CopyMem 类型/大小约束，菜单原始索引/隐藏/选中，宿主参数，历史不重放，循环跳转及存档后续PC均走真实执行路径。
  53指令和81编译函数加DBDirectGetStr另各有具体分派用例，断言无异常且不落入 `unimpl:cmd/func/event`。
- Movie 范围：样例没有视频文件，其唯一指令位于未被样例文本事件使用的 PLAYMOVIE 分支。缺失源文件时保留资源诊断，
  `PR_PLAYING=FALSE`，等待播放结束可立即继续；这是一项明确的播放器降级策略，不宣称确认原版缺文件行为。
  P6-MEDIA 已加入可选视频解码，见 COMP-P6MEDIA 条目；本条仍描述缺失源/不可用后端的边界。
- 出处：上述本地官方手册（CP932解码）；样例全脚本静态普查；`tests/LiveMaker.Tests/Vm/AppendixAcceptanceTests.cs`。
  可信等级：手册示例和既有存档/历史结论为确认；Movie 缺文件的继续执行为实现策略。
- 最小实机实验（并入统一验证工具）：制作含 Movie 指向不存在 AVI 的小工程，随后等待 `PR_PLAYING` 结束并写标记；
  记录创建后的对象存在性、PLAYING、结束事件和5秒后是否继续。区分原版报错/弹窗、立即结束、保持空组件三种结果。
  本次未运行原版，此项不影响样例无视频文件的 Phase 4 指令分派验收。

### COMP-ACC2-02：存读档指令的延迟提交边界（REL-01，2026-11-14）

- 语义：GameSave/GameLoad只登记请求，在VM自然调度出口提交。无等待事件尾部先执行完，显式Wait则允许保存仍挂起的事件；
  诊断指令预算耗尽不是原版的提交点。普通NotUpdate=0保存指令仍在下一行恢复。
- 原因：样例保存第8槽的菜单事件在GameSave后更新标题数组。过早抓取保存事件PC36，读档时AfterLoad回调删除菜单，
  回到该PC后从不存在sender取得空文本，拆分后的SS[7]越界。数组尺寸/参数/返回值序列化本身并未丢失。
- 出处：官方 `file.html`；样例 `システムメニュー/セーブ.lsb` PC35–56；指定IDA会话的
  `18FBCC → 请求字段`、`1B5323 → 18DAAC/18C5CC`、`1B5364 → 18DABC → 18DF44/18E000`。
  更细定位见 `research/ida-landmarks.md` 的P4-ACC2条目。
- 验证：5项合成边界用例覆盖事件尾部、截断预算、普通下一行、GameLoad持久副作用、显式等待事件的局部数组；
  `sample-story`从真实输入完成第8槽保存→标题→读取→继续的38步，整套10场景均通过。可信等级：确认（手册、IDA及脚本闭环）。
- 范围：修复影响此后保存的槽位。旧版本已经写入的错误事件中间态仍是错误快照，应在修复版重新保存；
   没有根据特定游戏名或数组下标静默跳过旧存档指令。原版双向存档互通仍按统一实机计划验证。

### COMP-SAVEFLOW-01：WhileInit / WhileLoop 的有效调度标志

- 语义：两种内部辅助指令始终继续调度；磁盘 NotUpdate=0 不产生一次屏幕更新等待。
- 来源：指定 `livemaker_runtime`，VMT `188090/188124 +4 → 18EFE4` 固定 `return 1`；
  `18B88B` 通过此虚方法设置调度标志。样例 `000001C6.lsb pc33–36` 的数组循环是直接触发点。
- 可信等级：**原版静态实现确认**。指定槽的新地图菜单创建由播放器虚拟 7488 ms 降至 432 ms；
  原版实际毫秒数未测，实验 SF-01 收入统一真机包。

### COMP-SAVEFLOW-02：AfterLoad、事件与临时画面

- `18E217…18E2AA` 压入恢复的上下文、切换回调，不强制更改组件事件调度状态；
  `17060C → 1716FC` 恢复待发队列。`1B5317` 的输入处理先于调度，没有可见的回调全程输入锁。
  回调先于保存正文续行不等于所有待发事件都必须排在回调之后。等级：**静态顺序确认**，首帧点击待 SF-02。
- 样例 `システムメニュー/ロード.lsb pc1` 先 SaveScreen 到 `mem:screen.gal` 再 GameLoad；
  `セーブ.lsb pc54/56` 创建过渡图并 Flip 50 ms。重启后经标题读档同样会捕获；直接 `--load-slot` 才绕过它。
- 缺失回调内 mem 源归类 `restored-transient-missing`，延续 COMP-FIX-04；后续普通请求不继承该例外。
  透明 8×8 占位沿用 `13F184…13F204`，不自动持久化 mem 或用缩略图代替。等级：脚本/原版占位确认，诊断分类为播放器策略。

### COMP-SAVEFLOW-03：原生控件事件与预览菜单状态恢复

- 原生 v138 的工具栏曾只恢复可见源图，漏掉事件，导致点击 SYSTEM 变成正文点击。
  `LmVm.NativeControls` 补齐 Control 鼠标/键盘/焦点事件、IgnoreMouse/HandleKey/Cursor，
  PreviewMenu 的暂停、自动销毁、右键销毁、选择/完成/进入/离开/idle 事件及 enabled/visible/selected 数组。
- 来源：`17EAEC` 的 PR→VMT 分派、`16D0B4…16D1F4`、`16DF28…16E030` getters，
  `138040/1380A4/1380B4/1380C8/1380F8/138128/138158/138188` getters，`16D76C/13A350` 读取器。
  `IgnoreMouse` 是多值 byte，不能经布尔归一化；第三个预览项 blob 经 VMT+1196 恢复 Selected，而非普通菜单 Checked。
  可信等级：**原版 getter、流与事件派发交叉确认**；合成无补充条目存档及官方原版槽 UI 操作验证。
- 官方系统菜单取消后，`メッセージボックス/プレビューメニュー処理.lsc pc12` 明确禁用 SYSTEM，
  之后许可以 pc104–133 的脚本规则重新计算。场景应断言 SAVE/LOAD 可用及 SYSTEM 暂时禁用，不能强行将所有项设为启用。

### COMP-P6MEDIA-01：视频单位、显示与完成事件

- 来源：官方 `media.html` / `script.html` 的 Movie 属性；指定 `tmp/ida_media/live.dll` 两套视频 vtable。
  `10008110/10008190` 和 `10006BB0/10006C30` 对 IMediaSeeking MEDIA_TIME 都除以 10000，确认本目标视频 COUNT/INDEX 为毫秒。
- 手册确认父坐标、缩放、裁剪、原始尺寸、音量 0–1000、平衡 -10000–10000、DELAY 毫秒淡入；非循环保持末帧。
  ONPLAYEND 仅在非 repeat、非 autoscrap 的完成时触发。PAUSED 禁止点击事件，ANIPAUSED 停媒体但保留交互。
- OVERLAY 最前且不能 alpha/旋转/合成；当前以场景尾端不透明纹理模拟，不使用系统硬件 overlay。
  全屏由脚本布局与窗口外壳决定，点击跳过由事件脚本决定，没有内置“任何点击都跳过”。
- 可信等级：**单位为原生静态确认；属性为手册确认；硬件 overlay 模拟、30fps CFR 和欠载策略为实现选择**。
  `VideoVmTests` 覆盖实际 Movie/MediaPlay/MovieStop、暂停、循环、结束事件；五格式隐藏窗口验证见 `design/video.md`。

### COMP-P6MEDIA-02：流式时钟与欠载的证据边界

- 来源：既有 COMP-INT-01、COMP-FX-04；live.dll 的 liveOggStrman/liveWmp 缓冲区与播放位置接口；独立离线 PCM 对照。
- 解码进度不改变长度；混音器整数相位决定 INDEX。暂停停止位置及淡变，seek 不重置 fade，循环仍用已确认的 MIDI 首事件/显式 OGG RepeatPos。
- 主线程最多解码首个 4096 帧，worker 有界前取；OGG 从头重建、MIDI 不 seek 的正常播放与离线参考逐样本相同。
  P6-MIDI 的显式 MIDI seek 改为事件追溯，历史音符/效果不再重建，见 COMP-MIDI-01。
- 欠载输出静音并推进时钟、记录帧数，属于播放器调度约定；尚未测量原版设备 underrun 时是停时钟、继续静音还是重复缓冲。
  不把流式接口存在本身当作该行为的证明。实机最小实验 MEDIA-M1 见 `design/video.md`。

### COMP-P6MEDIA-04：MovieStop Wait 的对象销毁条件与原版停滞

- **原版静态结论**：`tmp/Game_runtime.exe` 的 `TComMovieStop` VMT 将执行方法落在 `0x191DA4`，等待方法落在
  `0x191F54`，保存/读取参数的方法为 `0x191FA4`。执行方法按 `Target, Time, Wait, StopEvent` 求值；`Time>0`
  先向目标组件请求定时停止/淡出（对象虚调用 `+0x3AC`，再以 `+0x4D4` 进入停止状态），然后仅在 `Wait` 为真时置等待标志。
- 等待方法不是“等待音频淡出计时器返回”，而是反复通过 `0x1707F8` 查询目标组件在项目对象表中的存在性，只有查询结果 `<0`
  才推进下一条命令。`Time<=0`则立即停止并释放目标。`0x18B764` 的通用页调度器在每帧调用该 VMT 等待方法，
  因而目标后端停住但没有销毁 Movie 时，脚本会停在 MovieStop 行；这与样例原版 `video.lsb(95)` / `video-wmp.lsb(95)`
  的可复查冒烟结果一致。此静态链没有把等待条件误写成“等待视频帧播放完”。
- **套件处理**：完整 `video.lsb` / `video-wmp.lsb` 改用 `Wait=FALSE`，保留1000ms淡出并追加显式1300ms `Wait`，
  使后续阶段仍能观察到淡出和对象清理。Sweep 的 `media-wait-directshow` / `media-wait-wmp` 从同一完整页复制出
  `Wait=TRUE` 变体，`expectedNativeLimit` 只匹配第一条 MovieStop 的精确页/行/类型、停滞阈值、exit0、窗口证据和全部后续产物缺失；
  崩溃、弹框、错误尾点、输入/证据错误或环境改善后完成均不豁免。
- **Player 当前行为**：`LmVm.Commands.cs` 将 `Time>0` 记录为 `mediaStops[target]=Now+Time` 并淡出宿主；
  `LmVm.Objects.cs` 到期删除对象，`Wait=TRUE` 的帧等待条件是目标仍存在。因此 Player 的 Wait 是一个虚拟对象寿命等待，
  与上述原版“等待对象表中消失”的可观察条件对应，但不复制样例原版后端未销毁对象的停滞。
- **自然结束事件边界**：同一原版 MPG 对 `PR_AUTOSCRAP=FALSE、PR_REPEAT=FALSE` 的 `PR_ONPLAYEND` 在约3.64秒后
  可在每帧重复入队至页面末尾；Player 只在 `MediaWasPlaying=true` 到 `playing=false` 的转换边沿入队一次。
  `VerificationComparer` 不对 `vk_video_events` 做去重或时间归一化，它按普通 `vk_` 变量逐字比较，因此该差异会如实出现在
  slot40/47 的比较结果中，保留为第四步开放项，而不是改写成通过。
- **核实日期**：2026-11-17；IDA 会话 `p6-native-sample`，原版运行证据为 `tmp/native-smoke/2c4a262/results-20261117-005102136/`
  及 Sweep `results-20261117-005515242/`。

### COMP-P6MEDIA-05：WMP 子窗口点击边界与完成事件重复（2026-11-17）

- 协调者在 `tmp/native-smoke/6a961eb/results-20261117-025808657/media-click-wmp/` 复核了完整
  `video-wmp.lsb`。overlay 阶段 `video-wmp.lsb(97..185)` 从游戏时间约6016ms持续到10712ms；运行器设备按下为8718ms，
  DirectShow同坐标对照在约7341ms触发 `video-click.lsb`，WMP全程没有该回调。
- 点击后的 `captures/00009004.png` 中间出现WMP自身播放/停止/音量控制条，结论是点击命中同一游戏进程内的WMP ActiveX子窗口，
  不是LiveMaker Movie对象；这不是套件脚本错误。运行器现在记录按下点的窗口句柄、类名、标题、进程号及是否属于游戏进程，
  `media-click-wmp`在完整尾点、exit0、slot47/截图齐全、无对话框、点击确实送达游戏进程且无`video-click.lsb`时记为显式
  `expected-limit`，不计失败；若回调出现则保持`complete`，其它偏差仍失败。
- 用户套件只在DirectShow overlay轮测试点击删除；WMP原版和Player都不点击视频，避免人为制造slot47差异。WMP页标题和用户引导
  说明原版点击会由WMP控件接收并出现播放条。
- 同一目录的WMP结果还显示，视频自然结束后`video-end.lsb`约每8ms重复触发；因此`ONPLAYEND`重复并非DirectShow独有。
  第四步待办为：UseWMP=1时Player是否模仿视频区域不接收对象鼠标事件并显示WMP控制条；WMP模式是否同样重复触发ONPLAYEND。

### COMP-P6MEDIA-03：LivePixelFont 注册键与格式

- 来源：指定 `tmp/ida_media/Game_runtime.exe` 的 `FA4A4`、`FA708`、`FA944`、`FAAE4`、`1B6B54`；livenyan 仅作为线索。
- 原生扫描 `.lft`，读取 14 字节 magic + 308 字节头、zlib 目录及对齐 8-bit bitmap；字形键是 CP932 双字节值。
  字体注册键由内部名、height、style bit0/bit1 构成，不能只按文件名或只按家族名匹配。
- 可信等级：**结构/选择键有原生静态证据；灰阶和视觉定位未闭环**。没有找到真实样本；installer 已静态解包并确认无 `.lft`。
  解析和隐藏窗口合成字形验证已实现，`formats/lft.md` 明示其边界；MEDIA-M3 待取得样本后做原版对照。

### COMP-FUNC-01：171 项函数与值栈的独立生命周期

- 枚举实际为 0–170。PushVar 的实参先转名称字符串，保存可见变量的类型/名称/维度/元素；
  缺失名称跳过，空组照样入栈。Pop 按当前作用域重新找名称，异类型替换、缺失重建；空栈返回 TRUE。
- 来源：指定 `p4_text` 的 `18718E/18720C/18791C/187A30`，已有原生保存结构 `17E63A..17E64B`。
  DeleteStack 的 `187225..1872DE` 只操作 Project 返回帧和变量 owner depth，不操作 PushVar 流。
- 可信等级：**静态实现确认**；嵌套调用、重建变量、数组深拷贝、v200 原生往返和 v138 companion 已自动测试。
  原版非空栈加载疑点未消除，继续由统一套件 slot14/24 验证。
- 实现：`VariableStore.Stack.cs`、`LmVm.VariableStackSave.cs`；全函数清单与用例见 [functions.md](design/functions.md)。

### COMP-FUNC-02：DB 游标、复制、字符串容量与多余插入值

- 手册 calc.html 的 DB 全系列已接入。FindFirst/Last/Next/Prior 是游标移动，Locate 是条件查找。
  Direct 操作首个匹配行且不移动活动表/行；条件比较按查询值的类型读取字段。
- `109E54`：STR 的存储宽度为容量+1，保留 NUL；`10A52C`：负 RecNo 取消选择，上界失败不移动；
  `10A6A4/10A6E4`：到边界失败不越界。`10BA2C` 排序保留游标序号。
- `10BCCC`：重复创建激活已有表，status=false 清空结构/行，status=true 保留；
  `10C4FC/10C5D4`：CopyTable 目标须存在且不同，追加须结构一致。
- **DBInsert 多余实参忽略**：`184639..18475D` 先追加，再逐序号设置；多余列 setter 失败不撤销插入。
  P6-KIT 的单列 `DBInsert(1,TRUE,"")` 是实际触发例；回归测试确保后续 DBSetInt/DBGetInt 为 73。
- 删除行的副作用由 `10A76C` 确认；该目标始终返回零与手册成功 TRUE 冲突，播放器采用手册。
  此返回值差异与等键排序的稳定性选择列入 [functions.md](design/functions.md) 的实机实验。
- 可信等级：**手册与静态实现确认**，冲突点明确采用手册；普通/持久 DB 继续遵循 COMP-SAVE-02。

### COMP-FUNC-03：宽度转换为 CP932 字符表

- HanToZen 不是任意 Unicode NFKC：双字节字符直接复制，ASCII 与半角片假名使用固定表。
  双引号→`”`、单引号→`’`、反斜线→`￥`、反引号→`‘`；カ/サ/タ/ハ行吸收浊点/半浊点，`ｳﾞ` 不合为 `ヴ`。
- 来源：`6F028` 分支及 `6F9E0..6FC08` 的 CP932 常量；反向入口 `6FC0C`；手册两个宽度函数例。
- 可信等级：**静态表及手册确认**。CP932 之外 Unicode 保留是播放器扩展；不依赖系统日文区域。
  日期仍采用手册 1899-12-30 epoch，星期日=1；完整函数语义用例覆盖日期、数学、字符串与数组。

### COMP-FUNC-04：编译后标记、Reset 与 ClrRead

- Comment 的 `18F0FC`、IFDEF/IFNDEF/ENDIF 共同的 `18A958` 仅递增 PC。
  三个编译标记没有运行时条件参数，条件编译属于 LSC→LSB 阶段。
- Reset `195024` 清场景、普通变量、普通 DB、历史；`18BF8C` 明确清 Project+1Ch 返回栈。
  AllClear 不参与该执行分支，已读/status/PushVar 值缓冲未由这些清理入口删除。
- ClrRead `194AA4 → 135CAC` 清已读，不是 ClrHist；测试检查其 STATUSSAVEDATA 输出。
- 来源：官方 sequence.html 与上述指定 IDA 会话；可信等级：**确认**。

### COMP-FUNC-05：命名 Cinema 属性与新增版本头

- 官方安装包的较新 LivePlayer 分派表包含 169/170；对应 `18A831/18A893`、属性包装器 `189974/189A60`。
  其公共轨道 reader `14CD0C` 在 version≥113 时于旧公共头后读名称；常量表 `1C2D54` 共 101 项，SOURCE=65、NAME=100。
- 来源：只解包安装包后的 PE/Capstone 静态读取；与 `calc.html` 的 Get/SetCinemaProp 示例交叉。
  SHA-256、地址基准与提取路径见 [functions.md](design/functions.md) §6。没有新开 IDA 或运行原版。
- 实现：v113 名称读取、每组件写时复制属性与 companion 恢复；旧文件无名称时无法匹配命名片段。
  原版呈现、前驱链端点的交互与玩家修改的原生 slot 互通仍按 §8 实验核实。
- 可信等级：**新版本头/常量/分派确认**；播放器的复制与补充保存策略已测试，完整视觉等价未声称验证。

### COMP-FUNC-06：外部交互边界和 LPB 离焦接线

- 文件选择成功写回 lvalue、取消不修改，目录加 `\`；IME 按存在的 Edit 交宿主；Alert/OpenUrl/壁纸均在 Player 实现。
  无头与隐藏自动运行的外部交互返回 FALSE，避免阻塞自动运行。标准来源为 calc.html，平台接口使用 Win32 Unicode 版本。
- 读取走 VFS，选中文件挂成明确的只读条目；导出/复制仅允许 save:/mem: 或播放器目录内路径。
  拒绝原版 Desktop/MyDocuments 写入扩展是项目约束。可信等级：**明确的播放器策略**。
- `--inactive project` 读取 LPB Flag3，LPR 项目沿用 Setting.StopOnDeactive，来源 COMP-KIT-02。
  字段接线及显式覆盖自动测试通过，真实失焦冻结沿用 REL-M2 实验。

### COMP-MIDI-01：原版 seek 追溯非 note 事件

- `19E3C4→D8290` 是位置 setter；`D7A78` 按毫秒找前驱事件。目标游标改变时先 `D77CC` 发各通道 `B0+n 7B 00`（CC123）。
  向前从当前游标、向后从 0 处理至目标游标前，跳过 event kind 1/2（Note On/Off）；其余走 `D7D40`，包括 program、CC、pitch bend、SysEx、tempo。
  kind 8 的系统消息后 Sleep(10)，最后更新 timeGetTime 并恢复音序线程；无 PCM 重算或旧 note 重触发。
- 来源：指定 `p6_media_runtime` 会话反编译及 `D8290` 完整汇编复核；**目标软件路径确认**。
  CC123 是否仍有 sustain/release 尾音取决于设备，听感交 MIDI-M2。
- 播放器以精确请求帧为界，从默认状态重建 controller，不追溯 notes/效果。与原版前驱游标/保留设备残态有细微差异，
  但结果不再取决于 seek 历史，首次深层恢复也不必合成已跳过的整曲。

### COMP-MIDI-02：播放 reset、暂停与循环

- `19E114` 的 Play 路径打开设备后调用 `D8C2C`，长消息是 `1C3C88` 的六字节 **F0 7E 7F 09 01 F7（GM System On）**。
  不是 GS reset；文件自带 SysEx 通过 `D7D40→D8090→D7FEC` 转发。
- `19E1BC` 记下毫秒位置，再经 `D8430` 停止音序、Sleep(1)、发 16 通道 CC123；恢复经 Play 和保存位置路径进入。
  `D7BC7..D7BFC` 普通循环只发 CC123、游标回 0、时钟回首事件；不发 CC121、GM reset 或恢复已发声 note。
- 来源：以上指定 IDA 主链、既有 COMP-FX-04；**确认**。播放器正常循环为首次 PCM 段重复、暂停留窗口，
  不宣称已经复制原设备残态；恢复/踏板差异列在 MIDI-M2。

### COMP-MIDI-03：音量与淡变经 CC7 缩放

- `19E478` 保存内部 volume，计算 `volume / 100 + 100`（内部约 -10000..0）并调用 `D85D0(controller=7)`；
  后者设置 16 通道的 scale，再由 `D84D8` 输出 `原始CC值 × scale / 100`。曲内 CC7 经 `D7D40` 先写原值表，再缩放发送。
  淡变改变此 volume setter，发出的都是离散整数 CC7，不是 `midiOutSetVolume` 或额外 master-volume SysEx。
- 来源：`19E478/D85D0/D84D8`、winmm import/调用点；**确认**。MIDI 文件自己的 SysEx 仍可改变设备主音量。
  播放器继续用 PCM 线性 gain/fade，CC7 的非线性增益曲线/量化与原版未逐样本等同。

### COMP-MIDI-04：MidiPort 在管理器与状态变量中的存储

- 原生 manager `+18h` 存 UI 端口序号，0 为 `MIDI マッパー`；调用 midiOutOpen 时减一成为 MIDI_MAPPER(-1)。
  `@MidiPort` 是名称：系统变量 setter `178F18` case45 → `19E7E4` 在 manager `+14h` 的列表找名 → `19E824` 改序号；
  切换已打开设备时暂停、关旧端口、开新端口，再追溯原位置。构造 `19E4B8` 默认序号 0。
- 官方两份小说系统 `システムメニュー/オプションMIDI選択時.lsc` 保存
  `ステータスMIDIポート = @MidiPort`，`START.lsc` 非空时写回 `@MidiPort`。
  这是 LPB 初始化的状态变量，随 **STATUSSAVEDATA** 持久化（COMP-SAVE-02），不是普通 slot 的 MIDI 设备字段。
- 来源：上述 IDA、官方 LiveMakerB104 解码文本及 LPB 状态设置；**确认**。证据摘录 `tmp/p6-midi/midiport-{decoded,lpb}.txt`。
  Player 的音色库选择属于宿主配置；现有 VM 的端口变量兼容占位不实际连接硬件 MIDI，非默认设备交 MIDI-M3。

### COMP-MIDI-05：系统 DLS 音源和效果是兼容策略

- Windows `gm.dls` 只读转内存 SF2，235 乐器含 GM128/9鼓组，本机解析和合成非静音确认。
  region、wave、EG1/EG2、LFO、声像、衰减、键/力度缩放的支持及近似详见 [`audio.md`](design/audio.md#p6-midi)。
- winmm Microsoft GS Wavetable Synth 无 CC91/93 效果的依据是 [外部实验](https://zumi.neocities.org/stuff/msgs/)，
  **中等可信度**，本机听感尚待 MIDI-M1。DLS profile 关闭 MeltySynth reverb/chorus，用户 SF2 保留默认效果。
  同一采样库不等于同一合成器；不宣称原版与 Player 波形/设备完全一致。

### COMP-VIS-01：粒子动态表达式、模式和排空

- 官方graphic.html定义NONE/SNOW/STAR/FLUFF/TWISTER及三实参数；DELAY/APPEARX/APPEARY每次发射重新求值。
- IDA `12BA64`验证三个Parser及2ms最小延时，`12BCA8`验证DURATION到期停止发射并等池清空。
  `12AA84/12AF90`给出四种运动、随机初始化与边界消亡。
- 可信等级：接口/Parser/生命周期**确认**；重实现的扰动、TWISTER缩放/深度及大步取整**近似**。
- VM种子派生独立LCG，序列算法由`12CC4/12CDC`确认；不消耗剧情随机流是播放器设计。

### COMP-VIS-02：火焰固定时钟和缓冲扩散

- `129A58`40ms门、`129B5C`冷却场、`129CA8`四邻域扩散与底部热源、`129EF0`1024项表。
  80位常量原字节确认为1.2825、4.2175、0.05；公式及地址见particles.md。
- 可信等级：时钟/表/缓冲结构**确认**，当前九节点调色板与透明阈值**近似**；未做原版动态像素对照。
- Fire轨四缩放字段顺序由`150048/150094/1500E0`确认并同步更正COP映射，合成及GPU覆盖。

### COMP-VIS-03：Memo、MapImg、Wave

- 官方interface.html定义Memo为多行输入、MapImg为命名矩形/椭圆/多边形选择图；graphic.html定义Wave作用子层。
- `128558`确认地图流及包含右下端、WINDING；`132470`确认TMemo；`12A42C/12A724`确认Wave默认10/200/2000和逐行正弦。
- 可信等级：上述结构/单位**确认**；VCL边框、精确行高、真实IME及变形后的输入坐标**待实机对照**。
- 事件参数名字/索引来自手册，保存器`12BF30/12A260/129474`交叉验证原生属性；精确模拟状态留companion。
- `128558`的读取链在当前样例中明确为：先从资源流读取i32区域数量；每项读取i32字节长度、按游戏编码读取名字，
  再读u8形状。形状0/1读取四个i32矩形边界并向右下各加1交给GDI，其他形状读取i32点数和XY对，
  以`CreatePolygonRgn(..., WINDING)`建立区域。它是普通地图资源流，不是GAL或带扩展名猜测的文本文件；官方模板只确认属性行，
  在已提供的样例/官方资源树中没有找到可直接对照的真实`.map`实例。
- KIT6 默认页将`PR_ONMAPIN`、`PR_ONMAPOUT`、`PR_ONSELECT`直接写入`MapImgNew`，并保留悬停图；冒烟包另含大矩形、短名称、
  UTF-8名称和仅SELECT四个设备级移动/点击探针。Player 的 map 命中仍由同一几何定义验证；原版是否接受各资源/属性组合以这些
  `MAPIN`/`SELECT`日志和窗口证据判读，不能只以地图图片显示作为成功标准。

### COMP-VIS-04：BLURSPAN与BLURDELAY的精确含义

- `1810FC→124E78`写BLURSPAN到+10C；`181111→124F2C`写BLURDELAY到+110。
  `124A24`以+10C毫秒为生成间隔，`121F9C`以+110作残像寿命，初始Alpha强度减半，`1220A8`线性渐隐后删除。
- 可信等级：编号、单位及渐隐**确认**；Cinema随机访问的历史重求、普通图像宿主帧采样和128条上限是播放器策略。
  slot15的8/40不能按相反单位解读。原版只在图像/pose变化时生成，当前稠密宿主采样仍需外观统计对照。

### COMP-STEP4-SAVE：v200 续行与 v202 原生回读（2026-11-21）

- **已确认**（原版槽、LSB 和 IDA）：`Project.Frames` 才是待 pop 的 caller；`BaseFrame` 是上次 pop 的临时对象。每个 caller 带 callee 的结果类型/值。挂起 TextIns 的 `live100.Flag0` 是 Wait，和 StopEvent 分开；Mes 的 OnNotify 字符串和 TpWord `+80h` 事件开关都要保存。原生队列记录的事件号比 LSB 属性号小一，level=0 才是尚未调度。已执行的回调不能从队列再派一次。
- **已确认**：原版历史格式存的是脚本/字形范围；打开历史才需要展开。源变量先用范围里的 `name=value` 缓存；求源表达式失败时只略过该次展开。旧原版重存的普通/真结局第二格均能在新版继续播放正文。
- **已确认**（Cinema slot33 原生字节往返）：v201 起历史多四个 i32；v202 的 LCM/LMT 覆盖按素材的轨数，各写一个属性列表，无总轨数。值按 COP 为 i32/u8/f64/CP932 串。两个实例各自拥有覆盖；没有素材不能猜轨数。支持已验证的快照 138、200、202。
- **原版限制，判别待实机**：v200 非空 PushVar 分支的流复制吃到 EOF，之后还有普通 DB 要读；VM 保留两者。原版错误窗是通用读档错误，不单凭它判断原因。中章地图在确认动画中取的旧槽也有原版表达能力限制：PrevMenu 存可用/可见/选择标志，不存进行中的确认动画。

### COMP-STEP4-INPUT：选区、Memo 与设备点击

- **已确认**（手册 `interface.html#memo`、构造器、原版空闲/溢出图）：Memo 使用常驻竖槽，未溢出时禁用；不依赖某个脚本属性。Player 保留滚动位置；拖选/IME 预编辑不提交空串，只有提交、显式替换或删除才改变正文。
- **已确认**（`input/18`、`repeat-selection/26` 的设备日志、IDA）：PrevMenu 的左键参数是逻辑鼠标减组件绝对位置；可用项的二次按下先结束旧动画，匹配释放才确认。旧 SELECT 仍活动时新的同类 SELECT 被抑制，新项的动画/END 不被抑制。Button 在这组设备操作只发进出和 NOTIFY，不产生左键 down/up 回调。
- 对照日志、未决情形、原版继续执行的判据见[第一轮记录](research/p6-step4.md)。

### P6-STEP4B 原版回传补证

- 原生声音保存的 `PlayState` **不是布尔值**。样例 VA `135258/135384`、真槽24（332 ms，模式0）及官方 media 手册确认常规播放、暂停/位置和读档回卷、静音；淡变中途的包络细节仍不主张逐样本一致。Cinema 的循环位在 `+D0h`，不能只写入 Player 附加项。证据及复核入口见 [第二轮实测](research/p6-step4b.md#73566ba-原版复测与第二轮修订)。
- 实机 slot18/53 均确认父几何截断绘制；嵌套显式 clip 的**输入**需用正确的画布坐标再次测量，上一包53没有 B 通知。

### COMP-STEP4D：Memo 冷读和官方场景回想

- **已确认（v200 原生读写例程、两轮实机槽 36 和早期截图）**：Memo 的原生记录保存正文和控件属性，没有 caret、选择端点或视口滚动字段。原版冷读时从文本开头显示。Player 用与原生槽哈希绑定的附加项保存 UTF-16 caret/anchor 和像素滚动；点未启用键盘的 Button 不应抢走 Memo 焦点。Edit/Memo 的键盘 getter 恒真，与原生 `+A1h` 的存储值分开；暂停不可聚焦，只读仍可选择。`PR_SCROLLY` 不是此控件的原生存档字段。
- **已确认（官方 mes-control LSB、用户页面记录、无头对照）**：标题「シーン回想」第一页第三项在 `0000001B(10)` 的 13 页后按回想号条件走 `(11→49→50 Exit)` 返回列表。按住 Ctrl 与逐页点进走同一出口；「シナリオ回想」是另一套履历 UI。该结论针对这个条目；原版快进耗时未作实机比较。
- [场景路径、截图时间和最小原版对照](research/p6-step4d.md)。
