# 长时间运行、缓存预算与启动性能（P5-PERF）

日期：2026-11-14。性能对照基线 `main@fb3c369`；诊断基线 `71f7f52` 仅增加采样，不改变缓存策略，优化对照为 `2670f06`。
已合并 `main@86cb698`（`af31ff5`），保留 P4-ACC2 的 `--coverage` / `-Coverage` 和存读档修复；
交付前再合并最新 `main@a1e55df`（`7f2306c`，P6-KIT），并重新完成构建、双轮测试、trace 与默认/AOT 十场景。
本线没有自行修改 Core/VM、指令调度、音频位置算法或存档格式；相对于最新 main 的 Core 差异为空。
证据统一位于工作区 `tmp/p5-perf/`，不含入库游戏资源。

## 1. 预算与引用规则

| 选项 | 默认 | 计费与保护范围 |
| --- | ---: | --- |
| `--image-cache-mb` | 256 MiB | GAL 全部合成帧、普通 RGBA、控件裁片；条目数是源文件数 |
| `--texture-cache-mb` | 256 MiB | 已上传 RGBA 纹理，按 width×height×4；条目数是图像对象数 |
| `--audio-cache-mb` | 128 MiB | 解码 float32 PCM；同内容哈希共享，按真正分配的样本数计费 |
| `--font-atlas-mb` | 32 MiB | RGBA 字体纹理，按 width×height×4；最近重建帧最小工作集可超额 |

预算面向普通 8 GB 机器；单位是二进制 MiB，接受非负整数，图像/音频设 0 表示仅保留工作集。
CPU/GPU/PCM 为 LRU，在完整帧提交后回收；原生 GPU 创建/销毁始终在渲染线程。
保护集合包括所有 SceneGraph 对象的 SOURCE 属性（含不可见、后台、Cabinet），LPM 的全部状态/预览图，
当前 Cinema 的时间线资源、控件动画、文本行内图，以及呈现列表中的图片和过渡遮罩。
一个动画源按整组帧保留；图片被布局或转场继续引用时也不回收。CPU 淘汰同时使对应 GPU 项失效，
避免 GPU 字典的强键继续保活 CPU 像素。语言切换、mem/save 修订仍走原先的显式失效语义。

**预算不是进程硬上限。** 必需场景或已加载声音超过预算时保留它们，采样的 `pinnedBytes` 给出超额原因；
分配/解码中的临时缓冲、VM/脚本/历史、SoundFont、字体源、驱动私有开销另计。
`renderTargets` 单列三个主场景面及实际 Cinema 面，估算每像素 4 字节颜色＋4 字节深度；空闲 Cinema 面及时释放。
字体来源缓存 `fontFaces` 计 sfnt 数组字节，FontStashSharp 内部结构不假装包含在 atlas 字节中。

### 音频选择

原先缓存按 8 条 FIFO 限制，大曲和小音效同价；现在以 PCM 字节 LRU 计费。
仍由已加载声音持有的 clip（含暂停/已结束、可再次 Play 的对象）保留，VM 释放声音后才能淘汰。
SoundFont 每个音频宿主只解析一次，每曲建立独立合成器，保持 MIDI 初始控制器状态。
解码器内部数组转移所有权，公共 `AudioClip` 构造器继续复制调用者缓冲。

以下为 P5-PERF 当时的选择；P6-MEDIA 已用有界预取替代，见本文末尾和 [`audio.md`](audio.md)。
P5-PERF 采用任务允许的 MIDI 合成结果预算方案，未改分段合成或 OGG 实时流式。
NVorbis 支持分块读取，但现有混音器允许任意 seek/跨尾插值/多声音共享，音频回调约定不读文件、不解码、不分配；
直接换成按需解码会把缺页等待移入回调，后台预取又需要尚未定义的欠载/seek 同步策略。
因此本次保持整段波形与位置确定性，明确保留大曲同步合成卡顿；不以静音填充或改变播放时钟掩盖未就绪资源。
`AudioCacheParityTests` 使用独立 MeltySynth 正向整段合成，对共享 SoundFont 的两次合成及 seek/loop/fade 逐样本严格相等；
OGG 用独立 NVorbis 4096 帧分块读取对照整曲，含已有 2048 帧 EOS 补零样本，误差容限为 **0**。

### 字体与普通主循环

