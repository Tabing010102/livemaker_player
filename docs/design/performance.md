# 缓存预算、启动与长跑测量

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

若一次回收后仍超额，剩余条目都受保护；普通命中无需在下一帧重建保护集合。缓存新增、增大或调低预算导致超额时当帧复查。单纯释放引用（含隐藏对象、过渡和文字图像）最迟在超额后的 8 帧内复查；预算内仍每 60 帧更新一次保护统计。

**预算不是进程硬上限。** 必需场景或已加载声音超过预算时保留它们，采样的 `pinnedBytes` 给出超额原因；
分配/解码中的临时缓冲、VM/脚本/历史、SoundFont、字体源、驱动私有开销另计。
`renderTargets` 单列三个主场景面及实际 Cinema 面，估算每像素 4 字节颜色＋4 字节深度；空闲 Cinema 面及时释放。
字体来源缓存 `fontFaces` 计 sfnt 数组字节，FontStashSharp 内部结构不假装包含在 atlas 字节中。

音频按驻留 PCM 字节 LRU，已加载声音（含暂停/可重播）持有必要工作集。默认每 voice 24×4096 帧窗口，另共享首块和 seek 缓冲，取代整曲同步合成/解码；后台加载一次音色库，每曲独立合成器。计费/欠载见[音频](audio.md)。
音频统计在采样时读各缓存条目的实际字节数（含渐进窗口）；同一内容只计一次。取样不触发淘汰，回收前也重新计费。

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

F3 `perf record` 的限时 JSONL 以 `start` 建立基线，随后每秒 `sample`，最后一段为 `final`。它只收集呈现间隔和周期快照；逐阶段停顿仍用启动参数的记录。设 `LM_PERF_SETTINGS_RUN_DIR` 为工作区的证据目录（另设 `LM_GPU_TESTS=1`、`LM_SAMPLE_GAME`），`PerformanceSettingsIntegrationTests` 会把实际交互宿主的 GPU 窗口保持隐藏，验证启动值与 5 秒记录，留下日志、JSONL 及隔离的用户/存档目录。命令行 `--hidden` 始终不读也不写用户偏好。

从仓库根运行 `build/perf-soak.ps1`，传 `-Player`、`-SampleGame`、`-OfficialDirectory`、`-CheckpointDirectory`、新的 `-OutputDirectory`、`-Seconds 900` 及可选 `-SoundFont`。样例从头/深层槽2/官方各有独立存档、真实时钟和进程 watchdog；15分钟不是全游戏上限。对照时保持资源、初始 Status、声库和负载一致，避免同时编译或跑其它套件。

汇总脚本仅需 Python 标准库，通过 uv 执行；每个日志旁输出 `.summary.json` 和独立 SVG。
稳态是最后 20% 的采样均值；峰值指 5 秒采样中的最大值，不包含采样间已释放的瞬态分配；
斜率是后半段最小二乘回归。全程平均按帧数加权；
不能由区间分位数精确重建全程分位数，故报告明确输出“区间 p95/p99 的中位数”。

## 3. 启动、深层恢复与边界

`build/perf-startup.ps1` 比较同一空白存档初始状态，只复用字体索引和 bundle；20s 播放/40s 墙钟。`StartupMs` 到初始空帧，`title-first-frame-total` 到标题菜单稳定帧（含脚本等待），`ProcessMs` 还含 CLR、解包、退出和整个游戏循环。应用缓存冷不是重启后的磁盘冷。

默认 ReadyToRun 自包含单文件；`build/publish.ps1 -NativeAot` 只作用于 Player，需 Windows C++ 工具链、同目录 raylib.dll，CLI 保持未裁剪。历史受控对照 AOT 负载比 R2R 小约56%，标题首帧优势约0.15–0.18s，不把该机旧包数字当保证。

渐进播放取代阻塞主线程后，音频日志单列 `midi-open-prefix/audio-open-prefix` 和 `underrunFrames`，无长帧不证明无缺音。P6-MEDIA 三入口15分钟深层远 seek 曾缺72000帧；P6-MIDI 事件追溯后同槽短测系统库0/960帧、自选 SF2 153帧（48 kHz），只说明该样本。乐谱空隙不是欠载；SoundFont、压缩源不计 PCM。离线 `WaitForBufferAsync` 的 100ns→源帧需 Int128 **向上**换算，避免等待上一页的16383而非16384；实际输出仍用整数相位。

仍待解释：样例标题空闲时托管分配约28 MiB/s；先分开看 allocatedBytes、活跃 pinnedBytes、privateBytes 斜率与 GC，别把分配率当泄漏。长时间真实设备/内存压力、驱动占用不可由隐藏窗口短跑关闭。

### 交给统一实机包的最小实验

| 编号 | 准备/步骤 | 记录与可区分结果 |
| --- | --- | --- |
| PERF-M1：8 GB 实际设备连续游玩 | 安装标准发布包，默认预算、开启音频；用户按正常路线玩 60–120 分钟，加载多个场景/CG/曲目；带 `--timeout-ms 7200000 --wall-timeout-ms 7260000 --perf-log` | 每 5s 的私有字节/工作集、缓存 pinnedBytes、设备音频断续、温度/降频环境；区分缓存稳定、活动场景确实超预算、驱动增长和外部内存压力 |
| PERF-M2：声音切换与随机 seek | 用户实际音频设备上连续换 OGG/MIDI、暂停/恢复、循环、音量淡出，并打开重图场景；同设置原版副本作主观听感对照 | 录音与 Player clip 位置/长帧日志；区分媒体解码阻塞首音、输出设备欠载、原有 MIDI 循环尾音差异，不把本次 PCM 逐样本测试当原版听感证明 |
| PERF-M3：真正存储冷启动 | 用户重启机器后首开发布包，再关闭重开两次，保持字体/驱动/分辨率/SoundFont 相同，统一工具截取首个标题帧 | OS 创建进程到首标题的端到端时间，分段 startup 日志与截图；区分 bundle 解包、磁盘冷页、字体索引重建、游戏脚本固有等待 |
| PERF-M4：最小化、设备时钟与恢复 | 有声设备上使用可计时的音乐/场景，`--inactive continue`，选 60 FPS、`minimized on`、`perf record 30`。先只切到另一窗口 5 秒，再最小化 10 秒、恢复 5 秒；另用 `--inactive pause` 对照。 | 对齐 JSONL `timeMs`、呈现间隔/帧数、`audio.underrunFrames` 与录音。仅最小化段约 10 FPS；恢复立即回原上限。continue 计时/播放应连续，pause 应暂停且不追补；记录硬件、驱动、实际刷新率及听见的断音。 |

[原始证据与阶段记录](../archive/docs/design/performance.md)。
