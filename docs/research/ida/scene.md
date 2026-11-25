# 场景树、控件、PropMotion 与特效地标

[目标身份与地址约定](../ida-landmarks.md)；未特别注明均为样例 EXE 的 VA。名称用于定位；含「候选」「未核」的条目不是原生语义保证。

## 排序、创建与重名

| VA | 核实点 |
|---|---|
| `16C974 / 20B38` | 父控件`+3Ch` TList追加子指针，插入位置为旧Count |
| `16C7E8 / 16C862..16C86F` | 换父：移除旧父、追加新父、调用新父VMT`+6B4`排序 |
| `16D0A4 / 20FF8 / 20F74` | 子列表Sort/QuickSort；比较相等时仍可交换，不稳定 |
| `16CE48 / 16D037..16D047` | 普通路径比较`PR_PRIORITY(+10h) + internal bias(+14h)` |
| `16D065 / 18824` | 同优先级调用字节CompareStr：unsigned、case-sensitive、短前缀优先，无locale API |
| `16CB58..16CC6F` | 子列表从0向后递归绘制 |
| `16CDB0..16CE3B` | 子列表从末尾向前寻找首个几何命中 |
| `16A8D8 / 16A910` | 公开priority/内部bias setter；改变后排序父列表，公开值改变清bias |
| `16DA58..16DBBF` | SetName不排序；新名字在下一次排序触发时生效 |
| `120EF0 / 124F44 / 12D4B4 / 13DF14` | Box/Img/Caption/Menu构造入口，普通公开priority初值均0 |
| `1904BE..1904CE` | 空PR_PRIORITY解析器的默认值0，调用共同setter |
| `112B10 / 73D30` | 内部TLiveBlurImage VMT、保留名`01 01`；比较器有独立前置分支 |

| VA | 核实点 |
|---|---|
| `18FDA7..18FDC8` | 按掩码为`command+18h+4*propertyIndex`分配TLiveParser；缺位仍为nil |
| `18FE34` | 从LSB读取组件，仅读取已分配解析器；空表达式是u32操作数0 |
| `18FF8A` | 公共属性应用遇nil直接跳过；非nil解析器进入getter/default及setter路径 |
| `191772 / 19177E` | ImgNew从`command+80h`取零基26即PR_DELAY，无条件调用解析器复制 |
| `17D9F4 / 17DA03` | 解析器复制；直接读源`+8`，nil会在任何GAL读取前异常 |
| `194C3C` | Menu执行：创建对象、调用公共属性应用；具体致项目不可见的缺省字段尚未隔离 |
| `16BC8E / 16C744` | 控件构造把`+30h`可见置true；可见setter读取同字段，排除“构造默认不可见”的解释 |
| `1909B4` | PR_VISIBLE空解析器的默认参数true；不能据此单独解释Menu不可见 |
| `18B8E9 / 1B5328..1B542F` | 命令异常设置停止位，主循环随后跳过更新/绘制及延迟保存 |
| `CFD8A / CFDFE / 18B82A / D1046` | 可选LiveLog装载/Init/逐命令Write/Final；Init及Write在EAX传PChar，Final无参，不用返回值 |

| VA | 名称/语义 |
| --- | --- |
| `16DA58` | `TLiveControl_SetName_PreserveDuplicate`：冲突时读旧名，从`_2`或已有≥2数字后缀查找可用名，直接更新旧对象+8，再写新名；分隔字符串`16DBC8="_"` |
| `191750` | `TComImgNew_Execute`：创建图像`126A70`、解析器处理`17D9F4`后转公共参数设置 |
| `18FF50` | `TComObjectNew_ApplyParameters`：从`1C5130→1BB1A4`的171字节顺序表读取属性；NAME=0最先，随后PARENT=1/TAG=2，逐个求值再调用虚拟setter |

基类`16A404`的冲突处理调用旧对象VMT+4；可视覆盖则仅改旧名，未调用删除路径。
样例`イベント.lsb pc79/line87`在同名ImgNew的几何参数中GetProp(`__nm ++ "_2"`)，与该原生顺序闭环。

