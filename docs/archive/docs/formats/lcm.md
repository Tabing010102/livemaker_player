# LiveCinema（LCM）结构与模型

日期：2026-11-14，P1-C / P4-CM。接口：`LcmReader.Read(ReadOnlyMemory<byte>, Encoding?)`。运行时求值见 [`design/cinema.md`](../design/cinema.md)。

## 结论、来源及验证范围

LCM 是带前驱链接的类型化轨道/关键段集合，而非固定长度的图像记录列表。`CinemaDocument` 保存所有原始字节、版本、画布、头字段；每个 `CinemaTrack` 保存偏移、长度、前驱、原始时间、顺序、参数与三标志；内容按图像、文字、声音、转场、矩形/粒子/火焰区分。

依据为 `Game_runtime.exe` 的 IDA（ImageBase `0x10000`），与全部 27 个真实 LCM、8 个 LMT 的精确 EOF 校验交叉核对。livenyan 的 `lcm.rs` 只作线索：它跳过未知轨、扫描文字轨尾部、把老版旋转错作一个 double，均未沿用。

| 范围 | 文件数 | 版本 |
| --- | ---: | --- |
| 样例 LCM | 12 | 11×112、1×108 |
| 官方 LCM | 15 | 13×108、2×106 |
| 样例+官方 LMT | 8 | 2×111、6×108 |

上述 LCM+LMT 共 368 段：图像 340、矩形 15、声音 12、转场 1。语料没有文字、平铺、粒子和火焰轨；文字轨用带 UTF-8 多字节字体名、后续轨、旧版整数旋转的合成测试验证。其它稀有类型字段依据 IDA 读取代码实现，仍需真实文件补充验证。

## 字节约定

所有整数为小端 i32，布尔/枚举为单字节，浮点为 IEEE754 小端 double；字符串为 `i32 字节长度 + 游戏编码字节`。编码参数默认 CP932，未做逐字符串探测。路径原样保留，由后续 VFS 解析。

### 容器头

| 顺序 | 类型 | 模型字段/条件 |
| --- | --- | --- |
| 0 | 10 ASCII | `LiveCinema`（LMT 为 `LiveMotion`） |
| 10 | 3 ASCII | 版本 100–113 |
| 13 | i32×2 | Width, Height |
| 21 | i32 | BackgroundColor |
| 25 | byte | AnchorEnabled，v102 起 |
| 后续 | i32×2 | Anchor，v104 起 |
| 后续 | i32 | Parameter，v106 起 |
| 后续 | i32 | 轨道段数 |

v106 以上头总长 42 字节。AnchorEnabled/Anchor 控制动作相对宿主 XY 的锚定；Parameter 是重复起始帧（`RepeatStartFrame`），<=106 乘 2。IDA `14DAC8 TFilmManager_LoadCinemaOrMotion` 读取两种魔数，并共用同一个类型工厂和虚方法。运行时证据：`1479AC`、`171858`、`1361B4`，可信等级确认。

### 每段共同头（包含类型字节，共 28 字节）

| 段内偏移 | 类型 | 字段 | 证据/可信度 |
| --- | --- | --- | --- |
| 0 | byte | 类型；低 7 位为种类，高位单独保留 | `14D9F0`，高 |
| 1 | i32 | Previous，-1 表示无前驱 | `147820` + `14DAC8`，高 |
| 5 | i32 | Duration | `1472D4` + 末帧长度计算，高 |
| 9 | i32 | Order | 保留原字段；不是实际显示优先级 |
| 13 | i32 | AuthoredStart | `1472D4`，高 |
| 17 | i32 | Period | 图像动画周期缓存，加载图像后由帧延时总和覆盖；`1490D4`、`147270`，确认 |
| 21 | i32 | Parameter / Priority | PR_PRIORITY，`149318→12517C→16A8D8`、`180312`，确认 |
| 25–27 | byte×3 | Flag0/Flag1/Flag2 | 水平翻转、垂直翻转、反选转场 Surface；`149318`、`148B6C`，确认 |

类型工厂 `14D9F0`：0 图像、1 文字、2 矩形、3 转场、4 声音、5 平铺、6 粒子、7 火焰。未知类型明确失败，不猜测下一个段头。

P6-FUNC 增补：**v113 在这 28 字节之后追加 `i32 长度 + 编码字节` 的 `CinemaTrack.Name`**，
之后才是各类型内容。来源是官方 2017-12-28 安装包中较新 LivePlayer 的公共 reader `14CD0C`，
版本比较 `14CDCB`、字符串读取 `14CDD6`；该 PE 与上述旧样例 IDB 不同，身份见
[`functions.md`](../design/functions.md) §6。v113 用合成命名轨与 Get/SetCinemaProp 验证，现有真实语料仍是表中旧版本。

### 图像/文字/平铺的共同变换（跟在共同头及可选名称后）

按磁盘顺序：

1. Pivot（i32×2）；Position.Start（i32×2）；Position.End（i32×2）。
2. PositionCurveX/Y（byte×2）。
3. Rotation.Start/End：**版本 <110 是 i32×2，>=110 是 double×2**。
4. ScaleX.Start/End（double×2），ScaleCurveX（byte）。
5. Opacity.Start/End（i32×2），**RotationCurve**（byte）。旧 API 名 `OpacityCurve` 为兼容保留，它实际上控制旋转；Opacity 固定线性。
6. v101 起：ClipOrigin.Start、ClipSize.Start、ClipOrigin.End、ClipSize.End（各 i32×2），ClipCurveX/Y（byte×2）。
7. v105 起：ScaleY.Start/End（double×2），ScaleCurveY（byte）；更早版本沿用 X 缩放。
8. v109 起：四个 i32 扩展值。读取到对象 `+180,+188,+184,+192`，依次为 BlurSpan.Start、BlurDelay.Start、BlurSpan.End、BlurDelay.End。`ExtraPosition` 兼容保留，另提供 BlurSpan/BlurDelay 别名。不是额外 XY。

