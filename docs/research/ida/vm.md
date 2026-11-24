# VM、LSB、表达式与归档地标

[目标身份与地址约定](../ida-landmarks.md)；未特别注明均为样例 EXE 的 VA。名称用于定位；含「候选」「未核」的条目不是原生语义保证。

## Delphi 类与 VMT

本目标中，`VMT-0x4C` 为指向 VMT 的 self-pointer，`VMT-0x2C` 指向长度前缀 ClassName，
`VMT-0x28` 为实例大小，`VMT-0x24` 为父类 class-reference。
代码经常引用 `VMT-0x4C` 的槽，再取实际 VMT；例如 `TWdOpeEvent` 的 class-reference
是 `0x1521AC`，VMT 是 `0x1521F8`，两者不能混用。

| 类 | VMT | 实例大小 | 用途或字段 |
| --- | --- | --- | --- |
| `TTpWord` | `0x15275C` | `0xA8` | 实际类名有两个 T；磁盘魔数为 TpWord |
| `TWdGlyph` | `0x1509DC` | `0x1C` | glyph 基类 |
| `TWdComposite` | `0x150B90` | `0x24` | 复合节点 |
| `TWdRow` | `0x150D48` | `0x40` | 行 |
| `TWdPage` | `0x150EF8` | `0x6C` | 播放页、待发事件批次 |
| `TWdChar` | `0x151288` | `0x54` | 普通字符 |
| `TWdOpeEvent` | `0x1521F8` | `0x24` | `+0x1C` END；`+0x20` 去前缀载荷 |
| `TWdOpeVar` | `0x1523C0` | `0x34` | v102 源码在 `+0x20`，旧编译表达式在 `+0x1C` |
| `TWdOpeHistChar` | `0x15258C` | `0x34` | 继承变量 glyph 的读取与求值 |
| `TLiveMes` | `0x11AC74` | `0x128` | `+0xC0` TTpWord；`+0xF0` ONNOTIFY；`+0xC8` 播放页 |
| `TLiveObject` / `TLiveComponent` | `0x165EC0` / `0x1665C8` | `0x18` | 对象 / 组件基类 |
| `TLiveControl` | `0x166D24` | `0xBC` | 可视、交互组件基类 |
| `TLiveBaseList` | `0x168C70` | `0x978` | 组件集合及环境状态 |
| `TTimerData` / `TTimerList` | `0x168B1C` / `0x168B88` | `0x1C` / `0x14` | 通用待执行事件与队列，不仅用于 Timer |
| `TCustomParam` | `0x172D6C` | `0x8` | 表达式值接口 |
| `TParamInt` / `TParamFloat` | `0x172E74` / `0x172F78` | `0xC` | 整数 / Extended 值 |
| `TParamFlag` / `TParamStr` | `0x173080` / `0x17318C` | `0xC` | 布尔 / 字符串值 |
| `TParamVar` / `TParamSystem` | `0x17327C` / `0x17336C` | `0x18` / `0xC` | 变量引用 / 系统变量 |
| `TBuildOpeData` / `TOpeData` | `0x173468` / `0x1734F4` | `0x14` | 编译期 / 运行时三地址指令 |
| `TBuildLiveParser` / `TLiveParser` | `0x173564` / `0x1735D4` | `0x14` | 文本编译器 / 表达式列表 |
| `TParamCollectionItem` / `TParamCollection` | `0x17363C` / `0x173714` | `0x30` / `0x42C` | 变量项 / 集合 |
| `TSysFuncMan` | `0x1737D8` | `0x4` | 表达式内置函数库 |
| `TCommand` | `0x187D34` | `0x18` | LSB 指令基类 |
| `TComCall` / `TComVarNew` | `0x1883A0` / `0x1896BC` | `0x2C` / `0x24` | Q7 入口 |
| `TComTextIns` / `TComCallHist` | `0x189C40` / `0x189D60` | `0x38` / `0x2C` | 文本 / 历史指令 |
| `TPage` | `0x18A5D0` | `0x59C` | 脚本页 |
| `TStack` / `TStackList` | `0x18A63C` / `0x18A6AC` | `0x28` / `0x14` | 调用栈，不是 RTL 同名类 |
| `TProject` | `0x18A864` | `0x68` | VM 与调度器 |
| `TLiveNewHistory` / `TLiveHistData` | `0x10EACC` / `0x10E8E8` | `0x44` / `0x20` | 历史管理 / 条目 |
| `TScrambleInts` | `0xC4B78` | `0x14` | 置换索引，实际类名不是单独 TScramble |
| `TScrambleRangeStream` | `0xC58E4` | `0x48` | 透明乱序流 |
| `TFileScrambleRangeStream` / `TResourceScrambleRangeStream` | `0xC5958` / `0xC59D0` | `0x48` | 文件 / 资源来源 |

