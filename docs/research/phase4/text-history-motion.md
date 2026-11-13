# Phase 4：历史、文本播放、已读与 PropMotion

日期：2026-11-14；实现状态以合入的 `main@02997bb`（含 P2-INT）为准。属性数字沿用 [组件文档](components.md) 的零基约定。
静态地址是样例运行时 VA；本轮因 IDA worker 上限，新增函数先用研究副本 PE 的 x86 指令离线复核，
不是原版动态实验。可复查入口汇总在 [IDA 地图追加](../ida-landmarks.md)。
**已实现**：P2-INT 的 glyph→富文本、Decorator 继承、字体链、正文与 caret 同源排版，沿用 COMP-INT-02；
本篇重点是自动分页、历史范围、已读提交和播放时序。手册行号按去标签后的同名文本定位。

## 1. 历史不是一个页计数器

### P4-H01：两种坐标模式与 FormatHist 参数方向（确认）

| 功能 | 对外契约 |
| --- | --- |
| `FormatHist(Name,Target)` | **Name 是用于取格式的消息框名，Target 是注册的格式/历史组名**；不要按字段英文反过来解释。Target 省略为默认组 |
| 无格式的 `CallHist(Target,Index,Count,CutBreak,FormatName)` | Index 为零基历史页号、0 最旧；Count 为页数；CutBreak=true 去掉页间空隙 |
| 有格式的 `CallHist(...)` | **Index 为历史 Y 像素坐标，Count 为像素高度**；CutBreak 被忽略；FormatName 选择注册组 |
| `@HistoryCount` / `GetHistoryCount(name)` | 默认组 / 指定组的可调用长度：无格式为页数，有格式为像素高度 |
| `@HistoryMaxCount` / `SetHistoryMaxCount(name,max)` | 最大历史**页数**；有格式时以注册框排出的页为单位，无格式以 TextIns 的页为单位；不是像素上限参数 |
| `ClrHist` | 无参数清历史；与 `ClrRead` 清已读是不同操作 |

出处：`text.html:2204–2237`、`calc.html:524–566`；样例 `メッセージボックス作成.lsb:200–226`，
`プレビューメニュー処理.lsb:177–219`；原生 `194984` 先查 Name 对象，再以 Target 调 `10F000` 建格式项。
`GetHistoryCount/SetHistoryMaxCount` 名称参数由模板和编译脚本直接证明；旧手册只详述默认系统变量。

注册必须发生在加入历史之前。原消息框可立即销毁：注册的是格式值，不是永久持有该可视对象。
样例创建临时框→注册→删除父框，依次注册 `(標準)`、`全画面`、`左下`、`左下簡易ステータス用`、
`全画面特殊表示用`、`標準透明` 六组；另在 `ノベルシステム/■初期化.lsb:116` 注册默认组。
六个命名组分别执行：`SetHistoryMaxCount(group, @ScrHeight * 10 / box.Height)`，表示约十个屏幕高度的容量。

### P4-H02：注册的内容与历史数据（确认主结构；边界较可信）

`194A1A..194A69` 从消息框取六个几何/排版值：字体高度、字体边宽、字体阴影、框宽、框高、行距，
放入格式项 `+0C/+10/+14/+18/+1C/+20`。Getter 分别为 VMT
`+1A0/+208/+210/+BC/+C4/+1B8`，与 Mes 的 `12F7D4/12F818/12F868/12FA3C` 交叉。
它**不是复制整套组件属性或截一张历史位图**；字体名、颜色、父级和事件表没有在这个函数中复制。
传入找不到的组件时，`10EE94` 把上述六项清零，退回未注册的几何状态。

历史记录至少保留：富文本/可重建文本、脚本/命令身份、页索引、时间戳、按命名格式组织的排版状态。
真实原生 slot 已有结构证据：`HistoryEntry = Text + CommandIndex + PageIndex + Timestamp`，另有命名组与格式数据，
见 COMP-SAVE-01 和 `Formats/SaveDat/SaveSceneCodec.cs:215–234`。不应只保存 `VisibleText` 字符串，
否则名字、链接、图片、字体修饰和重新排版都丢失。

