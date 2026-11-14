# LiveMaker 3 实机验证套件（P6-KIT，第一批）

套件把 **18 项实验（11 项自动、7 项人工）** 放进一个可单独选择的菜单，自动保存变量、时间序列和截图。
生成器只复制原版运行时并打包，不执行它；开发验证只运行本项目 Player / trace。
原版是否启动、原生存档互通和真实设备表现，最终由用户运行本套件确定。
本批构建、独立检查及隐藏Player基线的验收记录见[acceptance.md](acceptance.md)。

## 1. 生成与独立检查

在 `project/` 或分配的 worktree 根目录执行（.NET 10，PowerShell 7）：

```powershell
$ws = 'D:\OpenSourceProjects\livemaker_player'
$kit = "$ws\tmp\verify-kit\run1"
$env:LM_SAMPLE_GAME = "$ws\exapmle\G-RJ124341-Ver1.07"
$env:LM_OFFICIAL_DIR = "$ws\tmp\official"
$env:LM_SOUNDFONT = "$ws\tmp\soundfonts\GeneralUser-GS-1.471.sf2"
dotnet build
dotnet run --no-build --project src/LiveMaker.Cli -- build-verify-kit $kit --runtime "$ws\tmp\Game_runtime.exe"
$env:HTTP_PROXY = 'http://127.0.0.1:10808'
$env:HTTPS_PROXY = 'http://127.0.0.1:10808'
uv run --no-project --with pylivemaker python verification/check-kit.py $kit
```

输出目录必须为空，重做时换一个目录名。生成物：

| 路径 | 内容 |
|---|---|
| `native/Verify.exe` | 1,977,856 字节运行时前缀 + 新 VF102 归档 + `lv` 尾指针 |
| `native/live.dll` | 从 `LM_SAMPLE_GAME` 复制的媒体库 |
| `loose/` | 同一套编译脚本/资源、可审阅的 ASCII LSC XML；供新 Player 运行 |
| `kit-manifest.json` | 实验问题、槽位、出处、限制、预期截图，以及所有输入 SHA-256/来源 |
| `focus-continue/`、`focus-pause/` | REL-M2 专用两份完整游戏；各含native/loose/manifest，直接进入离焦实验；两份LPB仅Flag3一字节不同 |
| `official-mes-control/` | 设置LM_OFFICIAL_DIR或--official-dir后生成；完整官方LSC项目的原版v117构建、散文件与native-input/save.dat原始v138槽位 |

`live.lpb` 使用样例头部标志，标题改为 `LiveMaker Verification Kit v1`，初始脚本为 `main.lsb`，
分辨率为 640×480，退出脚本和持久初始变量清空，目录表为盘号 0 的根目录。
所有资源放在根目录。`INSTALL.DAT` 从样例复制，验证 `is108` 中允许内嵌归档的标志为 1。
缺少它会进入原版的启动失败/光盘分支。

主套件LSC由代码生成，再经 `LscReader` 编译；主探针字符串限制为 ASCII（也是 CP932 的严格子集），
输出原版 v117，不带 UTF-8 扩展魔数。内部 Jump 的符号标签链接为编译指令索引。
截图背景、MIDI、按钮和 LPM 均为合成；OGG `DS-ba12o.ogg`、光标、LPB 头部和安装元数据来自用户样例。
**生成目录及其内容不提交到仓库。**

生成器逐条校验 VF CRC/解压数据、全部 LSB 往返和 LPB 目录表；Python 检查器用 pylivemaker 独立
检查 VF、LSB、LPB 前缀，用 Pillow 的 GAL 插件解码全部合成图。pylivemaker 尚不认识 LPB 目录表，
其尾部由独立 `struct.unpack` 验证，不把“忽略尾部后读成功”当成完整检查。
官方项目没有现成live.lpb，因此从live.lpr生成设置/持久变量及单盘目录表；81份LSC显式转为CP932，
跨脚本Jump/Call与GameSave的符号标签链接为编译PC。原版资源字节保留，提供原始v138存档作为独立输入。
检查器核对官方VF/81份LSB/LPB及304个GAL与官方源文件逐字节一致；pylivemaker对其中部分多层Gale的alpha解码有限制，
不将这些未改动资源声称为pylivemaker逐像素验证通过。主套件的9个合成GAL（含多帧确认图）均独立解码。