- 系统索引冷扫只读 sfnt 目录、name 与 OS/2 标志，避免为查名字读取整份 TTC 字形数据。
- `--font-cache DIR` 默认 `save-dir/cache`；`fonts-v1.json` 使用源生成 JSON，记录路径/长度/UTC 修改时间。
  每次仍枚举字体目录以发现增删；元数据变化重读，损坏/不可写缓存退化为扫描，采用同目录临时文件原子替换。
- 图集超过预算时在下个帧开始前 Reset，适配器显式销毁旧纹理。重建帧的实际字形量作为必要工作集，
  避免单页大于预算时每帧重新光栅化；布局不存旧纹理句柄，像素/度量不变。
  此下限保留到下一次图集增长触发重建，因此曾经特大的页面可能暂时维持高水位；字体预算 0 也至少保留最近重建帧所需图集。
- 闲置 FontSystem 使用 LRU 清到 16 个（当前帧使用者不删除），同步删除不再需要的 sfnt 缓存。
- 普通运行没有 `--captures` 或页数上限时，不再每页做两次 GPU 回读和文字像素差分。
  显式截图、场景页截图保持原行为。报告选择列表只留最近 1024 项，`selectionCount` 为累计总数。

## 2. JSONL 与复现工具

`--perf-log FILE` 可选，默认不记录；`--perf-interval-ms` 默认 5000，最小 100。
每条为源生成 JSON，`kind` 为 `startup`、`sample`、`stall` 或 `final`。

- `workingSetBytes/privateBytes/managedBytes/heapBytes/allocatedBytes`、三代 GC 累计次数、`gcPauseMs`（累计暂停）。
- 每缓存 `entries/bytes/hits/misses/evictions/budgetBytes/pinnedBytes`。image 命中以源查找为单位，纹理以 Get 为单位；
  atlas 的 hits/misses 分别是绘制调用/上传脏矩形次数，属于适配器可见计数，不冒充库内部逐字形查找次数。
- 每区间帧数、平均、nearest-rank p95/p99、最大、超过 50ms 的帧数。
  帧时间**包含 60 FPS 等待/交换**，不是纯 CPU 绘制成本；`stagesMs` 拆 input、vm、scene、render-and-present、captures、cache-maintenance。
- `stall` 附这帧实际解码、MIDI 合成、字体加载、纹理上传的来源和耗时；没有媒体操作的长帧仍保留阶段耗时，
  不把推测的驱动调度、GC 或 OS 抢占写成已确认原因。初始化中的操作随对应 startup 记录。
- sample 有指令数、页完成次数和脚本位置；退出前 final 刷出不足一个采样区间的数据。不强制 GC，不改 VM 时钟。

```powershell
$out = 'D:/OpenSourceProjects/livemaker_player/tmp/p5-perf'
./build/perf-soak.ps1 -Player "$out/optimized-bin/LiveMaker.Player.exe" `
  -OutputDirectory "$out/replay" -Seconds 900 `
  -SampleGame 'D:/OpenSourceProjects/livemaker_player/exapmle/G-RJ124341-Ver1.07/Game.exe' `
  -OfficialDirectory 'D:/OpenSourceProjects/livemaker_player/tmp/official' `
  -CheckpointDirectory "$out/checkpoint" `
  -SoundFont 'D:/OpenSourceProjects/livemaker_player/tmp/soundfonts/GeneralUser-GS-1.471.sf2'
uv run build/perf-summary.py "$out/replay/sample-start/perf.jsonl" `
  "$out/replay/sample-deep/perf.jsonl" "$out/replay/mes-control/perf.jsonl"
```

脚本同时启动三个独立 Player，全部 hidden、真实时钟、160ms 自动点击、音频开启；每个进程都有
`--timeout-ms 900000 --wall-timeout-ms 930000`，另有进程 watchdog。深层使用
`tmp/p4-acc/random123-autoscrap-saves` 的完整副本 slot 2，不修改原检查点。
这三条是有限首项路线，会反复走锁门/商店路线，页数不是唯一剧情覆盖数；不代表访问全部 2319 GAL/46 MIDI。

汇总脚本仅需 Python 标准库，通过 uv 执行；每个日志旁输出 `.summary.json` 和独立 SVG。
稳态是最后 20% 的采样均值；峰值指 5 秒采样中的最大值，不包含采样间已释放的瞬态分配；
斜率是后半段最小二乘回归。全程平均按帧数加权；
不能由区间分位数精确重建全程分位数，故报告明确输出“区间 p95/p99 的中位数”。

