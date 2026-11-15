# Phase 4：组件、属性与输入契约

日期：2026-11-14；适用对象为样例 LV3 运行时与 LSB v117。实现状态以合入的 `main@02997bb`（含 P2-INT）为准。
总索引见 [phase4-semantics.md](../phase4-semantics.md)。手册位置为同名 CP932 HTML 的去标签文本行号。

## 1. 读表约定与最先修正的边界

- 下文 `PR_` 后的数字全部是 **Calc/GetProp/SetProp 的零基运行时 ID**。
  `Formats/Lsb/PropertyType` 的值要再加一；创建指令用文件头的属性 mask，不是固定位置参数。
  数字映射沿用 COMP-VM-03；不能把 VMT 槽偏移、对象字段偏移或事件种类号当作属性 ID。
- 创建参数为空表达式表示**不设置该属性**。零、FALSE、空字符串和“未给参数”必须分开。
  `Name` 也可能为空：原生基类有自动生成名字的路径 `16A100 → 170270`，匿名 PropMotion 在样例出现四次。
- **没有 `PR_ONCLICK` / `PR_ONCHANGE`**。Button 点击、Slider/Scrollbar 用户改值都用 `PR_ONNOTIFY=33`；
  Menu/PrevMenu 确认用 `PR_ONSELECT=72`。Edit 的 ONNOTIFY 是按键通知，不能简单改造成文本变更通知。
- `PR_PAUSED` 是整个组件停止，`PR_ANIPAUSED` 只停图像/动作动画，`PR_VISIBLE` 只控制显示。
  不可见组件并不等同于不存在；样例用隐藏 Mes 接收文本事件。Cabinet 才是明确停止整棵树更新的容器。

**出处 / 等级**：编号为 COMP-VM-03（确认）；空表达式由创建命令/原生 `193E20` 等交叉（确认）；
匿名名字的完整生命周期为较可信；事件名称与三种停止开关为 `interface.html`、`graphic.html`、`text.html`（确认）。

## 2. 通用属性速查

类型：I=整数、F=实数、B=布尔、S=字符串。位置、宽高、边距、裁剪的单位均为游戏**逻辑像素**。
“缺省未核”不表示应填零；应沿用类默认并用显式参数覆盖。原版省略值的逐类清单还未全部恢复。

| 属性 / ID | 类型、语义、可用缺省 | 出处 / 等级 |
| --- | --- | --- |
| NAME 0 / PARENT 1 / SOURCE 2 | S；父空串为表，BACKSURFACE 为裏，其他为组件名；源按种类解释 | 手册各创建表；确认 |
| LEFT 3 / TOP 4 | I；相对父级，不是绝对屏幕坐标 | 同上；确认 |
| WIDTH 5 / HEIGHT 6 | I；图像通常随源取得，Box/Mes/Edit/Tile 是独立范围；不可把 Tile 宽高覆盖为单张纹理尺寸 | graphic#tile、text#mes、interface#edit；确认 |
| OFFSETX 13 / OFFSETY 14 | I；锚点，图像该点对齐 LEFT/TOP；不是额外父级位移 | graphic#img；确认 |
| PRIORITY 12 | I；**同父节点**中较大者靠前；同值前后不定 | graphic.html:654、interface.html:969；确认 |
| CLIPLEFT 116 / CLIPTOP 117 / CLIPWIDTH 118 / CLIPHEIGHT 119 | I；矩形裁剪连同孩子；宽或高为 0 表示不裁剪 | graphic.html:684、interface.html:999；确认 |
| ALPHA 11 | I；0–254 普通透明、255 不透明、256–511 加算。图像基类构造默认 255 | COMP-MEDIA-03、`122464`；确认 |
| BRIGHTNESS 42 | I；本目标原生图像默认 255，setter 夹 0–255；与手册的 -255…255 及当前 Player 加性模型有差异 | COMP-CM-04；确认本目标差异 |
| ZOOMX 7 / ZOOMY 132 | I；**256=1 倍**，128=半，512=双倍 | 手册；样例缩略图 256→288→256；确认 |
| FLOATZOOMX 168 / FLOATZOOMY 169 | F；1=1 倍；与整数 zoom 互相更新，不能存成两个无关值 | 手册；`122464` 写 Extended 1；确认 |
| ANGLE 31 / FLOATANGLE 167 | I/F；整数 256 一周，实数 2π 一周；与 Cinema 内部“度”不同 | 手册；确认 |
| POSZOOMED 100 | B；为真时坐标也乘 zoom；FLIPH 111 / FLIPV 112 为横/纵翻转 | graphic#img；确认 |
| VISIBLE 47 / PAUSED 27 / ANIPAUSED 134 | B；可见 / 停止整个动作与交互 / 仅停止动画 | 各组件手册；确认 |
| IGNOREMOUSE 80 | I 枚举，不能按手册“フラグ”误作 bool；IM_NONE、IM_ALL、IM_CLICK、IM_LCLICK、IM_RCLICK | interface.html:521–560；确认；数字见输入文档 |
| HANDLEKEY 147 | B；接受键盘输入及其事件；与 @ActiveCompo 共同决定接收者 | interface.html:562、calc @ActiveCompo；确认 |
| CAPTUREMASK 88 / CAPMASKLEVEL 170 | B/I；图像 alpha 达阈值才命中；阈值 1–255，**默认 128** | interface.html:1224–1242、graphic.html:869；确认 |
| CURSOR 99 / TAG 151 | S；局部鼠标光标 / 用户自由字符串 | 手册；确认 |
| COUNT 45 / INDEX 44 / PLAYING 138 / COMPOTYPE 140 | I/I/B/I；Count、Playing、种类通常只读；Index 的单位随对象而变 | 各手册；确认 |

