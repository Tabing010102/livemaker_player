# 音频基础设施（P2-M）

## 接入接口

`LiveMaker.Media.Audio` 不引用 VM、窗口或声卡。`AudioDecoder.Decode(bytes, soundFontPath)`
返回不可变 `AudioClip`；`AudioMixer.Play(name, clip, options)` 创建/替换独立声音。
`Pause`、`Seek`、`SetVolume`、`SetLoop`、`Stop`、`Remove` 和 `GetState` 由适配器调用。
音量为 0–1，平衡为 -1–1；VM 的 0–1000 / -10000–10000 由集成层换算。

默认输出 48000 Hz、float32、交错立体声；`Render(Span<float>)` 的长度为帧数乘二。
单声道复制到左右声道；线性重采样；各声道累加完成后才做 [-1,1] 饱和。
源位置使用“源帧 × 输出采样率”的整数分子，避免 44100→48000 的浮点累积漂移。
查询返回 `TimeSpan`，即原生 100 ns tick；按实际输出消耗推进，暂停不推进；结尾保持精确时长。
淡入、音量变更、淡出按输出帧线性插值，循环和 seek 不会重启淡变。

控制与回调共用短临界区。回调不分配、不读文件、不合成 MIDI、不调用用户委托；
加载/解码均在锁外。宿主应在非音频线程移除已结束对象。`GetState` 返回快照，
播放结束后的对象保留供脚本查询，暂停时 `Playing=false`、`Paused=true`。

## 解码与语料验证

- WAV：RIFF chunk/padding、多 data chunk；PCM8/16/24/32、float32/64、对应 extensible GUID。
  当前限 mono/stereo；未知编码明确失败。官方 **18 个 WAV** 全为 PCM，22050 Hz，
  8/16-bit 与单/双声道四种组合全部出现并通过。
- OGG：NVorbis 0.10.5；官方 **11**、样例 **175** 全量解码通过。
  `TotalSamples` 在该库是每声道帧数，`ReadSamples` 返回交错样本数。
- MIDI：自解析 SMF0/1 PPQN tempo-map、运行状态和 CC111；MeltySynth 离线合成。
  样例 **46** 个时间线全部通过；GeneralUser GS 1.471 下 DS-ba04 合成非静音且消耗位置正确。
  未配置或找不到 SoundFont 时返回只有时间线的静音 clip，仍正常结束/循环。
  SoundFont 以显式参数或演示入口的 `LM_SOUNDFONT` 配置，不复制到仓库。

离线 `Decode` API 仍供导出和波形对照使用。P6-MEDIA 的 Player 默认使用渐进 WAV/OGG/MIDI，
可选 ffmpeg 后端提供 WMA、MP3 和视频音轨。SoundFont 在宿主建立时后台读取一次，按曲建立独立合成器。
MIDI PCM 仅覆盖事件时间线，不额外把 release/reverb 尾音计入时长；默认 128 MiB 的 PCM LRU 继续有效。
具体窗口、欠载与 seek 约定见下一节，性能证据见 [`performance.md`](performance.md)。

## P6-MEDIA：渐进 PCM 与播放时钟

### 长度和启动

- WAV 来自 RIFF fmt/data 长度；OGG 来自最后 granule；MIDI 来自事件 tempo-map；外部格式来自 ffprobe 的容器/流 duration。
  `COUNT` 不随已解码长度增长。首个同步 PCM 块最多 **4096 源帧**（48 kHz 约 85.3ms 的音频内容，实际解码耗时远小于内容时长）。
- 不超过一个块的短声音保留为普通不可变 clip；长声音保留压缩源和首块，每个播放实例建立自己的窗口。
- SoundFont 尚未就绪时不在主线程等待。ffmpeg 的进程启动/PCM 读取也在 worker 上，首个同步块为空。
  这两种情况下如果设备已经索取 PCM，就按下面的欠载策略处理；不把后台等待移入回调。

### 线程、窗口与预算

