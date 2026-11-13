# TextIns 页段切分与人名识别

实现：`Localization/TextPageSegmenter.cs`。这是 Phase 3 导出/回填的基础范围模型，不产生译文文件或修改 glyph 序列。

## 范围约定

1. 在 Page / Clear Return glyph 处分段。
2. 正文从首个 Character、正文 Variable 或 Image 开始，到最后一个此类 glyph 之后结束。
3. 范围为 **左闭右开**，分别给出 `Range`、`Prefix`、`Body`、`Suffix`。分隔符独立放在 `SeparatorIndex`，不属于相邻页的任何一个范围。
4. 保留空段的序号，保证页段索引可作稳定锚点；`ShouldExport` 仅在字符 glyph 数大于零时为真。
5. 正文内除 Character 和 Line Return 外的 glyph 均使 `NeedsPlaceholders` 为真。包括变量、图片、事件、空 END、HistChar、Pause、Div 等。

后续导出器可用正文范围生成 `{{LV:类型:序号}}`；这里没有提早规范化前缀/后缀，也不丢弃批次控制位。

## 人名与交叉校验

- 识别正文之前的 NAMELABEL，读取 `GetParameter(1)`。Q1 已确认 END 不是另一种事件命名空间，因此带不带 END 都识别；参数为空只是没有可导出的名字键。
- 同页 HistChar 源码经公共 lexer 扫描 `DBDirectGetStr` 的字面第三参数，去掉 `.gal` 后与名字键做序数忽略大小写比较；目录分隔符保留。
- 结果明确区分 Match、MissingHistoryExpression、Mismatch、InvalidHistoryExpression，不因缺失/不匹配而虚构名字。
- 只从 NAMELABEL 提取名字，不把独立 HistChar 推断为人名。
- `FindHistoryNameKeys()` 也可用于全量 HistChar 的独立统计。它不是通用函数求值器，动态第三参数需要后续运行时或人工处理。

## 样例结果

| 指标 | 数值 |
| --- | ---: |
| 所有页段（含空段） | 13,034 |
| 可导出的含字符页段 | 9,279 |
| 不需要占位符 | 8,753 |
| 页首有人名 | 6,461 |
| 多个人名的页 | 1 |
| NAMELABEL 与 HistChar 匹配次数 | 6,462 |
| 不同人名键 / 名字表命中 | 80 / 80 |
| 字符使用多个 Decorator 的页 | 84 |
| 使用带 Ruby Decorator 的页 | 23 |
| 带 Ruby 的 Decorator | 29 |

6,462 是名字事件数，6,461 是页数；有一页两个名字，二者不冲突。Q1 / Q13 调整后，计划中的页段与人名验收数字保持一致。

## 普查的两种前缀口径

计划正文定义包含变量和图片；附录 A 的前缀序列实际统计到**首个 Character**。因此调查分别输出：

- `PagePrefixes`：正式 Body 之前，空前缀 804 页。
- `FirstCharacterPrefixes`：首个字符之前，空前缀 755 页，对应附录 A。

序列里的事件保留 `(END)` 区别：`CREATECG(END), NAMELABEL, HistChar` 为 482 次；不带 END 的同名序列另有 10 次。若只按事件名合并会得到 492，不能误报为计划数字错误。

正文非字符统计也分别提供正式 Body 范围与“首字符至末字符之间”两种口径；后者复现附录 A 的正文变量 949、图片 278、CHANGECG 191 等数字。
