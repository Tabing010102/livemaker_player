# P6-KIT2 开发验收

## 范围

- 已合入最终main `ff0f1af`（含P6-MIDI、P6-PLAY及准备缓存修正），在`p6-kit2`构建；未运行原版、Verify.exe、Locale Emulator或桌面自动化。
- 32项脚本实验：15项自动、17项交互/恢复，59张自动逻辑图。第一批18项及PERF/SF/FUNC/MEDIA/VIS/MIDI/PLAY登记项见README §13。
- 一页用户说明、双击入口、结构化问答、原子进度/续做、重启冷启动、逐case进程上限、壁纸恢复、ZIP和离线分析均已实现。
- 输出仅写工作区`tmp/p6-kit2/`及`tmp/verify-kit/`；资源和第三方二进制未入库。

## 录音与引导开发证据

- WASAPI直接COM实现，无新增包/GPL依赖。用户明确选择后才在媒体/MIDI步骤录默认输出；演练不录系统声音。
- `tmp/p6-kit2/loopback-final/`：自己的Player（系统gm.dls、隐藏、5秒播放/15秒墙钟上限）退出0；
  48kHz双声道float32，287212帧，peak=0.01932085、RMS=0.00203993，532包、0时间戳错误；ffprobe确认有效WAV。
  首包不连续标记单独保留，不推断它等于玩家听到的断音。原版录音只由用户产生。
- NativeCapture/HostProbe/LoopbackRecorder/WallpaperRecovery均Add-Type成功；壁纸只读取配置验证，未在开发阶段更换壁纸。
- Python分析器三个回归通过：保留演练/答卷/逐槽结果、发现已完成步骤缺件、拒绝ZIP穿越路径。
- 早期`dry-dev3`走到官方步骤，开发过程中脚本增加`--midi-bank`而旧包没有该参数，产生明确失败与可读ZIP；
  后续验收使用**生成包内冻结的脚本**，避免编辑中的工作树改变运行流程。
- 该失败包的重新打包/分析：17步、缺件0、哈希错误0，保留failed而非伪报通过，见`analysis-smoke/`。
- 首轮全资源为931通过/1失败：新增Cabinet等待槽需要命令解析器，既有测试直接`SaveDatFile.Read`未提供ResolveCommand。
  已修正测试上下文而未改变存档codec；Verification定向5项随后通过。完整最终结果见下节。

## 最终构建、测试与套件

- `85076e2`历史冻结版：资源齐全932/932、无资源832通过/100跳过；12/12场景；19步演练18完成、LFT跳过。
  60次运行均为Player，0 watchdog；ZIP分析缺件/哈希错误均0。之后补入PLAY及LMT锚点修正，最终版本见后续记录。
- PLAY集成候选自动生成8份检查点：官方3条前缀/完整路线、样例4条路线；独立检查141 VF条目、105 LSB、13合成GAL、33直接入口及8份检查点通过。
  样例重放分别30,972,953/36,528,216/44,421,821/31,661,176指令，不使用`tmp/p6-play`现成存档。
- 合入PLAY后的无资源全量941项：841通过、100条件跳过、0失败，见`test-main-play-portable.log`。
- 最终代码冻结于`a0c03d9`，套件为工作区`tmp/verify-kit/final-a0c03d9/`；`build-info.json`记录完整提交号、`dirty=false`。
  包含8份实验检查点及普通/真额外2份合法续行基线，每份均记录源/目标/槽数据哈希。
- 最终Debug/Release构建均0警告、0错误；资源齐全941/941，无资源841通过/100跳过，均0失败。
  日志：`build-a0c03d9{,-release}.log`、`test-a0c03d9-{resources,portable}.log`。
- main新增场景准备脚本的23项回归检查通过，证据`scenario-preparation-final/checks.json`；未自行修改runner。
- 最终场景18/18、35个Player阶段全部通过，0 watchdog。使用冻结包Release程序、私有空缓存与`-ForcePrepare`，
  六份准备均重新生成；总734.7秒（准备435.1秒、Player299.4秒），见`scenarios-a0c03d9/{suite,timing}.json`。
