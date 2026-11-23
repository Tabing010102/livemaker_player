# LiveMaker 3 样例运行时 IDA 地图

### P6-RJ035854：2007 运行时的 ListCompo 与脚本错误

以下 **2007 VA** 属于 `nainatu.exe` 的运行时前缀（ImageBase `10000`，1,876,480 字节，SHA-256 `a166b2c2044b0f7973744733791de981129d54161dde5e0ea20a4f1eb8011423`）。独占无头会话 `p6-rj035854-2007`；具体证据见 [P6-RJ035854](p6-rj035854.md)。

| VA | 用途 |
|---|---|
| `171FC8` / `172328` / `1735C2` | builtin 分派、case 4 GetArraySize、case 32 ListCompo；后者的 `1736E0` 零匹配分支设底层元素数 1，并写 nil AnsiString |
| `168B78 → 16EE54 → 168580` / `168A70 → 16EB04 → 1684B8` | 变量引用经参数项转发到字符串元素存储：修改平面数量 / 按下标写字符串 |
| `16ED0C` / `168454` | 计算数组引用（校验秩与平面上限）；TParamStr 按平面下标取字符串，负数及超尾走异常 |
| `16E7E4` / `17B9DC` / `17F964` / `182F08` | 求值操作序列、执行当前指令、Continue、Calc。`16E85C` 捕获操作序列异常；后两条指令先递增 PC 再求值 |

**通常样例 VA** `182A90..182C29` 为 builtin case 32；`182BF3..182C0B` 同样在空列表时写一个空字符串。只读核对该样例 PE，无第二个 IDA 会话。

### P6-STEP4B：已完成页、挂起 Flip、父几何与显式 clip

沿用既有 IDA 样例库地标；指派的 `p6-step4-sample` worker 已退出，这次新指令段用相同 SHA-256 的 `tmp/Game_runtime.exe` 离线复核。未新开 IDB。保存的汇编在 `tmp/p6-step4b/*.asm`。

| 样例 VA | 核实内容 |
|---|---|
| `155B7A..155BB1`、`15655C/1565E4` | 列递增，到行尾清列、递增行并与行数比较；页头单独保存 `+48h` 完成位，见 P4-TEXT |
| `1926DD/19270C`、`192D1C/192D70` | Flip 分别取 StopEvent/Delete 到 `+4Ch/+4Dh`；存取 `live100` 后两个单字节 |
| `192B9F..192C43`、`16FEB4/170000` | 完成路径以当前 `scene+44h XOR 1` 作新活动面；Delete 时枚举旧面非 Cabinet 子树销毁 |
| `16CB76..16CCA1`、`16A678` | 当前 surface scissor ∩ 父 VMT+70 几何矩形 ∩ 子显式 clip，逐个调用 VMT+5EC 绘制，恢复上层 scissor |
| `16B744..16B7CA`、`16CA58/16CA98/16CAD8/16CB18` | 正宽高启用 clip；`+80/+84/+88/+8C` 是 clip left/top/width/height，左上相对于绝对原点 |
| `16A3B4`、`16BEF4/16C1A4` | 基类几何矩形取绝对左/上、宽/高；普通 X 路径 `16C0B6..16C194` 取带 zoom 的 offset、父原点与 plus；Y 对应路径同形 |
| `16CDB0..16CE3B`、`CE6D4` | 矩形左上含、右下不含；父几何未命中即返回，否则逆序递归，未调用显式 clip 函数 |
| `1227A0`、`1245AA..1245EA`、`1360DB/138268` | Image/Button 有旋转外包矩形，先查后代再查自身遮罩；Cinema/PrevMenu 专门命中也先查本控件几何 |

核实日期：2026-11-16。整理自工作区 `tmp/notes/ida-landmarks.md`（P0-S3）。
Q1/Q13 的证据链见 [事件与表达式研究](ida-q1-q13.md)；兼容性结论见
[`compatibility.md`](../compatibility.md)。本页保留定位信息，不把尚未分析的入口当作语义结论。

## 1. 目标与地址约定

- 目标：工作区 `tmp/Game_runtime.exe`，样例 `Game.exe` 前 1,977,856 字节，32 位 x86 Delphi。
- SHA-256：`6adbac5809bf3decb748de13f6b2f55764ca7641c42cbb735eeb2cfc1598ef79`。
- IDB：`tmp/Game_runtime.exe.i64`；后缀不表示目标是 64 位。原研究会话名为 `livemaker_runtime`。
- **除明确标记modern或DLL的小节外，本文地址均为该样例目标的 IDA VA，ImageBase = `0x10000`**，不是文件偏移，也不是常见的 `0x400000` 基址。
- 初始分析得到 11,225 个函数；CODE `0x11000..0x1B9000`、DATA `0x1B9000..0x1C6000`、BSS `0x1C6000..0x1C9000`。
- 下列函数名是研究者添加的描述性名称。Delphi register 调用约定使用 eax/edx/ecx；
  异常清理与寄存器参数容易被反编译器误判。`0x17A3B0`、`0x1812F0`、`0x193074`
  的反编译有缺失或栈警告，关键结论以汇编为准。

## 2. Delphi VMT / RTTI

### P6-NATIVE第4轮：live.dll的WMV建图路径

只读PE/Capstone分析，无新增IDA会话。目标`tmp/p6-native/source/live.dll`，I386、ImageBase=`0x10000000`，
SHA256=`19167dc6cef4f5175eea41bf28bcd7b9d91541dcba3eb4032dd82234baf443d8`。
以下均为DLL VA；复现脚本`verification/native-dshow/Inspect-LiveVideo.py`，输出`round4/static/`。

| DLL VA | 核实内容 |
|---|---|
| `10002070 → 10005AC0` | liveVidmanAdd入口；合成视频与overlay分流 |
| `10005D00` | 扩展名分类：mpg/mpeg/mpv/m1v/dat/avi/mov；WMV不在自定义源列表 |
| `10006210 / 100063F1` | 合成视频建图，显式CoCreateInstance(FilterGraph, IGraphBuilder) |
| `10006499 / 100064C0 → 100013C0` | 构造自定义视频渲染器，并加入graph |
| `10006533 / 10006550` | WMV分支CoCreateInstance(CLSID_WMAsfReader)及AddFilter |
| `1000655E → 100061C0` | 安装IObjectWithSite站点；站点对象含IServiceProvider |
| `100065BF` | IFileSourceFilter.Load，后续`100060A0`枚举输出pin |
| `10006144` | IGraphBuilder.Render(pin)，不是RenderFile |
| `100016D0..1000172E` | 自定义renderer检查FORMAT_VideoInfo、MEDIATYPE_Video、RGB24、24bit/BI_RGB |
| `10001775` | CreateDIBSection分配像素表面 |
| `10001D50` | CKeyProvider::QueryService，服务GUID为IID_IWMReader；`10042540`有证书创建失败诊断字符串 |
| `10012D1D / 1003DEF0` | 旧证书对象工厂；接口GUID为IWMAuthorizer（`d9b67d36-a9ad-4eb4-baef-db284ef5504c`） |

原WMV的独立RenderFile、显式ASF Load及RGB24均完成；这些地址说明原版存在专用集成路径，
并未定位此次原版挂起发生在哪个调用。[完整证据与置信边界](native-p6-round4.md)。

### P6-NATIVE第2轮：TpWord版本与原版流接口

会话`p6-native-sample`复用上述样例目标；授权新增`p6-native-modern`，目标为
`tmp/ida_native/LivePlayer.exe`（只读复制自tmp安装器副本），ImageBase=`10000`，
SHA256=`7df9585a4ce06e5e311354fea20b8aec54bdba3a8654b5906e69c459691a183f`。
汇编摘录`tmp/p6-native/round2/native-assembly.txt`；[论证和原生待确认项](native-p6-round2.md)。

| 目标 / VA | 核实内容 |
|---|---|
| sample `1587E4 → 153248` | 装饰表后`158898`直接读glyph数量，整个读取器没有104/105表分支 |
| modern `161D44` | `161DE7/161DEB`按104读条件表；`161E00/161E04`按105读链接表；之后才读glyph数 |
| modern `16252C → 15C580` | Event加载先读条件索引，再读事件文本/END前缀 |
| modern `15C5A5..15C5C2` | 读磁盘索引、加表基址偏移、调用`1588F8 → 20DEC`（TList.Get）；无`-1`哨兵分支 |
| sample `198104 → 197268` | 流式文件入口；`19729D..1972A4`分流压缩方法2/3与其它方法 |
| sample `1972ED / 197324` | 构造TScramble流（句柄/文件路径形式） |
| sample `197370 / 1973A4` | 构造原始range/file流；该接口不解zlib，与完整entry解码接口不同 |

