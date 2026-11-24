# TpWord 与文本事件

## 结构与版本

`TpWord` 的版本独立于 LSB。头为 ASCII `TpWord` 加三位十进制版本，随后为 Decorator 表、可选 Condition / Link 表、glyph 数量和序列。TextIns 外层另有 u32 字节长度。

实现覆盖参考定义中的 105 及以前布局；合成夹具独立验证 **99–105**，样例全部 **v102**。大于 105 的版本明确拒绝，避免默认为未知未来格式猜测布局。

| 门槛 | 布局变化 |
| --- | --- |
| 100 | Decorator.Unknown7 从 u8 变为 u32，增加 Unknown10 / Unknown11 |
| 101 | 变量增加 Unknown3 与旧链接字符串 |
| 102 | 变量/HistChar 从 LiveParser 变为表达式源码字符串 |
| 103 | 图片增加 HoverSource |
| 104 | 增加 Condition 表及已知 glyph 的 Condition ID |
| 105 | 链接字符串改成 Link ID；增加 Link 表、Div padding/noheight、图片 margins/downsource |

glyph 类型：Character(1)、Div(2)、Return(3)、Indent(4)、Undent(5)、Event(6)、Variable(7)、Image(9)、HistChar(10)。其它值以 `UnknownGlyph` 保留一个字节，与 pylivemaker 的末尾 Byte 回退一致，不虚构额外字段。

Return 的种类为 Line(0)、Page(1)、Pause(2)、Clear(3)。Decorator、Ruby、链接、条件、速度是表或 glyph 字段，不是额外的字符 glyph。所有参考定义中的未知字段也完整保存。

`CharacterGlyph.Character` 是保留原始字节的 `LsbString`。磁盘为小端 u16，但内容值按双字节编码排列：高字节为零时取低字节，否则高字节是首字节、低字节是尾字节。例如 ソ 的编码 83 5C，磁盘字节为 **5C 83**。该路径没有 UTF-8 探测，也不做表达式转义。

以上是原版路径。Phase 3 的 `LMU8` 文件使用 UTF-16 码元 TWdChar（代理对两个 glyph），其余字符串为 UTF-8；单独读写 TpWord 必须显式传入 Unicode 模式，见 [`lsb-extended.md`](lsb-extended.md)。

**源编译选择最老无损布局**：样例 `1587E4` 装饰表后直接取 glyph 数；现代 `161D44` 自104读条件表、自105读链接表。104+ 的条件索引不能用 −1，无条件项使用空目标名列表；105+ 补空链接并重映射引用。读取现有块仍保原版本与数据。来源：[原生布局](../compatibility.md#comp-native-p6)、[条件的手册和实包证据](../compatibility.md#comp-drill-text)。

## Q1：END 批次标志（已确认）

来源：官方手册 `text.html` 的 `<EVENT END>` 与[样例原版事件路径](../research/ida/text.md)（`Game_runtime.exe`，ImageBase `0x10000`）：

- `0x15A4C0` 加载事件，剥离首个 01 并单独保存 END。
- `0x1579CC` 的 EVENT 编译分支将 END 写成此前缀。
- `0x1559DC` 收集事件并按 END 结束当前连续批次。
- `0x130830` 将非空载荷送入消息框 ONNOTIFY；不是根据此前缀区分引擎内置事件。

模型因此为：

- `Payload`：**不含磁盘前缀**的 `LsbString`；
- `EndBatch`：可独立编辑的批次结束标志；
- `OriginalBytes`：包括最初磁盘前缀的字节视图；
- `IsBatchBoundaryOnly`：空载荷的 END，用于后续播放器识别纯边界。

写回使用 `EndBatch` 重建前缀，并写 Payload 的原始字节；修改标志不会重新编码载荷。样例在调整模型后仍有 261/261 LSB 逐字节相同。

只含 `01` 的 3,248 个事件 glyph 必须保留，但自身不派发空名字通知。样例中后面的完整 glyph 尾部仅有 `MESEND`（2,822）及 `NOREPAGE, MESEND`（426）两种。空 END 在正文范围内仍是需要保留的控制位置；不能因“不派发”而删除。

格式层不实现播放批次队列、渐显等待或 ONNOTIFY 调度，它为后续 VM 提供完整的 END 信息。

## 参数拆行（已确认）

`EventGlyph.Parameters` / `SplitParameters()` 复现 `TStrings.SetTextStr`（IDA `0x22920`）：

1. CRLF、单 CR、单 LF 均结束一行；内部空行保留。
2. 末尾分隔符不额外产生终端空项；空输入得到零项。
3. NUL 截断。
4. `GetParameter(index)` 越界返回空串，与 `@ParamStr[index]` 一致；索引 0 是事件名。

例如 `NAMELABEL\r\n` 只有一项，但读取参数 1 仍得空串；`EVENT\r\n\r\n` 有两项，第二项是内部空行。

`Arguments` 不含事件名，便于静态调查；`Name` 不带 END 前缀。调查仍按 `EndBatch` 分别计数，以便与计划附录 A 比较。

[原始证据与阶段记录](../archive/docs/formats/tpword.md)。
