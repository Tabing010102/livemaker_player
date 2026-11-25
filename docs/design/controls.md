# 控件状态与输入（P4-UI）

语义依据为 [COMP-UI 系列](../compatibility.md#comp-ui-01) 和
[设备回传](../compatibility.md#comp-step4-input)。
Core 的实现集中在 `Vm/Controls/`，Player 的控件绘制在 `ScenePresenter.Controls.cs`。

## 给历史界面与其它模块的接口

- `SceneObject.MenuItems` 保留文件/脚本文本的原始顺序，包含空项、隐藏项和禁用项。
  `OriginalIndex` 是加载时的零基索引；隐藏或禁用不删除、不重排。
- `ActivateMenuItem(name, originalIndex)` 接受原始索引，拒绝隐藏/禁用项。
  旧 `SelectMenu(name, availableOrdinal)` 仅保留给 trace 自动选择。
- `Control.ActiveIndex` 是当前鼠标/键盘活动项；`MenuItem.Selected` 是 PrevMenu 开关状态；
  `MenuItem.Checked` 是普通 Menu 的勾选。三者互相独立。
  PrevMenu 正组互斥、组0普通确认。Player 的负组作独立 toggle；手册举单项 −1，多项共一负组的原作顺序待实测。
- `SetProperty(name, PR_VALUE, value)` 只改值和呈现状态，**不派发 ONNOTIFY**。
  `ChangeControlValue(owner, value)` 是用户改值入口：夹到闭区间，只有实际变化才派发
  `ONNOTIFY([变化后的十进制整数])`。历史回调可据此调用 CallHist，再程序设置 VALUE，避免反馈递归。
- 拖动通过 `PressControl(..., Thumb)` / `ReleaseControl` 派发 ONHOLD/ONRELEASE。
  `Control.Held` 表示捕获中，鼠标离开控件后仍继续拖动。
- 控件对象身份和值在 Cabinet 移动时保留；捕获和焦点只对当前有效输入树成立。
  磁盘存档适配器需恢复持久属性和各项 selected/checked，而不是重跑控件创建脚本。
  `SavedControl` 在播放器补充条目中保存活动项、clicked、开合阶段、动画进度、Edit 选择区/滚动位置及
  Gauge 当前条/尾条；原生 FocusedComponent 保存单焦点。读档清除设备捕获、按键和未提交组字，
  其余状态按剩余时间恢复；旧的版本 1 补充条目缺少这些可选字段时采用初始状态。
- 历史界面直接执行游戏的 `FormatHist/CallHist` 脚本。
  样例的 LOG 与 mes-control 的 SYSTEM →「シナリオ回想」均把默认格式的像素总高度减去视口高度作为 MAX，
  初始 VALUE 指向最新内容。ONNOTIFY 的首参数原样交给 `CallHist(Index,Count)`；方向键走同一通知链，
  滚轮则由历史条的 ONIDLE 修改 VALUE 并显式 CallHist。
- `DisplayOnly` 历史文本不接正文推进。返回检验对话的源位置、页、glyph、可见文本、已读数和历史数，
  与 P4-TEXT 的脚本拥有输入规则共同保证打开工具栏/历史不会多推进正文。
- mes-control 的滚轮同时产生虚拟键边沿；其 ONKEYDOWN 中的 Exit 返回后，必须在本轮继续派发历史 ONIDLE，
  才能读到同一份 `@WheelDown/Up`。显式 Exit 与脚本末尾返回共用派发许可规则，队列处理完再恢复根 Wait。

## 状态与呈现

- Button 区分普通、hover、pressed、clicked；组内 selected 采用 pressed 外观。
  ONNOTIFY 在确认时，ONPLAYEND 在 clicked 图播放结束时；无 clicked 图时下一轮完成。
- Menu 的 ROWCOUNT/TOPINDEX 形成可见行窗口，键盘导航使活动项进入窗口。
  九宫格的边和中心平铺；CHECKSOURCE 预留勾图宽度；SCROLLSOURCE 绘制滚动按钮、轨道、滑块。
- Menu 的 WIDTH/HEIGHT/ORIGWIDTH/ORIGHEIGHT 根据当前字体、内容、余白和行窗口计算。
  样例 `選択メニュー/オープン前.lsb` 用 WIDTH 和 ORIGHEIGHT 居中，须在绘制前可查。省略宽度时原版随长标签扩展，Player 的固定宽度/滚动条差异见 COMP-MENU-AUTO-01。
- **数字控件的状态图是同一张图的横向等分条，不是 GAL 的时间帧**：
  SOURCE=2 格、THUMBSOURCE=3 格、BUTTONSOURCE=6 格；Menu scroll=7 格、check=2 格。
  `GameMediaCache.StripImage` 以原图对象身份缓存切片，mem/save 替换不会沿用旧切片。
- Slider 和 Scrollbar 的垂直方向相反：Slider 向上增，Scrollbar 向下增；REVERSE 再反转。
  拖动使用扣除滑块长度后的行程。Slider 点轨道定位；Scrollbar 点轨道走 LARGECHANGE。
- BARSIZE 是轨道轴向长度，端按钮另计；样例历史脚本显式以框高减去两端按钮高赋值。
  Gauge 分目标值、当前条、损失尾条；DELAY 是全区间移动时间，DURATION 是尾条等待毫秒数。
- Tile 的宽高是填充范围，不随加载源改变；distance 是步距而非额外空隙，scroll 正值向左/上。

<a id="prevmenu-images"></a>
### PrevMenu 状态图与命中

`ControlVisual.ItemImage` 取决于**最近一次赋源操作**。下表箭头表示取第一个非空源；最终的源允许为空，表示清图。Down 表示已选中，不是鼠标按住。依据：手册 `selimg.html`「有効条件」、[样例 EXE 地标](../research/ida/scene.md)与 [COMP-PREV-IMAGE](../compatibility.md#comp-prev-image)。

| 操作 | 选图规则 |
|---|---|
| 创建、改变 Enabled、重新显示 | 创建先赋 Path；启用直接赋 Path，禁用直接赋 Dis；隐藏清源并关闭子图 Visible。同值不重赋，非零组初始化还执行组操作。 |
| 未选中，进入 / 离开 | 启用：In / Out → Path；禁用：DisIn / DisOut → Dis。进入图及基础图循环，显式离开图只播一次。 |
| 已选中，进入 / 离开 | DownIn / DownOut → Down → **仅禁用时** DisIn / DisOut → Path。此分支不试 Dis 或普通 In/Out。 |
| SetSelected、非零组点击 | 组值变化取「ON 且有 Down → 禁用且有 Dis → Path」。不用 Settle；已选正组项再点不开始确认。 |
| 组 0 确认 | 有 Settle 先清再装、播一次；空 Settle **保持源和时钟**。前景 SettlePrev 是独立子图，分别等非空动作完成；都空则不等。 |
| 非循环离开/确认图结束 | 隐藏清源，禁用直接 Dis；启用取「ON 且活动的 DownIn → ON 的 Down → 活动的 In → Path」。 |

空源是 0×0，无鼠标区；有图的禁用项可拦下层并发 MAPIN，但不能确认。同一菜单按文件序取第一个通过几何/遮罩的项；箭头只看子图 Visible，空图禁用项也可由键盘进入。LMT 用 `SceneCinema` 及逆仿射命中，GAL 用帧时钟。逻辑 GetVisible、GetEnabled 与子图可见/有图独立。

`#1+菜单创建名+#1+十进制空闲号` 投影到实例和原始索引，供 Exists/InPrimary/InCabinet、SOURCE/本地几何/子图 VISIBLE 使用；同前缀可属于不同菜单，名字直到换源或销毁才释放。Player 补充存名字、赋源阶段、动画与子图可见覆盖，不另插一份可绘制/可存档的对象。样例 `000000FD` 用子图 LEFT+ORIGWIDTH/2、TOP+ORIGHEIGHT 放主人公；`00000B17` 禁用 03/12/13/14，`00000F69` 初开仅地点 00 启用，不能让同图的 13 抢命中。[地图指针场景](../../build/scenarios/sample-prevmenu-maps.json)要求从神殿出门、命中世界 00 后返回门口；[光标与同负组实验](../verification/README.md#prevmenu-probe)另验。

## 输入与编辑

- 每轮输入以脚本虚拟键码保存电平、按下边沿和 repeat；读取不消费。
  repeat 使用虚拟时钟（当前策略：首次 400ms，随后 50ms，可配置）。滚轮映射到 256/257。
- `FocusControl` / `@ActiveCompo` 管理单焦点；HANDLEKEY 决定接收资格。
  ONKEYDOWN/UP/REPEAT 每轮传入全部键号，按键号排序。Tab 是播放器提供的焦点导航策略。
- Menu 上下/翻页不循环，Enter/Space 用 click；PrevMenu 按文件顺序循环，含禁用但子图可见的空图项，
  确认仍检查 active 和 enabled，Enter/Space 用 repeat；Button 也用 repeat。鼠标先定最前面的控件，在同一 PrevMenu 内取文件序第一个通过几何/遮罩的项。
- 命中与画图共用父子排序及祖先几何。图像 mask 默认 alpha≥128，处理缩放、翻转、旋转。
  祖先 invisible/paused/Cabinet 排除输入；alpha=0 不自动取消矩形命中。
  同优先级按CP932名称字节序排序，鼠标命中反向遍历同一绘制表；证据见COMP-KIT5-01。
  旋转最近邻 mask 和拖出释放取消确认是实现策略。
- 左/右键分别捕获按下对象，释放交还原对象；Button 在原项内释放确认；Menu 与 PrevMenu 的事件时序分开。
  对象删除、移至非表面、隐藏或暂停时取消捕获。Escape 交给游戏脚本，不再全局关闭游戏窗口。
- CAPTURELINK 消息组件只对链接文字建有效命中，避免高优先级文本空白盖住下方工具栏。
  工具栏选择脚本会立即清除消息 ONIDLE；派发器丢弃已失效的待发 idle，防止同一点击又推进正文。
- Edit 保留提交值、光标和选择区，按 Unicode 字素边界移动/删除，过滤单行输入中的控制字符。
  组字只存于 `Control.Edit.Composition`，不写 PR_TEXT；ONNOTIFY 仍是 `(键号, 当前文本)`。
  支持 Shift 选择、Home/End、Backspace/Delete、Ctrl+A/C/X/V；READONLY 允许选择/复制。
- Win32 桥接沿用完整 Unicode 提交队列，并将 caret 位置交给 IMM。IME 模式映射在 Player 隔离；
  开/关和转换请求受现代系统 IME 策略控制，不声称所有输入法都接受转换模式切换。

**父几何与显式 clip**：普通祖先几何同时限输入和绘制；显式 PR_CLIP* 正宽高只再裁绘制，不裁命中。按逆序先查孩子，不用父的透明像素遮掉孩子。PrevMenu 鼠标的再次按下结束旧动画，匹配释放确认；按下要消费 `@LClick`。依据 COMP-STEP4B / STEP4-INPUT。Button 默认不抢 Memo 的键盘焦点；Edit/Memo getter 恒真与已保存 `+A1h` 分开。

样例 LOAD 通过 `SetArray(@Result,50)` 返回整张标题数组（含维度；见 COMP-UI-04）。工具栏就绪看稳定等待帧，页完成回调里临时禁用与未读 SKIP 的持续禁用分开判（COMP-REL-02）。

## 自动化

`GameOptions.FrameDriver` 在隐藏窗口中提供 `GameFrame`（VM、命中列表、SceneInput、虚拟时间），
驱动与真实鼠标相同的输入路径；可请求命名截图和结束。启用脚本驱动时不混入桌面鼠标位置。
窗口仍受 Frames/ExitMs 上限约束。测试证据目录可由 `LM_EVIDENCE_DIR` 指定。

<a id="rj-menu-probe"></a>
### RJ01017228：开菜单与输入的实机对照

Player 隐藏窗口复现：标题 LOAD 从根脚本打开时可以在同轮居中；正文右侧 SAVE / LOAD 从事件回调打开，旧版有两轮 `(0,0)`，1280×720 新版首个实际列表均在 `(367,162)`。从标题选「はじめから」→ EASY →「ゲームを始める」→ 简版前情，和直接读界面槽 20（脚本 19），双右键都应回到同一消息及工具栏。系统菜单自身与全屏背景用 `ONRBTNDOWN` 关闭，`RCLICKSCRAP=FALSE`；蓝绿列表才依赖全表取消。

交统一实机包的最小实验（新版原版运行时）：

1. 使用隔离游戏/存档副本，保留 `font0.lft`。在同一正文等待页分别打开存、读档，录下切换前后数帧，核第一帧是否已定位、受影响槽的 `/` 与 `New`；在行内、边框、空白各按住右键，再释放。记录关闭是在按下还是抬起、是否只退出一级、底层页是否推进。
2. 从上述新开场页和槽 20 各右键开系统菜单，再在菜单项/空白各右键关闭，比较前后正文、人物、五按钮。菜单开启时游戏有意临时拿走消息框以截图；核对点是**关闭并完成转场后**。
3. 每次重新载入同一槽，在 500ms 淡变开始、中段、结束及稳定一秒后分别点五项；留存按下/释放时间、活动项、ONSELECT/ONPLAYEND 参数、是否仍可再点。在开关类项目上还要区分「点击遗漏」「回调到达后被原脚本清回」和「始终没命中」。Player 早按自动/跳过会发回调、但原有保存回调尾部仍会清这两个标志；稳定后再点才保留。新版原版的精确窗口需回传。

## 属性与事件速查（运行时零基 ID）

类型：I=整数、F=实数、B=布尔、S=字符串。位置、宽高、边距、裁剪的单位均为游戏**逻辑像素**。
“缺省未核”不表示应填零；应沿用类默认并用显式参数覆盖。原版省略值的逐类清单还未全部恢复。

| 属性 / ID | 类型、语义、可用缺省 | 出处 / 等级 |
| --- | --- | --- |
| NAME 0 / PARENT 1 / SOURCE 2 | S；父空串为表，BACKSURFACE 为裏，其他为组件名；源按种类解释 | 手册各创建表；确认 |
| LEFT 3 / TOP 4 | I；相对父级，不是绝对屏幕坐标 | 同上；确认 |
| WIDTH 5 / HEIGHT 6 | I；图像通常随源取得，Box/Mes/Edit/Tile 是独立范围；不可把 Tile 宽高覆盖为单张纹理尺寸 | graphic#tile、text#mes、interface#edit；确认 |
| OFFSETX 13 / OFFSETY 14 | I；锚点，图像该点对齐 LEFT/TOP；不是额外父级位移 | graphic#img；确认 |
| PRIORITY 12 | I；**同父节点**中较大者靠前；同值按 COMP-KIT5-01 的字节键 | graphic.html:654、interface.html:969；确认 |
| CLIPLEFT 116 / CLIPTOP 117 / CLIPWIDTH 118 / CLIPHEIGHT 119 | I；矩形裁剪连同孩子；宽或高为 0 表示不裁剪 | graphic.html:684、interface.html:999；确认 |
| ALPHA 11 | I；0–254 普通透明、255 不透明、256–511 加算。图像基类构造默认 255 | COMP-MEDIA-03、`122464`；确认 |
| BRIGHTNESS 42 | I；本目标原生图像默认 255，setter 夹 0–255；与手册的 -255…255 有差异 | COMP-CM-04；确认本目标差异 |
| ZOOMX 7 / ZOOMY 132 | I；**256=1 倍**，128=半，512=双倍 | 手册；样例缩略图 256→288→256；确认 |
| FLOATZOOMX 168 / FLOATZOOMY 169 | F；1=1 倍；与整数 zoom 互相更新，不能存成两个无关值 | 手册；`122464` 写 Extended 1；确认 |
| ANGLE 31 / FLOATANGLE 167 | I/F；整数 256 一周，实数 2π 一周；与 Cinema 内部“度”不同 | 手册；确认 |
| POSZOOMED 100 | B；为真时坐标也乘 zoom；FLIPH 111 / FLIPV 112 为横/纵翻转 | graphic#img；确认 |
| VISIBLE 47 / PAUSED 27 / ANIPAUSED 134 | B；可见 / 停止整个动作与交互 / 仅停止动画 | 各组件手册；确认 |
| IGNOREMOUSE 80 | I 枚举，不能按手册“フラグ”误作 bool；IM_NONE、IM_ALL、IM_CLICK、IM_LCLICK、IM_RCLICK | interface.html:521–560；确认；数字见 COMP-INT-03 |
| HANDLEKEY 147 | B；接受键盘输入及其事件；与 @ActiveCompo 共同决定接收者 | interface.html:562、calc @ActiveCompo；确认 |
| CAPTUREMASK 88 / CAPMASKLEVEL 170 | B/I；图像 alpha 达阈值才命中；阈值 1–255，**默认 128** | interface.html:1224–1242、graphic.html:869；确认 |
| CURSOR 99 / TAG 151 | S；局部鼠标光标 / 用户自由字符串 | 手册；确认 |
| COUNT 45 / INDEX 44 / PLAYING 138 / COMPOTYPE 140 | I/I/B/I；Count、Playing、种类通常只读；Index 的单位随对象而变 | 各手册；确认 |

### 通用事件属性

所有事件值为 S（脚本引用，可带标签），未设置时不派发；sender 为该组件。

| ID | 属性 | 触发/参数 |
| --- | --- | --- |
| 34 / 103 / 35 | ONMOUSEMOVE / ONMOUSEIN / ONMOUSEOUT | 鼠标在区域内移动 / 进入 / 离开 |
| 36 / 37 | ONLBTNDOWN / ONLBTNUP | 区域内按下；在这次 down 后释放；手册没有要求 release 仍在区域内 |
| 38 / 39 | ONRBTNDOWN / ONRBTNUP | 同上，右键 |
| 40 / 41 | ONWHEELDOWN / ONWHEELUP | 滚轮下 / 上 |
| 144 / 145 / 146 | ONKEYDOWN / ONKEYUP / ONKEYREPEAT | 按下 / 释放 / 按住重复；参数是本次涉及的全部键号，不能只发最后一个 |
| 148 / 149 | ONFOCUSIN / ONFOCUSOUT | 获得 / 失去活动组件焦点 |
| 113 | ONIDLE | 每显示周期；Cabinet 内无此事件 |
| 43 | ONPLAYEND | 各类型有不同完成条件；不能统一定义成“任何动画停止” |

**出处 / 等级**：`interface.html:634–764`、`graphic.html:376–506`、`object#cabinetsave`；确认。

Menu 的 appearance/close 事件是 74/75、76/77；ObjDel 不产生 closing/closed。自动选择写 @SelStr/@SelIndex，右取消 index=−1。无初选，↑或上一页到末，↓或下一页到首；翻页按 ROWCOUNT。依据 `interface.html#menu`、`13EB34/13DB08`。

| 属性 / ID | 类型、单位、语义 |
| --- | --- |
| TEXT 50 | S；换行分隔选项；运行时已经是 CRLF 的字符串，不再全局反转义 |
| ROWCOUNT 49 / TOPINDEX 97 | I；一次可见行数 / 从第几行开始（零基） |
| MARGINX 51 / MARGINY 52 / LINESPACE 18 | I；文字与边框的水平/竖直余白，行间距 |
| HALIGN 53 | I；左/中/右；不能用 INDEX 当选中项，INDEX 不在 Menu 手册的可写表中 |
| COLOR 8 / BORDERWIDTH 9 / BORDERCOLOR 10 | I；底色、框宽、框色；COLOR_NULL=-1 不涂，框宽 0 无框 |
| FONTNAME 15 / FONTHEIGHT 16 / FONTSTYLE 17 / FONTCOLOR 19 | S/I/I/I；字体、像素高度、样式位、颜色 |
| FONTBORDER 142 / FONTBORDERCOLOR 21 / FONTSHADOW 143 / FONTSHADOWCOLOR 141 | I；描边宽/色、右下阴影偏移/色 |
| FONTHOVERCOLOR 22 / FONTHOVERSTYLE 23 / HOVERCOLOR 24 | I；悬停前景、字形样式、背景 |
| FONTHOVERBORDER 153 / FONTHOVERBORDERCOLOR 154 / FONTHOVERSHADOW 155 / FONTHOVERSHADOWCOLOR 156 | I；悬停描边/阴影；手册相应四行误重复了非 hover 名，样例 mask 与赋值有独立字段 |
| BORDERSOURCE{TL,TC,TR,CL,CC,CR,BL,BC,BR} 54–62 | S；九宫格；边与中心不足时**平铺**，不是拉伸 |
| BORDERHALIGN{T,C,B} 63–65 / BORDERVALIGN{L,C,R} 66–68 | I；三行/三列边框对齐 |
| SCROLLSOURCE 69 | S；横向格依次为上按钮、上按下、下按钮、下按下、背景、背景按下、滑块，共 7 类 |
| CHECKSOURCE 70 | S；普通/悬停勾选图；只要提供源就预留该图宽，即使当前无勾 |
| DELAY 26 | I，ms；菜单出现所用时间，不能当作每项文字速度 |
| AUTOSCRAP 71 / RCLICKSCRAP 73 | B；选中后自动关闭销毁 / 右键关闭销毁 |

其它字段：Button HOVER/PRESSED/CLICKEDSOURCE=83/84/133，非零组 AUTOSCRAP 无效。PrevMenu 的空源与分组图见上方状态表。Slider/Scrollbar THUMB/BUTTON=121/122、MIN/MAX/VALUE=123–125、ORIENTATION=126 (0横/1竖)、SMALL/LARGECHANGE=127/128、BARSIZE/REVERSE=157/137；ONHOLD/RELEASE=135/136。Gauge DELAY=26、DURATION=120 **是属性号，值以毫秒计**。Tile SCROLLX/Y=109/110 正值向左/上，DISTANCEX/Y=114/115 为步距。Img 末帧 DELAY 表达式每轮重求；Text CARETX/Y/HEIGHT=78/79/161。来源：官方 interface/graphic/text 各创建表与样例键表；极值、悬停余白、零/负步距未全验。

P4-I01、P4-I02（手册 `const.html`、`calc.html`、`interface.html` 与样例 `170E94/170EA4/16E194`）：脚本用 Windows Vkm，方向37–40，F1–12 为112–123，滚轮下/上分别256/257。按下/电平/repeat 快照与用户提交文本分开；多个脚本读同轮键态不相互消费。精确原版 repeat 间隔与同帧多键次序未证。

[原始证据与阶段记录](../archive/docs/design/controls.md)。