## 3. 三条长跑数据

原始 JSONL、SVG 和摘要分别位于 `baseline/` 与 `optimized/`。两轮各 3×15 分钟，全部退出 0、无 watchdog。
初轮的基线与优化内存数据如下（MiB，采样峰值 / 最后 20% 稳态均值）：

| 入口 | 工作集：基线 → 优化 | 私有字节：基线 → 优化 | 托管存活量：基线 → 优化 |
| --- | --- | --- | --- |
| 样例从头 | 859.0 / 649.8 → 563.5 / 553.1 | 1018.4 / 794.7 → 707.8 / 697.1 | 651.8 / 205.3 → 325.9 / 211.2 |
| 样例 slot 2 | 611.9 / 491.1 → 516.7 / 461.9 | 746.2 / 619.9 → 639.9 / 584.3 | 314.2 / 154.7 → 310.6 / 160.2 |
| mes-control | 610.3 / 548.3 → 506.4 / 406.1 | 724.5 / 661.8 → 620.2 / 518.2 | 287.4 / 159.2 → 204.5 / 122.5 |

优化轮的后半段私有字节斜率分别为 **-1.04 / -8.70 / -13.21 MiB/分钟**，三个入口均未出现持续正向增长。
累计分配量分别从 **29226.5 / 29780.8 / 10443.0 MiB** 降至 **25508.1 / 26123.1 / 7540.1 MiB**；
Gen2 次数从 **149 / 112 / 93** 降至 **64 / 40 / 11**。普通主流程图像工作集较小，默认预算下图像没有触发淘汰；
mes-control 原先 8 条音频 FIFO 发生 444 次淘汰，新字节预算没有反复解码这组小声音。

初轮优化期间本任务同时执行了测试/发布/场景，两个样例在约 133.7s、738.1s 出现同刻 2.55s、3.96s 阻塞，
落在 vm/scene 阶段且无媒体操作，不能归因为某张 GAL 或缓存维护。含这类干扰的 >50ms 帧为 **235 / 235 / 21**，
基线为 **16 / 11 / 18**。这组长尾数据完整保留，**不拿它宣称优化改善了帧长尾**；
重复对照使用独立的只读资源副本，并停止本任务其它编译/测试/窗口负载，结果如下。

### 受控复测：三入口各 15 分钟

`quiet-baseline/` 完整结束后才启动 `quiet-optimized/`；样例 VFS 指向 `isolated-game/` 的逐文件副本，
减少其它任务访问同一原始文件的干扰。官方资源和 SoundFont 不变。两轮每轮三进程并行，均退出 0、无 watchdog。
这是同一 `fb3c369` Core 的性能比较，后续合入 `86cb698` 的功能验收另见 §5。

| 入口 | 完成页（两轮相同） | 工作集峰值 / 稳态：基线 → 优化 MiB | 私有字节峰值 / 稳态：基线 → 优化 MiB |
| --- | ---: | --- | --- |
| 样例从头 | 117 | 589.7 / 553.1 → 669.5 / 610.2 | 735.2 / 701.9 → **817.0 / 755.5** |
| 样例 slot 2 | 110 | 525.5 / 485.8 → 516.6 / 473.2 | 659.9 / 616.9 → **643.9 / 598.7** |
| mes-control | 484 | 552.2 / 515.1 → 505.1 / 397.4 | 669.3 / 632.1 → **618.3 / 508.5** |

优化后的托管存活量峰值 / 稳态为 **465.8/211.6、311.2/161.6、204.5/122.0 MiB**。
后半段私有字节斜率为 **-0.24、-6.47、-13.69 MiB/分钟**；从头路线末段平台约 755.5 MiB，
另两条下降/趋稳，未观察到持续线性增长。**并非所有入口的进程内存都降低**：从头路线稳态比基线高约 53.6 MiB；
驻留 SoundFont、GC 保留的堆和分配/采样相位都会影响此指标，现有证据不足以把差额全部归因于其中一项。
本任务保证闲置缓存可回收并报告工作集，不能把更少的累计分配等同于每次启动都更小的工作集/私有字节。

