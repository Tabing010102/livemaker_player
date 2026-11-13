# LPR 工程配置

入口 `LprProject.Read(bytes, encoding)`；`ToProject()` 转为既有 `LpbProject` 供 VM 初始化。

## 文件形态与有效数据

两份官方 `live.lpr` 都是 CP932 INI。读取使用 `LmEncoding.DecodeText`，因此有 BOM 时覆盖游戏编码。
按第一个 `=` 分割，不展开反斜杠或 `%`；节/键按序数忽略大小写，保留未知节。

| 节 | 内容 / 运行用途 |
| --- | --- |
| Setting | Title、ScrSizeX/Y、FullScrSizeX/Y、StartPage、EndPage、Registry、PassCode 等 |
| Const | 成对 NameN / ValueN，表达式源码；非空 Value 才是当前定义 |
| StatusVar | NameN / TypeN / ValueN；类型 1 整数、2 实数、3 布尔、4 字符串 |
| Tag | NameN / ValueN，TextIns 的 `{宏 参数…}` 定义 |
| Message | CHANGEMEDIA、EXIT |
| ConstChange / TagChange | 编辑器变更记录，不应覆盖 Const / Tag |
| Build / Install / Update / Opend / PackFont | 打包/编辑器信息，直接运行不使用 |

运行时优先 `live.lpb`；缺失时使用 LPR。即使 LPB 存在，读取 `.lsc` 仍需 LPR 的常量和文本宏。

## 两份工程实测

| 工程 | 分辨率 | 启动页 | 状态变量 | 常量项（含空定义） | 宏 |
| --- | --- | --- | ---: | ---: | ---: |
| ADV-TYPE1 | 640×480 | ノベルシステム\START.lsc | 15 | 423 | 34 |
| mes-control/runimage | 640×480 | ノベルシステム\START.lsc | 15 | 280 | 31 |

两份全屏尺寸也都是 640×480。状态初值包括音量 1000、文字速度 128、各种开关与名字串，
经工程常量编译、按 Type 转换后交给 VM 的 Status 作用域声明。

LPR 足以替代缺失 LPB 的**启动、分辨率、状态初值**，无需安装官方编辑器或生成二进制设置文件。
这不包含 LPB 的目录/盘号表；直接散目录运行也不需要该表。`ToProject` 是运行适配，不提供 LPB 写回或原始未知标志逐字节等价保证。

## 定义与宏的两个陷阱

- `ValueN=` 表示未定义，不能把空表达式求成整数 0 后误判 IFDEF 为真。
- `<EVENT VALUE="...\n%1">` 的 `\n` 应先留在宏定义里，展开进原生富文本属性时才变成 CRLF。
  INI 解码阶段不应提前解释它；`ConstChange` 中同名的空 Value 也不是对有效常量的删除命令。

来源：两个官方文件、对应样例 LSB 的常量消除/预处理结果；置信度高。
完整源脚本加载、ADV 模板缺少生成脚本的限制见 [`lsc.md`](lsc.md)。