## LSB 指令、表达式与作用域

| VA | 名称 / 核实点 |
|---|---|
| `18AFCC` | `TPage_Create`：`18B009`将`page+4`默认写为1 |
| `18B4E8` | `TPage_LoadLsb`：版本4字节→`+594h`；ParamType 1字节→`+4`；类型数、掩码宽度、掩码行、指令数/工厂循环 |
| `18AA84` | `TCom_CreateByOpcode`：按`opcode & 7Fh`分派64种命令，创建后由VMT+1Ch读取载荷 |
| `18A90C` | `TCom_LoadCommon`：依次读Indent:u32、Mute:u8、NotUpdate:u8、LineNumber:u32；Color不在二进制中 |
| `1742D8` | `TParam_CreateByType`：按`type & 7Fh`选择Var/Int/Float/Flag/Str；详见下文 |
| `18F42C` (`18F5C3–18F5CE`) | `TComCall_Execute`：从被调页`+4`读类型，工厂返回对象存入**调用帧**`+24h`，不是Project入参数组 |
| `18C7C0` | `TProject_GetReturnValue`：从调用栈末帧取`+24h`，供`@Result`使用 |
| `178240` (`178337–178357`) | `TParamSystem_SetInteger`，系统ID0即`@Result`，转调用帧返回对象的VMT+24h |
| `177A98` | `TParamVar_SetInteger`：`+0Ch`绑定为空时直接返回；0类型默认返回对象没有绑定，赋值无效 |
| `177A18/177A2C/177A5C/177A70` | `TParamVar`标量getter：未绑定时分别为0/0.0/false/空串 |
| `177954` | `TParamVar_Bind`：按名字查变量，查不到则构造异常；不能把未绑定对象当标量值 |
| `18B764` | `TPage_ExecuteCurrentCommand`：异常分支`18B8E9–18B8F8`设置停止/异常标志；执行入口没有按ParamType=0跳过页面的分支 |
| `17D8F0` | `TLiveParser_Evaluate`：最后一个操作为Assign且名字为`____arg`才导出表达式结果；Calc及循环赋值可只产生副作用 |
| `18FF50` | 原生组件按171项顺序表设置属性；本轮生成物没有启用超出该范围的属性 |

参数工厂实际类引用是VMT前`4Ch`槽：0→`173230`（VMT`17327C`，`TParamVar`），1→`172E28`（`TParamInt`），
2→`172F2C`（`TParamFloat`），3→`173034`（`TParamFlag`），4→`173140`（`TParamStr`）。
1/2/3/4构造器分别为`174998/1753DC/175FB8/176AA4`，为标量分配1个元素并初始化0/0.0/false/空串；
3和4并非额外的页模式，而是布尔及字符串返回类型。0调用通用构造器`12FD4`，**实际对象仍是TParamVar，不是裸TObject**。

| 地址 | 描述性名称 |
| --- | --- |
| `0x17380C` / `0x1739F0` | `ExprText_CompileAndExecute` / `ExprText_ExtractQuotedLiteral_Unescape` |
| `0x17BE94` / `0x17C368` | `TBuildLiveParser_ParseAndOptimize` / `TBuildLiveParser_ParseExpressionText` |
| `0x17D750` / `0x17A3B0` | `TBuildLiveParser_WriteCompiled` / `TBuildOpeData_WriteCompiledOperands` |
| `0x17AB5C` / `0x17D8B4` | `TOpeData_LoadCompiledOperands` / `TLiveParser_LoadFromStream` |
| `0x17D8F0` / `0x17AFB4` | `TLiveParser_Evaluate` / `TOpeData_Evaluate` |
| `0x1812F0` | `TSysFuncMan_DispatchBuiltins` |
| `0x176CD0` | `TParamStr_SetScalar` |
| `0x178C48` / `0x179CEC` / `0x177ED0` | `TParamSystem_GetString` / `GetArrayString` / `GetInteger` |
| `0x6E7E0` / `0x6E9B8` / `0x6EF98` | `Legacy_CharIndexToByteOffset` / `Legacy_JLength` / `Legacy_JCharAt` |

`Calc()` 是 builtin `0x88 / 136`；case 块 `0x185B05`，`0x185B98` 调文本编译器，
`0x185BA6` 写内存编译流，之后加载并求值。

| 地址 | 描述性名称或用途 |
| --- | --- |
| `0x18B764` | `TPage_ExecuteCurrentCommand` |
| `0x18C150` | `TProject_ExecuteAndReturnFrames` |
| `0x18C34C` / `0x18C5CC` | `TProject_DispatchPendingCompoEvent` / `TProject_RunScheduler` |
| `0x18C744` / `0x18C750` / `0x18C788` | `TProject_GetParamCount` / `GetParamStr` / `GetSender` |
| `0x18F42C` / `0x193074` | `TComCall_Execute` / `TComVarNew_Execute` |
| `0x794F0` / `0x7952C` | Call 将逐个求值的字符串追加到新数组，保存调用者的参数并装入新数组；`18C150` 返回时恢复。 |
| `0x18BDB0` / `0x18BDE0` | 压调用帧 / 取出或弹出调用帧的后续研究入口 |

