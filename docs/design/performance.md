# 缓存预算、启动与长跑测量

## 1. 预算与引用规则

| 选项 | 默认 | 计费与保护范围 |
| --- | ---: | --- |
| `--image-cache-mb` | 128 MiB | GAL 全部合成帧、普通 RGBA、控件裁片；条目数是源文件数 |
| `--texture-cache-mb` | 128 MiB | 已上传 RGBA 纹理，按 width×height×4；条目数是图像对象数 |
| `--audio-cache-mb` | 64 MiB | 解码 float32 PCM；同内容哈希共享，按真正分配的样本数计费 |
| `--font-atlas-mb` | 16 MiB | RGBA 字体纹理，按 width×height×4；最近重建帧最小工作集可超额 |
| `--cache-idle-seconds` | 30 秒 | 0 关闭；其余 5–3600 秒，预算内也回收持续闲置的未固定项 |

`--cache-preset N` 五档 32/64/128/256/512，默认 128；N 不是总预算：图/纹理各 N，PCM 为 N/2，图集为 N/8（限 8–64）。单项 CLI 高于预设。预算单位是二进制 MiB，接受非负整数，图像/音频设 0 表示仅保留工作集。
CPU/GPU/PCM 为 LRU，在完整帧提交后回收；原生 GPU 创建/销毁始终在渲染线程。
保护集合包括所有 SceneGraph 对象的 SOURCE 属性（含不可见、后台、Cabinet），LPM 的全部状态/预览图，
当前 Cinema 的时间线资源、控件动画、文本行内图，以及呈现列表中的图片和过渡遮罩。
一个动画源按整组帧保留；图片被布局或转场继续引用时也不回收。CPU 淘汰同时使对应 GPU 项失效，
避免 GPU 字典的强键继续保活 CPU 像素。语言切换、mem/save 修订仍走原先的显式失效语义。

若一次回收后仍超额，剩余条目都受保护；普通命中无需在下一帧重建保护集合。缓存新增、增大或调低预算导致超额时当帧复查。单纯释放引用（含隐藏对象、过渡和文字图像）最迟在超额后的 8 帧内复查；预算内仍每 60 帧更新一次保护统计。

**闲置淘汰。** 每个 CPU 图、纹理、PCM 的 LRU 节点另存最后使用毫秒与上次是否固定。放入/命中时原地记时；固定检查刷新时间，首次观察到解除固定时重新起算，不改变压力淘汰的 LRU 顺序。已到闲置时间且未固定者在同一修剪遍历内移除，计入 `evictions`；源图连同派生裁片使纹理失效。PCM 在音轨变动时更新 pin，所有条目都已加载时无需额外扫描。游戏线程每帧采一次真实单调活动时间（暂停、最小化不停止，也不乘 `speed`）；虚拟运行直接取 `frame × frameMs`。时间到期本身不触发逐帧扫描；常规 60 帧检查在 60 FPS 下约每秒一次。

