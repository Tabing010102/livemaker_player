# 字体、片段模型与排版（P2-M）

## 字体链

`SystemFontCatalog.ScanSystem()` 枚举系统字体目录及 Windows 用户字体目录；
读取 sfnt `name` 表的 Unicode family/full/PostScript/typographic-family 名称，
同时索引 TTC 每个 face。匹配用 NFKC、去空格、序数忽略大小写；不调用 GDI 字体替换。
OS/2 的 bold/italic 位用于同名字体的选择。可通过 `AddFile` 加入语言包字体。

Windows 实测 MS Gothic/MS UI Gothic/MS PGothic、Microsoft YaHei/YaHei UI 共五个 face；
`ＭＳ ゴシック`/`MS Gothic`、`微软雅黑`/`Microsoft YaHei` 均匹配同一 face。

`FontProvider` 为每个字体/粗体/斜体组合维护一个 FontStashSharp FontSystem；
按主字体、显式 fallback 链的顺序注册源，缺字由 FontStashSharp 顺序查找。
默认回退：Microsoft YaHei、MS Gothic、Noto Sans CJK SC、Segoe UI、Arial、DejaVu Sans。
系统索引只读 sfnt 目录、name、OS/2 与 cmap 表，结果写入播放器可写存档区的缓存；
每次启动按字体路径/长度/UTC 修改时间校验，新增、移除、替换自动更新，损坏索引重建。
字体系统保留当前帧使用者，闲置系统最多保留 16 个；图集默认 16 MiB，在帧边界 Reset 并由
Raylib 适配器显式释放 GPU 纹理。最近重建帧的必要字形集可超过预算并保留到下一次增长触发重建，避免同一画面反复重建。
详见 [`performance.md`](performance.md)。

<a id="font-storage"></a>
### 字体数据与重载（P6-FONTMAP）

- 一个 Player 的 `FontProvider` 按目录登记的绝对路径共享**一个只读文件视图**。第一次用某个 face 时，从该视图的 TTC 目录按索引取真实起点，表偏移仍相对于文件起点；普通 sfnt 起点为 0。`StbFontSource` 用 `stbtt_InitFont` 借用视图，保留原先的 stb 取整、采样和两种缩放。不同 FontSystem、粗斜体或 TTC face 不再持有整份托管/原生字体副本。此策略不改变 manifest 的字体族匹配或回退顺序。
- 每个源持有独立租约；查设计度量时也须借用同一存储。FontSystem 在淘汰、更换 fallback、F9、`Dispose` 时释放源，最后一个用者同步关闭视图和文件。仅 Reset 图集不关闭源。布局只存样式/位置，绘制时重取字体；F8 的 STA 快照仅含名称、路径等元数据，没有借用的地址。FontStashSharp 1.6.2 的 `AddFont` 同步调用自定义 loader；本引擎禁用 TextShaper，因此没有 shaper 消费或保留其 `byte[]` 参数。若以后启用 shaping，须给 shaper 提供有生命周期的真实字体和 TTC face，不能沿用空参数。
- 系统、用户、`AddFile` 私有/译包文件在 Windows 均以 `FileShare.Read | FileShare.Delete` 打开并持有：禁止原地覆写/截断，允许换名后发布完整新文件，已打开的视图仍然看到旧版本。F9 即使族名没变也释放本代系统和 GDI/布局度量；已登记的私有文件重新索引，系统文件按长度/修改时间刷新。下次使用才映射新版本。POSIX 不能对任意外部写入者强制 Windows 共享模式；在那里更新已映射字体须发布到新文件并 rename，不能原地改写。
- 对没有路径的档案条目/内存字体，`SystemFontCatalog.AddMemory` 在登记时取得一份不可变的固定地址快照，供该目录内所有 face/系统共用，直到目录释放。调用方可立即复用原输入。既有 `.lft` 仍走独立的位图解析、字号/修饰匹配与缓存。
- 索引缓存命中也不能替代打开后的边界检查：对原视图检查 TTC 目录与 face 签名、每个表的文件范围、字格/横向度量、stb 选中的 Unicode cmap 子表和字形索引范围（TT 的 `loca`/`glyf` 或 CFF 表头）。这些是结构校验，不是完整的轮廓解释器。原 `TtcSplitter.Extract` 验的是**自己重新生成**的表及整文件和，并未认证源文件。渲染已不生成独立 sfnt，因此不为校验和触碰所有轮廓页；显式单 face 导出仍去 DSIG、补齐/重写偏移，并在只读 span 上校验每表及 `0xB1B0AFBA` 整文件和，无整表临时拷贝。
- `cache`、F4 第三页和 JSONL 分开报告映射逻辑字节、其中在本进程工作集的页（Windows 用 `QueryWorkingSetEx`，不可测记空）以及托管 payload（内存字体和 LFT）。最后的部分页按 OS 整页计；视图的长度不是常驻字节，驻留页也已经计入进程 WS。Atlas 仍独立计 GPU 纹理。

