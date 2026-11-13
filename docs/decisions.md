# 工程决策记录

本文件记录工程选择、依据、验证结果与后续修改条件。运行时语义及证据记录在
[`compatibility.md`](compatibility.md)。日期使用核实日期，不把待研究事项写成已确认结论。

## D001：工程基线（2026-11-14，已采用）

- SDK：`global.json` 固定 `10.0.404`，`rollForward=latestFeature`；解决方案为
  `LiveMakerPlayer.slnx`，全部项目为 `net10.0`（SDK 默认 C# 14）。
- `Directory.Build.props` 开启 `Nullable`、`ImplicitUsings`、`TreatWarningsAsErrors`；
  采用 SDK 自带分析器，固定 `AnalysisLevel=10.0`、`AnalysisMode=Default`，具体区域规则由
  `.editorconfig` 逐条启用。版本基线为 `0.1.0`。
- CLI 与 Player 都开启 `InvariantGlobalization`，入口注册框架内置
  `CodePagesEncodingProvider`，控制台输出使用无 BOM 的 UTF-8。
- Core 为格式与 VM 的无设备依赖层；Media 引用 Core；CLI、Player 分别引用 Core 和 Media；
  测试引用 Core 和 Media。
- 按计划不全局开启不安全代码，也不添加 `System.Text.Encoding.CodePages` 包。
- 项目以 GPL-3.0-or-later 发布；`LICENSE` 是 GNU GPL v3 全文，与参考仓库的许可正文一致。

## D002：区域无关规则的构建验证（2026-11-14，已验证）

`.editorconfig` 将 CA1304、CA1305、CA1307、CA1309、CA1310、CA1311 全部设为 `error`。
在 Core 中临时添加 `CultureAnalyzerProbe.cs`，分别调用无区域参数的 `ToUpper()`、
`double.Parse(string)`、无比较参数的 `string.Equals`、带 `CurrentCulture` 的字符串比较及
`StartsWith(string)`，执行：

```powershell
dotnet build src/LiveMaker.Core/LiveMaker.Core.csproj --no-restore
```

结果：构建按预期失败，六个规则均实际报告错误，共 7 条错误、0 条警告。探针随后删除，
正常构建恢复为 0 警告、0 错误。工作区验证日志为 `tmp/ca13xx-negative-build.log`。
这证明规则会在命令行构建中执行，而不只是编辑器提示。

## D003：依赖版本与许可（2026-11-14，已采用）

通过 NuGet V3 的 `https://api.nuget.org/v3-flatcontainer/<id>/index.json` 查询稳定版本，
以下版本统一写入 `Directory.Packages.props`；包引用预先放在各层项目中，避免 Phase 1
并行添加命令时竞争共享文件。

| 包 | 最新稳定版本 | 引用项目 | 许可与核实出处 |
| --- | --- | --- | --- |
| Raylib-cs | 8.1.0 | Player | Zlib，NuGet nuspec |
| FontStashSharp.PlatformAgnostic | 1.6.2 | Media | Zlib，NuGet nuspec |
| StbImageSharp | 2.30.16 | Core | Unlicense 或 MIT，NuGet nuspec |
| StbImageWriteSharp | 1.16.7 | Core | Public Domain，上游 README 的 License 小节；nuspec 无许可字段 |
| NVorbis | 0.10.5 | Media | MIT，包内 `LICENSE` |
| MeltySynth | 2.4.1 | Media | MIT，包内 `LICENSE.txt` |
| xunit.v3 | 4.0.3 | Tests | Apache-2.0，NuGet nuspec |
| Microsoft.Testing.Platform.MSBuild | 2.5.3 | Tests | MIT，NuGet nuspec |

`xunit.v3` 是包名；其当前稳定发布版本确实是 **4.0.3**，默认元包依赖 MTP v2 变体，
不能因包名中的 v3 而固定到旧的 3.x 版本。测试依赖都设置 `PrivateAssets=all`。

已检查的传递依赖许可：

- `FontStashSharp.Base`、`FontStashSharp.Rasterizers.StbTrueTypeSharp` 1.2.9：Zlib。
- `Cyotek.Drawing.BitmapFont` 2.0.4：MIT；`StbTrueTypeSharp` 1.26.13：Unlicense 或 MIT。
- xUnit 4.0.3 系列核心、断言及 runner 包，`xunit.analyzers` 2.3.0：Apache-2.0。
- Microsoft.Testing.Platform 2.5.3、测试扩展 2.5.2，以及 ApplicationInsights、
  Bcl.AsyncInterfaces、Win32.Registry、System.Security.AccessControl：MIT（各包 nuspec）。

