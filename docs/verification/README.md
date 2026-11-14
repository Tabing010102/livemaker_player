# LiveMaker 3 实机验证套件（P6-KIT，第一批）

套件把 **8 项自动实验、3 项人工实验** 放进一个可单独选择的菜单，自动保存变量、时间序列和截图。
生成器只复制原版运行时并打包，不执行它；开发验证只运行本项目 Player / trace。
原版是否启动、原生存档互通和真实设备表现，最终由用户运行本套件确定。

## 1. 生成与独立检查

在 `project/` 或分配的 worktree 根目录执行（.NET 10，PowerShell 7）：

```powershell
$ws = 'D:\OpenSourceProjects\livemaker_player'
$kit = "$ws\tmp\verify-kit\run1"
$env:LM_SAMPLE_GAME = "$ws\exapmle\G-RJ124341-Ver1.07"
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

`live.lpb` 使用样例头部标志，标题改为 `LiveMaker Verification Kit v1`，初始脚本为 `main.lsb`，
分辨率为 640×480，退出脚本和持久初始变量清空，目录表为盘号 0 的根目录。
所有资源放在根目录。`INSTALL.DAT` 从样例复制，验证 `is108` 中允许内嵌归档的标志为 1。
缺少它会进入原版的启动失败/光盘分支。

LSC 由代码生成，再经 `LscReader` 编译；所有字符串限制为 ASCII（也是 CP932 的严格子集），
输出原版 v117，不带 UTF-8 扩展魔数。内部 Jump 的符号标签链接为编译指令索引。
截图背景、MIDI、按钮和 LPM 均为合成；OGG `DS-ba12o.ogg`、光标、LPB 头部和安装元数据来自用户样例。
**生成目录及其内容不提交到仓库。**

生成器逐条校验 VF CRC/解压数据、全部 LSB 往返和 LPB 目录表；Python 检查器用 pylivemaker 独立
检查 VF、LSB、LPB 前缀，用 Pillow 的 GAL 插件解码全部合成图。pylivemaker 尚不认识 LPB 目录表，
其尾部由独立 `struct.unpack` 验证，不把“忽略尾部后读成功”当成完整检查。

## 2. 先跑我们的播放器

```powershell
pwsh -NoProfile -File verification/Run-Player.ps1 -Kit $kit -Output "$ws\tmp\p6-kit\player-a"
pwsh -NoProfile -File verification/Run-Player.ps1 -Kit $kit -Output "$ws\tmp\p6-kit\player-b"
dotnet run --no-build --project src/LiveMaker.Cli -- verify-compare `
  "$ws\tmp\p6-kit\player-a\player" "$ws\tmp\p6-kit\player-b\player" `
  --kit $kit --output "$ws\tmp\p6-kit\self-compare"
```

`Run-Player.ps1` 使用隐藏窗口、16ms 虚拟帧、自动选择第一菜单项，随后运行 trace；
前 37.5 秒每 250ms 采集呈现帧，脚本另存 47 张逻辑面 GAL。
保存 `player.log`、`trace.log`、`player/save.dat`、`player/captures/` 和完整性报告。
自比较应 `Equal=True, Complete=True`，进程退出码 0。

**完整性表示实验流程和观测文件到齐，不表示 VM 所有语义已兼容。**
基线 `d17f152` 的已知缺项：`PushVar/PopVar`、`DBAddField/DBInsert/DBSetInt`、
`ParticleNew/FireNew/MemoNew/WaveNew`（读档回调另有 `DBGetInt`）；粒子/火焰 Cinema 呈现与拖影也尚未支持。
这些探针保留给原版执行，新播放器会记录 `unimpl`；例如 slot14 的原生 PushVar 栈为空是缺口，不能解释为原版行为。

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
每项也能从菜单单独运行；单项结束回菜单。人工项目单独选择，自动全跑不代替人工输入。

采集器最多运行 180 秒，以 100ms 间隔抓客户区 PNG；相同帧只写一次，`frames.jsonl` 仍保留时间戳、哈希和引用。
保持窗口可见、无遮挡、不最小化；这是外部显示面采集，原版 DirectDraw 若返回黑图，
在 `results.json` 记录并用系统录屏保留转场过程。采集器到时停止截图并等待游戏正常退出；人工实验完成后关闭窗口即可收集存档。
可用 `-Seconds 600 -IntervalMs 100` 延长操作时间。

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
现有基线 PushVar/DB 函数缺失时，播放器生成文件不含完整探针状态；原版失败/差异须按这个前提解释。

原版→播放器：复制原版 `save.dat` 到一个新的播放器存档目录，使用：

```powershell
$import = "$ws\tmp\p6-kit\player-from-native"
New-Item -ItemType Directory $import
Copy-Item "$run\native\save.dat" "$import\save.dat"
dotnet run --no-build --project src/LiveMaker.Player -- "$kit\loose" --hidden --virtual-time `
  --load-slot 14 --save-dir $import --exit-ms 180000 --soundfont $env:LM_SOUNDFONT
```

