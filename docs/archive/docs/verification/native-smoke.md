# P6-NATIVE 无人值守原版冒烟

## P6-KIT6当前配置

KIT6当前为**21项、预算约311秒**，Sweep为**33项、预算约311秒**。
默认新增完整`media-full-directshow`/`media-full-wmp`，focus两种设置、input、host进入默认截图复核；
visual-input要求MAPIN、SELECT和Wave回调；默认集另有四个短地图判别探针。
旧短视频控制移至Sweep，并新增两种完整媒体点击控制及两种Wait=TRUE MovieStop判别项。
完整页包含暂停、overlay、MediaPlay、1000ms MovieStop淡出和显式1300ms等待，与用户套件页面按SHA256核对相同。
当前重建参数、页面签收及协调者预跑见[KIT6说明](kit6.md)。以下保留P6-NATIVE第4轮配置与历史证据，
其中15/29项及206/247秒不代表KIT6的新实测时长。

## P6-NATIVE第4轮历史配置

本阶段交付可重建冒烟包。开发侧运行DryRun、I386替身、独立DirectShow诊断及离线检查；原版由协调者运行。
当前为第4轮，保留协调者`8aa5a7c`共享日志修复和`dd5efe9`的BitBlt像素采样修复；
调查与判读见[第4轮记录](../research/native-p6-round4.md)。

## 生成与运行

```powershell
pwsh -NoProfile -File verification/Prepare-NativeSmoke.ps1
# 默认输出：工作区 tmp/native-smoke/<git短sha>/；目标必须为空。
pwsh -NoProfile -File <pack>/Run-NativeSmoke.ps1
pwsh -NoProfile -File <pack>/Run-NativeSmoke.ps1 -Sweep
pwsh -NoProfile -File <pack>/Run-NativeSmoke.ps1 -Only video-wmv-loose,video-wmv,video-wmp
pwsh -NoProfile -File <pack>/Run-NativeSmoke.ps1 -Only memo-restore -DryRun
```

生成器从tmp副本取得样例runtime、native DLL、样例归档及官方新版LivePlayer，验证路径边界。
默认样例归档来自旧kit的`sample-context/native/Verify.exe`，只读复制；官方源来自`tmp/official`。
媒体按生成脚本/FFmpeg哈希缓存；中间编译包在`tmp/p6-native/build-时间/`供审计。
包内含原版构建、LiveLog、command-map、生成用LSC/构建器源码和只做归档检查的CLI工具。
`probe-notes.txt`说明标题稳定采样、cold/warm分支验收、WMP参考及WMV精确预期限制。
`build/native-dshow/`提供独立诊断源码；它不是原版运行器，不会被冒烟脚本自动执行。
协调者本机需PowerShell7、.NET10、Locale Emulator；不会启动Player游戏引擎。

`-Only`接受逗号分隔列表并自动加入依赖；`-Sweep`选择其余实验，而非在默认集后再全部重复。
DryRun验证计划、附件和依赖，仅输出`dry-run`，不启动任何子进程，也不以Player代跑。

## 默认集：21项，预算约311秒

| id / 类别 | 预计秒 | 硬限 / 无新日志阈值（秒） | 必需产物/尾点 |
|---|---:|---|---|
| automatic | 108 | 150 / 12 | manifest的15个实验槽+slot0、59张save:图；automatic Terminate |
| visual-input | 5 | 18 / 10 | 自动点图/Finish，slot36+visual-input图，供memo恢复 |
| map-probe-large / short / utf8 / select | 各3 | 12 / 6 | 设备级移动/点击；分别判别矩形、名称长度/编码和仅SELECT |
| visual-restore / cabinet-restore / memo-restore | 各7 | 18 / 8 | slot35/38/42、各回调截图；回调Terminate |
| transient-cold / transient-warm | 各6 | 18 / 8 | 各slot30+load/cleanup/story图；cold禁止、warm必需预热页日志 |
| transient-missing | 7 | 15 / 8 | slot31+movie-missing图；入口Terminate |
| repeat-selection | 7 | 18 / 10 | PrevMenu显示，尝试A/B/Finish；slot26+入口Terminate |
| video-mpg / video-avi / video-rgb-avi | 各7 | 14 / 7 | 归档None；slot40+原生GAL中的有效帧；smoke Terminate |
| video-wmp | 7 | 14 / 7 | 已确认的WMV执行参考，UseWMP=1；slot40+GAL，视频帧另列统计 |
| official-sample / official-modern | 各12 | 25 / 12 | 稳定菜单检查点后截图/采样、关闭确认、出口页Calc+exit0 |