`CallHist` 的 `11035C` 设置消息模式 2、播放页 `-1`，调用历史提取/排版后直接展示；
普通 `12FF88` 只有页号非负才推进文本。因此 **CallHist 不重放普通 ONNOTIFY、声音或 CG 事件** 的路径有直接静态支持。
这不代表普通场景回想或 GameLoad 都禁止事件，沿用 COMP-0006 的限制。

仍未决：负 index、超长 count、count 省略值、容量缩小时按页淘汰的精确边界、当前未播完页何时进入可查询历史、
ClrHist 是否保留注册格式、注册同名格式时已有历史是否重排。不要把这些边界偷偷归成确认行为。

### P4-H03：HistChar 与表达式值（确认）

- `<HISTCHAR VALUE="表达式">` 只在历史展示，正文不占字形/可见字符位置；用于名字图片的文字替代。
- 样例 6,500 个 HistChar 经 DBDirectGetStr 查询名字表。**字面的 `\n` 在 TSV 导入边界已变 CRLF**，
  HistChar 不再反转义；出处与链路见 COMP-Q6-02。
- `<VAR>`/HistChar 保存源码表达式，原生展开复用 `15AB8C`。官方 `text.html:2052–2065` 特别警告：
  显示后改变变量、导致字符数变化，会使历史整形出错。因此不能宣称原版历史无条件冻结所有变量的最终文本。
- 翻译后的历史必须用翻译后的 glyph/布局；脚本命令和原文页锚身份仍单独保留，不能根据译文行数生成新的存档身份。

### P4-H04：样例历史 UI 的实际路径（确认）

主要入口是 `ノベルシステム/メッセージボックス/プレビューメニュー処理.lsb`，不只是旧的 `履歴呼出.lsb`：

1. 源行 223–227：设 `テキスト停止=true`，隐藏正文框、等待光标、选项；复制正文几何/字体建立 `履歴用メッセージボックス`。
2. 行 228：`履歴インデックス=max(GetHistoryCount(メッセージボックス名)-history.Height,0)`，打开时对齐底部。
3. 行 177：历史 Slider 的 MAX=`1+max(totalHeight-boxHeight,0)`；多出来的 1 是返回正文用的哨兵，不能擅自删去。
4. 行 195–219：上一/下一步为 `FontHeight+LineSpace` 像素；CallHist 的 Count=`history.Height`，FormatName=`メッセージボックス名`。
   拖动事件读取 ParamStr[0]，用 Min 限制最后一个可显示 Y；超过末端的条件可退出历史。
5. 行 229 的 Timer 监视右键；行 232–238 删除历史框/监视 Timer，恢复正文、等待光标与选项，清 `テキスト停止`。

`履歴呼出.lsb`/`履歴アイドル時.lsb` 另外保留默认历史组的旧入口：隐藏正文、建历史 Mes、CallHist，
右键销毁历史 Mes，并将旧消息滚动条 Value 恢复到 `@HistoryCount`。两套入口都应能工作。

**实现要点**：Core 的 HistoryManager 管命名格式、原生身份/记录、计数和范围；Media 提供同正文一致的排版与像素裁切。
先补 `SetHistoryMaxCount(name,max)` 的参数含义：基线 `LmVm.Functions.cs` 只取 I(0) 会把格式名转成 0，
即使函数入口“已实现”，仍会清掉历史容量。Core 不应自己生成固定的“历史菜单”。

## 2. 文本播放剩余细节

### P4-T01：装满、分页和 TextIns 的等待（确认）

`text.html:1706`：文本完成或消息框装满均产生 ONPLAYEND。`PR_COUNT=45` 是**排版后的页数**，
`PR_INDEX=44` 为当前页；自动装满不能等到字符已经画到框外才事后截掉。
每页需要保留 glyph/source 范围，历史、已读和恢复均不能只用纯字符串下标。

`text.html:1796`：TextIns.Wait=true 等到消息框文本**被清空**，不是“最后一个字出现即返回”。
页满后应等待游戏脚本增加 INDEX 或 TextClr；不要在引擎里自动点击/自动翻下一页。
样例 `終了.lsb:14–18` 和 `アイドル時.lsb:101–104` 正是在比较 INDEX 与 COUNT 后递增，或最后 TextClr。
`NOREPAGE`/`MESEND`/`PAUSE` 仍由小说系统脚本处理，沿用 Q1 事件批次约定。

