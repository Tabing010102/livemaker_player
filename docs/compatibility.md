# 兼容性语义与证据

先按问题或编号查本页。工程取舍见[决策](decisions.md)，地址与适用二进制见 [IDA 地图](research/ida-landmarks.md)。仅追溯早期实验时读[冻结的登记原稿](archive/docs/compatibility.md)。

来源优先顺序：官方 CP932 手册 → 官方模板源码 → 原版 PE/IDA → 受控原版实验 → 第三方实现。**确认**指适用目标有直接证据；**较可信**指多条证据一致但边界未闭环；**推测/Player 约定**不能当成原版行为。新结论沿用稳定 COMP 编号，写清来源、范围和未验证之处。

| 问题 | 现行结论与入口 |
|---|---|
| Q1 / Q13 | END 分批与 ONNOTIFY 见 [COMP-0001](#comp-0001) 起；表达式的三个转义见 [COMP-0007](#comp-0007) 起。 |
| Q2 / Q6 / Q7 | [原生槽与 Status](formats/savedat.md)、[事件模板/名字表](#comp-q6-01)、[Call 与四种作用域](#comp-vm-01)。 |
| Q3 / Q4 / Q5 | [Cinema/LMT 插值与动作](design/cinema.md)、[Win32 IME](decisions.md#q4)、[TTC face](decisions.md#q5)。 |
| Q8 / Q9 | 样例 PR_TEXT 的 22 个常量、49 个表达式是组件参数；LPM 无可显示正文，整资源覆盖（[翻译设计](design/localization.md)）。mes-control 直接读 LSC；ADV-TYPE1 不是完整游戏。 |
| Q10 / Q11 / Q12 | 未发现 `.ddb` 格式依据；仅内存表/TSV。音色库见 [D011](decisions.md#q11)，Unicode LSB 与样式交换见 [LMU8](formats/lsb-extended.md)。 |

[脚本、事件与求值](#脚本事件与求值) · [归档、编码与源编译](#归档编码与源编译) · [场景、控件与文字](#场景控件与文字) · [Cinema、图像与特效](#cinema图像与特效) · [音频、视频与字体](#音频视频与字体) · [快照、读档与持久状态](#快照读档与持久状态) · [原版对照、覆盖率与证据边界](#原版对照覆盖率与证据边界)

## 脚本、事件与求值

<a id="comp-rj035854"></a><a id="comp-rj035854listcompo-的零匹配输出2026-11-23"></a>
### COMP-RJ035854：ListCompo 的零匹配输出

- **高可信**（`calc.html`，2007 EXE `17364A..1736F8`、样例 `182BF3..182C0B`）：`ListCompo(names,kind,parent)` 返回匹配数，零匹配仍写**一个空串元素**（大小1），否则填匹配名。RJ035854 的 CHANGECG 按标量 `i` 的大小循环，非模板的 `GetArraySize(ss)`；原 EXE、空档即可复现。一般数组仍查秩/下标；2007 外层放弃部分求值不能推广为任意指令可跳。[异常边界实验](verification/README.md#rj035854待实机验证)。

<a id="comp-0001"></a>
### COMP-0001：Q1 的 `\x01` 是 EVENT END 批次结束标志

- **确认**（官方 `text.html` EVENT/END；样例 `15A4C0`、`158148..1581C9`）：TWdOpeEvent 首字节 `\x01` 编码 `<EVENT END>`；加载剥离，`+1C` 存结束位，`+20` 存载荷。保留原字节，脚本只收去前缀的名称；不按前缀分内置/脚本事件。

<a id="comp-0002"></a>
### COMP-0002：连续事件收集、渐显完成与 ONNOTIFY 队列

- **确认收集与入队**（`12FF88→1559DC→158700→130830→17150C→18C34C`、ADV-TYPE1 消息框事件脚本）：连续事件收至 END 或下一个非事件 glyph，以 TAB 暂存在页 `+40`；已显示文字渐显完才将非空载荷依序入 ONNOTIFY 队列，非同步调用。没有 ONNOTIFY 此路径不派发；PAUSE 等通用回退仅是 Player 扩展。END 延时与 Wait 的逐帧交错未穷举。

<a id="comp-0003"></a>
### COMP-0003：空 END 只形成批次边界

- **确认**（`15A4C0/1559DC/78FF4`，样例 3,248 个空 END）：仅含 `\x01` 时结束收集，尾 TAB 不产生空项；不发空 ONNOTIFY、不隐含 MESEND。“首行空但带参数”不是空载荷。

<a id="comp-0004"></a>
### COMP-0004：事件参数复现 Delphi TStrings.SetTextStr

- **确认**（`130830→22920` Delphi `TStrings.SetTextStr`）：事件内按 CRLF、CR 或 LF 拆行；内部空行保留，终端换行不添参数，空输入零项，NUL 截止。`A\r\n\r\nB\n` 得 `A`、空、`B`；与批次的 TAB 不同。

<a id="comp-0005"></a>
### COMP-0005：@ParamStr 越界、@ParamCount 与 @Sender

- **确认**（`18C744/18C750/18C788`，`130921/17150C/18C34C`）：`@ParamCount` 为长度，`@ParamStr[i]` 越界返回空，须靠 Count 区分缺项；文本通知 `@Sender` 为 Mes 名称。参数/sender 随事件上下文保存。事件号 33 与格式属性号 34 不同；嵌套等待见 COMP-VM-04。

<a id="comp-0006"></a>
### COMP-0006：END 与历史、已读和快进的边界

- **END 用途确认，CallHist 整体不重放较可信**（`1559DC`，`1946F4→11035C`，`12FF88`）：END 是批次/延时，不是历史、已读或 skip 位。历史展示单独设消息模式 `+FC=2`、播放页 `+C8=-1`。不能外推场景回想、快进/Wait、加载中途等组合。

<a id="comp-0007"></a>
### COMP-0007：Q13 表达式文本只识别三种转义

- **确认**（`calc.html` 字符串、`1739F0`）：源码双引号内只识别 `\n`→CRLF、`\\`→反斜杠、`\"`→双引号；其余如 `\301`、`\q` 原样，不解八/十六进制或 Unicode。名字表换行另见 COMP-Q6-02。

<a id="comp-0008"></a>
### COMP-0008：转义扫描以逻辑字符为单位

- **确认目标算法**（`173A33→6EF98`、`6E9B8/6E7E0`）：原版按 ACP 逻辑字符扫描 `(lead<<8)|trail`，日文 `ソ=83 5C`、`表=95 5C` 的尾字节不是转义。Player 按游戏编码解码后识别 ASCII 转义，不依赖系统区域。

<a id="comp-0009"></a>
### COMP-0009：源码表达式与已编译字符串的边界

- **确认**（`15AAAC/15AB8C`、`17BE94`、`185B05`、`17ACFC..17AD54`）：TpWord 变量 glyph（含 HistChar）版本 <102 存编译表达式，≥102 存源码，后者与 Calc 共用文本编译器。已编译 type 4 字符串按长度读入，不二次反转义，除非显式再送文本解析器。

<a id="comp-0010"></a>
### COMP-0010：Q7 的 Call 经 @ParamStr[] 传参

- **确认**（`sequence.html` Call；`18F42C/794F0/7952C/18C150`）：实参逐个求值转字符串，经 `@ParamStr[0…]` 传递；`@Result` 返回，弹帧恢复调用者参数；不写入 Param1…N 普通变量。

<a id="comp-0011"></a>
### COMP-0011：Q7 的自动销毁与局部不同，scope 3 的持久化已确认

- **手册确认可见性，样例静态确认字段**（`calccom.html`，`193074/17E28C`）：自动销毁可被更深 Call 看见，局部不行；普通 Call/事件返回才清所属深度。scope 3 的 `+25` 关联持久化；早期“映射待查”由 COMP-VM-01、COMP-SAVE-02 补齐。

<a id="comp-vm-01"></a>
### COMP-VM-01：Q7 四种作用域、同名声明和返回清理

- **普通路径确认**（`calccom.html`、`var.html`；`193074/17E28C/187B3C/17E3F4/18C150`）：0 全局、1 自动销毁、2 当前深度局部、3 状态。非局部/同深度局部分开查重；读取优先本深度局部。已有非局部复用并重做初值、owner 不变；已是状态项则任何新声明都不重做初值。返回仅删 owner 等于返回深度的项，根层不清；删帧后重排深度是 Player 策略，异常嵌套/PCReset 未全验。

<a id="comp-vm-02"></a>
### COMP-VM-02：表达式运算的左类型比较与转换

- **确认**（`calc.html`，`17AFB4/17B46C/175438/176B5C`）：比较按左类型转换右值，`"02"==2` 假、`2=="02"` 真；字符串序数比，`++` 连接。整数除法向零，余数同被除数符号，位运算返回整数、右移无符号 SHR；数值临时项含浮点即浮点。布尔字符串精确 TRUE/FALSE 否则转整数。Unicode 排序和 double 代 Extended80 是 Player 约定，极值/非有限数和全部优先级未对照。

<a id="comp-vm-03"></a>
### COMP-VM-03：运行时属性常量与格式属性枚举差一

- **确认**（事件模板与 LSB、`1BB4F8/1BAEC4/13524C`）：创建 mask bit 0 对应格式 `PR_NAME=1`；Calc/GetProp 的 `PR_NAME=0, TEXT=50, TEXTPAUSED=81`。类型表 0–27，Cinema=4、Images=8、Mes=13、Sound=17、Cabinet=27。两套编号不可强转。

<a id="comp-vm-04"></a>
### COMP-VM-04：流程控制、Wait 和通知调度

- **手册/索引确认，逐帧调度推测**（`sequence.html`、样例循环、`18C5CC/18C34C/171678`）：Jump/Call 数值标签、While.Start/End 都是 PC；End=`FFFFFFFF` 越过末尾。If 按缩进跳；Wait 条件真则等，Time=0 无限，StopEvent 禁派发。Player 根 NotUpdate=0 让出，事件执行到等待/返回，Wait 可被嵌套打断；Timer 快进不补每周期，普通同源同类去重，文本载荷不去重。普通 Call/Exit 与 NotUpdate 组合仍待复核。

<a id="comp-vm-05"></a>
### COMP-VM-05：文本状态、菜单参数和最小回退

- **手册/样例确认**（`text.html`、`interface.html`、选择菜单脚本）：未读 ONPLAYSTART 参数 `"0"`；ONPLAYING 为本轮字符（图片 `*`），页完成 ONPLAYEND。INDEX 页号、COUNT 页数、TEXT 已显正文；TEXTDELAY 256 等速、0 无等待。ONSELECT 为文字/名字、零基索引。自动点击及无 ONNOTIFY 的 PAUSE 回退是扩展；分页/历史看 COMP-TEXT-01/02。

<a id="comp-vm-06"></a>
### COMP-VM-06：首批函数的引用参数和 TSV

- **手册确认**（`calc.html`、样例名字表、`17DE18`）：Delete/Insert、SetArray/FillMem/CopyMem/CopyArray、StringToArray 等要回写实参；AddArray 追加整个源数组，CopyMem 要求同类型/同大小。空数组标量赋值恢复首元素较可信；枚举空输出另见 COMP-RJ035854。TSV 首行 `名称 [int|float|bool|char] [长度]`，缺省 char 80、按传统字节计。DBCreateTable 激活；DBDirectGetStr 支持数组条件、大小写/部分匹配与缺省值。完整 DB 见 COMP-FUNC-02；无 `.ddb` 证据。

<a id="comp-vm-07"></a>
### COMP-VM-07：Chr 生成表达式时必须保留不完整编码字节

- **确认样例需求**（`calc.html` Chr/Ord、`■関数.lsb` 66–80）：`Chr` 是单字节，拼接后才可解码给 Calc，`Chr(149)++Chr(92)` 为 `表`。Player 以低代理码元暂存不完整字节；不能把未完成标记写为文件文本，也不等于任意 ANSI 字节数组模拟。
- **Player 扩展**（`calc.html` 的 `Ord` 值域、样例 `000013BF.lsb:346–350`）：`Ord("")` 返回 0；非空时优先保留原始首字节或 `Chr` 暂存字节。普通文本按游戏编码取首字节，首字符无法用 CP932 表示时取其 UTF-8 首字节，结果仍在 `0..255`。例如 `Ord("ノ")` 为 131，`Ord("诺")` 为 232，译文可继续执行 `Ord(JCopy(...)) >= 136` 判断。

<a id="comp-rj266066-01"></a>
### COMP-RJ266066-01：StringToArray 的默认空输入保留一项

- **确认于目标脚本与原生调用约定**（官方 `calc.html`、目标 `■開始.lsb`、2007 运行时的数组写入路径）：`StringToArray("", arr)` 写入一个空字符串元素，因此 `GetArraySize(arr)==1` 且 `arr[0]==""`。指定非空分隔符时空输入保持零项；指定空分隔符时非空文本保持一项。默认换行拆分仍保留内部空行并删除终端换行产生的最后空项，例如 `x\n\ny\n` 为 `x`、空、`y`。
- **Player 边界**：只改变 `StringToArray` 的数组拆分器；`EventGlyph.SplitParameters` 继续复现 `TStrings.SetTextStr`，空事件参数仍为零项。该区别是目标回想脚本用空 `tags` / `ss` 建立背景和 LPM 索引所必需的。

<a id="comp-rj266066-02"></a>
### COMP-RJ266066-02：普通 ImgNew 多帧 GAL 的时钟与完成状态

- **确认范围**（官方 `graphic.html`、目标 GAL 元数据、目标 PE 字符串、`tmp/Game_runtime.exe` 的原生例程与 `docs/research/ida/media.md`）：GAL 帧按文件中的 `Delay` 毫秒推进；目标 `グラフィック\UI\battle\戦闘アニメ\魔法陣_記憶操作.gal` 为 640×640、25 帧、每帧 50 ms，总时长 1,250 ms。目标 PE 前缀和参考运行时都包含 `TLiveImage`、`TLiveImages`、`TImageFrameList`；参考 PE 的普通图像更新例程先扣减剩余帧时间，切换 `PR_INDEX` 时装入新帧延时，最后一帧将动画表达式加入尾部等待，循环时才回到帧0。现有地标把资源帧读取、总周期和帧选择定位到 `TImageFrameList_LoadImageFrames`、`TCustomImageFrameList_SelectImageFrame` / `TImageFrame_GetDelay60Hz`。这与手册中 `PR_PLAYING`、`PR_ONPLAYEND`、`PR_DELAY` 的定义一致。
- **Player 实现约定，按上述原生可观测结果闭合**：`PR_PLAYING` 在多帧、未完成、未暂停且不在 Cabinet 时为真；非循环动画到达最后一帧后保持最后一帧并只排一次 `PR_ONPLAYEND`，`PR_AUTOSCRAP` 则删除对象；循环动画在最后一帧后等待当前 `PR_DELAY`，再从帧0开始，并在每个循环边界重新求值。`PR_ANIPAUSED`、`PR_PAUSED` 和 Cabinet 冻结动画时钟；`PR_INDEX` 直接定位帧并重置该帧的累计时钟；`MediaPlay` 从帧0重播；VM 补充存档和会话快照保存累计时钟、帧、完成 latch、循环等待状态及 `PR_DELAY` parser。普通 Image、Tile 和 MapImage 的绘制路径保持分离，MapImage 原有索引更新不改动。
- **目标音频关联证据**：`サウンド\SE3\魔法_光_コオォ～.ogg` 可解码为 44.1 kHz、双声道、521,819 帧（约 11,832.63 ms）。离线 PCM 以 100 ms 分段测量时 0–300 ms RMS/peak 为0，400 ms 起出现非零信号；目标事件在图片等待立即返回时约 176 ms 后执行 `STOPSND SE 2000`，因此“无声”由等待根因造成。未观察到独立的 VFS 或 OGG 解码错误。
- **Player 时序与音频证据**：`tmp/fix-rj266066/trace-choice3-after-animation.txt` 记录目标事件在 `4672 ms` 创建魔法阵、`5952 ms` 停止 SE、`6000 ms` 执行标题 `CHANGECG`；`opening-series-captures/` 和 `opening-series-quarter-captures/` 分别保存 1.0× 与 `--frame-ms 4` 四分之一时钟步长的早期、中段、末帧截图。`audio-mixer-output-prerolled.log` 是 `AudioMixer.Render` 的实际 48 kHz 双声道 PCM 输出：0–300 ms 保持源文件的静音段，400–1200 ms 每个 100 ms 区间均有非零 RMS/peak，证明播放链路在魔法阵动画持续期间没有提前静音。

<a id="comp-func-01"></a>
### COMP-FUNC-01：171 项函数与值栈的独立生命周期

- **确认静态路径**（`18718E/18720C/18791C/187A30/187225`）：函数 0–170。PushVar 实参转变量名，深拷贝可见项类型/名/维度/元素；缺名跳过，空组也压栈。Pop 按当前作用域重新查名，异型替换、缺项重建，空栈 TRUE。DeleteStack 操作返回帧/owner depth，不动值栈。v200 非空原版互通限制见 COMP-STEP4B。

<a id="comp-func-02"></a>
### COMP-FUNC-02：DB 游标、复制、字符串容量与多余插入值

- **确认**（`calc.html` 与 `109E54/10A52C/10BA2C/10BCCC/10C4FC/184639/10A76C`）：FindFirst/Last/Next/Prior 移游标，Locate 条件查找。Direct 按查询值类型找首行，不移表/行。STR 宽容量+1 含 NUL；负 RecNo 取消选择，上界及 Next/Prior 到边均不移。排序保留游标序号；重建表激活原表，status=false 清结构/行，true 保留。CopyTable 目标须存在且不同，追加须同结构。DBInsert 多余参数不撤销新行。删除确有副作用：目标返回零与手册成功 TRUE 冲突；Player 依手册，等键排序稳定性待验。
- **已确认，现代版**（[DB setter、getter 与流](research/ida/save.md#modern-db-char)）：赋值或 TSV 导入时复制至首个 NUL 或 `Width-1` **字节**，再补 NUL；允许留下半个 CP932 字符；getter 取 NUL 前全部字节，未自动 FixStr。存档读写整行，不在此时截断。RJ01017228 原生槽 9/11（界面 10/12）各有且只有一个非法 DB 字段：`メモ表[0].説明文`，宽 81，第 80 字节 `82`，随后 `00`。

<a id="comp-func-03"></a>
### COMP-FUNC-03：宽度转换为 CP932 字符表

- **确认**（`calc.html`、`6F028/6FC0C` 与 CP932 常量表）：HanToZen/ZenToHan 是固定表，不是 NFKC；双字节透传，双引号、单引号、反斜线、反引号对应 ” ’ ￥ ‘，カ/サ/タ/ハ行吸收浊音，`ｳﾞ` 不合并。CP932 外字符保留是扩展。日期 epoch 为 1899-12-30，周日=1。

<a id="comp-func-04"></a>
### COMP-FUNC-04：编译后标记、Reset 与 ClrRead

- **确认**（`sequence.html`，`18F0FC/18A958/195024/18BF8C/194AA4`）：编译后的 Comment/IFDEF/IFNDEF/ENDIF 只增 PC，条件编译在 LSC 阶段。Reset 清场景/普通变量与 DB/历史/返回栈；AllClear 不参与该分支，已读、Status、PushVar 缓冲保留。ClrRead 清已读，不是 ClrHist。

<a id="comp-func-07"></a>
### COMP-FUNC-07：DBLoadTsvFile 的表头、空字段名和载入后游标

- **确认**（样例 `1848BE/10B360/78FF4/6ED68/10B628/10A714/10A52C/109E54`；RJ01017228 的 `4H29.exe` 与 modern `LivePlayer.exe` SHA-256 相同，其 `10FE48/7B028` 同逻辑）：空文件返回 FALSE 且不动活动表；否则先清字段、行和游标，返回值即载入结果。按 TAB 分列时每个 TAB 前都成一项（含空项），末尾余段非空才成项，所以行尾单个 TAB 不多出一列。表头每项在第一个空格处切出名称，再切出类型，剩余部分 `StrToIntDef(…, 80)` 为长度，各段按 Delphi Trim（≤U+0020）；类型区分大小写，`int/float/bool` 以外都是 char。名称为空（相邻 TAB、前导空格）时清空字段并返回 FALSE；同名字段不再加入，但数据仍按位置依次填入。数据行跳过空行，多余的格忽略，缺少的格取类型缺省值；每追加一行即选中它，载入后游标在末行。
- **触发样本**：RJ01017228 的技能表表头以单个 TAB 结尾（旧实现报 “TSV field name is empty.”）；`mahou2.tsv` 表头末尾三个 TAB，按上述逻辑原版也载入失败。

<a id="comp-func-06"></a>
### COMP-FUNC-06：外部交互边界和 LPB 离焦接线

- **手册 `calc.html` / Player 宿主约定**：文件选择成功写 lvalue，取消不改，目录加 `\`；IME 需存在 Edit；Alert/OpenUrl/壁纸交可见 Player，无头/隐藏返回 FALSE。选择只读挂 VFS，导出/复制限 save:/mem: 或播放器目录；不写 Desktop/MyDocuments。`--inactive project` 已接 LPB Flag3 / LPR StopOnDeactive（COMP-KIT-02）。

<a id="comp-p6-vars-01"></a>
### COMP-P6-VARS-01：变量锁（Player 调试功能）

**Player 扩展**（[D-P6-VARS-01](decisions.md#d-p6-vars-01)、样例 `変数初期化.lsb`/真实档）：锁拦截普通变量/数组元素的脚本写入，重建/读档后按原地址迁移；系统项和表单元每帧恢复，帧内仍可能被改写、读到或保存。不加锁沿原 VM 路径执行。

<a id="comp-varnames"></a>
### COMP-VARNAMES：选择菜单展开的局部临时变量

- **实包观察，对这两种结构高可信，不是通用命名规则**。RJ124341 `00000001.lsb` 的 PC36–38 依次 `VarNew` 空初值局部 `_tmp:String/_tmpno:Integer/_tmpid:String`，PC64 调 `選択メニュー/■選択実行`，PC77–79 同序 `VarDel`；`00000B17.lsb` 的 PC19–21 为 `_tmp/_tmp2/_tmp3` 三个 String，PC32 调 `プレビューメニュー/■選択実行`，PC35–37 同序清理。样例共识别 381 组三连声明；单独声明、仅前缀相似、缺相应调用或清理的不据此排除。用途为[变量名导出](design/localization.md#变量名目录)，不改变 VM 对这些局部变量的执行。

## 归档、编码与源编译

<a id="comp-0012"></a>
### COMP-0012：VFS 路径归一化是解码后的序数比较

- **确认 Player 约定**（样例 `名前.txt`/`名前.TXT`、[VFS](formats/archive.md#gamefilesystem)）：先解码，再以 OrdinalIgnoreCase 逐段查找，`/`、`\` 等价，去 `.`，解析内部 `..`、拒绝越根。散文件大小写歧义报错，不跟随符号链接；不是对原版文件系统边界的推断。

<a id="comp-0013"></a>
### COMP-0013：分层优先于图片扩展名回退，脚本标签与路径分离

- **确认 Player 扩展**（VFS 分层测试、样例 `.lsc:标签`）：语言覆盖→散文件→VF，每层先原名，缺 `.gal` 依次试 `.png/.jpg/.bmp` 后才去下层。先识别 `mem:`/`save:` 再分离脚本标签，`.lsc` 引用映射 `.lsb`。save: 挂独立存档，普通资源不可写。

<a id="comp-0014"></a>
### COMP-0014：VF 压缩方式、加密标志与 CRC 不等价

- **确认 v100–103 已测范围**（pylivemaker `archive.py/scramble.py`、样例 2,875 项 CRC 差分）：方法 0/1/2/3=zlib/原字节/TScramble/解密后 zlib。独立 EncryptionFlag=0 的 CRC 覆盖存储数据，否则覆盖解密解压数据。RawNameBytes 为目录 XOR 后、解码前字节。未改项复用原流；重新压缩不保证同字节。

<a id="comp-0015"></a>
<a id="comp-0015vf-来源改变偏移基准分卷真实样本仍缺"></a>
### COMP-0015：VF 来源决定偏移基准

- **确认**（样例、官方 save.dat、RJ102113/RJ01230478 实包）：EXE 尾 `<u32 archiveOffset>lv`，条目偏移相对 VF；DAT 目录在0、偏移含目录；EXT 单独目录，同名 DAT 从0起、`.001` 等默认每卷1 GiB。只有 EXE 目录起点限 u32；VF101+ 条目可跨4 GiB，解码见 [COMP-DRILL-VF](#comp-drill-vf)。

<a id="comp-drill-vf"></a>
### COMP-DRILL-VF：VF101+ 的大分卷偏移

- **原生/实包确认**：RJ102113 `paradise.exe` 每个 i64 偏移只取一个 i32 key，`cdq` 符号扩展后异或两 DWORD（[VF 地址](research/ida/vm.md)）。RJ01230478 v1.11 的29,281项由此单调，末偏移 `0x3_D8CB4C34` 等于16卷总长；仍按条目读取。
- **实包确认，历史项解释较可信**：两包分别有7/1,724个前导 `/` 项，可与无前缀现用脚本并存，同一前缀名可重复。保留物理目录，VFS 不剥前缀覆盖现用名或当绝对路径（问题是开头斜杠，不是脚本冒号）。原作显式请求行为待 [DRILL-OLD](verification/README.md#drill-probes)。

<a id="comp-0016"></a>
### COMP-0016：显式游戏编码与文本资源编码分开

- **确认 Player 约定**（[编码](formats/encoding.md)、二义 `C2 A9` 回归）：二进制用显式游戏编码，默认 CP932，不逐串猜 UTF-8。TXT/TSV 有 BOM 用 BOM，否则游戏编码；XML 按 BOM/声明，缺省 UTF-8。非法输入/不可编码写入按接口报错；未改 LSB 字符串保留原字节，Unicode 文件见 Q12。

<a id="comp-0017"></a>
### COMP-0017：Length/Copy/Delete/Insert/Pos 的单位是字节

- **手册确认**（`calc.html`）：Length 计字节；Copy/Delete/Insert/Pos 按字节、位置从 1 起，Delete/Insert 回写。J* 按字符；FixStr 删末尾孤立双字节首字节。如 `Pos("うえ","あいうえお")==5`、JPos=3。任意非法位置/尾字节搜索不由例子证明。

<a id="comp-0018"></a>
### COMP-0018：Unicode 字符与字节残片是播放器扩展约定

- **确认 Player Unicode 模型**（[LegacyByteView](formats/encoding.md#unicode-内部字符串的映射)）：可编码字符计实际宽度，不能编码的 scalar 计 2 字节；J* 不拆代理对。首/尾残片 U+FDD0/U+FDD1 各计 1，FixStr 只删末尾首残片；Pos 序数搜完整字符再换算。残片不自动拼接、不用于未改字符串回写，任意尾字节/越界/空查找不据此外推原版。

<a id="comp-vm-08"></a>
### COMP-VM-08：LPB 尾部是目录/盘号表

- **布局确认**（`18CAB4→18CD67→7989C`，`797C4` 对称写，样例112项/官方11项到 EOF）：LPB SystemSettings 后为 `u32 count` 和重复的长度字符串、u32 盘号。保留尾部原字节；语料盘号均为 0，跨盘行为未验。

<a id="comp-kit3-01"></a><a id="comp-kit3-01lsb-paramtype与原生调用返回值2026-11-15"></a>
### COMP-KIT3-01：LSB ParamType与原生调用返回值

- **确认**（样例 IDA `18AFCC/18B4E8/1742D8/18F42C/18C7C0`，官方 XML/B101–104）：LSB 版本后 u8 是页返回类型 `ParamType`（新建默认1），不是 Flags。0/1/2/3/4=Var/Int/Float/Flag/Str；`@Result` 写调用帧返回对象，0 未绑定不写、读取零/空，与 `@ParamStr` 无关。原值读写保留；Player 动态返回模型不证明原生强转。0 非“整页不能启动”，也不能单凭它解释黑屏。

<a id="comp-kit4-01"></a><a id="comp-kit4-01组件完整属性行与-nil--空解析器2026-11-15"></a>
### COMP-KIT4-01：组件完整属性行与 nil / 空解析器

- **确认**（样例 `18FDA7/18FE34/18FF8A/191772/17D9F4`，261 LSB、42 XML 表、原版 probe）：属性 mask 缺位是 nil，置位空表达式是非 nil、零操作数的 parser（四个 00）；ImgNew 无条件复制 PR_DELAY[26]，缺位会先于 GAL 访问失败。公共 setter 跳 nil、对 empty 应用默认；PR_VISIBLE 两种默认均真，不能归为菜单单一根因。显式表连未用行一起保留；无表用 [24 类规范行](formats/lsc.md#component-rows) 加扩展，不规范化读入 LSB。Player 跳过 empty，包括空 NAME，不应变成 `"0"`。

<a id="comp-lsc-01"></a>
### COMP-LSC-01：两种源码存储与预处理

- **确认当前语料**（172 份官方源码与86对 LSB）：XML v200 Param 是启用表，Params/Targets 可用 U+0002/CRLF。B101–104 命令逐行 hex→XOR 77→CP932，最大命令 N 有 N+1 行表，B104 末表也 XOR；完整槽序按表过滤。Mute 不取消 IFDEF/IFNDEF/ENDIF 预处理，LPR 空 Value 是未定义；Comment/普通静音块不执行。

<a id="comp-lsc-02"></a>
### COMP-LSC-02：源 While 展开与连接运算优先级

- **确认实例/编译 IR**（官方事件脚本 ObjName、59 对循环、`sequence.html`）：While 展开 Init/条件/体/Loop，Continue 到更新，Break 到循环后；源序号与 PC 分开。辅助指令磁盘 NotUpdate=0 但有效值恒真（COMP-SAVEFLOW-01）。`"エディット" ++ i - 3` 先减后连，不代表已穷举优先级。

<a id="comp-lsc-03"></a>
### COMP-LSC-03：原生常量编码与现有 VM 分歧

- **确认**（START/选项/输入源码 vs LSB、原生名表）：FRONTSURFACE 为空串，BACKSURFACE=`\x01`；FL_STAY/OUT=1/0，WP_NONE/FADE/BLINDV=0/1/3，IM_NONE/ALL/CLICK/LCLICK/RCLICK=0…4，IM_DONTCARE=3 是 IME 值非鼠标位；VkmWheelDown/Up=256/257。

<a id="comp-lsc-04"></a>
### COMP-LSC-04：原生文本宏与样式证据界限

- **官方 `text.html`、LPR 与 52 个 TextIns，宏/分页高可信**：`{CGNEW …}` 是 `[Tag]` 宏，代入 `%N` 后编译标签。EVENT 内 `\n` 生成 CRLF 参数，END 标分批；CLEAR 翻页，源物理换行不直接产生 BR。字号等用 COMP-INT-02，Unknown6 是 AA，现拒绝 NOBR。`%常量名%`、完整条件/链接排版与像素等价未验。

<a id="comp-p3-01"></a>
### COMP-P3-01：富文本表项计数与翻译后的重算

- **格式解释较可信，写回策略确认**（pylivemaker `novel.py` TDecorate/Condition/Link 与 replace_body，261 脚本恒等回填）：正文修改后按引用 glyph 重算表项 Count；恒等不变，局部 Ruby 复制表项，旧 LinkName 按 glyph 保留，新 Link 按 ID 计数。旧 LinkName 运行时消费和原版对计数的依赖未全验。

### COMP-VNTT-PAGE：译文中的两种换行写法

- **Player 交换约定，实包确认**：RJ01017228 用户译文的 104 个页段包含字面 `\n`；与 LF 一样绑定到 TpWord 的行 Return 后，24,813 个页段只剩 1 条含 `\像` 的译文被拒。`\\n` 仍是显示反斜杠加 n。普通字符串（含资源路径）、PR_TEXT、LCM、变量别名不作页文解码。[约定与包格式](design/localization.md#页段控制符与样式q12)。

## 场景、控件与文字

<a id="comp-vm-10"></a>
### COMP-VM-10：表/裏、Cabinet 与媒体停止的运行时边界

- **手册确认**（`graphic/object/media.html`）：Flip 把裏移到表；FL_OUT 移走指定前景，FL_STAY 只留下指定前景，孩子随父，Delete 清新裏。Cabinet 把后台对象移入/移回、柜内无更新/idle、空柜销毁。MediaPlay 从头播放；MovieStop 毫秒到期停/销毁，原版后端停滞另见 COMP-P6MEDIA-04。线性淡变/快进时钟是 Player 策略。

<a id="comp-kit5-01"></a><a id="comp-kit5-01普通兄弟组件的名称字节排序2026-11-15静态及用户probe-v3确认"></a>
### COMP-KIT5-01：普通兄弟组件的名称字节排序

- **确认**（样例 `16CE48/18824/16CB58/16CDB0/16A8D8/16DA58`、[用户 probe v3](archive/docs/research/native-kit5-ordering.md)）：同父先比 `PR_PRIORITY(+10h)+内部偏移(+14h)`，再区分大小写比无符号 CP932 字节、短前缀在前（愛先于悪）。正序绘制、逆序命中；孩子不能越过父层级。Box/Img/Caption/Menu 默认优先级 0。追加/换父/改不同优先级重排（后者清偏移），只改名延至下次；QuickSort 不稳定。裏是独立同型树。拖影/保留名 `01 01`、`01` 前缀、菜单项/Cinema 有专门顺序，不外推 i32 溢出。Player 缓存键 `0+CP932` / `1+UTF-8`，查名规则另计。

<a id="comp-step4b"></a><a id="comp-step4b原版重存flip-中途与子树裁剪2026-11-21"></a>
### COMP-STEP4B：原版重存、Flip 中途与子树裁剪

- **确认**（`graphic/interface.html`、样例 PE、原版图/事件及[单字段槽52](archive/docs/research/p6-step4b-portrait.md)）：祖先几何逐层相交，右下不含，空几何排除子树。绘制再交正宽高 `PR_CLIP*`（绝对原点＋左上，任一维0不启用）；命中只交几何，逆查孩子，不裁父透明像素。位置=父原点＋位置＋plus−缩放后 offset；旋转取外包矩形。PrevMenu/Cinema 先查自身矩形；两物理面各裁，Cabinet 非普通可见树。探针 IN/NOTIFY/NOTIFY/OUT 不证明特殊运动/遮罩边缘。

- `TWdPage.Reported` 为本页完成；行号等于行数可表示页尾，不能按本机字体或其它页未完成截断/重放本页。挂起 Flip 完成才交换活动面，按 Delete 清旧面；Player 换面后的树不可配原生中间 PC。Scene `+44h` 选活动面，type8 的 Idle 页必须写 `+180h`，不可强制重显角色。官方标题 23/57 的调用/等待对照见 D-P6-STEP4B。

- **原版自读与槽24**：非空 PushVar＋普通 DB 的14为负对照，正向须空栈保存、回调再 Push/Pop。`135258/135384`：Sound.PlayState 是模式而非布尔；暂停位置、回卷/静音已验，淡变包络未证。Cinema Repeat 在 `+D0h`。[互通实验](verification/README.md#function-probes)。

<a id="comp-int-03"></a>
### COMP-INT-03：几何、父子 alpha 与鼠标忽略枚举

- **手册/名表确认，alpha 独立较可信**（`graphic.html`、`1BA4BC/1BA30C`、样例全屏 Mes）：整数 zoom 256/浮点1，offset 为锚，POSZOOMED 令 XY 也缩放。父背景 alpha 不乘子文字。IM_* 0–4 是枚举，忽略本次点击则查下一命中。39 个 WP 中 WHITE/BLACK/FLASH=12/13/14。亮度见 COMP-FX-02，同层排序见 COMP-KIT5-01；后端缩放未证逐像素等价。

<a id="comp-ui-01"></a>
### COMP-UI-01：控件状态、分组与用户改值

- **手册/键表确认，Group=-1 为 toggle**（`interface/calc.html`、`option3.html`、`13EB34/139FEC/140D8C`）：Button 的 clicked/pressed、NOTIFY/PLAYEND 分开，非零组互斥，最后显式 ALLOWALLUP 同步组员。PrevMenu 的 Down/Settle/Dis 是 selected/确认/禁用。Slider/Scrollbar 仅用户改值且值变化以新值字符串通知；垂直 Slider 向上增、Scrollbar 向下增。Gauge 全程 DELAY 与损失等待 DURATION 分计。

<a id="comp-prev-image"></a>
### COMP-PREV-IMAGE：预览菜单的空图、命中与内部名

- **手册与样例 EXE 确认**：`selimg.html`「有効条件」的公园示例：禁用而未配禁用图时地图上没有公园，配图后可见但不可选。`1374D4/13756C/137598`：Enabled、GetVisible、子图的 SOURCE 是独立值。`SetEnabled(FALSE)` 直接赋 Dis（可为空）；`126CD8..126CEA` 空源使宽高为零，无鼠标命中，不能挡下层，也不因鼠标经过而触发 MAPIN。反之，有可命中禁用图时仍可成为活动项、发 MAPIN，不能确认；手册的「无反应」不是不派事件的保证。
- **汇编确认**：进出/选中/确认/完成分别赋源（[逐分支表](design/controls.md#prevmenu-images)）；组0空 Settle 保留图与时钟。`139370` 取同一菜单**文件序第一个真实命中**，`1394B8` 另检 Enabled。`139FEC/13A038` 箭头循环只看子图 Visible，空图禁用项也可由键盘触发 MAPIN；Enter/Space 须已启用的活动项。
- **汇编/脚本确认**：`136D92..136DFE/170270` 注册 `#1+菜单名+#1+十进制空闲编号` 子图。G-RJ124341 的 `000000FD` 读子图 SOURCE、本地坐标和 ORIGWIDTH/HEIGHT 计算世界地图锚，不是固定坐标。设备光标与同负组边界见[实机实验](verification/README.md#prevmenu-probe)。

<a id="comp-ui-02"></a>
### COMP-UI-02：状态图拼接格与菜单几何

- **手册/样例图确认**（`interface.html`、选择菜单 opening.lsb 的 WIDTH/ORIGHEIGHT）：数值控件条/滑块/按钮横切 2/3/6 格，Menu 卷轴/勾选横切 7/2 格，不是 GAL 帧。BARSIZE 为条长、另加两端按钮较可信。ROWCOUNT/TOPINDEX 改可见窗口不改原始项索引，ONOPENING 已可查尺寸；九宫格平铺边和中心。字体余白不保证像素一致。

<a id="comp-menu-opening-input"></a>
### COMP-MENU-OPENING-INPUT：首次显示、全表右键取消与确认回调

[样例与 RJ 同版 EXE 的逐项地址对照](research/ida/scene.md#rj-menu)。下列原生时序为静态证据，画面与点击结果另由 Player 复现。

- `interface.html#menu` 把 ONOPENING/ONOPENED 分别定义为开前/开后。两个运行时的动画路径都先量尺寸、排 74、将高度置零（绘制器跳过菜单行），到 DELAY 才恢复目标高度并排 75；立即打开分支按 74→75 入队。RJ 存/读和系统菜单均在 74 中用 WIDTH、ORIGHEIGHT 定位。Player 允许脚本量尺寸；开前脚本（含子调用）主动等待或返回前，菜单及子树不呈现、不命中。实际开合动画仍待逐帧对照。
- 右键**按下**时，在坐标命中之前逆序检查注册的 Menu / PrevMenu / MapImage；检查自身可见、非暂停、当前表、非 Cabinet、`RCLICKSCRAP`、IgnoreMouse 为 0 或 3。首个接受者消耗 `@RClick`，不产生下层 down/up。普通命名命中接收 down 时同样清边沿；未命中仍可由 idle 脚本读取。
- PrevMenu 的 `ONSELECT` 会按 sender/事件号查重，但非自动销毁的 `ONPLAYEND` 是**每次确认完成一条**，带该次的名字和索引，先前处理器挂起也不折叠。`Flip(StopEvent=TRUE)` 暂停派发，按下仍可入队。RJ 槽 20 的五个按钮在读档后 500ms Flip 内重入这个条件；只发 `ONSELECT` 会让脚本关闭整条工具栏输入，须由 `ONPLAYEND` 恢复。
- 脚本写 `PR_PARENT` 时找不到指定父名，保留当前父。RJ 的系统菜单并不自动销毁：`初期化.lsb` 重用布尔局部 `mes` 后传来的父名是 `FALSE`；`右クリック時.lsb` 通过 LoadCabinet / Flip 返回。若把 `FALSE` 记为新父，正常开场、读档后的消息框都会脱离绘制树。对照步骤见[控件实验](design/controls.md#rj-menu-probe)。

<a id="comp-menu-auto-01"></a><a id="comp-menu-auto-01menu自动宽度与滚动条2026-11-15原生现象确认player兼容项开放"></a>
### COMP-MENU-AUTO-01：Menu自动宽度与滚动条

- **原版截图确认，尺寸算法开放**（KIT5 `main.lsb`、用户 probe v3）：省 WIDTH、34 项、ROWCOUNT=20，原版随文字扩宽，显示长标签和20行，无滚动条；Player 默认220px、有滚动条并裁字。边距/字体测量、超出行数的滚轮/翻页尚未定；以 `menu-layout` 同页图判读，与兄弟排序无关。

<a id="comp-ui-03"></a>
### COMP-UI-03：焦点、捕获、编辑与输入快照

- **确认**（`interface.html`、样例键表/菜单/历史脚本）：`@KeyPush/Click/Repeat` 为电平/边沿/脉冲，读不消费，事件携本轮全部键号；Menu 端点不循环，PrevMenu 按文件序循环，`@ActiveCompo` 单焦点。Edit NOTIFY 是 `(键号,已提交文本)`；IME 组字不写 TEXT。CAPTURELINK 按链接字命中；确认先于正文 idle、失效 idle 不再派发为样例支持的较可信时序。页完成时工具栏见 COMP-REL-02。

- Player 逆序几何命中、mask 默认 alpha≥128 逆变换；区外 release 送捕获者但不确认。400/50ms repeat、Tab、读档清捕获及未提交组字是宿主约定；Cabinet 冻结控件时钟。父几何与显式绘制 clip 区别见 COMP-STEP4B，设备 PrevMenu 正确顺序见 COMP-STEP4-INPUT。

<a id="comp-ui-04"></a>
### COMP-UI-04：ロード菜单的数组返回前置条件

- **确认实际用法**（`■関数.lsb:16 [pc18]` 与挂起存档测试）：`SetArray(@Result,50)` 后可逐项写存档标题；Call 返回整数组，保留维度与元素，挂起时进补充字段。不是任意表达式自动传引用。

<a id="comp-ui-05"></a>
### COMP-UI-05：历史滚动条与文本只展示接口

- **确认脚本契约**（样例、mes-control 的历史初始化/调用/idle 脚本）：注册格式后 MAX=`@HistoryCount−履歴用ボックス高さ`，VALUE/CallHist Index 与 Count 都用像素；首屏显最新。程序 setter 不发用户通知。LOG / SYSTEM→「シナリオ回想」沿原脚本进入；DisplayOnly 不重放事件/记已读；事件显式 Exit 后仍处理该轮队列，防滚轮边沿在 idle 前清空。

<a id="comp-step4-input"></a>
### COMP-STEP4-INPUT：选区、Memo 与设备点击

- **确认**（`interface.html#memo`、`132470`、原版槽18/26设备日志）：Memo 常驻竖槽，未溢出时禁用。拖选/预编辑不写空串，只在提交、显式替换/删除时改正文。PrevMenu 左键参数是逻辑坐标减组件绝对原点；再按可用项先结束旧动画，匹配释放才确认；旧 SELECT 活动时抑制同类 SELECT，不抑制新动画/END。该 Button 探针仅发进出/NOTIFY，无 down/up。按下后还须消费已经锁存的 `@LClick`，避免正文 idle 抢先（`1394A7→16AA54`）。

<a id="comp-step4d"></a>
### COMP-STEP4D：Memo 冷读和官方场景回想

- **确认**（v200 `132970/132ADC`、原版36/42）：Memo 冷读从顶，无 caret/选区/视口字段。Player 补充保 UTF-16 caret/anchor、像素 Scroll（含显式0）；看无输入首帧。无 HANDLEKEY 的 Button 不抢焦点，Edit/Memo getter 恒真，基类仍写原 `+A1h`；暂停不可聚焦，只读可选。

- mes-control LSB/回传：标题「シーン回想」第三项在 `0000001B(10)` 的13页后 `11→49→50 Exit` 回列表，Ctrl/逐页点出口相同。与正文「シナリオ回想」履历不同，原版快进耗时未核。

<a id="comp-rel-01"></a>
### COMP-REL-01：窗口标题、自定义光标与离焦设置

- **手册与模板确认**（`option1.html`、`calc.html`、`faq_project.html`）：LPB ProjectName / LPR Title 为标题；`@Title` 只读、`@FullScr` 可写。组件 PR_CURSOR 优先于全局 `@Cursor`。Alt+F4 退出；样例、两种 mes-control、ADV-TYPE1 及手册未见专用 F3/F4，仍有“任意键”脚本，不能推论所有游戏。离焦停止含声音；LPB 已核并接入（COMP-KIT-02/FUNC-06）。无边框、缩放、CUR 多图取最大是宿主策略；真实热点、混合 DPI/IME 待对照。

<a id="comp-rel-02"></a>
### COMP-REL-02：样例工具栏页完成瞬间的禁用图

- **确认 Player 此两页，非原版逐帧结论**（样例预览菜单处理 147–175、`sample-toolbar` 同时刻图与状态）：页完成回调7项均画禁用图，32–48ms 后6项无需悬停即恢复；未读 SKIP 仍禁，动画帧为0。LOAD 悬停只切 A/B 图，读稳定画面和回调快照要分开。

<a id="comp-media-04"></a>
### COMP-MEDIA-04：文字换行、禁则与揭示单位的边界

- **Player 规则确认**（TpWord 字段、文字布局测试；手册未见禁则表）：按 Unicode text element 揭示、字符级自动换行，禁则可选闭标点悬挂/开标点移行，Ruby 不拆组随首字揭示；VM 处理 Page/Clear。精确禁则、Ruby、非 AA 光栅和扩展 Unicode 不是原版确认；字段见 COMP-INT-02。

<a id="comp-int-02"></a>
### COMP-INT-02：Decorator 字段与继承值

- **确认**（`1529C0` 读表、`1579CC` FONT 与 TWdChar VMT `151288`）：Unknown2/3/4/5/6/7/8/10/11 的实例偏移（十进制）为 8/12/20/24/32/40/28/44/16，对应字色/边色/字号/样式/AA/描边宽/字体/影位移/影色；Ruby 在 36。样式位 1/2/4/8 粗/斜/下划/删除。字号0、字体空、颜色/宽/阴影 FFFFFFFF 继承组件（如负描边 `15498C`）。格式名与字节保留；Player 现代 AA、影正 X/Y 等距，Ruby 像素未全验。
- **高可信**（手册 `interface.html`、[IDA](research/ida/text.md#字格与-gdi样例-exep6-text-metrics)、[三种原版图的证据](design/text-rendering.md#font-metrics)）：正 FONTHEIGHT/SIZE 是 GDI 字元格高。可改字体时每个字固定宽 H（含 ASCII、全角空格），否则 `A+B+max(C,0)`；宽高均加 `2×描边+阴影位移`，斜体加宽 `H div 5`，Ruby 加高 `max(1,H div 2)`。空 Return 取框默认格高，页首同样加行距。此规则不意味着矢量与原生 hinting 逐像素相同。

<a id="comp-drill-text"></a>
### COMP-DRILL-TEXT：TpWord 104+ 条件是目标消息框名单

- **高可信**（手册 `text.html` 的 IF TARGET，RJ102113 `15750C/15EAA5`，RJ146346 `000059E2:43`、RJ102113 `00000020:88`）：名称以换行分隔，首 `!` 排除，空串无条件通过；`TRUE` 是框名，不是 Calc。空目标0的 glyph 也须保留。`終了待ち` 的 While 要等通知脚本 ONNOTIFY(MESEND) 设置 `__メッセージ終了`，不由 ONPLAYEND 或 idle 代替。

<a id="comp-drill-mes"></a>
### COMP-DRILL-MES：只有事件和翻页也可以有 PR_TEXT

- **高可信**（RJ102113 `1869B8→135C98/15B7C8/15D420`、标题/PAUSE 脚本，隐藏 Player 等待与点击）：属性50按当页各行已显现文字拼接，Event 不贡献串、Return 可见度恒255，贡献 CRLF，不依赖游标是否已到达翻页。此页无正文像素，`PR_TEXT` 却为 `"\r\n"`；PAUSE 不应按空串提前退出。[三作启动检查点与待测边界](verification/README.md#drill-probes)。

<a id="comp-text-01"></a>
### COMP-TEXT-01：稳定页、等待清空及已读提交

- **公开契约/已读提交静态确认**（`text.html`、`13033C→135AD0`、`130103→135B10`、样例播放脚本）：排满或页结束触发 ONPLAYEND；COUNT 为布局页数，TextIns.Wait 等到清空。开始建已读候选，完成先提交再通知；快进/自动由游戏控制。Player 完整段落预排，冻结变量，有 idle/click 时不以同次 Activate 双推；原版渐显量化/超大字形未全验。

<a id="comp-text-02"></a>
### COMP-TEXT-02：命名历史与只展示模式

- **确认**（`text/calc.html`、`194A1A..194A69/11035C`）：FormatHist(Name,Target) 将来源 Mes 的字高/描边/影/框宽高/行距六值复制到命名格式；SetHistoryMaxCount(name,max)。无格式按页、有格式按 Y/高度像素查，容量仍按页；HistChar 仅进历史。Player 冻结富文本/来源，展示不派事件/记已读；清空保留格式、同名不重排、容量缩小按整条消息淘汰是约定。

<a id="comp-text-03"></a>
### COMP-TEXT-03：原生字形状态与官方存档续行

- **字段链确认**（`15655C/1565E4`、`153E68/153EA0`、`154624/154658`、`15B06C/15B0B8`）：页头 3×i32、bool、长度串；无页/节点 count，按源与布局树递归，变量只存一个透明度。官方 v138 4049 字节/29页完整往返，第28页「無論！」可到 PC12，不重发事件。写原生源范围、Formats、GlyphState；半页须布局匹配，Unicode/冻结值/精确时钟在补充项，完成页/重排失配见 COMP-STEP4B。

<a id="comp-fix-01"></a>
### COMP-FIX-01：空表达式的匿名 PropMotion

- **手册/官方脚本确认**（`graphic.html`、mes-control 缩略图准备 38–39、52–53）：空 Name 生成独立匿名 PropMotion，不能都命名 `"0"`；两轴 400ms 从整数 zoom 1 到 256（浮点1）。

<a id="comp-fix-02"></a>
### COMP-FIX-02：Caption 自然尺寸与 CGCaption 字图

- **手册/脚本确认**（`text.html`、CGCHARNEW / 样例 `イベント.lsb:840`）：Caption 按显式换行的最长行/总高度、HA_* 对齐；CGCaption 按 MAPTEXT 左→右、上→下在 atlas 取 GLYPHWIDTH/HEIGHT，ORIG 尺寸仍是源尺寸。样例 HP/MP 格12×26、MP top=27，LUK 固定3「幸幸幸」宽36。TTF 基线、缺字/重映射/尾空行是策略。

<a id="comp-fix-03"></a>
### COMP-FIX-03：源码算术与赋值不能无条件折叠

- **官方脚本/原生 IR 确认**：`s=1+CGモード表示番号/num` 先 Divide、Plus 临时值再 Assign，按数值加后转串，页码 1、2；不能将最终 Plus 直接写字符串目标变成 10、11。直接目标 IR 的类型运算不变，不外推所有优化。

<a id="comp-q6-01"></a>
### COMP-Q6-01：样例事件脚本是较早版本的模板逻辑

- **确认已比对分支**（样例消息框事件 LSB 与官方同名 LSC）：41 vs 42 项，官方多 REPLAYSND；NAMELABEL 既存时样例只改 Source，官方亦改 Left/Top；CREATECG/CHANGECG 在翻转/alpha/Cinema 等参数上有差异。派给随游戏的脚本，不把模板当统一内置实现。

<a id="comp-q6-02"></a>
### COMP-Q6-02：名字表字面的反斜杠 n 在 TSV 导入时转换

- **确认**（`option3.html`、`1848BE→10B360→793B8→78FF4`）：DBLoadTsvFile **仅数据行**、先按逻辑字符把 `\n`→CRLF、`\\`→`\`、`\"`→`"`，再按 TAB 分列；未知组合/表头保留。DBDirectGetStr/HistChar 不再解转义。HistChar 遇 CR 建换行；名字牌事件处理图片。

<a id="comp-l10n-01"></a>
### COMP-L10N-01：运行时校验和局部拒绝

- **确认 Player 扩展**（锚点协议、RuntimeSessionTests）：哈希/位置/名字数/占位符错按条拒绝，译文与旁车条数不同整脚本跳过，别的脚本仍应用；顺序 VNTT 不能推测删项位置。trace/Player 留诊断。

<a id="comp-l10n-02"></a>
### COMP-L10N-02：当前文本重排与设备输入隔离

- **确认 Player 扩展**（D-P4-TEXT-01/UI-01、运行时切换与输入测试）：以稳定控制 glyph 及字区内相对进度重排，保留已求值条件/变量、等待、已消费事件；更新图片键/已知 HistChar 名、未被游戏改写的静态文本，既有历史冻结。F6–F10/浮层独占消费，取消捕获、repeat、IME 提交，返还原焦点；已按住键释放前继续屏蔽，浮层外 Escape 归游戏。比例映射不保证跨语言逐帧相同。

<a id="comp-l10n-03"></a>
### COMP-L10N-03：名字牌 PNG 与原图样式

- **已测名字牌确认**（样例 TSV/GAL、覆盖与中译截图）：PNG 保原尺寸/边框，采内区底色，亮色众数或显式文字色，按墨迹边界缩小居中；系统字体/TTC。130×30 的91图可替 `.gal`；复杂底纹、非矩形及原字形像素不保证。

## Cinema、图像与特效

<a id="comp-cm-01"></a>
### COMP-CM-01：前驱、曲线、端点与时间单位

- **确认**（`1472D4/147608/1473C0/14749C`）：前驱决定起点/通道初值，段半开。有后继 n=duration+1，否则 n=duration；整数线性分母 n−1、浮点 n，正弦曲线1/2，整数增量最近偶数舍入。`147490` 为 π/2；≤106 时间×2，内部60Hz。[含 duration=1 的完整公式](design/cinema.md#插值公式与取整)。OpacityCurve 实为旋转曲线，Parameter 为优先级，ExtraPosition 是拖影间隔/寿命。

<a id="comp-cm-02"></a>
### COMP-CM-02：Opacity 零默认与超范围加算

- **数值/路由确认**（`148A15..148A9B/14AD4C/123614`、白闪实图）：插值前分别把 0 端点换 255，线性插值，负结果 v 变 256−v；Alpha>255 使用加算强度 Alpha−256，600 即 344，不先夹值。原绘图设备舍入/饱和待对照。

<a id="comp-cm-03"></a>
### COMP-CM-03：Period、重复起点和音轨根对象

- **静态确认**（`1490D4/1481B8/147270/1361B4/171858/14CF00/14D100`）：Period 是图像周期缓存，加载后为 GAL 各帧延时和，不循环属性包络。容器 Parameter 为重复起帧 S；非循环保持尾帧，声音只在 min(end,D−1) 前活动，前驱链共用根声音。Playback 大步跨圈取 `min(frame%D+S,D−1)` 重设时钟；Timeline 的 `(after,through]` 事件与无步长依赖是宿主接口，设备偏差校正不仿制。

<a id="comp-cm-04"></a>
### COMP-CM-04：Q3 动作是单宿主属性替换

- **确认**（`graphic/interface/text.html` PR_SOURCE；`1479AC/149318/14AD4C/14BF3C/171858`）：LMT/LCM 同构，动作覆盖同一宿主；并发按文件顺序后写胜，空段/终止保持。锚点开时加 `capturedHostXY−Anchor`，否则绝对本地坐标；父平移一次，保留宿主 priority，宿主显式移动才改捕获基准。不重复乘宿主 alpha；Image/Button/Box/Text/Tile 的覆盖掩码见 `MotionSource.GetOwnedProperties`。无亮度通道，原生中性255，不是加性shader增量。

<a id="comp-cmint-01"></a>
### COMP-CMINT-01：Cinema / Motion 完成、暂停和帧属性

- **确认**（`graphic.html`、`1361B4/136292/1362CD/1362D2/171858`）：Cinema INDEX/COUNT 是帧/帧数；PAUSED 停整个组件，ANIPAUSED 仅动画；非循环停 duration−1。尾帧完成 AUTOSCRAP 则删除不发 ONPLAYEND，否则非循环只发一次。Motion 内部度数，宿主 ANGLE 每周256、FLOATANGLE 弧度。超多完整圈声音只补首尾是宿主策略。

<a id="comp-cmint-02"></a>
### COMP-CMINT-02：预览菜单的确认图完成事件

- **确认**（`interface.html`、mes-control 预览选择 LSC）：PrevMenu COUNT 为项数；点击 ONSELECT，确认图 GAL/LMT 到尾才 ONPLAYEND，两者都传 name/index；AUTOSCRAP 则删除不通知。标题脚本靠两次事件完成，不可合并；原版完整 hover/组动画时序未全验。

<a id="comp-cmint-03"></a>
### COMP-CMINT-03：Cinema 呈现和证据边界

- **Player 合成验证，原生数值范围确认**（白闪/地图 CREATECG、COMP-CM-02）：图像、文本、矩形、平铺取求值后变换与 Alpha；加算 RGB×`(nativeAlpha−256)/255`，不夹511。内部两面透明预乘，使用同一 0–38 转场和粒子/拖影管线；DirectDraw 超范围饱和/文字对齐/AA 的原版像素待验。

<a id="comp-func-05"></a>
### COMP-FUNC-05：命名 Cinema 属性与新增版本头

- **现代官方 PE 静态确认**（`18A831/18A893/189974/189A60/14CD0C/1C2D54` 与 `calc.html`）：函数169/170 Get/SetCinemaProp，v113+ 共同轨头后读名称；101 项 COP，SOURCE=65、NAME=100。旧无名轨无法按名匹配。Player 每实例写时复制、保存覆盖；v202 线格式见 COMP-STEP4-SAVE。前驱端点、`vk_named_upper` 和实际呈现仍有差异。

<a id="comp-media-03"></a>
### COMP-MEDIA-03：Alpha 范围与基础 Flip 含义

- **手册确认**（`graphic.html`）：alpha 0–254 普通、255 不透明、256–511 加算；WHITE 表→白→裏，BLACK 表→黑→裏，FLASH 白→裏，FADE 裏淡入。Player 加算 `(v−256)/255`，白/黑各半时长、线性淡变是策略；FADE 位移与参数已接 COMP-FX-03。

<a id="comp-fx-01"></a>
### COMP-FX-01：PropMotion 的更新、取整与保存

- **确认**（`object.html`、`1440F8/144298/17FEC4/175438`）：独立 type26 首次更新抓初值，先求值/写统一 setter 再加 delta，检查目标身份、完成移除；匿名也执行。整数目标向零截断，非 Cinema 的 RoundToEven。[t=0、n−1 与 INC/DEC 正弦公式](design/effects.md#1-propmotion)。Target/属性/终值/时长/类型/初值/累计 ms `+34`/暂停 `+42` 入流。PLUSX/Y 在缩放/中心后加，不改 LEFT/TOP、不再乘 zoom。多 motion 创建序/负 duration/Cabinet 归属为 Player 约定。

<a id="comp-fx-02"></a>
### COMP-FX-02：亮度与缺图

- **确认目标端点/占位，像素部分较可信**（`124F44/125150/12500C`、`13F048/13F184..13F204`）：手册标为 −255…255；目标运行时图像默认255、夹0…255、255跳处理，RGB×brightness/255 是策略。普通/文字/Cinema 共模，Motion 拥有时忽略宿主。缺图先清旧帧，单帧8×8零填充、透明色0（全透明较可信）；普通 VFS 仍可失败。保留缺失诊断与请求位置，不擅补零、剥 runimage 或加游戏别名。

<a id="comp-fx-03"></a>
### COMP-FX-03：共用转场与推测边界

- **接口确认，光栅近似**（`graphic.html`、`1BA30C`、样例动态16种）：Flip/Cinema 共用39种编号、两个参数、Source/DifferenceOnly/Reverse 与 FADE 起始位移。条块默认大小、时序剪裁、随机/角度与波形是策略；同位置整屏差分、空遮罩回退相应普通淡入/白/黑均属推测。[参数与原版对照](design/effects.md)。
- **静态确认**（现代版 [TComFlip 与 GameLoad 顺序](research/ida/save.md#请求提交循环与恢复队列)，官方 `graphic.html`）：有时长的 Flip 在交换/删除目标前取当刻表面；本批次创建的图即使从未单独上屏，也是表面的一部分。GameLoad 恢复场景和回调，但不回滚进程内 `mem:` 文件。RJ01017228 的读档回调先建 `mem:screen.gal` 顶层图，再将其淡出；应从此次读档菜单截图开始。
- **静态确认输入时序，动画帧待实测**（[两版表面命中分支](research/ida/scene.md#stationary-hit)）：无按键、无捕获也会重测当前坐标；命中改为新控件时不必移动鼠标就可进入预览项。输入先于延迟读档提交，因此指的是新菜单可命中后的输入更新，不保证提交当帧高亮。菜单确定动画结束时，指令重绘的控件相位与最后显示的一帧可能不同；普通 Flip 保留已显示的帧，见[场景与实机对照](design/effects.md#2-转场)。
- **静态确认（整屏 Flip）**：WHITE/BLACK（12/13）复制当前半程所选面再对 RGB 饱和加/减灰度；BLURWHITE/BLURBLACK（25/26）先从清晰表面过渡到其模糊副本，中间两小段在模糊表/裏上加/减灰度，最后从模糊裏面回到清晰裏面。这四个绘制器都不读 `DifferenceOnly`。依据：[现代版分派、绘制与像素算术](research/ida/scene.md#modern-screen-wipes)、手册 `graphic.html` 的效果名。RJ01017228 标题出现前的白色字形轮廓来自旧 Player 的差分遮罩；该组 GAL 的 JPEG 色面和独立 alpha 解码一致。[相位和实机对照步骤](design/effects.md#screen-tones)。

<a id="comp-fx-05"></a>
### COMP-FX-05：可视组件同名创建/改名保留旧对象

- **确认可视控件**（`16DA58` 对照基类 `16A404`，`191750→18FF50`、样例事件 pc79）：重名创建/改名先把旧实例保留为可用 `_2/_3…`（已有 ≥2 数字后缀续探），新对象得原名；子树、Order、motion 身份保留。按171项顺序 NAME/PARENT/TAG…逐项求值设置，后续几何可从 `__nm++"_2"` 继承；不预求所有值。非可视对象不据此外推，三条缺图与消失的脸不是同层。

<a id="comp-vis-01"></a>
### COMP-VIS-01：粒子动态表达式、模式和排空

- **公开接口/生命周期确认，外观近似**（`graphic.html`、`12BA64/12BCA8/12AA84/12AF90/12CC4`）：NONE/SNOW/STAR/FLUFF/TWISTER，三实参；DELAY/APPEARX/Y 每次发射再求值，间隔至少2ms，DURATION 到期停发直至池空。独立 LCG 从 VM 种子派生不耗剧情随机流；扰动、TWISTER 深度/缩放、大步取整未作原版等价声明。

<a id="comp-vis-02"></a>
### COMP-VIS-02：火焰固定时钟和缓冲扩散

- **时钟/缓冲确认，颜色近似**（`129A58/129B5C/129CA8/129EF0`）：火焰40ms门、冷却场、四邻扩散、底部热源、1024项表；80位常量 1.2825/4.2175/0.05。[公式](design/particles.md#2-火焰)；九节点调色板/透明阈值近似。Fire 四缩放字段起X/起Y/终X/终Y（`150048/150094/1500E0`）。

<a id="comp-vis-03"></a>
### COMP-VIS-03：Memo、MapImg、Wave

- **结构/单位确认**（`interface/graphic.html`、`128558/132470/12A42C/12A724`）：Memo 多行 VCL TMemo；Wave 逐行正弦作用子层，默认10/200/2000。MapImg 流 i32 区域数，各项 i32 名字字节数+名称+u8 形状；0/1 读4×i32 矩形/椭圆，右下+1（含端点），其它读点数及 XY 对、WINDING 多边形。非 GAL，无真实 `.map` 语料。事件传名/索引；以 MAPIN/SELECT 日志验证，不以显示地图代替命中。原版悬停、Wave 形状/变形命中、IME/行高仍有限。

<a id="comp-vis-04"></a>
### COMP-VIS-04：BLURSPAN与BLURDELAY的精确含义

- **确认**（`1810FC→124E78`、`181111→124F2C`、`124A24/121F9C/1220A8`）：BLURSPAN `+10C` 为生成间隔 ms，BLURDELAY `+110` 为残像寿命 ms（槽15为8/40），初始半强、线性淡出删除，原版姿态/图像变化才生成。历史随机访问重求、宿主采样、128条上限是 Player 策略。

## 音频、视频与字体

<a id="comp-media-01"></a>
### COMP-MEDIA-01：声音时长、音量与循环位置

- **官方 `media.html/script.html` 与样例有版本/文档冲突**：手册写 Sound COUNT=100 ns，目标脚本实际 COUNT/INDEX/OGG/WAV REPEATPOS 为毫秒，见 COMP-INT-01（替代旧宿主单位）。VOLUME 0…1000，PAN/BALANCE −10000…10000；DELAY、停播淡出毫秒。PCM 音量曲线见 COMP-STEP4C。
- **Player 策略，合成回归确认**（`CinemaIntegrationTests`、`VideoVmTests`）：Cinema 在播放前应用 `轨音量 × PR_VOLUME / 1000000` 和 `Pan / 10000`，限时 MovieStop 期间停止常规增益同步，以保留淡出包络。Sound/Movie 换源重播沿用对象的 PR_VOLUME 和 PR_BALANCE；停止中的 Movie 跳过重设。原版内部调用顺序未作推断。

<a id="comp-vm-09"></a>
### COMP-VM-09：声音属性单位的冲突证据

- **目标样例确认，非全版本**：消息框脚本将 COUNT−INDEX 加到毫秒 Timer；`134F2C/135204/19CF04` 与 DLL 转发的最终单位已由 COMP-INT-01 核实。IAudioHost 对脚本用毫秒；设备静音亦推进时间线，不因手册 COUNT=100ns 再缩放。

<a id="comp-int-01"></a>
### COMP-INT-01：样例声音属性最终为毫秒，100 ns 是部分后端内部表示

- **目标 EXE/DLL 静态确认**：Sound COUNT/INDEX/OGG或WAV REPEATPOS 都是 ms。软件 `19CF04/19CF80` 用 bytes/Bps×1000 及逆式；MIDI `D5DA4` 按 ticks×tempoµs/division/1000，`19E25C/19E398` 取同一时间线；DLL `100044C0/10004570` 短流按字节率、长流以3秒缓冲/3000 建立每毫秒单位，RepeatPos 同比；WMP `10002610/1000A330` 内部100ns除10000。这解释了手册冲突，不推广所有版本。

<a id="comp-step4c"></a><a id="comp-step4c标题存档曲目生命周期音量和-memo2026-11-22"></a>
### COMP-STEP4C：标题存档、曲目生命周期、音量和 Memo

- **高可信**（sample PE、`media.html`、对齐录音/存档；[原记录](archive/docs/research/p6-step4c.md)）：普通 Mes `TTpWord+38h=1` 开按高度分页，非已读/快进位；TEXTDELAY 写 Mes`+F8`/Word`+7C`，AA TRUE 在 `+88`=3。Flip 不毁非可视 Sound；MovieStop 渐停仅针对原实例；同名新音源不继承期限，已播放同曲上改 REPEAT 不重启。官方有脚本要求 op2→op1；标题两槽 MUTEONLOAD=TRUE，原版载入静音。

- PCM/Movie 正 v 的衰减（百分之一 dB）`h=min(0,5×(v−1000))`，振幅 `10^(h/2000)`；v≤0 原版发 −10000，Player 静音。500=−25 dB，振幅约0.05623。未设 Movie 音量的两后端默认单位增益，单声道复制双声道；原版 MIDI 走 CC7。Memo 每个末尾 CRLF 是真实空行；绘制/点击/插入点/最大滚动共用实际行高。VCL 外观/光标闪烁不要求像素相同。

<a id="comp-acc-01"></a>
### COMP-ACC-01：声音结束自动销毁与无头淡出

- **手册确认**（`media.html`、mes-control PLAYSND/WAITPLAY）：非循环 Sound 的 AUTOSCRAP=true 在结束即销毁，不发 ONPLAYEND；否则留对象并通知，重复播放不通知。无头 FadeOut 缺轨成功空操作，有轨以可播放虚拟 ms 到期，暂停冻结、跨大帧只推进到终点；是时间线约定非原生音量逐样本证明。

- **官方新版 EXE 静态确认**（[媒体地标](research/ida/media.md)，`script.html` 同证时间/销毁）：MovieStop 渐停 Sound 时立即把旧对象改名 `\x01SCRAP_` 加原名。因此对原名 SetProp/再建 Sound 不碰旧声轨。Movie 则转交媒体而不改名。首次调度采实际媒体衰减 h，正常 PCM 在时限内线性走向 `(h−10000)/2`（百分之一 dB），到期销毁至静音；不是 PCM 振幅线性。MIDI 使用完整差值缩放 CC7。Player 按消耗的输出帧平滑采样，不模拟原版调度抖动或设备音量级差。

<a id="comp-media-02"></a>
### COMP-MEDIA-02：MIDI CC111 和 OGG 标签没有足够原版规则证据

- **样例数据确认，原生循环标签规则未证**（SMF/NVorbis 普查、`media.html`）：46 MIDI 中43个含 CC111、两曲有多点，不足以断言首次标记为循环。默认 FirstEvent（COMP-FX-04）；FirstCc111/LastCc111/WholeFile 为扩展。唯一带标签的 DS-ba12o LOOPLENGTH 超过 PCM 时长；OGG 默认显式 RepeatPos，标签扩展仅收有效帧区间。

<a id="comp-fx-04"></a>
### COMP-FX-04：MIDI 普通循环、TLoops 与 OGG

- **主链确认，推广所有同版本声音较可信**（`19E114→D8290/D7AD4/D77CC/D7D40`）：普通 MIDI repeat 发16通道 CC123、游标0、时钟到首事件；CC111 无特殊分支，TLoops 加载清空，仅见查询/重置，未见添加。无 CC7 时首 note 前插16个0时刻的默认 CC7。DLL `1000339F/100029CC/10003E7A` 支持显式 OGG RepeatPos，不足以证明所有解码器都忽略标签。PCM 循环不仿制设备残态。

<a id="comp-midi-01"></a>
### COMP-MIDI-01：原版 seek 追溯非 note 事件

- **确认**（样例 `19E3C4→D8290/D7A78`）：按毫秒找前驱，游标变时先16通道 CC123；前进从当前、后退从0，追到目标前跳过 note kind1/2，处理 program/CC/bend/SysEx/tempo，kind8 后 Sleep(10)。Player 从默认状态追到请求帧，不合成旧音符/效果；设备残态、sustain/release 听感交 MIDI-M2。

<a id="comp-midi-02"></a>
### COMP-MIDI-02：播放 reset、暂停与循环

- **确认**（`19E114/D8C2C/19E1BC/D8430/D7BC7`）：Play 发 GM System On `F0 7E 7F 09 01 F7` 非 GS reset；曲内 SysEx 转发。暂停记 ms、停音序、Sleep(1) 发16通道 CC123，恢复走 Play+定位。循环只 CC123/回首，不 CC121、不 GM reset/补旧 note。Player 重复初次 PCM 段、暂停保窗口，与原设备残态有别。

<a id="comp-midi-03"></a>
### COMP-MIDI-03：音量与淡变经 CC7 缩放

- **确认**（`19E478/D85D0/D84D8`）：内部 volume 约 −10000…0，`scale=volume/100+100`；16通道发整数 `原CC7×scale/100`，曲内 CC7 先存原值。淡变走同 setter，非 midiOutSetVolume/master SysEx；文件 SysEx 仍可改设备音量。Player PCM 线性 gain/fade 非逐级等价。

<a id="comp-midi-04"></a>
### COMP-MIDI-04：MidiPort 在管理器与状态变量中的存储

- **确认**（`178F18/19E7E4/19E824/19E4B8`、两官方 LSC/LPB）：`@MidiPort` 是名字，管理器 `+18h` UI 序号0，减一开 MIDI_MAPPER(-1)。切端口时暂停/关闭/打开并追溯位置。模板将名字写入 STATUSSAVEDATA 状态变量、启动写回，非普通 slot 设备字段。Player 音色库是宿主配置、端口变量不实际连硬件。

<a id="comp-midi-05"></a>
### COMP-MIDI-05：系统 DLS 音源和效果是兼容策略

- **本机 DLS 解析确认；驱动效果中等可信**（[音色库设计](design/audio.md#p6-midi)、[MSGS 对照](https://zumi.neocities.org/stuff/msgs/)）：`gm.dls` 只读内存转 SF2，235乐器含 GM128/9鼓组。DLS profile 关闭 reverb/chorus 近似忽略 CC91/93 的 winmm 音源，用户 SF2 保默认；不等于同一合成器/波形，听感交 MIDI-M1。

<a id="comp-p6media-01"></a>
### COMP-P6MEDIA-01：视频单位、显示与完成事件

- **单位静态确认、属性手册确认**（`media/script.html`、DLL `10008110/10008190/10006BB0/10006C30`）：Movie COUNT/INDEX 为 MEDIA_TIME/10000 ms。父坐标、缩放/裁剪、原始尺寸、音量/平衡、DELAY 淡入；非循环保持末帧；PAUSED 禁点击，ANIPAUSED 停媒体仍能交互。非 repeat/非 autoscrap 才有结束通知，频率见 COMP-P6MEDIA-04/05。OVERLAY 在最前、不 alpha/旋转/合成；Player 用场景尾不透明纹理，按源时间戳交帧。全屏与点击跳过由脚本决定。

<a id="comp-p6media-02"></a>
### COMP-P6MEDIA-02：流式时钟与欠载的证据边界

- **Player 策略**（COMP-INT-01/FX-04、DLL 缓冲接口、离线 PCM 对照）：长度不随解码进度变，整数消耗相位决定 INDEX。暂停冻结位置/淡变，seek 不重置 fade。同步最多首4096帧，后台有界前取；OGG 从头重建、MIDI 正常非 seek 与基线逐样本一致，显式 MIDI seek 按事件。欠载补静音、计数且时钟推进；原版欠载是停、补静音还是重复未测。

<a id="comp-p6media-03"></a>
### COMP-P6MEDIA-03：LivePixelFont 注册键与格式

- **原生结构/注册键确认，行序有双重实证**：LivePixelFont v100 14字节 magic、308字节头、zlib 目录、对齐8位 bitmap，glyph key 为 CP932 u16。内部名、height、style bit0/1 合做注册键。RJ 同版运行时将字形直接读入原始 DIB，逻辑首行在缓冲区末行，y 增大时以负行距读取；这与 `font0.lft` 的 20px `/` 和存读档截图吻合。同一行及文字排列方向不变；`CHECKSOURCE` 与系统字体回退不经过此解码。[读入和取像素地址](research/ida/text.md#livepixelfont) · [格式与剩余灰阶/基线验证](formats/lft.md)。

<a id="comp-p6media-04"></a>
### COMP-P6MEDIA-04：MovieStop Wait 的对象销毁条件与原版停滞

- **静态＋原版实机确认**（`191DA4/191F54/191FA4/1707F8`、原版 slot40/47）：MovieStop(Time>0) 请求当时对象定时停；Wait=TRUE 等对象在表中消失，不是等淡出秒数；Time≤0 立即释放。MediaPlay 后原版可停在首条 MovieStop，对象未销毁，Player 到期删除。非 repeat/非 autoscrap 自然完毕，原版每帧可重复入队，Player 只发一次。完整页保1000ms淡出，Wait=FALSE 加显式1300ms等；TRUE 变体另测，比较器不去重实际事件。

<a id="comp-p6media-05"></a><a id="comp-p6media-05wmp-子窗口点击边界与完成事件重复2026-11-17"></a>
### COMP-P6MEDIA-05：WMP 子窗口点击边界与完成事件重复

- **本机原版确认**（`media-click-wmp` 与 DirectShow 同点对照）：WMP overlay 点击落 ActiveX 子窗口，出现播放条、无 Movie 回调；DS 有回调。WMP 自然结束约每8ms重复 ONPLAYEND，Player 只发一次。槽47与 `[expected-limit]` 的完整判据见[原生冒烟](verification/native-smoke.md)；用户 WMP 页双方不点击。

## 快照、读档与持久状态

<a id="comp-save-01"></a>
### COMP-SAVE-01：原生 slot 是组件/执行状态快照

- **格式/恢复主链确认**（`file.html`、`18DD5C/18E000`、官方 v138 18,281字节完整重建）：slot 含两个 base/递归对象、非可视对象、事件、命名历史、当前脚本/PC/暂停、帧/参数/sender/返回值、非持久变量及普通 DB。不是仅 PC+globals，亦不证明设备时序。[现行线格式](formats/savedat.md)。

<a id="comp-save-02"></a>
### COMP-SAVE-02：scope 3 与已读状态独立于 slot 回滚

- **确认**（`calc.html`；`193074/17E898/17E430/18DB04`；官方 Status）：scope3 `Persistent=+25`，普通 slot 筛0，Status 反向，另存已读和持久 DB。启动读，GameSave 提交/正常退出写，GameLoad 不回滚。变量有维度、数组、引用及10字节 Extended，不能用8字节 float 替代。

<a id="comp-save-03"></a>
### COMP-SAVE-03：Cabinet 是随快照持久化的内存容器

- **确认**（`object.html`、`19358C/19375C/1708F8`、真实 Cabinet 树）：SaveCabinet 将裏选中对象**移入**同名柜，不复制；柜内不绘制/更新/idle。LoadCabinet 移回裏，空柜销毁。type27 与孩子随 slot 保存；引擎重建后 AfterLoadScript 还可再移柜、调音量和清菜单。

<a id="comp-save-04"></a>
### COMP-SAVE-04：存档资源键、caption、编号与文件位置

- **静态确认**（`file/calc.html`、样例存档脚本、`18E514/18E6E8/CEF84/CEE28`）：请求编号非负 i32，不限30槽；caption 为脚本首字符串。截图独立条目保留 `save:` 键；`mem:` 不自动持久化。原生用首参数目录或 EXE 目录、不可写回退 LocalAppData/清理后的项目标题/save.dat；Player 只写自己的目录。权限环境未穷举。

<a id="comp-saveint-01"></a>
### COMP-SAVEINT-01：当前 VM 往返与原版互通的区别

- **手册与原生字段确认，附加信息为 Player 设计**：普通 slot 不回滚当前持久项；符号回调解析为脚本/PC，先 Call AfterLoadScript 再回到保存处。原生条目加 hash 配对的续行补充，含精确相对时钟、队列、帧、已求值文本与菜单；Cabinet 冻结期限。早期 v138 GlyphState 拒绝已由 COMP-TEXT-03 取代；读写成功≠任意原版双向续行，实机范围见 COMP-STEP4-SAVE/B。

<a id="comp-saveint-02"></a>
### COMP-SAVEINT-02：原生 Control 的基础字段对齐

- **偏移确认，命名较可信**（官方 Mes `(20,29,418,105)`、`16C1A4/16C99C/16C9D0/16C740`）：共同头 priority `+10`、tag `+0C`；Control left/top `+18/1C`，width/height `+20/24`、offsetX/Y `+28/2C`、visible `+30`。不是按实例偏移直接算 PR ID，也不套给 Sound/Timer。

<a id="comp-acc2-02"></a>
### COMP-ACC2-02：存读档指令的延迟提交边界（REL-01，2026-11-14）

- **确认**（`file.html`、样例保存 pc35–56、`18FBCC→1B5323→18C5CC→18DABC`）：GameSave/GameLoad 先登记，在自然调度出口提交；无等待事件尾先完成，显式 Wait 可存活动事件；人为预算耗尽不提交，普通 NotUpdate=0 从下一行恢复。REL-01 的旧错误事件中间态须重新保存，不可用放宽数组越界来修。

<a id="comp-saveflow-01"></a>
### COMP-SAVEFLOW-01：WhileInit / WhileLoop 的有效调度标志

- **原版静态确认**（WhileInit/Loop VMT `188090/188124+4→18EFE4`，调度 `18B88B`）：两个内部循环辅助指令始终继续，磁盘 NotUpdate=0 不令每迭代等一帧。

<a id="comp-saveflow-02"></a>
### COMP-SAVEFLOW-02：AfterLoad、事件与临时画面

- **静态顺序/脚本确认**（`18E217…18E2AA`、`17060C→1716FC`、`1B5317`）：恢复队列和当前上下文，切 AfterLoad 回调，但不全程锁输入，不保证待发事件都在回调之后。样例 UI LOAD 在 GameLoad 前 SaveScreen，回调以 mem:screen.gal 做 50ms Flip；重启经标题也会捕获，直接 `--load-slot` 不会。仅回调缺失 mem 源记瞬态说明，后续普通请求仍报缺图；不伪造截图。首帧点击见 SF-02。

<a id="comp-saveflow-03"></a>
### COMP-SAVEFLOW-03：原生控件事件与预览菜单状态恢复

- **getter/读流/分派确认**（`17EAEC/16D76C/13A350` 等，官方原版槽 UI）：还原鼠标/键盘/焦点事件、IgnoreMouse 多值 byte、HandleKey/Cursor，PrevMenu 暂停/销毁/选择/完成/进出/idle 和 enabled/visible/**selected**（第三 blob VMT+1196，非 Checked）。官方取消系统菜单后脚本 pc12 暂禁 SYSTEM，pc104–133 再算许可；不可强制全启用。

<a id="comp-kit6-save"></a><a id="comp-kit6-savevm附加存档与原生槽的兼容规则2026-11-16"></a>
### COMP-KIT6-SAVE：VM附加存档与原生槽的兼容规则

- **确认 Player 实现**（`LmVm.Save`、`SaveIntegrationTests`、`VerificationTests`）：先写原生 `GAMESAVEDATA<n>`/`STATUSSAVEDATA`，再写对应的 `LMPLAYER_VM_<n>`/`LMPLAYER_STATUS`。补充使用 camelCase JSON，必填 `"version": 1`，`nativeHash` 为原生条目最终字节的 SHA-256。JSON 解析失败、版本缺失或不符、摘要不匹配时，记录补充键和原因并按原生条目恢复；摘要不匹配时还记录预期值与实际值。原生槽损坏、PC 越界仍失败。

<a id="comp-step4-save"></a><a id="comp-step4-savev200-续行与-v202-原生回读2026-11-21"></a>
### COMP-STEP4-SAVE：v200 续行与 v202 原生回读

- **原版槽/IDA 确认**：`Project.Frames` 是待弹 caller，各带 callee 结果类型/值；BaseFrame 是上次 pop 的工作对象。TextIns 的 live100.Flag0 是 Wait，异于 StopEvent；Mes OnNotify 和 Word `+80` 开关均须写，原生事件比 LSB 属性号小1，level=0 才待派发。历史保存源范围，CallHist 才展开；先用 `name=value` 缓存，源表达式失败只跳过该次展开。

- **v202 官方现代 Cinema 槽33字节往返**：v201 起历史组多4个 i32，v202 对 LCM/LMT 按素材轨数逐轨写属性列表，无总轨数；按 COP 取 i32/u8/f64/CP932 串，每实例独立，缺资源不能猜。已核138/200/202。v200 非空 PushVar 复制至 EOF 后还需普通 DB；原版自读也受限（COMP-STEP4B）。PrevMenu 源流存三标志，不存进行中的确认动画；地图取可操作状态。

<a id="comp-fix-04"></a>
### COMP-FIX-04：存档资源说明的范围

- **官方槽、模板和 Player 轨迹确认**：`メニュー背景` 的 `mem:__workscr.gal` 只有引用，回调清理后可续行，不得用标题/缩略图伪造保存时画面。Player 将恢复时缺失 mem 记 `restored-transient-missing`；仅精确模板名且对应 GAMESAVEDATA 不在时记 `empty-save-thumbnail`。已占用槽缺图/坏图/普通缺失仍报告；原版逐帧过渡不据此推定。

## 原版对照、覆盖率与证据边界

<a id="comp-kit-01"></a>
### COMP-KIT-01：独立验证归档的启动条件与观测边界

- **静态确认且原生冒烟已启动**（`CF3BC/18D060/18E7BC/79EC8`）：需 `live.dll` version≥108，LiveLog 可选；无工程目录参数需 install.dat 内嵌标志（样例 is108 文件偏移260）及 VF 才跳过盘搜索。LPB/Status/初始脚本须有效，Flag4 可触发额外媒体检查。SaveScreen 重绘24bpp逻辑表/裏，不是转场混合显示面；两侧缺槽/图均是失败，自比只证明通道。[实机指南](verification/README.md)。

<a id="comp-kit-02"></a>
### COMP-KIT-02：LPB Flag3 是 StopOnDeactive

- **静态确认**（`18CAB4/18CBEF..18CBFD/18D060`、`1B64F4/1B662C`）：LPB≥113 的 Flag3 是 StopOnDeactive，读到 settings/project `+52`，旧版本0。离焦停主计时器/媒体，激活重启并重置 timeGetTime 基准；保留原字节。套件 LPB 仅此一字节不同；真实计时/恢复同步另验 REL-M2，Player 已接 `--inactive project`。

<a id="comp-native-p6"></a><a id="comp-native-p6原版参考优先与套件输入修复2026-11-15"></a>
### COMP-NATIVE-P6：原版参考优先与套件输入修复

- **样例/现代 PE、样例 LPM 与原版冒烟确认**：归档 LPB init/exit 均须链接到 `.lsb`；XML LPM 版本≥200，非二进制106（`10E180`）。样例 TTpWord 只读装饰表，现代支持条件104/链接105但条件 `-1` 非合法项。编译选最老无损102/103/104/105；104+ 无条件用空目标名单（[COMP-DRILL-TEXT](#comp-drill-text)），105+ 补空链接并重映射。原版流式接口 `198104→197268` 只给原始 range/file 或 TScramble 流，不解 zlib；原版包流媒体用 None(1)，MIDI 可压缩，不改通用 VF 规则。

<a id="comp-native-p6-r3"></a><a id="comp-native-p6-r3原版第2轮确认与剩余采集修复2026-11-15"></a>
### COMP-NATIVE-P6-R3：原版标题、流媒体与采样

- **原版采集、`option8/menu_scenario.html` 确认**：None 归档 MPG/AVI/RGB-AVI 可见；WMP/overlay 的逻辑 GAL 可黑，应看显示面。原作默认 DirectShow，可设 `[Video]UseWMP=1`，WMV 不需散放（见下一条）。Player 用可 seek 的 VFS 内存 AVIO。标题等待≥3次选择/idle、跨度≥1200ms；warm 须有预热分支、cold 禁有，黑底菜单须显式设对比色。

<a id="comp-native-p6-r4"></a><a id="comp-native-p6-r4wmv原版专用集成路径限制与wmp参考2026-11-16"></a>
### COMP-NATIVE-P6-R4：WMV 原版专用集成路径与 WMP 参考

- **本机原版实证＋静态确认，挂起调用未定位**（[第4轮](archive/docs/research/native-p6-round4.md)）：同字节 WMV 的 None 归档/散放均停在 UseWMP=0 的 Movie(0)，WMP 可完成。32位通用 DS/ASF/RGB24 矩阵可用；样例 DLL 明建 WM ASF Reader、IObjectWithSite/CKeyProvider→Load→逐 pin Render，自定义 RGB24/24bit BI_RGB renderer，非通用 RenderFile；不能定罪某接口或推及全部 WMV。WMP 为执行参考，两个 DS 短项仅命中精确停滞且缺后继产物才 expected-limit。标题用截图同源 BitBlt/GetDIBits 而非跨进程 GetPixel。

<a id="comp-kit6-ui"></a><a id="comp-kit6-ui验证页面反馈与原版参考边界2026-11-16"></a>
### COMP-KIT6-UI：验证页面反馈与原版参考边界

- **页面/输入合同，隐藏 Player 与原版探针证据**：合成用户控件明确字体/对比色/标签/状态图，显示地图/Wave/Focus 等计数；Memo 的 Length 是编码字节。直接入口 Call→Wait1200→Terminate，终点和读档回调保存留≥1200ms。DirectShow 页测 MPG/AVI，WMP 独立 WMV，后端/点击例外见 COMP-P6MEDIA-04/05。隐藏输入不证明真实 IME/设备音色；生成物齐全不等于画面可用。已知 Menu 宽度、soak/兼容差异单列；v202 见 COMP-STEP4-SAVE。

<a id="comp-acc2-01"></a><a id="comp-acc2-01附录缺口的语义用例与缺失视频策略2026-11-14"></a>
### COMP-ACC2-01：附录缺口的语义用例与缺失视频策略

- **手册语义/真实分派与缺文件降级分开**（`calc/text/interface/media.html`、AppendixAcceptanceTests）：20函数/8指令有语义断言，53指令和81函数＋DBDirectGetStr 有分派用例；不把触达当画面/剧情覆盖。样例唯一 Movie 位于未被其文本事件触发的 PLAYMOVIE。缺源/后端时 Player 记诊断、PLAYING=FALSE、不中断；实验 slot31 留存在性/结束事件/5s等待/弹框对照，不把降级当手册结论。

<a id="comp-play-01"></a><a id="comp-play-01通关永久状态与自动输入的证据边界2026-11-14"></a>
### COMP-PLAY-01：通关、永久状态与自动输入的证据边界

- **脚本/六条 fresh 路线确认**：官方 `00000048.lsb` PC35 写 scope3 解锁，第二周目公园才有长结局项。样例 `シーン回想A[50..53]` 分别10/10/1/10（堕落门槛≥1）。以实际源页段、永久标志、回标题联合判定；`--fresh` 新目录、仅合法输入，负选择是放弃，未知不选首项。存在资源诊断；续档、静态入口、原版反向互通均非 fresh 证据。[分支与检查点](design/release.md#route-checkpoints)。