## 2. 先跑我们的播放器

```powershell
pwsh -NoProfile -File verification/Run-Player.ps1 -Kit $kit -Output "$ws\tmp\p6-kit\player-a"
pwsh -NoProfile -File verification/Run-Player.ps1 -Kit $kit -Output "$ws\tmp\p6-kit\player-b"
dotnet run --no-build --project src/LiveMaker.Cli -- verify-compare `
  "$ws\tmp\p6-kit\player-a\player" "$ws\tmp\p6-kit\player-b\player" `
  --kit $kit --output "$ws\tmp\p6-kit\self-compare"
```

`Run-Player.ps1` 使用隐藏窗口、16ms 虚拟帧、自动选择第一菜单项，随后运行 trace；
前 37.5 秒每 250ms 采集呈现帧，脚本另存 51 张逻辑面 GAL。
保存 `player.log`、`player-runtime.log`、`player-report.json`、`trace.log`、`player/save.dat`、`player/captures/` 和完整性报告。
自动Player及后续场景用`--coverage`将覆盖率写入各自报告；trace另写`trace-coverage.json`，便于区分未触达、资源诊断与`unimpl`。
显式日志路径使所有证据留在给定输出目录。
自比较应 `Equal=True, Complete=True`，进程退出码 0。
随后复用 P5-REL JSON 场景运行器，执行重复选择、Unicode提交/淡入淡出、缺失Movie源和两个离焦场景的日志通道检查，
结果分别在 `scenario-repeat-selection/`、`scenario-host-controls/`、`scenario-movie-missing/`、`scenario-focus-continue/`、`scenario-focus-pause/`。
场景定义在 `verification/scenarios/`。隐藏虚拟时钟运行不会验证实际离焦冻结或真实IME。
另从Player生成的slot14恢复并导出slot24（`interop-from-player/`），再跑临时背景的冷/暖加载，输出 `transient-cold/`、`transient-warm/`；有官方构建时，继续运行P5-REL的
official-cg、official-recollection、official-continue三个场景及官方原始slot0。

**完整性表示实验流程和观测文件到齐，不表示 VM 所有语义已兼容。**
历史基线 `86cb698` 的缺项包括 `PushVar/PopVar`、`DBAddField/DBInsert/DBSetInt/DBGetInt`。
P6-FUNC 已补齐这些函数和非空原生 PushVar 栈，验收见 [functions.md](../design/functions.md)。
P6-VISUAL已补齐五种图形组件、Cinema粒子/火焰和拖影；effects/15的隐藏Player证据见
[particles.md](../design/particles.md)，外观对照仍需用户运行。旧基线slot14的空PushVar栈不能解释为原版行为。

## 3. 用户运行原版

自动采集入口（由用户执行）：

```powershell
$run = "$ws\tmp\p6-kit\native-auto"
pwsh -NoProfile -File verification/Run-Native.ps1 -Kit $kit -Output $run
```

它复制生成物到 `$kit/runs/native-<唯一编号>/`，运行目录记入 `$run/host.json`；正常退出后把存档复制到 `$run/native/`。
等价的手动启动方式（使用生成目录）：

```powershell
& 'C:\Program Files (x86)\Locale.Emulator\LEProc.exe' -run "$kit\native\Verify.exe"
```

**只在 `tmp/` 的生成目录运行；不要运行 `exapmle/` 里的原游戏。**
打开后选择第一项 **Run automatic suite**。自动实验约一分钟，最后显示 `DONE` 五秒并正常退出。
每项也能从菜单单独运行；单项结束回菜单。菜单可用滚轮滚动。人工项目单独选择，自动全跑不代替人工输入。