恢复页使用本轮automatic或visual-input原版存档；检查输入槽后才启动。
回调保留原实验的观测/Save，末尾Exit换成Wait1200→Terminate；合成直接入口和focus也有≥1200ms提交间隔，
automatic保留原5000ms。独立检查覆盖24个实际保存终点。
短程差异及源文件在构建器中明确可见，不改变原native存档字节或Player/VM读写语义。

## Sweep：33项，预算约311秒

- 自动短项：input、named-cinema、MIDI listen/state/restore、focus两种项目设置。
  MIDI restore使用本轮state的slot46。focus用运行器自己的小窗口离焦5秒，切回后自动Finish。
- 视频判别：MPG-overlay、MPG-loose，各约6秒。
- `video-wmv`归档None、`video-wmv-loose`仅散文件均留Sweep，各约7秒，两者WMV/LSB内容一致且显式UseWMP=0。
  第3轮已确认两者均停Movie；它们声明精确预期限制，按下述规则归类，原始stopped观察保留。
- `media-wait-directshow` / `media-wait-wmp`运行完整用户页的原始`MovieStop Wait=TRUE`变体，分别观察首条MovieStop停滞；
  只按manifest中的精确页/行/类型签名记expected-limit。
- `media-click-directshow`要求`video-click.lsb`回调；`media-click-wmp`要求点击送达游戏进程且完整尾点/slot47/截图齐全，
  但原版没有`video-click.lsb`时记WMP子窗口expected-limit；回调出现仍为complete。WMP点击按下点记录窗口类名/标题/进程号。
- 已确认正常显示的4个lpm-*控制项移至Sweep，每项约4秒。
- 真人项：host、host-functions（只到第一个文件对话框）、menu-layout、sample-start、official-save。
  host/menu使用指定页Wait，host-functions使用已知对话框；样例/官方使用下述循环规则，
  到点后以`stopped + expectedWait=true`结束。
- PLAY/存档人工项：sample-save/restart、normal/true/corrupt/sacrifice、official-10/20/23，
  各预算6秒到标题输入检查点。沿用旧kit冻结检查点，manifest明确记录Player生成来源、输入路径和SHA256；
  本轮不重放Player生成它们，也不宣称已完成手工Load/Save/结局互通。
- audio-stress等自动页已包含在默认automatic；interop-load排除。

四个临时TextIns/MesNew/显式背景判别项在第2轮获得原生确认后退役；完整标题两项继续回归。
206/247秒来自`ddf0164`原版第3轮，不是第4轮预计实测；新包仍以各自summary为准。

**运行期间请勿使用电脑。** 输入会将游戏置前台，使用客户区→屏幕坐标和SetCursorPos，至少120ms悬停后
SendInput左键按下/保持至少100ms/抬起；每项finally恢复光标。`actions`记录实际时序。
transient显式显示Cold load/Warm load，坐标(110,128)/(110,164)，且日志检查实际所选分支。

循环规则：样例选择页第48行While、官方预览选择页第71行Wait，允许页仅该选择页及消息框アイドル時页。
至少3次命中、首末命中跨≥1200ms、最近命中≤1200ms且已有截图才接受；其它页重置区间。
单次经过、突发命中后在别处循环都不接受；持续增长的日志不再妨碍合法等待分类。

## 状态与清理

每次运行复制到包内`work/<id>`，用LEProc `-run`和每程序`.le.config`启动。
在恢复LEProc主线程前加入KILL_ON_JOB_CLOSE Job，子进程继承；finally、Ctrl+C或宿主被直接杀掉均关闭Job。
启动时仅清理本包work路径下旧映像；独占runner.lock防止第二个运行器互相清理。
默认全局截止8分钟，`-GlobalSeconds`可缩短；每项另有硬限及基于合法等待的无日志阈值。
LEProc在没有观察到目标进程或LiveLog时非零退出，记录launcher失败并最多重试两次；目标已出现则不重跑。

LiveLog的进程句柄交接保留极短进程退出码。日志**执行前**写入，终点匹配也不能单独表示成功。
持续打开日志时以FileShare.ReadWrite|Delete增量读取，半行缓存；进程退出后补读完整尾行。
页/行→类型表一次建索引，避免高频轮询时每条日志都扫描整页命令。

| 状态 | 判定 |
|---|---|
| complete | 最终日志恰为指定页/行/类型，exit0，无意外对话框，所有要求槽/GAL归档成员齐全，取得窗口截图 |
| stopped | 提前exit0、停滞、缺输入/输出、未到终点；预期真人等待单列expectedWait |
| crash | 原生非零退出；LE启动失败另注明launcher而非错误归因给Movie |
| dialog | 非预期模态框；记录标题/正文/按钮和截图 |
| timeout | 单项或全局截止 |
| expected-limit | 仅命中manifest声明的原版限制；保留observedStatus和全部证据，不等同于播放成功 |

