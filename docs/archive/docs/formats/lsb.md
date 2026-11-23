# LSB 二进制脚本格式层

## 范围与依据

- `LsbScript.Read(ReadOnlyMemory<byte>, Encoding)` / `Write()` 支持 LSB **103–117**；64 个指令 ID 均有读写布局。
- 格式依据：`ref/pylivemaker/src/livemaker/lsb/{lmscript,command,core}.py`（Peter Rowlands / tinfoil，GPL-3.0-or-later）。本项目同许可证；数值表与字段布局由此移植。
- `ref/livenyan/src/lsb/` 仅作结构交叉参考。这里不执行指令，也不把该原型的运行时行为视为已确认语义。
- 已验证：样例全部 **261 个 v117 脚本，93,944 条指令，15,391,878 字节**，解析后逐字节重建相同；已有的 35 个合成脚本也全部往返。
- pylivemaker 1.2.1 独立生成的 15 个版本夹具分别包含全部 64 个指令。生成器在 `tests/LiveMaker.Tests/Lsb/Reference/generate_fixtures.py`，只含合成数据。

## 文件结构

所有整数为小端。文件头没有字符串魔数：

| 字段 | 编码 |
| --- | --- |
| Version | u32 |
| ParamType | u8，页面返回值类型；新建默认1，读取后原样保留 |
| CommandTypeCount | u32 |
| ParameterStreamSize | u32 |
| 参数掩码 | `CommandTypeCount × ParameterStreamSize` 字节 |
| 指令数 | u32 |
| 指令 | 按指令数依次读取 |

参数掩码的每个字节按最低位到最高位解释；**bit 0 对应属性 ID 1，即 PR_NAME**，不是 PR_NONE。组件指令按置位属性的 ID 递增顺序保存 LiveParser，没有单独的参数数量。

### 完整组件行与空表达式（P6-KIT4）

原版按掩码分配解析器：**缺位 = nil；置位+空表达式 = 非nil解析器、列表长度0**。
后者的二进制是单个u32零，即`00 00 00 00`，不是`Assign(0)`或`Assign("")`。
样例实际LSB空属性位置已独立逐操作计算并核对原始字节；261份文件继续逐字节往返。

