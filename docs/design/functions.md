# 函数库与非图形指令

[CalcFunction 编号表](../../src/LiveMaker.Core/Formats/Lsb/LsbEnums.cs)和[逐项语义用例](../../tests/LiveMaker.Tests/Expressions/FunctionSemanticsTests.cs)覆盖0–170；64类指令另有分派检查。这些不是实游戏的覆盖率，样例只使用其中81个已编译函数。手册 `calc.html` 与目标 PE 证据见 [COMP-FUNC-01](../compatibility.md#comp-func-01) 起。

## 变量值栈与调用栈

PushVar 将实参转**变量名**，查当前可见项，深拷贝名、类型、维度、元素到一组，无地址/深度。缺名跳过，无匹配也压空组。PopVar 按弹出时作用域重查，同类型保声明身份、异型替换，缺项建普通全局；空栈成功。即使当时保存局部，返回后也可能弹给同名全局。Call 返回、DeleteStack 不弹值栈。DeleteStack(n) 按压入顺序删待返回的帧，不含当前帧；同时清理所属自动/局部项并下移深层 owner（`187225..1872DE`）。

值栈随 GameLoad 回滚，不回滚当前 scope3 值，除非显式 Pop。v139 起用原生 `VariableStack/PushedVariables/PushedVariable`，类型 i32，组串接无自造长度，Unicode 原文另存于[存档补充](save.md#原生映射与扩展内容)；v138 无此字段，值栈保存在补充的 `legacyVariableStack` 中。原生 v200 自读非空值栈＋普通 DB 也有局限（[COMP-STEP4B](../compatibility.md#comp-step4b)）。

## 内存 DB

`FunctionLibrary.Database` 和 `MemoryTable.Operations` 处理表；没有独立 `.ddb` 格式依据。

| 操作 | 行为 |
|---|---|
| 创建与字段 | 创建即激活；重建普通表清结构与行，status=true 保留。PT_INT/FLOAT/BOOL/STR，字符串以游戏编码逻辑字节计，原生宽度=容量+1（含 NUL）。 |
| 插入、删除 | Insert 先追加并选中；缺值用类型默认，多余实参忽略。Delete 后选下一行、删末则选新末、空表 -1。样例 `10A76C` 真删后仍返回零，与手册成功 TRUE 冲突；Player 取手册。 |
| 游标与查询 | RecNo 零基，负数取消，越上界不移。FindFirst/Last/Next/Prior 是移动，到边失败不移；Locate 按条件找，支持多字段/忽略大小写/部分匹配，按查询值类型比较。Direct 取首行、不动活动表/游标，Get 失败给指定默认。 |
| 拷贝、排序 | CopyTable 覆盖已存在且不同目标的结构与选中行；InsertTable/Copy 追加需字段名/类型/容量相同。多字段和各自反向，序数比串、数值比数；游标保**序号**。等键稳定是 Player 策略。 |
| 清理、持久 | ClearRecord 只清行；ClearTable 清全部表。Reset 清普通表和当前选择；普通表进 slot，status 表进 Status。TSV 首行字段，默认 char 80；仅数据行按 Q6 反转义再按 TAB 分列，走 VFS 的 BOM/游戏编码。表头、空字段名、空文件与载入后的游标见 [COMP-FUNC-07](../compatibility.md#comp-func-07)。 |

## 日期、字符串与文件

- Delphi/OLE 以 1899-12-30 为零、一天为1，EncodeTime 取天的小数，Decode 写回3个 lvalue；周日=1，英文全名、日文单字。手册 `calc.html` 把 `@Year..@Sec` 定义为当前本地日期/时间；交互 Player 与新历史时间戳共用本地墙钟，暂停/倍速不影响它。trace、场景等自动化默认用 `CalendarEpoch + VM 毫秒`。`GetYear` 等只拆解给定的日期值。
- `HanToZen/ZenToHan` 用 CP932 表（`6F028/6F9E0..6FC08`），不是 NFKC。引号/反斜线/反引号对应 `” ’ ￥ ‘`；カ/サ/タ/ハ行吸收浊/半浊，`ｳﾞ` 得 `ウ゛` 非 `ヴ`。HanToZen 丢 ASCII 控制符，非 CP932 Unicode 保留。字节函数与 J 系列分开，见[编码](../formats/encoding.md)。
- 三种 Select 用 Unicode 对话框；成功写回完整路径，目录加尾 `\`，取消不改 lvalue。LoadTextFile/FileExists 经 VFS，显式选中文件只读挂载。CopyFile/ExtractFile 只写 mem:/save: 或 Player 存档根内相对/完整路径（不写 Desktop/MyDocuments）；Extract 支持数组、单目录通配、覆盖确认。Core 无头不导出，隐藏 Player 仅导出到自己的根；不能确认则拒需确认的覆盖。
- 可见宿主支持 Alert、OpenUrl(http/https/mailto)、SetWallPaper（VFS 图或屏幕转自有目录 BMP）、Get/SetImeOpened（仅存在 Edit，活动时走 IMM，否则暂存至聚焦）。隐藏/无头不弹框、不启动外部程序，返回 FALSE。ListSaveCaption 按槽号升序列非空标题，无30槽硬限，无宿主为空。

## 命名 Cinema 属性与 v113

样例分派仅0–168；[官方现代 PE](../research/ida-landmarks.md#目标身份) `189CBF→18A831/18A893` 对应169/170 Get/SetCinemaProp。`14CD0C` 在 v113 的28字节公共头后读轨名；`1C2D54` 的101个 COP 中 SOURCE=65、NAME=100。`COP_LEADTIME` 是粒子预运行而非 AuthoredStart。`CinemaClipProperties` 映射源/文字/变换端点/音轨/转场/效果；每实例写时复制，换源刷新元数据/音轨。companion 保修改，原生 v202 要素材轨数才可读写覆盖。命名大小写/前驱端点的实际呈现仍有差异。

## 非图形指令与离焦设置

LSB Comment/IFDEF/IFNDEF/ENDIF 只增 PC（`18F0FC/18A958`），条件编译在 LSC。Reset 转目标页/标签，清场景、普通变量/DB、历史和调用栈，保 status、已读与值栈；继承的 AllClear 不参与此分支（`195024→18BF8C`）。ClrRead 清 marks 和当前已读上下文，不删历史（`194AA4→135CAC`）。`--inactive project` 取 LPB Flag3，无 LPB 用 LPR StopOnDeactive；pause/continue 与隐藏/虚拟由 FocusPolicy 处理。[FUNC-1～5 实机设置、步骤和判据](../verification/README.md#function-probes)。