transient额外检查cold/warm分支；DirectShow合成视频完成时额外要求原生GAL包含有效帧。
`logical/smoke-video.png`、`frames.json`来自`save:smoke-video.gal`，记录颜色/非黑像素统计和`frameVisible`。
第2轮WMP原生GAL为1色/0非黑像素，overlay为9色/10非黑像素，视频表面未进入该截图；
帧统计另列，它们的complete仍只是执行完成。WMV手册边界与对照判读见`probe-notes.txt`。

**精确预期限制**仅由`video-wmv`、`video-wmv-loose`、两个`media-wait-*`以及`media-click-wmp`声明`expectedNativeLimit=true`，不是通用跳过开关：

- Movie/ MovieStop限制的原始分类必须是`stopped`、尾点精确匹配manifest页/行/类型、无新日志达到阈值并因停滞强制结束；
  `media-click-wmp`则必须完整到`entry-video-wmp.lsb:2`、exit0、slot47/截图齐全、点击送达游戏进程且无`video-click.lsb`。
- Movie/MovieStop限制要求exit0、已有窗口截图、该MovieStop之后声明的槽/截图仍全部缺失；停止前已经产生的作者截图是允许的部分证据；
  WMP点击限制则要求完整尾点、slot47及页面截图齐全；两者都不能有对话框、启动失败、缺输入及采集/尾读/清单等证据错误。
- 命中才置`status=expected-limit`、`nativeLimitMatched=true`、`failure=false`；Movie/MovieStop保留`observedStatus=stopped`，WMP点击保留`observedStatus=complete`。
- 崩溃、弹框、持续日志造成的超时、提前自然退出、错尾点、Movie之后缺产物、WMP点击未送达游戏进程均不豁免。
  如果环境改善并真正完成，仍记录`complete`，不会强行变成预期限制。
- summary新增`completeCount`、`expectedWaitCount`、`expectedNativeLimitCount`、`failureCount`；
  `expected-limit`和明确的真人等待不计失败，其它异常仍计入。`expectedNativeLimit`只表示声明，匹配次数以`nativeLimitMatched`为准。

关闭时只接受manifest中该项目的精确ExitPrompt及Yes/OK按钮，其它弹窗仍判异常。
官方在稳定菜单检查点后才保存`captures/title-ready.png`并采样，永久白屏仍拒绝。
`dd5efe9`使用与截图相同的BitBlt+GetDIBits客户区像素采样，避免跨进程GetPixel误报；两种标题原版重跑均已确认。
result记录`closeCheckpoint`、`visualSampleMs`、`visualSampleCapture`；完整背景、菜单和视频动态仍需审核PNG。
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
覆盖35种分类/缺依赖/正常关闭/人机等待场景，持续FILE_APPEND_DATA日志、半行和退出补尾、
循环/回调/分支正反例、白色过渡→彩色标题/永久白屏/非稳定菜单、模拟输入时序、
极短崩溃句柄、闭stdin、全局截止、宿主死亡后的父子进程清理及上轮残留清理。
新增7种限制分类正反例：精确停滞、崩溃、弹框、忙循环、提前退出、错尾点、改善后完成。
证据`tmp/p6-native/round4/stub-final/self-test.json`。本轮全资源测试1027通过、0跳过。
最终提交及包身份在`build-info.json`；本轮未生成新的完整用户交付kit。

第4轮验收证据（均位于`tmp/p6-native/round4/`）：

- `build-candidate.log`：0 warnings / 0 errors。
- `tests-resources.log`：1027/1027、0跳过；样例、官方、解包、GPU、SoundFont、FFmpeg及媒体全资源测试。
- `check-candidate.json` / `audit-candidate.json`：35个实际归档、3855份LSB，44项计划；
  24个保存终点、11个观察型及2个关闭型轮询检查点。
- `check-intermediate.json` / `audit-intermediate.json`：中间完整构建37归档/3861份LSB。
- `directshow-summary.json` / `directshow-noindex-summary.json`：60+24项独立I386矩阵、WMV payload哈希及实际ASF头/索引。
- `static/`、`directshow/asf-*.jsonl`、`le/results.json`：只读DLL建图分析、显式ASF Load及LE诊断程序对照。
- `check-final.json` / `audit-final.json`及`dry-final-*.log`：最终SHA目录的独立审计和默认、Sweep、Only依赖演练。

第3轮已确认标题采样、真正cold/warm分支及两种DS WMV停滞；第4轮使用WMP作WMV执行参考。
独立DirectShow矩阵84/84完成，证明本机通用32位解码、RGB24及索引变体可用；原版具体挂起调用仍未动态定位。
最终包交由协调者再跑完整默认集和Sweep。