- 冻结包独立格式检查通过：141 VF条目、105 LSB、13合成GAL、33直接入口、8份PLAY检查点及2份续行基线；
  核对官方来源字节、全部清单哈希、选槽前后原生/Status/companion字节，见`check-a0c03d9.log`。
- PLAY集成候选26步演练：25完成、真实LFT语料项跳过；82次Player运行、0 watchdog；ZIP缺件/哈希错误均0。
  最终版在此基础上补齐所有指定输入的新槽往返及自动快进。
- `dry-play-integration/steps/automatic/*/compare-1/player/repeat-modes-3000.png`确认LMT下排粒子不再重叠为一点。
- 开发基线命令为工作树中的`verification/Run-Player.ps1 -Configuration Release`；它依赖工作树编译DLL。
  首次误从包内调用该开发脚本因找不到DLL而退出，见`player-a0c03d9.log`；用户入口和最终演练使用包内冻结的`scripts/Start-Verification.ps1`。
- 工作树Release开发基线完整通过，见`player-a0c03d9-release.log`；自动完整性自比较19,212个值、59张逻辑图均齐全且相等。
  slot14带非空PushVar组，读回slot24仍为`before_pop=99`、`after_pop=41`、`db=73`；这些结果均为Player侧验证。
- 冻结包执行`Start-Verification.ps1 -DryRun -IncludeOptional`完整通过：26步中25完成、LFT按预期跳过；
  89次运行全部`actualEngine=Player`，0 watchdog、0失败；8组PLAY章节/结局往返的全部比较均完整，26张命名PLAY基线齐全。
  普通/永久变量差异按原始值保留；续行或结束路线与输入检查点的差异不自动判为互通失败。
- 续做验收：模拟官方23步骤处于running后中断，重新启动自动完成4个子运行；再启动完整结果目录，26步目录均保持不变，未重复运行。
  两次ZIP分析均缺件0、哈希错误0，见`resume-checks-a0c03d9.json`及`analysis-a0c03d9-resumed/`。
- 最终完整反馈：`final-a0c03d9/验证结果-演练-20261114-180419.zip`；SHA-256为
  `353e13b876d7d9ad0a583a0a71f8fe16691155e998620aa285cad84ae5830db7`。
  汇总`acceptance-a0c03d9.json`；结束后自己的Player/CLI/ffmpeg/ffprobe进程残留0，见`process-cleanup-a0c03d9.json`。

## 双击入口修复（2026-11-14）

- 协调者用关闭标准输入的`cmd.exe /c`发现原入口在运行PowerShell前即被cmd错误拆分；之前直接调用`.ps1`的演练未覆盖这一层。
- 仓库模板及最终套件各检查到1个`.cmd`、0个`.bat`。入口改为ASCII、无BOM、CRLF；`.gitattributes`为两种扩展固定CRLF。
  删除`chcp`和批处理中的中文；找不到pwsh时给英文提示，中断说明由PowerShell输出；`pause`后保留PowerShell退出码。
- 新增批处理字节回归及两组真实cmd启动测试：中文/空格路径、关闭stdin、转发参数、退出码0/7；`check-kit.py`同步核验套件内所有批处理字节。
- `tmp/verify-kit/final-a0c03d9`就地更新入口、`scripts/Start-Verification.ps1`和`check-kit.py`。
  这些文件不在资源manifest哈希清单内；`kit-manifest.json`及`build-info.json`哈希保持一致。替换前后哈希见`tmp/p6-kit2/cmd-launcher-fix/updated-files.json`。
- `dotnet build -m:1 --no-restore`为0警告/0错误；设置全部资源/GPU/音色库/媒体变量后`dotnet test --no-build`为944/944通过、0跳过。
  `check-kit.py`通过，包含1个ASCII/CRLF入口及既有全部资源/PLAY输入检查；缺pwsh分支在关闭stdin时输出英文提示并返回1。
