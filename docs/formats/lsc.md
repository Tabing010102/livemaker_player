# LSC 编辑器源脚本与直接工程加载

`LscReader.Read(data,encoding,project)` 将源码编为共用的 `LsbScript`（v117，默认 LMU8）；不向游戏写中间文件。证据：官方172份源码（42 XML v200、130 B101–104）、86对同名模板/样例 LSB。模型往返不是编辑器字节等价；pylivemaker 的 LSC 入口及反编译 LNS 不足以处理这些工程宏。

## XML v200

- 根 Page。Version=200 是源码版本；`ParamType` 页面返回类型，缺省1，保显式1/3/4，CallName/NovelParam 为编辑器说明。`Param/<命令>/<PR_属性>=1` 是启用表；`Command/Item` 的 Command/Indent/Mute/NotUpdate、参数子元素供编译，Color 只供编辑器。省略参数为空表达式或空串。
- 表达式是源码。Name 与其它 `PR_*` 字段可并存，Timer/Sound 有 OnNotify/Delay/Paused/AutoRepeat/Pan 等短名；`PR_PARAM1→PR_PARAM`、`PR_PADDINGRIGHT→PR_PADDING_RIGHT`。Params/Targets 可为 U+0002 或 CRLF 分隔文本，Flip/Param 常为两个 Item。按 XML 声明/BOM 解码；仅此 reader 为 `&#2;` 关闭 CheckCharacters，仍禁 DTD/外部实体。

## LiveMakerB101–104

CP932（或显式游戏编码）CRLF 文本，头依次是 `LiveMakerB`+三位版本、ParamType（空取1）、**仅 B104** CallName 行、源码 flags 行（不进 LSB 头）、最大命令号 N、**N+1 行**零基属性编号表（格式 PropertyType=编号+1）。B101–103 表明文 TAB 分列；B104 **最后一行表也编码**，如 `47` 解为属性0。命令每行 hex 解码→逐字节 XOR `0x77`→游戏编码，字段 `Command TAB Indent TAB Mute TAB NotUpdate TAB Color TAB 参数…`。图形指令携完整槽序（含残留旧值），按表过滤；Timer/Sound/Cabinet 有专用短序列。Jump/PCReset Label 独立，Call 标签可在 Page。

## 编译、掩码与执行入口

- `ExpressionParser` 生成 LiveParser，替换工程/系统常量；不执行脚本猜常量，循环定义/非恒定函数报错。普通 Mute 指令/块及 Comment 不进入执行序列；IFDEF/IFNDEF/ENDIF 即使 Mute=1 仍预处理。LPR 空 Value 未定义，`Value=""` 是已定义空串。`"エディット" ++ i - 3` 先减后连；临时数值结果与向字符串目标赋值分开（COMP-FIX-03）。
- While 源为 Init/Calc/Loop＋缩进体，编为 WhileInit/While/体/WhileLoop；Continue 到更新、Break 到循环后，EOF=`0xFFFFFFFF`。辅助指令磁盘 NotUpdate=0 但有效值恒真。Index 是编译后 PC；LineNumber 是从0起源序，生成尾取循环体末源序。Page 支持常量/`.lsc:标签`/独立 Label；GameSave 可保 `Page:标签` 且数值 Label=0，由 VM 解引用。

<a id="component-rows"></a>
### 组件属性表（P6-KIT4，v117）

原版缺位是 nil，置位空表达式是非 nil、零操作数 parser（四字节0）。ImgNew 对 PR_DELAY 无条件复制，缺位可能在取 GAL 前失败；公共 setter 跳 nil、empty 可用默认。依据：[COMP-KIT4-01](../compatibility.md#comp-kit4-01)。

| 输入 | 写出的行与命令参数 |
|---|---|
| 有 XML Param 或 B101–104 表 | 精确保留所有行（含未使用命令）；缺行为空集合，不取规范行。过滤禁用遗留值，置位而未赋值的槽补空 parser。 |
| 无表源码 | [NativeComponentProperties](../../src/LiveMaker.Core/Formats/Lsc/NativeComponentProperties.cs) 含24类、每行22字节的完整规范表；取**全部页头**整行众数，不只数实际调用页（如 ScrollbarNew 选48项）。再并作者明确给出的扩展字段（如 Menu Width/Height）。同页同类共一行，按属性号排序、补空。 |
| 二进制 LSB | 原样保版本/掩码，包括历史变体，不重新规范化。Player 对空组件属性跳过、Name/Cabinet 不把空求成 `"0"`。普通表达式的空值语义不变。 |
| 原版验证包 | 比通用编译器更严：`ObservedForCommand` 和[审计表](../../verification/editor-component-rows.json)是样例/全部官方 XML/B 行的**并集**，非众数。Mes 另准172/173 padding；Menu Width/Height、Cinema ZoomX/Y、PrevMenuNew OnLBtnDown、Timer Parent 不在并集。用默认宽、原尺寸裁剪、SetProp、显式删除 Timer 表达意图。 |

TextIns 是[原生标签源码](lns.md)，`{CGNEW …}` 等宏须读 LPR `[Tag]`。mes-control 的 PRJ(`ln0147`)、`.lns`(`lns0100+zlib`，部分 EHP2.35) 为编辑器二进制；runimage 已含生成流程，不再编 PRJ/LNS。启动每层先 `.lsb`，无则 `.lsc`，仍按译包→散文件→VF；VfsScriptSource 依解析扩展选 reader，传 LPR，后走 Transform/缓存。VmProjectLoader 优先 LPB、无则 [LPR](lpr.md)。表面空串、BACKSURFACE=`\x01`。mes-control 有两条自然主路线；ADV-TYPE1 缺生成页（如 `0000006D.lsc`），不能跳错当完整游戏。

**对照边界**：`LscComparisonTests` 以 opcode 对齐，Label/VarNew/VarDel 另核名称；规范化临时值、字面算术、引用、符号/索引标签、循环目标和旧 Flip 的缺省 DifferenceOnly，并非任意表达式等价。游戏/模板的选项、过渡、状态变量、REPLAYSND 等确有差异，不能据不同脚本认定 reader 错。仅上述源码版本有语料；`%常量名%` 宏、NOBR、完整编辑器再生成未覆盖。