| 入口 | 平均帧 ms：前 → 后 | 区间 p95 中位数 ms：前 → 后 | 区间 p99 中位数 ms：前 → 后 | 最大帧 ms：前 → 后 | >50ms 帧：前 → 后 |
| --- | --- | --- | --- | --- | --- |
| 样例从头 | 16.755 → 16.739 | 16.673 → 16.690 | 16.780 → 16.895 | 2463.4 → 2133.6 | 20 → 14 |
| 样例 slot 2 | 16.678 → 16.677 | 16.674 → 16.688 | 16.792 → 16.877 | 174.8 → 205.2 | 16 → 13 |
| mes-control | 16.692 → 16.685 | 16.678 → 16.697 | 17.026 → 16.797 | 207.8 → 196.8 | 21 → 18 |

常规帧仍在 60 FPS 等待附近；小分位数差异不足以判定普遍加速。优化样例最大帧仍由同步 MIDI 主导。
完整长帧清单在每份 JSONL，前 20 项在 `.summary.json/worstStalls`；主要定位项如下：

| 入口 / 时刻 | 帧长 | 实际记录的操作 / 阶段 |
| --- | ---: | --- |
| 从头，约 9.38s | 2133.6ms | `サウンド/BGM/魔王魂-3-テーマ13.mid` 合成 **2127.1ms** |
| 从头，约 23.27s | 1126.5ms | `bgm_mysterious_fountain_in_Am.mid` 合成 **1124.6ms** |
| 从头，约 1.92s | 358.0ms | VM 357.6ms，无媒体操作；未定位到更细的原因 |
| slot 2，首个场景帧 | 205.2ms | scene 119.8ms、VM 54.9ms；地图/背景/控件首批解码，单项如 `背景ベース.gal` 8.1ms、`石畳両開き扉左.gal` 13.6ms |
| mes-control，约 1.71s | 196.8ms | `novel_op2.ogg` 解码 **166.0ms** |
| mes-control，约 20.68s | 108.0ms | `novel_bgm1_loop.ogg` 解码 **104.4ms** |

其它 50–85ms 长帧多落在 render-and-present，未确认驱动/调度的具体原因。初轮同步 2.55s/3.96s 阻塞在此复测中没有复现。
读档后地图要等 5–10 秒的脚本/恢复现象按协调者分工交 P5-SAVEFLOW，本线没有把它当解码卡顿修改。

### 零预算压力与工作集保护

`zero-budget/` 为三个入口各 60 秒，四个预算均设 0，全部退出 0、无 watchdog。
末帧 CPU 图像/GPU/PCM MiB 分别为 **12.3/12.3/49.6、13.4/13.4/49.7、1.6/1.6/18.0**，全部为仍被场景/声音持有的工作集。
对应图像/GPU/音频/atlas 淘汰次数为 **43/43/10/2、31/31/14/1、148/160/15/9**。
小预算会重复解码并提高峰值临时分配，不能理解为把进程 RAM 压到零；推荐保留默认预算。

## 4. 发布启动

同源诊断基线/优化版均使用裁剪、ReadyToRun、win-x64 自包含单文件，产物位于
`publish-baseline/` 与 `publish-optimized/LiveMaker.Player/`。
`build/perf-startup.ps1` 顺序运行，无自动点击，每轮创建相同初始状态的新存档，只把字体索引复制给下一轮并复用 bundle，
20s 播放上限、40s 墙钟上限。第一轮缓存为空，后两轮复用缓存；这是**应用缓存冷/热**，
没有清空 Windows 文件页缓存或重启，不能称存储冷启动。
分解阶段为 VFS/项目/译文、窗口、字体索引、呈现/音频设备、VM/初始空帧，以及标题菜单稳定首帧累计值。
后者包含脚本固有等待、标题音乐合成与首次图片上传；`StartupMs` 只到初始空帧。
外部 ProcessMs 还包含 CLR/bundle/退出和整个 20s 游戏循环，不能当作首帧时间。
自动点击/深层运行中的同名 `title-first-frame-total` 可能是后续菜单，只有此专用无输入启动实验用于标题计时。

### 同初始状态的发布对照

证据为 `startup-controlled-{baseline,optimized,aot}/startup.json`。冷值是一轮，热值是随后两轮的均值；单位 ms。