自动结果比较：

```powershell
dotnet run --no-build --project src/LiveMaker.Cli -- verify-compare "$run\native" `
  "$ws\tmp\p6-kit\player-a\player" --kit $kit --output "$ws\tmp\p6-kit\comparison"
# 只比较互通/输入观察槽：增加 --slot 24 或 --slot 18
```

输出 `report.json`、中文 `report.md`、两边解出的PNG、逐像素RGB差异PNG。
变量按名字/调用深度/Local标志/同名出现次数配对，保留类型、维度、每个元素和数值delta；
还比较原生PushVar组数、返回帧数和 `vk_` DB 的列/行/单元原始字节。
不比较原生完整文件哈希、OS时间、未知调度字段或播放器续行扩展。
默认必须包含全部自动槽位、完成标记及47张截图；两边都缺失也会失败。退出码0为完整且相等，1为差异/缺失，2为参数错误。
字体光栅、随机效果和实际采样时间本来可能不同，报告是定位工具，不能自动替代兼容性判定。

## 7. 新播放器的真人设备检查

以可见、真实时钟、真实音频运行，菜单选 **IME DPI audio checklist**：

```powershell
dotnet run --no-build --project src/LiveMaker.Player -- "$kit\loose" `
  --save-dir "$ws\tmp\p6-kit\player-manual" --exit-ms 0 --soundfont $env:LM_SOUNDFONT
```

| 项目 | 操作 | 填写结果 |
|---|---|---|
| 中文IME | 点编辑框，输入“中文输入测试”，未提交时移动caret、候选翻页、确认、取消；粘贴超过16字 | 候选是否跟随caret、仅移动caret时是否刷新、是否丢字/重复提交 |
| 多DPI | 100%/150%/200%分别启动；有双屏时拖到另一DPI屏幕再输入 | 记录窗口像素/逻辑尺寸、字清晰度、候选位置、按钮点击偏移 |
| 全屏 | 按当前Player `--help` 所列全屏快捷键切换，返回窗口后输入/点击 | 分辨率、黑边、布局、焦点和候选是否恢复 |
| 光标 | 在左侧按钮内外移动，缩放/全屏后重复 | 自定义光标形状、热点与点击位置是否一致 |
| 音频设备 | 分别选扬声器/耳机为默认设备再启动；听完整MIDI至少3次循环 | 设备名、采样率、有无爆音/断音、循环音色/延音差异 |
| 淡入淡出 | 点右侧按钮：1秒降到0，再1秒升到500 | 是否连续平滑、静音是否彻底、是否恢复原音量 |

用 `results-template.json` 或生成的 `results.json` 填 `pass/fail/not-run/blocked`，附截图/录音文件名。
不用为了填写而推断未观察的行为；无法运行的项目写明具体弹窗或最后步骤。

## 8. 扩展实验

在 `VerificationCatalog.Experiments` 增加稳定ID、槽位、问题/来源/限制；在 `VerificationScripts` 增加LSC构造，
使用 `Capture` 注册必须出现的截图，用 `vk_` 前缀记录观测，`Finish` 写非空caption。
新资源由 `VerificationKitBuilder` 合成或在生成时读取；不要把样例资源放进仓库。
需要真人操作的项目设 `Automatic=false`，补结果模板和操作步骤。修改脚本后重新生成整套目录，不能混用旧slot的PC与新脚本。
