# P6-NATIVE 无人值守原版冒烟

本阶段交付可重建冒烟包。开发侧仅运行DryRun、I386替身及离线检查；原版由协调者运行。
调查、地址与未定论边界见[阻塞调查](../research/native-p6-blockers.md)。

## 生成与运行

```powershell
pwsh -NoProfile -File verification/Prepare-NativeSmoke.ps1
# 默认输出：工作区 tmp/native-smoke/<git短sha>/；目标必须为空。
pwsh -NoProfile -File <pack>/Run-NativeSmoke.ps1
pwsh -NoProfile -File <pack>/Run-NativeSmoke.ps1 -Sweep
pwsh -NoProfile -File <pack>/Run-NativeSmoke.ps1 -Only video-mpg,video-avi,video-wmv,video-rgb-avi
pwsh -NoProfile -File <pack>/Run-NativeSmoke.ps1 -Only memo-restore -DryRun
```

生成器从tmp副本取得样例runtime、native DLL、样例归档及官方新版LivePlayer，验证路径边界。
默认样例归档来自旧kit的`sample-context/native/Verify.exe`，只读复制；官方源来自`tmp/official`。
媒体按生成脚本/FFmpeg哈希缓存；中间编译包在`tmp/p6-native/build-时间/`供审计。
包内含原版构建、LiveLog、command-map、生成用LSC/构建器源码和只做归档检查的CLI工具。
协调者本机需PowerShell7、.NET10、Locale Emulator；不会启动Player游戏引擎。

`-Only`接受逗号分隔列表并自动加入依赖；`-Sweep`选择其余实验，而非在默认集后再全部重复。
DryRun验证计划、附件和依赖，仅输出`dry-run`，不启动任何子进程，也不以Player代跑。

## 默认集：19项，脚本预算201秒（约3–4分钟，含启动开销目标≤5分钟）

| id / 类别 | 预计秒 | 硬限 / 无新日志阈值（秒） | 必需产物/尾点 |
|---|---:|---|---|
| automatic | 90 | 140 / 12 | manifest的15个实验槽+slot0、59张save:图；automatic Terminate |
| visual-input | 5 | 18 / 10 | 自动点图/Finish，slot36+visual-input图，供memo恢复 |
| visual-restore / cabinet-restore / memo-restore | 各6 | 18 / 8 | slot35/38/42、各回调截图；回调Terminate |
| transient-cold / transient-warm | 各5 | 18 / 8 | 各slot30+load/cleanup/story图 |
| transient-missing | 7 | 15 / 8 | slot31+movie-missing图；入口Terminate |
| repeat-selection | 7 | 18 / 10 | PrevMenu显示，尝试A/B/Finish；slot26+入口Terminate |
| video-mpg / video-avi / video-wmv / video-rgb-avi | 各6 | 14 / 7 | 每种一个进程，slot40+smoke-video图；smoke Terminate |
| official-sample / official-modern | 各12 | 25 / 12 | 标题Wait截图、自动关闭及确认，出口页Calc+exit0 |
| lpm-sample-xml / lpm-official-binary / lpm-official-xml / lpm-official-image | 各4 | 12 / 6 | 2.5秒显示、截图、smoke Terminate |

恢复页使用本轮automatic或visual-input原版存档；检查输入槽后才启动。
回调保留原实验的观测/Save，末尾Exit换成Terminate，避免恢复后重新播放automatic后半段。
短程差异及源文件在构建器中明确可见，不改变原native存档字节或Player/VM读写语义。

## Sweep：24项，脚本预算203秒，目标≤5分钟

- 自动短项：input、named-cinema、MIDI listen/state/restore、focus两种项目设置。
  MIDI restore使用本轮state的slot46。focus保留设置差异，自动Finish；不代替真人失焦/设备听感验收。
- 视频判别：WMP-WMV、MPG-overlay、MPG-loose，各约6秒。
- 真人项：host、host-functions（只到第一个文件对话框）、menu-layout、sample-start、official-save。
  捕获第一个预期Wait/已知对话框后以`stopped + expectedWait=true`结束。
- PLAY/存档人工项：sample-save/restart、normal/true/corrupt/sacrifice、official-10/20/23，
  各约8秒到首个等待点。沿用旧kit冻结检查点，manifest明确记录Player生成来源、输入路径和SHA256；
  本轮不重放Player生成它们，也不宣称已完成手工Load/Save/结局互通。
