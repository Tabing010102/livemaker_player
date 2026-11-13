# Phase 0：Q1 事件派发与 Q13 字符串转义

核实日期：2026-11-14。整理自工作区 `tmp/notes/ida-q1-q13.md`、`ida-landmarks.md`
及 `q1-q13-data-evidence.json`。语义登记见 [`compatibility.md`](../compatibility.md)。

**IDA 地址统一指向 `tmp/Game_runtime.exe`，ImageBase = `0x10000`，均为 VA。**
目标为样例运行时的 1,977,856 字节前缀、32 位 Delphi；身份和完整入口表见
[运行时地图](ida-landmarks.md)。原研究以关键分支汇编、官方手册与样例数据交叉验证，未运行原游戏动态对照。

## 1. 结论

| 问题 | 结论 | 可信等级 |
| --- | --- | --- |
| Q1 前缀 | `\x01` 编码 `<EVENT END>`，加载时删除并保存为批次结束标志；非空载荷仍走 ONNOTIFY | 确认 |
| Q1 时机 | 连续事件收集成批，END 截断本轮收集，待已显示字符渐显结束后依序进入脚本队列 | 确认所追踪路径；完整调度组合待补验 |
| Q1 空 END | 原始载荷仅 `\x01` 时，只保留批次边界，不生成空名字 ONNOTIFY | 确认 |
| 参数 | Delphi `TStrings.SetTextStr` 拆行；`@ParamStr` 越界返回空串 | 确认 |
| 历史与快进 | END 不是历史、已读或 skip 位；CallHist 不重放的整体判断另有状态路径依据 | 前缀用途确认；历史整体较可信 |
| Q13 | 只识别 `\n`、`\\`、`\"`，其余原样保留；`\n` 输出 CRLF | 确认 |
| 逻辑字符 | 原版按 DBCS 逻辑字符扫描，不把日文字符的尾字节 `5C` 当作反斜杠 | 确认算法，依赖原版日文 ACP |
| 编译后字符串 | 长度前缀的字符串操作数直接加载，不再转义 | 确认 |

<a id="q1"></a>
## 2. Q1：从磁盘到 ONNOTIFY

### 加载和 `<EVENT END>` 的对应

官方 `ref/livenyan/docs/livenovel/text.html` 的 `<EVENT>` 表格（原 HTML 第 2033–2048 行）
说明：连续 EVENT 通常连续执行；END 指定立即执行到该事件为止的一批。

| 入口或分支 | 已确认行为 |
| --- | --- |
| `0x1587E4` → `0x158718` | 读取 TpWord、创建对应 glyph |
| `TWdOpeEvent` VMT `0x1521F8` 的 `+0x120` → `0x15A4C0` | 读取长度前缀 ANSI 载荷 |
| `0x15A523..0x15A55A` | 首字符等于 `01` 时删除它，并设对象 `+0x1C` 为真；载荷在 `+0x20` |
| `0x15A58C` | 长度为 1 的 Delphi 字符串常量，内容 `01` |
| `0x15A5C0` / `0x15A598` | 分别把 END 返回为 0/1、克隆载荷和 END |
| `0x1579CC` 的 case `0x18`，`0x158148..0x1581C9` | 解析 EVENT 的 VALUE；存在 END 属性时前置 `01` |
| `0x158664` / `0x158670` | END 属性名 / `01` 常量 |

因此前缀在加载时就与载荷分离，脚本收到的事件名没有前缀；保留 `EndBatch` 是必要的，
不能只删除字节，也不能把它建模成“引擎内置事件”。

### 收集、提交和调度

调用链：`0x12FF88 TLiveMes_UpdateTextPlayback` → `0x1559DC TWdPage_AdvanceText_CollectAndFlushEvents`
→ `0x158700 TTpWord_InvokeEventCallback` → `0x130830 TLiveMes_OnTpWordEvent_QueueOnNotify`
→ `0x17150C TTimerList_QueueScriptEvent` → `0x18C34C TProject_DispatchPendingCompoEvent`。

1. `0x155C76..0x155D27` 按 glyph 类识别事件；存在 ONNOTIFY 时，向 `TWdPage+0x40`
   的待发串追加载荷，事件之间用 TAB（常量 `0x155F70`）分隔。
2. 当前事件 VMT `+0xA0` 返回 END，或下一个 glyph 不是事件时，停止本轮收集。
   END 也通过共用 glyph delay 路径影响播放推进，不能将“分批”简化成无时间影响的字符串删除。