**预算不是进程硬上限。** 必需场景或已加载声音超过预算时保留它们，采样的 `pinnedBytes` 给出超额原因；
分配/解码中的临时缓冲、VM/脚本/历史、SoundFont、字体源、驱动私有开销另计。
`renderTargets` 单列三个主场景面及实际 Cinema 面，估算每像素 4 字节颜色＋4 字节深度；空闲 Cinema 面及时释放。
字体来源缓存 `fontFaces.bytes` 只计内存字体和 LFT 托管 payload；`fontStorage` 另列 `mappedFiles/mappedBytes/residentMappedBytes/managedBytes`。映射长度不是进程工作集；测不到驻留页时为 null。[字体存储口径](text-rendering.md#font-storage)。

音频按驻留 PCM 字节 LRU，已加载声音（含暂停/可重播）持有必要工作集。默认每 voice 24×4096 帧窗口，另共享首块和 seek 缓冲，取代整曲同步合成/解码；后台加载一次音色库，每曲独立合成器。计费/欠载见[音频](audio.md)。
音频统计在采样时读各缓存条目的实际字节数（含渐进窗口）；同一内容只计一次。取样不触发淘汰，回收前也重新计费。

### 字体与普通主循环

- 系统索引冷扫只读 sfnt 目录、name 与 OS/2 标志，避免为查名字读取整份 TTC 字形数据。
- `--font-cache DIR` 默认 `save-dir/cache`；`fonts-v2.json` 使用源生成 JSON，记录路径/长度/UTC 修改时间。
  每次仍枚举字体目录以发现增删；元数据变化重读，损坏/不可写缓存退化为扫描，采用同目录临时文件原子替换。
- 图集超过预算时在下个帧开始前 Reset，适配器显式销毁旧纹理。重建帧的实际字形量作为必要工作集，
  避免单页大于预算时每帧重新光栅化；布局不存旧纹理句柄，像素/度量不变。
  此下限保留到下次增长重建或闲置释放。FontStashSharp 的字形坐标归各 FontSystem 管理，不能只销毁其中一页；因此按**整个图集**的最近绘字时间，在既有修剪时机同时清字形映射、卸载所有页、重置工作集下限。下一次绘制可重新生成相同像素；LFT 图像仍走普通纹理路径。
- 闲置 FontSystem 使用 LRU 清到 16 个（当前帧使用者不删除），同步释放无人使用的字体映射。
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

区分默认 R2R 与可选 AOT 的[发布方式](release.md)。深层 seek 同看 `midi-open-prefix/audio-open-prefix`、`underrunFrames` 与录音：无长帧不等于有声，乐谱空隙不等于欠载。[音频计费](audio.md)单列声库/压缩源与 PCM。分配率不是泄漏；结合 allocatedBytes、pinnedBytes、privateBytes 斜率与 GC 判断。长期真实设备压力/驱动占用仍须实测。

### 交给统一实机包的最小实验

| 编号 | 准备/步骤 | 记录与可区分结果 |
| --- | --- | --- |
| <a id="perf-m1"></a>PERF-M1：8 GB 连续游玩 | 默认预算和音频，正常玩60–120分钟，载入多个场景/CG/曲目；`--timeout-ms 7200000 --wall-timeout-ms 7260000 --perf-log FILE` | 每5s记私有字节、工作集、pinnedBytes、断音及温度/降频。区分稳定缓存、活动集超预算、驱动增长与外部压力。 |
| <a id="perf-m2"></a>PERF-M2：切换/seek | 真设备连续切 OGG/MIDI、随机 seek、暂停/恢复/循环/淡出并开重图；原版副本同设置 | 对齐录音、clip 位置与长帧，区分首音解码阻塞、设备欠载与 MIDI 循环尾音。 |
| <a id="perf-m3"></a>PERF-M3：存储冷启动 | 重启后首开发布包再重开两次，保持字体/驱动/分辨率/声库相同，截首个标题帧 | 从创建进程到标题的实际时间、各段 startup 日志与图；区分解包、冷页、字体重建、剧情等待。 |
| <a id="perf-m4"></a>PERF-M4：最小化、时钟与恢复 | 可计时音乐/场景，`--inactive continue`、60 FPS、`minimized on`、`perf record 30`。只切窗口5s，再最小化10s、恢复5s，以 `--inactive pause` 对照 | 对齐 JSONL timeMs、呈现间隔/帧数、underrunFrames 与录音。仅最小化约10 FPS，恢复立即回原上限；continue 连续、pause 不追补。记录硬件、驱动、实际刷新率和断音。 |
| PERF-M5：缓存窗口键盘与跨屏 | 交互 `cache edit`，在 100%/150% DPI 屏间移动；Tab/访问键改值，用输入法组字期间按 Enter、Esc。再切 `lang`、重复 `cache edit`、确定或取消 | 各屏控件/字体按本窗 DPI、不截字；组字不误提交/关闭。提高已有窗口不丢草稿，非组字确认只回显等价命令；取消不写文件。 |

[原始证据与阶段记录](../archive/docs/design/performance.md)。
