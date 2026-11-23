# LSC 编辑器源脚本与直接工程加载

P6-LSC，2026-11-14。入口：`LscReader.Read(data, encoding, project)`，返回现有 `LsbScript`。

## 1. 语料校正

两个官方包并非全部使用 XML；本次按文件头逐个检查：

| 工程 | XML v200 | B101 | B102 | B103 | B104 | 总数 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| ADV-TYPE1 | 42 | 6 | 1 | 10 | 32 | 91 |
| mes-control/runimage | 0 | 8 | 12 | 11 | 50 | 81 |
| 合计 | 42 | 14 | 13 | 21 | 82 | **172** |

全部成功编译，共 **8,092 条运行指令、52 个 TextIns**；每份结果均写成 LMU8 LSB，重新读取后逐字节回写相同。
该往返证明结果模型可序列化，不表示重现原编辑器的二进制编码或可以回写源 XML。

`pylivemaker/lsb/lmscript.py` 的 `from_lsc` / `from_xml` 实际只解析版本/头，指令读取仍被注释；
其 `LNSCompiler` 针对它自己反编译的标记，不处理本语料的工程宏。这里根据官方源文件和手册实现源编译，复用既有 LiveParser/TpWord 模型，没有直接移植该不完整入口。

## 2. XML v200

根为 `Page`，声明 `encoding="Shift_JIS"`，主要子节点：

- `Version=200`：**源码版本**，不等于 LSB 版本；输出统一为 LSB 117。
- `ParamType`：原生页面返回值类型，必须保留到LSB头；缺省1（TParamInt）。`CallName`、`NovelParam`是可省略的编辑器说明信息。
- `Param/<指令名>/<PR_属性名>=1`：该组件指令启用的属性集合。
- `Command/Item`：`Command`、`Indent`、`Mute`、`NotUpdate`、`Color` 属性；参数是子元素。
- 未保存的参数默认为空表达式或空串；`Color` 是编辑器显示信息，不是运行指令字段。

普通表达式以源码文本存放，例如 `GetProp(...) + 1`。组件的名字通常写为 `Name`，其它字段多为 `PR_*`；
Timer/Sound 用 `OnNotify`、`Delay`、`Paused`、`AutoRepeat`、`Pan` 等专用别名。
`PR_PARAM1` 对应模型 `PR_PARAM`，`PR_PADDINGRIGHT` 对应模型 `PR_PADDING_RIGHT`。

**数组有两种存法**：`Params` / `Targets` 常为以 U+0002 或 CRLF 分隔的一段文本，
`Flip/Param` 则为两个 `Item` 子节点。不能只读取 `Item` 而遗漏前一种。
官方 XML 用 `&#2;` 表示 U+0002，不满足严格 XML 1.0 字符限制；读取器单独设置
`CheckCharacters=false`，仍禁止 DTD/外部实体。XML 声明决定编码，未把通用 `LmEncoding.ReadXml` 的严格策略改宽。

## 3. LiveMakerB101–104

文件采用游戏编码，默认 CP932。行结束为 CRLF。头部依次是：

1. `LiveMakerB` 加三位源码版本。
2. 页面返回值参数类型（语料有`1/3/4`；此行空值采用原生缺省1）。
3. B104 的 CallName 行（可以为空；旧版没有）。
4. 标志行（语料为 `0`）。
5. 最大指令编号 `N`，随后 **N+1 行**属性表；属性编号从 0 开始，对应模型 `PropertyType + 1`。
6. 命令行直到 EOF。

B101–103 的属性表为明文 TAB 分隔数字；**B104 的最后一行属性表已进入 XOR 编码区**，
82 份该版本文件中最后一行都是 `47`，解码后是属性 `0`（LoadCabinet.Name）。
后续每行先十六进制解码，再逐字节 XOR `0x77`，最后按游戏编码解码：

```text
Command<TAB>Indent<TAB>Mute<TAB>NotUpdate<TAB>Color<TAB>参数…
```

图形组件参数是完整属性槽序列，包括该组件不启用的旧值；必须再按头部掩码过滤。
例如 ImgNew 的遗留 Width/Height、TileNew 的 CaptureMask、MesNew 的遗留 Count 不应送给 VM。
Timer、Sound、Cabinet 使用专门的短参数序列；Jump/PCReset 的 Label 是独立文本字段，Call 的标签可嵌入 Page。

P6-KIT3重新清点：XML的ParamType为1×40、3×1、4×1；B101/102/103全部为1；B104为1×79、3×2、4×1。
不能把“文本源码ParamType均为1”作为默认替换规则。第2行ParamType与后面的源码flags行不同，flags行没有对应的LSB头字段。

## 4. 编译与引用

- 表达式经 `ExpressionParser` 生成 LiveParser，再将工程和已知系统常量替换为字面操作数。
  不执行一般脚本来求常量；循环定义、非恒定函数调用会报错。
- 普通静音指令及静音控制块、Comment 不进入运行序列。IFDEF/IFNDEF/ENDIF 是预处理指令，
  即使编辑器保存 `Mute=1` 仍需处理；LPR 的空 Value 表示未定义，`Value=""` 才是已定义空串。
