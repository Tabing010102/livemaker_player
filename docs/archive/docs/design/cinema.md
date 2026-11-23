# LiveCinema / LiveMotion 时间轴（P4-CM）

日期：2026-11-14。实现：`LiveMaker.Core/Cinema/`。**Q3 的格式与普通组件动作播放语义已关闭**；P4-FX接共用转场光栅，P6-VISUAL已接粒子/火焰模拟与拖影，外观边界见 [particles.md](particles.md)。

## 1. API 与集成约定

```csharp
var document = LcmReader.Read(bytes); // LMT 使用 LmtReader，返回同一个模型
var timeline = new CinemaTimeline(document, source => GetImageMetadata(source));
var snapshot = timeline.EvaluateFrame(frame); // frame 是整数 60 Hz 单位
var cues = timeline.GetSoundEvents(previousFrame, frame); // (previousFrame, frame]
var motion = new MotionSource(timeline);
var replacement = motion.EvaluateFrame(frame, capturedHostXY, parentOrigin,
    repeat: false, kind: MotionHostKind.Image, hostPriority: priority);
```

- `CinemaTimeline` 构造时预计算前驱起点、后继存在标志、根节点和继承起值；支持前向引用，不用递归。
- `EvaluateFrame` 输出可见元素、活动声音包络和转场参数。结果无设备、文件系统、窗口或声音句柄。
- `Evaluate(TimeSpan)` 以原版 `Round(ms*60/1000)` 转帧，最近偶数舍入；需要精确边界的 VM/测试优先传整数帧。
- `CinemaImageInfo` 仅含资源帧尺寸、毫秒延时、帧原点。回调由 VFS/资源缓存适配器提供；路径保持原样，由宿主相对于 LCM/LMT 所在目录解析。
- 未提供元数据时仍能求值，图像返回第 0 帧且 `MetadataResolved=false`；元数据补齐后重新构造时间轴即可。解码失败应由资源层报告。
- `CinemaElement` 带原始 `TrackIndex`、链根、**Priority**、双缓冲 Surface、局部帧、变换、Blend、Clip、拖影参数及类型化内容。按优先级升序、同优先级按文件顺序输出。
- 图像包含 Source/FrameIndex/尺寸；文字保留 Text、字体名/大小/样式、颜色、TextMode 和抗锯齿参数；矩形输出宽高、颜色、边框；平铺另含范围、滚动和间隔。
- 粒子/火焰输出类型化参数、当前帧、范围/裁剪；`CinemaEffects`按链根调用共用模拟。保留的`UnimplementedReason`兼容字段为空。
- `CinemaPose.BlurSpan/BlurDelay` 是残像生成间隔/寿命（均为毫秒，P6-VISUAL补证）；`CinemaElement.Trail`给出旧pose和渐隐强度。`ExtensionValues`保留兼容别名。
- LCM 图像变换没有独立亮度通道。Pose 的 `NativeBrightness=255` 表示本目标运行时图像默认不修改（`124F44`、`12500C`），不是呈现器的加性亮度参数；不能把宿主 PR_BRIGHTNESS 再乘到动作内容上。手册称 -255 黑/255 白，但此样例运行时 `125150` 实际夹到 0–255，255 跳过亮度处理；这是版本/实现差异，宿主属性适配时须单独处理。
- 转场仅描述 Type/Source/参数、进度和两张 Surface；不是把每种效果伪装成淡入淡出。粒子、火焰、具体转场和拖影图像合成由呈现层实现。
- `Document.BackgroundColor` 由 Cinema 宿主决定如何清屏；`-1` 是无背景色。动作不会自行填满文档画布。

## 2. 已确认的原版规则

地址均为样例运行时 VA（ImageBase=`0x10000`）；本次只操作专用副本 `tmp/ida_cinema/Game_runtime.exe.i64`，会话 `p4_cinema`。

