# Phase 4：媒体、截图、输入与动态资源

日期：2026-11-14；实现基线 `main@02997bb`（含 P2-INT），已合入研究分支。数字属性均为零基运行时 ID。
来源约定见 [总索引](../phase4-semantics.md)；本轮新原生地址来自专用 PE 的离线 x86 静态复核。

## 1. 媒体生命周期及样例优先级

### P4-M01：已实现的声音契约（确认）

**已实现**：Sound 的 COUNT/INDEX/OGG-WAV REPEATPOS 均为毫秒；音量 0–1000、BALANCE -10000…10000；
暂停、seek、循环位置、淡入/淡出、实际 PCM 消耗与虚拟时钟由 `MixerAudioHost` 接入。
直接引用 COMP-INT-01 和 [Player 设计](../../design/player.md)，不重复开展单位研究。

手册 `media.html:832–850` 补充对外生命周期：

| 操作 | 契约 / 样例用法 |
| --- | --- |
| `MediaPlay(Target)` | 已创建的 Movie **或 Sound** 从头重放，不是 resume。8 条样例用于文字音、暂停/点击音、菜单 hover/选择音、历史滚动音 |
| `MovieStop(Target,Time,Wait,StopEvent)` | 名称虽为 MovieStop，实际停止并**销毁** Movie/Sound；Time 为淡出 ms，0 立即；Wait 等销毁；StopEvent 在停止处理期间禁止事件 |
| 非循环自然完成 | Sound 无声停止；`ONPLAYEND` 仅在 REPEAT=false 且 AUTOSCRAP=false 时发生 |
| AUTOSCRAP | 非循环自然结束销毁；不再发普通完成事件；脚本需区别“对象消失”与 PLAYING=false |

21 条 MovieStop 中，BGM/BGM2/VOICE/VOICE2/SE/SE2/効果音为主要目标。正文点击有 50ms、Wait=true 的停语音路径，
场景切换多为 1000ms、Wait=false；不能因为没有实际视频素材就忽略这条 opcode。
出处：261 个 LSB 的指令普查，明细保存在工作区 `tmp/p4-research/commands.json`（确认静态数据）。
停止时间与 Wait 已实现；不据此声称所有自然结束/对象删除/事件重入的边界已经原版动态对照。

### P4-M02：Movie 的可实施最小契约（确认手册；执行覆盖待验证）

- Movie 是 `LT_VIDEO=16` 的可视媒体，使用 NAME/PARENT/SOURCE、位置/zoom/angle/alpha/clip、VOLUME/REPEAT、
  INDEX、VISIBLE、PAUSED/ANIPAUSED、AUTOSCRAP、REWINDONLOAD/MUTEONLOAD 和通用输入事件。
- `OVERLAY=150` 为真时手册明确视频最前、不能与其它图像合成、旋转或 alpha；非 overlay 才能进入一般合成。
  现代宿主若统一纹理化，应把 overlay 的差异列为兼容策略，不要把这个标志误当作“是否显示”。
- 非循环且不销毁时保持末帧；普通完成事件与自动销毁互斥。淡入 `DELAY=26` 改的是音量，不是延后出现。
- `MediaPlay` 重播与 `MovieStop` 停止/销毁同上。Movie 的实际视频后端、码流时间基和 overlay 截图覆盖尚未恢复；
  COMP-INT-01 对 **Sound** 的确认不直接变成所有视频解码后端的证明。

出处：`media.html:15–484`、`840–850`（确认）。

样例唯一创建位于 `ノベルシステム/メッセージボックス/イベント.lsb:643 [pc623]` 的 PLAYMOVIE 分支：
先以 VISIBLE=false、ANIPAUSED=true、IGNOREMOUSE=1 建名为“ムービー”的组件，后续脚本设置位置并开始显示/播放。
全部 **30,706** 个 TpWord 事件中没有 PLAYMOVIE 或 STOPMOVIE；这是“模板有能力、当前静态事件语料无调用”的证据，
不是对任意动态 Calc/Call 路径的不可达证明。当前 Player 只有 Movie 场景占位，尚无实际视频解码/时钟。

**实现建议**：本样例优先补完整 Sound 状态和控件；真正 Movie 后端作为独立的后续功能。
接口宜输出当前视频帧、毫秒位置、结束状态，并接受 pause/seek/restart；音视频同步及缺失码流回退另行确定。

### P4-M03：MIDI 主链与 CC111 假设冲突（主链操作确认；整体判断较可信）

已有 COMP-MEDIA-02 的数据普查仍有效：43/46 个 MIDI 含 CC111，两个文件多标记。
**当前实现** `FirstCc111` 是暂定策略，不能因素材有标记就标作原版规则。