未决：超大单 glyph、Ruby/行内图超出整页、行距/空末行如何决定临界页高；这些必须与真实布局一同核实。
最小实现验证应使用一个会因改字号/译文变长而产生额外页的文本，而非只覆盖显式 Page glyph。

### P4-T02：字速不只有一个 delay（确认对外规则）

| 参数 | 含义 |
| --- | --- |
| `PR_DELAY=26` | 一个字显现所用 ms；与 glyph 的等待/渐显调度共同生效 |
| glyph `<WAIT VALUE=n>` | 一字符显示时间 ms；**负数表示忽略文本等待率** |
| `PR_TEXTDELAY=82` | 等待率 256 等速、0 不等待；**-1 连负 WAIT 也不等待** |
| `PR_TEXTPAUSED=81` | 只停正文更新；不是暂停整个控件/idle/输入 |

出处：`text.html:1373/1454–1472/1997–2006`。正值等待率与 glyph 延时的具体整数乘除/渐显曲线未完整恢复，
可先采用 `abs(glyphDelay)*rate/256` 的独立策略，但 rate=0 与 -1 的区别必须保留。

样例 `再生開始.lsb:7–11` 已读快进用 TextDelay=-1、Delay=0；正常恢复 StatusTextSpeed、Delay=0。
较新官方同脚本恢复 `TEXTDELAY` 变量，说明不能把较新模板默认值强加给样例。

### P4-T03：快进、自动播放和等待光标均由脚本控制（确认）

- `再生開始.lsb:1–8` 用 ONPLAYSTART 参数决定 `既読`，再结合 StatusSkipRead、回想编号、
  用户开关和“已使用/已取消”状态设置 `既読メッセージスキップ`。引擎只提供正确已读参数。
- `アイドル時.lsb` 读取 CTRL 电平、Enter/Space/Escape/滚轮和鼠标边沿；运行中的点击先把字速设 0，
  页末/PAUSE 的点击才递增页或清 TEXTPAUSED。输入不能同时在 Player 里再强制推进一次。
- `PAUSE` 分支在已读快进、正文空或 CTRL 已按下时直接跳过；否则建 `メッセージカーソル` 图像，
  Tag=`一時停止`，再设 TEXTPAUSED=true。
- `終了.lsb:19–30` 建页末光标；X=`box.Left+CARETX`，Y 还按 CARETHEIGHT 与光标图高居中。
  光标是普通可循环 GAL、非鼠标光标资源，源可由游戏配置；不要另外画引擎固定小三角。
- 自动播放在 PAUSE/页末建 `自動送りタイマー`，周期=`StatusAutoTextWait + max(未循环语音剩余长度)`；
  Timer 的脚本只设 `自動送りフラグ=true`，下一轮 idle 决定推进。输入可取消自动播放并删除 Timer。
   声音 COUNT/INDEX 均为**毫秒，已实现**（COMP-INT-01）；可直接与 Timer 毫秒相加。

出处：官方 XML `■既読スキップ.lsc`、`■自動送り.lsc`、`再生開始.lsc`、`アイドル時.lsc`；
样例同名 LSB、`イベント.lsb:0–19`、`終了.lsb:19–43`。确认这些脚本行为，不外推为所有游戏的硬编码键位。

### P4-T04：已读身份与提交时点（确认所跟踪的完成路径）

已读持久化记录按 **script + command index + page index**；Status 的当前候选还保存 messageBox 名。
数据布局沿用 COMP-SAVE-02 / `savedat.md:94–100`，不随 GameLoad 回滚。

新增静态链：

1. `13033C..130362 → 135AD0` 设置当前候选：脚本、命令、页、消息框名。
2. `12FF88` 调 `1559DC` 得到“本页播放结束”布尔；`130103..13011C → 135B10` 在该布尔为真时提交已读。
3. `135B10` 核对消息框名、查重，再 `1358A4` 加记录；随后清当前脚本候选。
4. **提交在本页 ONPLAYEND 入队之前**（后者 `130135..130156`）；不是加载 TextIns 就标记全部页已读。

