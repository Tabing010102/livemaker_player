# LPB 工程设置读取

`LpbProject.Read(data, encoding)` 支持与参考实现一致的 **103–117** 版本区间。

布局依据 pylivemaker `lpb.py`、样例/ADV 两份 LPB 及目标 PE。`LpbWriter.Write` 对称写原始串和尾部，可显式替换目录表；`WriteLinked` 为归档链接 init/exit 脚本引用。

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

## SystemSettings 后的目录/盘号表

`18CD67→7989C` 与 `797C4` 确认 `u32 count + (长度前缀 path,u32 disk)[]`；`ReadFolders()` 解析而 `UnparsedTail` 仍保留原字节。样例 3,949 字节/112 项、官方394字节/11项，恰好到 EOF，盘号均0；跨盘定位未全验。Flag3(v113+) 是 StopOnDeactive，旧版0；Flag4 涉媒体检查。语义见 COMP-VM-08 / COMP-KIT-02。

[原始证据与阶段记录](../archive/docs/formats/lpb.md)。
