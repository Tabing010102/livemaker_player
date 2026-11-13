# dump-lsb 与 survey 验收记录

## 使用

```powershell
dotnet run --project src/LiveMaker.Cli -- dump-lsb <script.lsb>
dotnet run --project src/LiveMaker.Cli -- dump-lsb <script.lsb> --show-text --encoding 932
dotnet run --project src/LiveMaker.Cli -- survey <Game.exe或游戏目录或解包目录>
dotnet run --project src/LiveMaker.Cli -- survey <Game.exe> --encoding cp932 --official-dir <官方包目录> --json
```

dump-lsb 默认隐藏字符串值和正文，显示长度、三地址码和 TpWord 数量摘要。`--show-text` 另外展开逐 glyph 的索引、字节偏移、字符/事件/变量内容及主要样式。结果不自动写入游戏目录。

survey 默认输出可读文本；`--json` 使用 System.Text.Json 源生成元数据，输出便于机器检查的完整统计，保留 CJK。文件扩展名不区分大小写。

## 文件来源与归档集成

`Formats/Lsb/Survey/ISurveyFileSource` 提供 Files、OpenRead、可选 ArchiveInfo，以及资源引用入口 TryOpenResource。目录实现通过 `GamePath` 规范化相对路径。

已合入 main `f51950d` 的 A 线实现。CLI 使用 `GameSurveyFileSource.Open(path, encoding)`，接受 EXE / DAT / EXT、游戏目录与解包目录；它拥有并释放 `GameFileSystem` 及其 VF 实例。归档存在时，清单来自真实 `VfArchive.Entries`，OpenRead 使用 `VfArchive.Read(entry)`，提供：

- VF 版本、条目数、TScramble 条目数、存储/载荷字节数、归档偏移、目录大小、来源种类、EncryptionFlag 计数；
- 每个条目的 StorageMethod；
- 解压后读取流；已知时提供 UncompressedSize，尚未读取的 zlib 条目为 null，调查实际读取并测量，避免漏算解压总大小。

样例 EXE 和游戏目录都得到 **VF v102、2,875 个条目/TScramble、Encrypted 2,484、EncryptedZlib 391**。存储总字节 349,000,135，去 TScramble 头后 348,977,135，解压后 363,905,531；EncryptionFlag 为 0 的 2,873 项、为 1 的 2 项。EXE 归档偏移 1,977,856，目录 188,965 字节。所有数字由读取结果生成。

归档清单与大小统计针对原包，避免把宿主 EXE、DLL 等误算为资源条目。名字表引用通过 VFS 查找：请求 `グラフィック\\名前\\名前.txt` 可以命中归档中的 `名前.TXT`，散文件覆盖也生效；TXT/TSV 通过 `LmEncoding.ReadText` 处理 BOM。合成测试验证 UTF-8 BOM 的中文名字表可以覆盖 CP932 原表。未找到归档的目录按解包树统计，Archive 为 null、StorageMethods 为空。

## 样例完整验收

`SurveyTests.SampleSurveyMatchesEveryPlannedCommandFunctionAndTextCount` 分别从 **EXE、游戏目录、解包目录** 逐项断言计划附录的全部 **53 种指令及各自次数**、**81 个编译函数及各自次数**，而不只检查种类数量；三种入口的脚本/文本/页段数字一致。

| 指标 | 实测 |
| --- | ---: |
| 文件总数 / 解压后总字节 | 2,875 / 363,905,531 |
| 脚本 / 脚本字节 / 指令 | 261 / 15,391,878 / 93,944 |
| 脚本版本 | 全部 117 |
| TextIns / 含字符 TextIns / 含文字脚本 | 3,252 / 2,541 / 135 |
| TpWord 版本 | 全部 102 |
| 字符 / 事件 glyph | 292,669 / 30,706 |
| 正文变量 / HistChar / 行内图片 | 1,170 / 6,500 / 280 |
| 翻页 / 换行 / Div | 9,782 / 8,433 / 4 |
| 无事件、变量、图片的含字 TextIns | 1 |
| 含字 TextIns 翻页数均值 / P90 / 最大 | 3.70996 / 8 / 111 |
| 页段数 / 无占位符 / 页首人名 | 9,279 / 8,753 / 6,461 |
| 页字符数均值 / P90 / 最大 | 31.54101 / 60 / 791 |
| 名字表行 / 图片 / 行尾字面 `\n` | 91 / 91 / 91 |
| 不同名字键 / 命中 / 缺失 | 80 / 80 / 0 |
| 带 END / 不带 END 的事件 | 18,987 / 11,719 |
| 源码函数 DBDirectGetStr | 6,500 |
| 无法静态恢复源码的 Calc 参数 | 5 |
| 源码词法错误 | 0 |