IDA `148E30 TCustomImageFrameList_LoadTransform` 是字段边界的依据。P4-CM 已用 `1473C0/14749C` 的汇编确认曲线及端点，用 `148468`/`1489D2` 纠正旋转曲线命名，用 `149494..1494A8` 与 `1810F3..181111` 确认拖影属性，可信等级确认。具体公式见设计文档。

包含共同头后的图像源字符串起点：v105–108 为段内 **139**，v109 为 **155**，v110–112 为 **163**。这也解释 LMT108 与 LMT111 的 24 字节差异。
v113 在 163 的基础上增加 `4 + Name 的编码字节数`；名称属于片段身份，不作为正文翻译单元。

### 各类型后缀

- **图像（0）**：变换 + `string Source`。IDA `14968C`。
- **文字（1）**：变换 + `string Text` + `byte TextMode` + `string FontName` + `i32 FontSize` + `i32 FontParameter` + `byte FontStyle` + `i32 Color` + `[v103 起 byte Antialias]`。IDA `14C710`。`FontParameter` 保留原生 `+224`；v103 之前此 i32 被原版读取器跳过。文本/字体是变长字符串，不能把文字后缀当成固定 19 字节。TextMode、FontParameter、FontStyle 的具体枚举含义待渲染阶段确认。
- **声音（4）**：共同头后直接是 `string Source` + Volume.Start/End、Pan.Start/End（i32×4）+ VolumeCurve/PanCurve（byte×2）；没有图像变换。IDA `14D348`。原版对 v107 及以前音量执行 `raw / 10 + 1000`，模型保留磁盘原值。
- **转场（3）**：共同头 + byte Type + `[v101 起 string Source, i32 Parameter0/1, byte Flag0]` + `[v111 起 byte Flag1]`。IDA `14CA78`。
- **平铺（5）**：图像完整后缀后，8 个 i32、2 byte、2 i32，再有 v101 起的 4 点 +2 byte 裁剪结构。IDA `14A57C`。这些后缀按 native offset 保存在 `TileFields`。
- **矩形（2）、粒子（6）、火焰（7）**：按 IDA 明确读取序列拆成 `CinemaField(Name, Offset, Bytes)`；未以一大段“不透明内容”或扫描跳过。名字 `NativeXX` 对应原生实例的十六进制偏移，可精确关联反编译字段。完整字段序列见实现 `ReadContent/RectFields/ClipFields`；模型保留所有字段及原始容器字节。

## 时间与求值边界

`147820 TCustomFrameList_LoadCommon` 在 v106 及以前把 Duration、AuthoredStart、Period 各乘 2；容器 Parameter 也有相同代际换算。模型保留磁盘值，`TimeUnitMultiplier` 提供 2 或 1，`GetStartFrame` / `DurationFrames` 返回统一 60Hz 帧数。

`1472D4 TCustomFrameList_GetStartFromPredecessor` 确认：有前驱时，起始帧为前驱起始+前驱时长；否则使用 AuthoredStart。实现支持文件内后向/前向索引并检测循环，不擅自删除跨种类链接。

解析器保留原始 Alpha（包括 0、负数、600）。求值器在端点插值前把 0 解释为 255；负插值值 v 转为 `256-v`；大于 255 的结果走加算，强度为结果减 256。600 即加算 344，不提前夹成 byte。证据 `148A15..148A9B`、`123614`。前驱终值继承、整数/浮点不同分母、半开段区间、循环和组件覆盖均已在 `Core/Cinema` 实现，见设计文档。逐像素加算超范围的后端差异仍待对照。

## IDA 地标

| 地址 | 命名 |
| --- | --- |
| 14DAC8 | TFilmManager_LoadCinemaOrMotion |
| 14D9F0 | TFilmManager_CreateTrackByKind |
| 147820 | TCustomFrameList_LoadCommon |
| 1472D4 | TCustomFrameList_GetStartFromPredecessor |
| 148E30 | TCustomImageFrameList_LoadTransform |
| 14968C | TImageFrameList_LoadSource |
| 14C710 | TLabelFrameList_LoadTextAndFont |
| 14B5E0 | TBoxFrameList_LoadFields |
| 14D348 | TSoundFrameList_LoadFields |
| 14CA78 | TWipeFrameList_LoadFields |
| 14A57C | TTileFrameList_LoadFields |
| 14F01C | TParticleFrameList_LoadFields |
| 150314 | TFireFrameList_LoadFields |

其中粒子读取函数有 Hex-Rays 栈警告，其字段边界虽可逐调用读出，但本次没有真实粒子轨验证，可信度中。其它真实出现的类型已到 EOF 无剩余字节验证，字段边界可信度高。

P6-VISUAL追加getter/更新器交叉核对：粒子140=预运行毫秒、144=模式；148/152=发射延时起/终，
156/160=延时随机范围起/终；164/168及172/176=XY起/终；180/184及188/192=XY随机范围起/终；
196/197=位置曲线；200/216/232及208/224/240=三实参数起/终；248=图像重复位。
火焰128/136/144/152为X缩放起/Y缩放起/X缩放终/Y缩放终，160/161为曲线，164为Power。
字段边界仍保留前述无真实粒子语料的限制；求值/模拟和拖影毫秒语义见`design/particles.md`。

## Phase 3 使用

`Tracks` 中的 `CinemaText.Text` 即文字轨文本，`FontName` 和其它字符串分开保存；轨道偏移/长度可作为锚点材料。本次真实语料没有文字轨，因此不能用“全部文件成功”替代文字轨的合成测试或未来真实样本验证。
