# 完整函数库与非图形指令（P6-FUNC）

## 1. 范围、清单与测试口径

`CalcFunction` 实际为 **171 项，编号 0–170**，不是任务描述中的约 179 项。
基线 `a1e55df` 有 117 项分派、54 项缺失。本轮补齐后：

- 已实现且有语义测试：171；已实现但无语义测试：0；未实现函数分派：0。
- `FunctionSemanticsTests.Cases` 按枚举顺序提供每项的手册例子、返回值或可观察的副作用；
  清单测试逐项比较枚举，防止新增函数漏列。实际执行也断言不出现 `unimpl:func`。
- 59 项指令有执行分派检查；明确例外为 `ParticleNew / FireNew / MemoNew / MapImgNew / WaveNew`。
  这五项归 P6-VISUAL；其成果合并时应移除相应例外。
- 附录 A 的 81 项历史清单保留，继续核对真实游戏普查；没有以扩展后的总数替换历史统计。

下表列出全部函数；**各行内的每一个函数均为“已实现且有语义测试”**。
测试名称是 `FunctionSemanticsTests.ManualContractAndConcreteDispatch(函数名, …)`；
复杂状态边界另见 `ExtendedFunctionTests`、原有 VM/DB/表达式测试。

| 编号 | 函数 |
|---|---|
| 0–7 | IntToStr、IntToHex、GetProp、SetProp、GetArraySize、Length、JLength、Copy |
| 8–15 | JCopy、Delete、JDelete、Insert、JInsert、CompareStr、CompareText、Pos |
| 16–23 | JPos、Trim、JTrim、Exists、Not、SetArray、FillMem、CopyMem |
| 24–31 | GetCheck、SetCheck、Random、GetSaveCaption、ArrayToString、StringToArray、IndexOfStr、SortStr |
| 32–39 | ListCompo、ToClientX、ToClientY、ToScreenX、ToScreenY、Int、Float、Sin |
| 40–47 | Cos、Tan、ArcSin、ArcCos、ArcTan、ArcTan2、Hypot、IndexOfMenu |
| 48–55 | Abs、Fabs、VarExists、EncodeDate、EncodeTime、DecodeDate、DecodeTime、GetYear |
| 56–63 | GetMonth、GetDay、GetHour、GetMin、GetSec、GetWeek、GetWeekStr、GetWeekJStr |
| 64–71 | FixStr、GetDisplayMode、AddArray、InsertArray、DeleteArray、InPrimary、CopyArray、FileExists |
| 72–79 | LoadTextFile、LowerCase、UpperCase、ExtractFilePath、ExtractFileName、ExtractFileExt、IsPathDelimiter、AddBackSlash |
| 80–87 | ChangeFileExt、IsDelimiter、StringOfChar、StringReplace、AssignTemp、HanToZen、ZenToHan、DBCreateTable |
| 88–95 | DBSetActive、DBAddField、DBSetRecNo、DBInsert、DBDelete、DBGetInt、DBSetInt、DBGetFloat |
| 96–103 | DBSetFloat、DBGetBool、DBSetBool、DBGetStr、DBSetStr、DBRecordCount、DBFindFirst、DBFindLast |
| 104–111 | DBFindNext、DBFindPrior、DBLocate、DBLoadTsvFile、DBDirectGetInt、DBDirectSetInt、DBDirectGetFloat、DBDirectSetFloat |
| 112–119 | DBDirectGetBool、DBDirectSetBool、DBDirectGetStr、DBDirectSetStr、DBCopyTable、DBDeleteTable、DBInsertTable、DBCopy |
| 120–127 | DBClearTable、DBSort、DBGetActive、DBGetRecNo、DBClearRecord、SetWallPaper、Min、Max |
| 128–135 | Fmin、Fmax、GetVarType、GetEnabled、SetEnabled、AddDelimiter、ListSaveCaption、OpenUrl |
| 136–143 | Calc、SaveScreen、StrToIntDef、StrToFloatDef、GetVisible、SetVisible、GetHistoryCount、GetHistoryMaxCount |
| 144–151 | SetHistoryMaxCount、GetGroupIndex、GetSelected、SetSelected、SelectOpenFile、SelectSaveFile、SelectDirectory、ExtractFile |
| 152–159 | Chr、Ord、InCabinet、PushVar、PopVar、DeleteStack、CopyFile、DBGetTableCount |
| 160–167 | DBGetTable、CreateObject、DeleteObject、GetItem、UniqueArray、TrimArray、GetImeOpened、SetImeOpened |
| 168–170 | Alert、GetCinemaProp、SetCinemaProp |