新增原生链路：

1. `TMidiItem` 播放 `19E114 → D8290`；更新 `D7AD4` 处理毫秒事件表。
2. `D7BC7..D7BFC` 的普通 repeat 分支调用 `D77CC`，将事件游标 `+23C` 设 **0**，
   播放位置 `+24C` 设为**首事件时间**。这条分支循环整条事件序列，且会跳过首事件之前的静音间隔。
3. `D77CC` 对 16 通道发 `B0+channel, 7B, 00`，即 **CC123 All Notes Off**；不是 CC121 Reset All Controllers。
4. `D7D40` 对全部 ControlChange 写 `channel×128+controller` 状态表，再交 `D84D8` 输出。
   已查 MIDI 区间 `D5C00..D9500` 没有 CC111 的常量比较，主路径没有读它来改循环起点。
5. `D8290` seek 正向重放非 note 事件，跳过 note-on/off；回退 seek 先把游标设 0 再重放。
   原生通过事件重建设备状态，不等价于循环离线合成后的一段 PCM。
6. 同一更新器还有 `D7E88` 的 `TLoops(+238)` 跳转路径；加载时清空列表。
   已查主链未找到以 CC111 填充列表的证据，仍需追完所有写入者/回调，才能对整个后端作否定结论。

因此“该主链普通 repeat 是回首事件”**确认**；“本目标 Sound MIDI 一律不使用 CC111”只到**较可信**。
不把“未见常量”单独作为证明，不宣布所有历史版本/后端都不支持 CC111。
建议协调者在复核完整调用链后选择 WholeFile 或保留显式策略开关；本研究未改音频默认策略。

最小对照设计：单轨 2s 前奏、CC111、另一音色主段；另作两标记文件和首事件时间非零文件。
在实际重复后记录回跳位置与发送事件，区分首标记、末标记、首事件、文件零点；附 sustain/CC7/程序切换验证状态。
本轮没有运行原版或声卡实验。

### P4-M04：OGG 标签继续保持未决

COMP-MEDIA-02 / [音频设计](../../design/audio.md) 已确认唯一标签样本 `DS-ba12o.ogg` 的
`LOOPSTART=658432`、`LOOPLENGTH=40840448`，后者超出 PCM 长度。
EXE 中没有 LOOPSTART/LOOPEND/LOOPLENGTH 字符串，但 `TOggItem` 委托 live.dll；字符串缺席不足以否定 DLL 的标签解析。
本任务未分析另一代理的 DLL 会话。**已实现**：默认显式 RepeatPos；标签扩展验证有效帧区间后才采用。
标签是否原生读取、单位和越界容错仍为**推测/待验证**，不能复用 MIDI CC111 的处理来推定。

## 2. SaveScreen 与缩略图

### P4-S01：签名、表面与输出（确认）

`SaveScreen(name, width=0, height=0, back=false, deleteMode=0) -> bool`

- name：手册限制 `.gal`、不带目录；`mem:` 为会话内资源，`save:` 为 save.dat 资源。
- width/height **各自**为 0 时使用对应原尺寸；不是“任意为零就保持原宽高比”。
  本目标在代入后任意尺寸 ≤0 则结束失败（`185E38..185EA8`）。
- back：选择表或裏的游戏逻辑合成面；不包含桌面、窗口框或保持宽高比的黑边。
- deleteMode：0 不删，1 退出删除，2 卸载删除。手册定义确认；跨平台卸载语义尚无实现。
- 截图成功是资源可立即读取；`mem:` 不自动归入 slot。持久化键/caption 沿用 COMP-SAVE-04，
  `GetSaveCaption(slot)` 读 slot 首 caption，与截图像素/文件名无隐式绑定。

出处：`calc.html:3130–3138`，原生 `185D49..1860C0`；现有存档研究的资源键证据。

原生细节：`185D49..185E38` 建单帧 24bpp 图，选择当前表面索引或异或 1 的裏面，
先强制绘制再 BitBlt；`185E38..185EC7` 判目标尺寸并重采样；
`185FAF/18609A → D4F68` 写 GaleX200，传 **CompType=1、CompLevel=70**。
GAL 的 1 是 raw planes，2 才是 JPEG；不能见“70”就声称原生截图有损 JPEG。
原版重采样的具体滤波核尚未复核。

**已实现**：`RendererScreenCapture` 按指定表/裏回读、去黑边、缩放；`SaveScreen` 用 `GalEncoder` 写 VFS；
mem/save 图像内容摘要用于缓存失效。现有编码为无损 zlib + 独立 alpha，不是原生同字节编码，
但格式合法；不需要仅为复制原版压缩选项而重写编码器。最近邻缩放是当前策略；第五参数当前未接入。

