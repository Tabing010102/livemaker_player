# 字体、片段模型与排版（P2-M）

## 字体链

`SystemFontCatalog.ScanSystem()` 枚举系统字体目录及 Windows 用户字体目录；
读取 sfnt `name` 表的 Unicode family/full/PostScript/typographic-family 名称，
同时索引 TTC 每个 face。匹配用 NFKC、去空格、序数忽略大小写；不调用 GDI 字体替换。
OS/2 的 bold/italic 位用于同名字体的选择。可通过 `AddFile` 加入语言包字体。

`TtcSplitter` 移植 Phase 0 算法：复制所选 face 的表、重写偏移、四字节对齐、去 DSIG，
重算每表及整文件 checksum。目录和名称边界有校验；输出整文件和为 `0xB1B0AFBA`。
Windows 实测 MS Gothic/MS UI Gothic/MS PGothic、Microsoft YaHei/YaHei UI 共五个 face；
`ＭＳ ゴシック`/`MS Gothic`、`微软雅黑`/`Microsoft YaHei` 均匹配同一 face。

`FontProvider` 为每个字体/粗体/斜体组合维护一个 FontStashSharp FontSystem；
按主字体、显式 fallback 链的顺序加入独立 sfnt，缺字由 FontStashSharp 顺序查找。
默认回退：Microsoft YaHei、MS Gothic、Noto Sans CJK SC、Segoe UI、Arial、DejaVu Sans。
字体文件及解出的 face 按需缓存，不写回系统目录、不随包分发。
P5-PERF 的系统索引只读 sfnt 目录、name/OS2 表，结果写入播放器可写存档区的缓存；
每次启动按字体路径/长度/UTC 修改时间校验，新增、移除、替换自动更新，损坏索引重建。
字体系统保留当前帧使用者，闲置系统最多保留 16 个；图集默认 32 MiB，在帧边界 Reset 并由
Raylib 适配器显式释放 GPU 纹理。最近重建帧的必要字形集可超过预算并保留到下一次增长触发重建，避免同一画面反复重建。
详见 [`performance.md`](performance.md)。

<a id="font-metrics"></a>
### TpWord 字格、字模和替换字体

正 `PR_FONTHEIGHT` 是原字体的 GDI 字元格高度，不是点数或 em。可换字体时每个字（包括 ASCII）按 H 前进；否则取 GDI `A+B+max(C,0)`。宽高均加 `2×描边+阴影位移`，斜体加宽 `H div 5`，Ruby 加高 `max(1,H div 2)`；空 Return 行用默认格高，再加行距。手册 `interface.html`、[两条原生调用链](../research/ida/text.md#字格与-gdi样例-exep6-text-metrics)及三种原版图相互印证（[COMP-INT-02](../compatibility.md#comp-int-02)）：样例序章 H18/B1/S0/L6 的页首六个空行节距 26；合成 H24 的 ASCII `.` 间隔 24；官方固有字宽 H19/B0/S1/L4 行距 24，重复「に」每格 21（ABC=20 加影1）。

Windows 用内存 DC 核实脚本族，在 1× 取 `em=tmHeight−tmInternalLeading`、基线 `tmAscent`；原脸 ABC 按 Unicode 块缓存，不常驻 HFONT。无法用 GDI 实现的字体按 sfnt `unitsPerEm/(usWinAscent+usWinDescent)` 估计，脚本族缺失用经典 MS Gothic 比例。替换脸/缺字取该 em 的矢量度量，各 FontStash 源按 em 光栅化、将实际供字脸的 ascent 对齐脚本基线。这是 Player 的替换策略。重音/下伸部优先最小位移入格；组合字高过整格可溢出，只按容器裁切。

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

[原始证据与阶段记录](../archive/docs/design/text-rendering.md)。
