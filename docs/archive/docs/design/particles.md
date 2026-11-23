# 图形组件与程序化特效（P6-VISUAL）

日期：2026-11-14。实现位于 `Core/Vm/Components/`、`Core/Cinema/CinemaEffects.cs`、
`Player/ScenePresenter.Visual.cs` 和 `PresentationRenderer.Wave.cs`。
五条指令均进入真实组件分派；Cinema 粒子/火焰有模拟结果，图像拖影有历史采样。
外观采用确定性重实现，原版像素对照仍交用户的统一实机包。

## 1. 语义依据及属性

第一来源是 CP932 官方 `graphic.html`、`interface.html`；第二来源为指定 `livemaker_runtime`
的类 VMT、getter、更新器和原生保存器。地址使用 ImageBase=`0x10000`。
属性表中的数值是表达式运行时编号，LSB 的 `PropertyType`（含 `PR_NONE`）须加一。

| 组件 | 原生 LT | 专用属性（运行时编号）与单位 |
|---|---:|---|
| ParticleNew | 14 | SOURCE=2：GAL/普通图或 LMT；WIDTH/HEIGHT=5/6：模拟区域像素；DELAY=26：发射间隔毫秒；INDEX=44：预运行毫秒；APPEARX/Y=92/93：区域内发射坐标；PARTMOTION=94：0–4；PARAM/2/3=95/96/102：实数；DURATION=120：停止发射期限毫秒，0不限 |
| FireNew | 6 | POWER=89：0–255，手册建议0–220；ORIGWIDTH/HEIGHT=90/91：模拟缓冲像素；ZOOMX/Y 或 FLOATZOOMX/Y：显示比例 |
| MemoNew | 11 | TEXT=50：多行字符串；READONLY=98：禁止编辑但允许选择/复制；字体/字号/颜色、COLOR、HALIGN、IMEMODE 使用现有控件属性 |
| MapImgNew | 18 | SOURCE=2：循环动画；HOVERSOURCE=83：热区悬停图；MAPSOURCE=106：命名几何区域文件；AUTOSCRAP=71/RCLICKSCRAP=73：确认/取消后销毁 |
| WaveNew | 19 | AMP=107：水平位移幅度像素；WAVELEN=108：纵向一个波长的像素数；DELAY=26：完整周期毫秒；作用于子组件组成的图层 |

共有 LEFT/TOP、父节点、优先级、可见、PAUSED/ANIPAUSED 和裁剪沿用场景树。
Alpha 使用 0–255 普通混合、256–511 加算。粒子使用 LMT 时其图像变换/Alpha 由动作拥有。
ANGLE=31 为256/周；FLOATANGLE=167 为弧度；缩放整数256/实数1为等倍。
粒子没有独立的“通用重力”“每粒子寿命”“最大数量”PR 属性，不能把这些凭空加到原生枚举。

已查默认：Wave 构造 `12A42C` 明确 AMP=10、WAVELEN=200、DELAY=2000；Fire 构造
`129724` 明确 POWER=1、初始8×8后端缓冲。粒子模式/三参数/发射位置初始化为0。
其它共用默认沿用现有 SceneObject；尤其无尺寸 Fire/Memo 的原版 getter、VCL 字体及 IME 默认
仍由 kit defaults/17 确认，后端8×8最小纹理不应视为所有版本原生尺寸默认的证明。

### 粒子模式

| 模式 | 参数1 | 参数2 | 参数3 | 当前实现 |
|---|---|---|---|---|
| NONE=0 | — | — | — | 停止新发射，现有粒子继续运动 |
| SNOW=1 | 每运动步下落像素，常用1–2 | 横摆幅，常用0–5 | 可选摆幅上界 | 正弦摆动与线性下落，越过区域底部消亡 |
| STAR=2 | 初始半径，常用0–50 | 每步半径倍率，常用1.01–1.2 | 角速度，常用−3…3 | 随机方向、指数扩散与旋转，离开区域外接范围消亡 |
| FLUFF=3 | 二次上升系数，常用0.005–0.02 | 水平速度下界 | 水平速度上界 | 随机水平漂移与二次上升，越过侧/顶边消亡 |
| TWISTER=4 | 上升速度，常用0.5–3 | 宽度 | 旋转速度，常用0.05–0.2 | 正弦旋转、0.5–1缩放、−1000…1000深度排序，越过顶部消亡 |