| 指标 | 基线 R2R | 优化 R2R | 优化 Native AOT |
| --- | ---: | ---: | ---: |
| 初始空帧，冷 / 热 | 1189.2 / 1118.2 | 459.9 / 445.7 | 415.1 / 408.1 |
| 字体索引，冷 / 热 | 733.3 / 674.5 | 31.0 / 14.7 | 23.5 / 8.9 |
| 标题菜单稳定首帧，冷 / 热 | 13799.8 / 13412.0 | 12732.4 / 12603.6 | 12579.2 / 12423.6 |
| VFS/项目/译文，热 | 13.3 | 11.8 | 2.6 |
| 窗口，热 | 362.9 | 341.1 | 329.6 |
| 呈现/音频设备，热 | 58.4 | 69.1 | 64.8 |
| VM/初始空帧，热 | 9.1 | 8.9 | 2.2 |

主要可解释收益来自避免读取整份字体与复用索引；标题仍被脚本固定等待和整首 MIDI 合成主导。
早期 `startup-{baseline,optimized,aot}` 复用了整个 save.dat，游戏第二次启动跳过了部分初次逻辑，
导致标题从约 13s 变为约 8s；这轮不用于性能结论。修正后的 runner 保持游戏状态一致，以上数据全部退出 0。

### Native AOT

本机 .NET 10 / Windows 原生工具链成功构建，无 AOT/裁剪告警；新增 `build/publish.ps1 -NativeAot`。
仅 Player 开启 AOT，关闭 managed 单文件与 ReadyToRun，CLI 继续使用现有未裁剪自包含发布。
默认符号探针产生大 PDB，正式开关设 `DebugType=None/DebugSymbols=false`，输出仅 EXE、raylib.dll 与许可证。

| 包 | 运行负载大小（字节，不计许可证） |
| --- | ---: |
| 诊断基线 R2R 单文件 | 38,384,536 |
| 优化 R2R 单文件 | 38,519,704 |
| AOT Player EXE | 15,115,264 |
| AOT raylib.dll | 1,905,152 |
| AOT 合计 | **17,020,416**（比优化 R2R 小约 55.8%） |

`publish-aot-switch/manifest.json` 记录 SHA-256、NativeAot/ReadyToRun 和必需 DLL。
AOT 十场景同样 **9 通过 / 1 个既有 REL-01 失败**，与优化 R2R 的 **45/45 PNG SHA-256 相同**；真实音频启动亦完成。
默认仍为 R2R：本小样本标题额外收益约 0.15–0.18s，AOT 需要携带独立原生 DLL，且不替代更长的用户实机验收。
需要 Visual Studio C++ 工作负载，依据 [.NET Native AOT 文档](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)。

合入 `86cb698` 后再次发布和完整执行场景：`publish-final/` Player 为 **38,716,312 字节**；
`publish-aot-final/` Player 为 **15,355,904 字节**，另有 **1,905,152 字节** raylib.dll，合计 **17,261,056 字节**。
两种包开启 `-Coverage` 的最终场景均为 **10/10 通过**，相互 **45/45 PNG SHA-256 一致**，没有 watchdog。

## 5. 确定性、回归与验收边界

两份 CLI 相同 `trace --steps 1000000 --time-ms 600000 --fast --show-text --events --save-at 100000`，
分别用独立存档目录：移除唯一的 `performance ...` 墙钟统计行后 **24,921 行完全相同**。
两边新 VM 存读档指纹均为 `1bc02347d4775a97732bdb9bcce251525436fd819b2501e14cc52802bb908c95`。
证据 `trace-{baseline,optimized}.log`、`trace-comparison.json`。

测试覆盖 LRU 顺序、活动项超额/释放后回收、控制条裁片计费、加载/暂停/共享声音保留、SoundFont/OGG 逐样本一致、
字体索引失效/损坏恢复、流式 sfnt 元数据与整文件读取一致、GPU 纹理淘汰/重新上传、atlas 回收前后像素相等与防抖。
GPU 用例由 `LM_GPU_TESTS=1` 门控，真实 OGG/SoundFont 分别由资源变量门控。
`git merge main` 为 Already up to date（main `fb3c369`），随后 Debug/Release 构建均 **0 警告 / 0 错误**。
Debug 全套资源轮（含 `LM_GPU_TESTS=1`、GeneralUser-GS-1.471）为 **452 通过 / 0 失败 / 0 跳过，338.812s**；
清除三个资源变量、GPU 和 SoundFont 后为 **375 通过 / 77 跳过 / 0 失败，3.239s**。
日志 `build-final.log`、`test-all.log`、`test-no-resources.log`，测试证据在 `tests-all/`、`tests-no-resources/`。