**已实现**：P2-INT 已修正整数 zoom=256 / 实数 zoom=1，接入父子坐标、裁剪和独立 alpha。
亮度仍有明确冲突：当前 `SceneGraph.cs` 默认为 0，`ScenePresenter` 采用加性亮度；
COMP-CM-04 的本目标原生构造/夹取证据则为 255 中性、0–255。应统一属性读写与呈现换算，
不能只把默认改成 255 再送入现有加性 shader，否则会全白。零尺寸、变换后 mask、Alpha=0 命中仍需独立处理。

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
鼠标捕获、事件同帧顺序、祖先暂停/透明/裁剪对命中的精确传播见 §9 未决项。

## 3. Menu（22 条创建）

### 创建、内容和绘制

在通用几何/颜色/字体属性之外：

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
| SCROLLSOURCE 69 | S；帧依次为上按钮、上按下、下按钮、下按下、背景、背景按下、滑块，共 7 类 |
| CHECKSOURCE 70 | S；普通/悬停勾选图；只要提供源就预留该图宽，即使当前无勾 |
| DELAY 26 | I，ms；菜单出现所用时间，不能当作每项文字速度 |
| AUTOSCRAP 71 / RCLICKSCRAP 73 | B；选中后自动关闭销毁 / 右键关闭销毁 |

### 状态与事件

1. `ONOPENING=74`、`ONOPENED=75` 在打开前后派发；`ONCLOSING=76`、`ONCLOSED=77` 在正常关闭前后派发。
   `MenuClose(Target)` 关闭并删除；`ObjDel` **不发生 closing/closed**。
2. 选择时 `ONSELECT(文字,零基索引)`；自动销毁时写 `@SelStr` 和 `@SelIndex`。右键取消写 `@SelIndex=-1`。
3. `SetCheck(menu,index,bool)` 仅改变勾，不等价于选择；`GetItem` 返回项文本；`IndexOfMenu` 查项的零基位置。
4. 普通菜单项的 hit 区域来自排版/行槽，不能套用整个父组件的透明像素；精确余白是否算入 hit 区域待原生验证。
5. 暂停则不可选；ANIPAUSED 仅停开合等动画；单项 disabled 的实际呈现及越界函数返回值未获完整证据。
6. **键盘静态确认**：`13EB34` 以 KeyClick 的 Enter/Space 确认，Esc 仅在允许取消时关闭；
   `13DB08` 以 KeyRepeat 的 Up/Down/PgUp/PgDn 移动，端点不循环，无初选时 Up/PgUp 到末项、Down/PgDn 到首项。
   翻页步长取行数（VMT `+3F8`），并调整 TopIndex 使当前项可见。此规则不适用于 PrevMenu。