采集器最多运行 180 秒，以 100ms 间隔抓客户区 PNG（含系统光标）；相同帧只写一次，`frames.jsonl` 仍保留时间戳、哈希和引用。
保持窗口可见、无遮挡、不最小化；这是外部显示面采集，原版 DirectDraw 若返回黑图，
在 `results.json` 记录并用系统录屏保留转场过程。采集器到时停止截图并等待游戏正常退出；人工实验完成后关闭窗口即可收集存档。
可用 `-Seconds 600 -IntervalMs 100` 延长操作时间。
光标/窗口边界实验增加 `-IncludeFrame`，记录标题栏和边框。每帧另有客户区/窗口像素尺寸、DPI、前景状态、
屏幕/客户区鼠标坐标、cursor handle和hotspot。`Derived*` 是按640×480及Win32客户区推算的viewport/逻辑坐标，
不是直接读取渲染器内部状态；Player最终报告另有 `dpiScale/fullscreen/cursor/loadedCursors`。

### 结果位置

- 原版实际保存到 `host.json` 的 `runDirectory/save.dat`；采集器正常结束后复制为 `$run/native/save.dat`。
- 原版回退目录：`%LOCALAPPDATA%/LiveMaker Verification Kit v1/save.dat`；若前者没有，请把后者复制到前者位置并在结果表注明。
- `SaveScreen("save:xxx.gal",...)` 的截图是 `save.dat` **内部的 VF 条目**，不会在目录里出现同名 GAL。
- 槽位是 `GAMESAVEDATA0`、`GAMESAVEDATA10`…；Status 是 `STATUSSAVEDATA`。
- 外部截图：`$run/captures/*.png`；时间线：`frames.jsonl`；机器/执行信息：`host.json`；填写表：`results.json`。

填完结果表后打包这些文件（不必附带 `Verify.exe/live.dll`）：

```powershell
Compress-Archive -Path "$run\native\save.dat", "$run\captures", "$run\frames.jsonl", `
  "$run\host.json", "$run\results.json", "$run\kit-manifest.json" -DestinationPath "$run\feedback.zip"
