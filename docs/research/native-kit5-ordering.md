# P6-KIT5：兄弟排序、样例影响与 probe v3

2026-11-15，Phase A，基于 `392f02f`。目标为 `tmp/Game_runtime.exe`，SHA-256
`6adbac5809bf3decb748de13f6b2f55764ca7641c42cbb735eeb2cfc1598ef79`，ImageBase `10000h`。
本轮使用只读 PE/Capstone；未开启 IDA 会话。证据根：工作区 `tmp/p6-kit5/`。

**Phase B更新**：用户`probe-238c01b/results-20261115-132802285`确认Z1/Z2全绿、Z3三个阶段与surface、
automatic棋盘及main菜单全部符合预测，前三页LiveLog到Terminate。协调者已合入`238c01b`并授权全kit重建。
Menu无Width时原版自动扩宽/无滚动条，与Player有独立尺寸差异，追踪为COMP-MENU-AUTO-01。

## 1. 静态结论与置信度

| 问题 | 结论、证据 VA | 置信度 |
|---|---|---|
| 同父容器/插入 | 控件 `+3Ch` 为 TList；`16C974 → 20B38` 追加到 Count 位置。`16C7E8` 换父先从旧父移除，再追加新父并调用 VMT `+6B4` 排序 | 确认 |
| 普通比较键 | `16CE48` 比较器普通分支 `16D037..16D047` 为 `(+10h + +14h)` 之差；分别为公开优先级及内部偏移 | 确认 |
| 平局/大小写 | `16D065 → 18824`，`repe cmpsb` 后 `movzx` 比较首个不等字节；相同前缀比较长度。区分大小写，没有 locale/CompareString/AnsiCompareText 调用 | 确认 |
| 日文 | 原生 AnsiString 存储 CP932；按无符号字节比较，不把双字节解成 Unicode。`愛=88 A4 < 悪=88 AB`；`あ=82 A0 < ア=83 41`；ASCII `Z < _ < a < z` | 确认 |
| 绘制 | `16CB58..16CC6F` 从子列表 0 到末尾递归，后绘制者在上；子树整体处于父对象层级，孩子的大 priority 不能越过父亲的后继兄弟 | 确认 |
| 鼠标命中 | `16CDB0..16CE3B` 从末尾向 0，首个有效几何命中即返回 | 确认；不据此扩大祖先 clip/alpha 命中契约 |
| 稳定性 | `16D0A4 → 20FF8 → 20F74` 为交换式 QuickSort，不稳定。普通唯一名字消除了常规相等键；极端 i32 相减溢出没有纳入实现 | 确认 |
| 删除/重建 | 移除后重新追加并重排；名字和 priority 相同就回到同一相对名序，不因“最后创建”盖住其他兄弟 | 确认 |
| 改 priority | `16A8D8`：值不同才写 `+10h`、清 `+14h`、排序父列表并失效；相同整数值提前返回 | 确认 |
| 改名 | `16DA58..16DBBF` 保留冲突对象并写名字，没有重排；直到下一次追加/换父/改变 priority 才采用新名字 | 确认 |
| 表/裏画面 | BACKSURFACE 是另一棵父树；按相同列表机制排序，Flip 转移后重新挂父。用户Probe Z3已确认下方绿→红且保持，前台三格继续存在 | 确认本探针路径 |
| Box/Img/Caption/Menu 空优先级 | 构造链分别为 `120EF0`、`124F44 → 122464`、`12D4B4`、`13DF14 → 13A5BC`，保留零初始化。`1904BE..1904CE` 的空解析器默认 0；nil 不调用 setter，仍为构造初值 0 | 确认这四类；没有“Box 类总在最上面”的普通分支 |

汇编文件：`sibling-comparator.asm.txt`、`name-compare.asm.txt`、`control-base.asm.txt`、
`list-append.asm.txt`、`list-sort.asm.txt`、`priority-setter-confirmed.asm.txt`、`control-order.asm.txt`、
`ctor-*.txt`、`caption-constructor.asm.txt`、`component-defaults.asm.txt`。

### 内部对象边界

比较器不是对一切对象都只比较公开 priority：

- `TLiveBlurImage`（VMT `112B10`，普通 `TLiveImage` 不是其子类）有宿主 `+168h` 的专门处理。
- 保留名 `01 01`（`1C511C → 1BA2B4 → 73D30`）及 `01` 前缀走前置分支。
- `16A910` 写内部偏移 `+14h` 并重排。已定位的调用包括菜单项序号 `136DFE/138491`、
  Cinema/动作路径 `1493F5` 从 `[edi+18h]` 取值、清理 `1717ED`。
- 内部动画字段的完整映射没有在本轮推广为普通 SceneGraph 属性。Cinema/menu/trail 保留专用图元排序。
  普通脚本组件（尤其此次 Z1 的四类）的名称 tie-break 有直接证据，可以独立修复。

用户 v2 的两种创建顺序均显示 `sample_image` 覆盖 `our_image`；`stage` 同优先级盖住
`menu/old/new`，与此规则相符。v3 进一步区分类型、名字字节、重建、改优先级和父树。

