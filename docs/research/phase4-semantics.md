# Phase 4 可实施语义参考（P4-R）

日期：2026-11-14。适用于当前样例 LV3 运行时、LSB v117；研究分支 `p4-research` 已合入
`main@02997bb`，包含 P2-INT `d33281b` 和随后源工程加载接入。所有“已实现”均指该基线的实际代码/已有验收记录。

## 1. 结论先读

1. **组件行为已有足够接口证据可实施**，但应补状态机而非只画贴图：Button 的 Notify/Clicked/PlayEnd、
   PrevMenu 的 selected/disabled/hover、Slider 的用户改值通知、Gauge 的损失尾条均不同。
2. **历史有页和像素两种单位**；`FormatHist(Name,Target)` 的 Name 是消息框、Target 是历史格式名。
   当前 `SetHistoryMaxCount` 错取第一个参数为容量，必须修正为 `(name,max)`。
3. **PropMotion 是独立毫秒对象**，首次更新抓初值、先求值再累加时间、INC/DEC 为原生 sine 公式。
   匿名 motion 仍执行；它与 LCM/LMT 时间轴的插值分母/结束条件不同。
4. **样例需要更多转场**：38 条直接 Flip 看似只用 NONE/FADE/BLINDV，动态 CG 事件实际覆盖 16 种非空效果。
   新增效果前先让 FlipState 传递 Param/Source/DifferenceOnly。
5. **缺图不能保留旧图**：原生图像层先清旧帧，再走 8×8 零填充占位；通用资源读取仍会报缺失。
   `0.gal→00.gal`、剥 `runimage`、脸色“ダミー”别名均无原生通用规则证据。
6. **P2-INT 已完成声音毫秒接口、基础菜单输入和表/裏截图**；这些只引用既有结论。
   新增 MIDI 主链证据与 FirstCc111 暂定策略冲突；brightness 仍有手册/目标运行时差异，须协调统一。

## 2. 阅读地图与当前增量