`build/run-scenarios.ps1` 同源基线/优化发布包各完整运行 10 条，均 **9 通过 / 1 失败**，没有 watchdog。
失败均为 `sample-story` 读档后 `Array index out of range`（REL-01，另线负责），其它场景不回退。
两轮 **45/45 PNG 文件 SHA-256 完全相同**，证据 `scenarios-{baseline,optimized}/`、`scenario-pixel-comparison.json`。
Native AOT 的额外对照为 `scenarios-aot/`、`scenario-aot-pixel-comparison.json`。

### 最终合并验收（main 86cb698）

上述 452/375 与 9/10 是合并前同源性能对照的历史记录。最终验收在 `af31ff5` 完成，
合并保留双方性能/覆盖率选项、源生成报告字段和场景 runner 开关；没有编辑 `build/scenarios/*.json` 或 `Automation/` 断言。
受控长跑进程退出后才开始以下验证，避免再次污染性能测量。

| 检查 | 结果 | `tmp/p5-perf/` 证据 |
| --- | --- | --- |
| `git merge main` | main=`86cb698`，最终 Already up to date | `merge-final.log`、`validated-main.txt` |
| `dotnet build -m:1`、`dotnet build -c Release -m:1` | 均 0 警告、0 错误 | `build-merged.log`、`build-release-merged.log` |
| 三资源变量＋GPU＋SoundFont，`dotnet test --no-build` | **668 通过、0 失败、0 跳过；339.957s** | `test-merged-all.log`、`tests-merged-all/` |
| 清除五个变量，`dotnet test --no-build` | **590 通过、78 跳过、0 失败；3.233s** | `test-merged-no-resources.log` |
| 同一最新 main CLI 与本分支 trace | **24,921 行一致**（仅排除 performance 行），指纹仍为前述 `1bc02347…08c95` | `trace-merged-comparison.json`、两份 `trace-*-final.log` |
| 默认发布包十场景，`-Coverage` | **10/10 通过**，含修复后的 sample-story，0 watchdog | `scenarios-final/suite.json` |
| AOT 发布包十场景，`-Coverage` | **10/10 通过**，0 watchdog，和默认包 45 张 PNG 一致 | `scenarios-aot-final/suite.json`、`scenario-final-aot-pixels.json` |

用于最新 main trace 基线的 CLI 在本 worktree 临时恢复 main 的 Media 后构建，随后恢复分支并重建；
未构建别人的 worktree。所有游戏/存档/发布包/日志均在工作区级别 tmp，未运行原版程序。

### 交付复验（main a1e55df，含 P6-KIT）

最终合并 `7f2306c` 后完整重跑，证据位于 `tmp/p5-perf/latest/`：

- Debug/Release `dotnet build -m:1` 均 **0 警告、0 错误**（10.35s / 8.46s）。
- 全资源＋GPU＋SoundFont：**673 通过、0 失败、0 跳过，336.658s**；清除五变量：**593 通过、80 跳过、0 失败，3.283s**。
- 最新 main 与分支 trace 仍为 **24,921 行完全一致**，存读档指纹相同，见 `latest/trace-merged-comparison.json`。
- 默认发布与 AOT 的 `-Coverage` 十场景均 **10/10**，无 watchdog；**45/45 PNG SHA-256 一致**，见 `latest/scenario-final-aot-pixels.json`。
- 最新 Player 为 **38,720,408 字节**；AOT EXE **15,356,928 字节**＋raylib.dll **1,905,152 字节**，合计 **17,262,080 字节**。
- 为让新合入的 kit 测试也把派生目录写在本任务证据根内，此轮 `LM_SAMPLE_GAME` 指向
  `latest/resources/game/` 的原样副本；`LM_SAMPLE_EXTRACT`、`LM_OFFICIAL_DIR`、SoundFont 仍为原指定只读路径。
  kit 测试仅构造包并运行隐藏 Player，没有启动生成的原版 EXE。

上述补验没有重跑性能采样；§3–4 保留同一 Core 基线的受控前后对照，以免混入其它线的 VM 修改。