3. `0x155E9E..0x155F40` 只在待发串非空且 `page+0x2C` 待渐显列表为空时提交。
4. `0x78F78/0x78FF4` 按 TAB 拆批，依序调 `0x158700`，没有为前缀/无前缀分设处理器。
5. `0x12F1AC` 将 TTpWord `+0x68/+0x6C` 回调绑定至消息框 `0x130830`。
   `0x130984` 设置消息框 `+0xF0` ONNOTIFY，并令 `TTpWord+0x80` 等于脚本串非空。
   没有 ONNOTIFY 时不派发；该路径没有按 PAUSE、NAMELABEL、MOTION 等名字提供原生兜底。

模型应保存原始载荷字节供往返，另暴露去前缀载荷及 END；执行层用事件批次与脚本队列。
游戏脚本负责 PAUSE、WAIT、MOTION 等行为。播放器若实现无 ONNOTIFY 的最小兜底，那是额外策略。

### 参数与发送者

`0x130830` 通过 VMT `+0x514`（getter `0x13096C`）取 ONNOTIFY，再用 TStringList
VMT `+0x2C` → **`0x22920 RTL_TStrings_SetTextStr`** 拆单个载荷。精确规则：

- CRLF、单 CR、单 LF 都是行分隔符；CR 后若紧跟 LF，一并消耗。
- 内部空行保留；末尾分隔符不再增加一个空参数；空输入为零行；遇 NUL 截止。
- 例如 `NAMELABEL\r\n` 只有一个参数。`@ParamStr[1]` 仍得到空串，但不是第二项确实存在。

`0x130921` 调 `0x17150C` 入队，sender 是消息框，事件种类为 **`0x21 / 33`**；
属性 `PR_ONNOTIFY` 则为 **`0x22 / 34`**，不可混用。
TTimerData 保存脚本 `+0x8`、sender `+0xC`、种类 `+0x10`、参数数组 `+0x18`。
`0x18C34C` 保存原执行上下文，载入目标脚本与可选标签，将参数放入 `TProject+0x24`，sender 放入 `+0x2C`。
`0x18C744` 返回参数数目；`0x18C750` 越界返回空串；`0x18C788` 返回 sender 的组件名。

### 空 END 与数据对照

原始字符串仅 `\x01` 时，加载后载荷为空、END 为真。本批没有已有事件时待发串仍为空；
已有事件时只形成末尾 TAB，`0x78FF4` 不输出末尾空项。因此不产生额外的空名字通知，
但仍结束本轮收集。

样例 261 个 LSB、3,252 个 TextIns、30,706 个事件 glyph 中，有 3,248 个这样的空 END。
它们之后直到 TextIns 末尾的全部 glyph 只有两种：

| 完整尾部 | 次数 |
| --- | ---: |
| `MESEND` | 2,822 |
| `NOREPAGE`, `MESEND` | 426 |

这表明结束处理前存在批次边界，不是隐含 MESEND 或占位人名。
样例 `ノベルシステム/メッセージボックス/イベント.lsb` 为 v117、895 条指令，
有 41 个无前缀事件名判断，无空名字分支。官方 ADV-TYPE1 的同名 `.lsc` 有 42 个分支，
仅多 `REPLAYSND`；四个 MesNew 将 ONNOTIFY 绑定到此脚本。

### 历史、已读与快进边界

已追踪分支仅将 END 用于分批和延时，没有据此查询历史、已读或 skip 状态。
CallHist 经 `0x1946F4` → `0x11035C` 设置消息模式 `+0xFC=2`、播放页 `+0xC8=-1`；
普通 `0x12FF88` 仅在播放页非负时推进，故“历史显示整体不重放文本事件”较可信。
该规则不区分前缀，且未穷举历史返回、读档恢复、场景回想重新执行、各类快进与等待组合。

<a id="q13"></a>
## 3. Q13：表达式文本与编译后字符串

官方 `calc.html` 的“文字列 / エスケープシーケンス”只列三种转义。
`0x1739F0 ExprText_ExtractQuotedLiteral_Unescape` 补足精确含义：