### P6-NATIVE：PrevMenu / Movie阻塞入口

2026-11-15第1轮，仅主会话`p6-native-sample`（`tmp/Game_runtime.exe`）；当时没有第二会话。
完整论证及原生待确认边界见[native-p6-blockers.md](native-p6-blockers.md)，离线汇编保存在`tmp/p6-native/native-assembly.txt`。
下列说明为地标记录，未覆盖既有IDB命名。

| 模块 / VA | 核实内容 |
|---|---|
| EXE `1919EC → 1373B4 → 18FF50` | PrevMenuNew执行、TLivePrevMenu构造、共同属性应用 |
| EXE `137C54 → 136C4C → 10E180` | PrevMenu SOURCE、内部项构建、XML/二进制选择 |
| EXE `10E24C / 10E256 / 10E264..10E269` | XML Version读取、比较200、低版本抛异常；XML106不能走二进制106规则 |
| EXE `10D3C8 / 10DB74 / 10E490` | XML按钮、二进制按钮、二进制集合；坐标/CapMask/Group有默认值 |
| EXE `136F93..136FA8` | 初始普通Path写入内部图像SOURCE并设置Index；不是只加载hover图 |
| EXE `1385E8 / 138CE7` | 正常/禁用/按下图像与预览切换，先写新活动index |
| EXE `191C3C → 132EF0 / 133A9C` | Movie创建TLiveVideo并启动播放状态；SOURCE setter为133004 |
| EXE `133B17 → 19F574` | 按UseWMP选择TDsVideoItem(19E918)或TWmVideoItem(19ECB8) |
| EXE `1B45C4 / 1B4662..1B4674` | INI Video/UseWMP读取；与官方game.ini回退说明一致 |
| DLL `10002070 → 10005AC0` | liveVidmanAdd按合成/overlay选择10005EF0/10007410 |
| DLL `100063F1 / 1000776D` | CoCreateInstance(FilterGraph, IGraphBuilder)；离线IAT/GUID核实DirectShow |

官方标题停Wait、白屏与XML版本拒绝不同；Movie的`0xCFFFFFFF`尚无故障栈，不给出虚假的精确崩溃地址。

### P6-KIT5：普通兄弟排序与命中

本轮仅离线PE/Capstone，没有新IDA会话。完整置信度/边界见[native-kit5-ordering.md](native-kit5-ordering.md)。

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

### P6-KIT4：组件掩码、ImgNew及原生日志

同一目标的只读PE/Capstone汇编复核；证据`tmp/p6-kit4/*.asm.txt`，未启动原版进程。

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

日志在命令执行前输出，挂起同一命令不重复写，故尾行仅为失败/等待定位点。
源码、ABI自建harness及刷盘测量见`verification/native-log/`；完整结论见COMP-KIT4-01。

### P6-KIT3：LSB页面头、参数工厂和原生独有路径

本轮使用协调者指定会话`c6c57ab5`，仍为同一目标、同一imagebase；旧`livemaker_runtime/p4_text/p6_media_runtime`会话已失效。
下表描述性名称用于定位；原有`sub_...`名也列出，关键寄存器及VMT以汇编交叉核实。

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
此处确认了错误ParamType破坏返回值；未发现“0阻止所有页面开始执行”的证据。实机黑屏的唯一因果关系仍需修正版原版侧复测。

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

完整候选及虚方法表在工作区 `tmp/notes/pe-classes.json`，由 `research_helpers.py classes`
扫描只读 PE 生成，并用 self-pointer 校验。候选表不等于完整的方法语义恢复。

## 3. 函数入口

### TpWord 与消息事件

| 地址 | 描述性名称 |
| --- | --- |
| `0x1567EC` | `TTpWord_Create` |
| `0x1579CC` | `TTpWord_ParseMarkup` |
| `0x158718` / `0x1587E4` | `TTpWord_CreateGlyphByType` / `TTpWord_LoadFromStream` |
| `0x158700` | `TTpWord_InvokeEventCallback` |
| `0x15A4C0` / `0x15A474` | `TWdOpeEvent_LoadFromStream_StripEndPrefix` / `TWdOpeEvent_WriteToStream` |
| `0x15A44C` / `0x15A460` | `TWdOpeEvent_GetEventText` / `TWdOpeEvent_SetEventText` |
| `0x15A598` / `0x15A5C0` | `TWdOpeEvent_Assign` / `TWdOpeEvent_GetEndBatchDelay` |
| `0x1559DC` | `TWdPage_AdvanceText_CollectAndFlushEvents` |
| `0x15AAAC` / `0x15AB8C` | `TWdOpeVar_LoadFromStream` / `TWdOpeVar_EvaluateAndExpand` |
| `0x12F1AC` / `0x12FF88` | `TLiveMes_Create` / `TLiveMes_UpdateTextPlayback` |
| `0x130830` | `TLiveMes_OnTpWordEvent_QueueOnNotify` |
| `0x13096C` / `0x130984` | `TLiveMes_GetOnNotify` / `TLiveMes_SetOnNotify` |
| `0x17150C` / `0x171678` | `TTimerList_QueueScriptEvent` / `TTimerList_FindPendingScriptEvent` |
| `0x78F78` / `0x78FF4` | `TDelimiterList_Create_TabDefault` / `TDelimiterList_Split` |
| `0x1946F4` / `0x11035C` | `TComCallHist_Execute` / `TLiveNewHistory_DisplayRange` |

### 表达式与 DBCS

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

### VM、调用栈与系统参数

| 地址 | 描述性名称或用途 |
| --- | --- |
| `0x18B764` | `TPage_ExecuteCurrentCommand` |
| `0x18C150` | `TProject_ExecuteAndReturnFrames` |
| `0x18C34C` / `0x18C5CC` | `TProject_DispatchPendingCompoEvent` / `TProject_RunScheduler` |
| `0x18C744` / `0x18C750` / `0x18C788` | `TProject_GetParamCount` / `GetParamStr` / `GetSender` |
| `0x18F42C` / `0x193074` | `TComCall_Execute` / `TComVarNew_Execute` |
| `0x18BDB0` / `0x18BDE0` | 压调用帧 / 取出或弹出调用帧的后续研究入口 |

LSB 执行由 `0x18B764` 取当前 `TCommand`，在 `0x18B8B4` 经 **VMT `+0x24`** 调具体
Execute；Call 的该槽为 `0x18F42C`，VarNew 为 `0x193074`。
读取二进制指令的工厂尚未完整标注；`0x1812F0` 是表达式 builtin 分发器，不是 LSB opcode 分发器。

### 归档、TScramble 与 RTL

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

这里的 TScramble 定位不替代 [归档格式文档](../formats/archive.md) 的算法与数据验证。
其它已命名 class-reference：`TBuildLiveParser=0x173518`、`TLiveParser=0x173588`、`TTimerData=0x168AD0`。

## 4. 常量表与结构字段

- 系统变量名表 `0x1BA560` 起，每项 4 字节指针：ID 0 `@Result`、9 `@ParamCount`、
  10 `@ParamStr`、11 `@Sender`；字符串位于 `0x74A30/0x74ACC/0x74AE0/0x74AF4`。
- 属性名表按 `0x1BB4F8 + id*4` 定位，**只适用于 id >= 1**。
  `0x1BB4FC` 为 ID 1 `PR_NAME`；`0x1BB580` 为 ID 34 `PR_ONNOTIFY`，指向 `0x77AE8`。
  id 0 前槽是其它标签，不能据此恢复 `PR_NONE`。
- `TLiveMes` VMT `+0x514/+0x518` 为 ONNOTIFY getter/setter。
  **ONNOTIFY 事件种类 `0x21 / 33` 与属性 ID `0x22 / 34` 不同。**
- `TWdOpeEvent` VMT `+0xA0` 返回 END 的数值，`+0xB0/+0xB4` 为载荷读/写，
  `+0x11C/+0x120` 为流写/读，`+0x14C` 为 Assign。
- `TProject+0x24` 是当前参数数组，`+0x2C` 是 sender，`+0x1C` 是调用栈列表；
  事件派发和 Call 都保存并替换参数数组。
- `TTimerData+0x8` 脚本串，`+0xC` sender，`+0x10` 事件种类 byte，
  `+0x14` 活动调用深度，`+0x18` 参数数组。事件先入队，调度时才切换执行页。
- `TTpWord+0x68/+0x6C` 为事件回调代码/实例指针；`+0x80` 表示有事件回调/ONNOTIFY，
  不是 END 或历史开关。
- `TWdPage+0x40` 为 TAB 拼接的待发串，`+0x2C` 为未完成渐显列表，`+0x34/+0x38` 为行/glyph 游标。