基线缺失的 54 项为：EncodeDate、EncodeTime、DecodeDate、DecodeTime、GetYear、GetMonth、GetDay、
GetHour、GetMin、GetSec、GetWeek、GetWeekStr、GetWeekJStr、HanToZen、ZenToHan、DBAddField、
DBSetRecNo、DBInsert、DBDelete、DBGetInt、DBSetInt、DBGetFloat、DBSetFloat、DBGetBool、DBSetBool、
DBGetStr、DBSetStr、DBFindFirst、DBFindLast、DBFindNext、DBFindPrior、DBLocate、DBDirectSetInt、
DBDirectSetFloat、DBDirectSetBool、DBDirectSetStr、DBCopyTable、DBInsertTable、DBCopy、DBClearTable、
DBSort、DBGetRecNo、DBClearRecord、ListSaveCaption、SelectOpenFile、SelectSaveFile、SelectDirectory、
PushVar、PopVar、GetImeOpened、SetImeOpened、Alert、GetCinemaProp、SetCinemaProp。

## 2. 变量值栈与调用栈

`PushVar("a", "b", …)` 的参数是**变量名称字符串**。原版将每个实参转换为字符串，
在当前作用域查找变量，把类型、名称、全部维度与元素写入一个组。缺失名称跳过；
即使没有找到变量，也压入空组。没有对象地址、作用域或调用深度字段。

`PopVar()` 弹出最后一组，按名称重新查找**弹出时可见的变量**；同类型时替换完整值并保持声明身份，
缺失时创建普通全局变量，异类型时替换该声明。数组维度和字符串均深拷贝。
空栈的 Pop 也是成功操作。Call 返回、DeleteStack 均不自动弹出这套值栈。
因此在子例程保存局部 `a`，返回后 Pop 到调用者的全局 `a`，会恢复所保存的值。

`DeleteStack(n)` 的 n 是按压入次序排列的**返回帧**，不包含当前执行帧；同时清理该层自动变量、
局部变量，较深声明的 owner depth 下移。原有实现与 `187225..1872DE` 相符。

原生 v200 slot 使用已有 `VariableStack / PushedVariables / PushedVariable` 树；
类型为 i32，组直接串接，没有人为添加长度前缀。映射集中在 `LmVm.VariableStackSave.cs`。
v138 没有这个字段；从 v138 导入后新建立的栈写到哈希绑定的 `LegacyVariableStack` companion，
避免在保留旧版本结构的重存中丢失状态。v200 的 Unicode 字符串继续利用通用字符串 companion。
普通变量栈随 GameLoad 回滚；scope 3 值自身仍遵循 Q2，只有显式 Pop 才会覆盖当前值。

原版读取非空 PushVar 存档的静态疑点仍保留，见 `save-and-cabinet.md` §5；播放器不会复制该疑似缺陷。

## 3. 内存 DB

实现分在 `FunctionLibrary.Database.cs` 与 `MemoryTable.Operations.cs`。