### P4-S02：样例截图工作流（确认静态用法）

8 处调用全写 `mem:`：4 个全屏工作图、4 个缩略图。
`ノベルシステム/■サムネイル作成.lsb:0–2` 的 `cx/cy=屏幕宽高×0.25`，样例即 **200×150**。
保存菜单先拍摄正文，再搭建覆盖 UI；不能延后到菜单全部生成之后才取缩略图。
随后保存脚本显式 `CopyFile("mem:__savescr.gal","save:__savescr"++slot++".gal")`，
VF 键保留 `save:` 前缀；`mem:__workscr.gal` / `mem:screen.gal` 是返回/切换菜单使用的整屏工作图。

出处：`■サムネイル作成.lsb`、`■セーブ.lsb`、`システムメニュー/{初期化,セーブ,ロード}.lsb`、
`メッセージボックス/プレビューメニュー処理.lsb:121`；COMP-SAVE-04。
建议验证重点是调用时机、两个独立 0 尺寸、裏面截图和替换同名资源后的缓存，不重复搭建已存在的 IScreenCapture。

## 3. 输入契约与集成差额

### P4-I01：键码、电平、边沿与 repeat（确认）

脚本使用 Vkm/Windows 虚拟键号；Raylib 原始值不能直接传入。常用表：

| 键 | 号码 |
| --- | --- |
| Back / Tab / Enter | 8 / 9 / 13 |
| Shift / Ctrl / Alt / Esc / Space | 16 / 17 / 18 / 27 / 32 |
| PgUp / PgDn / End / Home | 33 / 34 / 35 / 36 |
| Left / Up / Right / Down | 37 / 38 / 39 / 40 |
| Insert / Delete | 45 / 46 |
| 数字 / A–Z / F1–F12 | 48–57 / 65–90 / 112–123 |
| WheelDown / WheelUp（引擎扩展键） | 256 / 257 |

`@KeyPush` 为按住电平，`@KeyClick` 为按下边沿，`@KeyRepeat` 为首次按下及按住后的周期脉冲。
`170E94/170EA4` 只读 +260/+460 的数组，没有“读取即消费”；不同脚本读同帧状态不应互相抢走事件。
`ONKEYDOWN/ONKEYUP/ONKEYREPEAT` 的 ParamStr 数组包含该次的全部键号；原生 `16E194` 遍历整个重复键列表，
不是只保留最后一个键。首次延时/重复周期数值、同帧多键顺序仍需核实。

出处：`calc.html:290–354`、`interface.html` 键盘事件、`const.html:25–169` 的 Vkm 表及样例 KeyRepeat[256/257]；
原生上述 getter/派发器。
各控件导航（Menu 不循环、PrevMenu 按文件顺序循环、Slider/Scrollbar 垂直方向相反、Button 用 repeat）见 [组件文档](components.md)。

### P4-I02：已实现与剩余职责（实现状态确认；精确原生捕获规则未决）

**已实现**：P2-INT 的同源矩形命中、hover、左右键/滚轮事件、Enter/Space 确认、虚拟键转换、
`IGNOREMOUSE=0…4` 穿透查找，沿用 COMP-INT-03。Win32 Unicode/IME 桥也已存在。

后续应在当前 `SceneInput` / `ScenePresenter` 上补：

1. KeyRepeat 按住定时脉冲；目前只把 PressedKeys 放入 repeated。滚轮还需写入 256/257 的脚本边沿/重复状态；
   仅派 ONWHEEL 不能满足正文 idle 的 KeyRepeat 查询。
2. `@ActiveCompo` 对应单活动组件（`calc.html:454–458`），HANDLEKEY 决定可处理键盘；
   控件获得/失去焦点分别派 ONFOCUSIN/OUT。当前广播释放事件给所有 HANDLEKEY 对象，尚非完整焦点路由。
3. 捕获 down 的 owner 后，up 交还该 owner；当前 up 重新命中。手册描述“该次按下后释放”，
   支持捕获模型，但拖出/拖回是否取消 notify、父级变化如何释放、暂停与销毁的边界仍待实验。
4. 组件状态更新与全局脚本推进共享同一输入快照。当前 `Activate` 可直接 AdvanceText，
   还会保留 KeyClick/LClick 供小说系统 idle 处理；应验证不会同一次输入揭示后又翻页。
   P2-INT 的确认功能已实现，但不能把所有脚本的自定义 PAUSE/等待逻辑都替换成 Player 自动推进。
5. Edit 用提交后的 Unicode 文本及独立组字显示；选择、光标、剪贴板和只读模式见组件文档。
   Escape 也可由脚本用于取消菜单/自动播放，宿主全局 Escape 退出应与游戏输入路由协调。