<a id="q7"></a>
## 5. Q7 的已知线索

**Call 参数已确认。** 官方手册 `sequence.html` 的“コール”说明参数逐行传递，目标使用
`@ParamStr[0]...` 读取，以 `@Result` 返回结果。
`0x18F42C` 逐个求值参数并转字符串，经 `0x794F0` 追加临时数组；`0x7952C` 保存旧参数到调用帧
并安装新数组，`0x18C150` 返回时恢复。没有写 `Param1..N` 普通变量的路径。

**作用域映射部分较可信。** 官方 `calccom.html` 的“変数作成 / 動作タイプ”区分全局、自动销毁、局部：
自动销毁变量仍可被被调例程看到；局部变量只在当前例程可见，进一步 Call 的目标不可见。
自动销毁适用于 Call 或事件驱动的例程返回。二进制 `0x193074` 使用指令 `+0x19` 作为类型：

| 类型 | 观察 | 结论状态 |
| --- | --- | --- |
| 0 | 未设置下述调用深度及局部标志 | 对应全局较可信 |
| 1 | 变量 `+0x28` 记当前调用深度 | 对应自动销毁较可信，不能当普通局部 |
| 2 | 同样记调用深度，另设 `+0x2C=1`，使用 `0x17E28C` 特殊查找 | 对应局部较可信 |
| 3 | 设 `+0x25=1`；同名已有项若已有该标志则跳过初始化 | 编辑器名称、可见性及持久化仍待确认 |

后续入口：`0x17E24C` 新建变量项、`0x17E28C` 查找、`0x17E3F4` 返回清理。
scope 3、同名遮蔽、嵌套调用与返回清理边界尚不足以关闭 Q7。

## 6. 后续研究边界

1. 以小例子验证事件 `A, B(END), C`、空 END、前文渐显和处理脚本 Wait 的动态时序。
2. 补齐历史界面返回、GameLoad 恢复、场景回想、快进与等待的状态组合；END 本身的含义已确认。
3. 完成 Q7 scope 3 及作用域边界；补齐属性查找、LSB 读取工厂的地图。

本次整理只使用已有研究与只读数据核对，没有新开 IDA 会话或操作原版游戏。

## 7. 媒体格式读取链（P1-C，2026-11-14）

由 P1-C 在同一 IDB（会话 `livemaker_runtime`）中识别并重命名，已保存 IDB。字段和可信等级见 [gal.md](../formats/gal.md)、[lcm.md](../formats/lcm.md)、[lmt.md](../formats/lmt.md)、[lpm.md](../formats/lpm.md)。

### LCM / LMT

| 地址 | 新名称 |
| --- | --- |
| `14DAC8` | `TFilmManager_LoadCinemaOrMotion` |
| `14D9F0` | `TFilmManager_CreateTrackByKind` |
| `147820` | `TCustomFrameList_LoadCommon` |
| `1472D4` | `TCustomFrameList_GetStartFromPredecessor` |
| `148E30` | `TCustomImageFrameList_LoadTransform` |
| `14968C` | `TImageFrameList_LoadSource` |
| `14C710` | `TLabelFrameList_LoadTextAndFont` |
| `14B5E0` | `TBoxFrameList_LoadFields` |
| `14D348` | `TSoundFrameList_LoadFields` |
| `14CA78` | `TWipeFrameList_LoadFields` |
| `14A57C` | `TTileFrameList_LoadFields` |
| `14F01C` | `TParticleFrameList_LoadFields`（反编译有栈警告） |
| `150314` | `TFireFrameList_LoadFields` |

`LiveCinema` 和 `LiveMotion` 由同一读取器处理。轨道种类为 `type & 0x7F` 的 0–7，依次是图像、文字、矩形、转场、声音、平铺、粒子、火焰。LCM106 及以前，时长、起始和 period 乘 2；图像旋转在版本 <110 时是 i32×2，≥110 时是 double×2；≥109 增加 4 个 i32。文字后缀包含变长字体名，不能固定跳过 19 字节。v108 的官方 LMT 里 Opacity 原值有 600，不要夹到 255。样例第二个白闪文件的第三段存的是 Start=8，按前驱链实际为 9。

### GAL

| 地址 | 新名称 |
| --- | --- |
| `D3FA4` | `TGaleFrameList_LoadBinary` |
| `D4388` | `TGale_ReadHeaderXmlOrBinary` |
| `D2750` | `TGaleFrame_LoadBinaryAndRectangles` |
| `D2B38` | `TGaleFrame_LoadXml` |
| `D1D48` | `TGaleLayer_LoadBinary` |
| `D1F28` | `TGaleLayer_LoadXml` |
| `D155C` | `TGaleLayer_DecodeLegacyPlane` |
| `D17B8` | `TGaleLayer_DecodePlaneAndBlockReferences` |

v104 起每个二进制帧的末尾有两组 `i32 count + 16*count` 的矩形表，这是多帧错位的原因，不要靠扫描帧头跳过。v100–102 的头是帧数 + byte +（v102 的 BGColor），不是 pylivemaker 猜测的固定图像头。样例 392 个 GaleX 的 Frame 标签存在重复的 Count 属性。

### LPM

| 地址 | 新名称 |
| --- | --- |
| `10D3C8` | `TLivePrevImage_LoadXml` |
| `10DB74` | `TLivePrevImage_LoadBinary` |
| `10E180` | `TLivePrevImages_LoadXmlOrBinary` |
| `10E490` | `TLivePrevImages_LoadBinary` |

按实例偏移比对：pylivemaker 的 `width`/`height` 实为 Left/Top，`src_selected` 实为 InImagePath，`unk3` 实为 OutImagePath，`unk4` 是 SettleImagePath，`unk5` 是 DisImagePath；livenyan 把 `unk3` 当作禁用图是错误的。XML 各属性到实例偏移的对应可以直接在 `10D3C8` 的汇编中查到。

## 8. P2-VM：Q7、表达式、LPB 和声音单位（2026-11-14）

以下新增名称已在会话 `livemaker_runtime` 的原 IDB 重命名并保存，没有使用其它代理的副本。

| 地址 | 新名称 / 观察 |
| --- | --- |
| `17E24C` | `TParamCollection_AddTyped` |
| `17E28C` | `TParamCollection_FindForDeclaration`：CL=true 只找当前深度局部，false 只找非局部 |
| `187B3C` | `TParamCollection_FindVisibleIndex`：优先匹配 `+2C` 局部且 `+28==collection+41C`，否则非局部 |
| `17E3F4` | `TParamCollection_DeleteAtCallDepth`：逆序删除 `item+28==depth` |
| `17B46C` | `TOpeData_ExecuteIntoDestination`：比较依左操作数类型，目标决定写入类型 |
| `175438` | `TParamFloat_GetInteger_Truncate`：调用 `12AFC`，控制字 `1B9030=1F32`（向零） |
| `176B5C` | `TParamStr_GetBoolean_TrueFalseOrInteger`：精确 TRUE/FALSE，再整数转换 |
| `18CAB4` | `TProjectSettings_LoadLpb` |
| `7989C` | `TFolderDiskList_LoadNamesAndFlags`：u32 count / string / u32 |
| `797C4` | `TFolderDiskList_SaveNamesAndFlags`：与读取布局对称 |
| `134F2C` | `TLiveSound_GetCount_FromMediaLength`：VMT +960，转媒体 VMT +40 |
| `135204` | `TLiveSound_GetIndex_FromMediaPosition`：VMT +952，转媒体 VMT +32 |
| `135218` | `TLiveSound_SetIndex_Seek`：转媒体 VMT +36 |
| `13524C` | `TLiveSound_GetComponentType_17` |
| `19CF04` | `TOggWaveItem_GetPositionMilliseconds`：字节位置 / 字节率 ×1000，取整 |
| `19C96C` | `TOggItem_GetLength_DelegateToLiveDll`：单位尚待 live.dll 路径核对 |

Q7 补证：`193074` 只有新建项才写调用深度/局部/状态标志；已有状态项在 `19310E` 跳过初值。
状态标志 `+25` 与 `18D741` 的 LPB 状态变量和 `17E49B` 的普通存档排除路径一致。
新建同名非局部不会遮蔽成另一个项，局部则按深度隔离。普通返回 `18C201` 在弹栈前清理该深度。

LPB `18CD67` 通过 `settings+44` 对象的 VMT +5C 调目录表读取；对象为 TFolderDiskList
（类名 `73860`）。样例/官方分别 112/11 项，剩余字节全部解释完；盘号均为 0。