| 规则 | 直接证据 | 可信等级 |
| --- | --- | --- |
| <=106 的 Duration/Start/Period/重复起点乘 2，内部 60 Hz | `147820`、`14DAC8`；`1481B8` 用 `16.66666666666667` 换算 | 确认 |
| 起点是前驱起点+前驱时长，有前驱时忽略 AuthoredStart | `1472D4` | 确认 |
| 位置/缩放/旋转/Opacity/裁剪/拖影等起值取前驱的终值 | `1482A8`、`1482F4`、`1483FC`、`148478`、`148510`、`148558`、`1484A8`、`1484DC`；矩形 `14A77C`、`14AB20` | 确认 |
| 有后继的段，插值 count=Duration+1；无后继 count=Duration | `147608`、`1473C0`、`14749C` 汇编 | 确认 |
| 可见区间为 `[start,start+duration)` | `148630`、`14994C`、`14AD4C` | 确认 |
| 容器结束为各段 end 的最大值；非循环停在 duration-1 | `14DAC8`、`1361B4`、`171858`；手册 graphic.html PR_REPEAT | 确认 |
| Parameter 是 PR_PRIORITY；Order 不是运行时绘制优先级 | `149318→12517C` 参数 `+24→arg_50→16A8D8`；`17FEC4` case `0xC` 是 PR_PRIORITY | 确认 |
| Flag0/1 是水平/垂直翻转，Flag2 反选双缓冲 Surface | `149318` 中 `+28/+29→VMT+772/+780`；`148B6C`；属性 setter | 确认 |
| 四个扩展整数是 BlurSpan 起终、BlurDelay 起终，不是额外 XY | `1484A8/1484CC/1484DC/148500`，`149494..1494A8`，`1810F3..181111` 的 PR_BLURSPAN/PR_BLURDELAY | 确认 |
| 矩形独立插值左上与含端点的右下坐标，再还原宽高；颜色分 RGB 通道插值 | `14AD4C` | 确认 |
| 裁剪宽或高 <=0 时取消裁剪 | `148630`、`14AD4C` | 确认 |
| 旋转用度，输出不归一化到 0–360；读取器原 OpacityCurve 实为旋转曲线 | `148468→+140`，`1489D2..148A14`；Opacity 在 `148A84` 明确传曲线 0 | 确认 |
| 稀有轨字段与公共变换的组合 | 各读取器/更新器静态交叉；只有合成数据 | 较可信 |

### 插值公式与取整

设 `n=duration+(有后继?1:0)`、`t=frame-start`、起终值 `a,b`。先处理 `t=0→a`、`t=n-1→b`。

- 曲线 0，整数：`a + trunc(t*(b-a)/(n-1))`；除法向零截断。
- 曲线 0，浮点：`a + t*(b-a)/n`。**分母确实不是 n-1**，不能共用一个标准 lerp。
- 曲线 1：`b - sin((n-t-1)*π/(2*n))*(b-a)`。
- 曲线 2（及其它非 0/1 字节）：`a + sin(t*π/(2*n))*(b-a)`。
- 正弦分支的整数先对增量 RoundToEven，再加减。`12AC4` 是 `fsin`，`12AF0` 是 `fistp`，`147490` 的 80 位常量为 π/2；Hex-Rays 把常量误显示成巨大负数，不可照抄其浮点伪代码。
- Duration=1 时起点优先，得到 a。Duration<=0 的无资源空段不参与绘制。本实现扩大乘法中间值避免原版 i32 溢出；不是复现溢出缺陷。
- 原版这些函数没有独立的“阶跃曲线”枚举；单帧段、相邻段的属性/资源更换自然形成阶跃。

### Opacity 与加算

`148A15..148A9B`（矩形相同）在插值**之前**把起点/终点各自的 0 换成 255；Opacity 始终线性整数插值，随后负值 `v` 映射成 `256-v`。

渲染路径 `123614`：小于 255 是普通半透明，等于 255 是不透明，大于 255 传给加算方法，强度是 `nativeAlpha-256`。