- 源 While 保存 Init/Calc/Loop，缩进标记循环体；编译成 WhileInit、While、循环体、WhileLoop。
  WhileInit/WhileLoop 的 NotUpdate 为 0；Break 指向循环后，Continue 指向 Loop 更新式；EOF 为 `0xFFFFFFFF`。
- Index 是编译后索引；LineNumber 为从 0 开始的源指令序号；生成的循环尾使用末条循环体指令的源序号。
- `Page` 支持工程常量、`.lsc:标签`、独立 Label。命名标签保留为引用字符串，由 VM 的现有标签解析器处理。
  GameSave 同样保留 `Page:标签`，Label 数值为 0；这是源脚本的符号引用表示，存档集成不能仅依赖数值 Label。
- 默认输出 LMU8，字符串是 Unicode；组件掩码遵循下节的完整参数表规则，再按属性编号排序并补空表达式。

<a id="component-rows"></a>
### 组件属性表（P6-KIT4，v117）

原版区分缺位nil和非nil空解析器；只合并源码中有值的字段会让ImgNew在读取GAL前异常，Menu也会跳过默认setter。
`NativeComponentProperties`保存以下22字节规范行（完整hex及可读枚举可由源码/调查JSON复核）：

|命令|规范属性数|样例头部支持页数 / 261|官方XML支持数 / 42|其它属性数（样例；官方XML）|
|---|---:|---:|---:|---|
|BoxNew|45|261|42|—|
|ImgNew|54|246|32|50、53；50、53|
|MesNew|56|261|31|—；58|
|Timer|6|261|42|—|
|Movie|54|248|34|51；51|
|Cinema|41|261|42|—|
|Caption|53|248|34|50；50|
|Menu|87|261|42|—|
|Button|58|246|32|54、57；54、57|
|ParticleNew|46|261|42|—|
|FireNew|41|248|34|39；39|
|Sound|14|261|42|—|
|EditNew|20|251|37|19；19|
|MemoNew|21|251|37|20；20|
|MapImgNew|43|261|42|—|
|WaveNew|38|261|42|—|
|TileNew|48|248|34|46；46|
|SliderNew|47|246|32|46；46|
|ScrollbarNew|48|246|32|47；47|
|GaugeNew|42|261|42|—|
|CGCaption|41|261|42|—|
|PrevMenuNew|31|261|42|—|
|SaveCabinet / LoadCabinet|各1|261|42|—|

选择**所有页完整头部行的众数**，不只统计实际使用该指令的页。编辑器也写出未使用组件的完整行；
例如ScrollbarNew唯一实际使用页为旧47项，但246页头和32份官方XML均为48项，因此无表源码选48。
`tmp/p6-kit4/canonical-mask-survey.json`含每种完整变体的频率、枚举名、hex、例页和原生空表达式偏移；
调查脚本`derive-component-masks.py`只读样例和官方源码，不执行原版。

编译规则：

1. **存在XML `<Param>`或B101–104表**：精确保留启用集合，包括未被命令使用的表行。
   过滤禁用/未声明的遗留字段；所有启用但未赋值的槽补空LiveParser。缺失的表行是空集合，不回退到规范集合。
2. **无表的合成源码**：全部24种行使用规范集合，并并入明确书写的扩展属性，避免丢弃已有Menu Width/Height等作者值。
   同页同类命令共用该行；各命令未指定的属性补空。例如旧探针Menu显式宽高的最终行是89项，其中87项为规范基础。
3. 空LiveParser磁盘编码为四个零字节；不求值、不生成整数0或空字符串赋值。LSB读取器不改写历史输入的表。
4. VM组件属性empty==absent；普通表达式的空值规则不变。名字是特殊入口，创建对象及Cabinet都先检查操作数数量，
   防止把空名字求为`"0"`。24类全枚举空属性与缺位的状态指纹相同。

P6-KIT5的合成验证脚本在通用编译器之外增加严格约束：`ObservedForCommand`和
`verification/editor-component-rows.json`表示样例全部行＋官方XML/B101–104表的并集，
生成器和独立审计拒绝行外构造属性。它不同于上面的众数：MesNew额外允许172/173两个padding字段。
Menu Width/Height、Cinema ZoomX/Y、PrevMenuNew OnLBtnDown、Timer Parent均不在该并集内；
套件分别采用默认菜单尺寸、原尺寸裁剪、创建后SetProp、显式Timer删除来表达实验意图。

测试覆盖全部规范行、172份官方源码的每一行、B101–104短参数补空、未使用行、禁用值过滤、
261份样例原字节往返及实际空表达式字节，kit结构测试断言所有合成页不含部分行。

原版对应表达式证实 `"エディット" ++ i - 3` 是 `"エディット" ++ (i - 3)`。
本次只对 `Core/Expressions/ExpressionParser.cs` 调整了加减/乘除与 `++` 的优先级，已有 LSB 求值器无需变化。

## 5. TextIns / 工程设置