```

若启动失败或中途弹窗，保留生成目录、`host.json`、失败画面、已写出的 `save.dat`，并填写最后看到的实验编号。
无需重跑全部实验，修复后可按菜单逐项补测。

## 4. 第一批实验与判读

| ID / 槽位 | 问题、操作和观测 | 对应条目 |
|---|---|---|
| transitions / 10 | 红绿棋盘只改中心矩形；00–03为空 MASKWHITE 的diff/reverse四组合，04–05为WHITE整屏/差分（均Param=0/0），再跑14个几何效果。屏幕编号00–19；比较同编号25/50/75%的外部帧及before/after GAL。WHITE保持反向/参数不变，单独改变diff以消除混杂。 | COMP-FX-03；P4-F01/F02 |
| compositing / 11 | 第一排 alpha 255/256/257/383/510/511，底色 RGB(128,96,64)、源色(127,129,251)；第二排 brightness -255/-1/0/128/255/256；第三排 1px 棋盘缩放320/256、角度0/13/26/39。`vk_compositing_values` 保存 getter。 | COMP-MEDIA-03、COMP-CM-02、COMP-FX-02 |
| midi / 12 | 合成6秒文件：2/4秒两条CC111，0/2秒切音色，4秒改变CC7并开启CC64；16秒内按100ms目标间隔记录 PR_INDEX、PR_PLAYING 和实际 elapsed 数组。看循环回0/2/4秒；记录循环前后音色、音量、延音是否延续。 | COMP-FX-04、COMP-MEDIA-02 |
| ogg / 13 | 样例带 LOOPSTART=658432 的 OGG，从 PR_COUNT−400ms seek，循环和非循环各采样2秒、50ms间隔。看是否跳到标签起点、末帧PR_INDEX/COUNT与实际采样时间。 | COMP-FX-04、design/audio.md |
| save-state / 14 | 两层Call、两个同名scope2局部101/202，PushVar前41/后99，普通DB值73，100ms Timer及播放中的MIDI；在最深层GameSave。 | COMP-SAVE-01、COMP-SAVEINT-01 |
| effects / 15 | 粒子采用20ms发射、Snow模式、1.5落下/2.0摆幅、随机X；火焰原始96×128、缩放384/256、Power80；移动图像拖影；250/500/1000ms截图。原版图用于未来实现；随机图不能仅凭非零像素差认定失败。 | COMP-CMINT-03、COMP-CM-04；官方graphic.html |
| lpm / 16 | BGFile为整块洋红，按钮只有普通图；普通/选中/禁用各截图。观察BGFile是否运行期可见，空状态是否仍显示普通图。 | COMP-UI-01/02；P4-C08 |
| defaults / 17 | 22种可视/媒体/计时组件只给Name，读18种属性，逐类存逗号序列。顺序见下一节。若原版拒绝某种无源组件，保留报错即可。 | research/phase4/components.md §9 |
| input / 18 | 真人操作见下节；记录 ordinal、相对tick、sender、事件属性、ParamStr。 | COMP-UI-03 |
| interop-load / 24 | 独立运行目录导入新播放器slot14，菜单选 Load player slot 14。读取后的观测保存slot24。 | COMP-SAVEINT-01 |
| host / 19 | 新播放器可见窗口：中文IME、DPI、全屏、光标和设备听感；清单见§7。 | COMP-UI-03、design/player.md |
| pause-fade / 25 | 2秒合成WAV；目标500ms请求1秒MovieStop淡出、600ms暂停、2600ms恢复；按100ms目标间隔记录实际elapsed、INDEX、PLAYING、Exists。看暂停期对象是否被淡出删除。 | P4-ACC §7.2 |
| repeat-selection / 26 | 标题式双项PrevMenu、两帧各500ms的确认GAL；记录down/ONSELECT开始及返回/ONPLAYEND、StackCount与相对tick。真人按A/B/A/B快速连选后点Finish。 | P4-ACC §7.1 |
| focus / 27 | 声音、渐显文字、20秒位移与100ms计时器；每秒检查点，Finish后最终保存。用两份只差StopOnDeactive的生成物及Player三种inactive策略。 | REL-M2、COMP-KIT-02 |
| captions / 28 | 三种HA对齐的Caption/12×26字图；两行不同长度、空格、未知?、重复A映射与尾空行；三个同字图。另跑省略Name的双轴zoom，截图200ms/终态/页码1及2。 | FIX-VIS-01～03 |
| transient-save / 29 | 合成mem:__workscr.gal背景并保存其引用，像素不进save.dat。 | FIX-SAVE-01 |
| transient-load / 30 | 冷启动直接读slot29，或先用NEW MENU覆写mem再读；记录FileExists并拍读入/清理/剧情恢复三个阶段。 | FIX-SAVE-01 |
| movie-missing / 31 | Movie前写检查点；创建不存在的AVI，记录立即存在性/PLAYING、ONPLAYEND和最长5秒的播放结束等待，满5秒后再存最终属性/截图。 | COMP-ACC2-01 |

默认值的属性顺序：`ALPHA, BRIGHTNESS, VISIBLE, PAUSED, WIDTH, HEIGHT, DELAY, REPEAT, VOLUME,
COUNT, INDEX, FONTHEIGHT, IGNOREMOUSE, CAPTUREMASK, PRIORITY, ZOOMX, ZOOMY, REWINDONLOAD`（均省略 `PR_`）。
源码 `VerificationScripts.Defaults()` 与生成的 `defaults.lsc` 列出全部22种组件。

### 转场与音频的边界

IDA `185D49..185E38` 的 SaveScreen 是强制重绘表/裏逻辑面再 BitBlt；不能用它的“转场中截图”证明显示混合结果。
因此脚本只截端点，中间帧交给外部采集器。脚本标题编号用于跨引擎配对；由于原版帧时钟和起点不同，
**不要把两边相同启动毫秒直接当作相同转场进度**。中间帧需要按编号和端点时间选取，再做视觉评审。
选定同尺寸的原版客户区PNG和播放器timeline PNG后，可生成单帧像素差：

```powershell
dotnet run --no-build --project src/LiveMaker.Cli -- verify-compare native-frame.png player-frame.png --images --output "$ws\tmp\p6-kit\paired-frame"
```

该模式不推断时序、不缩放；尺寸不同会明确报差异。
外部截图含光标，做转场像素配对时应把指针移到窗口外；GAL逻辑截图与GPU截图不含系统光标。

PR_INDEX/COUNT能确认循环位置及计时，不能确认CC状态、混响或最后2048帧的实际PCM。
OGG 已知 NVorbis 尾部少2048帧约46.4ms，需要用户回录声音才能判断静音填补是否可听；在结果表附录音路径即可。

## 5. 输入操作

选 **Mouse and event order**：

1. A 在 (70,120)，按下后拖出按钮、在外面释放；记录有没有确认。
2. 再按 A，拖出后拖回再释放；记录有没有确认及状态图变化。
3. B 在 (230,120)，超出灰色父框右边；点击它，记录是否发生响应。
4. 连续快速点击 A 两次，记录是否漏发/重复确认。
5. 点击右下 (450,380) 的按钮完成，保存slot18与 `save:input-final.gal`。

按步骤填 `input.steps`；日志已自动记录事件顺序和相对毫秒。同一毫秒的事件可检查同帧排序。
人工操作的两次时间不能要求完全相等；`--slot 18` 报告保留原始字符串差异，供按步骤审阅。

## 6. 存档互通与比较

原版读取播放器写出的存档必须另开目录，避免和原版基线混在一起：

```powershell
pwsh -NoProfile -File verification/Run-Native.ps1 -Kit $kit `
  -Output "$ws\tmp\p6-kit\native-interop" -ImportSave "$ws\tmp\p6-kit\player-a\player\save.dat"
```

