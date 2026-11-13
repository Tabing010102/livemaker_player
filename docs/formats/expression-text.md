# 表达式源码词法层

词法实现：`Expressions/ExpressionLexer.cs`。P2-VM 新增 `ExpressionParser`，将 token 编译为
LiveParser 三地址操作；与原编译格式共用 `ExpressionEvaluator`。执行层 API、转换规则及边界见
[`design/vm.md`](../design/vm.md) 和 COMP-VM-02/06/07。

`Tokenize(source)` 返回带 UTF-16 `Start` / `Length` 的 token；`Text` 是原始源码切片，字符串 token 的 `Value` 是解转义后的值，其它 token 的 Value 等于 Text。末尾总有 End token。词法错误带源码位置。

识别标识符（含日文/Unicode）、`@` 系统变量、数字、双引号字符串、运算符、圆括号、方括号与逗号。数字扫描包括小数、指数、`$` 十六进制和 `0x` 形式；是否为运行时允许的完整语法应由后续解析器校验，词法接受不代表已确认全部计算语义。

`FindFunctionCalls(source)` 只识别标识符后接左圆括号的调用位置；不会把字符串中的 `Fake()` 误算成调用。静态普查把变量 glyph 的源码与可解析的 Calc 字符串入口分开计数。动态拼接的 Calc 参数单独计数，不猜测其结果。

## Q13：字符串规则（已确认）

来源优先级：官方手册 `ref/livenyan/docs/livenovel/calc.html`；协调者提供的 IDA 研究 `tmp/notes/ida-q1-q13.md`，`0x1739F0`、`0x173A7D..0x173A8A`、CRLF 常量 `0x173AD8`。

| 源码 | Value |
| --- | --- |
| `\n` | **CRLF**（不是单个 LF） |
| `\\` | 一个反斜杠 |
| `\"` | 双引号 |
| 其它组合，如 `\301`、`\q`、`\r`、`\t` | 保留反斜杠与后续字符，不解释八进制 |

词法层在游戏编码解码后的 Unicode 字符串上扫描。CP932 的 ソ / 表 虽然尾字节都是 5C，但不会被误识别为反斜杠。测试覆盖它们紧邻已知和未知转义的情形。

**二进制 LiveParser 的 String 操作数不经过此规则。** 磁盘上的两个字面字符 `\n` 仍是两个字符；只有其后来作为 Calc 源码等入口时，才进行源码解析。

实测：6,500 个 HistChar 源码里找到 6,500 次 `DBDirectGetStr`；80 个名字键中 26 个含单反斜杠，共 372 次引用，全部可与名字表原样匹配。所有样例变量源码均词法解析成功。
