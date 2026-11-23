# 原版无人值守冒烟

协调者用此包在临时副本上判别原版能否启动、接受输入、继续执行和写出预期槽/图。用户对照 Player 与设备时走[完整套件](README.md)。**每项的依赖、预算、必需产物和精确尾点以本次 `smoke-manifest.json` 为准**；旧轮的项数/总用时不是当前预算。

## 生成与选项

先有同一干净提交的完整套件（含 `play-inputs/inputs.json`、样例归档及原生 DLL 副本）。从仓库根执行：

```powershell
pwsh -File verification/Prepare-NativeSmoke.ps1 -ReferenceKit $kit
pwsh -File "$pack/Run-NativeSmoke.ps1" -DryRun
pwsh -File "$pack/Run-NativeSmoke.ps1"
pwsh -File "$pack/Run-NativeSmoke.ps1" -Sweep
pwsh -File "$pack/Run-NativeSmoke.ps1" -Only video-wmv-loose,video-wmv,video-wmp
```

`$pack` 默认是工作区 `tmp/native-smoke/<提交短 SHA>/`，须为空；可显式传 `-Output`、`-ScratchDirectory` 和输入路径，原版输入取自 `tmp` 副本。生成器核身份、随包提供构建源码/命令地图、生成素材及归档审计。`-Only` 接逗号列表并递归带入依赖；`-Sweep` 选另一组，`onlyExplicit` 项须点名。DryRun 只检查清单、附件、截止时间与端点，不启动任何引擎。

默认覆盖 automatic、输入/地图/Wave、标题、离焦、冷暖恢复与完整 DirectShow/WMP 页面；Sweep 和显式专项用于短视频、循环等待、地图边界、载入/重存/角色显隐等判别。恢复使用本轮依赖的槽，路线种子另存来源 SHA。`complete` 的控件标签、稳定菜单、视频表面和实际点击反馈还须看 PNG；检查点能显示不等于读后可点。具体选项见[构建器](../../src/LiveMaker.Core/Verification/NativeSmokeBuilder.cs)和[运行器](../../verification/Run-NativeSmoke.ps1)。

## 判定与证据

| 结果 | 判据 |
|---|---|
| complete | 指定页/SourceLine/命令类型到尾、exit 0、无意外模态框，有截图且所需槽和 `save:` GAL 均齐；有正向动作/图像断言的项还须满足其条件。 |
| stopped / expectedWait | 提前退出、停滞、缺件或未到尾是 stopped；只在指定真人输入/对话框/轮询检查点标 expectedWait。轮询要连续在允许页、≥3次且跨度≥1200ms、最近一次≤1200ms并有截图；岔到别页重置。 |
| crash / dialog / timeout | 原生异常退出 / 非预期模态框（保留文字、按钮、图）/ 单项或全局到时。LE 启动故障与游戏故障分开。 |
| expected-limit | 只豁免清单**具体签名**。保留 observedStatus、原始原因/尾点/产物；`expectedNativeLimit` 是声明，实际匹配看 `nativeLimitMatched`。其它异常不豁免；恢复正常记 complete。 |

- **DS WMV / MovieStop Wait**：只有声明限制的对照项，停在指定 Movie/MovieStop 页/行/类型、无新日志至阈值、强制结束且 exit 0，有窗口图、后继槽/图全缺、无对话框/启动或证据错误才匹配。完整媒体页保1000ms淡出＋1300ms显式等待。WMV 用 WMP 作执行参考；WMP/overlay 的黑色原生 GAL 不是“没有播放”的证据。
- **WMP 点击**：完整到 `entry-video-wmp.lsb:2`、exit 0、slot47/必需图齐，点击落在游戏进程中却无 `video-click.lsb` 才记该子窗口限制；有回调仍是 complete。DirectShow 对照需要回调。用户的 WMP 页面不要求点击。
- **输入与截图**：瞬态 cold 禁预热页，warm 必须有预热日志。标题等稳定选择/idle 后才以和截图同源的 BitBlt/GetDIBits 采样。原版前景输入会移动鼠标（至少120ms悬停、按住至少100ms），运行期间独占桌面。`actions` 留实际坐标/时序，结束恢复光标。
- **运行边界**：LE、.NET 10、PowerShell 7。每次在包内独立 work 副本运行，启动即加入 KILL_ON_JOB_CLOSE Job；独占锁，仅清本包残留。默认全局480秒，可用 `-GlobalSeconds` 调整，各项另有硬限及无日志阈值。无目标进程/无 LiveLog 的 LE 失败至多重试两次。只接受该项精确的正常退出提示。日志共享增量读取、缓存半行，进程退出再读尾行、保存退出码；日志在执行前写入。
- 保留 `results-时间/summary.json`/txt、各项 `last-command.json`、`dbglog.txt`、`probe-livelog.txt`、`captures/`、输入和输出 save.dat、视频 `frames.json` 或立绘像素证据。summary 区分 complete / expectedWait / expectedNativeLimit / failure。原版逻辑图、窗口显示面、循环录音是不同通道。

改运行器时可用[替身自测](../../verification/Test-NativeSmoke.ps1)（隔离输出目录）、[独立格式检查](../../verification/check-kit.py)、[原生 LSB 审计](../../verification/audit-native-lsb.py)。如需复核当时的用时、过滤器矩阵、探针退役理由或替身记录，见[原冒烟指南](../archive/docs/verification/native-smoke.md)。