`12BA64` 验证 DELAY、APPEARX、APPEARY 是保留的 LiveParser，在每次发射时重新求值，
最小间隔2ms；源码 `Random(...)` 不会在创建时冻结。修改对应属性后使用新标量。
`12BCA8` 验证 DURATION 到期先停止发射，池为空后移除发射器；没有虚构 ONPLAYEND 事件。
正常 ONIDLE/鼠标/键盘事件使用共用事件队列。
`12BED0/12BED8`补证INDEX读写的是预运行配置，不是不断增长的计时器；首次更新消费该值，
已开始之后改INDEX不会立即seek。精确模拟年龄保存在Visual状态中。

模拟以粒子出生时间和60Hz年龄计算；相同参数及种子在不同宿主帧分割下结果相同。
GAL 多帧按原延时选帧，非重复动画结束可消亡；静态图由运动边界决定寿命。
LMT 使用共用 MotionSource，保持每粒子独立年龄。连续参数变化只影响新发射粒子的初值。
Cinema的图像重复位为false时，LMT源结束移除粒子；重复时采用`12B434`的绝对帧取模规则，
`frame % (duration - repeatStart) + repeatStart`，和普通Cinema大步规则分开。
原版 x87 的随机初相位/速度扰动、STAR 半径阈值和 TWISTER 大步行为尚未逐像素校准；
这些数值近似明确属于播放器策略，不能由现有合成图声称与原版逐点相同。

### 随机源

`12CC4/12CDC` 确认 `RandSeed = RandSeed * 134775813 + 1`（u32溢出）；整数为乘范围的高32位，
实数除以2³²。随机状态全局地址 `1C6044`。原版进程初始化种子没有稳定的外部共享接口。
播放器对每个特效从 VM `RandomState` 和对象 Order 派生独立 LCG，并把状态持久化；
发射表达式的 Random 仍走 VM 已有流。这样视觉不消费原有剧情随机序列，样例 trace 保持稳定。

## 2. 火焰

`129A58` 是40ms更新门；`129B5C` 创建冷却图（Random(9)）和循环索引；`129CA8` 是
原地热量扩散：本像素、下行左右像素、下两行中间像素求和，经1024项表映射后减冷却。
下方四行补254；冷却场纵向循环，每8行再横移；低热量夹到16。
`1297F4/129EF0` 的80位常量已按原始字节复核：

```text
d = (128 - Power) / 128 * 1.2825 + 4.2175
LUT[i] = min(254, RoundToEven(i / (d - 0.05 * ((1023 - i) / 1023)^3)))
```

不要抄 Hex-Rays 显示的巨大负浮点数。当前调色板按原32位表的九个锚点插值，冷色透明，
呈暗红→橙→浅黄；**调色板及透明色阈值是近似**。原版表为 `1C4E60→1BBDCC`，
15/16位另有表。GPU 使用同一个 RGBA 对象和同一纹理，revision 变化才 `UpdateTexture`。
原构造器先用4.5建立初表，当前首帧统一按PR_POWER公式重建；没有显式Power的默认创建路径
外观仍需slot17/VIS-M1确认，不把这一路的默认色焰强度宣称为精确匹配。

## 3. MapImg、Memo、Wave

- `128558` 读取 MapImg 的二进制地图：i32数量；各项为长度前缀名字、u8形状；
  0矩形/1椭圆后接四个i32边界，右/下端包含（GDI调用加1）；其它形状为i32点数、XY点对，
  使用非零绕数填充。名字按游戏编码，不以文件扩展名猜格式。
