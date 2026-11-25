# 脚本与资源普查：入口、分母和校验

```powershell
dotnet run --project src/LiveMaker.Cli -- dump-lsb <脚本.lsb> --encoding 932
dotnet run --project src/LiveMaker.Cli -- survey <EXE或游戏目录或解包目录> --encoding cp932 --official-dir <官方目录> --json
```

`dump-lsb` 默认隐藏正文和字符串值，显示长度、三地址码和 TpWord 摘要；`--show-text` 才显示 glyph、偏移与样式。`survey` 输出可读摘要或 UTF-8 JSON。**计数是静态语料，不是可执行路线覆盖率**，后者另查[路线与检查点](../design/release.md#route-checkpoints)。

- 从归档进入时，对 `VfArchive.Entries` 计数，不计宿主 EXE/DLL；`GameSurveyFileSource` 负责释放 VFS。zlib 的未知解压长度在读取时测量，不算成零。纯目录没有 Archive/StorageMethods。引用的名字表仍经 VFS 查找，散文件覆盖、大小写折叠及 BOM 生效。
- 样例 VF102 起点 1,977,856、目录 188,965 字节；2,875 项 TScramble（Encrypted 2,484，EncryptedZlib 391，EncryptionFlag 0/1 为 2,873/2）。存储、去头和解码后各为 349,000,135 / 348,977,135 / 363,905,531 字节。来源：[VF 格式](archive.md)及对原包/解包树的独立比较。

| 样例统计 | 值 |
|---|---|
| v117 脚本 / 脚本字节 / 指令 | 261 / 15,391,878 / 93,944；53 种指令、81 个已编译函数。 |
| TextIns / 含字符 TextIns / 含字脚本 | 3,252 / 2,541 / 135；TpWord 全为102。 |
| 字符 / 事件 / 正文变量 / HistChar / 行内图 | 292,669 / 30,706 / 1,170 / 6,500 / 280；带 END 的事件18,987 个，不带11,719 个。 |
| 页段 / 无占位符 / 页首人名 | 9,279 / 8,753 / 6,461。覆盖率键与[页段划分](page-segments.md)一致。 |
| 名字表行 / 实有名字图片 / 行尾字面 `\n` | 各91；正文的80种名字键全部命中。源码 `DBDirectGetStr` 6,500 次。 |
| PR_TEXT | 22 个非空字符串常量、49 个表达式，都是组件参数；SetProp 指令/函数无命中字面项。译文共9,301条，见[本地化](../design/localization.md)。 |
| 动画与图像 | 12 LCM 中11个112、履歴ボックス为108。GaleX200/106/105 为2,231/62/26；早期149/4/2只来自155项抽样。 |

`--official-dir` 的事件表提取器按声明编码读 ADV-TYPE1 XML，允许 `&#2;`，禁用 DTD；不能据普通 `@ParamStr[0]` 比较断定 ONNOTIFY。模板事件42种，样例41种（少 REPLAYSND）。该 XML 普查不扫描 mes-control 的 LiveMakerB104；[源码读取器](lsc.md)另支持 B101–104。

验证入口：[CLI 普查检查](../../tests/LiveMaker.Tests/Lsb/VerifySurveyCli.ps1)核编码、默认隐藏正文、错误退出码及三种资源入口。合成 oracle 包括 livenyan 的35个 LSB、pylivemaker 生成的15个全指令 LSB 和7个 TpWord；样例逐项比53种指令和81函数各自次数，而非只比种类数。完整逐项统计、分位数及当时的运行记录见[原普查](../archive/docs/formats/survey.md)。
