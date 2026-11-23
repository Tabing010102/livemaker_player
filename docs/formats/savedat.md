# 原版 save.dat 与内部状态流

依据：官方 `file.html`、`object.html`、`calc.html`，mes-control 的原始槽、实机回传和对应运行时。未标注的地址是样例 EXE 的 VA；`modern` 指官方新版 LivePlayer。二者 ImageBase 同为 `0x10000`，不能混用地址；[二进制身份](../research/ida-landmarks.md#目标身份)、[存读档时序](../design/save.md)。

## 1. 容器与支持范围

外层是普通独立 VF，目录、压缩、CRC 沿用 [archive.md](archive.md)。不是 Delphi 的
`TPF0` 组件流，也不是 TFiler 属性名/类型标签序列，而是每个原生类手写的二进制流。

| 条目键 | 内容 |
| --- | --- |
| `STATUSSAVEDATA` | `Status103` 全局持久变量、已读索引、媒体标志、持久 DB 表 |
| `GAMESAVEDATA` + 十进制编号 | 游戏状态快照；编号不受小说系统的 30 个 UI 格子限制 |
| `save:任意名称` | `SaveScreen` / `CopyFile` 等产生的独立资源；**键保留 `save:` 前缀** |

原版 GameSave/GameLoad 请求在编号非负时执行。文件解析层保留条目顺序与其它未知键；
不把名字相似的资源当作必然存在的截图，也不把截图嵌入 slot 数据。

支持 Status103 和游戏状态 **v138、v200、v202**。VF/LSB 版本独立，其它内部版本明确拒绝。v138 来自官方 mes-control；v200 来自样例原版实机槽；v202 来自新版 LivePlayer 的命名 Cinema 槽33。格式往返与游戏可继续执行是不同断言。

样本：4,700 字节，VF v102，两个 zlib 条目，SHA-256：
`d9676e09bf5dddd8daa7ecceb06884d918f0f0f9e44d1d6fd51cee9d73de0a2f`。

| 解码后条目 | 长度 | 内容统计 |
| --- | ---: | --- |
| `GAMESAVEDATA0` | 18,281 | v138；73 个普通变量；两个 base；Cabinet；三个声音对象；两组历史 |
| `STATUSSAVEDATA` | 2,783 | 18 个持久变量；五个脚本的已读索引；空 DB 集合 |

## 2. 基元与模型

- `i`：4 字节小端整数。数量/字节长度必须非负。
- `b`：一个原始 byte，布尔非零为真；回写不强制归一成 0/1。
- `s`：`i byteLength` + 原始游戏编码字节，默认 CP932，无 NUL 终止符。
- `e`：10 字节小端 x87 Extended；**不是 double 的 8 字节**。
- `x(n)`：固定 n 字节。Delphi 对结构直接块写时，padding 也保留。
- `list(T)`：`i count` 后接 count 个 T。
- `blob`：`i byteLength` 后接字节；和 `list(T)` 的数量不可混用。

API 位于 `Core/Formats/SaveDat/`：`SaveDatFile.Read/Write` 操作外层；
`SaveDataCodec.ReadStatus/ReadGame/Write` 操作解压后的条目。
`SaveRecord` 是带 Kind、偏移、长度的有序字段树，`SaveStorage` 标明磁盘类型；
`Record(name)` / `Records(name)` / `Get<T>(name)` 提供访问。变量、帧、对象、历史和 DB
都有独立记录。未确认的属性意义以 `Native_XXX` 保留，XXX 是**类实例偏移**，不是 PR 属性 ID。

字符串复用 `LsbString` 的原始字节保留能力，Extended 使用 `Extended80`。
`SaveDataCodec.Write` 从字段树重建数据；修改有长度前缀的字符串、记录列表会重算长度。
列式已读数组、菜单逐项标志等共享计数的字段由调用者一起修改；固定块禁止改变长度。
这是一层原始表示，不是可以任意改对象类型或版本的自动迁移器。

未改动条目重用原始压缩/加密块与 CRC，避免不同 zlib 实现破坏外层逐字节往返。
改动条目经 VfWriter 编码；为保留原版 `save:` 键，通过同目录短期 staging VF 获取 payload 元数据，
再以 `AddRaw` 写入原始键；不改变 Archive 对真实文件路径的规则。输出只允许新路径。

## 3. 变量表

`list(Variable)`，每个 Variable 顺序如下（`0x17DFF0` / `0x17E04C`）：

```text
b Type
s Name
Parameter(Type)
b Persistent        // TParamCollectionItem +0x25，scope 3
b Flag24            // +0x24，保留，尚未命名
i CallDepth         // +0x28，普通全局常为 -1
b Local             // +0x2C，局部可见性标志
```

Parameter 开头是 `list(i Dimensions)`：标量为零维；之后按 `Type & 0x7F`：

| Type | 剩余内容 | 依据 |
| --- | --- | --- |
| 0 | `s Expression, s TargetName, b Flag, i Index`（变量引用，无元素数量） | `0x177C94/0x177CEC` |
| 1 | `list(i Elements)` | `0x175184` |
| 2 | `list(e Elements)` | `0x175D24` |
| 3 | `list(b Elements)` | `0x17683C` |
| 4 | `list(s Elements)` | `0x1774B4` |

不能用名称到值的简单 dictionary 代替：名字可能重复，顺序、引用依赖、维度、调用深度和 local 标志都重要。
GameSave 筛选 `Persistent==0` 且非系统变量；Status 筛选 `Persistent!=0` 且非系统变量。
写入器按引用依赖调整顺序，先写标量或已满足依赖的变量；格式层保留实际顺序。

## 4. Status103

`0x18DB04` 写出：

```text
ASCII "Status103"                       // 恰好 9 字节，无 NUL
list(Variable)
list(ReadMarks)                         // 0x135B9C
s ReadScript, i ReadCommand, i ReadPage, s ReadMessageBox
b MediaStatusFlag                       // 0x13FB10
Database(status=true)
```

ReadMarks：`s Script, i count, i CommandIndices[count], i PageIndices[count]`。
两数组是列式存储，不是交错的 `(command,page)` 对。
样本变量尾在 `0x870`，其后 623 字节仍有有效结构，不能忽略为 padding。

## 5. Game snapshot

`0x18DD5C` 写，`0x18E000` 读，当前写出版本常量 `0x1B9D68=200`：

```text
i Version
s Caption
s AfterLoadScript
i AfterLoadLabel
Scene
list(History)
Project
list(Variable)
i HistoryMaxCount
s SystemString_41C
s SaveCaption
i SystemInt_428
s SystemString_424
[>=139] list(PushedVariables)             // >=139 增加，见下
Database(status=false)
```

`PushedVariables = list(i Type, s Name, Parameter(Type))`。
Type 在这里是 **i32**，只由 PushVar 写入非引用变量；没有 Name 后的 scope flags。
每个 PushVar 内存流**直接串接**，没有总字节长度前缀。这些流不是 `mem:` 资源文件。
`0x18791C` 构造，`0x17E63A..0x17E64B` 复制；v200 读非空组时复制到 EOF，随后还要读普通 DB；槽14原版自读负对照见 COMP-STEP4B。

样本的主要边界（解压后、从 slot 开头计）：Scene `0x5D`，History 数量 `0x32C8`，
Project `0x3B5A`，活动命令 `0x3BCA`，变量数量 `0x3BE9`，Database `0x475D`，EOF `0x4769`。

### Scene 与组件树

```text
i Width, i Height, i Native_044
Control Base0                           // 不写 type tag
Control Base1                           // 不写 type tag
list(b Type + Component) NonVisualComponents
list(PendingEvent)
s FocusedComponent
```

PendingEvent：`s Script, s Sender, b EventType, i CallDepth, list(s Parameters)`。
它是一般脚本事件队列，不仅是 Timer 的通知。

Scene.Native_044 选择活动物理面；事件号比格式属性号小1，CallDepth/level=0 才是待派发。

所有 Component 的公共头：`s Name, i Native_010, i Native_014, s Native_00C`。
可视 Control 随后写位置/尺寸等 6 个 i，1 个 b，4 个 i，4 个 i，2 个 b，1 个 i，
`x(16)` 矩形，1 个 b，10 个 s，1 个 b，5 个 s，最后 `list(b Type + Component) Children`。
**子对象位于 Control 基类数据的末尾、派生类数据之前**，不能假定整个对象属性之后才有孩子。

| Type & 0x7F | 类 | 读取入口 |
| --- | --- | --- |
| 1 | Base（只作为两个根） | `0x16D76C` |
| 2 | Box | `0x121938` |
| 3 | Button，继承 Images | `0x12D110` |
| 4 | Cinema | `0x1367DC` |
| 5 / 11 | Edit / Memo | `0x131F78 / 0x132ADC` |
| 6 | Fire | `0x12A2F0` |
| 7 | Http，只有 Component 公共流 | `0x16B4B8` |
| 8 | Images | `0x126E6C` |
| 9 | Label | `0x12EF10` |
| 12 | Menu | `0x13EA4C` |
| 13 | Mes | `0x130C60` |
| 14 | Particle | `0x12BFF4` |
| 15 | Timer，非可视 | `0x135834` |
| 16 | Video | `0x134128` |
| 17 | Sound，非可视 | `0x135384` |
| 18 / 19 / 20 | MapImage / Wave / Tile | `0x12954C / 0x12A8E0 / 0x127CE4` |
| 21 / 22 / 23 | Slider / Scrollbar / Gauge | `0x141AD4 / 0x142728 / 0x1433E8` |
| 24 / 25 | CGLabel / PrevMenu | `0x143E70 / 0x13A350` |
| 26 | PropMotion，非可视 | `0x144370` |
| 27 | Cabinet，Control 递归容器 | `0x16D76C` |

0、10 和其它 tag 不构成可跳过的未知记录：记录没有总长度，解析器拒绝猜测。
完整逐字段顺序由 `SaveSceneCodec.cs` 中与上表对应的读取 schema 给出；所有分支均读取明确长度，
不扫描下一个对象名来猜边界。

重要派生结构：

- CustomImage：Opacity i；v138 的 ZoomX/Rotation/ZoomY 是 i；v200 是 e，并增加相关标志、
  blur 两个 i 和 CaptureMaskLevel i。后接三个翻转/位置标志。Images 另有三个 i、b、
  **LiveParser 二进制表达式**、两个 b 和三个 s（Source 与回调）。
- Mes：Control 后是 TpWord **运行状态**（字体/排版/游标字段和带长度的源串），不是 `.lsb` 的
  `TpWord102` glyph 块；再接消息页数据、历史格式、页面进度/回调、带长度的 `GlyphStateBytes`。
  后者是按**重建后的页/glyph 布局**写出的状态，不能当作 Frame 的 `live100` 指令快照。
- Decorator：四个 i、字体名 s、两个 i、b、原版直接写出的 `x(212)` style block、两个 i。
- Menu：两套 Decorator、Text s、样式/九宫格源串、每项一字节的标志、回调等。
  **项标志长度没有单独 count**，来自 Text 按 Delphi TStrings 规则拆分后的行数。

- PrevMenu 的三个 blob 为 **Enabled/Visible/Selected**，非普通 Menu 的 Checked；不编码确认动画进度。type8 Idle 字符串在实例 `+180h`，与 `+17Ch` 分开。
- Cinema v202 遇 LCM/LMT 源按素材轨数逐轨写属性列表，无总轨数。读取用 `SaveReadOptions.ResolveTrackCount`；COP 决定 i32、u8、f64（非 Extended80）、长度前缀字符串，每实例独立，无资源不可猜。依据 modern `155230→14EEDC` 和 COP 类型表 `1C307C`。

- Sound/Video：资源引用、播放状态、索引、循环/暂停/重绕/静音相关状态；不是音频 PCM。
- Timer：Script s、Interval i、三个 b；`+0x24` 的上次更新时间不在流中，读入时设为当前时刻。
- PropMotion：目标名 s、属性 i、目标 e、时长 i、类型 i、初始值 e、`Native_034` i、b。

`GlyphStateBytes` 原生写入口 `0x1309C8`：顺序遍历每页，调用 `0x15655C` 写三个 i
（页 `+0x24/+0x34/+0x38`）、一个 b（`+0x48`）、一个 s（待发事件批次 `+0x40`），然后
递归遍历行/glyph。普通字符 `0x154624` 和变量/HistChar `0x15B06C` 各写一个 i，
事件等基类空方法不写；没有 glyph type/count 标签。格式层完整保留该有长度的原始块，
运行时恢复须先重建字形布局再消费；不能把它猜成固定大小数组。

### Project / Frame 与活动命令

Project：`s Script, i PC, b Flag18, b Suspended, i Flag28, s Sender, list(s Parameters),
Frame BaseFrame, list(Frame Frames), i WaitMode`；有活动暂停指令时紧接其专属状态。

Frame：`s Script, i PC, b Suspended, b Flag1C, i Flag10, list(s Parameters), s Sender,
blob CommandStateBytes, b ResultType, [ResultType != 0] Parameter(ResultType)`。
PC 是已编译命令数组的零基索引；AfterLoadLabel 是原版指令携带的标签定位数值。

活动命令状态没有长度、opcode 或 class tag。必须根据 Script/PC 查脚本，
通过 `SaveReadOptions.ResolveCommand` 指定种类；不能只见到 `live100` 就假定 TextIns。
返回帧内的快照有长度，可保留原始字节，或用 `ReadCommandState` 进一步解析。

`BaseFrame` 是上次 pop 的临时对象，待 pop caller 仅在 `Frames`，各自持有 callee 返回类型/值。

| 命令 | `live100` 后的内容 | 写入口 |
| --- | --- | --- |
| Wait | `i StartTime, i Duration, b StopEvent` | `0x18F9FC` |
| Flip | `b StopEvent, b Delete` | `0x192D1C` |
| MovieStop | `s Component, b, b` | `0x191FA4` |
| TextIns | `s Component, b Wait, b StopEvent` | `0x194324` |
| 其它 | 无专属数据（None） | `TCommand+0x28 = 0x18A964` 空方法 |

### History 与数据库

History：名称 s、六个组状态 i；`list(s Text, i CommandIndex, i PageIndex, x(8) Timestamp)`；
状态 `s,i,i,x(8),s`；九个 i；`list(HistoryFormat)`；Extra s。
HistoryFormat：`list(s Name, i,i,i,i,s Extra)`，最后 CurrentIndex i。
消息对象里的页数据是 `list(s Text)` 后三个共享数量的列数组：i、i、8 字节时间戳。

Database：`i Version=100, list(Table)`；普通 slot 再写 `s SelectedTable`，status 不写。
Table：`b Type=0, s Name, b Persistent, list(Column), list(Row), i SelectedRow`。
Column：`i Width, s Name, b Type`。Row 按列顺序直接写各列 Width 个字节，无字符串长度前缀；
列类型 1/2/3/4 是整数/浮点/布尔/定宽字符串。数据单元以原始块保留，包含字符串 NUL 后填充。
DB 浮点单元与表达式的 Extended 不是同一个存储承诺，必须以 Width 为准。

v201 起 History 多四个 i32（modern `118BEF/117391`）；支持声明仍只包括实测的内部版本。Memo v200 线流没有 caret/anchor/viewport；Sound.PlayState 的模式不可读成布尔，Cinema Repeat 位在 `+D0h`。字段名以 schema 为准；流里不额外嵌入 Player 私有恢复字段。

## 6. 验证与边界

`SaveDatTests` 包括官方样本每个条目与整个 VF 的逐字节重建；合成覆盖 v138/v200、
Cabinet 嵌套、图像 Extended 字段、Timer/Sound/PropMotion、事件参数、PushVar 栈、
多维变量/引用/非规范布尔/CP932 重复映射、DB 定宽单元、四种活动命令状态、编辑后重新读取、
`save:` 键及损坏数据拒绝。真实文件测试用 `LM_OFFICIAL_DIR` 门控。

[原始证据与阶段记录](../archive/docs/formats/savedat.md)。