| 输入 | 输出 | 关键分支 |
| --- | --- | --- |
| `\"` | 一个双引号，不结束当前字符串 | `0x173A7D..0x173A8A` 的 `0x22` 比较 |
| `\\` | 一个反斜杠 | 同处 `0x5C` 比较 |
| `\n` | CRLF，即 `0D 0A` | 同处 `0x6E` 比较；常量 `0x173AD8` |
| 其它，如 `\301`、`\q`、`\r`、`\t` | 保留反斜杠与后续字符 | 无删除、数值转换或报错分支 |

不支持 C/Python 式八进制、十六进制或 Unicode 转义。
`0x173A33` 取逻辑字符，`0x173A47` 判断结束引号，`0x173A6B` 只比较完整逻辑字符 `0x005C`。

### DBCS 字符边界

`0x6E9B8 Legacy_JLength` 调 `IsDBCSLeadByte`，`0x6E7E0` 换算字符下标到字节偏移，
`0x6EF98 Legacy_JCharAt` 遇双字节字符返回 `(lead << 8) | trail`。
日文 ACP 下 `ソ=83 5C`、`表=95 5C` 均不等于单个 `005C`，尾字节不会再次独立扫描。
原版依赖系统 ACP；播放器应先按游戏编码解码，再按 Unicode 逻辑字符处理 ASCII 引号与反斜杠。
样例的 80 个名字键未包含这种尾字节字符，此结论来自算法，不是这些键的实测。

### 源码入口与已编译操作数

- `0x15AAAC`：变量 glyph 版本 `<102` 读 LiveParser，`>=102` 读表达式源码字符串。
- `0x15AB8C`：源码路径经 `0x17BE94` 编译、写入/加载内存流，再调 `0x17D8F0` 求值；HistChar 继承此路径。
- `Calc()` 的 builtin 136 在 `0x185B98` 调同一个编译器；`0x17C368` 调 `0x1739F0` 提取带引号字面量。
- `0x17A3B0` 的字符串分支 `0x17A5AC..0x17A647` 只去外围引号，写 type 4、字节长度和字节串，无第二轮转义。
- `0x17AB5C` 的 type 4 分支 `0x17ACFC..0x17AD54` 读长度和原字节，经 `0x176CD0` 直接赋值。

所以已编译字符串中的字面 `\n` 不在加载时变成换行；只有后来送进 Calc 等源码解析入口才受该语法处理。
名字表值的字面 `\n` 在历史文本中何时转换仍属 Q6。

### 名字键交叉验证

6,500 个 HistChar 共有 80 个不同表达式/名字键，全部能原样匹配名字表。
26 个键含目录反斜杠，共 372 次引用；短文件名例 `モブ\301◆◆魔物A.gal` 被引用 89 次，
其中 `5C 33 30 31` 是反斜杠加 `301`，不能删反斜杠或按八进制解码。
数据摘要是静态交叉检查，不替代执行原版 lexer 的动态测试。

<a id="verification"></a>
## 4. 数据复核与本地证据

在工作区根目录执行（Python 依赖 pylivemaker 1.2.1）：

```powershell
uv run --with pylivemaker python -X utf8 tmp/notes/verify_q1_q13_data.py
```

2026-11-14 文档整理时**再次执行，退出码 0，所有断言通过**。脚本只读样例和官方输入，
但会重建 `tmp/notes/` 的下列三份派生报告；逐份比较执行前后的 SHA-256，均未改变：

| 派生文件 | 重跑后 SHA-256（与重跑前相同） |
| --- | --- |
| `q1-q13-data-evidence.json` | `C3C06CDA4DCE3BD4E72F0A2A27C9BE5A2E00681F5D900909D02E58277BAA972F` |
| `sample-event-handler.txt` | `C1211BF9AF274B7EA0888A3FC89329CB4606A8FEB39BC3AB5E5329B8CAC0271C` |
| `official-event-handler.txt` | `72493BA0ACEB769AB8FCC8A384519D576F16A81432DE768DDCFFC276E71F843F` |

断言包括 30,706 个事件、两种空 END 完整尾部计数、80 个名字键全部存在、四个官方绑定、
官方与样例事件集合仅差 `REPLAYSND`。输出仍为 261 个 LSB、3,252 个 TextIns、6,500 个 HistChar，
结论没有变化。JSON 与脚本/官方资源转存保留在工作区，不随研究文档入库。

本页引用的手册 UTF-8 阅读副本在 `tmp/notes/manual/`，第一出处仍是
`ref/livenyan/docs/livenovel/` 的原始 Shift_JIS HTML；未把这些资源复制到仓库。
