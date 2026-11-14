# P6-MIDI 验收记录（2026-11-14）

## 范围与合并

分支 `p6-midi` 从 `main 26d2938` 开始；交付前以 `e6437ae` 合并 `main bc2cb7f`，保留 P6-VISUAL 全部代码和文档。
合并只有 compatibility / IDA 地标的尾部追加冲突，双方条目均保留。相对该 main 的 `Core`、`Cli` 源码差异为空。
新增 Windows DLS 内存转换、音色库发现/日志/选项、MIDI 状态追溯 seek、可选带许可 SF2 发布和渐进测试竞争修复。

设计与边界见 [`audio.md`](../design/audio.md#p6-midi)、D011、COMP-MIDI-01～05；选项集中在 `GameOptions.cs`，
来源顺序集中在 `MidiBank.Candidates`。没有加载原版运行时或 live.dll，没有运行原版游戏或桌面自动化。
IDA 只用 `p6_media_runtime`，九个入口命名、四处关键注释，已成功保存原 `tmp/ida_media/Game_runtime.exe.i64`。

## 构建与自动验证

以下证据均位于工作区 `tmp/p6-midi/`。命令在 `wt/p6-midi` 执行。

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| `dotnet build -m:1` | **0 警告 / 0 错误** | `build-final.log` |
| 有资源 `dotnet test --no-build` | **931 通过 / 0 失败 / 0 跳过**，200.699 秒 | `tests-all-final.log` |
| 无资源 `dotnet test --no-build` | **831 通过 / 0 失败 / 100 跳过**，3.423 秒 | `tests-no-resources-final.log` |
| 发布 EXE `build/run-scenarios.ps1 -Coverage` | **12/12 场景、25/25 阶段**通过，0 watchdog | `scenarios/suite.json`、`scenario-summary.json` |
| 4 路 × 20 次渐进音频压力测试，与全量测试/trace 并发 | **80/80 进程退出0**；240通过、80个OGG门控跳过，最长3.187秒 | `stress/summary.json`、逐轮 `test.log` |
| 默认/可选 SF2 两种 `build/publish.ps1` | 均成功；默认0个库，可选库与许可2文件，清单哈希一致 | `publish-{default,with-bank}/manifest.json`、`publish-check.json` |
| 发布脚本负例 | 缺许可、系统DLS均在发布前拒绝 | `publish-rejections.json` |

有资源环境：`LM_SAMPLE_GAME=tmp/p6-midi/resources/game` 为原样拷贝；`LM_OFFICIAL_DIR=tmp/official`、
`LM_SAMPLE_EXTRACT=tmp/game_pylm`；`LM_GPU_TESTS=1`；`LM_SOUNDFONT=tmp/soundfonts/GeneralUser-GS-1.471.sf2`；
`LM_FFMPEG=tmp/p6-media/ffmpeg/ffmpeg-master-latest-win64-lgpl-shared/bin/ffmpeg.exe`、`LM_TEST_MEDIA=tmp/p6-media/media`。
无资源轮清除这七项。TEMP/TMP、LM_TEST_OUTPUT、LM_EVIDENCE_DIR 指向本任务证据目录。
使用样例副本是为了让已有 verification 测试按语料路径派生的 kit 也留在本任务目录，原 `exapmle/` 只读。

首次并发全量为930通过、1失败：新增发现测试对未规范化的混合 `/`、`\` 路径作字符串断言。
已对测试期望路径 `GetFullPath`，最终两轮重新全量通过。它不是音频/VM 失败；原日志 `tests-all.log` 保留。

## 渐进测试超时的根因

协调者提供的 P6-VISUAL 失败恰在 `seek=0 block=16 name=a pos=341.3333ms`。
当前源帧16384 → 公共TimeSpan截到100ns → 旧等待辅助函数用double向下取整 → 16383，落在已淘汰页3。
负载改变淘汰与断言的顺序，因此单独运行常通过，后台一旦先淘汰便永远等不到该页。

修复为 Int128 向上换算；播放/重采样相位不变。新回归先等待仅新窗口才有的第26页，证明旧页已淘汰，
然后用 **TimeSpan.Zero** 检查当前位置。暂时换回旧公式时49ms内稳定失败，证据 `boundary-old-formula.log`；
修复后此回归和两个独立voice、循环、fade的逐样本比较在80次并发运行均通过。
没有靠提高原渐进测试的10秒限制解决问题。新seek测试不再用500ms墙钟作为语义断言，延迟另用真实perf记录。

## 音色库、响度与 seek

本机系统 DLS 为 **3,440,660 字节、235乐器、1498 region、495波形**，GM128和9鼓组齐全；
输出内存 SF2 **3,421,848 字节**，没有生成磁盘音色库。7种程序及鼓音均非静音，合成正弦夹具验证
region wsmp、DLS2覆盖、衰减、声像、sustain与release，坏RIFF/无效cue拒绝。
单次转换观测约277ms；最终全量测试并发环境为975.922ms、累计分配92,931,824字节（不是常驻内存），
见 `tests-all-final/midi-system/conversion.txt`；独立Player后台加载约203～206ms。

系统库两首样例BGM前10秒：DS-ba04峰值/RMS **0.356513/0.059827**，深层BGM **0.086945/0.015251**，均无clipping；
OGG DS-ba12o对照 **0.433721/0.072874**。记录在 `tests-all-final/midi-system/sample-levels.txt`。
保持DLS衰减并补偿MeltySynth内部0.4系数，采用0.5 master gain，未做逐曲归一化。

原同一深层slot2复制后隐藏运行30秒，播放/墙钟上限为30000/50000ms：

| 来源 | 欠载帧 / 48kHz时间 | 日志 |
| --- | ---: | --- |
| P6-MEDIA旧版GeneralUser | 72000 / 1500ms | `tmp/p6-media/soak/sample-deep` |
| 本分支 auto → gm.dls | **0 / 0ms** | `deep-auto-fixed/perf.jsonl`；bank加载206.5ms |
| 本分支显式GeneralUser | **153 / 3.19ms** | `deep-sf2/perf.jsonl` |
| 合并后默认发布包，slot2 → gm.dls | **960 / 20ms** | `published-deep/perf.jsonl` |
| 同发布包，从头 → gm.dls | **0 / 0ms** | `published-start/perf.jsonl` |

深层三轮均达到≤100ms目标；默认发布包确实自动读取系统库（205.7/203.3ms），没有soundfont参数或环境变量。
全部退出0。`check-player.ps1` 保留复现参数，全部为隐藏窗口且有双超时及外层watchdog。
早期 `deep-auto/` 是未同步最新Media输出的开发EXE记录，不属于最终验收；使用表中明确的修正轮次。
不seek的正常MIDI仍走既有MidiFileSequencer，与整段渲染逐样本一致；seek以有序状态事件重建，旧note及效果历史不重放。

## trace、存档与发布

两款各跑 `trace --steps 1000000 --time-ms 600000 --fast --show-text --events --save-at 100000`。
与 P6-VISUAL 合入main的 `trace-merged26-{sample,official}.log` 排除唯一performance行后，
**11732 / 24694 行完全一致**。fresh-VM指纹：

- 样例：`6c0dfef8ef0425fb2dc339691a57f488274367cbc401800f7df0621d378e96d7`
- 官方：`bd6f615db6775b747898e07bd21bd8355e07f7819d500e3af68abc8ed79dcdc6`

证据 `trace-comparison.json` 与 `trace-*-utf8.log`；最初PowerShell转码损坏的 `trace-sample.log/trace-official.log`
保留但不参与比较，正式日志由子进程直接写UTF-8字节。

默认ReadyToRun单文件：Player **40,641,432**、CLI **94,111,983**字节。
可选包含 GeneralUser 31,281,186字节及其2252字节许可；所有25个场景阶段都从包旁自动发现此SF2，
例如 `scenarios/sample-toolbar/player.log`，无需 `--soundfont`。

## 差异与交接

- DLS读出全部实际connection；力度attack以每8个力度为一区间取中点、CC1深度固定50cents、负LFO音量相位近似。
  条件CDL/压缩或多声道wave不支持；不会把这些范围写成完整DLS2支持。
- seek从默认controller状态重建，和原版保留设备残态/前驱事件游标不完全一致；暂停、普通循环仍沿用PCM窗口策略。
  原版PCM之外的GS SysEx、复音抢占、滤波和重触发仍不是设备仿真。
- 用户实机实验 **MIDI-M1～3** 已列于audio.md：同片段音色/响度/效果、读档/暂停/循环的控制器与长音、非默认MIDI设备及设置持久化。
  默认dry的依据是外部MSGS实验，不能以本轮非静音/电平测试冒充原版听感等价。