出处：[StbImageWriteSharp README](https://github.com/StbSharp/StbImageWriteSharp#license)，
其余许可字段来自对应版本的 NuGet 包。后端最终选择等待 D007 的 spike 结论。

## D004：CLI 命令发现（2026-11-14，已采用）

- 每条命令独立一个文件，放在 `src/LiveMaker.Cli/Commands/`，实现 `ICliCommand`。
- 接口包含 `Name`、`Description`、`Usage` 和
  `int Execute(CommandContext context, string[] arguments)`；参数不包含命令名。
- `CliApplication` 反射扫描自身程序集中的非抽象实现类，调用公开无参构造函数。
  命令名须唯一，使用 `StringComparer.Ordinal`；帮助列表按序数排序。
- SDK 自动包含新增 `.cs` 文件，不需要修改入口、注册表或 `.csproj`。命令构造函数应无副作用。
- `CommandContext` 提供标准输出、错误输出和命令目录；命令自己解析参数。
  退出码约定：成功 0、执行失败 1、用法错误 2。
- 当前实现 `help`、`version`，支持 `--help/-h`、`--version/-v` 和命令级帮助。
- 通过临时添加一个独立命令文件，验证自动发现与帮助列表更新；严格按 UTF-8 解码子进程
  标准输出及错误输出，确认日文与中文完整。共 13 项 CLI 检查通过，临时命令已删除。
- 反射扫描以未裁剪程序集为前提。当前单文件发布不要求裁剪；未来 Native AOT 阶段再评估
  源生成目录，保留“一条命令一个文件”的开发方式。

## D005：测试运行与资源辅助类（2026-11-14，已采用）

- `global.json` 的 `test.runner` 设为 `Microsoft.Testing.Platform`，测试项目开启
  `UseMicrosoftTestingPlatformRunner`，直接执行 .NET 10 的 `dotnet test`。
- 使用原生 MTP 集成，无需 VSTest 适配器或 `Microsoft.NET.Test.Sdk`。配置依据：
  [xUnit MTP 文档](https://xunit.net/docs/getting-started/v3/microsoft-testing-platform)。
- `LiveMaker.Tests.TestSupport.TestResources` 提供：
  - `SampleGameDirectory`：`LM_SAMPLE_GAME`。
  - `OfficialDirectory`：`LM_OFFICIAL_DIR`。
  - `SampleExtractDirectory`：`LM_SAMPLE_EXTRACT`。
  - `RequireEnvironmentDirectory(name)`：读取指定环境变量；未设置或目录不存在时调用
    `Assert.Skip`，测试报告为动态跳过。应在测试方法体内使用。
  - `FixturesDirectory`、`FixturePath(params string[] segments)`：定位测试输出目录的
    `fixtures/`，不依赖当前工作目录；合成夹具由 MSBuild 自动复制。
- 夹具源自 livenyan 提交 `7b898829e69c9ab5e03df41d65057b57085738d5`，共 47 个文件、
  81,530 字节；日文文件名及二进制原样保留，全部通过源文件 SHA-256 对照。
  出处见 `tests/fixtures/README.md`。
- 冒烟测试覆盖夹具定位、CP932 解码、三类可选外部资源。已验证：未配置环境变量或
  路径不存在时均为 2 通过、3 动态跳过；三类资源均配置正确时为 5 通过。

## D006：外部测试资源基线（2026-11-14，已准备）

工作区脚本 `tool/prepare_test_resources.py` 使用 `ZipFile(metadata_encoding="cp932")`
读取官方自解压 ZIP，使用 pylivemaker 1.2.1 的 `LMArchive.read` 解密、解压 VF。
脚本和产物均位于主仓库之外；源文件只读。命令：

```powershell
uv run --with pylivemaker tool/prepare_test_resources.py
```

| 语料 | 归档条目 | 解出文件 | 核对结果 |
| --- | ---: | ---: | --- |
| ADV-TYPE1 | 190 | 171 | 91 LSC、58 GAL、1 LCM、live.lpb、live.lpr，符合预期 |
| mes-control | 604 | 555 | 53 LNS、81 LSC、304 GAL、14 LCM、4 LPM、6 LMT、18 WAV、11 OGG、save.dat，符合预期 |
| 样例 VF v102 | 2,875 | 2,875 | 261 LSB、2,319 GAL、24 JPG、27 LPM、12 LCM、2 LMT、46 MID、175 OGG，符合预期 |

官方包条目数包含目录，因此条目数与文件数不同。ADV-TYPE1 保留归档内顶层 `ADV-TYPE1/`，
例如 `tmp/official/adv-type1/ADV-TYPE1/live.lpb`；mes-control 的 `save.dat` 位于
`tmp/official/mes-control/runimage/`。VF 输出固定在 `tmp/game_pylm/`，供后续差分及 MIDI spike 使用。
三份报告分别是 `tmp/adv-type1-extraction-report.json`、`tmp/mes-control-extraction-report.json`、
`tmp/game-pylm-extraction-report.json`，失败条目与数量偏差均为空。

工作区已有 `tmp/Game_runtime.exe`；已核实长度为 1,977,856 字节，SHA-256 与
`Game.exe` 的对应前缀相同，可直接供 IDA 使用。

## D007：后端选型（待填）

- 状态：等待协调者合并 S2 技术验证结论。
- 当前包引用：Raylib-cs 8.1.0。
- 待记录：窗口、离屏纹理、着色器、音频回调结果，以及 Q4 对最终后端选择的影响。

## Q1：带前缀文本事件的派发规则（待填）

- 状态：等待协调者合并 S3 的 IDA 研究。
- 待记录：`\x01` 前缀的处理、ONNOTIFY 派发路径、来源地址及证据。
- 对应语义应同时登记在 `compatibility.md`。

## Q4：中文 IME（待填）

- 状态：等待协调者合并 S2 技术验证结论。
- 待记录：组合文本、候选框位置、提交文本路径与后端约束。

## Q5：TTC 字体 face 选择（待填）

- 状态：等待协调者合并 S2 技术验证结论。
- 待记录：FontStashSharp 的 TTC 处理、face 选择能力及所需适配。
