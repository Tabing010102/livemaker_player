# 图像、时间轴、音频与视频地标

[目标身份与地址约定](../ida-landmarks.md)；未特别注明均为样例 EXE 的 VA。名称用于定位；含「候选」「未核」的条目不是原生语义保证。

## 格式读取

LCM/LMT（共享）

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

GAL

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

LPM

| 地址 | 新名称 |
| --- | --- |
| `10D3C8` | `TLivePrevImage_LoadXml` |
| `10DB74` | `TLivePrevImage_LoadBinary` |
| `10E180` | `TLivePrevImages_LoadXmlOrBinary` |
| `10E490` | `TLivePrevImages_LoadBinary` |

## Cinema/Motion 求值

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

`136292` 的 AUTOSCRAP 跳过 `1362CD` 的 id43 通知，`1362D2` 置完成 latch；`171858` 保持 duration−1。

## Sound / MIDI

| 样例 VA | 用途 |
|---|---|
| `134F2C` | `TLiveSound_GetCount_FromMediaLength`：VMT +960，转媒体 VMT +40 |
| `135204` | `TLiveSound_GetIndex_FromMediaPosition`：VMT +952，转媒体 VMT +32 |
| `135218` | `TLiveSound_SetIndex_Seek`：转媒体 VMT +36 |
| `13524C` | `TLiveSound_GetComponentType_17` |
| `19CF04` | `TOggWaveItem_GetPositionMilliseconds`：字节位置 / 字节率 ×1000，取整 |

按媒体类找 getter：TOggItem VMT `199308`，Index `19C97C`、Count `19C96C` 委托 DLL；TOggWaveItem VMT `199410` 和 TMidiItem VMT `199634` 分别走下表软件流/事件时钟。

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

| VA | 名称/语义 |
| --- | --- |
| `D7560` | `MidiPlayer_CreateWithEmptyLoops`，+238分配TLoops |
| `D7854` | `MidiPlayer_LoadAndInitializeVolume`，清Loops，若无CC7则在首note前插零时刻16通道CC7 |
| `D7AD4` | `MidiPlayer_UpdateRepeatFromFirstEvent`，普通repeat走首事件，另有LoopList查询 |
| `19E114→D8290`、`D7BC7..D7BFC` | MidiItem 启播/seek；Update 内普通循环块执行 all-notes-off、游标清零、位置取首事件时间。 |
| `D77CC` | `MidiPlayer_AllNotesOff`，16通道CC123 |
| `D7A40/D7E88` | `MidiPlayer_ResetLoopFlags/CheckLoopList`，只改已有项active/游标 |
| `D7D40` | `MidiPlayer_DispatchEvent`，所有CC走状态表和D84D8，没有CC111特判 |
| `D8698/D86F4` | `TLoops_ClearItems/GetItem`，getter交叉引用仅clear/reset/check，无添加入口 |

MIDI+238完整引用：D75B4构造、D7791销毁、D78A3清空、D7A4D/D7A5E重置、D7E92查询。
加载事件路径D65A0为所有SMF事件建项，D6D28按tick/顺序排序；D6C74插入的新项不复制原note时间。
原生loop起点与设备CC123确认；Sound所有历史版本和离线PCM波形不据此泛化。

MIDI 以下地址沿 `p6_media_runtime` 记录的地址写法（原记录注明该 IDB 基址为 0；按函数/字节交叉核对，不对其它目标自动重定位）：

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

DLL RepeatPos：`1000339F` 清零、`100029CC` setter，`10003E7A/10004012/1000418F` 据此 seek。静态检查的类范围为 `100027E0..10004BE0`，不能由该范围无标签常量推断所有解码器都不读标签。

## Movie 与流式读取（注意 EXE / DLL）

| 目标 / VA | 核实内容 |
|---|---|
| sample `198104 → 197268` | 流式文件入口；`19729D..1972A4`分流压缩方法2/3与其它方法 |
| sample `1972ED / 197324` | 构造TScramble流（句柄/文件路径形式） |
| sample `197370 / 1973A4` | 构造原始range/file流；该接口不解zlib，与完整entry解码接口不同 |