**出处 / 等级**：`interface#menu/#menuclose`，`calc GetItem/GetCheck/SetCheck/IndexOfMenu`：确认。
hover 四字段：样例 `システムメニュー/初期化.lsb:93` + 格式表，较可信。精确选项命中边界：推测。

**实现要点**：保留独立 Opening/Open/Closing 状态、菜单排版及每项勾选状态；不要在 Source 读取器中预先决定所有 UI 大小。
菜单关闭事件要保留 sender 名及参数，即使回调运行时对象已经销毁。完整派发时序仍服从 COMP-VM-04 的边界。
**已实现**：菜单文字/九宫格、矩形命中、悬停和 Enter/Space 确认；仍需按本节补状态、导航、行窗口。
`ScenePresenter.DrawMenuFrame` 当前拉伸九宫格；手册定义的边/中心平铺尚未落实。

## 4. Button（19 条创建）

- 创建使用图像通用变换，加 `TEXT=50`（按钮上的文字）、`HOVERSOURCE=83`、`PRESSEDSOURCE=84`、
  `CLICKEDSOURCE=133`。这些源可以是 GAL 或 LMT；状态切换应重启对应的状态动画。
- 普通图 → 鼠标悬停图 → 按住图 → 点击后图。**Clicked 和 Pressed 不同**。
  点击时 `ONNOTIFY`；点击后图显示完成时 `ONPLAYEND`，不能把这两个事件合并。
- `GROUPINDEX=85` 为 0 是普通按钮；非 0 为组内互斥开关；`SELECTED=87` 表示 ON。
  `ALLOWALLUP=86` 为真时允许整组无 ON；同组设置不一致时**最后一次设置统一整组**。
  `AUTOSCRAP` 对非零组号无效。
- `PAUSED=true` 不可按且动画停止；独立 ANIPAUSED 只停动画。普通 Button 没有手册定义的 disabled 源字段；
  不要把 PrevMenu 的 `DisImagePath` 映射成 Button.PressedSource。
- CAPTUREMASK=false 按图像矩形；true 按 alpha 阈值。只有处在有效输入树中的按钮才参与命中。

**出处 / 等级**：`interface.html:869–1328`；上述对外含义确认。
`12D460` 对 Enter/Space 使用 **KeyRepeat** 调 `12CF10`，随后派通用 key-repeat 事件（静态确认），
不能与 Menu 的 KeyClick 确认统一成同一时序。状态动画重启的精确时刻和取消拖出/拖回需 §9 实验。

## 5. PrevMenuNew（9 条创建，27 个 LPM）

### 宿主与 LPM 项

宿主使用 NAME/PARENT/SOURCE/LEFT/TOP/PRIORITY/OFFSET/CLIP、PAUSED/ANIPAUSED/VISIBLE、
AUTOSCRAP/RCLICKSCRAP/IGNOREMOUSE/HANDLEKEY/CURSOR/TAG；COUNT 是 LPM 项数。
项坐标相对宿主，项尺寸来自**对应图像**；LPM 的 Left/Top 不是 Width/Height。

| LPM 字段 | 运行含义 |
| --- | --- |
| Path | 通常项图 |
| InImagePath / OutImagePath | 进入 / 离开时项图；Out 不是禁用图 |
| SettleImagePath | 确认后的项图 |
| DisImagePath / DisInImagePath / DisOutImagePath | 不可选择、不可选择时进入/离开 |
| DownImagePath / DownInImagePath / DownOutImagePath | 开关 ON 状态及 ON 状态下进入/离开 |
| InPrevPath / OutPrevPath / SettlePrevPath | 相应状态的预览资源 |
| DisInPrevPath / DisOutPrevPath / DownInPrevPath / DownOutPrevPath | 禁用 / ON 状态的预览资源 |
| DownOnPrevPath / DownOffPrevPath，及 Repeat | 开关切到 ON/OFF 的预览，循环标志分别保存 |
| PrevLeft / PrevTop | 预览放置位置，不是项自身位置 |
| CapMask / CapMaskLevel | 项图 alpha 命中开关及阈值 |
| Name / Group / CursorPath | 返回的项名、组号、该项鼠标光标 |