- raw=0 的关键点不是透明；样例用 1 表示近透明。
- -100 得到 nativeAlpha=356、加算强度 100。
- 600 得到加算强度 **344**，不在 Core 夹成 255、也不转 byte。
- 原版到加算后端的整数传值已确认；超范围强度的逐像素舍入/饱和，尚未与 DirectDraw/`live.dll` 动态逐像素对照。测试 CPU 合成采用 RGB 饱和加算，是证据可视化，不宣称覆盖所有原版后端差异。

两份白闪的实际 Alpha 序列（包括继承及 0 默认规则）：

- 6 帧：`1,128,255,255,255,1`。
- 12 帧：`1,85,170,255,255,255,255,255,255,255,128,1`。

不能从磁盘 `255→0` 推断第二段在渐隐；实际渐隐发生在第三段。

### 图像 Period

`1490D4` 加载 GAL 后累加各帧延时，覆盖运行时 `+16` 的 Period；原 Duration<=0 时也取该总长。`1481B8` 把 GAL 毫秒延时转换为最近偶数的 60 Hz 帧数，0 改成 1。`147270` 在这个周期内选择帧。

所以 Period 是**图像内部动画周期的序列化缓存**，不是属性包络的循环次数。替换动画资源后要用新资源元数据，不按旧 Period 缩放包络。每段的图像局部计时从 0 开始。

## 3. 循环、时钟与声音

- 容器头 Parameter 是重复起始帧；文档提供 `RepeatStartFrame`，越界/负值在本实现回退 0。
- 无状态 `EvaluateFrame(t, repeat:true)` 采用逐帧推进的无限时间轴：第一次播放 `[0,D)`，以后重复 `[S,D)`。
- **原版大步跳时存在不同结果**：普通 Cinema `1362E7..136331` 与组件动作 `171858` 在越界时用 `min(frame % D + S, D-1)`，然后把时钟重设到该帧。`CinemaPlayback.Advance` 保留此行为；随机访问 API 则明确采用与步长无关的时间轴约定。S=0 时两者等价。
- `CinemaPlayback` 不读实时时钟。Paused 不推进，Seek 清除完成标志；VM 在 `IsComplete` 的 false→true 边沿派发 ONPLAYEND。Cinema 的原版事件路径在 `1362B1..1362CD`；组件动作完成由 `171858` 返回值上报。
- 粒子内部动作另有 `12B434` 的绝对时钟 `% (D-S)+S` 规则，尚未模拟粒子生命周期，不能拿它替代普通组件规则。
- `GetSoundEvents(after,through)` 使用 `(after,through]`，首次传 -1 收到 frame 0；快进跨越短音轨也能收到 Start/Stop。返回惰性序列，避免把无限循环事件一次性装进内存。
- 声音链共享根声音，后继只改变音量/声像包络，不逐段重启（`14CF00`、`14CEDC`、`14D100`）。事件携带根索引及音源内 PositionFrames；循环到链中部时用该偏移恢复。
- 活动声音截止于 `min(track.end, movie.duration-1)`，因而最终静止帧静音；见 `14D152..14D16E`。声音自身实际长度和格式内循环点交由 AudioHost。
- Volume 保留原生 0–1000 单位；<=107 的磁盘值先做整数 `/10+1000`。Pan 保留原整数。Cinema 宿主总音量按手册 `(轨音量*宿主音量)/1000` 在混音适配器应用。
- 本实现不复现原版“与音频设备播放位置偏差超过 3000ms 才 seek”的设备纠偏（`14D100`）；确定性混音器用传入的位置即可。

## 4. 动作文件作为组件源：Q3 结论

动作与电影共用轨道求值，但动作写入的是**同一个宿主组件**（`149318`、`14AD4C`、`14BF3C` 的 manager `+73` 分支），不是为各段创建可视子节点：