组件类型名表从 `1BAEC4` 起共 28 个指针：NONE、AUDIO、BOX、BUTTON、CINEMA、EDIT、FIRE、HTTP、
IMAGES、LABEL、MAP、MEMO、MENU、MES、PARTICLE、TIMER、VIDEO、SOUND、MAPIMG、WAVE、TILE、SLIDER、
SCROLLBAR、GAUGE、CGLABEL、PREVMENU、PROPMOTION、CABINET。Sound 的 17 另有 getter 直接证明。

声音路径：TOggItem VMT=`199308`，index=`19C97C`、count=`19C96C`，均转 live.dll 指针；
TOggWaveItem VMT=`199410`，index=`19CF04`、count=`19CEC4→19CC00`；TMidiItem VMT=`199634`，
index=`19E398→D8C98`、count=`19E25C`。**手册的 100 ns 与软件路径的毫秒冲突不能忽略**，
详见 COMP-VM-09。本线没有对 live.dll 建立新会话，也没有运行原游戏做动态实验。

## 9. Cinema / Motion 运行时求值（P4-CM，2026-11-14）

专用副本 `tmp/ida_cinema/Game_runtime.exe.i64`，会话 **p4_cinema**；未操作主 IDB、save 线副本或旧 GUI 会话。以下函数已重命名。语义、公式与证据等级见 [`design/cinema.md`](../design/cinema.md)。

| VA | 描述性名称 / 要点 |
| --- | --- |
| `1473C0` / `14749C` | TCustomFrameList_InterpolateInteger / InterpolateReal；分母不同、正弦曲线、有后继时 count+1 |
| `147608` | TCustomFrameList_FindSuccessor |
| `1479AC` | TCustomFrameList_GetAnchoredPositions |
| `148630` | TCustomImageFrameList_Evaluate；Opacity 零默认、负值映射在 `148A15..148A9B` |
| `14994C` / `14AD4C` | TTileFrameList_Evaluate / TBoxFrameList_Evaluate |
| `149318` / `14BF3C` | TImageFrameList_ApplyToComponent / TLabelFrameList_ApplyToComponent |
| `14D100` / `14CF00` | TSoundFrameList_Evaluate / GetOrCreateRootSound；共享链根、final-1 静音 |
| `14D750` / `14DF18` | TFilmManager_Evaluate / GetDuration |
| `14D8EC` / `14D98C` | TFilmManager_FindActiveWipe / SurfaceAtTrackStart |
| `147270` / `1481B8` | TCustomFrameList_SelectImageFrame / TImageFrame_GetDelay60Hz |
| `1490D4` | TImageFrameList_LoadImageFrames；Period 用资源帧延时总和覆盖 |
| `171858` / `1361B4` | TComponentMotion_Update / TLiveCinema_Update；非循环保持、循环重设时钟 |
| `12B434` | TParticleMotion_Update；不同循环公式，不能代替普通组件 |
| `148478` / `1484A8` / `1484DC` | GetStartOpacity / GetStartBlurSpan / GetStartBlurDelay；继承前驱终值 |
| `17EAEC` / `17FEC4` | LiveProperty_GetByZeroBasedId / SetByZeroBasedId；case 为 PropertyType-1 |
| `16A8D8` | TLiveObject_SetPriority；轨 Parameter 是 priority，不是 Order |
| `148468` | TCustomImageFrameList_GetRotationCurve |
| `125148` / `125150` / `12500C` | TLiveImage_GetBrightness / SetBrightness / RebuildBrightnessImage；本目标 255 默认、0–255 夹取，与手册的 -255..255 描述有差异 |

关键交叉：`148468` 返回 `+140`，是旋转曲线，原解析模型 OpacityCurve 名称有误；Opacity 求值传曲线 0。`149494..1494A8` 将扩展值传给宿主 VMT+900/+896，`1810F3..181111` 确认二者是 PR_BLURSPAN/PR_BLURDELAY。`123614` 对 Alpha>255 传递 `Alpha-256` 给加算后端；600 不在求值层截断。

`147490` 的 10 字节常量为 π/2，`12AC4` 是 fsin，`12AF0` 是 fistp。Hex-Rays 的 80 位常量和 Delphi register 调用约定均有失真，插值和循环结论已核对汇编。

P4-CMINT 补核（同一 `p4_cinema` 会话，已 idb_save）：`136292` 在非循环完成时检查 AUTOSCRAP，
自动销毁分支跳过 `1362CD` 的 event id43（PR_ONPLAYEND）入队，`1362D2` 写完成 latch；与官方手册一致。
`171858` 再次核对：组件动作也保持 duration-1，并由返回值上报完成。仅增加上述两处英文注释，没有打开新 IDA 会话。

## 10. P4-SAVE：存档、Cabinet 与 Q6（2026-11-14）

独立数据库 `tmp/ida_save/Game_runtime.exe.i64`，会话 `livemaker_save`；未操作主 IDB。
完整结论见 [save-and-cabinet.md](save-and-cabinet.md) 和 [savedat.md](../formats/savedat.md)。
下列 36 个名称已在该副本重命名，并执行 `idb_save` 保存。

| 地址 | 新名称 |
| --- | --- |
| `18DB04` | `Save_WriteStatusEntry` |
| `18DD5C` / `18E000` | `Save_WriteGameEntry` / `Save_LoadGameEntry` |
| `18DF44` / `18DABC` | `Save_CommitGameAndStatus` / `Save_ProcessDeferredRequests` |
| `18E514` | `Save_IndexCaptions` |
| `18E6E8` / `CEF84` / `CEE28` | `Save_ResolveFilePath` / `Save_SelectWritableLocation` / `Save_LocalAppDataDirectory` |
| `1703C8` / `17060C` | `TLiveBaseList_WriteSaveState` / `TLiveBaseList_ReadSaveState` |
| `1708F8` | `TLiveBaseList_CreateComponentByKind` |
| `16D3C0` / `16D76C` | `TLiveControl_WriteSaveState` / `TLiveControl_ReadSaveState` |
| `16B478` / `16B4B8` | `TLiveComponent_WriteSaveState` / `TLiveComponent_ReadSaveState` |
| `17E430` / `17E65C` | `TParamCollection_WriteGameState` / `TParamCollection_ReadGameState` |
| `17E898` | `TParamCollection_WritePersistentVariables` |
| `17DFF0` / `17E04C` | `TParamCollectionItem_WriteSaveState` / `TParamCollectionItem_ReadSaveState` |
| `18C7E4` / `18C910` | `TProject_WriteSaveState` / `TProject_ReadSaveState` |
| `18BA90` / `18BBC4` | `TStack_WriteSaveState` / `TStack_ReadSaveState` |
| `19358C` / `19375C` | `TComCabinetSave_Execute` / `TComCabinetLoad_Execute` |
| `18791C` / `187A30` | `TParamCollection_PushVariables` / `TParamCollection_PopVariables` |
| `10C2E8` / `10C3E8` | `TDBManager_WriteSaveState` / `TDBManager_ReadSaveState` |
| `10B724` | `TDBTable_ReadSaveState` |
| `194324` / `1943DC` | `TComTextIns_WriteSuspendedState` / `TComTextIns_ReadSuspendedState` |
| `10B360` / `793B8` | `TDBTable_LoadTsvLines` / `Text_UnescapeDbcsBackslashSequences` |

关键常量：`1B9D68=200` 是游戏状态版本；`1B9D6C=103` 是 Status 版本。
Cabinet class-reference `167470`、VMT `1674BC`、type 27，流方法与 Control 相同。
`18FBCC` 仅设置保存请求；`1B52A0→18DABC` 才执行磁盘提交。
`1309C8→15655C/153E68` 写消息的逐页/glyph 恢复状态，`130E48` 在变量/DB 恢复后重建并应用它。

Q6：`1848BE` 是 DBLoadTsvFile case 107；`18497D` 调表 VMT `+0x80 = 10B360`。
逐数据行在 TAB 分列前调用 `793B8`，该处将字面 `\n` 原位换成 CRLF。
`15AB8C` 不是通用反转义器，收到 CR 才创建换行。

后续关注：`17E63A..17E64B` 直接串接 PushVar 自描述记录；`17E865..17E887` 的加载却调用
会 rewind 源流的 `23460`，需要非空 PushVar 原版存档验证。不要据此把它误建模成带长度的 `mem:` 文件列表。

## 11. P2-INT 追加地标（2026-11-14）

`livemaker_runtime` 继续使用本文件开头的 EXE；本轮另复制 DLL 到
`tmp/ida_audio/live.dll`（原在 `wt/p2-int/tmp/ida-audio/`，合并时移到工作区 tmp），创建自有会话 `p2_int_audio`，ImageBase=`10000000`。
只做静态分析，未运行原版游戏或调用 DLL。两个数据库均已执行 idb_save。