选择 **Load player slot 14**。套件保留输入副本 `imported-save.dat`。
读档回调记录 `vk_interop_before_pop`（99）、`after_pop`（应41）、`db`（应73）、音频位置、等待前后的Timer计数，写slot24。
`vk_interop_local_visible` 在读档回调的新调用帧里用VarExists检查局部可见性，不直接读取不可见变量。
历史缺函数版本生成的文件不含完整探针状态；请使用 P6-FUNC 或之后版本重建播放器 slot14，再做原版互通。

原版→播放器：复制原版 `save.dat` 到一个新的播放器存档目录，使用：

```powershell
$import = "$ws\tmp\p6-kit\player-from-native"
New-Item -ItemType Directory $import
Copy-Item "$run\native\save.dat" "$import\save.dat"
dotnet run --no-build --project src/LiveMaker.Player -- "$kit\loose" --hidden --virtual-time `
  --load-slot 14 --save-dir $import --exit-ms 180000 --soundfont $env:LM_SOUNDFONT `
  --log "$import\player.log" --report "$import\player-report.json"
```

自动结果比较：

```powershell
dotnet run --no-build --project src/LiveMaker.Cli -- verify-compare "$run\native" `
  "$ws\tmp\p6-kit\player-a\player" --kit $kit --output "$ws\tmp\p6-kit\comparison"
# 只比较互通/输入观察槽：增加 --slot 24 或 --slot 18
```

输出 `report.json`、中文 `report.md`、完整 `reference-values.json` / `player-values.json`、两边解出的PNG、逐像素RGB差异PNG。
变量按名字/调用深度/Local标志/同名出现次数配对，保留类型、维度、每个元素和数值delta；
还比较原生PushVar组数、返回帧数和 `vk_` DB 的列/行/单元原始字节。
不比较原生完整文件哈希、OS时间、未知调度字段或播放器续行扩展。
默认必须包含全部自动槽位、完成标记及51张截图；两边都缺失也会失败。退出码0为完整且相等，1为差异/缺失，2为参数错误。
字体光栅、随机效果和实际采样时间本来可能不同，报告是定位工具，不能自动替代兼容性判定。

## 7. 新播放器的真人设备检查

先使用现有自包含发布脚本（也可指向协调者提供的同版发布包）：

```powershell
./build/publish.ps1 -OutputDirectory "$ws\tmp\p6-kit\publish"
$player = "$ws\tmp\p6-kit\publish\LiveMaker.Player\LiveMaker.Player.exe"
pwsh -NoProfile -File verification/Run-VisiblePlayer.ps1 -Player $player -Kit $kit `
  -Output "$ws\tmp\p6-kit\manual-m1" -Seconds 30 -Inactive project -SoundFont $env:LM_SOUNDFONT
```

菜单选 **IME DPI audio checklist**。可见采集器采用规范选项 `--timeout-ms 30000 --wall-timeout-ms 45000`，
真实时钟/音频，自动抓含光标的整窗PNG和每100ms的Win32指标；并输出Player日志、报告和定时GPU图。
每次换DPI/音频设备请使用新输出目录。独立启动的准确等价命令是：