1. 同时活动的轨按文件顺序写入，后写者胜出；`MotionSource` 返回最后写入状态。段间空隙与非循环结束保留最近一次写入状态。重复区间开头为空时保持上一周期的最终状态，而非退回只在片头出现过的轨道。
2. AnchorEnabled=true 时位置为 `轨位置 + capturedHostXY - document.Anchor`；false 时使用轨绝对本地位置。父组件平移在之后加一次。`1479AC`、`171858` 同时表明，宿主显式移动时应刷新 capturedHostXY；不要把上一帧动作造成的位移再次当作新的基准。
3. 动作沿用宿主优先级（manager `+88`），不像独立 Cinema 使用轨道 Parameter。`MotionSource` 的 hostPriority 参数表达这点。
4. 宿主自身被忽略的属性按官方手册区分：

| 宿主 | 动作拥有的属性（不重复合成宿主值） |
| --- | --- |
| Image | 缩放、翻转、Alpha、中心、裁剪、旋转、亮度、帧索引、缩放坐标 |
| Button | 同 Image，但手册不列帧索引 |
| Box | 宽高、颜色/边框、Alpha、中心、裁剪 |
| Text | 缩放、Alpha、中心、裁剪、字体/颜色/抗锯齿、旋转、文本、对齐、缩放坐标 |
| Tile | 宽高、缩放、翻转、滚动、Alpha、裁剪、亮度、间隔 |

出处：官方 `graphic.html`、`interface.html`、`text.html` PR_SOURCE；可信等级：确认。`GetOwnedProperties` 返回可直接供 VM 属性合成使用的掩码。父子树、可见性和事件仍由宿主维护。

## 5. 验证与范围

- 样例 **12 LCM + 2 LMT**：3,923 个逐帧取样（含每文件完成边界），5,193 个元素状态。
- 官方 **15 LCM + 6 LMT**：6,225 个逐帧取样，23,995 个元素状态。所有引用 GAL 元数据解析成功；额外取样循环/完成，检查跨周期声音事件。
- 总计 **35 文件、10,148 次逐帧求值**。这证明覆盖真实语料与数值稳定性，不等于原版完整画面差分。
- 单元测试覆盖整数/浮点曲线差异、前向前驱、起值继承、有后继的端点规则、循环起点、大步时钟、0/负/600 Opacity、资源帧周期、动作锚点/空隙/写入顺序、音轨区间、矩形颜色/裁剪、平铺、文字、粒子/火焰参数和拖影字段。
- 测试专用 CPU 合成器验证真实白闪每帧中心像素、官方按钮加算起点/不透明终点、合成矩形的颜色端点；PNG 与 JSON 清单写到本 worktree 的 `tmp/cinema/`，不入库。已人工读取代表图像确认灰白闪与按钮/矩形输出。
- 最终全解决方案 `dotnet build`：0 警告、0 错误。三个资源变量齐全的 `dotnet test`：225 通过、2 跳过（GPU、SoundFont）；资源变量全部移除：199 通过、28 跳过。Cinema 的 20 个测试全部通过。
- **未运行原版游戏或桌面自动化**。后续若需要像素精确的加算超范围、转场或拖影对照，先安排原版受控实验。

复现命令（PowerShell，三个资源环境变量按 AGENTS.md 设置）：

```powershell
dotnet test --project tests/LiveMaker.Tests -- --filter-namespace 'LiveMaker.Tests.Cinema'
dotnet build
dotnet test
```

未设置资源变量时，外部语料与真实图像测试动态跳过；合成测试继续运行。

## 6. VM / Player 接入（P4-CMINT，2026-11-14）

### 组件、属性与声音

- `SceneObject.Cinema` 保存 `SceneCinema`：共享不可变 Timeline、独立 Playback、当前 Snapshot、MotionState、捕获锚点和声音句柄。
  `PR_SOURCE` 按文件签名识别 LCM/LMT，独立 Cinema 指令与 ImgNew 等组件共用加载入口。清空、替换或删除源会停止旧音轨。