| 目标 | 地址 | 本轮用途 |
| --- | --- | --- |
| EXE | `19CF80` | OGG/WAV seek：ms×字节率/1000 |
| EXE | `19CEC4→19CC00` | 软件 OGG/WAV length 转 liveOggStrGetLen |
| EXE | `D5DA4` | MIDI tempo-map：微秒/PPQN/1000，累计毫秒写事件+8、播放器+22C |
| EXE | `19E25C` | MIDI COUNT 取上述 +22C |
| EXE | `19E398→D8C98`、`D8CF4` | MIDI position 的 +24C 读写 |
| EXE | `19E3C4→D8290` | MIDI seek 按事件时间线，timeGetTime 重设起点 |
| DLL | `10002940→100044C0` | OGG/WAV length：短分支 bytes/(Bps×.001)，长分支流单位/每毫秒比例 |
| DLL | `10002950→10004570`、`10004680` | OGG/WAV position/seek 同一毫秒换算 |
| DLL | `10003350` | 构造三秒缓冲并建立 +456 流单位/毫秒比例 |
| DLL | `100029B0/100029C0`、`10003CF0` | RepeatPos 原样存 +44；循环时乘 +456 后 seek |
| DLL | `10002BF0→100054B0`、`100051A0` | 流解码 length 的计算与读取（软件 OGG/WAV 路径） |
| DLL | `10002610`、`10002630→1000A330` | WMP length/position 内部100ns除10000，脚本得到ms |
| EXE | `1529C0` | Decorator 磁盘字段到对象偏移 |
| EXE | `1579CC`，尤其 `157C89…157E16` | FONT 的 SIZE/COLOR/BCOLOR/SCOLOR/NAME/BORDER/SHADOW |
| EXE | `151288` | TWdChar VMT，用于和 Decorator setter 对照 |
| EXE | `1547D4/154824/1548CC/154910/154950/1549A4/1549F8` | 字体、字号、字/边/影色、描边与阴影 setter |
| EXE | `15498C` | 负描边宽度继承 TTpWord 默认值 |
| EXE | `1BA30C` | 39 项 WP 名表；12/13/14 为 WHITE/BLACK/FLASH |
| EXE | `1BA4BC` | 5 项 IM 名表；0…4 为 NONE/ALL/CLICK/LCLICK/RCLICK |

完整结论和可信范围见 COMP-INT-01…03。保留原来的 sub_* 名字，不把静态间接证据包装成
原版动态对照。未访问其它代理的 cinema/save IDA 副本。

<a id="p4-research"></a>
## 12. P4-R：组件、历史、PropMotion、截图与资源（2026-11-14）

完整语义和可信等级见 [Phase 4 总索引](phase4-semantics.md)。**本节是专用 PE 离线 x86 静态复核，
不是已在 IDA 重命名的记录**。`idb_open` 受 4-worker 上限阻塞，专用 GUI 也未注册；
未取得自有 database ID，未操作其它会话，未执行 `idb_save`。
专用副本由旧 `tmp/ida_research/` 整理到工作区 `tmp/p4-research/ida/Game_runtime.exe` / `.i64`；
SHA-256 与本文 §1 相同，ImageBase=`10000`。该 `.i64` 仍为复制时的基线，新增名称待写入。
原始指令、地址/字节和解码脚本保存在 `tmp/p4-research/`，不随 worktree 删除。

| VA | 待复核/命名的用途 | 证据或范围 |
| --- | --- | --- |
| `194984` | TComFormatHist_Execute | Name 查消息框；Target 注册历史格式 |
| `10EE94` / `10F000` | History_ResetFormat / GetOrAddNamedFormat | 六个几何项清零 / 命名项定位 |
| `194A1A..194A69` | FormatHist_CopySixLayoutValues（函数内块） | 字高、边、影、框宽高、行距；不是复制整个组件 |
| `11035C` | TLiveNewHistory_DisplayRange（补证） | 设消息模式2/页-1，历史展示不走普通正文更新 |
| `135AD0` / `135B10` | ReadState_SetCandidate / CommitCandidate | script/command/page/messageBox；核名、查重、提交 |
| `130103..130156` | Mes_CommitReadBeforeOnPlayEnd（函数内块） | 页面完成后提交，再排 ONPLAYEND |
| `193E20` | TComPropMotion_Execute | Name/Target/Prop/real Value/ms Time/type/paused |
| `144094` / `1440F8` | TLivePropMotion_CaptureInitial / Update | 首次更新捕获；先求值再累加；结束或目标消失移除 |
| `14408C` / `144090` / `1443F0` | PropMotion_GetPaused / SetPaused / GetPlaying | Playing 为 paused 的反值 |
| `14428C` | PropMotion_HalfPi（80位常量） | `35 C2 68 21 A2 DA 0F C9 FF 3F`；不要照错反编译浮点值 |
| `13EB34` / `13DB08` | Menu_HandleKeys / Navigate | click 确认/取消；repeat 上下/翻页；端点不循环 |
| `139FEC` | PrevMenu_HandleRepeatKeys | 可见项文件顺序、四箭头循环；另检查 enabled 才确认 |
| `16C740` / `1374A8` / `13756C` | Control_GetVisible / PrevMenu_GetEnabled / GetVisible | 项 `+30`；菜单 `+EC/+F0` 标志数组；键盘筛选交叉 |
| `1385E8`，尤其 `138CE7` | PrevMenu_SetActiveItem | 先写活动 index，再选择正常/禁用/ON视觉；完整回退仍待核 |
| `12D460` / `12CF10` | Button_HandleRepeatKeys / Activate | Enter/Space 的 repeat 触发，再派通用键盘事件 |
| `141C90` / `14274C` | Slider_HandleRepeatKeys / Scrollbar_HandleRepeatKeys | 垂直增方向相反，均 SmallChange、夹到范围 |
| `140D8C` | Slider_SetUserValueAndNotify | 比较旧值，setter 后通知 ParamStr[0] 新值 |
| `1C4470` / `1C4480` | Slider / Scrollbar key tables | `{39,37,38,40}` / `{39,37,40,38}` |
| `170E94` / `170EA4` / `16E194` | GetKeyClick / GetKeyRepeat / QueueAllRepeatKeys | 非消费读取；遍历全部本次键号 |
| `185D49..185E38` | SaveScreen_CreateAndCaptureSurface（builtin块） | 单帧24bpp，选表/裏，强制绘制后 BitBlt |
| `185E38..185EC7` | SaveScreen_ResolveSizeAndResample（builtin块） | 宽高分别0回原值，≤0失败 |
| `185FAF` / `18609A` / `D4F68` | SaveScreen_GaleXWrite call sites / GaleX writer | CompType=1 raw planes，CompLevel=70；不是JPEG |
| `13F048` / `13F184..13F204` | ImageSource_Load / MissingImagePlaceholder | 先清旧帧；缺图单帧8×8、零填充、透明色0 |
| `18EBF4` / `79708` | Project_EnsureResourceAvailable / FindAncestorFolderDisk | 缺失时向父目录查盘号，仅条件满足才换盘 |
| `197750` / `197960` | Resource_Exists / ReadResource | 缓存→散文件→归档→附加目录；最终错误 |
| `10E28F..10E2B6` | Lpm_ReadAndResolveBgFile（读取器内块） | 字符串 `10E448`，经 `7A674` 后存列表+20；消费者未追完 |
| `19E114→D8290` / `D7AD4` | MidiItem_Play / MidiPlayer_Update | 常规循环路径从首事件重新播放 |
| `D7BC7..D7BFC` | Midi_RepeatFromFirstEvent（函数内块） | all-notes-off、游标0、位置=首事件时间 |
| `D77CC` | Midi_AllNotesOff | 16通道 CC123；不是 Reset All Controllers |
| `D7D40` / `D84D8` | Midi_ApplyEvent / EmitControllerState | 所有CC进入通道×128状态表；已查主链无CC111特判 |
| `D8290` / `D7E88` | Midi_SeekReplayNonNotes / CheckLoopList | seek跳note事件；TLoops其他写入者仍需追踪 |
| `1BA30C` | Wipe_Names（补证） | 全39项顺序见转场文档，0–38，不是0–4五种枚举 |

“待命名”是建议描述，不代表函数已被 IDA 识别为这些名称；函数内块和数据表不得误建为独立函数。
CC111、BGFile、DifferenceOnly 的整体未决状态保留，不以某一条指令或字符串缺席替代完整调用链。

## 13. P4-SAVEINT：基础字段与原生恢复边界（2026-11-14）