原版并不保证缺位安全：ImgNew无条件复制`PR_DELAY`解析器，缺位导致nil读取；公共组件应用对缺位则直接跳过，
不会触发空解析器的默认setter。详见[COMP-KIT4-01](../compatibility.md#comp-kit4-01)。
源编译必须保留显式参数表，或采用[无表源码的24类规范行](lsc.md#component-rows)。
**二进制读写仍原样保留每页的版本化掩码**；这里的编译要求不是把历史LSB全部改成统一表。

### ParamType（P6-KIT3，2026-11-15）

以前的`Flags`命名错误。`TPage`构造`0x18AFCC`在`+4`写1；加载器`0x18B4E8`先读u32版本到`+0x594`，
再读这个字节到`+4`。`TComCall_Execute`的`0x18F5C3–0x18F5CE`按被调页类型创建返回值对象，存入调用帧`+0x24`。
它不是`@ParamStr`入参数组的类型：后者是独立的字符串列表。

| 值（工厂按`type & 0x7f`） | Delphi类 / VMT | 标量存储 |
|---:|---|---|
| 0 | `TParamVar` / `0x17327C` | 变量引用；需要已绑定的变量项，不适合作为默认返回值 |
| 1 | `TParamInt` / `0x172E74` | i32，构造初值0 |
| 2 | `TParamFloat` / `0x172F78` | 10字节Extended，构造初值0 |
| 3 | `TParamFlag` / `0x173080` | 字节布尔，构造初值false |
| 4 | `TParamStr` / `0x17318C` | Delphi托管ANSI字符串，构造初值空串 |

工厂`0x1742D8`的0分支调用通用构造器，但传入的是`TParamVar`类引用，并非裸TObject。
未绑定的`TParamVar+0x0C=0`使写入成为no-op，读取返回0/空串；因此会破坏`@Result`/Call结果。
静态证据不能推出“0使所有页面一律不执行”，更不能单凭此证明实机黑屏的唯一原因。

来源：IDA会话`c6c57ab5`，`tmp/Game_runtime.exe`，imagebase=`0x10000`；类名RTTI、工厂汇编、Call及返回访问路径交叉核实，以上字段/类映射为高置信。
样例261页：1×258、3×2、4×1；官方源码172页：1×167、3×3、4×2。LSC编译器保留声明，缺省1；
二进制读取器仍保留0及高位原字节以保证无损往返，不把既有输入悄悄改写。

每条指令的公共头为 `type:u8, indent:u32, mute:u8, notUpdate:u8, lineNumber:u32`，共 11 字节。`Mute` / `NotUpdate` 保留原始字节，不规范化为 0/1。不存在 pylivemaker 的伪 LSC/XML 输出中的 `Color` 二进制字段。

`LsbCommand` 提供原始 `Index`、`Offset`、`LineNumber`，三者不可互相替代，尤其循环相关指令可能共享行号。插入的新指令/新 glyph 的来源位置为 -1；写入不会擅自重编号行号或跳转引用。

## 参数 API

- `Arguments` 按名称保存字段；`Get<T>(name)` 提供类型检查。字段值为 `LsbString`、`LiveParser`、`List<LiveParser>`、`LabelReference`、`TpWord`、`byte` 或 `uint`。
- `Components` 保存 `ComponentParameter(PropertyType, LiveParser)`，保留属性 ID。
- `Text` 返回 TextIns 的 TpWord；其它指令返回 null。
- `Expressions()` 枚举普通参数、参数数组、组件参数以及旧版 TpWord 中的编译变量表达式。
- 字段顺序与版本条件集中在 `CommandSchema`，读写共用；写出时校验组件属性顺序与文件头掩码一致。

主要版本门槛：

| 字段 | 起始版本 |
| --- | --- |
| GameSave.Label | 105 |
| Wait / TextIns / MovieStop / Flip 的 StopEvent | 107 |
| PropMotion.Paused | 108 |
| CallHist.FormatName、FormatHist.Target | 111 |
| Flip.DifferenceOnly | 117 |

Flip.Param 固定有两个表达式，不带数组长度；Flip.Targets、Call.Params、Cabinet.Targets 带 u32 数量。SaveCabinet / LoadCabinet 先读取组件参数，再读取 Act 与 Targets。

## 字符串与浮点的无损性

`LsbString` 同时持有 `Text`、明确的 `Encoding`、`OriginalBytes`。只有文本与最初解码结果不同才重新编码；设回原文后恢复使用原始字节。因此 CP932 的重复映射、不能由编码器重建的原始字节都不会污染未编辑字段。

`FromText(text, encoding)` 创建没有原始字节的 Unicode 文本，`HasOriginalBytes` / `IsUnmodified` 可区分来源。不做逐字符串编码探测；Phase 3 已实现显式 `LMU8` 文件级 UTF-8 / Unicode TWdChar 格式，定义见 [`lsb-extended.md`](lsb-extended.md)。原版读写路径保持原字节往返。

统一使用 `LmEncoding.GameEncoding` 后，需要注意 .NET 的 CP932 表实现细节：合法重复映射 **87 90 → U+2252（≒）** 被放在 decoder best-fit 表中，`DecoderExceptionFallback` 会拒绝它。`LsbString` 首先严格解码；仅在 CP932 解码失败时，逐逻辑字符查询默认 decoder 表中的非替代映射。未定义/截断输入仍拒绝，原始字节仍原样保存；新文本的编码仍使用调用方的严格 encoder，不允许悄悄写成替代字符。

该行为以 .NET 10 实测和[官方字符编码文档的 Best-Fit Fallback 说明](https://learn.microsoft.com/dotnet/standard/base-types/character-encoding#best-fit-fallback)为依据。当前 CP932 默认 decoder 的替代字符是 U+30FB；实现通过截断的首字节取得此值并排除它，合法的 81 45（・）仍由严格路径正常解码。测试同时覆盖 87 90、混合 ASCII/ソ、截断首字节、非法尾字节和未定义字节对。

LiveParser 操作数的磁盘类型：0 变量名，1 i32，2 十字节 Extended，3 u8 布尔/标志，4 字符串。所有字符串操作数直接解码，**不做源码转义处理**。

`Extended80.RawBytes` 保留符号、显式整数位、15 位指数和 64 位有效数，包括非标准值及 NaN payload。`Value` 仅提供 double 近似视图；写回始终写原来的十字节。`FromDouble()` 可创建明确修改后的值，支持零、负零、double 次正规数及无穷大。

三地址码每项为 `operator:u8, result:string, operandCount:u32, [function:u8], operands[]`。function 仅在操作符 11 时出现。枚举有 171 个已知函数，但未知函数 ID 仍作为数值保存；格式读取不会执行函数。

## 错误与后续边界

- 读操作对长度、数量、剩余字节做边界检查；LSB / TpWord 要求完整消费输入，异常给出字节位置，指令异常另给索引和行号。
- 未知指令或操作数类型拒绝解析，因为其长度无法可靠确定；未知 TpWord glyph 的规则见 `tpword.md`。
- 样式表引用、标签目标是否存在、参数个数是否满足函数语义属于后续 VM/校验层；格式层保留原数据。
- 编码由调用方通过 `new LmEncoding(...).GameEncoding` 注入；CLI 与本格式测试已统一使用该入口，不直接注册代码页 provider。上面的重复映射兼容限定在保留原字节的 `LsbString`，没有修改 A 线的文件名/TXT 编码策略。