文件类型、BGM（46 MIDI + 6 OGG）、音效（169 OGG，按目录列出）、所有事件名、CREATECG / CHANGECG 源类型、两种页前缀、两种正文非字符范围均完整输出。资源列表包括 TXT / TSV / LPM。

PR_TEXT 的静态调查覆盖组件参数、SetProp 指令与编译 SetProp 函数，跟踪编译器临时变量的字面赋值及符号属性 ID。样例组件参数有 22 个字符串常量、49 个表达式；这还不是可翻译非空文本条数，导出时应进一步检查值与语境。

## 附录中的官方事件表

`--official-dir` 按 XML 声明编码读取官方 `イベント.lsc`，提取 `@ParamStr[0] == "…"` 比较。允许原文件使用的 `&#2;` 等控制字符引用，禁用 DTD。

这里保留专用 XML reader 的 `CheckCharacters=false`，因为通用 `LmEncoding.ReadXml` 的严格 XML 1.0 检查会拒绝官方 LSC 的控制字符引用；代码页注册仍由 `LmEncoding` 统一负责。

- ADV-TYPE1 XML 模板：42 个名字，全部在测试中逐项断言。
- 样例编译事件脚本：41 个，少 `REPLAYSND`。
- 其它脚本的 `@ParamStr[0]` 比较也以候选列表呈现，不断言这些普通参数比较一定来自 ONNOTIFY。
- mes-control 的旧 `LiveMakerB104` 文本 LSC 不属 XML，暂不扫描；没有把它错误交给 XML 读取器。

## 计划数字的更正与补充

1. **LCM 版本确有一处计划误差**：全量头部扫描为 11 个 `LiveCinema112`，另一个 `ノベルシステム/画像/履歴ボックス.lcm` 为 `LiveCinema108`；由独立 Python 直接读取文件头复核。
2. GAL 全量为 GaleX200 2,231、Gale106 62、Gale105 26。计划中的 149/4/2 是 155 个文件的抽样，二者不冲突。
3. 前缀序列的 755、482 与正文范围的 804、492 是口径/END 合并区别，详见 `page-segments.md`，不是解析错误。
4. 两份 LPB 均有参考实现未描述的尾部，详见 `lpb.md`。

## 验证命令

在 `wt/p1-lsb` 执行：

```powershell
dotnet build
$env:LM_SAMPLE_GAME = 'D:\OpenSourceProjects\livemaker_player\exapmle\G-RJ124341-Ver1.07'
$env:LM_SAMPLE_EXTRACT = 'D:\OpenSourceProjects\livemaker_player\tmp\game_pylm'
$env:LM_OFFICIAL_DIR = 'D:\OpenSourceProjects\livemaker_player\tmp\official'
dotnet test
Remove-Item Env:LM_SAMPLE_GAME,Env:LM_SAMPLE_EXTRACT,Env:LM_OFFICIAL_DIR
dotnet test
```

合并 A 线并完成集成后：带数据 **115 通过**；不带数据 **102 通过、13 动态跳过**。构建 0 警告、0 错误。所有测试资源读原路径，不复制真实游戏资产入库。

CLI 集成验证：`pwsh -NoProfile -File tests/LiveMaker.Tests/Lsb/VerifySurveyCli.ps1`（先构建）。覆盖 `cp932` / `932` 参数、归档元数据、显式 UTF-8 输出、默认隐藏正文、错误退出码；设置资源环境变量时，额外验证 EXE / 游戏目录 / 解包目录三个入口和官方事件表。

合成 oracle：已有 livenyan 35 个 LSB，加上 pylivemaker 独立生成的 15 个 LSB（每个版本全部 64 指令）与 7 个 TpWord（所有 glyph 布局、版本字段、未知 ID）。另有原始字节修改、Extended 特殊值、Q1 参数/批次、Q13 转义、页段边界及人名交叉校验单元测试。