本轮只使用分配的 `livemaker_save`（`tmp/ida_save/Game_runtime.exe.i64`）做读取、反编译，
未改名、未写其它代理的 IDB。结束时调用 `idb_save` 返回 `Worker for session 'livemaker_save' is not reachable`；
随后 `idb_list` 已不列出该会话，故没有尝试新建会话。P4-SAVE 原有已保存地标不受本轮命名修改影响。

| VA | 观察 |
| --- | --- |
| `16D76C` | 再核 Control 读取顺序；仍按固定字段和递归 children 消费，不按 PR 枚举直接索引 |
| `16C1A4` | 纵向合成取实例 `+1C`（top）与 `+2C`（offsetY），同时处理缩放、父对象及翻转 |
| `16C99C` / `16C9D0` | 直接返回实例 `+28` / `+2C`；与纵向合成及官方定义交叉用于 offsetX/Y |
| `16C740` | 直接返回实例 `+30`；与 P4-R 的 visible 路径一致 |
| `16C7B8` / `16C924` / `16CA58` | 分别取 `+34` / `+38` / `+80`；本轮不进一步命名或猜测 PR 对应 |

官方 slot 的消息框 `Native_018/01C/020/024 = 20/29/418/105`，与组件定义相符；
TpWordState 中当前名为 `Source` 的字符串实际样本值是字体名 `ＭＳ ゴシック`，不能作为脚本或 glyph 源路径。
该 Mes 的 `Native_104=00000001.lsb`、`Native_100=7`、`PageIndex=28`；
`MessageData.Format` 也引用同一脚本/指令，`GlyphStateBytes` 长 4049。
播放器原生导入当前在这个布局依赖块前明确停止，尚未将其解码为可继续运行的 TextPlayback。
字段转储与实际 CLI 失败位置保存在工作区 `tmp/p4-saveint/official-slot.txt`、`trace-official.log`。

<a id="p4-text"></a>
## P4-TEXT：原生字形状态（2026-11-14）

专用会话 `p4_text`，仅打开 `tmp/ida_save/Game_runtime.exe`，以下名称已写入该副本并 `idb_save`。
本节更新前一节的恢复边界：官方槽位已在 Player 中继续运行；未执行原版游戏。

| 地址 | 名称/语义 |
| --- | --- |
| `15655C` / `1565E4` | `TWdPage_WriteGlyphState` / `TWdPage_ReadGlyphState` |
| `153E68` / `153EA0` | `TWdComposite_WriteChildGlyphStates` / `TWdComposite_ReadChildGlyphStates` |
| `154624` / `154658` | `TWdReal_WriteGlyphOpacity` / `TWdReal_ReadGlyphOpacity`，每个 real 节点i32 |
| `15B06C` / `15B0B8` | `TWdOpeVar_WriteFirstExpandedOpacity` / `TWdOpeVar_ReadExpandedOpacity`，空展开写0，否则只写首字，读后应用全部展开字 |
| `15670C` | `TWdPage_GetSavedOpacity`，完成列表中的节点写255，否则取节点当前透明度 |
| `130E48` | `TLiveMes_RebuildAndApplyGlyphState`，按源重建后遍历页VMT+130读取状态 |

页头：`+24` i32滚动Y、`+34` i32行、`+38` i32列、`+48` bool完成已报告、`+40`长度字符串待发事件。
接着经 VMT+12C 写孩子；行/组合节点没有自己的字节，基类操作符为nullsub，字符/图片4字节，变量4字节。
已完成样本29页全部无待发事件、opacity255；总长4049。页11/12分别54/42节点，合并为源码显式页11的96节点。
证据：`tmp/p4-text/official-glyph.bin`、`official-source.txt`、`official-native/timeline-000800.png` 和 `page-001.png`。

<a id="p4-fx"></a>
## P4-FX：属性运动与音频循环（2026-11-14）

仅操作指定`p4_cinema`，目标`tmp/ida_cinema/Game_runtime.exe`；以下名称已写入并成功`idb_save`。
没有打开新会话。`idb_list`只有livemaker_runtime/p4_cinema/p4_text，分配的p2_int_audio不存在；DLL补证用离线PE读取。

| VA | 名称/语义 |
| --- | --- |
| `1440F8` | `TPropMotion_UpdateMilliseconds`：t=0优先、n-1终点、fsin、写属性后加全局delta |
| `144298` | `TPropMotion_SaveState`：末尾i32累计ms、byte暂停 |
| `14408C/144090` | `TPropMotion_GetPaused/SetPaused`，实例+42 |
| `175438` | `TFloatParam_GetIntegerTruncate`，转`12AFC`，x87控制字`1B9030=1F32`（向零截断） |
| `16E490/16E498/16E4CC` | `TLiveControl_GetPlusX/SetPlusX/SetPlusY`，实例+98/+9C |
| `16C454` | `TLiveControl_VisualLeftWithPlusX`，缩放/中心之后加PLUSX；图像`123194`同类调用 |
| `D7560` | `MidiPlayer_CreateWithEmptyLoops`，+238分配TLoops |
| `D7854` | `MidiPlayer_LoadAndInitializeVolume`，清Loops，若无CC7则在首note前插零时刻16通道CC7 |
| `D7AD4` | `MidiPlayer_UpdateRepeatFromFirstEvent`，普通repeat走首事件，另有LoopList查询 |
| `D77CC` | `MidiPlayer_AllNotesOff`，16通道CC123 |
| `D7A40/D7E88` | `MidiPlayer_ResetLoopFlags/CheckLoopList`，只改已有项active/游标 |
| `D7D40` | `MidiPlayer_DispatchEvent`，所有CC走状态表和D84D8，没有CC111特判 |
| `D8698/D86F4` | `TLoops_ClearItems/GetItem`，getter交叉引用仅clear/reset/check，无添加入口 |

MIDI+238完整引用：D75B4构造、D7791销毁、D78A3清空、D7A4D/D7A5E重置、D7E92查询。
加载事件路径D65A0为所有SMF事件建项，D6D28按tick/顺序排序；D6C74插入的新项不复制原note时间。
原生loop起点与设备CC123确认；Sound所有历史版本和离线PCM波形不据此泛化。

DLL离线证据：`tmp/p4-fx/native_audio_probe.py` / `native-dll-audio.json`，ImageBase=10000000。
RepeatPos+2C直接写入只有1000339F清0、100029CC导出setter；10003E7A/10004012/1000418F三个循环分支用该值seek。
该类0x100027E0..10004BE0扫描及ASCII常量缺席支持显式RepeatPos主链，未把“无常量”单独当作标签永不读取的证明。

### P4-FX 追加：同名可视对象与无脸根因

仍使用指定`p4_cinema`；以下3个函数完成命名，成功保存`tmp/ida_cinema/Game_runtime.exe.i64`。

| VA | 名称/语义 |
| --- | --- |
| `16DA58` | `TLiveControl_SetName_PreserveDuplicate`：冲突时读旧名，从`_2`或已有≥2数字后缀查找可用名，直接更新旧对象+8，再写新名；分隔字符串`16DBC8="_"` |
| `191750` | `TComImgNew_Execute`：创建图像`126A70`、解析器处理`17D9F4`后转公共参数设置 |
| `18FF50` | `TComObjectNew_ApplyParameters`：从`1C5130→1BB1A4`的171字节顺序表读取属性；NAME=0最先，随后PARENT=1/TAG=2，逐个求值再调用虚拟setter |

基类`16A404`的冲突处理调用旧对象VMT+4；可视覆盖则仅改旧名，未调用删除路径。
样例`イベント.lsb pc79/line87`在同名ImgNew的几何参数中GetProp(`__nm ++ "_2"`)，与该原生顺序闭环。
最终像素证据和修复前后属性轨迹在`tmp/p4-fx/tests/sample-face/`、`tests/face-layer/`。

## P6-KIT：验证游戏启动与结果通道（2026-11-14）

仅使用指定会话 `p4_text` → `tmp/ida_save/Game_runtime.exe.i64`，未运行原版。

| VA | 核实内容 |
|---|---|
| `CF3BC` | 正常加载live.dll、检查liveVersion≥108；/d3d分支可选择live200.dll；LiveLog.dll不存在不阻塞 |
| `18D060` | 独立运行先检查安装元数据，读取live.lpb，版本比较、初始脚本存在性检查；LPB实例+53触发额外媒体检查 |
| `18E7BC` | 必须能读install.dat；内嵌标志与已挂载归档同时存在时跳过光盘搜索；否则寻找game.dat/CD |
| `79EC8` | install.dat解析：is108；版本103起读取实例+122的内嵌标志。样例297字节，偏移260值1，生成器校验 |
| `197750` | 资源存在性检查：归档索引、主目录、附加搜索目录 |
| `18718E..187202` | PushVar builtin155将全部参数转成变量名字字符串，再调用已命名TParamCollection_PushVariables |
| `18720C..18721B` | PopVar builtin156无参数调用TParamCollection_PopVariables |