### 交给统一实机包的最小实验

| 编号 | 准备/步骤 | 记录与可区分结果 |
| --- | --- | --- |
| PERF-M1：8 GB 实际设备连续游玩 | 安装标准发布包，默认预算、开启音频；用户按正常路线玩 60–120 分钟，加载多个场景/CG/曲目；带 `--timeout-ms 7200000 --wall-timeout-ms 7260000 --perf-log` | 每 5s 的私有字节/工作集、缓存 pinnedBytes、设备音频断续、温度/降频环境；区分缓存稳定、活动场景确实超预算、驱动增长和外部内存压力 |
| PERF-M2：声音切换与随机 seek | 用户实际音频设备上连续换 OGG/MIDI、暂停/恢复、循环、音量淡出，并打开重图场景；同设置原版副本作主观听感对照 | 录音与 Player clip 位置/长帧日志；区分媒体解码阻塞首音、输出设备欠载、原有 MIDI 循环尾音差异，不把本次 PCM 逐样本测试当原版听感证明 |
| PERF-M3：真正存储冷启动 | 用户重启机器后首开发布包，再关闭重开两次，保持字体/驱动/分辨率/SoundFont 相同，统一工具截取首个标题帧 | OS 创建进程到首标题的端到端时间，分段 startup 日志与截图；区分 bundle 解包、磁盘冷页、字体索引重建、游戏脚本固有等待 |

本线没有运行原版、桌面自动化或手工 IME/设备实验；没有把三条 15 分钟路线外推为全游戏两小时上界证明。

## 6. P6-MEDIA：移除整曲同步解码

验收基准更新至 `main@7690093`（已合入 P5-SAVEFLOW）。WhileInit/WhileLoop 不再每轮让帧，
同样的墙钟时间会经过不同内容，因此不把本轮页数、完整帧分布与 §3 的旧 Core 直接相减。
所有新增证据位于工作区 `tmp/p6-media/`。

Player 的主线程只解析时间线和最多 4096 帧的开头；其余 PCM 由独立 worker 保持播放位置前方约 2 秒的窗口。
SoundFont 提前后台加载。音频时钟、整数重采样、fade、MIDI 首事件循环策略不变；缺页策略见 `audio.md`。
性能日志的音频操作名为 `midi-open-prefix` / `audio-open-prefix`；音频缓存统计新增累计 `underrunFrames`，
因此帧时间下降与静音欠载可以分别观测，不把“没有卡住主线程”当作“没有音频缺口”。

复现命令：

```powershell
./build/perf-soak.ps1 -Player ./src/LiveMaker.Player/bin/Release/net10.0/LiveMaker.Player.exe `
  -OutputDirectory D:/OpenSourceProjects/livemaker_player/tmp/p6-media/soak -Seconds 900 `
  -SampleGame D:/OpenSourceProjects/livemaker_player/tmp/p6-media/resources/game/Game.exe `
  -OfficialDirectory D:/OpenSourceProjects/livemaker_player/tmp/official `
  -CheckpointDirectory D:/OpenSourceProjects/livemaker_player/tmp/p4-acc/random123-autoscrap-saves `
  -SoundFont D:/OpenSourceProjects/livemaker_player/tmp/soundfonts/GeneralUser-GS-1.471.sf2