TextIns 保存**原生富文本源码**，不是 TpWord 二进制或 Base64。52 个 TextIns 都在旧文本格式中，
包括 `<WAIT>`、`<B>`、`<FONT>`、`<RUBY>`、`<EVENT>`、`<BR>` 及 `{CGNEW …}` 等工程宏。
转换及证据边界见 [`lns.md`](lns.md)。`live.lpr` 的 `[Tag]` 是宏展开的必要输入。

两个 `live.lpr` 都是 INI；均含 640×480、启动页 `ノベルシステム\START.lsc` 和 15 个状态变量。
`VmProjectLoader.Load` 优先 LPB，没有时转用 LPR。详见 [`lpr.md`](lpr.md)。

`mes-control/novel.prj` 头为 `ln0147`，保存编辑器流程图；53 个 `.lns` 均为 `lns0100 + zlib`，
解压后为富文本编辑器二进制，9 份带 `EHP2.35` 头。它们不是 pylivemaker 导出的文本 LNS。
`runimage/*.lsc` 已包含生成的流程和 52 个 TextIns，运行此目录无需再次加载 PRJ/LNS，未新增这两种编辑器二进制的解析器。

## 与编译语料的对照边界

ADV-TYPE1 的 `ノベルシステム/` 有 **86 个脚本，全部找到样例同名 LSB**。
测试 `LscComparisonTests.CompareEverySharedNovelSystemScriptWithCompiledSample` 逐个比较：

- 按操作码做最长公共子序列对齐，Label/VarNew/VarDel 还要求名字相同，避免新增变量把后面全部错位。
- 比较 Indent、Mute、NotUpdate、所有命名参数及非空组件属性。
- 表达式展开临时寄存器，折叠纯字面算术、去掉最后的冗余赋值；比较函数/运算/左值树。
  布尔 0/1 与整数 0/1 在此对照中规范化；它不是任意表达式的等价证明。
- 脚本扩展名、命名标签/索引标签、GameSave 的分离标签规范化；循环目标比较目标指令种类。
  编译器临时名、二进制位置、源行号不作为一致性要求；精确索引执行另有循环单元测试。

### 差异分类

1. **游戏配置与模板版本差异**：背景/边框/按钮/BGM/SE 路径、字体、颜色、尺寸、显示行数、
   存档位数量 30→50、过渡时间 200→20 等。当前模板另有 REPLAYSND、Cinema 属性更新和翻转/Alpha 参数，
   样例使用较早版本。模板源独有 78 条，样例独有 9 条；后者包括样例启用的用户处理图表。
   剩余 374 个参数差异和 8 个调度/缩进差异均落在这些不同配置/不同代码块内；LCS 在改动块附近仍可能错配同类指令，
   因而不能把每个差异字段独立认定为作者的直接修改。
2. **编译规范化**：预处理、静音/注释去除、循环展开、属性掩码过滤、常量替换、符号标签转索引、
   纯字面算术折叠、旧 Flip 缺省 DifferenceOnly=false、临时寄存器与最终 Assign 差别。
3. **本读取器修正项**：XML 分隔文本数组遗漏、B104 最后一行 mask 的 XOR、遗留非启用属性、
   IFDEF 的 Mute=1 和空常量、循环调度位、BACKSURFACE/IM_RCLICK 等常量编码、`++` 优先级。
   修正后上述系统性偏差不再出现在对照中。

86 对脚本中73对指令序列一致、49对全部字段一致；4,316条对齐指令中4,083条字段一致。两版模板已有剧情/参数差，不以 LCS 等价代替编辑器的逐字节输出。逐脚本证据在原记录。

VFS 在每一层优先 `.lsb`，不存在时回退同名 `.lsc`；仍遵守翻译覆盖→散文件→归档顺序。
`VfsScriptSource` 按实际解析出的扩展名选择二进制/源码读取，源码读取时传入 `live.lpr`，随后仍经过 Transform 和缓存。
`LmVm.FromGame` 和 Player 的 `GameApplication` 通过同一 `VmProjectLoader` 取得 LPB 或 LPR。

mes-control 可从标题自然进入正文并完成两条路线；ADV-TYPE1 的 `履歴初期化`、空占位和缺失的 `0000006D.lsc` 是模板缺游戏生成结果，不能通过跳过错误变成完整游戏。

## 8. 后续集成注意

- 原生编译值 BACKSURFACE 是 `"\x01"`（多份对应源/LSB 一致）。P4-CMINT 已同步修正
  `ExpressionConstants` / `SceneGraph.NormalizeRoot`；表画面为空串，裏的组件在 Flip 后进入表。
- TextDecorator 字段在合并后采用 P2-INT 的已确认映射，见 `lns.md`；完整渲染等价仍需原生对照。
- 目前只有语料覆盖的源码版本；不支持将任意新 `.lns`/`.prj` 重新生成完整游戏。宏 `%常量名%` 展开、
  NOBR、更多原生富文本边界及其它 LSC 版本是后续项目，不把语料全通过等同于整个编辑器的重实现。

[原始证据与阶段记录](../archive/docs/formats/lsc.md)。