`Path/In/Out/Settle/Dis` 的二进制/XML映射已经在 [LPM 格式](../../formats/lpm.md) 确认。
Down 是开关状态这一解释为较可信；精确缺省回退（空 In 用 Path，空 Out 用何图、何时切回）仍需原生状态机复核。
`BGFile`：P2-INT 当前按编辑参考处理、不加载为运行时背景（**已实现的策略**）。原生 `10E28F..10E2B6`
确实读取并解析该字段后存到列表 `+20`；仅据三个样例工具栏引用越出工程根的旧路径，
还不能证明字段在原生运行期完全不用。应继续追消费点，至少不可把它设为菜单加载成功的必需资源；见资源章节。

### 事件、分组与样例优先级

- `ONSELECT(name,index)` 在确认时；`ONMAPIN/ONMAPOUT=104/105` 参数同样为 name、零基 index。
- 确认图到末帧派发 `ONPLAYEND(name,index)`；AUTOSCRAP=true 时不派发此完成事件。
  样例工具栏把“选择时”和“完成时”绑到不同标签，所以两者都必须保留。
- `SetEnabled/GetEnabled`、`SetVisible/GetVisible`、`SetSelected/GetSelected` 的第二参数可为项名或 index；
  `GetGroupIndex` 返回项的组。`SetCheck` 是普通 Menu 勾选，不要与 PrevMenu.Selected 共用一个布尔量。
- 样例全量 **741 项**：735 项 Group=0、6 项 Group=-1；后者是三套工具栏中的“快进/自动”。
  所有 CapMaskLevel=128；136 项启用 mask，605 项矩形；存在 152 个空 Path 项，仍需保留编号。
  非空状态源：Path 589、InImagePath 189、DisImagePath 21、DownImagePath 6；其余预览/Out/Settle 源均空。
- 因而 Group=-1 必须保留，不能过滤负数、不能重排空项。-1 作为独立 toggle 的解释为较可信；
  普通 Button 的“所有非零组互斥”规则**不能直接推广到这里**。
- LPM 引用图片相对于 LPM 目录，例如 `グラフィック/部品/...lpm` 的 `小ボタンスキップA.gal`。
  预览资源里的脚本字符串/标签类型尚无该样例数据证据，不应假定任何字符串都是可执行 LSC。
- **键盘静态确认**：`139FEC` 按文件顺序构造可见项索引，Left/Up 上一项、Right/Down 下一项，首尾循环；
  无初选时前者到末项、后者到首项。Space/Enter 也用 KeyRepeat，确认前另检查 enabled。
  列表筛选调用项 VMT `+18=16C740`（visible），不筛 enabled；`138CE7` 先写活动 index，再选禁用视觉。
  因此禁用但可见项参与键盘活动项导航、不可确认的解释**较可信**，不是几何最近邻导航。

**出处 / 等级**：`interface.html:4113–4496`、`calc.html:2664–2802`（确认）；31 份 LPM 格式映射为既有确认；
以上样例统计由解析全部 27 个 XML 得出（确认数据）。组 -1、空状态回退、BGFile 运行期用途为较可信/未决。
导航与通知路径本轮为专用 PE 离线 x86 静态复核，原始证据在工作区 `tmp/p4-research/keyboard.asm.txt`。

**实现要点**：Core 保留每项身份、组、enabled/visible/selected 及活动状态；Player 生成项图/预览和 item hit targets。
不要把整个菜单的一张纹理与一个矩形当完整实现。失效项仍可能有 DisIn/DisOut 视觉反馈，但不得确认选项。
**已实现**：相对路径资源、分项矩形命中、悬停和确认。剩余重点是组/开关、不同状态源、mask 与导航；
当前 `ScenePresenter` 把 DownImagePath 用于按住，并以 Checked 选确认图，尚不等价于这里的 Selected/Down/Settle 状态机。

## 6. SliderNew（12）与 ScrollbarNew（1）

两者共享数值与拖动基础，但轨道绘制和轨道点击行为不同。