## 2. Player 实现

`SceneGraph.Children` 按公开 priority 和缓存的 CP932 名字键排列，所有普通绘制与反向鼠标命中共用该顺序。
名字的“当前编码键”和“上次排序键”分开：单独 Rename 保留旧位置；追加、换父或不同 priority 刷新同父键。
现有对象查找的大小写规则、属性动画的更新顺序与绘制 tie-break 分属不同语义。
Unicode-only 名称使用显式、区域无关的 Player 扩展键，见 `SceneNameOrder`；不声称原版支持这些名字。

测试覆盖 ASCII/大小写/下划线、CP932 汉字、短前缀、删除重建、动态 priority、改名、换父/表裏、
父子边界、Unicode 扩展以及真正的 `ScenePresenter` 绘制/命中一致性。

## 3. 合成页审计

- 支持编辑器 `PR_PRIORITY` 的可视构造统一给出递增显式值，`stage=-100000`；
  `default_probe` 保留省略字段，每次删除后才建立下一个。
- Edit/Memo 的观察行不含 priority：它们仍是 stage 子对象，`host-functions` 的两者上下分离，
  其余页面只有一个同类窗口控件。不会引入同优先级重叠窗口控件。
- root 转场 `old/new` 显式分层，BACKSURFACE 的 new 经 Flip 后仍有显式层级；
  粒子、标题、菜单、Caption 和控制按钮也经相同构造器分层。LCM/LPM 内部图元沿用各自轨道/项目结构。
- Menu 不再构造 Width/Height；PrevMenuNew 的鼠标回调改用创建后的 SetProp。
  Timer 不再构造 Parent，第一阶段结束显式 ObjDel `visual_tick`。
  Cinema 去掉 ZoomX/Y，改用原生尺寸、`200×180` 裁剪，保持四格实验分离。

`editor-component-rows.json` 是 261 个样例 LSB 头与 172 个官方源表的属性并集，24 行已独立逐位复核。
除 MesNew 多出 `PR_PADDINGLEFT/PR_PADDING_RIGHT`，与 KIT4 规范行相同。合成生成器和独立
`check-kit.py` / `audit-native-lsb.py` 均拒绝行外属性；通用 LSC 作者扩展仍保留。

独立 root 重叠检查覆盖 literal Box/Img/Caption/Menu，读取 GAL 尺寸、估算文本矩形，忽略明确不可见对象；
动态表达式、控制流、跨页生命周期、透明像素不被当作精确静态判定。
`audit-acceptance.json` 列出 **105 个生成页**、每个显式层、defaults 和窗口控件例外；
旧 v2 输入产生 **13 条预期拒绝**，包含全部六个越界字段以及 `stage/menu`、`stage/old` 重叠。
新五个归档的 **213 份 LSB** 独立往返、完整行、行外字段、root 重叠及日志附件检查全部通过。

### Player 基线逐项归因

矩阵见 `baselines/`：before=旧 Player/旧源码，authored=旧 Player/新源码，
fixed=新 Player/新源码，order-only=新 Player/旧源码。

| 比较 | 结果与解释 |
|---|---|
| 自动全程 before→authored | 19,164 个 `vk_` 观测值全部相同；59 张逻辑截图仅 `repeat-modes-3000.gal` 改变 1,818 像素。它们在两个 repeat Cinema 格的底边外，来自新增 200×180 clip。ZoomX/Y 原先在 Player 的 Cinema 路径中不作用于这些图元，删字段本身没有额外像素变化 |
| 自动全程 authored→fixed | 19,164 值、59 图全部相同；显式层级消除了普通兄弟平局依赖 |
| 自动 3s/6s/13s GPU | before→authored→fixed 均完全相同；order-only 各有 256,000 个棋盘像素被 stage 盖住，重现 v2 的遮挡形态 |
| 主菜单 1s before→authored | 10,093 像素变化：去掉行外 Width=600 后 Player 使用默认宽 220，右侧滚动条左移，长标签裁短；项目仍可见。authored→fixed 像素完全相同 |
| 主菜单 order-only | 25,624 菜单像素消失，只留标题；与 v2 用户截图方向一致 |
| PrevMenu 回调、Timer | 回调在同批 NotUpdate 命令中用 SetProp 赋值；Timer 在第一阶段后显式结束生命周期。自动观测值及回调/交互测试通过，没有增加一帧等待 |

这些是源码修正和排序修正的分开比较；没有以新基线“接受”不明差异。

## 4. 实际样例场景调查

外部 `harness/Survey.cs` 通过 `GameOptions.FrameObserver` 读取既有 18 场景（含重启阶段）和
6M trace 的 VM 状态，共 **71,370 帧**。筛选同父、同 priority、名字序与创建序相反、祖先可见、
非零 alpha、资源存在且屏幕内矩形相交；控件优先采用 Presenter 命中边界。
`sample-impact.json` 保留首次时间、创建 PC/源行、名称、资源、矩形、输入状态和出现路线。

以下 PC 为零基指令号，源行采用 LSB 原始 LineNumber。共同前缀 `N=ノベルシステム\\メッセージボックス\\`。