- audio-stress等自动页已包含在默认automatic；interop-load排除。

输入为目标窗口的Win32消息，协调者应让窗口可见。若某版本只接受设备级输入，菜单会到Wait并被标为stopped，
不会假报完整执行；repeat至少越过创建的证据可由尾点与PNG取得，后续按原版反馈调整输入方式。

## 状态与清理

每次运行复制到包内`work/<id>`，用LEProc `-run`和每程序`.le.config`启动。
在恢复LEProc主线程前加入KILL_ON_JOB_CLOSE Job，子进程继承；finally、Ctrl+C或宿主被直接杀掉均关闭Job。
启动时仅清理本包work路径下旧映像；独占runner.lock防止第二个运行器互相清理。
默认全局截止8分钟，`-GlobalSeconds`可缩短；每项另有硬限及基于合法等待的无日志阈值。
LEProc在没有观察到目标进程或LiveLog时非零退出，记录launcher失败并最多重试两次；目标已出现则不重跑。

LiveLog的进程句柄交接保留极短进程退出码。日志**执行前**写入，终点匹配也不能单独表示成功。

| 状态 | 判定 |
|---|---|
| complete | 最终日志恰为指定页/行/类型，exit0，无意外对话框，所有要求槽/GAL归档成员齐全，取得窗口截图 |
| stopped | 提前exit0、停滞、缺输入/输出、未到终点；预期真人等待单列expectedWait |
| crash | 原生非零退出；LE启动失败另注明launcher而非错误归因给Movie |
| dialog | 非预期模态框；记录标题/正文/按钮和截图 |
| timeout | 单项或全局截止 |

关闭时只接受manifest中该项目的精确ExitPrompt及Yes/OK按钮，其它弹窗仍判异常。
官方近乎全白标题增加拒绝检查；完整背景、六项菜单和视频实际运动/声画同步仍需审核关键PNG。
`complete`是运行/产物验收，不是逐像素一致或所有设备行为的证明。

输出`results-时间/summary.json`、`summary.txt`；每项包含尾命令、exit、时间、缺槽/图、对话框、截图路径，
并保留`dbglog.txt`、`probe-livelog.txt`、`last-command.json`、导入/输出save.dat。控制台每项一行。

## 开发验收

```powershell
pwsh -NoProfile -File verification/Test-NativeSmoke.ps1 -Output <workspace>/tmp/p6-native/selftest-new
uv run --no-project --with pylivemaker python verification/check-kit.py <pack>
uv run --no-project --with pylivemaker python verification/audit-native-lsb.py <pack> `
  --sample <workspace>/exapmle/G-RJ124341-Ver1.07/Game.exe --output <evidence>/native-audit.json
```

替身是`verification/native-log/SmokeStub.c`，独立I386程序，带零尺寸TApplication形态。
覆盖13种分类/缺依赖/正常关闭/人机等待场景、极短崩溃的句柄保留、闭stdin、全局截止、
强杀宿主后父子进程清理、上轮残留清理。证据`tmp/p6-native/selftest-verified/self-test.json`。
全资源测试1024成功、0跳过；6M trace与指定协调者日志比较，只排除performance行。
最终提交及包身份在`build-info.json`；本轮未生成新的完整用户交付kit。

本轮验收证据：

- `tmp/p6-native/build-final.log`：0 warnings / 0 errors。
- `tests-resources.log`：全资源1024/1024，0 skipped。包含样例、官方、解包、GPU、SoundFont、FFmpeg及媒体变量。
- `trace-6m/comparison.json`：与`tmp/coord/trace-6m-392f02f-utf8.log`的1117行一致，只排除performance行。
- `check-stage.log` / `audit-stage.log`：中间构建37归档、3861份LSB；`check-smoke-final.log` / `audit-smoke-final.log`：
  34个实际原生归档、3749份LSB，43项计划（复用归档的真人检查点按独立进程运行）。
- `regressions.json`：旧官方exit_lsb被新规则拒绝；旧两个XML106确认低于原生阈值。
- `dry-final-default.log` / `dry-final-sweep.log` / `dry-final-only.log`：默认、Sweep及Only依赖演练。

这些是开发侧验收；B2白屏和Movie故障点仍按研究记录保持开放，等待协调者返回原生结果目录。