| 属性 / ID | 类型、语义 |
| --- | --- |
| SOURCE 2 | S；Slider 轨道普通/已填充两帧；Scrollbar 轨道普通/按下两帧 |
| THUMBSOURCE 121 | S；滑块普通、悬停、抓住三帧 |
| BUTTONSOURCE 122 | S；两端共六帧：左/上普通、hover、pressed，右/下普通、hover、pressed；空则无端按钮 |
| MIN 123 / MAX 124 / VALUE 125 | I；闭区间与当前值。单位由脚本定义，可能是音量、像素历史位置或文本等待率 |
| ORIENTATION 126 | I；OT_HORIZONTAL=0，OT_VERTICAL=1（样例/模板交叉） |
| SMALLCHANGE 127 | I；端按钮的步长 |
| LARGECHANGE 128 | I；**Scrollbar** 轨道点击的步长 |
| BARSIZE 157 / REVERSE 137 | I/B；旧手册未说明；样例用于轴向长度与反向，需原生 getter/setter 确认边界 |

- `ONHOLD=135` 抓住滑块，`ONRELEASE=136` 放开；`ONNOTIFY=33` **玩家操作引起的数值变化**，
  `ParamStr[0]` 是变化后的值。脚本 `SetProp(PR_VALUE,...)` 不能无条件再触发 ONNOTIFY，否则历史脚本会反馈递归。
- PAUSED=true 不可操作；CAPTUREMASK/阈值、alpha/clip/父级规则同可视组件。
- 数值映射需考虑滑块长度：可移动距离不是整条轨道长度。零长度区间、min>max、越界设置和取整未有完整证据。
- 键盘：Slider `141C90` / 表 `1C4470={39,37,38,40}` 为水平右增左减、垂直**上增下减**；
  Scrollbar `14274C` / 表 `1C4480={39,37,40,38}` 为水平右增左减、垂直**下增上减**。
  两者用 KeyRepeat、SmallChange，夹到 MIN/MAX，再调 `140D8C`；该入口仅在值变化时 setter 后发 ONNOTIFY。
  已查的键盘方法没有 Home/End/PgUp/PgDn 专用逻辑，不把这些键当作已确认的原生控件功能。

**出处 / 等级**：`interface.html:1427–2506`；图源帧序、用户通知、抓放事件确认。
BARSIZE/REVERSE、精确像素映射为较可信/未决；上述键集合与数值更新分支静态确认。
样例 `プレビューメニュー処理.lsb:177–219` 同时 SetProp(value) 和 CallHist，证明必须防止程序改值反馈。

## 7. GaugeNew（12）与 EditNew（3）

### Gauge

MIN/MAX/VALUE/ORIENTATION 采用相同 ID；SOURCE 两帧为“当前值条”和“减少后的暂留条”。
值减小时，损失区间先保留为第二帧，等待 `DURATION=120` ms 后再减少。
`DELAY=26` ms 是从 MIN 到 MAX 的全量变化所需时间，不是任意一次改值都用这段时间。
`PLAYING` 表示条仍在移动；PAUSED 停更新和点击；Gauge 的通用输入事件不意味着用户能拖着改值。
样例 `000000FD.lsb:21/227` 使用 BARSIZE=180/140、ORIENTATION=0、REVERSE=false，动态 MAX。

**出处 / 等级**：`interface.html:2507–2979`（确认）；BARSIZE/REVERSE 的完整规则待核。
**实现要点**：分别保存目标值、当前显示值、损失尾值及延时；不要只有一条 `value/max` 静态矩形。

### Edit

单行文本编辑组件，参数为通用位置、宽高、锚点、COLOR、FONTNAME/FONTHEIGHT/FONTSTYLE/FONTCOLOR、
PAUSED、VISIBLE、TEXT、READONLY=98、IMEMODE=166、TAG。
READONLY 禁编辑但仍可复制；PAUSED 不可获取输入焦点；换行不应当作 Memo 行处理。

`ONNOTIFY(键号,当前文本)` 是**按键时**通知；用 Vkm 键号。IME 的最终提交与物理按键不是一一对应，
应由宿主提交文本、Core 保留编辑值和选择/光标状态，不能在每个组字阶段把未提交文本写进 PR_TEXT。
IMEMODE 名称按手册保留：IM_DISABLE/CLOSE/OPEN/DONTCARE/SALPHA/ALPHA/HIRA/SKATA/KATA/CHINESE/SHANGUEL/HANGUEL。
其平台原生数值和打开/关闭时机未核实；Unicode 播放器不能复制旧 ACP 输入限制。