| 游戏/路线 | 名称、priority，旧顶层→新顶层 | 创建页/行 | 几何候选复核 |
|---|---|---|---|
| 样例所有已跑路线与 trace | `背景 / 情景`，3：情景→背景 | `Nイベント.lsb` PC224/行234 | `背景ベース.gal` 的透明开孔完全容纳 `(36,36,390,390)`；非透明交集0，无像素变化 |
| corrupt / normal / true / save-matrix | 同上，10；情景资源分别为町06室内G、町25兵営A、山中12廃墟村A | 情景 PC79/行87 或 PC224/行234；背景 PC224/行234 | 同一透明开孔，三个资源交集均0 |
| sample-ending-corrupt，13,376ms | `サポート / NPC3`，110：NPC3→サポート | 均 `Nイベント.lsb` PC224/行234；观察位置 PC269/行277 | 两源非透明交集9,609像素，交换合成有差异；界限 `(438,241)..(531,508)` |
| sample-ending-corrupt，13,728ms | `NPC3 / NPC2`，110：NPC2→NPC3 | 同上 | 非透明交集11,383像素，交换合成有差异；界限 `(174,194)..(257,600)` |
| 官方 ending-long/short/save-matrix/story | `メッセージボックスコントロール / メッセージボックスバー`，0：control→bar | `メッセージボックス作成.lsb` 行10/9 | 首次处于非输入状态；PrevMenu 容器大矩形是候选，不能等同可见控件像素交集 |
| 官方 ending-short | `メッセージカーソル / メッセージカーソル_2`，1101：新→保留副本 | `N終了.lsb` PC19/行19 | 两次创建身份；同源同位18×18图，交集324像素但交换合成无差异 |
| 官方 save-matrix | `選択メニュー / 選択メニュー_2`，10000：新→保留副本 | `ノベルシステム\\プレビューメニュー\\■選択実行.lsb` PC17/行27 | 返回标题过程出现两份菜单；需区分容器几何、动画和输入候选 |

样例的这三组名字在记录时均 `PR_IGNOREMOUSE=1`，已确认的两组实际图像重叠是绘制影响。
这是已跑路线覆盖结果，不能推出其它路线没有同类对象。

`pixel-survey/`对corrupt、官方ending-short/save-matrix作针对性复核：在同一VM状态把排序键临时
改为创建序、调用Player离屏截图、再立即恢复，比较整幅逻辑画面。13,376ms相差236像素，
13,728ms相差11,531像素（包含仍存在的前一对）；其余8次首次候选比较均为0。
首次相遇时Flip进度为0，截图比较的是当前逻辑场景，不是宿主转场混合后的窗口画面。
所有候选帧中没有同时可接收鼠标的两个兄弟；详细计数在`pixel-summary.json`。

### 场景路线比较

与协调者 `tmp/coord/merge-392f02f/scenarios` 对照：18/18 场景、35 个阶段通过；
34 阶段的每步名称/状态/时间/脚本位置完全相同。唯一时间变化为 official-save-matrix 第13步
`はじめから`：旧 13,984ms，新 14,016ms，后续整体延后32ms，最终多24条空闲指令。
其时保留的 `選択メニュー_2` 排在新菜单上面，场景工具按名称找最后一个候选并要求真实 HitTest 命中，
因此等该过渡候选消失再点击；路线、选择项和所有后续断言相同。六个 restart 阶段也一致。
逐步记录：`scenario-comparison.json`；固定时点图片比较：`image-comparison.json`。
最终`scenarios-accepted/`与生产Player使用相同InvariantGlobalization配置，129张固定截图全部一致；
NPC的上述短时重叠发生在这些固定截图之间，已由逐帧调查和针对性截图捕获。

## 5. Probe v3

五项共57.5秒场景时间，加启动/两题回答约一分钟。所有 native 归档含 LiveLog、command-map；
前三页自动截图，无问题；automatic/main 各一题。生成器 `verification/Generate-OrderingProbes.py`。

| 页 | 预期 |
|---|---|
| Z1 classes（5s） | 四类六种配对、双向角色共12格；先建绿色 z、后建红色 a。绿色覆盖区域在上，Caption 在红底显示绿色 MMMM；Menu 按自身文本尺寸显示绿色矩形，不要求填满整格 |
| Z2 names（5s） | 八格全绿：z>a、a>Z、a>_、_>Z、悪>愛、ア>あ、aa>a、sample_image>our_image |
| Z3 dynamic（7.5s） | 上排 GGG→GRG→GGG；第一格删除重建红对象仍绿，第二格升/降 priority，第三格高 priority 孩子不能穿透父层；下方 BACKSURFACE+Flip 绿→红并保持 |
| automatic-full（20s） | 前20秒看见棋盘格与转场 |
| main-full（20s） | 菜单项目可见，只观察 |

打包和最终验收见 [Phase A 验收](../verification/acceptance-kit5.md)。原生 v3 已由用户确认；
完整kit重建与基线记录见 [Phase B 验收](../verification/acceptance-kit5-phase-b.md)。