```powershell
& $player "$kit\loose" --inactive project --scale 1 --timeout-ms 30000 --wall-timeout-ms 45000 `
  --save-dir "$ws\tmp\p6-kit\manual-standalone\saves" --soundfont $env:LM_SOUNDFONT `
  --captures "$ws\tmp\p6-kit\manual-standalone\gpu" --capture-at-ms 5000,10000,15000,20000,25000 `
  --report "$ws\tmp\p6-kit\manual-standalone\report.json" --log "$ws\tmp\p6-kit\manual-standalone\player.log"
```

| 项目 | 操作 | 填写结果 |
|---|---|---|
| 中文IME | 点编辑框，输入“中文输入测试”，未提交时移动caret、候选翻页、确认、取消；粘贴超过16字 | 候选是否跟随caret、仅移动caret时是否刷新、是否丢字/重复提交 |
| REL-M1 多DPI | 100%/150%/200%分别启动；拖到另一DPI屏幕，再输入和点同一控件 | 记录窗口像素/逻辑尺寸、字清晰度、候选位置、按钮点击偏移；检查是否二次缩放 |
| REL-M1 全屏/缩放 | 依次F11、Alt+Enter往返；Ctrl+Plus/Minus改变50/75/100/150/200%比例，返回后输入/点击 | 分辨率、黑边、布局、焦点、候选位置和原窗口尺寸是否恢复 |
| REL-M3 光标 | 在左侧按钮内外移动并点边缘，再移到标题栏；缩放/全屏后重复 | 含系统光标的PNG、cursor handle/hotspot与坐标；手形/箭头切换、热点、离开后是否恢复 |
| 音频设备 | 分别选扬声器/耳机为默认设备再启动；听完整MIDI至少3次循环 | 设备名、采样率、有无爆音/断音、循环音色/延音差异 |
| 淡入淡出 | 点右侧按钮：1秒降到0，再1秒升到500 | 是否连续平滑、静音是否彻底、是否恢复原音量 |

用 `results-template.json` 或生成的 `results.json` 填 `pass/fail/not-run/blocked`，附截图/录音文件名。
不用为了填写而推断未观察的行为；无法运行的项目写明具体弹窗或最后步骤。

## 8. REL-M2：只差离焦字段的两份构建

已在指定IDA会话静态定位：`LPB v113+ Flag3 → TProjectSettings+52 → TProject+52`。
`ApplicationEventsDeactivate (1B64F4)` 检查该字节，非零时停主计时器及媒体；
`ApplicationEventsActivate (1B662C)` 恢复并重置基准时间。方法表给出完整事件名，详见COMP-KIT-02。
生成器输出 `focus-continue`（0）和 `focus-pause`（1），二者LSB/素材完全相同、初始脚本都是focus.lsb。
LPB写完后验证**恰好一个字节不同**；字节位置在manifest的FocusVariants与各自focus-variant.json里。
不需要安装或操作官方编辑器。

原版各做一遍，启动后约3秒Alt+Tab离开5秒，再返回，点(450,380)的Finish；随后正常关闭：

```powershell
pwsh -NoProfile -File verification/Run-Native.ps1 -Kit "$kit\focus-continue" `
  -Output "$ws\tmp\p6-kit\native-focus0" -IncludeFrame -Seconds 60
pwsh -NoProfile -File verification/Run-Native.ps1 -Kit "$kit\focus-pause" `
  -Output "$ws\tmp\p6-kit\native-focus1" -IncludeFrame -Seconds 60