LSB 执行由 `0x18B764` 取当前 `TCommand`，在 `0x18B8B4` 经 **VMT `+0x24`** 调具体
Execute；Call 的该槽为 `0x18F42C`，VarNew 为 `0x193074`。

`18AA84` 是二进制指令工厂；`1812F0` 是表达式 builtin 分派器。

| 地址 | 新名称 / 观察 |
| --- | --- |
| `17E24C` | `TParamCollection_AddTyped` |
| `17E28C` | `TParamCollection_FindForDeclaration`：CL=true 只找当前深度局部，false 只找非局部 |
| `187B3C` | `TParamCollection_FindVisibleIndex`：优先匹配 `+2C` 局部且 `+28==collection+41C`，否则非局部 |
| `17E3F4` | `TParamCollection_DeleteAtCallDepth`：逆序删除 `item+28==depth` |
| `17B46C` | `TOpeData_ExecuteIntoDestination`：比较依左操作数类型，目标决定写入类型 |
| `175438` | `TParamFloat_GetInteger_Truncate`：调用 `12AFC`，控制字 `1B9030=1F32`（向零） |
| `176B5C` | `TParamStr_GetBoolean_TrueFalseOrInteger`：精确 TRUE/FALSE，再整数转换 |

Q7 补证：`193074` 只有新建项才写调用深度/局部/状态标志；已有状态项在 `19310E` 跳过初值。
状态标志 `+25` 与 `18D741` 的 LPB 状态变量和 `17E49B` 的普通存档排除路径一致。
新建同名非局部不会遮蔽成另一个项，局部则按深度隔离。普通返回 `18C201` 在弹栈前清理该深度。

类型表 `1BAEC4` 的 28 项见 COMP-VM-03。

## 值栈、DB 与特殊指令

| VA | 核实语义 |
|---|---|
| `18791C / 187A30` | PushVar 名称查找、深拷贝类型/名称/值组；Pop 当前名称查找、异类型重建；不自动关联调用帧 |
| `18718E..187202` / `18720C..18721B` | builtin 155 先将全部实参转换为变量名再 Push；builtin 156 无参数调用 Pop。 |
| `187225..1872DE` | DeleteStack 仅删除指定返回帧及该深度变量，再下调更深 owner depth |
| `109E54` | DBAddField 的 STR 存储宽度为参数+1；INT/FLOAT/BOOL 为4/10/1 |
| `10BCCC` | DBCreateTable 的已有表分支：激活；非 status 请求清结构/行，status 请求保留 |
| `10A52C / 10A6A4 / 10A6E4` | 负 RecNo 取消选择；Next/Prior 失败不移动 |
| `184639..18475D` | DBInsert 先追加再设置各实参，多余字段序号不撤销插入 |
| `10BE5C / 10BF98` | Direct 首匹配行、按列访问，不改活动游标 |
| `10C4FC / 10C5D4 / 10A0BC` | 整表复制、追加及结构相等判断 |
| `10BA2C` | DB 排序只重排记录数组，保留 SelectedRow 序号 |
| `10A76C` | 删除副作用正常；返回寄存器始终零，和手册冲突，待实机核对 |
| `6F028 / 6FC0C` | CP932 HanToZen/ZenToHan；常量池 `6F9E0..6FC08` |
| `188258 / 18A3B8 / 18A448 / 18A4D8` | Comment / IFDEF / IFNDEF / ENDIF 的 VMT；Execute+24h 分别 `18F0FC / 18A958`，只递增PC |
| `195024` | Reset Execute：清场景、普通变量、普通DB、历史，然后 `18BF8C` 重置执行上下文 |
| `18BF8C` | 清 Project+1Ch 返回栈、参数/sender/暂停状态，避免把 Reset 误实现为单纯 Jump |
| `17EA8C / 10C694` | Reset 保留持久变量/表；数据库活动选择设为 -1 |
| `194AA4 / 135CAC` | ClrRead 的执行及已读集合清理 |

现代 EXE：`189CBF` 分派 0–170；169/170 → `18A831/18A893`、包装 `189974/189A60`；`14CD0C` 读 v113 轨道名，`1C2D54` 是101项 COP 常量表。

## 归档、项目与 RTL