## 绘制、裁剪与命中

| 样例 VA | 核实内容 |
|---|---|
| `1926DD/19270C`、`192D1C/192D70` | Flip 分别取 StopEvent/Delete 到 `+4Ch/+4Dh`；存取 `live100` 后两个单字节 |
| `192B9F..192C43`、`16FEB4/170000` | 完成路径以当前 `scene+44h XOR 1` 作新活动面；Delete 时枚举旧面非 Cabinet 子树销毁 |
| `16CB76..16CCA1`、`16A678` | 当前 surface scissor ∩ 父 VMT+70 几何矩形 ∩ 子显式 clip，逐个调用 VMT+5EC 绘制，恢复上层 scissor |
| `16B744..16B7CA`、`16CA58/16CA98/16CAD8/16CB18` | 正宽高启用 clip；`+80/+84/+88/+8C` 是 clip left/top/width/height，左上相对于绝对原点 |
| `16A3B4`、`16BEF4/16C1A4` | 基类几何矩形取绝对左/上、宽/高；普通 X 路径 `16C0B6..16C194` 取带 zoom 的 offset、父原点与 plus；Y 对应路径同形 |
| `16CDB0..16CE3B`、`CE6D4` | 矩形左上含、右下不含；父几何未命中即返回，否则逆序递归，未调用显式 clip 函数 |
| `1227A0`、`1245AA..1245EA`、`1360DB/138268` | Image/Button 有旋转外包矩形，先查后代再查自身遮罩；Cinema/PrevMenu 专门命中也先查本控件几何 |

父几何约束输入和绘制，显式 clip 再裁绘制；例外/实机依据见 COMP-STEP4B。`1360A0..13617A` Cinema 命中过滤内部轨的 `01` 前缀，不因此跳过具名子控件。

## 控件输入与保存字段

| 模块 / VA | 核实内容 |
|---|---|
| EXE `1919EC → 1373B4 → 18FF50` | PrevMenuNew执行、TLivePrevMenu构造、共同属性应用 |
| EXE `137C54 → 136C4C → 10E180` | PrevMenu SOURCE、内部项构建、XML/二进制选择 |
| EXE `10E24C / 10E256 / 10E264..10E269` | XML Version读取、比较200、低版本抛异常；XML106不能走二进制106规则 |
| EXE `10D3C8 / 10DB74 / 10E490` | XML按钮、二进制按钮、二进制集合；坐标/CapMask/Group有默认值 |
| EXE `136F93..136FA8` | 初始普通 Path 写入内部图像 SOURCE，并设 Repeat=true（VMT+3CC → `126D68`） |
| EXE `1385E8 / 138CE7` | 正常/禁用/按下图像与预览切换，先写新活动index |