- `LmVm.Cinema.cs` 在 `Update(now)` 中推进；只使用传入的虚拟毫秒。Cinema 的 `PR_INDEX` / `PR_COUNT` 是 60 Hz 帧，
  `PR_PLAYING` 由完成与暂停状态得到；Index 写入会 seek，MediaPlay 回到片头。源图的 GAL 延时用于内部帧选择。
- Motion 使用宿主本地锚点，每次脚本显式写 LEFT 或 TOP 只刷新对应轴；逐帧写回的坐标不会累计成新的锚点。
  拥有的 Alpha、缩放、中心、裁剪等不再叠乘宿主原值。角度求值用度，属性 getter 写回 ANGLE 的 256/周和 FLOATANGLE 的弧度。
- 非循环保持末帧；结束边沿只派发一次 ONPLAYEND。AUTOSCRAP 则删除且不派发；循环不派发结束。
  PAUSED 停组件活动，ANIPAUSED 只停媒体时钟。Cabinet 重挂钩即时暂停声音，加载后补偿媒体时间基准。
- 声音按根轨唯一命名，交给 `IAudioHost`，路径相对于容器。起止事件跨过短轨也不丢失；音量为轨音量×宿主音量/1000000，
  Pan 在接口边界除以 10000。循环使用 Playback 的原版大步规则，跨循环停止旧音轨并恢复当前偏移。
  大步跳过的完整循环不会逐一播放音效；这是实时宿主的有界事件补发策略，不改变最终状态。
- MovieStop 的零时长删除立即停止音轨；有时长时在截止点删除，并把音轨淡出交给 IAudioHost。Cinema 画布本身不做额外透明淡出。

### 呈现

- `ScenePresenter.Cinema.cs` 将图像、文字、矩形（含边框）、平铺转成 PresentationList。图像使用已选择的资源帧；
  变换包括缩放、翻转、绕中心旋转与父级平移；保持轨道优先级及组件所在表/裏。
- PresentationItem 增加逻辑仿射变换和非 byte Alpha；GPU shader 将加算强度乘在 RGB 上，600 的强度 344 不夹成 255。
  隐藏窗口像素测试覆盖此值、旋转、平铺间隔、边框和文字。
- `CinemaSnapshot.PrimarySurface` 明确当前内部表面。活动转场生成 `CinemaTransitionItem`，保留原类型、Source、两个参数与 Reverse。
   P4-FX使用与Flip共用的0–38号效果、FADE位移、灰度图平铺和Reverse；使用预乘中间层，避免透明图层二次变暗或泄漏背后的画面。
   几何公式为播放器策略，详见 [`effects.md`](effects.md)；未知编号记 `unimpl:cinema-render wipe:*` 并淡入。
   亮度统一0…255/255中性，普通Cinema可减光；Motion拥有亮度时不叠乘宿主属性，元素默认255。
- P6-VISUAL补齐粒子批量绘制、火焰纹理增量更新及拖影历史叠加；不再报告上述三类`cinema-render`缺口。文字的 TextMode、FontParameter、抗锯齿特有规则
  仍保留在模型，当前字体后端采用自身排版/抗锯齿，没有宣称与原版逐像素等价。

### 标题流程的必要补接

mes-control 的标题链还依赖预览菜单：PR_COUNT 必须返回项目数，ONSELECT 是点击，ONPLAYEND 是确认图播放完成。
确认图实际为 `.lmt`，由同一 SceneCinema 驱动；普通 GAL 以各帧延时推进。此处只实现确认图完成链，完整悬停/离开/组状态动画留给组件任务。
修正事件 Exit 的调度让出条件，防止每帧 ONIDLE 返回后反复抢占而使已满足条件的根 Wait 永远得不到执行。
默认 trace 现可从项目入口选“はじめから”，无需直接跳到第一场景。

### 存读档与 main 合并