| 地址 | 已知用途 |
| --- | --- |
| `0xC4E00` | `TScrambleInts_Create` |
| `0xC75E4` | `TScrambleRangeStream_ReadHeader`；种子异或 `0xF8EA`，创建置换索引 |
| `0xC77B4` / `0xC7878` / `0xC7668` | `TScrambleRangeStream_Read` / `Write` / `Seek`，VMT `+4/+8/+0xC` |
| `0xC4E74` / `0xC4F9C` | 置换数组生成、设置方向的候选入口，未完成语义确认 |
| `0xC50EC` / `0xC5280` | 整流分块转换的成对路径，scramble/unscramble 方向待核实 |
| `0x13D80` / `0x13FAC` | `RTL_LStrAsg` / `RTL_LStrLen` |
| `0x141B4` / `0x141F4` / `0x13FB4` | `RTL_LStrCopy` / `RTL_LStrDelete` / `RTL_LStrCat` |
| `0x1317C` / `0x22920` | `RTL_IsClass` / `RTL_TStrings_SetTextStr` |

| VA | 来源与用途 |
|---|---|
| `18CAB4` | `TProjectSettings_LoadLpb` |
| `7989C` | `TFolderDiskList_LoadNamesAndFlags`：u32 count / string / u32 |
| `797C4` | `TFolderDiskList_SaveNamesAndFlags`：与读取布局对称 |
| `CF3BC` | 正常加载live.dll、检查liveVersion≥108；/d3d分支可选择live200.dll；LiveLog.dll不存在不阻塞 |
| `18D060` | 独立运行先检查安装元数据，读取live.lpb，版本比较、初始脚本存在性检查；LPB实例+53触发额外媒体检查 |
| `18E7BC` | 必须能读install.dat；内嵌标志与已挂载归档同时存在时跳过光盘搜索；否则寻找game.dat/CD |
| `79EC8` | install.dat解析：is108；版本103起读取实例+122的内嵌标志。样例297字节，偏移260值1，生成器校验 |
| `197750` | 资源存在性检查：归档索引、主目录、附加搜索目录 |
| `18CBEF..18CBFD` | LPB版本113起把Flag3读到TProjectSettings+52，旧版置0 |
| `18D060` | 初始化复制settings+52到project+52 |
| `1B40CC..1B4110` | Delphi方法表中的ApplicationEventsDeactivate/Activate名称及函数指针 |
| `1B64F4` | ApplicationEventsDeactivate：检查Project+52，停26400主计时器，暂停各媒体及场景 |
| `1B662C` | ApplicationEventsActivate：同字段门控，重启26410，timeGetTime重设1C4A2C，恢复媒体 |

`18CD67` 调 settings+44 的 VMT+5C，`73860` 为 TFolderDiskList 类名。`18EBF4/79708` 查父目录盘号，`197750/197960` 分别检查/读取资源，最终可报错。

## 2007 版（单独地址空间）

| VA | 用途 |
|---|---|
| `171FC8` / `172328` / `1735C2` | builtin 分派、case 4 GetArraySize、case 32 ListCompo；后者的 `1736E0` 零匹配分支设底层元素数 1，并写 nil AnsiString |
| `168B78 → 16EE54 → 168580` / `168A70 → 16EB04 → 1684B8` | 变量引用经参数项转发到字符串元素存储：修改平面数量 / 按下标写字符串 |
| `16ED0C` / `168454` | 计算数组引用（校验秩与平面上限）；TParamStr 按平面下标取字符串，负数及超尾走异常 |
| `16E7E4` / `17B9DC` / `17F964` / `182F08` | 求值操作序列、执行当前指令、Continue、Calc。`16E85C` 捕获操作序列异常；后两条指令先递增 PC 再求值 |

**通常样例 VA** `182A90..182C29` 为 builtin case 32；`182BF3..182C0B` 同样在空列表时写一个空字符串。只读核对该样例 PE，无第二个 IDA 会话。

2007 `16ED44..16EDE4/168454/1684B8` 检秩/边界；`16E83C..16E866` 在表达式操作外截获异常，`17BB50..17BB66` 页 Execute 自有处理，不概括到所有指令。来源：[2007 对照](../../archive/docs/research/p6-rj035854.md)。

## P6-DRILL：RJ102113 paradise.exe（独立地址空间）

- `19D7FC` 读 VF 目录；`19DB27..19DB5C` 的 VF101+ 分支用 `D3FA4` 取一次 key，`19DB3D cdq`、`19DB4A/4D xor`，将整个 i64 写回条目 `+20h`。高 DWORD 不再单独生成一个完整 key。
- `19DF6B..19DFC1` 将传入的归档文件名换扩展为 `.ext`，检查存在并读取。这是 archive open 的局部路径，不说明多个游戏 EXE 并存时的整目录优先级。
- `1A0145..1A020D` 在挂载候选目录中探测 `game.dat` 与 `install.dat`，校验介质信息后提交 `game.dat`。目录名在 `19D9C7→19E474→7303C` 按原串登记，`730CC` 按名哈希、比较，没有把 `/旧记录` 去掉首字符当新记录的步骤。