- 正常图循环播放；悬停图只覆盖当前几何热区。按原文件顺序定位区域，触发 MAPIN/MAPOUT，
  SELECT 的参数为名字/零基序号，同时写 `@SelStr/@SelIndex`。右键取消写−1；自动销毁即时移除。
- Memo 与 Edit 共用 Unicode 编辑/焦点/IME 通道；支持 CRLF、换行、选区、上下行与行首/尾、
  粘贴、只读、换行排版和滚动。原版使用 VCL TMemo（`132470`），本项目自己绘制，
  不承诺 Win32 原生边框、滚动条、行高和候选条外观相同。
- Wave 是子树离屏合成后按输出行作水平正弦偏移（`12A724` 行偏移数组），不是另一种 Flip。
  每层只分配一个复用的离屏面，嵌套层按从内到外准备；无活动层时释放。
  Wave本身使用共有鼠标事件，子控件命中及编辑caret点选逆变换相同的行偏移。

## 4. Cinema / 拖影

Cinema 粒子/火焰用同一 ParticleSimulation/FireSimulation；按链根保留状态。
前驱终值继承、区域/坐标/参数/Alpha 插值和资源帧来自 CinemaTimeline；每60Hz步推进，
seek/循环倒退重建确定性模拟。命名片段写时复制继续使用 P6-FUNC 的 CinemaClipProperties，
对象的修改记录与模拟状态同时保存。

火焰四个double为 **128=X起、136=Y起、144=X终、152=Y终**，getter `150048/150094/1500E0`
交叉确认；已同步更正 P6-FUNC 的 COP_ZOOM 字段映射。

**重要补正：BLURSPAN(163) 是发射残像的间隔毫秒；BLURDELAY(164) 是残像寿命毫秒。**
`1810FC/181111→124E78/124F2C` setter 与 `124A24→121F9C→1220A8` 更新链确认。
残像初始强度为宿主一半，线性渐隐；加算保留256模式偏置。
kit `8/40` 表示约8ms一个残像、存活40ms，不能当作“保留8ms、每40ms采样”。
Cinema 随机访问从过去的轨段重求 pose，Motion 加一次捕获锚点；普通 ImgNew 保存已观察到的历史 pose。
后者按宿主实际更新采样，粗步长下不会补造未经 VM 求值的历史位置。

## 5. 保存、预算与证据范围

- 原生类型6/11/14/18/19沿用 SaveSceneCodec；已核对的属性和粒子三个 Parser 映射到原生字段。
  名为 `Native_404`（火焰）和 `Native_354`（MapImg）的历史 schema 字段按流顺序映射，
  不能把这些历史名字再次当作本版实例偏移。
- 可选 SavedVisual 保存相对毫秒、粒子实例/LCG/下一发射时间、冷却/热量/漂移、历史 pose 和UTF-8表达式。
  SavedCinema.Effects 保存各链根状态；Memo caret/选区/滚动随控件保存。
  空的新字段不写入JSON，因此未使用组件的旧游戏不会仅因新增字段改变指纹。
- 原生存档只写属性/表达式，没有证明原版保存了逐粒子列表/热量缓冲；精确恢复依赖 companion。
  新→原版的完整互通仍按 save.md 边界判定。
- 实现上限：每发射器8192粒子、火焰每轴8–1024、每对象128历史采样。它们是播放器有界预算，
  不是声称原版有这些限制。常规绘制以一个粒子批次共享 shader/blend；热量和RGBA数组复用，
  纹理进入既有字节LRU，Wave离屏面在帧末按需要释放。

证据都在工作区 `tmp/p6-visual/`；合成图包含五种组件、Cinema粒子/火焰、移动拖影，
250/500/1000ms截图。另由生成器创建 P6-KIT，隐藏 Player 选择 effects，保存slot15和三张逻辑面GAL。
不执行生成的 Verify.exe。单元测试覆盖四模式、不同时间步、停止/排空、LCG、火焰固定tick、
新VM存档往返、动态发射表达式、Memo多行和地图几何；GPU测试断言区域像素和时序图确实变化。

