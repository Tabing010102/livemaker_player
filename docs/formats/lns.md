# 原生 TextIns 富文本编译与 LNS 编辑器文件

## 两种容易混淆的“LNS”

`Formats/Lns/LnsCompiler` 编译的是 **LSC 的 TextIns 标记字符串**。
mes-control 的 53 个磁盘 `.lns` 是 `lns0100 + zlib` 二进制富文本编辑器文件，9 个解压块带 `EHP2.35` 头，
其它以对象数量/属性开始。`novel.prj` 是 `ln0147` 流程图二进制。这两个编辑器容器未实现读取；
官方 `runimage/` 已生成可执行流程与文本内容，不是运行依赖。

pylivemaker 的 LNSCompiler 主要处理它自己输出的 `<STYLE ID>`、`<TXSPD>` 等反编译格式，
并非完整的原生工程宏编译器。这里以官方手册 `text.html` 和官方源 TextIns 为依据实现。

## 语料与转换

52 个 TextIns 的显式标签包含 WAIT 604 次、BR 287 次、B 266 对、FONT 163 对、EVENT 48 次、RUBY 2 对。
大括号宏包括 C 332 次、FACE 274 次、CG 68 次、CGNEW 27 次、PLAYSND 31 次等。

宏先从当前工程 `[Tag]` 按名称取得模板，空白分词（支持引号参数），再将 `%1`、`%2`、`%10` 等完整数字占位符替换。
缺少实参为空串；未知宏、未知标签、递归超过 32 层会报错。不能把 `{CGNEW …}` 自行解释为名为 CGNEW 的系统事件：
两个工程定义的 CREATECG 参数数量甚至不同。

| 标记 | TpWord 表示 |
| --- | --- |
| 普通字符 | Unicode CharacterGlyph；非 BMP 使用两个连续码元 |
| BR | Return(Line) |
| CLEAR / C 宏展开 | Return(Page)，保留停页/ONPLAYEND 路径 |
| WAIT VALUE | 后续字符速度，默认 50 ms；负数原位保存在 u32 字段 |
| EVENT VALUE / END | Payload、EndBatch；属性中的 `\n` 转 CRLF，空 END 仍保留 |
| FONT / B / I / U / S / RUBY | 可嵌套样式栈、Decorator 表和引用计数 |
| VAR / HISTCHAR | 表达式源码字符串，后者只用于历史 |
| IMG | 图片源、hover/down 源、对齐和边距 |
| DIV / INDENT / UNDENT | 行布局操作 |
| A / IF | Link / Condition 表、引用计数和 glyph 索引 |

输出 TpWord v105 / Unicode，以承载全部模型字段。正文的物理换行不产生 BR；显示换行由标签控制。
`\\`、`\{`、`\}`、`\<`、`\>` 作为转义字符处理；属性只解释支持的转义，未知反斜杠组合保留。
富文本 `<EVENT END>` 的语义沿用既有 Q1 实现，不在读取器内执行游戏事件。

## 样式字段与合并后的证据

样例 TpWord 的大多数默认 Decorator 为：
`Unknown2=-1, Unknown3=-1, Unknown4=0, Unknown5=0, Unknown6=0, Unknown7=-1, Unknown8="", Ruby="", Unknown10=-1, Unknown11=-1`。
实际带颜色/名字/Ruby 的记录支持 **Unknown2=COLORREF、Unknown8=字体名、Ruby=注音** 的映射。
源码 `#RRGGBB` 转为 Windows COLORREF（红蓝换位）。

合并 main `d33281b` 后，P2-INT 的 COMP-INT-02 提供了原生 FONT 编译分支、字段读取和 setter 的偏移闭环。
最终映射已据此修正并用合成 FONT/B 测试锁定：Unknown3=边色、Unknown4=字号、Unknown5=字体样式位、
Unknown6=AA 标志、Unknown7=边宽、Unknown10=阴影位置、Unknown11=阴影色。
1/2/4/8 分别为粗体/斜体/下划线/删除线；未指定 AA 维持默认 0。
保留模型原有 Unknown 命名，避免影响格式往返和翻译协议。这里复用已合并的研究证据；本任务没有使用 IDA、编辑器或桌面自动化。

`NOBR` 不在本语料使用范围，不能误写成 AA 标志；目前遇到该标签明确报不支持。
全部样式的原版逐像素对照仍未完成。

条件/链接已有模型承载，不等于当前 VM/Media 已执行完整条件排版；宏 `%常量名%` 等未被这 52 个块使用的扩展尚未实现。
真实正文、样式、控制串不复制进仓库；测试只使用合成片段及环境变量指定的外部语料。