`ProgressiveAudio` 用独立 worker 正向读取 PCM。每个 voice 最多保留 **24×4096 帧**，
约 2.05 秒的 48 kHz 预取，另有共享首块和一个 4096 帧 seek 丢弃缓冲。
立体声 float32 的每 voice 窗口约 768 KiB，seek 缓冲 32 KiB；共享首块至多 32 KiB。
播放实例各有游标，因此同源声音可同时播放在不同位置，不会互相驱逐必需的窗口。

worker 发布不可变块；回调只查已发布块、更新整数相位和原子请求位置。回调不读文件、不调用解码器、不分配、不等待 worker。
加载、替换、删除均在回调外建立/取消 worker；宿主退出时在关闭设备后限时等待 worker 清理。
PCM 计费包括首块、已发布窗口和 seek 缓冲；解码器内部状态、压缩源、SoundFont 和解码中的临时块另计。
`Trim` 刷新动态大小后沿用 LRU 和活动对象保护。即使预算设 0，活动声音的有限窗口仍是必要工作集。

### 边界策略

| 操作 | PCM 行为 | 可见时钟与事件 |
| --- | --- | --- |
| 欠载 | 未就绪的插值帧输出 0；不播放过期样本；累加 `audio.underrunFrames` | `INDEX`、fade 按输出帧继续推进，结尾和 `ONPLAYEND` 不被慢解码无限拖延 |
| seek | 立即请求新窗口；worker 从源头正向重建至目标，途中定期检查取消/新请求 | `INDEX` 立即改变，暂停状态与当前 fade 不被重置 |
| 普通循环 | 到尾部前预取循环首段；MIDI 首事件、OGG/WAV 显式 REPEATPOS；环接插值也检查就绪 | 整数余数回卷，无累计漂移；循环不触发 `ONPLAYEND` |
| OGG 标签扩展 | `ProgressiveDecoders.Ogg(..., useLoopTags:true)` 验证 LOOPSTART/END/LENGTH 的帧范围 | 默认仍关闭，保持 COMP-FX-04；无效标签拒绝 |
| 暂停 | 留住现有窗口，最多填满预取范围 | 位置与 fade 停止；恢复接原相位 |
| 淡入/淡出 | 混音器输出帧线性增益；静音欠载帧也消耗 fade | 淡出终止位置与原整段混音一致；暂停不消耗淡出 |

从头重建是有意的正确性取舍：MIDI 的混响/控制器历史，以及 NVorbis 的 EOS/granule 对齐都与整段解码相同。
长距离随机 seek 可能暂时欠载，但主循环不等待。普通播放和循环尾前预取不需整曲 PCM 常驻。
这仍是重复首次正向合成波形，**不模拟原 MIDI 驱动无限循环累积的 sustain/reverb 状态**。

欠载“静音并继续时钟”是本播放器的明确调度策略，不宣称已经证明原版设备欠载时也如此。
live.dll 暴露流式 OGG/WMP 缓冲区与播放位置接口，足以确认无需整曲 PCM；真实设备失速语义交 MEDIA-M1 验证。

### 逐样本验证

`AudioCacheParityTests` 保留独立整段基线；`ProgressiveAudioTests` 对 MIDI 的两个独立 voice、任意 seek、回卷和 fade
逐样本零误差比较。OGG 对 `DS-ba12o.ogg` 的首段、中途跳转、向后 seek 和包含补零的尾段比较，误差容限 0。
等待预取仅用于离线测试，不在 Player 回调或帧循环调用。人工阻塞解码器验证欠载、暂停和 fade 的时钟。
WAV 的六种 PCM/float 编码同时验证整段和渐进 API。

### NVorbis 尾部差异

样例 `DS-ba12o.ogg` 声明 5,498,880 帧，NVorbis 返回 5,496,832 帧；
独立 ffmpeg 解码返回声明帧数。该文件是当前唯一短读样本。
目前保留 granule 时长，将缺少的 **2048 帧**（约 46.4 ms）补静音，
`OggMetadata.PaddedFrames` 显式暴露差异；超过 Vorbis 最大 block 8192 帧的短读拒绝。
这不是逐采样兼容证明，尾部波形差异需后续复查 NVorbis 的 granule/EOS 处理。