```

该脚本为三个隐藏 Player 各设 900 秒播放上限、930 秒墙钟上限和外部 watchdog。
长跑期间本任务不构建、不运行测试。WAV 渐进接入与 worker seek 缓冲计费的末次补充不改变本轮样例使用的 OGG/MIDI 波形和预取算法。
最终构建、双轮测试、12 场景与 trace 对照结果见 [`phase6-media.md`](../research/phase6-media.md)。

15 分钟三个入口均退出 0，无 watchdog。样例从头/slot2/官方完成 1075/1075/526 页；
PCM 采样峰值约 0.86/0.82/1.02 MiB，欠载帧 0/72000/0。slot2 的 72000 帧均发生在初始远 seek，之后不再增长。
未发现音频解码主导的 >100ms 帧；其它 VM/字体阶段仍有 410.5/337.2/298.8ms 最大帧。
其中官方 104.64ms 帧里的 WAV 解码仅 2.97ms；保留完整归因边界，不把“出现音频操作”误写成“音频造成长帧”。
后续合入 main 51db8da 后，trace 11,732 行与该 main 相同，fresh-VM 指纹亦一致。

## 7. P6-MIDI：系统音色库与快速 seek

系统库在 VFS 初始化后后台读取一次，DLS→SF2 全在内存；本机 235 乐器/1498 region/495 波形，
生成 SF2 **3,421,848 字节**。单次加载观测约 **277 ms / 92,926,096 累计分配字节**，
最终全量测试并发环境为 **975.922 ms / 92,931,824 字节**，Player 后台观测 **206.5 ms**；
这是一次性分配和本机时间，不是常驻堆或性能保证。
无整曲 PCM 常驻，依旧计每 voice 的有界窗口；SoundFont、事件表、转换中间数组不算 PCM 预算。

沿用 §6 的同一深层 slot 2，先复制 `tmp/p6-media/soak/sample-deep/saves` 到独立目录，再运行隐藏 Player：

```powershell
./src/LiveMaker.Player/bin/Debug/net10.0/LiveMaker.Player.exe <Game.exe> `
  --hidden --auto-click --auto-click-after-ms 3000 --load-slot 2 --save-dir <存档副本> `
  --timeout-ms 30000 --wall-timeout-ms 50000 --perf-interval-ms 1000 `
  --perf-log <perf.jsonl> --report <result.json> --log <player.log>
```

清除 `LM_SOUNDFONT` 的默认 auto 日志确认系统 gm.dls；另用 `--midi-bank <GeneralUser-GS-1.471.sf2>` 同入口对照。
两次均退出 0、32 个页面、无 watchdog，全部采样的最终 `caches.audio.underrunFrames`：

| 入口/版本 | 欠载输出帧 | 48 kHz 时间 | 证据（`tmp/p6-midi/`） |
| --- | ---: | ---: | --- |
| P6-MEDIA 原先 GeneralUser 远 seek | 72000 | 1500 ms | 旧 `tmp/p6-media/soak` |
| P6-MIDI auto → gm.dls | **0** | **0 ms** | `deep-auto-fixed/perf.jsonl` |
| P6-MIDI 指定 GeneralUser GS | **153** | **3.19 ms** | `deep-sf2/perf.jsonl` |
| 合并 bc2cb7f 后默认发布包，slot2 → gm.dls | **960** | **20 ms** | `published-deep/perf.jsonl` |
| 同发布包，从头 → gm.dls | **0** | **0 ms** | `published-start/perf.jsonl` |

深层三次均达到 ≤100 ms 的验收目标；不同回调相位/调度下不承诺固定零欠载。默认发布包两次分别203.3/205.7ms后台加载gm.dls，
没有soundfont参数或环境变量。seek 按事件而非已跳过秒数重建，旧音符和效果历史不合成；
下一 Note On 之前的乐谱空隙不是欠载。普通未 seek PCM 仍与整段逐样本一致，随机 seek 后的差异与测试见 `audio.md`。
该对照是 30 秒恢复实验，不替代 §6 的 15 分钟长跑，最终回归清单见 [`phase6-midi.md`](../research/phase6-midi.md)。

### 负载下的渐进测试竞争

P6-VISUAL 的 `test-main26-all.log` 在 `seek=0 block=16 pos=341.3333ms` 等缓冲超时，
根因是 TimeSpan 往返舍入把当前帧 16384 指向已经淘汰的前一页最后帧 16383，不是需要放宽合成耗时。
修复只作用于离线等待辅助函数，实际音频 callback 的整数相位未改。
`PublicClockRoundTripNeverWaitsForAnEvictedPreviousPage` 用新窗口页完成作为屏障，最终以零超时断言：
旧公式稳定失败（49ms 用例），新公式通过。证据 `tmp/p6-midi/boundary-old-formula.log`。

合并 main `bc2cb7f` 后，在全资源全量测试与百万步 trace 并发时，再启动 **4 路 × 20 次**独立音频测试进程：
**80/80 进程退出 0**，240 用例通过、80 个缺 OGG 资源门控跳过，最长单进程 **3.187 秒**。
GeneralUser SF2 的两个独立 voice/循环/淡变逐样本比较每轮都实际执行。
证据 `tmp/p6-midi/stress/summary.json` 及每轮 `test.log`；未靠增加该回归的 10 秒等待上限掩盖旧页问题。
