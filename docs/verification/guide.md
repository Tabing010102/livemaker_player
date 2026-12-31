# 实机引导、采集与扩展契约

## 进度与运行

- `verification/guide-steps.json`和`guide-midi.json`声明步骤/时长/运行顺序/导入关系/比较槽/问题；核心约50–60分钟。
  `guide-extra.json`可在生成时经`-ExtraSteps`附加新任务。ID必须唯一。
- `Run-Session.ps1` 在用户实测或协调者预跑中启动指定的 LE 原版副本；DryRun 入口把引擎改为 Player。
  Player始终有`--timeout-ms`和`--wall-timeout-ms`；外部watchdog与finally清理子进程。
  演练用隐藏/虚拟时钟和合成输入，答卷一律“未观察”，`actualEngine=Player`、`dryRun=true`明确记录。
- `progress.json`临时文件写好后原子替换；记录running/completed/skipped/failed、UTC时间和每轮目录。
  已完成/已跳过的用户项默认不重做，失败/中断可续做；用户入口也跳过协调者的 completed/failed。`-Only id1,id2` 定向选择，`-Redo id` 重做本入口有权复测的项。
  结果目录有独占锁，拒绝同目录并发；manifest与build-info双哈希防止换版误续做。
- 原版复制到`kit/work/native-<uuid>`，存档收集到结果树；不会写入原始样例。
  主机检查记录显示像素/DPI、winmm音频/MIDI输出名；设备名不能证明实际输出，另询问非默认映射器。
- `先读我.txt`和`.cmd`是用户入口；脚本与JSON定义、NativeCapture/HostProbe源码均随生成包提供。
  批处理内容仅ASCII、无BOM、CRLF换行，由`.gitattributes`固定；中文提示由PowerShell输出，批处理保留其退出码。
  验收必须经过`cmd.exe /c`并关闭标准输入，覆盖中文/空格路径、参数传递和完整必做流程，不能只直接调用`.ps1`。
- 独立检查器始终核对每份VF的CRC、清单SHA和散文件；相同名称+SHA的LSB/GAL只做一次pylivemaker解析/像素解码，
  后续入口复用该次已验证结果，避免数十份直接入口重复解码相同2048平方大图。不同字节和LPB入口仍独立验证。

## 采集与隐私边界

- SF-01/02以50ms目标周期采集窗口，记录仅当前测试窗口前景时的左键/Enter状态。
  依据确认LOAD的点击挑选0/100/250/500/1000/5000ms附近帧；外部采样有调度误差，不声称精确原生帧钩子。
- 壁纸路径/布局只放`kit/work/wallpaper-recovery.json`，不入反馈；IDesktopWallpaper保存各显示器图片、纯色、启用状态和幻灯片列表/间隔/随机顺序。
  Host步骤前备份、finally恢复；终端被强制关闭后，再次启动先恢复。测试网页标签由用户关闭。
  幻灯片恢复的是配置，Windows接口不提供精确剩余换片时间。
  文件对话框明确只选套件内“测试文件/中文路径”。
  引导不会截宿主接口的文件选择对话框，也不会在其它程序处于前景时截游戏窗口；该期间仅记录状态和`captureSuppressed`，避免把遮挡内容当游戏证据。
- ZIP只包含结果树答卷、日志、PNG/GAL、测试save.dat、比较报告及哈希清单；排除程序、媒体、资源与缓存。
  不录全桌面，不收集账号/进程/网络/个人文件。用户选择允许后，仅media和midi-bank步骤启动WASAPI loopback，
  先提示关闭其它发声程序；它包含默认输出设备的全部系统声音。用户可选只填听感。
  `LoopbackRecorder.cs`直接调用Windows COM，无第三方依赖；保存原设备mix format WAV、QPC对齐的静音间隙、
  48kHz等实际格式、峰值/RMS（float32/PCM16）、packet discontinuity和错误。设备不可用时留下原因并继续主观提问。
  录音在每个子进程finally停止，不驻留；DryRun不录系统声音。开发用自己的Player完成真实loopback非零波形检查。
  `player.log/console.log`保留实际`MIDI bank: ...`来源行，分析器汇总；MIDI步骤强制system，不受LM_SOUNDFONT污染。
- `analyze-feedback.py`直接读取ZIP，不提取未知内容；拒绝路径穿越/重复条目、核验哈希，输出summary.md/json：
  每步状态/问答/备注、逐槽变量比较、截图差异计数及缺失文件。`report.json` 的 `complete` 表示观测完整，`equal=false` 需结合缺项和差异判读。

## 可选实验

PERF-M1 是60–120分钟的真人游玩，当前步骤标为 deferred；PERF-M3 先用20秒预备同一字体/发布包缓存，记录 boot 时间并退出，
用户重启后才执行，并排在所有Player启动之前。三次保持空游戏存档和同一字体缓存；预备运行让字体索引/包解压状态一致，第一次OS冷页与后两次暖页分开记录。
DryRun只标模拟，不声称真的重启或完成长玩。多DPI/第二设备可选，缺第二屏不阻塞核心。
LFT步骤只问询真实语料；没有字体资源时明确跳过，不能用合成字体代替原设计的灰阶/行方向/基线证据。

## 增加步骤与导入存档

`guide-extra.json`增加稳定ID、references、instructions、runs、questions。run可指定：

- `game`：相对套件目录（含native、loose或recording-settings.json）；不填则走cases/`case`。
- `import`：`#套件相对路径`、`@前步骤/相对结果路径`，或本步运行目录下的相对路径。
- `loadSlot`、`soundFont`（套件相对路径）、`midiBank`、`inactive`、`seconds`、`scenario`、`dryScenario`。
- `automated`只允许带scenario的Player，用隐藏/虚拟时钟和240秒墙钟上限生成PLAY视觉基线、读回原版重存；不等待真人确认。
- `compare`：reference/player为运行目录，slot省略表示全部自动观测。

近结局存档应与对应最终脚本一起复制；原版经游戏UI加载，Player可loadSlot。MIDI听感分默认系统gm.dls与指定SF2，
所有Player进程清除继承的LM_SOUNDFONT后显式选择，避免测试环境污染。改动引导或脚本后重新构建并生成到空目录，
不能只替换程序并继续旧manifest进度。资源来源与哈希需写build-info或对应输入清单。

目前两条线均已接入：Prepare自动重放、生成8份选槽输入和结局基线；中章往返并入sample-save，新增4项必做及3项可选结局步骤。
官方10/20/23、样例中章/四种最终分支都有独立副本，均要求原版新槽重存；隐藏Player读回、推进、截图，完整变量与Status由比较器导出。
官方23先确认标题/第二周目解锁，再进入下一可保存页重存。反馈附场景JSON、命名基线和原版帧索引；协调者按文字/菜单/片尾位置人工配对，不按启动毫秒自动配对。
生成目录保存完整来源链，反馈仅复制小型 inputs.json 及本次使用的 imported-save.dat。当前职责、槽位与判读见[实机验证指南](README.md#实验索引)。