## 6. 统一实机包需要补测的最小实验

| 实验 | 准备与步骤 | 记录/可区分结果 |
|---|---|---|
| VIS-M1（已有effects/15） | 原版跑slot15；按effects逻辑时间250/500/1000ms配对图 | 雪片数/落下距离/摆动统计、Power80火焰高度与颜色、8/40拖影；随机像素不做相等判定 |
| VIS-M2（补充模式） | 各自建立Star(10,1.05,2)、Fluff(.01,−1,1)、Twister(1,50,.1)；DURATION=500；两帧GAL和LMT各一组 | 250/500/1000/3000ms图、Exists/Playing、停止发射后何时排空；LMT重复位与非重复尾帧 |
| VIS-M3（交互） | 一张图配重叠矩形/椭圆/凹多边形；Memo多行中文；Wave下面放可点击按钮 | 记录区域边缘/重叠优先、MAPIN/OUT/SELECT顺序；换行/选区/真实IME；Wave变形后命中坐标 |
| VIS-M4（原生恢复） | VIS-M2运行250ms存档，原版重启恢复；另以Player companion恢复 | 原版是否重建而非续存粒子/火焰、DURATION余量、Memo caret/滚动、既有事件是否重发 |

slot17可覆盖创建默认值，尚未覆盖的四项在此给出方案，由协调者统一加入下一批验证程序。

## 7. 复现与最终合并

本分支先合并P6-FUNC的`51db8da`，随后在交付前合并P6-MEDIA的`26d2938`。
前者的片段写时复制/companion与后者的视频/音频宿主均保留；静态完整性测试已改为全部64条指令。
基准CLI均在本worktree临时切换对应main构建，再切回分支；没有构建其它任务的worktree。

```powershell
$ws = 'D:/OpenSourceProjects/livemaker_player'
$out = "$ws/tmp/p6-visual"
$env:LM_TEST_OUTPUT = "$out/tests-main26-all"
$env:LM_EVIDENCE_DIR = "$out/tests-main26-all/controls"
$env:TEMP = "$out/process-temp"; $env:TMP = $env:TEMP
$env:LM_SAMPLE_GAME = "$out/resources/game" # 原样副本，供kit测试派生目录
$env:LM_OFFICIAL_DIR = "$ws/tmp/official"
$env:LM_SAMPLE_EXTRACT = "$ws/tmp/game_pylm"
$env:LM_GPU_TESTS = '1'
$env:LM_SOUNDFONT = "$ws/tmp/soundfonts/GeneralUser-GS-1.471.sf2"
$env:LM_TEST_MEDIA = "$out/media"
$env:LM_FFMPEG = "$out/backend/ffmpeg.exe"
$env:LM_FFPROBE = "$out/backend/ffprobe.exe"
dotnet build -m:1 --no-restore
dotnet test --no-build
# 第二轮清除上述三资源变量、GPU、SoundFont及三个媒体/后端变量，再执行相同test。
pwsh -NoProfile -File build/run-scenarios.ps1 -SampleGame "$ws/exapmle/G-RJ124341-Ver1.07" `
  -OfficialDirectory "$ws/tmp/official" -OutputDirectory "$out/scenarios-main26" -Coverage
