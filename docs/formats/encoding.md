# 游戏编码与 LegacyByteView

## LmEncoding

`src/LiveMaker.Core/Text/LmEncoding.cs` 封装每个游戏明确选择的编码，默认 CP932。构造函数接受代码页整数、编码名称或 `System.Text.Encoding`。例如：

```csharp
var japanese = new LmEncoding();
var chinese = new LmEncoding("gbk");
Encoding encoding = japanese.GameEncoding;
```

支持 `cp932 / CP932 / 932 / shift_jis` 等常用写法；通用 `cp<整数>` 别名由本层转换，因为框架并不接受所有这样的名称。静态初始化注册框架自带 `CodePagesEncodingProvider`，未新增 NuGet 包。`GameEncoding` 使用异常 fallback，避免默默丢弃非法文件名或无法编码的写入内容。

资源解码规则（设计依据：计划 §6.2）：

- `Decode / Encode`：原始二进制格式内的字符串，严格按游戏编码处理，不探测 BOM。
- `ReadText / ReadTextFile / DecodeText`：TXT/TSV 有 UTF-8、UTF-16 或 UTF-32 BOM 时使用 BOM 指定编码，否则使用游戏编码。
- `ReadXml / DecodeXml`：交给 XML 字节读取器按声明与 BOM 解码；未声明时使用 XML 标准的 UTF-8 默认值，不套用游戏编码。保留空白和行号，不展开外部实体。
- 不做逐字符串 UTF-8 检测。测试中 `C2 A9` 同时是合法 UTF-8，但无 BOM 时按 CP932 得到半角 `ﾂｩ`。
- 二进制读取器接收 `GameEncoding`；文件级 Unicode 魔数另见 [LMU8](lsb-extended.md)。

## 官方手册的字节规则

第一出处为 `ref/livenyan/docs/livenovel/calc.html`，按 CP932 解码。以下规则与例子均直接来自该手册，可信度高：

| 函数 | 单位和起点 | 官方示例 |
| --- | --- | --- |
| `Length` | 字节数 | `Length("あ") == 2` |
| `Copy` | 从 1 起的字节位置；数量省略到末尾 | `Copy("あいうえお", 3, 2) == "い"` |
| `Delete` | 从 1 起的字节位置；数量省略到末尾 | 从 `"あいうえお"` 删除 `(3, 2)` 得 `"あうえお"` |
| `Insert` | 从 1 起的字节位置 | 在 `"あいうえお"` 的 3 插入 `"かき"` 得 `"あかきいうえお"` |
| `FixStr` | 去掉末尾残留的双字节首字节 | `FixStr(Copy("あい", 1, 3)) == "あ"` |
| `JLength / JCopy / JDelete / JInsert` | 字符单位 | `JLength("あ") == 1` |
| `Pos` | 文字描述未明确单位，但示例明确是字节位置 | **`Pos("うえ", "あいうえお") == 5`** |
| `JPos` | 字符位置，找不到为 0 | `JPos("うえ", "あいうえお") == 3` |

因此计划中“Pos 暂按字节”的结论得到手册示例直接支持，可由协调者补入统一兼容性记录。

## Unicode 内部字符串的映射

`new LegacyByteView(encoding)` 提供 `Length`、`Copy`、`Delete`、`Insert`、`Pos`；默认编码同样为 CP932。`FixStr`、`JLength / JCopy / JDelete / JInsert / JPos` 为静态方法。

```csharp
var bytes = new LegacyByteView(new LmEncoding("cp932").GameEncoding);
int length = bytes.Length("あ");
string sliced = bytes.Copy("あい", 1, 3);
string fixedText = LegacyByteView.FixStr(sliced);
string changed = bytes.Insert("かき", "あいうえお", 3);
```

这是计划指定的 Unicode 兼容模型，并非把 VM 字符串降级成原始字节数组：

1. 按 Unicode 标量（`Rune`）迭代；能表示的字符按指定游戏编码字节数计数，无法表示的字符按 **2 字节** 计数，不把它改成 `?`。例如 CP932 下 `汉`、`𠀀`、emoji 均保留原字符并计 2。
2. 半角片假名仍按 CP932 的 1 字节计数；CP932 用户定义区字符也保持其真正字节宽度。
3. 在字符中间截断时使用保留的非字符码点：`LeadBytePlaceholder = U+FDD0` 表示保留的首部字节，`TrailBytePlaceholder = U+FDD1` 表示从字符中段开始保留的尾部字节；每个占位符计 1 字节。它们避开 CP932 实际支持的私用区。
4. `FixStr` 仅移除末尾的首部占位符，不移除内部占位符或尾部占位符。例如 `Copy("あ", 1, 1)` 得首部占位符，`Copy("あ", 2, 1)` 得尾部占位符。
5. 在双字节字符中间插入/删除会分别保留两侧残片。占位符是 VM 临时语义，不能代表原字符的精确字节身份；后续拼接不会自动复原原字符。它们不应用于序列化未修改原版字符串。
6. `J*` 按 Unicode 标量计数，补充平面字符计 1，代理对不会切断；这属于播放器的 Unicode 扩展设计，原 CP932 手册没有代理对情形。
7. `Pos` 做序数字符串搜索，再把前缀换算成字节位置；不模拟在某个双字节字符尾字节里匹配任意 ASCII 的原始字节搜索。常规完整字符搜索与手册例子一致。

边界约定：`Copy / JCopy` 索引小于 1 或数量不大于 0 时返回空串；`Delete / JDelete` 在同样情况下保持原值；插入位置夹到首尾；空搜索串或不存在的搜索串返回 0；巨大长度不产生整数溢出。这些未在手册中规定的越界行为采用明确的宿主约定，尚未逐项对照原版运行时。

原手册里的 `Delete / Insert` 修改传入变量，本层返回新字符串；Phase 2 函数库负责把返回结果写回对应的 VM 变量。

## 验证与后续边界

测试位于 `tests/LiveMaker.Tests/Text/`，覆盖手册例子、CP932/GBK/UTF-8 的显式选择、BOM、XML 声明、半角片假名、不可编码汉字、补充平面字符、实际 CP932 私用字符、字节残片、首尾与整数边界。

未加入 `System.Text.Encoding.CodePages` 包；未修改中央包管理或项目引用。原始 LSB 字符串的原字节保留、TWdChar 和扩展 LSB 格式由相应格式层负责。本层只为其提供统一编码与函数库换算接口。