| 文档 | 可直接实施的内容 | 已实现部分 / 剩余重点 |
| --- | --- | --- |
| [组件、属性与输入](phase4/components.md) | 运行时属性 ID/类型/单位，Menu、Button、PrevMenu、Slider、Scrollbar、Gauge、Edit、Tile，默认值和事件 | 基础矩形命中、hover、确认键、zoom 已实现；补组/状态、mask、数值操作、方向键导航 |
| [历史、文本、已读与 PropMotion](phase4/text-history-motion.md) | 命名格式、像素历史、自动分页、文本等待、已读提交、精确 motion 公式 | 富文本呈现/Decorator/caret 已实现；补稳定分页、历史查询与已读时序 |
| [媒体、截图、输入与资源](phase4/media-input-resources.md) | Movie/媒体生命周期、CC111 边界、截图尺寸/编码、键盘脉冲/焦点、缺图与动态路径 | 声音 ms、MixerAudioHost、IScreenCapture 已实现；补原生差额与错误边界 |
| [Flip 与动态覆盖](phase4/transitions.md) | 39 个编号、参数、动态事件字段、16 种样例效果及代表输入 | 五种基础效果已实现；补参数链、12 种样例未覆盖效果并验证 DifferenceOnly |
| [逆向地标 §12](ida-landmarks.md#p4-research) | 新地址与复查入口 | 离线静态识别，未写入 IDB；见 §5 |

已确认且本轮直接引用：Q1/Q13（COMP-0006–0009）、Q6（COMP-Q6-01/02）、
存档/Cabinet（COMP-SAVE-01–04）、Cinema/LMT（COMP-CM-01–04）、声音毫秒/Decorator/输入枚举（COMP-INT-01–03）。
这些既有文档提供各自证据和实现边界；本研究只提交上述研究文档及地标追加。

## 3. 证据和可信等级

### 来源与定位

- **官方手册优先**：`ref/livenyan/docs/livenovel/{interface,text,graphic,object,media,calc}.html`，CP932。
  文中的行号按同名去标签 UTF-8 文本定位（既有 `tmp/notes/manual/*.txt`）；章节/属性名也一并保留。
  手册与本目标机器码冲突时，两者并列记录，不能把版本差异抹平。
- **官方模板**：`tmp/official/adv-type1/ADV-TYPE1/` 的 XML LSC；部分文件为 LiveMakerB10x 文本，
  不能全部按 XML 读。模板比样例新，尤其事件分支按 COMP-Q6-01 的差异解释。
- **样例编译数据**：只读 `tmp/game_pylm/`。`path:行 [pc索引]` 的“行”是命令保存的 SourceLine；
  pc 是零基指令索引，二者不同。统计是文件中的出现次数，不保证各分支在一次流程中都可达。
- **目标机器码**：专用 `tmp/p4-research/ida/Game_runtime.exe`；ImageBase `0x10000`，
  SHA-256 `6adbac5809bf3decb748de13f6b2f55764ca7641c42cbb735eeb2cfc1598ef79`。
  本轮使用 Capstone 离线解码，不执行 EXE、不调用 DLL、不操作桌面。
- 参考实现用于格式解析/定位，不把其 UI、音频策略或猜测字段当作原版语义。

### 等级含义与分布

“确认”表示有直接手册、数据或目标指令证据，**不等于动态原版逐像素确认**。
“较可信”表示主链和多处证据支持，但调用条件/完整消费者或设备行为未闭环。
“推测”表示策略/未验证假设，不能作为原版一致性验收标准。

按本次 **18 组关键结论**计（不是按每条属性拆分计）：**确认 13、较可信 3、推测/未决 2**。
细节中仍按句注明边界；“某组确认”不会自动提升该组列出的未决端点。

| 等级 | 关键结论组与出处 |
| --- | --- |
| 确认（13） | ①属性编号/单位（components §1–2）；②组件公开事件/参数（§3–8）；③导航方向/循环与 click/repeat（§3–6）；④历史双单位/FormatHist（H01）；⑤格式六值与历史独立播放（H02）；⑥HistChar/Q6（H03）；⑦TextIns 等清空/自动装满分页（T01）；⑧字速率与脚本快进/自动（T02–03）；⑨所跟踪完成路径的已读提交（T04）；⑩PropMotion 顺序与公式（P01–02）；⑪媒体生命周期/截图尺寸与表面（M01–02/S01–02）；⑫缺图占位与搜索路径（R01–02）；⑬Flip 编号/参数/静态动态语料（F01–03） |
| 较可信（3） | ⑭PrevMenu Group=-1 独立 toggle 和禁用活动项细节；⑮MIDI 主链结论推广到本目标所有 Sound MIDI；⑯缺图占位在所有原生绘图后端透明呈现 |
| 推测/未决（2） | ⑰OGG 标签读取/单位/异常值规则；⑱DifferenceOnly/空 mask 与尚未复核的几何效果精确光栅公式 |

### 静态覆盖基数

261 LSB、30,706 个 TpWord 事件、6,500 个 HistChar、27 LPM / 741 项。
目标创建指令：Menu22、Button19、PrevMenu9、Slider12、Scrollbar1、Gauge12、Edit3、Tile36、PropMotion26；
另有 FormatHist7、CallHist10、SaveScreen8、Movie1、MovieStop21、MediaPlay8、Flip38。
全部统计已重新运行本地只读普查脚本；数据不会进入 git。

## 4. 协调者需优先处理的差异和未决项

| 优先级 | 问题 | 现有证据 / 建议 |
| --- | --- | --- |
| 高 | 命名历史容量被误读 | `LmVm.Functions.cs` 当前 I(0)，样例第一个参数为格式名；先修 API 方向再接布局 |
| 高 | brightness 的中性值与模型不一致 | COMP-CM-04 本目标默认255/夹0…255；P2-INT 当前0/加性；联合修属性与 shader 换算，不能孤立改默认 |
| 高 | 文本自动分页和输入双推进 | 已揭示前缀排版尚无自动分页；同次 Activate 与脚本 idle 共用点击，需验证只推进一次 |
| 高 | DifferenceOnly 和空 MASKWHITE | 动态语料明确使用，传参链未接；接口先保留，精确差分/空源回退继续追原生或做批准实验 |
| 中 | FirstCc111 | 主链普通 repeat 回首事件并 CC123，未见 CC111 特判；追 TLoops 写入者后再决定默认策略 |
| 中 | LPM BGFile | 原生确实读取并解析；当前忽略策略可用，但“纯编辑器字段”的强结论仍缺消费点证据 |
| 中 | 捕获、mask 与类默认 | 同帧事件序列、祖先命中限制、旋转采样、空状态回退、各类省略参数默认尚有空白 |
| 后续 | 真正 Movie 解码、OGG tags | 样例没有 PLAYMOVIE 静态事件；OGG 唯一标签异常，避免从有字段推出必须启用 |

各篇末尾给出最小实验设计。本研究未运行原版；实验是否开展由协调者决定。

## 5. 本地证据与 IDA 状态

新证据统一存放在 **`D:\OpenSourceProjects\livemaker_player\tmp\p4-research\`**，不放 worktree 的 ignored 目录：

- `survey.py`、`survey-summary.json`、`commands.json`、`dynamic-wipes.json`、`lpm.json`：指令、事件和菜单普查。
- `native_probe.py`、`native-evidence.json`、`*.asm.txt`：只读 PE 的地址/字节/指令与常量表。
- `ida/Game_runtime.exe` / `.i64`：原有专用副本从旧 `tmp/ida_research/` 整理到此处；仅此副本属于本任务。
- `doc-check.json`：最终本地链接、语料数字、git 范围及合入基线检查结果。

复查命令（工作区根运行，Python 一律由 uv 执行）：

```powershell
uv run --with pylivemaker python -X utf8 tmp/p4-research/survey.py
uv run --with capstone python -X utf8 tmp/p4-research/native_probe.py
```

**IDA 未完成项**：专用 `idb_open(force_headless)` 持续被四个现存 worker 的上限拒绝；
曾尝试启动专用 GUI 也未注册。未取得自有 database ID，因此没有重命名、没有 `idb_save`，
现有 `.i64` 是此前复制的基线，**不含本轮新增地标**。没有关闭或操作其它代理数据库。
地标表明确标为离线识别、待写 IDB。资源释放后可按表复核并保存，文档语义不伪装为已完成 IDA 工作。

## 6. 建议的三块实现分工与依赖

1. **P4-UI：控件状态与输入**——在现有 ScenePresenter/SceneInput 上实现 Button/PrevMenu 状态、组、alpha mask、
   焦点/捕获/键盘 repeat、Slider/Scrollbar/Gauge/Edit；完善 Menu 行窗口和九宫格平铺。
   先确定稳定原始 item index、selected 与 checked 区别、用户改值通知接口，供历史 UI 使用。
2. **P4-TEXT：文本布局、历史与已读**——补稳定页布局、装满分页、命名历史格式/像素范围、
   SetHistoryMaxCount 正确参数、已读候选/完成提交、TextIns 等清空及快进/自动输入边界。
   与 UI 约定 Slider 值/通知和历史 Mes 只展示模式；核心历史数据可与 UI 并行，最后连通样例历史界面。
3. **P4-FX：PropMotion、Flip 与资源差额**——独立 PropMotion 更新/删除/等待，扩充 FlipState 参数和样例几何效果，
   修 brightness 边界、缺图8×8元信息、资源诊断，复核 MIDI 主链后更新策略；截图复用既有服务，仅补尺寸/时机边界。
   与 UI 共用属性 setter 与虚拟毫秒时钟；先完成属性/传参接口，再做呈现和等待验收。

依赖：UI 的控件值/通知契约 → TEXT 的样例历史 UI；统一属性 setter / 时钟 → FX 的 PropMotion；
已有双面呈现 → FX 的 Flip。各块可先分别做核心逻辑，再联调输入/等待/删除同帧行为。
验收优先使用真实样例流程加最小合成行为用例，不用“opcode 没报未实现”代替交互或画面正确。