```

新Player对两份游戏分别以project/pause/continue运行（每次新目录）：

```powershell
foreach ($variant in 'focus-continue','focus-pause') {
  foreach ($policy in 'project','pause','continue') {
    pwsh -NoProfile -File verification/Run-VisiblePlayer.ps1 -Player $player -Kit "$kit\$variant" `
      -Output "$ws\tmp\p6-kit\player-$variant-$policy" -Inactive $policy -Seconds 30 -SoundFont $env:LM_SOUNDFONT
  }
}
```

`vk_focus_events` 每行是 `[相对tick, 音频INDEX, 可见文本字节数, 运动块X]`，slot27每秒自动检查点，Finish后写最终值。
外部日志的Foreground与wall时间能识别失焦区间。开关1的静态预期为冻结且回来不补跑，0为继续；同时记录声音是否独自继续、恢复跳帧、捕获残留。
P6-FUNC 已将 `FocusPolicy` 的 project 模式接入 LPB Flag3；无 LPB 时沿用 LPR。
两份 LPB 在可见、真实时钟的 project 模式下应采取不同策略；pause/continue 覆盖策略仍可作对照。

## 9. P4-ACC 新增实验的操作与判读

- **重复确认选择**：选 Repeat confirmation selection，A/B分别约(80,150)/(270,150)，首次选择后尽量在100/200/500ms再选B/A/B，等待至少3.5秒再点Finish。
  日志含事件相对时间/调用深度/参数。观察同一确认周期内多次select-begin是否出现、返回顺序是否嵌套、是否仅最后一次/第一次生效。
  采用合成标题式PrevMenu而不是复制官方整套标题资源；它固定1秒确认动画和700ms的ONSELECT处理，便于控制变量。
  新Player的JSON场景用16ms帧，补偿场景步骤开销后实际重复间隔为96/192/496ms；原版真人操作以实际事件日志为准。
- **暂停淡出**：已进入自动套件slot25；`vk_pausefade_*` 数组可区分淡出到期即删除与暂停期冻结后恢复再结束。
  `Exists=0` 后的GetProp默认值不能当成有效播放位置，必须同时看存在性数组。
- 用 `verify-compare ... --slot 25/26/27` 导出/比较对应观测；仅想查看一份结果也可把同一目录传两次，读取完整values.json。
- REL-M1无法在当前公开报告中得到逐帧的真实renderer framebuffer/GetWindowScaleDPI/Viewport内部值；
  采集器记录Win32实际像素/DPI及明确标记的推导值，Player最终报告给最后的DpiScale。需要逐帧内部遥测时由后续Player任务补入口。

## 10. FIX-VIS-01～03 与 FIX-SAVE-01

### 最小受控图像/存档探针

自动slot28及其4张GAL直接记录三个HA对齐、TTF自然尺寸与基线、12×26字片边界。
MAPTEXT=`ABA0123`，输入`AB A?`、`B`和末尾空行；重复A的第二张图颜色不同，能分辨首项/末项映射。
三份`AAA`对应三个同字图的长度问题。红线间距26px；记录WIDTH/HEIGHT与ORIGWIDTH/ORIGHEIGHT。
第二画面复制官方的省略Name双轴zoom方式，200ms/450ms截图，记录最终zoom=256及字符串页码1、2。

自动slot29保存瞬态背景引用；原版第一次自动全跑完成后，使用其save.dat重开：

```powershell
pwsh -NoProfile -File verification/Run-Native.ps1 -Kit $kit -Output "$ws\tmp\p6-kit\native-transient-cold" `
  -ImportSave "$run\native\save.dat"
```

菜单选 Load transient slot 29 → Load without creating mem；另一独立运行选 Create NEW MENU mem then load。
slot30的`vk_transient_exists_on_load`与`save:transient-load/cleanup/story.gal`记录三阶段。
用`verify-compare ... --slot 30`导出全部数据和三张图。冷/暖画面有差异是要测的结果，不预设必须一致。

### FIX-VIS-01 / FIX-SAVE-01：官方完整上下文

`official-mes-control`是从官方源码编译的新构建，未执行原版；不要求安装官方编辑器。
第一次运行都导入附带原始slot0，然后分别观察CG、回想和读档：

```powershell
$official = "$kit\official-mes-control"
pwsh -NoProfile -File verification/Run-Native.ps1 -Kit $official `
  -ImportSave "$official\native-input\save.dat" -Output "$ws\tmp\p6-kit\native-official" -Seconds 300
```

- **FIX-VIS-01**：标题选CGモード/回想模式，静置2秒，翻到下一页再返回；记录缩略图终态、1/2与2/2页码。
  对照`Run-Player`输出official-cg/official-recollection的截图。
- **FIX-SAVE-01 冷路径**：重新启动，选「続きから」→第一个槽→「OK」，记录LOAD确认、菜单消失、剧情恢复。
- **暖路径**：另开同输入存档，先进入其它菜单（例如设置）再返回，再按同样路径读slot0。
  记录是否闪现旧标题/新菜单背景、何时消失、剧情是否继续。外部每100ms截图可能跨过80ms清理窗口，
  可加`-IntervalMs 50`；最小slot29/30探针另有脚本内三阶段截图。
- 新Player完整场景已复用`build/scenarios/official-*.json`。未修改官方脚本业务行为，仅显式转码、链接及构建设置；
  原版启动/续行的最终真实性仍须用户运行新构建确认。

### FIX-VIS-02：样例真实状态栏与对话框

准备原始样例的独立副本（仅复制，不运行；源仍只读）：

```powershell
$sampleContext = "$ws\tmp\verify-kit\sample-context"
pwsh -NoProfile -File verification/Prepare-SampleContext.ps1 -Output $sampleContext -SampleGame $env:LM_SAMPLE_GAME
pwsh -NoProfile -File verification/Run-Native.ps1 -Kit $sampleContext `
  -Output "$ws\tmp\p6-kit\native-sample-visual" -Seconds 300 -IncludeFrame
pwsh -NoProfile -File verification/Run-VisiblePlayer.ps1 -Player $player -Kit $sampleContext `
  -Output "$ws\tmp\p6-kit\player-sample-visual" -Seconds 300 -SoundFont $env:LM_SOUNDFONT
```

从新游戏推进到首个地图；记录800×600客户区中的HP/MP/LUK字片、三个“幸”标记、边框和标题基线。
再分别停在LOAD确认、保存备注、密码框，记录字体/DPI、文字边界和裁切。上下文副本另用800×600推导坐标。
这一路不使用合成槽位比较器；选择对应PNG用`verify-compare --images`比较，并填写结果表中的FIX-VIS-02。

## 11. COMP-ACC2-01：Movie 源文件不存在

使用新输出目录启动原版，菜单选择 **Missing Movie source**。目标`missing-probe.avi`有意不放入归档。
脚本在Movie之前先写slot31（caption=`before missing movie`）；创建后的立即存在性、PLAYING、ONPLAYEND事件
及条件等待耗时记录在`vk_movie_*`。条件等待最多5秒，最后满5秒保存`save:movie-missing.gal`，
以caption=`movie-missing`覆盖slot31并返回菜单。

- 若弹窗，先留在弹窗至少一秒，再记录文字并确认；采集器会另存同进程前景窗口的`dialog-*.png`，
  `frames.jsonl`包含其标题、哈希和图像引用。记录是否必须确认才继续、是否直接退出、是否一直停留。
- 若只有前检查点，说明最终观测未完成；`verify-compare --slot 31`会报告缺截图。保留该存档仍有诊断价值。
- 若最终检查点存在，比较`vk_movie_exists_initial`、`vk_movie_playing_initial`、`vk_movie_wait_ms`、
  最终`vk_movie_exists/PLAYING/INDEX/COUNT`与事件列表。wait_ms接近5000且仍PLAYING，表示条件等待到时，
  不能写成正常播放结束；弹窗期间墙钟与脚本时钟的差别通过外部时间线判读。
- 将同一目录两次传给`verify-compare ... --slot 31`可导出完整观测；用`scenario-movie-missing/saves`
  对比新Player基线。其继续执行是COMP-ACC2-01的实现策略，原版结果由本实验确定。
- 填写结果表中的`COMP-ACC2-01`，附对话框、最后画面和存档；没有弹窗/事件也应明确记录。

## 12. 扩展实验

在 `VerificationCatalog.Experiments` 增加稳定ID、槽位、问题/来源/限制；在 `VerificationScripts` 增加LSC构造，
使用 `Capture` 注册必须出现的截图，用 `vk_` 前缀记录观测，`Finish` 写非空caption。
新资源由 `VerificationKitBuilder` 合成或在生成时读取；不要把样例资源放进仓库。
需要真人操作的项目设 `Automatic=false`，补结果模板和操作步骤。修改脚本后重新生成整套目录，不能混用旧slot的PC与新脚本。
