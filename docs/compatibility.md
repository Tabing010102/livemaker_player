# 兼容性语义与证据记录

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

## 研究状态索引

| 问题 | 影响 | 当前状态 |
| --- | --- | --- |
| Q1 | TpWord / ONNOTIFY | 核心已解决，COMP-0001–0006；动态状态组合继续验证 |
| Q2 | 存档 / Cabinet | 核心设计已解决，COMP-SAVE-01–04；真实 v200、PushVar 与动态恢复边界待验证 |
| Q4 | 后端输入 | [Win32 桥接方案](decisions.md#q4)已定，候选延后刷新等边界保留 |
| Q5 | TTC face | [内存拆分方案](decisions.md#q5)已迁入 Media，五个 face/本地化名称测试通过 |
| Q6 | 事件脚本 / 名字表换行 | 已解决，COMP-Q6-01–02：41/42 分支差异；TSV 导入反转义 |
| Q7 | Call / 作用域 | COMP-0010–0011；scope 3 的持久化已确认（COMP-SAVE-02），其它边界待确认 |
| Q11 | SoundFont | [许可与分发](decisions.md#q11)已有进展，随包分发待定 |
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
- 实现：默认 FirstCc111，可选 LastCc111/WholeFile；OGG 默认采用宿主明确 repeat position，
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