| VA | 待复核/命名的用途 | 证据或范围 |
| --- | --- | --- |
| `13EB34` / `13DB08` | Menu_HandleKeys / Navigate | click 确认/取消；repeat 上下/翻页；端点不循环 |
| `139FEC` | PrevMenu_HandleRepeatKeys | 可见项文件顺序、四箭头循环；另检查 enabled 才确认 |
| `16C740` / `1374A8` / `13756C` | Control_GetVisible / PrevMenu_GetEnabled / GetVisible | 项 `+30`；菜单 `+EC/+F0` 标志数组；键盘筛选交叉 |
| `1385E8`，尤其 `138CE7` | PrevMenu_SetActiveItem | 切出旧项，再写活动 index 并切入新项；[逐组合回退表](../../design/controls.md#prevmenu-images) |
| `12D460` / `12CF10` | Button_HandleRepeatKeys / Activate | Enter/Space 的 repeat 触发，再派通用键盘事件 |
| `141C90` / `14274C` | Slider_HandleRepeatKeys / Scrollbar_HandleRepeatKeys | 垂直增方向相反，均 SmallChange、夹到范围 |
| `140D8C` | Slider_SetUserValueAndNotify | 比较旧值，setter 后通知 ParamStr[0] 新值 |
| `1C4470` / `1C4480` | Slider / Scrollbar key tables | `{39,37,38,40}` / `{39,37,40,38}` |
| `170E94` / `170EA4` / `16E194` | GetKeyClick / GetKeyRepeat / QueueAllRepeatKeys | 非消费读取；遍历全部本次键号 |

<a id="rj-menu"></a>
RJ 菜单调查：以下对照来自两个 IDB。新版 `LivePlayer.exe` 与 RJ01017228 的 `4H29.exe` 的 SHA-256 相同（[目标身份](../ida-landmarks.md#目标身份)）。事件号为原生十进制编号。

| 样例 VA | 新版 VA | 核实内容 |
|---|---|---|
| `194C3C / 13E3B0..13E4C4 / 13B399` | `19D764 / 143844..14395A / 14082D` | `Menu` 创建、应用属性后请求打开（新版 `19D79F`：状态 1）。更新的阶段 100 先测量、排 74、保存目标高度再置高为 0；绘制器高度 ≤ 0 则跳过菜单行。下阶段登记起始时钟，到 DELAY 恢复高度、排 75。立即分支另走 `13E713..13E7B8` / `143BA7..143C4C`，依次排 74、75，不同步执行脚本。 |
| `13DF36 / 1373ED → 171D74`；`16E9D1..16EA95` | `1433D4 / 13C88B / 12FA27 → 17A460`；`1770C1..177185` | Menu / PrevMenu / MapImage 注册到 `+5Ch`。表面右键按下 `+D7h` 时，从末尾依次查 RClickScrap、自身 Visible、所属表、Paused、Cabinet 祖先、IgnoreMouse=0/3。样例 VMT 槽为 `+50/18/38/3D8/678/58h`，新版为 `+50/18/38/3E8/688/58h`。取消处理器（样例 `+650h`、新版 `+660h`）返回真就清 `+D7h` 并退出。没有坐标、几何或优先级检测。 |
| `13E244 / 138050 / 128CF4`；`16EE89 / 16AE61..16AF32` | `1436D8 / 13D4E4 / 130754`；`177579 / 17345D..17352E` | 分别是三个控件的全表右取消。只有仍有 `+D7h` 才调用命中对象的右 down；普通控件以相对 x/y 入参排 38、登记 up 捕获并清边沿。取消路径不登记这次捕获。 |
| `139B73..139C16 / 139CA5..139D3D → 17150C` | `13F007..13F0AA / 13F139..13F1D1 → 179BF8` | PrevMenu 的 select (72) 先按 sender 和事件号查重（`171620` / `179D0C`）；非自动销毁的 end (43) 带名字/原始索引直接追加。两个版本的 append 都不查重。 |
| `1B5317..1B5351 / 18C381 / 192D08` | `1BE75B..1BE795 / 194E09 / 19B814` | 主循环先处理输入，再调度脚本，后更新场景。调度器取待发项**之前**检查当前命令；Flip 的 `VMT+10h` 返回保存的 StopEvent `+4Ch`。这是派发门槛，不是全局输入锁。 |
| `1801DE..180205 → 170130`；`1930AF..19310E` | `188982..1889A9 → 178820`；`19BBCC..19BC20` | `PR_PARENT`：父名走表面特例或查可视组件；查出 nil 则跳过 `VMT+24h`。同深度 VarNew 查到原变量时跳过类型分配；与 RJ 的布尔 `mes` 和未找到的父名 `FALSE` 相符。 |

上表证明零高度首轮不画菜单行、队列顺序和输入门槛；不据此推断用户显示器会在哪个刷新周期看见第一帧。带 Wait 的开前脚本与转场中实际按下/释放的边界，见[实机对照](../../design/controls.md#rj-menu-probe)。

样例 EXE，P6-PREVMENU（IDA 汇编交叉复核，描述性名字）：

| VA | 数据/分支 |
|---|---|
| `136D92..136DFE` → `170270` | `#1+创建时菜单名+#1`，用 `%s%d` 写从 0 起第一个全局未占用编号；再设 parent、LPM Left/Top 和文件序。`136E25..136F92` 将 XML/二进制实例复制到每项 0x6C 字节的运行表。 |
| `1374D4..13755F` / `137598..13766C` | SetEnabled 只变 `+EC`，分别直接写 Path / Dis(可空)。SetVisible 另变 `+F0` 和子控件 Visible，隐藏传空。`136A04` 子图 setter 比较旧源；`126BC4` 清帧表，空扩展名 `126CD8..126CEA` 将宽高置零。 |
| `1385E8..138CD3` / `138CE7..139356` | 旧项 Out / 新项 In。未选中禁用离开 `138BE1/138C7E`、进入 `13926C/1392FB` 最终直接取 +10h；ON 单独试 +38/+34、+30、禁用的 +18/+14、+0。`1384D0` 队列 MAPIN/OUT，参数名和原始索引。 |
| `1378FC/137A52..137B10`、`13952C/13975A..1398CA` | 改组、组非零确认重新赋组基础图，不走组零的确认动画；正组重复确认 `139742..139747` 直接退出。 |
| `139A14..139AFD/139C38`，`136ADC→139D84` | 组零：+0C 空时跨过**所有**按钮图赋源/计数；+24 独立建前景 `1383AC`、加计数。无等待则立即 `139C70`。单次出图/确定图完成，`139DEF..139F53` 回装活动/基础/Dis 源或清空。 |
| `138244`，`139370/1393FC/1394B8` | 先以控件层次与几何查所属菜单；菜单内由 0 递增，按 VMT+5F0 (`124584`) 的矩形/遮罩第一次命中确定活动项；release 要求按下/活动一致且 `+498` Enabled。 |
| `13A029..13A06D/13A16B..13A1BB` | 键盘候选读子图 VMT+18 (`16C740`)，不读源、不查大小；确认单独要求活动项及 Enabled。 |

<a id="stationary-hit"></a>
**鼠标静止时命中更换（离线核对两版 PE）**：样例 `16F348..16F36E` 比较并保存表面坐标 `+CC/+D0`，变化才置 `+DA`。普通无按键、无捕获分支 `16FA89 → 16E93C`、`16EC1E..16EC38` 仍按这些坐标命中。`16F21F..16F276` 只在「未移动且命中仍为原对象」时略过；新对象收到 `+610`、`+608`，PrevMenu VMT `1194A0+608 → 139370 → 1385E8` 重选项。现代版对应 `178179 → 17702C`、`177311..177322`、`177912..177966`、VMT `121C7C+618 → 13E804 → 13DA7C`。这在正常输入轮次发生（样例 `1B5317`、现代 `1BE75B`），早于该轮的延迟读槽提交；不是 slot 自带一张 hover 图。

| VA | 结论 |
| --- | --- |
| `17EAEC` | 属性编号 → VMT getter，用于独立核对存档实例偏移 |
| `16D0B4/16D0DC/16D104…16D1F4` | Control mouse move/in/out、左右 down/up、wheel down/up 对应 `050/054/058/05C/060/064/068/06C/070` |
| `16D21C/16DA04` | IgnoreMouse=`074`（多值 byte），Cursor=`078` |
| `16DF28/16DF70/16DFA0/16DFD0/16E000/16E030` | HandleKey=`0A1`；key down/up/repeat=`0A4/0A8/0AC`；focus in/out=`0B0/0B4` |
| `138040/1380A4/1380B4` | PreviewMenu AutoScrap/RClickScrap/Paused=`0C5/0C6/0C4` |
| `1380C8/138158/1380F8/138128/138188` | PreviewMenu select/idle/map-in/map-out/play-end=`0C8/0CC/0D0/0D4/0D8` |
| `13952C/139C70` | 点击与完成分别派发事件 72/43；交叉验证 C8/D8 |
| `13A350` | PreviewMenu native 读取器，末尾三个 blob 经 VMT+1180/+1188/+1196 恢复 enabled/visible/selected |

| VA | 用途 |
|---|---|
| `16DF28 / 132320 / 132E8C` | VMT `+88h` 键盘 getter：普通控件（含 Button）读实例 `+A1h`；TLiveEdit/TLiveMemo 直接返回 1。 |
| `16D59D / 16D952` | 控件基类保存/载入直接访问 `+A1h` 原始字节，不经上述 getter。 |
| `132970 / 132ADC` | TLiveMemo 写/读，先基类，再暂停、正文、字体、样式、颜色、只读、对齐、通知和 IME。`132B38` 将正文送 `VMT+244h`；没有光标、选区或视口字段。 |
| `13257C / 132924→36F70` | 暂停反转后设置 VCL Enabled；只读 setter 对 EDIT 发送 `EM_SETREADONLY` (`CFh`)。 |
| `132E74→171198 / 171238 / 1712A9→132E90` | VCL 聚焦通知更新场景 `+964h` 活动控件，设置焦点时调用 Memo 的 `+680h`，可见且启用时聚焦底层窗口。 |

## 独立属性运动、资源与滤镜

| VA | 名称/语义 |
| --- | --- |
| `1440F8` | `TPropMotion_UpdateMilliseconds`：t=0优先、n-1终点、fsin、写属性后加全局delta |
| `144298` | `TPropMotion_SaveState`：末尾i32累计ms、byte暂停 |
| `14408C/144090` | `TPropMotion_GetPaused/SetPaused`，实例+42 |
| `175438` | `TFloatParam_GetIntegerTruncate`，转`12AFC`，x87控制字`1B9030=1F32`（向零截断） |
| `16E490/16E498/16E4CC` | `TLiveControl_GetPlusX/SetPlusX/SetPlusY`，实例+98/+9C |
| `16C454` | `TLiveControl_VisualLeftWithPlusX`，缩放/中心之后加PLUSX；图像`123194`同类调用 |

| VA | 待复核/命名的用途 | 证据或范围 |
| --- | --- | --- |
| `193E20` | TComPropMotion_Execute | Name/Target/Prop/real Value/ms Time/type/paused |
| `144094` / `1440F8` | TLivePropMotion_CaptureInitial / Update | 首次更新捕获；先求值再累加；结束或目标消失移除 |
| `14408C` / `144090` / `1443F0` | PropMotion_GetPaused / SetPaused / GetPlaying | Playing 为 paused 的反值 |
| `14428C` | PropMotion_HalfPi（80位常量） | `35 C2 68 21 A2 DA 0F C9 FF 3F`；不要照错反编译浮点值 |
| `185D49..185E38` | SaveScreen_CreateAndCaptureSurface（builtin块） | 单帧24bpp，选表/裏，强制绘制后 BitBlt |
| `185E38..185EC7` | SaveScreen_ResolveSizeAndResample（builtin块） | 宽高分别0回原值，≤0失败 |
| `185FAF` / `18609A` / `D4F68` | SaveScreen_GaleXWrite call sites / GaleX writer | CompType=1 raw planes，CompLevel=70；不是JPEG |
| `13F048` / `13F184..13F204` | ImageSource_Load / MissingImagePlaceholder | 先清旧帧；缺图单帧8×8、零填充、透明色0 |
| `18EBF4` / `79708` | Project_EnsureResourceAvailable / FindAncestorFolderDisk | 缺失时向父目录查盘号，仅条件满足才换盘 |
| `197750` / `197960` | Resource_Exists / ReadResource | 缓存→散文件→归档→附加目录；最终错误 |
| `10E28F..10E2B6` | Lpm_ReadAndResolveBgFile（读取器内块） | 字符串 `10E448`，经 `7A674` 后存列表+20；消费者未追完 |

`1BA30C/1BA4BC` 分别为 39 项 wipe 与 5 项 IgnoreMouse 名表；索引见 COMP-INT-03。

<a id="modern-screen-wipes"></a>
### 现代版：整屏白/黑及模糊转场

下列 VA 属于 `LivePlayer.exe`（同 RJ01017228 `4H29.exe`），根据调用、VMT 与汇编还原。`19B600` 将 Flip 的 DifferenceOnly 写到 wipe `+0Ch`；这四种效果的初始化/绘制不读它。`178526/17857D` 的两种整屏路径均以 VMT `+18h` 调用绘制。

| VA | 定位与语义 |
|---|---|
| `19B57C → 1785A4 → 165450` | Flip 建 wipe。工厂 `165618/165630` 为 WHITE/BLACK，`165750/165768` 为 BLURWHITE/BLURBLACK。 |
| `1672C0 / 1673C4` | `elapsed*511 div duration` 选择表或裏，复制面后加/减等 RGB 通道。 |
| `16BAD4 / 16BB59..16BB96 / 16BD27..16BD76` | 模糊类先各复制一张表/裏到 `+3Ch/+40h`，按短轴整除 20 的半径调用 `69590`；`6911C` 按滑动窗口的通道和/计数取平均。16 位另经位图转换。 |
| `16BDD8..16BFFA` | 模糊类共用绘制，按 `elapsed*639 div duration` 在 256、320、384 三界切换，灰度最大 252。两侧只操作各自的表或裏，见[相位表](../../design/effects.md#screen-tones)。 |
| `1AA7D5 / 1AAB7D / 1AC075..1AC0AA` | 32 位软件面 VMT `+78h/+7Ch` 为 `paddusb/psubusb` 饱和加/减；`+98h` 混合跳过完全相同的像素，否则 `(源×权重 + 目标×(255−权重)) >> 8`。这次局部 blit 优化不等于按初始两面相同性裁掉整段转场。 |

## 程序化图元与残像

| VA | 名称/核实用途 |
|---|---|
| `12CC4 / 12CDC` | Delphi_RandomInteger / Delphi_RandomReal；RandSeed在`1C6044` |
| `12BA64` | TLiveParticle_EmitAndAdvance；保留三个Parser、2ms下限、每次随机坐标 |
| `12BCA8` | 发射器DURATION到期→停止发射→空池销毁 |
| `12BED0 / 12BED8` | INDEX读写预运行配置+114；首次更新消费，不是持续计时器 |
| `12AA84 / 12AF90` | TLiveParticleImage_UpdateMotion / InitializeMotion；四运动模式 |
| `129A58 / 129B5C` | Fire 40ms更新、冷却Random(9)和循环索引 |
| `129CA8 / 129EF0` | TLiveFire_DiffuseHeat / BuildDiffusionTable；四邻域和1024项表 |
| `1297F4`、`129868/129874/129FA0` | Power→扩散参数；TBYTE常量1.2825/4.2175/0.05 |
| `1C4E60→1BBDCC` | 原生32位火焰调色表；当前实现只取锚点近似 |
| `128558` | TLiveMapImage_LoadRegions；名字、shape、inclusive边界、WINDING |
| `132470` | Memo创建VCL TMemo并接OnKey/焦点回调 |
| `12A42C / 12A724` | Wave默认10/200/2000；TLiveWave_UpdateOffsets |
| `124A24 / 121F9C / 1220A8` | TCustomImage_EmitTrailClone / 初始化半强度 / TTrailImage_FadeAndExpire |
| `124E78 / 124F2C` | BLURSPAN=+10C生成间隔；BLURDELAY=+110存活时长，毫秒 |
| `150048 / 150094 / 1500E0` | Fire缩放起X=128、起Y=136、终X=144；终Y=152 |
| `14E3C8…14E69C` | 粒子轨延时、随机区间、发射位置及三实数参数getter，支持前驱继承 |
| `12BF30 / 12A260 / 129474` | Particle / Fire / MapImg 原生保存流字段交叉 |

Fire 常量应读原生 80 位数据；粒子、颜色与时钟的可信度见 [呈现设计](../../design/particles.md)。