结果通道复用既有 `18E6E8/CEF84/CEE28`（EXE目录或LocalAppData/标题/save.dat）、
`185D49..185E38`（SaveScreen强制绘制逻辑表/裏面）地标；不把逻辑面截图当作转场混合中间帧。
新增采集器只由用户运行；启动最小集合见COMP-KIT-01及验证README。

### P6-KIT 追加：REL-M2 离焦字段

| VA | 语义 |
|---|---|
| `18CBEF..18CBFD` | LPB版本113起把Flag3读到TProjectSettings+52，旧版置0 |
| `18D060` | 初始化复制settings+52到project+52 |
| `1B40CC..1B4110` | Delphi方法表中的ApplicationEventsDeactivate/Activate名称及函数指针 |
| `1B64F4` | ApplicationEventsDeactivate：检查Project+52，停26400主计时器，暂停各媒体及场景 |
| `1B662C` | ApplicationEventsActivate：同字段门控，重启26410，timeGetTime重设1C4A2C，恢复媒体 |

因此Flag3即StopOnDeactive。生成器无需编辑器即可构造仅该字节0/1的两份完整游戏。
原版动态结果仍由用户采集；本轮仅静态核实并保存指定数据库。

### P4-ACC2 / REL-01：存读档请求在调度返回后提交

使用指定 `livemaker_runtime`，未新建会话。重新核对原有保存研究的边界，数据库已保存。

| VA | 本次核实的语义 |
| --- | --- |
| `18FBCC`，尤其 `18FC2F..18FC58` | GameSave Execute先递增PC，只写运行时的slot/+64、AfterLoadScript/+68、caption/+72、label/+76请求字段；没有抓取场景或变量。 |
| `18DAAC → 18C5CC` | 外层调用 `TProject_RunScheduler`。 |
| `18C5CC`，尤其 `18C716..18C737` | 调度状态非0时继续处理事件；NotUpdate为0本身不结束活动事件批次，显式等待/命令挂起才返回。 |
| `18B764`，尤其 `18B88B` | 每条指令将NotUpdate写入Project+24，供上一行的调度退出条件使用。 |
| `1B52A0`，尤其 `1B5323..1B5364` | 顺序是调度调用18DAAC、场景更新，再调用18DABC处理请求。 |
| `18DABC` | 读请求调用18E000，写请求调用18DF44，随后清除请求；不是GameSave Execute内联提交。 |

直接后果：保存菜单的无等待事件尾部应先完成并返回，再抓取本轮边界状态。
旧VM在样例`セーブ.lsb pc35`立即存档，恢复后的AfterLoad回调删除菜单后又回到pc36，
pc37从不存在的sender读空PR_TEXT，pc38拆为空数组，pc39写SS[7]失败。
修复将请求提交移到Update自然调度出口；诊断预算截断继续保留请求，显式Wait仍可保存活动事件。
手册 `file.html` 的“从下一行恢复”适用于普通让出边界，不意味着在活动事件内部立即冻结。
合成边界测试及真实38步UI往返通过，见 `phase4-acceptance.md` §8。

### P5-SAVEFLOW：循环调度、恢复队列和控件字段

使用指定 `livemaker_runtime`；已追加注释并执行 idb_save，没有打开其它会话。

| VA | 结论 |
| --- | --- |
| `188090/188124 +4 → 18EFE4` | WhileInit/WhileLoop 的 GetNotUpdate 固定 true；文件标志为 0 也不逐迭代让出 |
| `18E217…18E2AA` | AfterLoadScript 把恢复的上下文压栈，再切换脚本/标签；保存的调度状态仍保留 |
| `17060C → 1716FC → 171404` | 原生恢复待发事件及参数，而非无条件丢弃 |
| `1B5317 → 16FA18` | 输入/focus/key-repeat 在调度之前；未见回调全程输入锁 |
| `17EAEC` | 属性编号 → VMT getter，用于独立核对存档实例偏移 |
| `16D0B4/16D0DC/16D104…16D1F4` | Control mouse move/in/out、左右 down/up、wheel down/up 对应 `050/054/058/05C/060/064/068/06C/070` |
| `16D21C/16DA04` | IgnoreMouse=`074`（多值 byte），Cursor=`078` |
| `16DF28/16DF70/16DFA0/16DFD0/16E000/16E030` | HandleKey=`0A1`；key down/up/repeat=`0A4/0A8/0AC`；focus in/out=`0B0/0B4` |
| `138040/1380A4/1380B4` | PreviewMenu AutoScrap/RClickScrap/Paused=`0C5/0C6/0C4` |
| `1380C8/138158/1380F8/138128/138188` | PreviewMenu select/idle/map-in/map-out/play-end=`0C8/0CC/0D0/0D4/0D8` |
| `13952C/139C70` | 点击与完成分别派发事件 72/43；交叉验证 C8/D8 |
| `13A350` | PreviewMenu native 读取器，末尾三个 blob 经 VMT+1180/+1188/+1196 恢复 enabled/visible/selected |

详细复现及统一实机实验见 `phase5-saveflow.md`。未把原版未测量的帧耗时当作实测结果。

## P6-MEDIA：视频与 LivePixelFont

仅打开协调者分配的 `tmp/ida_media/Game_runtime.exe` 与 `tmp/ida_media/live.dll`，
会话 ID 为 `p6_media_runtime`、`p6_media_dll`。原 worker 空闲退出后在相同路径/ID 重新打开一次，
已补注释并分别 `idb_save` 到上述路径对应的 `.i64`。未使用其它任务的数据库或运行原版。

| 模块 / VA | 核实内容 |
| --- | --- |
| EXE `FA4A4` | LivePixelFont 读取器：14 字节 magic，随后读 308 字节；头 +4 为压缩目录长度，zlib 展开，按头 +88 的字形数读 u16 code + 16 字节 record |
| EXE `FA708` | CP932 u16 key 的 65536 项索引；glyph record 的 width/height/bearingX/bearingY/advanceX/advanceY/offset；限定切片读入 8-bit DIB |
| EXE `FA944` | 从字体头内部名（头 +12）、字号（头 +76）、样式（头 +80）构造注册 key |
| EXE `FAAE4` | 汇编确定格式串 `%s_%d_%d_%d`，第三/四项为 style bit0 和 bit1；反编译漏掉 register 参数，不能只看伪代码 |
| EXE `1B6B54` | 项目/VFS 与 loose `.lft` 枚举，调用 FA944 注册 |
| DLL `10002070 → 10005AC0` | liveVidmanAdd，根据参数选择 `10005EF0` / `10007410` 两种实现 |
| DLL `1003D5E4` / `1003D76C` | 两套视频 vtable；+32/+36 分别是 duration/position |
| DLL `10006BB0` / `10006C30` | 第一种视频实现：IMediaSeeking GetTimeFormat 为 MEDIA_TIME 时，长度/位置除以 10000 |
| DLL `10008110` / `10008190` | 第二种视频实现同样将 100ns 转毫秒；底层字段分别为 this+74 / this+139 的接口指针 |

格式和基线证据分别见 `formats/lft.md`、`design/video.md`。无真实 `.lft`，所以没有把合成字形的灰阶/行方向验证提升为原版视觉兼容结论。

### P6-FUNC：完整函数与非图形指令

使用指定 `p4_text`，目标仍是 `tmp/ida_save/Game_runtime.exe`，未打开新会话或运行原版。

| VA | 核实语义 |
|---|---|
| `18791C / 187A30` | PushVar 名称查找、深拷贝类型/名称/值组；Pop 当前名称查找、异类型重建；不自动关联调用帧 |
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

另外仅离线读取官方安装包中的较新 `LivePlayer.exe`（不是此 IDB）：
`189CBF` 的分派表覆盖 0–170；169/170→`18A831/18A893`；`14CD0C` 确认 v113 轨道名称；
`1C2D54` 是 101 项 COP 常量表。新 PE 的 SHA 与证据在 `functions.md` §6，
`tmp/p6-func/new_runtime.py`、`cop-table.txt`、`cinema-*-getters.txt` 保存静态读取方法与输出。
本轮为上述九个明确入口补充名称，并已对 `p4_text` 执行 `idb_save`，结果成功。

## P6-MIDI：音序器追溯与音色库（2026-11-14）

仅复用 `p6_media_runtime`，输入 `tmp/ida_media/Game_runtime.exe`；地址沿用此 IDB 的基址 0 记法。