| 项目 | 行为与出处 |
|---|---|
| 创建 | 激活指定表；重复创建普通表会清空列与行，重复以 status=true 创建则保留内容。IDA `10BCCC` |
| 字段 | 支持 PT_INT/FLOAT/BOOL/STR；字符串长度为 CP932 逻辑字节容量，原生保存宽度另加一个 NUL 字节。`109E54` |
| 插入 | 追加并选中新行；省略字段用类型默认值。多余实参忽略。`184639..18475D` 先插入，再按序号逐项设置 |
| 删除 | 删除当前行并选择下一行；删除末行则选新末行，空表选 -1。返回值按手册成功为 TRUE |
| 游标 | 从 0 开始；SetRecNo(负数) 取消选择。越过上界、FindNext/FindPrior 到边界失败且不移动。`10A52C/10A6A4/10A6E4` |
| 查找 | FindFirst/Last/Next/Prior 是游标移动；Locate 才按条件查找。支持多字段、忽略大小写、部分一致。比较按查询值类型取字段值 |
| Direct | 指定表、条件和列；取首个匹配项。读写不改变活动表或游标；Get 失败返回调用者默认值。`10BE5C/10BF98` |
| 拷贝 | CopyTable 覆盖已存在目标的结构与选中行，拒绝自身；InsertTable/Copy 追加，要求字段名称、类型、容量一致 |
| 排序 | 多字段及对应反向数组；字符串按序数比较，数字按值比较。排序后游标保留**序号**。相同键稳定排序是本实现的确定性选择 |
| 清理 | ClearRecord 只清行；ClearTable 清全部表；Reset 只清普通表，并取消活动表选择 |
| 持久性 | 普通表进 slot；status 表进 STATUSSAVEDATA，GameLoad 不回滚，沿用 Q2 |
| TSV | 首行定义字段，缺省字符串长度 80；数据先按 Q6 反转义再 TAB 分列，读 VFS，BOM/游戏编码规则不变 |

样例运行时 `DBDelete` 的底层函数 `10A76C` 在真正删除后仍返回零，疑似原版缺陷。
当前采用手册的成功 TRUE；若实际游戏依赖该缺陷，需由实机结果决定是否加兼容选项。

## 4. 日期、字符串与数组

- 日时值采用 Delphi/OLE Automation 的 1899-12-30 零点与一天为 1 的单位；
  EncodeTime 为天的小数部分，Decode 写回三个 lvalue；星期日为 1，英文名完整、日文名单字。
  数学、格式化与排序不读宿主区域设置。VM 的当前日期仍来自注入的 CalendarEpoch 与虚拟时钟。
- HanToZen/ZenToHan 使用原版 CP932 映射表，不对整个字符串做 Unicode NFKC。
  半角引号转 `” / ’`，反斜线转 `￥`，反引号转 `‘`；处理カ/サ/タ/ハ行的浊音与半浊音组合。
  原版 `ｳﾞ` 为 `ウ゛`，不是额外合成为 `ヴ`。HanToZen 丢弃 ASCII 控制符；
  CP932 之外的 Unicode 文本保留。证据为 `6F028` 的分支和 `6F9E0..6FC08` 常量。
- SortStr、UniqueArray、TrimArray 已有实现，本轮增加每项的明确顺序/结果断言。
  字节字符串函数仍使用 LegacyByteView；J 系列以 Unicode 逻辑字符处理。

## 5. 文件与宿主交互

`Core/Host/SystemInteractions.cs` 是独立的 partial 接口扩展，避免占用媒体接口的实现位置。