未决：中途 TextClr/跳页/删除、多个并行 Mes 的候选切换、插入“说明文”非历史文本时的跳过标记、
存档恢复到半页的首次 ONPLAYSTART。需要这些边界时沿原生路径继续验证，不能把“首次看见一个字”当作已读完成。

## 3. PropMotion（26 条创建）

### P4-P01：对象、参数、取消与等待（确认）

参数顺序来自格式表及 `193E20`：
`Name:S, ObjName:S, ObjProp:I, Value:F, Time:I(ms), MoveType:I, Paused:B(v108+)`。
它创建独立 **LT_PROPMOTION=26** 非可视对象；目标值按实数处理，再经过目标属性 setter 转换。
Time 是 ms，不能套用 Cinema 的 60 Hz 帧。

- 目标数值到达后自动删除 motion；目标被销毁也自动删除；完成后目标保留终值。
- 手册没有 Motion 专用完成事件，样例用 `Wait(Exists(motionName),0,false)` 等待。
  `イベント.lsb:915–919` 的 MOTION/WAIT 还在等待前后暂停/恢复发送者 TEXTPAUSED。
- 目标解析和初值捕获发生在**首次未暂停 Update**，不是 `PropMotion` 指令求值时。
  `144115..144147` 查目标，再 `144094` 读初值；后续保存目标身份并检查仍存在。
- `Paused` 控制 motion 自身；基类 `PR_PAUSED` 槽被本类 `14408C/144090` 覆盖，Playing 返回其反值（`1443F0`）。
  别把目标控件的 ANIPAUSED 当作运动开关。

出处：`object.html:72–133`、样例编译指令、`193E20/144094/1440F8/1443F0`。

### P4-P02：插值公式与更新顺序（确认目标指令；集成精确帧相位较可信）

设起值 a、终值 b、duration=n（原生 i32 ms）、累计时间 t（`motion+34`），每次未暂停更新：

1. **先判断 t==0，直接用 a**。
2. 否则若 `t>=n-1`，写 b，返回完成（由集合删除）。
3. 中间：
   - MT_NORMAL=0（其他非1/2也走此支）：`a + t*(b-a)/n`。
   - MT_INC=1：`b - sin((n-t-1)*π/(2*n))*(b-a)`。
   - MT_DEC=2：`a + sin(t*π/(2*n))*(b-a)`。
4. 写目标属性，**然后** `t += 本次更新 deltaMs`，不是先累加。

证据：`144169..14427C`；`14428C` 的 80 位常量字节 `35 C2 68 21 A2 DA 0F C9 FF 3F` 为 π/2；
`12AC4` 是 fsin；普通支所有运算保留 Extended，整数取整由目标 setter 决定。
不要将它与 Cinema 的整数 lerp（n-1 分母）合并，也不要用任意 cubic ease 代替原生 sine。
Time=0/1 的首轮 t=0 仍写起值；有正 delta 的后续轮才进入终值分支。若无头宿主一直传 delta=0，自然不会完成。

**实现建议**：Core 独立 MotionState，持有 name、目标身份、属性、a/b、n、t、type、paused。
以同一虚拟 delta 驱动；在对象更新后收集待删除项；存档接现有 native PropMotion 字段。
未决：同名重建/不同名同时写同一属性的冲突顺序、负 duration、整数目标的边界取整、目标在 Cabinet 时非可视 motion 的暂停归属。

### 样例优先用途（确认静态用法）

- 20 条为 CG/场景回想缩略图动画：zoom 256↔288、zoom→1→256，200/400 ms，INC/DEC；另有页标题 alpha 0↔255。
- 4 条为震屏脚本：`PR_PLUSX=159/PR_PLUSY=160`，周期一半 ms，动态 type。
- 2 条为通用事件：音量线性渐变和 MOTION 任意属性。
- 四个匿名 alpha motion 必须运行；不能因 Name 为空报告未实现后跳过。

建议验证：0、1、200ms；每帧16ms和不规则delta；运动中暂停/取消/删目标；wait结束；Save→Load；
属性选 LEFT、FLOATZOOM、ALPHA、VOLUME 各一例。真实原版逐帧对照由协调者决定。