<a id="font-metrics"></a>
### TpWord 字格、字模和替换字体

正 `PR_FONTHEIGHT` 是原字体的 GDI 字元格高度，不是点数或 em。可换字体时每个字（包括 ASCII）按 H 前进；否则取 GDI `A+B+max(C,0)`。宽高均加 `2×描边+阴影位移`，斜体加宽 `H div 5`，Ruby 加高 `max(1,H div 2)`；空 Return 行用默认格高，再加行距。手册 `interface.html`、[两条原生调用链](../research/ida/text.md#字格与-gdi样例-exep6-text-metrics)及三种原版图相互印证（[COMP-INT-02](../compatibility.md#comp-int-02)）：样例序章 H18/B1/S0/L6 的页首六个空行节距 26；合成 H24 的 ASCII `.` 间隔 24；官方固有字宽 H19/B0/S1/L4 行距 24，重复「に」每格 21（ABC=20 加影1）。

Windows 用内存 DC 核实脚本族，在 1× 取 `em=tmHeight−tmInternalLeading`、基线 `tmAscent`；原脸 ABC 按 Unicode 块缓存，不常驻 HFONT。无法用 GDI 实现的字体按 sfnt `unitsPerEm/(usWinAscent+usWinDescent)` 估计，脚本族缺失用经典 MS Gothic 比例。替换脸/缺字取该 em 的矢量度量，各 FontStash 源按 em 光栅化。

`FontProvider.DrawingFont` 为每个 `(TextStyle, outputScale)` 选择一个恒定的 `targetBaseline`。脚本字体仍直接使用 `cell.Baseline`；主字面与脚本字面相同时也走这条路径，确保原脚本字体逐字节保持原有位置。主字面发生替换时，在 `font.FontSize` 下从 source 0 探测 `字/永/中/日/漢/汉` 的包络；主字面没有这些字形时使用 `H/M/b/d/g/p`。包络为 `(refTop, refBottom)` 时计算
`lo = min(-refTop, room-refBottom)`、`hi = max(-refTop, room-refBottom)`、`targetBaseline = clamp(cell.Baseline, lo, hi)`，并按输出倍率取整。每个字符（包含回退链提供的字形）使用 `offset.Y = targetBaseline - ascent`，因此同一行共享同一基线；FixedPitch 的描边偏移和水平居中保持原规则。参考包络按 `(GlyphSources, em)` 缓存。

重音与下伸部沿统一基线自然绘制，超出字格的部分由消息容器裁切；基线对齐不改变行高、字宽、换行、光标或 Ruby 几何。

游戏矢量字形、行距与效果乘用户字号比例（50–200%），再乘输出 scale；布局除以输出 scale 回到逻辑坐标，直接按最终分辨率绘制。换 scale 必须重排，`TextLayoutResult.OutputScale` 不合时报错。CGCaption、LCM 和工具 UI 独立度量；LFT 按原字号匹配。atlas 用直通 alpha 与图像共用 source-over。字体替换与正字高的原版边界见[实机实验](../verification/README.md#text-metrics-probe)。

字体与 FontSystem 为渲染线程所有；`Dispose` 释放字体源，Player 的 atlas handle 可重复释放。
不支持 HarfBuzz shaping、双向文本或彩色 emoji；当前以中日文和拉丁横排为目标。

### P6-MEDIA：LivePixelFont

启动/切换语言时注册 VFS 中的 `.lft`，按内部名、逻辑字号、粗体/斜体精确匹配。
匹配的字形由 `LftFont` 提供 advance 和覆盖率，普通 TextLayout、Ruby、揭示、描边/阴影继续复用；
缺字或字号/样式不匹配时走原有 Unicode 字体链。位图在最终输出按 DPI 缩放，不冒充可任意重新光栅化的矢量字体。
格式、IDA 证据、合成测试与真实样本缺口见 [`lft.md`](../formats/lft.md)。

## VM 无关的输入模型

`TextFragment` 的公共元数据：SourceIndex、ConditionId、Link、CharacterDelay、Visible。
条件求值、变量/HistChar 求值、事件通知、播放延时、页切分由 VM 适配器处理。

| 片段 | 可表达内容 |
| --- | --- |
| `TextRun` | 文本、独立样式、Ruby 字串/样式；可容纳已求值的变量 |
| `TextStyle` | 字体、字号、颜色、粗斜体、下划线、删除线、字距、描边宽/色、阴影位移/色 |
| `InlineImage` | 正常/悬停/按下图像、显示宽高、四边距、上下/中对齐、链接 |
| `ControlFragment` | 换行/页/清除/暂停、缩进/解除缩进、DIV 对齐/padding/noheight、事件载荷 |

已核实的 Decorator 字号、AA、字体/颜色、边/影宽度和继承值见 [COMP-INT-02](../compatibility.md#comp-int-02)；格式层仍保原字节与字段名，未证实的槽不擅命名。

Page/Clear 在单次排版里产生行边界；实际翻页、清屏和历史保留由宿主先拆页后提交。
Pause/Event 保留片段语义，但不占视觉面积、不触发任何脚本。

## 排版策略

- 按 Unicode text element（含代理对、组合字符）布局；每个 element 一个 reveal index，
  行内图占一个，Ruby 不额外消耗 reveal index。原生按 glyph 的计数由适配器保留 SourceIndex 对照。
- 字符级自动换行；Latin 也可在字母之间换行。禁用 kerning，使独立绘制与光标 advance 一致。
- 依据同一行最高文字/图片计算行高，并额外为 Ruby 留顶部空间。支持固定最小行高和行距。
- 行另有 layout token 范围（包括结束该行的 Return）；页裁取、行首与溢出分页用它，不用 reveal 区间猜行号。连续空行的 reveal 区间都可为空，但在当前页、历史与读档行列恢复中各有自己的高度。Memo 的末尾 CRLF 继续保留最终插入点。
- Ruby 基字组作为不可拆整体，基字/Ruby 较宽者决定宽度，居中对齐；Ruby 随该组首字渐显。
- 行首、居中、行末对齐、DIV padding/noheight；悬挂缩进只影响后续行，不回移已经排好的前缀。
- `GetCursor(visibleElements)` 返回逻辑坐标；`Lines` 返回行高/宽和 reveal 区间；
  `HitTestLink` 限制为已经显示的元素。`RevealOpacity` 支持小数进度渐显。
- 本地手册 72 页未找到禁则处理说明；`Kinsoku=false` 为默认。可开启可配置的行首/行尾字符表，
  采用闭标点悬挂、开标点移至下一行的策略，这是播放器扩展而非已核实的 LiveMaker 规则。
- 超过整行宽度的单字/Ruby/行内图保留实际宽度，由文字层 Clip 决定可见部分。

## 验证

`dotnet test -- --filter-namespace LiveMaker.Tests.Fonts` 覆盖本机五个 TTC face 的 checksum、
中日/英文名称匹配、缺字、fallback、1×/2×度量、换行、组合字符/emoji、Ruby/图片边距、
光标、链接、可选禁则、DIV 对齐和悬挂缩进。
Player 的 `LM_GPU_TESTS=1` 门控测试在 2×输出直接绘制中日文、Ruby、描边/阴影，
检查非空像素及全部目标 alpha=255，并保存 `hidden-text.png`。

P6-FONTMAP 在同机以 `d33a1b6` 对照，使用相同的隐藏 Release/R2R Player、热字体索引和真实时钟。稳定画面停留 4 秒后读 WS，再强制压实两次取存活托管字节；`font-load` 为首次构建整条字体链的耗时：

| 场景 | WS（MiB） | 压实存活（MiB） | 首次 font-load（ms） | 新版文件映射 / 驻留（MiB） |
|---|---:|---:|---:|---:|
| RJ102113 姓名输入框（两个 Edit、OK，PC130） | 381.2 → 225.5 | 65.86 → 29.48 | 67.56 → 3.08 | 28.44 / 0.38 |
| RJ124341 样例标题 | 310.5 → 211.9 | 61.85 → 24.48 | 75.90 → 2.38 | 37.89 / 0.47 |

姓名框达到采样点的累计托管分配少了 109.57 MiB；标题独立 4–14 秒稳态分配为 8.71 → 8.72 MiB/s。文件驻留数与外部逐页工作集核数相同。姓名框、标题及样例序章/对白（脚本字体、SimHei 替换、缺 CJK 的 Arial 译包推荐）共 8 对 800×600 截图逐像素全同。`FontStorageTests` 另将五个 TTC face、Arial 粗斜体及 Source Han CFF 的字形度量/覆盖率与原独立 sfnt loader 对照。数值是这两条路线的实测，不是映射长度等量减少工作集的通则。

[原始证据与阶段记录](../archive/docs/design/text-rendering.md)。
