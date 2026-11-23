# 扩展 LSB v1（Q12）

## 文件约定

- 文件首部增加 **4 字节 ASCII `LMU8`**（`4C 4D 55 38`），随后为原版 LSB 的 u32 版本号和全部原有布局。
  `LMU8` 唯一定义本扩展的第 1 版；将来不兼容版本使用新魔数，不能静默改变它的含义。
- 当前仍支持原版版本 103–117、TpWord ≤105；原来的版本门槛、字段宽度、数值、操作码不变。
- 所有长度前缀字符串都用**严格 UTF-8，无 BOM**，长度是字节数；涵盖路径、表达式、变量名、事件、样式、Ruby、链接和条件。
  事件 END 仍是载荷前的 `01`。没有逐串编码检测。
- TWdChar 的小端 u16 改存 **一个 UTF-16 码元**。补充平面字符用两个相邻 CharacterGlyph，先高代理、后低代理，二者使用相同样式。
  不能把完整代理对塞进单个 CharacterGlyph；不成对、被其它 glyph 分隔的代理项拒绝读写。
- `TextIns.Text` 的长度包含重新编码后的整个 TpWord，不包含文件级魔数；TpWord 自身没有新增魔数。

## API

`LsbScript.Read(bytes, gameEncoding)` 自动识别魔数；无魔数仍完全使用指定游戏编码。
`Format` 保存来源格式；`Write()` 沿用它；`Write(LsbFileFormat.Utf8)` 显式输出扩展格式，且不修改输入模型。

单独使用 TpWord 时，调用 `Read(bytes, encoding, unicodeCharacters: true)` / `Write(true)`；普通调用保持原版行为。
`UnicodeCharacters` 保存来源模式。扩展字符模型的 `Character.Text` 可以暂存一个代理码元，因此显示层应将连续字符组合成 Unicode scalar 后排版。
不能把代理码元单独交给 UTF-8 编码器。

原版字符串的 `OriginalBytes` 与未改字段字节回写保持原状；转扩展格式时统一按 `Text` 转 UTF-8，避免把原 CP932 字节误写入新文件。
因此 CP932 重复映射转扩展后保证 Unicode 语义相同，而不保证再转回 CP932 时恢复重复映射的原字节。

## 样式与翻译交换

样式区间、Ruby 和占位符属于 VNTT `message` 的交换语法，详见 [`../design/localization.md`](../design/localization.md)。
这些标记不写入 TpWord 的显示字符；回填器恢复逐 glyph 的 Decorator、链接、速度、条件和控制 glyph。

这是播放器自己的扩展，原版 LiveMaker 不读取 `LMU8`。语言覆盖层中的脚本由本播放器加载。