| 函数 | Player | 无头/隐藏自动运行 |
|---|---|---|
| SelectOpenFile / SelectSaveFile / SelectDirectory | Unicode 原生文件/目录对话框；成功写回 lvalue，目录加尾 `\`；取消不改原值 | FALSE，不弹窗 |
| LoadTextFile / FileExists | VFS；显式选中的外部文件通过只读挂载读取 | 相同 VFS |
| CopyFile / ExtractFile | mem:/save:，或播放器存档根内的相对/完整路径；Extract 支持文件数组、单目录通配、覆盖确认参数 | Core 桩不导出；隐藏 Player 可导出到自己的根目录，无覆盖确认能力时拒绝需要确认的覆盖 |
| Alert | Unicode MessageBox | FALSE |
| OpenUrl | 系统浏览器，http/https/mailto | FALSE |
| SetWallPaper | VFS 图片或当前画面转换为播放器目录中的 BMP，调用 Windows 壁纸设置 | FALSE |
| GetImeOpened / SetImeOpened | 只接受存在的 Edit；活动控件读写 IMM 状态，未激活控件记住待应用的状态 | FALSE |
| ListSaveCaption | 列出现存非空标题及槽号；编号升序，无 30 槽硬限制 | 相同存档库；无存档库时宿主空列表 |

写入不允许越出播放器自己的目录。原版 ExtractFile 的 `{Desktop}` / `{MyDocuments}` 目标
因此返回 FALSE；文件选择本身仍返回用户选择的完整路径，后续写入另按这个边界执行。
这是计划的只读游戏目录约束，不是原版路径语义。外部服务失败或被取消均有明确失败返回值。

真实文件对话框、壁纸、浏览器、IME 的设备行为没有在本轮自动测试中触发。

## 6. 命名 Cinema 属性与 v113

旧样例运行时分派表只有 0–168，无法研究最后两项。为补齐这两项，使用 innoextract **仅解包**
官方 `setup03171228f.exe` 到工作区 `tmp/p6-func/installer/`，再用 Capstone 只读分析其中的
`LivePlayer.exe`，未启动任何原版程序，也未打开新的 IDA 会话。

- 新运行时 SHA-256：`7df9585a4ce06e5e311354fea20b8aec54bdba3a8654b5906e69c459691a183f`。
- `189CBF` 分派表的 169/170 分别到 `18A831 / 18A893`，委托组件的 Cinema 属性访问器。
- `14CD0C` 的公共轨道读取器在 version ≥ 113 时，在原有 28 字节公共头后读取名称字符串。
  因而扩展 LCM/LMT 读取上限至 113，没有重新解释旧版本字节。
- `1C2D54` 的 101 项 `COP_*` 表确定数值：`COP_SOURCE=65`、`COP_NAME=100`。
- `CinemaClipProperties` 对接轨道源、文本、变换端点、声音、转场及效果参数；
  `COP_LEADTIME` 是粒子预运行参数，不是轨道 AuthoredStart。
- Set 采用每组件写时复制时间轴，避免共享缓存中的两个 Cinema 相互污染；
  修改记录随玩家 companion 保存，恢复后重建时间轴。源变动会重新获取图像元数据/声音资源。
- 新播放器的属性修改与续行有合成测试；原版对玩家 companion 中属性修改的识别不在原生 slot 格式内。
  v113 名称与属性在原版中的视觉结果仍需下节实验复核。

## 7. 非图形指令与离焦设置

- Comment、IFDEF、IFNDEF、ENDIF 在编译后的 LSB 中只推进 PC：注释执行入口 `18F0FC`，
  三个条件编译类的 VMT+24h 都指向 `18A958`。编译条件在 LSC 读取阶段处理，运行时不重新求值。
- Reset 清全部组件、普通变量、普通 DB、历史与调用栈，转到指定页面/标签；保留 status、已读和 PushVar 值栈。
  `195024 → 16F818 / 17EA8C / 10C694 / 10EF58 / 18BF8C`；最后一个入口会清 Project+1Ch 的调用栈。
  继承自 PCReset 的 AllClear 字节在该 Execute 中不参与分支。两种值分别测试。
- ClrRead 清已读记录及当前已读上下文，不删除历史；清理后 STATUSSAVEDATA 不再含旧 marks。
  入口 `194AA4 → 135CAC`。
- `--inactive project`：LPB 优先读取已确认的 Flag3/StopOnDeactive；无 LPB 时沿用 LPR 字段。
  pause/continue 显式覆盖及隐藏/虚拟时钟规则仍由 FocusPolicy 处理。

## 8. 统一实机验证的补充实验

这些步骤交用户执行；本轮只运行我们的 Player/trace。

1. **PushVar/DB 原生互通**：沿用 P6-KIT slot14→24；记录原版能否载入非空栈，
   `before_pop=99 / after_pop=41 / db=73`，再由原版重存并导入播放器。若失败，保留原生存档和报错画面，
   区分原版 PushVar 读取缺陷与播放器映射错误。
2. **DBDelete 返回值**：两行普通表，删除第 0 行；保存返回值、RecordCount、RecNo、当前行数据。
   备选结果：手册 TRUE，或该运行时实际 FALSE 但行已删除。
3. **宿主接口**：可见 Player 调用三个 Select，对同一个 Unicode 路径分别确认和取消；
   比较 lvalue、LoadTextFile；Edit 在焦点内外各 SetImeOpened，再聚焦并记录 GetImeOpened，真人输入中文。
   Alert 关闭后观察继续执行；按脚本请求打开测试 URL、设置合成图壁纸并人工恢复原壁纸。
4. **命名 Cinema**：编辑器建立 v113、名为 chara 的图片片段；分别 Get/Set SOURCE、STARTX、NAME，
   两个 Cinema 使用同一个文件；保存修改前后值和截图。观察是否只改变目标实例、名称匹配大小写及前驱链端点。
5. **离焦**：直接复用 P6-KIT focus-continue/focus-pause，project/pause/continue 三种策略；
   失焦五秒后恢复，检查时间、音频、文字、运动是否冻结且无补跑。

## 9. 验收记录

功能修正提交 `8bbf162` 已包含合并的 `main 7690093`（P5-PERF 与 P5-SAVEFLOW）。
P5-SAVEFLOW 的循环调度修复保留，场景按更新后的 12 项验收。
证据统一位于工作区 **`tmp/p6-func/`**，游戏与官方资源未加入 git。

| 验证 | 结果 | 证据 |
|---|---|---|
| `dotnet build --no-restore` | 0 警告、0 错误 | 最终构建控制台 |
| `dotnet test --no-build`；三个资源变量、LM_GPU_TESTS=1、GeneralUser-GS-1.471.sf2 | **878 通过，0 跳过**，3m25s | `test-final-resources.log`、`tests-final-resources/` |
| 同命令，移除上述五个环境变量 | **797 通过，81 条件跳过** | `test-final-no-resources.log`、`tests-final-no-resources/` |
| 完整函数、扩展边界、非图形指令三组定向测试 | **191 通过**；最后额外断言两个 Cinema 起初确实共享缓存时间轴 | `tests/`；执行命令见下 |
| `build-verify-kit` + pylivemaker 独立检查 | 主套件 44 脚本、9 合成 GAL；两个离焦变体和官方 81 脚本构建均通过 | `kit-build.log`、`kit-check.log`、`kit/` |
| `verification/Run-Player.ps1` | Player、trace、回调读档、官方场景均退出 0；自动套件完整，自比较 10568 值一致 | `kit-player-final.log`、`kit-player-final/` |
| `build/run-scenarios.ps1 -Coverage` | **12/12，通过**，包括两个矩阵的全部重启阶段 | `scenarios-final/suite.json` |
| IDA | 九个入口补名，`p4_text` 保存成功 | `tmp/ida_save/Game_runtime.exe.i64` |

套件的独立观测：

- slot14 的 `@state/pushed-groups = 1`，不再是空原生栈。
- slot24 `vk_interop_before_pop = 99`、`vk_interop_after_pop = 41`、`vk_interop_db = 73`。
  数据在 `kit-player-final/interop-from-player/observations/player-values.json`。
- 自动 trace 无 `unimpl:func`；只有四种套件实际调用的待实现图形指令以及无头截图造成的
  `mem:__workscr.gal` 资源诊断。回调报告单独确认 DBGetInt 的实际执行。
- 第一次 `kit-player/` 留作失败诊断证据：PushVar 已正确，但 DB 为 0；原因是超出字段数的 Insert 参数，
  经静态分派确认后修正。最终依据 `kit-player-final/`，没有以“无 unimpl”替代数值核验。

复现定向测试：

```powershell
$env:LM_OFFICIAL_DIR = 'D:\OpenSourceProjects\livemaker_player\tmp\official'
$env:LM_TEST_OUTPUT = 'D:\OpenSourceProjects\livemaker_player\tmp\p6-func\tests'
dotnet test tests/LiveMaker.Tests --no-restore --filter 'FullyQualifiedName~ExtendedFunctionTests|FullyQualifiedName~FunctionSemanticsTests|FullyQualifiedName~NonGraphicalCommandTests'
```

最后只更新验证清单的历史限制说明并加强上述缓存共享断言；定向 191 项重跑通过，
验证清单测试 3 通过、1 资源条件跳过，随后构建仍为 0 警告、0 错误。