```

新增媒体/后端来自P6-MEDIA的合成素材与独立LGPL后端，复制到本任务tmp后供测试使用。
早轮继承的旧`ControlIntegrationTests`仍把部分证据写入系统TEMP；发现其默认值问题后，
最终轮使用main的`7c1a7de`修复并同时显式指定三种输出/TEMP路径，没有在工作区外清理或修改既有文件。

百万步对照（两款各main/分支一轮，`--steps 1000000 --time-ms 600000 --fast --show-text --events --save-at 100000`）：

| 游戏 | 排除唯一performance墙钟行后的相同行数 | fresh-VM存读档指纹 |
|---|---:|---|
| 样例 | 11,732 | `6c0dfef8ef0425fb2dc339691a57f488274367cbc401800f7df0621d378e96d7` |
| mes-control | 24,694 | `bd6f615db6775b747898e07bd21bd8355e07f7819d500e3af68abc8ed79dcdc6` |

原始对照在`trace-main26-*.log`、`trace-merged26-*.log`和`trace-main26-comparison.json`。
Kit独立检查器通过61条归档、44份脚本、9张合成GAL以及两份离焦变体的逐字节/独立解码检查；
见`kit-independent-check.log`。这项检查没有执行原版。

### 性能抽样

`perf-acceptance.jsonl`为合并`26d2938`后8秒真实时钟、隐藏窗口、无音频的合成场景；
运行前结束其它本任务的构建/测试/场景进程。粒子每20ms发射、96×128火焰、Memo、地图和Wave同时存在。
纹理工作集固定49,984字节；包括Wave的4张离屏面共9,830,400字节，已计入现有renderTargets诊断。
Frame统计包含60FPS等待，不当作纯CPU模拟耗时。

首帧543.10ms包含MS Gothic冷加载359.57ms；热身后大部分区间p95约16.7ms，
但6.89秒观察到一帧56.42ms（scene=53.98ms、VM=0.47ms、render=1.92ms，无媒体操作）。
该单帧原因未定位，**不声称长帧已经归零**。合并前同设置两轮的热身后最大17.013/16.863ms、
均无>50ms帧；保留全部日志，不选择较好的一轮代替最终测量。
本任务落实批次、复用缓冲和纹理、预算计费；极端粒子量和长时间实机仍需VIS-M1/M2与P5-PERF联合观察。

### 合并后发现的既有音频测试时序问题

`test-main26-all.log`首轮917通过、1失败：
`ProgressiveAudioTests.IndependentVoicesRemainBoundedAndMatchWholeMidiThroughSeekLoopAndFade`
在`seek=0 block=16 name=a pos=341.3333`等待缓冲10秒超时。该轮另有场景/trace负载。
独立复跑通过；停止其它本任务负载的全量复跑`test-main26-all-quiet.log`为918/918通过。
没有修改音频实现或放宽等待/PCM断言；保留失败日志供P6-MIDI/协调者排查，不把“复跑通过”解释为已找到根因。

### 最终验收结果

最后功能提交`5d5e01f`补齐非重复粒子LMT结束消亡及独立循环公式，并增加相应回归。
该版本重新构建和完整跑两轮测试；最终不再同时启动场景/trace负载。

| 检查 | 结果 | `tmp/p6-visual/`证据 |
|---|---|---|
| `dotnet build -m:1 --no-restore` | 0警告、0错误 | `build-acceptance.log` |
| 全资源＋GPU＋SoundFont＋可选媒体/后端，`dotnet test --no-build` | **919通过、0失败、0跳过；206.818秒** | `test-acceptance-all.log` |
| 清除上述八个资源/设备/后端变量，`dotnet test --no-build` | **820通过、99跳过、0失败；4.053秒** | `test-acceptance-no-resources.log` |
| 合并26d2938后的场景及全部重启阶段 | **12/12；0 watchdog** | `scenarios-main26/suite.json` |
| 两款百万步trace与100,000步fresh-VM指纹 | 均和main完全相同，见上表 | `trace-main26-comparison.json` |
| 合成/kit effects序列 | 两组250/500/1000ms PNG，slot15已保存 | `evidence/synthetic/`、`evidence/kit/`、`evidence/sources.json` |
| 最终实时时钟抽样 | 446帧；热身后385帧，区间p95最大16.775ms，1帧56.419ms | `perf-acceptance-summary.json`、原始JSONL |

期间未运行原版、未使用桌面自动化，`livemaker_runtime`的IDB已保存；未修改工作区规则、计划或协调进度文件。