**出处 / 等级**：`interface.html:2982–3294`（确认）；IME 适配方式是实现建议。
**未决**：通知相对实际文字编辑的前后顺序、Enter/Escape 默认动作、长度限制及选择范围序列化。

## 8. TileNew（36）及 Box/Img/Mes 缺口

- Tile：SOURCE 为图片/动作，WIDTH/HEIGHT 是填充范围，zoom 只改 tile 大小，不改范围；动画自动循环。
  SCROLLX=109 增大向左流，SCROLLY=110 增大向上流。
  DISTANCEX=114 / DISTANCEY=115 是**相邻 tile 的步距**：100px 图、distance=110 留 10px 缝，不能实现成额外 gap=110。
  未指定/零步距如何取图尺寸、负步距与缩放后步距单位尚待验证。
- Box：COLOR_NULL=-1 不填色；BORDERWIDTH=0 无边；独立背景矩形/输入容器，与图片纹理不同。
- Img：GAL 动画自动播放；DELAY 为末帧到下一轮首帧的等待，**表达式每轮重新求值**，支持 Random。
  只保留第一次求值的整数将破坏该用法。REPEAT=false 保持末帧；AUTOSCRAP=true 结束自动删除，且不发 ONPLAYEND。
- Mes：真实排版决定装满自动分页、CARETX=78/CARETY=79/CARETHEIGHT=161；它们被脚本用来定位点击等待图。
  FONTCHANGEABLED=165 为真时允许中途改字体并使用固定字距；false 使用字体自身比例字宽。
- 动作源覆盖宿主属性沿用 COMP-CM-04 和 `MotionSource.GetOwnedProperties`；无需重新做 LMT 求值器。
- Cabinet 沿用 COMP-SAVE-03：全树移动、暂停、不绘制/idle、随 slot 保存。对象身份、控件值、选中项和播放状态都应保留；
  恢复时重新连到父树并建立新时钟基准，不能重新执行创建脚本。

**出处 / 等级**：`graphic.html:1122–1494`、`graphic.html:718–961`、`text.html:1504`（确认）；Cabinet 既有确认。

## 9. 命中、焦点、默认值仍需核实的精确边界

可以直接落实的契约：父子坐标、同父 priority、可见/暂停排除、Img/Button 可选 alpha mask、菜单项分开命中、
PrevMenu 项 index 稳定、捕获后 release、@ActiveCompo 单活动焦点、Cabinet 不收输入。
以下尚不能标作原版确认：

1. 绘制 clip 已确认继承；**命中 clip 是否逐祖先继承**，透明父是否截断孩子，Alpha=0 是否仍拦截鼠标。
2. hover 与 down/up/notify/closed 的同帧排队顺序；手册不保证同优先级前后，但样例运行时的普通兄弟比较器已由P6-KIT5静态定位为CP932名称字节序，命中反向遍历（COMP-KIT5-01）。
3. 旋转/缩放/翻转后 mask 使用哪个状态源、采样/边界取整；无图项是否仍有固定 hit 范围。
4. Button 鼠标拖出取消、拖回再按下；PrevMenu 的按编号循环已经静态确认，禁用项活动视觉及同帧状态重入仍宜实验复核。
5. 每种组件 **省略创建参数** 的精确默认：目前明确的有图像 alpha=255、zoom=1（整数256）、brightness=255、mask阈值128；
   其余字体、MIN/MAX、ROWCOUNT、各类 PAUSED/HANDLEKEY/REPEAT 缺省需进一步确认。样例显式参数不能冒充构造默认。

建议协调者的最小实验：两层父子框（裁剪、不可见、暂停、alpha0）叠两张含 alpha=127/128/129 的按钮；
记录 down/up/in/out/notify/focus 序列；用鼠标拖出后释放、键盘 Tab/箭头/Enter/Space/ESC 分别操作；
再将同树移入/移出 Cabinet。此研究未运行原版或桌面自动化。