来源：上述手册、样例 `メッセージボックス/アイドル時.lsb`，以及 `d33281b` 的实际实现。
alpha mask、旋转采样、祖先 clip/paused 对命中的完整传播仍在组件文档的实验清单，不能标为原版确认。

## 4. 动态路径与缺失资源

### P4-R01：资源层和图像层具有不同失败契约（确认静态路径）

1. `197960` 的一般资源流读取：缓存 → 工程根散文件 → 归档 → 附加目录；最后抛出
   `%s:ファイルがありません`。通用读取失败不是“成功返回空流”。
2. 图像加载 `13F048` **先释放旧帧**，再以 `18EBF4` 检查资源可用性。
3. 可用性为 false 时 `13F184..13F204` 创建 **一帧 8×8** 占位，填零，透明色字段设 0，然后退出该分支。
   因而“保留上一张成功图”与原生路径矛盾。空图最终透明呈现及所有图形后端的像素行为为较可信，
   但释放旧图、8×8 和零填充本身确认。
4. `18EBF4 → 197750` 先查可用性；失败后 `79708` 沿目录逐级向上查 LPB 盘号。
   仅 disk>0 且扩展名不在排除表时才 `198608` 走换盘流程。样例 ProjectDirectory 为空，112 目录盘号全 0，
   因而这些缺图不会靠换盘恢复。目录/盘号格式沿用 COMP-VM-08。

这支持图像适配层的“记录源路径诊断并替换为空图”，不支持把所有脚本/音频/DB 的 VFS 失败都吞成空资源。
当前 `GameMediaCache.Image` 对缺文件返回 null 是已存在的回退；若需原生 WIDTH/HEIGHT/COUNT 一致，
仍需补 8×8 单帧元信息及对象旧图清理，避免只不绘制而保留旧的几何/帧状态。

### P4-R02：三个异常路径的具体来源（确认数据；替代规则不成立）

| 路径问题 | 来源和后续动作 | 实现建议 |
| --- | --- | --- |
| `コマンド/0.gal`，实际为 `00.gal` | `00000007.lsb:1195` 将数值 `立ち絵表示設定[42]` 经 IntToStr 拼接；1197–1198 随即隐藏该对象 | 不普遍给数字补零；保持原表达式结果，按缺图策略处理 |
| `runimage/グラフィック/キャラ/ダミー.gal` | `00000537.lsb:320–321` 是硬编码常量；实际资源在去掉 runimage 后的路径，工程无 runimage 目录 | 原生 EXE 未见 runimage 常量，已查资源链未见剥前缀；不能据素材相似擅自加全局别名 |
| `立ち【顔色】ダミー.gal` | `00000537.lsb:301–316` 将非空脸色“ダミー”拼接；普通/空/なし分支另选真实的 `グラフィック/キャラ/ダミー.gal` | 不把所有“ダミー”后缀偷偷指向同一图；保留分支差异和缺图诊断 |

这些是编译脚本行为，不是 CP932/UTF-8 解码造成的路径损坏。
要支持游戏特定修复，应使用显式资源覆盖/映射并记录来源；这属于兼容扩展，不冒充原生通用搜索规则。

**P4-FX追查补充**：这些缺图不是フィーナ眼睛/表情消失的根因。真正的`表情`层加载了`立ち【表情普】真面目.gal`/`考える.gal`，
但旧SceneGraph同名创建会删除旧对象，CHANGECG读取`表情_2`时得到X/Z=0。按原生`16DA58`保留旧对象并改名后，
两种表情在隐藏Player截图中恢复，三项缺图诊断仍在。实际轨迹中`顔色`的ダミー来自`000000FD.lsb pc65–68/line80–83`对旧SOURCE去路径/扩展名，
再由`00000537.lsb pc300/301`拼接写入另一个层；完整数据流和证据见[`effects.md`](../../design/effects.md)。

### P4-R03：LPM 背景与相对路径的边界（部分确认）

**已实现**：LPM 项资源以 LPM 所在目录解析；空 Path 项仍保留原编号。
三个工具栏 BGFile 指向越出工程根的旧工程参考路径；这足以否定“BGFile 必须加载成功”。
但原生 `10E28F..10E2B6` 读取 `BGFile`、经 `7A674` 与传入目录解析、存入列表 `+20`，
说明不能仅凭缺失就宣布它纯编辑器字段。P2-INT 当前忽略 BGFile 为可用策略，最终原生消费者仍未追完。
后续原版最小实验可给 LPM 指向一张明显背景，比较独立菜单与叠加菜单；此处未执行。