已合并 `main b738b38`（P4-SAVEINT）。BACKSURFACE/FRONTSURFACE 以 SceneGraph 常量为唯一运行时来源，
保留 `"\x02"` 作为旧播放器后台别名；原生 `"\x01"` 始终归裏。合并保留 Cabinet 的输入/计时冻结及空柜回收。
`LmVm.CinemaSave.cs` 接入源生成的存档扩展，保存亚帧时钟、当前帧、完成/循环标志、锚点和音轨游标；
预览确认图也保存选择、进度与完成状态。读档不重新派发完成事件或已跨越的声音事件，活动声音从当前偏移恢复。
原生 Cinema 的已确认 Index 字段同时写入当前帧；其它精确状态使用播放器扩展，原版互通边界沿用 `save.md`。
四组新 VM 续行测试比较保存前后和后续更新指纹，覆盖中途、终态、循环及 Cabinet 冻结。
修正续行指纹的非 Timer 对象 TimerRemaining：该无意义字段固定为0，避免 Cabinet 自身在恢复前后产生时钟差异。

### 证据与复现

证据全部写入工作区 `tmp/p4-cmint/`（测试支持 `LM_TEST_OUTPUT` 指定输出根），不随 worktree 删除：

- `sample-cinema/occurrences.json` 记录真实 CREATECG 出处：白闪 `00000347.lsb` 指令 37，地图 `00000B6A.lsb` 指令 685。
  测试从正常启动进入首句对话，再把上述原始参数交给游戏自己的 ONNOTIFY 脚本，保留原有场景和图层。
  这是**真实事件重放**的集成实验，不声称已经沿剧情自然走到这些后期场景。
- `白フラッシュ0010秒-0000..0005.png`：六帧，Alpha `1,128,255,255,255,1`；中间帧顶部像素断言为白色。
  `侵攻図01-0000/0012/0024/0036/0048.png`：地图平移动画；两组 JSON 记录时钟、源、帧号和组件。
- `mes-control/timeline-*.png`：1 / 2.5 / 5 / 10 / 18 秒；标题 Demo 在不自动点击期间自然完成。
  `title.png` 为菜单，`page-001.png` 为「ああ眠いだるい」；`result.json` 记录选择和文字像素。
- `cinema-gpu/` 为合成像素回归；`player-acceptance/` 重跑样例标题、首句与翻页，覆盖修正表/裏之后的 Flip。
- 未启动原版游戏，未使用桌面自动化；所有 GPU 测试使用可自动退出的隐藏窗口。

```powershell
dotnet run --project src/LiveMaker.Cli -- trace '<workspace>/tmp/official/mes-control/runimage' --show-text
dotnet run --project src/LiveMaker.Player -- '<workspace>/tmp/official/mes-control/runimage' `
  --hidden --virtual-time --auto-click --auto-click-after-ms 20000 --no-audio `
  --capture-times 1000,2500,5000,10000,18000 --exit-after-pages 1 --exit-ms 40000 `
  --capture-dir '<workspace>/tmp/p4-cmint/mes-control'
```

### 合并后的验收结果

合并基线为 `main b738b38`。日志在同一证据根：

| 命令 / 条件 | 结果 |
| --- | --- |
| `dotnet build` | 0 警告、0 错误（`build.log`） |
| 三个资源变量 + `LM_GPU_TESTS=1` + `LM_SOUNDFONT=.../GeneralUser-GS-1.471.sf2`，`dotnet test --no-build` | **328 通过、0 跳过、0 失败**（`test-all.log`） |
| 上述五个变量全部移除，`dotnet test --no-build` | **282 通过、46 跳过、0 失败**（`test-no-resources.log`） |
| mes-control 默认 trace（只指定 `--show-text` / 独立 `--save-dir`） | 20,000 指令、23 页、0 异常、0 预算疑似循环；9,696 ms 到首句（`mes-trace.log`） |
| 隐藏 Player 的延后点击验收 | 标题自然播放、选择“はじめから”、28,096 ms 到首句；窗口自动退出 |
| `git diff --check` | 通过 |

默认 trace 仍报告既有 FormatHist、无头音频淡出和全局 wipe4；不再报告 LCM/LMT timeline 缺口。