| 地址 | 新名称 / 确认内容 |
| --- | --- |
| `D8290` | `MidiPlayer_SeekChaseNonNotes`；CC123，前向当前/后向0，跳 kind1/2，系统消息 kind8 延10ms |
| `D7A78` | 按毫秒查前驱事件游标；不一定是请求时刻本身 |
| `D8430` | `MidiPlayer_PauseAllNotesOff`；暂停音序后16通道CC123 |
| `D84D8` | `MidiPlayer_EmitScaledController`；原始CC表+270h、scale表+2270h，整数乘除100 |
| `D85D0` | `MidiPlayer_SetControllerScaleAllChannels`；给指定CC的16通道设置scale并重发 |
| `D8C2C` / `1C3C88` | `MidiPlayer_SendGmReset`；`F0 7E 7F 09 01 F7` |
| `19E1BC` | `MidiItem_PauseAndRememberPosition` |
| `19E478` | `MidiItem_SetVolumeViaCc7`；内部volume/100+100后调用D85D0(CC7) |
| `19E7E4` / `19E824` | `MidiManager_SelectPortName/Index`；manager+18h端口，0→mapper，换设备后seek |
| `178F18` case45 / `178EAE` | 系统 `@MidiPort` 名称setter/getter链 |

已为九个入口命名、关键四处注释，并成功 `idb_save` 到原 `Game_runtime.exe.i64`。
未新开会话。语义和驱动残态边界见 COMP-MIDI-01～05，原版听感交统一实机包 MIDI-M1～3。

### P6-VISUAL：五种图形组件、热量扩散与残像

只使用分配的`livemaker_runtime`（`tmp/Game_runtime.exe`）；以下明确入口已命名/注释，
`idb_save`成功写回`tmp/Game_runtime.exe.i64`，未打开新会话。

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

Hex-Rays把若干80位常量误当double；`tmp/p6-visual/vmt.py`用于只读PE/VMT地址核对，
手册转码及验收证据均在同一任务tmp目录。具体语义和未决外观见`design/particles.md`。

### P6-STEP4：两份不同运行时（2026-11-21）

`p6-step4-sample` 对应 v200 游戏的 VF 前缀；`p6-step4-modern` 对应 Cinema 原版的 VF 前缀。以下为 IDA VA；哈希与槽见 [p6-step4.md](p6-step4.md)。

| 数据库 | 位置 | 核对结果 |
|---|---|---|
| sample | `18BE50 / 18BEA4 / 18BDE0` | 写/读 counted caller 列表；pop 末项复制入工作对象再缩短列表。工作对象不自成一层。 |
| sample | `1943DC → 1942DC`；`130984 / 155C91` | TextIns Wait 字节决定下一帧是否推进；Mes 的 OnNotify setter 同步 TpWord 事件开关，正文处理独立检查该位。 |
| sample | `171620 / 17167x / 18C54F` | 按 sender、原生事件号查重，level=0 是待派发项；启动后有非零 level。 |
| sample | `17E887 → 23460`；`10C3E8`；`18E324 → 628B4` | PushVar 非空流复制从头到末尾，后续还要读普通 DB；外层 catch 显示通用错误。 |
| sample | `15AC1F / 15AD70..15AD84 / 15ADDD` | 历史变量展开查缓存，源表达式失败不贡献字符，不是读槽失败。 |
| modern | `118BEF / 117391`；`155230 → 14EEDC`；`1C307C` | 历史组增加四个四字节字段；按素材已有轨遍历属性覆盖；COP 类型表。 |
| sample | `132470 → 37CDC`；`16AB11..16AB6E → VMT+DC/E0` | Memo 的 ssVertical=2；左键参数减 `16BEF4/16C1A4` 计算的绝对原点，含父及 offset。 |
| sample | `1393FC / 1394B8 / 139B73`；`13A350..13A58A` | PrevMenu 按下结束旧动画，释放匹配才确认，同 sender SELECT 防重入；原生读槽恢复三张标志表，不恢复确认动画。 |
| sample | `62344 / 626B1` | VCL TMessageForm 创建无独立 HWND 的 TLabel 作为正文；枚举 Button 得不到它。 |
| sample | `1394A7 → 16AA54 → 16ABE2`；`16E96A / 1788D4` | PrevMenu 处理左键按下即清已锁存的 `+D5h`，即 `@LClick` getter 读的字节；无 down 回调也执行。否则正文 idle 抢先翻页，消息工具栏在 release 前禁用。 |

P6-STEP4B 第二轮：本轮 `idb_list` 为空，没有开新 worker。下列为同一份 sample PE 的只读静态查证，非本轮 IDA 在线标注：`135FB4/135FBC` 是 Cinema VMT+3C8/3CC 的 Repeat getter/setter（+D0）；`136718/1367DC` 序列化/恢复。声音 `1352ED…135349` 写 INDEX 和模式，`1354A8…135527` 应用 MUTE/REWIND、恢复目标位置与模式，`134818…134B39` 区分正常、淡入/淡出与停止。`1360A0…13617A` 的 Cinema hit 遍历普通具名子控件，跳过以字节1开头的内部轨，不能以背景 ignore=1 推断子菜单必不收鼠标。

F4 回传第三轮（同一 sample PE，只读；会话列表仍空）：type8 `TLiveImages` VMT `114184`，Idle getter/setter `126F40/126F58` 访问 `+180h`；写 `126E5A`，读 `126EF2`。`+17Ch` 是另一事件，不可混用；Button 的 +78h 虚方法另有实现。原版 `000000FD(29)` 的 113 号属性与此交叉确认。

### P6-STEP4C：标题与媒体（sample EXE，2026-11-22）

官方和 media 各 case 的 VF 前缀均为 `6ADBAC58…1598EF79`。指定 IDA 会话不存在（`idb_list` 为 0）；以下是同一 PE、同版 `live.dll` 的**只读离线反汇编**，未创建或修改 IDB。

| VA | 用途 |
|---|---|
| `12F1E0/12F1EA`, `156851..1568E7` | Mes/TTpWord 构造；抗锯齿级别3、分页开、alpha255、可改字体开 |
| `156C50..156CA4`, `156E02..156E90` | 检查 Word `+38` 后才比较累积高度与 `+14`，溢出时分出新页；`158C35` 直接从流读回此位 |
| `17EB2B`, `130520/130578/1309B4`, `12F920/12F97C/12F9AC` | 属性分派；抗锯齿取表 `1C4410=[0,3]`，alpha→Word `+5C`，文字速率→Mes `+F8` 和 Word `+7C`；可改字体、边色、阴影色 |
| `192C97..192CD9`, `1354A8..1354D0` | Flip 的 Delete 只遍历旧画面的子对象；读 Sound 时分别检查 `+4F`（静音）、`+4E`（回卷） |
| `134EC4→135664`, `1337FC→13453C` | Sound/Movie 设置音量转百分之一 dB；只有 Sound 的 `TMidiItem` (`199634`) 有另一分支 |
| `19CA20→live.dll:10002A40→100048B0` | Ogg setter 透传到缓冲区 `SetVolume`（`100048E0`, VMT `+3C`）；音量已是衰减值 |
| `19EB70→liveVideoSetVol(100023B0)`, `19F1BC→E55C0` | DirectShow 视频适配器传递 volume；WM 视频对象对属性 `0x13` 写同一转换值。不能套用现代 WMP 的 0–100 用户界面比例。 |

### P6-STEP4D：Memo 焦点与 v200 保存流

`cases/memo-restore/native/Verify.exe` 的运行时前缀和 `tmp/Game_runtime.exe` 相同（SHA-256 `6ADBAC58…1598EF79`）。以下是只读 PE/VMT 核对，无 IDA 会话。

| VA | 用途 |
|---|---|
| `16DF28 / 132320 / 132E8C` | VMT `+88h` 键盘 getter：普通控件（含 Button）读实例 `+A1h`；TLiveEdit/TLiveMemo 直接返回 1。 |
| `16D59D / 16D952` | 控件基类保存/载入直接访问 `+A1h` 原始字节，不经上述 getter。 |
| `132970 / 132ADC` | TLiveMemo 写/读，先基类，再暂停、正文、字体、样式、颜色、只读、对齐、通知和 IME。`132B38` 将正文送 `VMT+244h`；没有光标、选区或视口字段。 |
| `13257C / 132924→36F70` | 暂停反转后设置 VCL Enabled；只读 setter 对 EDIT 发送 `EM_SETREADONLY` (`CFh`)。 |
| `132E74→171198 / 171238 / 1712A9→132E90` | VCL 聚焦通知更新场景 `+964h` 活动控件，设置焦点时调用 Memo 的 `+680h`，可见且启用时聚焦底层窗口。 |
