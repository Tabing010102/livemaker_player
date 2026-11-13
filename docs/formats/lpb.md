# LPB 工程设置读取

`LpbProject.Read(data, encoding)` 支持与参考实现一致的 **103–117** 版本区间。

依据：`ref/pylivemaker/src/livemaker/lpb.py`（GPL-3.0-or-later）；尺寸对的含义另以 livenyan `game.rs` 和两份实测文件交叉验证。无 LPB 写入 API；原始字符串和未知尾部均保存，便于后续补全。

## 已读取字段

| 字段 | 布局/门槛 |
| --- | --- |
| Version | u32 |
| ProjectName | u32 字节长 + 游戏编码字符串 |
| Width / Height / SecondaryWidth / SecondaryHeight | 四个 i32 |
| InitialScript | 字符串 |
| ExitScript | >109 |
| ProjectDirectory、Unknown3、Flag1 | 字符串、u32、u8 |
| Flag2 | >=106 |
| AudioFormats | >=109，字符串 |
| Flag3 / Flag4 / Flag5 | >=113 / >=114 / >=116，u8 |
| InsertDiskPrompt / ExitPrompt | 字符串 |
| SystemSettings | u32 数量，每项为 type:u8、name:string、按类型编码的值 |

系统设置复用 LiveParser 操作数的 Integer / Extended80 / Boolean / String 表示；这里不处理变量引用值。

## 分辨率与验证

- 样例 `live.lpb`：v117，**800×600**，第二对也是 800×600，初始脚本非空。
- 官方 `adv-type1/ADV-TYPE1/live.lpb`：v117，**640×480**，第二对也是 640×480，初始脚本非空。
- 当前解开的官方包仅有这一份 `.lpb`；mes-control 工程使用其它工程文件。

第一对作为模型的逻辑尺寸暴露。两对尺寸不同的时候如何解释，尚无本次样本或手册证据；不把 livenyan 的“任选第一个合理尺寸”启发式作为已确认语义。

## 未知尾部

pylivemaker 的结构在 SystemSettings 后结束，但实际文件并未结束：

| 文件 | 总字节 | 已读到偏移 | 未解析尾部 |
| --- | ---: | ---: | ---: |
| 样例 live.lpb | 4,623 | 674 | 3,949 |
| 官方 ADV-TYPE1 live.lpb | 989 | 595 | 394 |

`UnparsedTail` 与 `UnparsedTailOffset` 保留上述数据，不丢弃原字节。P2-VM 已通过 IDA 补齐尾部结构：
`ReadFolders()` 扩展方法读取 `u32 count + (length-prefixed path, u32 disk)[]`。
样例为 112 项，官方为 11 项，恰好消费到 EOF；当前两个样本盘号均为 0。
读取入口为 `0x18CD67 → 0x7989C`（TFolderDiskList），对称写入口 `0x797C4`。
布局已确认，跨盘查找语义仍未验证；没有增加 LPB 写回 API。见 COMP-VM-08。