- 使用`cmd.exe /c ""<套件>\开始验证.cmd" -DryRun -Only automatic -Output "<证据>/single""`，重定向并关闭stdin：
  退出0、stderr为空、automatic完成、生成1个ZIP；然后去掉`-Only automatic`运行全部必做，18项完成、8项可选跳过、69次Player运行、0 watchdog。
- 从同一`.cmd`再次打开完整进度，退出0，全部26个步骤目录不变；单步、必做和续做三份ZIP分析均缺件0、哈希错误0。
  完整命令、stdout/stderr、进度和分析均在`tmp/p6-kit2/cmd-launcher-fix/`，ZIP移至其`feedback/{single,required,resume}/`。
- 套件根目录没有演练ZIP、`results/`或`results-dryrun/`，首次用户运行会新建进度；`work/bundle`与`work/cold-font-cache`保留，
  仅为.NET解包和字体缓存，不携带实验进度；冷启动步骤仍先预备缓存、等待真实重启。

## 原版启动路径修复（2026-11-14）

- 用户首次实跑时，原版步骤只弹出 LEGUI（`LEGUI - Verify.exe`），游戏没有启动，30 秒后报未找到原版窗口。
  原因：`LEProc -run` 只读 exe 旁的 `Verify.exe.le.config`，每次运行复制出的新目录里没有该文件，LE 便打开 LEGUI 让人新建配置。
  演练用 Player 代替原版，这条路径此前从未执行过。
- 同一路径还有两个潜在问题：`Run-Session.ps1` 用混合 `/` 与 `\` 的路径与 `Get-Process` 的路径做 `-eq` 比较，永远不相等；
  原版是 2007 年前的 Delphi（无 `MainFormOnTaskbar`），`Process.MainWindowHandle` 指向 0×0 的 `TApplication` 窗口，
  前台判定恒为假、真正的游戏窗口会被当作“对话框”采集。
- 修复：启动前写入 ja-JP / 东京时区 / 不提权的 `.le.config`；进程路径规范化后忽略大小写比较；找到进程后持有句柄以便读取退出码；
  新增 `NativeCapture.GameWindow`，跳过 `TApplication` 与零面积窗口，取最大可见非对话框窗口（没有时退回对话框）。
  `Run-Native.ps1` 同步修复。新增 `NativeLaunchTests` 静态回归。
- 验证（不运行原版）：用 32 位 Win32 替身 `Verify.exe`（`tmp/coord/le-fix/stub.c`，仿 Delphi：可见 0×0 `TApplication` 窗口拥有 640×480 游戏窗口）
  走真实 LEProc 与 `Run-Session.ps1 -Engine Native`：无 LEGUI；替身读到 ACP 932、LCID 0411、时区偏移 −540；退出码 0、无 watchdog；
  `save.dat` 复制回结果目录；全部观测选中 640×480 游戏窗口。直接运行时旧逻辑的 `MainWindowHandle` 类名为 `TApplication`，
  `GameWindow` 选中游戏窗口，客户区采集为 640×480。.NET Framework 替身在 LE 下会卡住（LE 已知限制），故改用原生替身。

## 待用户/协调者的边界

- 原版启动、原生非空PushVar、真实IME、多DPI、设备声音/overlay等尚无用户数据；演练不关闭这些问题。
- 真实LFT缺语料：引导明确询问，无则跳过；有则收文件名/字体参数，再准备原设计的字形对照。
- PERF-M1为可选60–120分钟实际游玩，PERF-M3为可选重启后继续；核心标称57分钟，其它三种样例结局可选约12分钟。
- PLAY已纳入全部指定检查点；原版拒读/续行错位/片尾及永久解锁差异仍需用户返回数据。普通/真测分支选择，堕落/生贄仅测合法解锁后的末段与保持。