## 循环证据与策略

官方手册 `ref/livenyan/docs/livenovel/media.html`（CP932）明确：

- `PR_COUNT` 是 100 ns 单位的媒体长度；`PR_INDEX` 为位置。
- `PR_REPEATPOS` 仅对 OGG/WAV 有效；`PR_REPEAT=false` 在结尾无声停止。
- `PR_DELAY`、MediaStop 淡出时间为毫秒。`script.html` 的 SOUND `REPEATPOS` 也为毫秒，
  模板负责把这一事件参数转换成组件单位，集成层不可混用两者。

**P2-INT 核实后的修正**：上述是手册原文，不是样例运行时的接口单位。
COMP-INT-01 已追踪 EXE、MIDI 和 live.dll：样例的 COUNT/INDEX/REPEATPOS 都是毫秒，
WMP 在 DLL 内部将 100 ns 除以 10000。`MixerAudioHost` 使用毫秒/TimeSpan 的明确转换，
不再假设模板负责 100 ns 换算。范围限本次目标，不覆盖其它历史版本。

72 页本地手册未发现 CC111 或 MIDI 循环点定义；本任务未占用 IDA。
样例有 **43/46** MIDI 含标记，总共 **46** 条；其中：

- `K0mori(改).mid`：7.346278、66.121606、124.896934 秒有三个标记。
- `魔王魂-3-テーマ13.mid`：0.5、123.408675 秒有两个标记。

P4-FX已将默认改为 `FirstEvent`：普通repeat回到事件游标0和首事件毫秒，依据指定IDA会话完整主链，见COMP-FX-04。
`FirstCc111`、`LastCc111`、从文件0时刻开始的`WholeFile`保留为显式扩展。所有CC111标记继续保留track/tick/channel/value。
加载器在文件无CC7时会在首个note类事件前插入零时刻的16通道CC7；若插入位置为0，则原生首事件时间也为0。
否则首事件前的静音间隔在repeat时跳过。测试覆盖非零首事件、多个CC111和显式策略选择。
离线 PCM 重复使用首次合成的段落，控制器/程序选择的进入状态由首次正向合成自然包含，
但不模拟无限循环中的sustain/reverb累积。原生每次循环发送16通道CC123并保留控制器状态；
离线PCM没有残留MIDI note句柄，但也不等同持续事件合成器的音色/踏板/混响状态。该波形差异仍待后续实时序列器处理。

官方 OGG 无循环标签；样例只有 `DS-ba12o.ogg` 含 `LOOPSTART=658432`、
`LOOPLENGTH=40840448`，后者超出文件 PCM 时间线，不能盲目按帧使用。
默认不应用标签，适配器优先设置显式 repeat position；`useLoopTags=true` 是可选扩展，
只接受有效的帧区间（无效值拒绝），支持 LOOPSTART/LOOPEND/LOOPLENGTH。

P4-FX补充静态证据：live.dll的RepeatPos字段+2C在构造时清0，导出setter写入，三个循环分支均读取此字段乘单位比例后seek。
扫描目标类代码只有构造和setter两个直接写入点，DLL也没有LOOPSTART/END/LENGTH常量。这支持“本目标普通OGG循环使用显式位置”，
但不是所有解码器路径绝不读取标签的完整证明。分配的`p2_int_audio`会话已不存在，未新建会话；DLL证据来自离线PE/Capstone，
MIDI和TLoops用`p4_cinema`复核并保存IDB。标签扩展继续默认关闭。

## 验证

`dotnet test -- --filter-namespace LiveMaker.Tests.Audio`：混音/重采样/饱和、
淡入淡出、暂停/seek、循环、不同 callback 分块的一致性、并发控制、MIDI tempo-map、
无 SoundFont 结束时序，以及真实 WAV/OGG/MIDI 门控测试。
真实资源使用 `LM_OFFICIAL_DIR`、`LM_SAMPLE_EXTRACT`，实际合成额外使用 `LM_SOUNDFONT`。