| 模块 / VA | 核实内容 |
|---|---|
| EXE `191C3C → 132EF0 / 133A9C` | Movie创建TLiveVideo并启动播放状态；SOURCE setter为133004 |
| EXE `133B17 → 19F574` | 按UseWMP选择TDsVideoItem(19E918)或TWmVideoItem(19ECB8) |
| EXE `1B45C4 / 1B4662..1B4674` | INI Video/UseWMP读取；与官方game.ini回退说明一致 |
| DLL `10002070 → 10005AC0` | liveVidmanAdd按合成/overlay选择10005EF0/10007410 |
| DLL `100063F1 / 1000776D` | CoCreateInstance(FilterGraph, IGraphBuilder)；离线IAT/GUID核实DirectShow |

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

| 模块 / VA | 核实内容 |
| --- | --- |
| DLL `10002070 → 10005AC0` | liveVidmanAdd，根据参数选择 `10005EF0` / `10007410` 两种实现 |
| DLL `1003D5E4` / `1003D76C` | 两套视频 vtable；+32/+36 分别是 duration/position |
| DLL `10006BB0` / `10006C30` | 第一种视频实现：IMediaSeeking GetTimeFormat 为 MEDIA_TIME 时，长度/位置除以 10000 |
| DLL `10008110` / `10008190` | 第二种视频实现同样将 100ns 转毫秒；底层字段分别为 this+74 / this+139 的接口指针 |

| VA | 用途 |
|---|---|
| `192C97..192CD9`, `1354A8..1354D0` | Flip 的 Delete 只遍历旧画面的子对象；读 Sound 时分别检查 `+4F`（静音）、`+4E`（回卷） |
| `134EC4→135664`, `1337FC→13453C` | Sound/Movie 设置音量转百分之一 dB；只有 Sound 的 `TMidiItem` (`199634`) 有另一分支 |
| `19CA20→live.dll:10002A40→100048B0` | Ogg setter 透传到缓冲区 `SetVolume`（`100048E0`, VMT `+3C`）；音量已是衰减值 |
| `19EB70→liveVideoSetVol(100023B0)`, `19F1BC→E55C0` | DirectShow 视频适配器传递 volume；WM 视频对象对属性 `0x13` 写同一转换值。不能套用现代 WMP 的 0–100 用户界面比例。 |

样例 `191DA4/191F54/191FA4`：MovieStop 执行/等待/存参；通过 `1707F8` 等对象从项目表消失。静态 WMV 建图路径已确认，挂起的具体调用未证。[影片设计](../../design/video.md)。

**官方新版 EXE（RJ01017228 的 `4H29.exe`），VA，非样例地址：**

| VA | 媒体渐停 |
|---|---|
| `19A8B0 / 19AA60` | MovieStop：正时间对 mode 0/1 写 DELAY、置 mode 3；Wait 查询保存的对象指针而非原名称。 |
| `114634`、`1149FC..114A4F` | Sound 创建 `TLiveMixerFadeout` 并转交媒体引用和时长，然后对自身 SetName(`\x01SCRAP_` + 原名)；同名冲突按 `172A00` 淘汰旧者。 |
| `116478..1164BB` | Movie 使用同一 fade 对象，但清自身媒体指针，不改对象名。 |
| `114288`、`1143A4`、`114B94` | 首次对象更新取媒体 VMT +14h 的**当前**衰减（Ogg `1A5E18`）并记当前 ms；随后每次更新以经过 ms 求值、写媒体 +1Ch（Ogg `1A5E28`）；到期返回完成，Sound 请求销毁。没有单独固定步数。 |
| `1141F0` (`114218..114246`)、`1154F0 / 116BB0` | 下降时非 MIDI 使用 `(−10000−h)/2`，整数向零取整后按 `elapsed/duration` 插到 `h` 上；到期直接停而非播放终值。MIDI 不除 2，CC7 路径独立。普通 Sound/Movie 的 h 是 COMP-STEP4C 的百分之一 dB。 |
