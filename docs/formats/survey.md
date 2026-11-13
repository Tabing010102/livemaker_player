# dump-lsb 与 survey 验收记录

## 使用

```powershell
dotnet run --project src/LiveMaker.Cli -- dump-lsb <script.lsb>
dotnet run --project src/LiveMaker.Cli -- dump-lsb <script.lsb> --show-text --encoding 932
dotnet run --project src/LiveMaker.Cli -- survey <解包目录>
dotnet run --project src/LiveMaker.Cli -- survey <解包目录> --official-dir <官方包目录> --json
```

dump-lsb 默认隐藏字符串值和正文，显示长度、三地址码和 TpWord 数量摘要。`--show-text` 另外展开逐 glyph 的索引、字节偏移、字符/事件/变量内容及主要样式。结果不自动写入游戏目录。

survey 默认输出可读文本；`--json` 使用 System.Text.Json 源生成元数据，输出便于机器检查的完整统计，保留 CJK。文件扩展名不区分大小写。

## 文件来源与归档接入点

`Formats/Lsb/Survey/ISurveyFileSource` 只有 Files、OpenRead、可选 ArchiveInfo。目录实现使用相对 `/` 路径，支持忽略大小写查找。

当前 CLI 接入目录树；它**不推断目录文件原来是否加密/压缩**，Archive 返回 null，StorageMethods 为空。归档适配器应提供：

- VF 版本、TScramble 条目数、存储字节数；
- 每个条目的 StorageMethod；
- 解压后读取流；已知时提供 UncompressedSize，不知道时调查读取流测量，避免少算总大小。

A 线尚未合入此分支，因而 VF v102 / 2,875 TScramble / 2,484 仅加密 + 391 加密 zlib 的归档验收待接上真实来源。这是本任务已知未完成的集成点，不以写死计划数字代替读取。

## 样例完整验收

`SurveyTests.SampleSurveyMatchesEveryPlannedCommandFunctionAndTextCount` 逐项断言计划附录的全部 **53 种指令及各自次数**、**81 个编译函数及各自次数**，而不只检查种类数量。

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

带数据：60 通过；不带数据：52 通过、8 动态跳过。所有测试资源读原路径，不复制真实游戏资产入库。

合成 oracle：已有 livenyan 35 个 LSB，加上 pylivemaker 独立生成的 15 个 LSB（每个版本全部 64 指令）与 7 个 TpWord（所有 glyph 布局、版本字段、未知 ID）。另有原始字节修改、Extended 特殊值、Q1 参数/批次、Q13 转义、页段边界及人名交叉校验单元测试。
