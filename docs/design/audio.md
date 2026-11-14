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
  库级 API 未传 SoundFont 时仍返回只有时间线的静音 clip。Player 在 P6-MIDI 增加自动发现和系统 DLS 回退，见本文末节；
  无任何可用库才静音，仍正常结束/循环。用户和系统音色库不复制到仓库。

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
| seek | 立即请求新窗口；OGG/WAV 从源头重建；MIDI 按 P6-MIDI 事件追溯，旧代页面立即不可见 | `INDEX` 立即改变，暂停状态与当前 fade 不被重置 |
| 普通循环 | 到尾部前预取循环首段；MIDI 首事件、OGG/WAV 显式 REPEATPOS；环接插值也检查就绪 | 整数余数回卷，无累计漂移；循环不触发 `ONPLAYEND` |
| OGG 标签扩展 | `ProgressiveDecoders.Ogg(..., useLoopTags:true)` 验证 LOOPSTART/END/LENGTH 的帧范围 | 默认仍关闭，保持 COMP-FX-04；无效标签拒绝 |
| 暂停 | 留住现有窗口，最多填满预取范围 | 位置与 fade 停止；恢复接原相位 |
| 淡入/淡出 | 混音器输出帧线性增益；静音欠载帧也消耗 fade | 淡出终止位置与原整段混音一致；暂停不消耗淡出 |

P6-MEDIA 原先对所有格式从头重建。P6-MIDI 已替换 MIDI 随机 seek，避免重算混响/音符历史；
NVorbis 仍保持从头重建的 EOS/granule 对齐。主循环不等待，普通播放和循环尾前预取不需整曲 PCM 常驻。
这仍是重复首次正向合成波形，**不模拟原 MIDI 驱动无限循环累积的 sustain/reverb 状态**。

欠载“静音并继续时钟”是本播放器的明确调度策略，不宣称已经证明原版设备欠载时也如此。
live.dll 暴露流式 OGG/WMP 缓冲区与播放位置接口，足以确认无需整曲 PCM；真实设备失速语义交 MEDIA-M1 验证。

### 逐样本验证

`AudioCacheParityTests` 保留独立整段基线；`ProgressiveAudioTests` 对 MIDI 的两个独立 voice 在正常播放、循环和 fade 下
逐样本零误差比较；P6-MIDI 的 seek 另测有序状态追溯、旧音符不重启和重复 seek 确定性。
OGG 对 `DS-ba12o.ogg` 的首段、中途跳转、向后 seek 和包含补零的尾段比较，误差容限 0。
等待预取仅用于离线测试，不在 Player 回调或帧循环调用。人工阻塞解码器验证欠载、暂停和 fade 的时钟。
WAV 的六种 PCM/float 编码同时验证整段和渐进 API。

P6-MIDI 另修复预取测试的时间换算竞争：`GetState` 把源帧时间截为 100 ns，再用 double 向下换算会把
48 kHz 的第 16384 帧变成 16383。worker 淘汰上一页后，等待函数就永远等一页已消费的数据；
高负载只是让淘汰更可能先发生，并非解码花了 10 秒。`WaitForBufferAsync` 改用 Int128 向上换算，
不改变播放相位。回归先观察新窗口特有的第 26 页，证明旧页已淘汰，再用 **零超时** 检查当前位置就绪；
不靠 Sleep 或假设 worker 速度建立复现条件。旧公式在该回归中立即失败。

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

P2-M 扫描 72 页本地手册未发现 CC111 或 MIDI 循环点定义；P4-FX/P6-MIDI 的 IDA 结果补在下文。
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

<a id="p6-midi"></a>
## P6-MIDI：默认音色库与事件 seek

### 来源、线程与许可

Player 在打开 VFS 后即后台加载库，使窗口/字体/存档初始化与加载并行。一个宿主只加载一次，曲目共享只读库，
合成器和 PCM 窗口仍按 voice 独立。来源顺序集中在 `MidiBank.Candidates`，参数和优先规则见
[`release.md` §3](release.md#3-集中的命令行注册表)。成功路径、耗时、效果策略、DLS 计数写日志；
候选损坏记录原因并回退，最终静音只提示一次。低层 `DecodeWithSoundFont(null)` 不自行查系统，便于工具和测试显式控制。

`gm.dls` 仅从 `%WINDIR%/System32/drivers/` 读取；生成 SF2 的数组与流都在进程内，不落盘。
默认发布不附库，可选用户 SF2+许可的打包开关见 D011。非 Windows 或缺文件时尝试其它候选/静音，不引入 Windows 合成 API 到 Media。

### DLS → MeltySynth

本机 `gm.dls` 3,440,660 字节，**235 乐器 / 1,498 region / 495 波形**，包括全部 bank0 的 GM 128 程序及 9 个鼓组。
实际 chunk 为 DLS1 `rgn / lart / art1`，492 个 22050 Hz、3 个 24000 Hz 的 PCM16 单声道波形。
读取器也接收 DLS2 `rgn2 / lar2 / art2`，后者替代 DLS1 fallback。范围是当前音源所需及可映射的 DLS2 子集，
不宣称支持任意 DLS2：条件 CDL、压缩/多声道 wave 明确拒绝，无法映射的 connection 写诊断。

| DLS 内容 | 转换 |
| --- | --- |
| `ptbl`、`wvpl`、`wlnk` | 按 cue 的字节偏移定位 wave，验证 region 引用、loop 范围、RIFF 长度和 padding；PCM8/16 → SF2 PCM16 |
| `insh`、`rgnh`、`wsmp` | 程序/Bank MSB/鼓组 bank128；键区、力度区、互斥组、root、fine tune、loop；region wsmp 覆盖 wave wsmp |
| 乐器/region articulation | 按 source/control/destination 合并，region 同键覆盖；每个 DLS region 对应一个 SF2 instrument/global zone，避免不同 region 的 loop/wsmp 相互覆盖 |
| EG1/EG2 | attack/decay/release/delay/hold 的 16.16 timecents；EG1 sustain 的线性千分比 → centibel 衰减，EG2 → SF2 千分比衰减 |
| 键缩放 | DLS `scale × key/127` 转成 SF2 `base + scale × (60-key)`，timecents 按 SF2 整数精度舍入 |
| 力度 attack 缩放 | MeltySynth 丢弃 SF2 modulator，故展开为每 8 个力度一级的 region，取区间中点；误差至多 `4/127 × scale`，最大连接 4800 timecents 时约 151 timecents |
| LFO / vibrato | 频率、delay、pitch、EG2→pitch、filter/Q 和 filter 调制可映射；DLS1 的 LFO 同时供固有振动和 CC1 使用 |
| gain/pan | signed 16.16 centibel → SF2 attenuation；补偿 MeltySynth 2.4.1 内部的 `0.4 × initialAttenuation`；声像按相同千分刻度映射 |

额外边界：MeltySynth 的 CC1 深度固定 50 cents，系统库连接为 45–49 cents；负 LFO 音量深度取绝对值，
相位与原版可不同。`gm.dls` 的非标准 `0002/0208/030C` 是与标准 pan/sustain 并存的旧整数副本，不重复应用。
系统库没有未映射 connection。Bank LSB、任意 SysEx GS 参数、驱动的复音抢占/重触发/滤波/重采样并未模拟。
格式常量来自 Wine 的 `include/dls1.h` / `dls2.h` 与 DLS/SF2 单位定义；没有复制 MeltySynth 合成器源码。

### 效果与混音电平

原版 `19E114→D8C2C` 发送 **GM System On** `F0 7E 7F 09 01 F7`，不是 GS reset；MIDI 文件里的 SysEx 另行透传。
默认 mapper 在通常现代 Windows 上接 Microsoft GS Wavetable Synth，但玩家可能换了设备。
[MSGS Supported Events（2025-08-31）](https://zumi.neocities.org/stuff/msgs/) 的实验记录指出该 winmm 音源忽略
CC91/93/94，声音为 dry；DirectMusic `dmsynth.dll` 的可选效果不能等同于 mapper 输出。
这是**外部实验、中等可信度**，尚未用本机原版录音确认。

因此 DLS profile 关闭 MeltySynth 的 `EnableReverbAndChorus`。用户 SF2 保留库默认效果和 0.5 master gain，
DLS 也用 0.5，避免对自带 SF2 改变现有波形。MeltySynth 默认效果包含自己的 reverb/chorus，与 Windows 算法无逐样本关系。
本机前 10 秒、float32 未裁剪的实测：DS-ba04 MIDI 峰值 **0.356513**、RMS **0.059827**；深层 BGM
`bgm_mysterious_fountain_in_Am.mid` 为 **0.086945 / 0.015251**；OGG `DS-ba12o.ogg` 为 **0.433721 / 0.072874**。
两首 MIDI 无 clipping。电平处于可混音范围，不做逐曲自动归一化；不同编曲的 RMS 不代表等响，最终听感交 MIDI-M1。

### seek 的状态与确定性

`MidiPcmDecoder` 的正常路径直接使用既有 MeltySynth `MidiFileSequencer`，所以同库/profile、未 seek 的 PCM 与整段合成逐样本一致。
显式 seek 通过独立请求代号使旧页面立即不可读；worker 重置合成器，按原时间/track 顺序追溯 `t` 前的
program、CC（包括 bank、sustain、RPN/data entry）、pressure、pitch bend，**跳过 Note On/Off**，不渲染被跳过的音频。
目标所在的部分页面只从准确的目标帧开始填充，之后按合成器 block 时钟前进。同一输入/库/目标的已就绪输出确定；
过时的 worker 页面带旧代号，不会污染后续 seek。fade、暂停、VM 毫秒位置和欠载时继续时钟的约定保持不变。

与连续整段的差异是有意的：先前仍发声的音符、release/reverb/chorus 历史不恢复；要等目标后新的 Note On 才发声。
原版 seek 不重触发被跳过的 notes，但在同一设备上 CC123 仍可能留下 sustain/release 尾音，向后 seek 也不主动复位全部 controller；
本实现从 GM 默认状态重建，避免结果依赖上一次 seek。原版 `D7A78` 取目标毫秒前驱事件游标，本实现以请求帧为严格边界。
任意 SysEx 仍沿用 MeltySynth 的忽略行为；这不是完整 GS 设备状态快照。

普通循环仍复用首次入口的 PCM 段；暂停仍冻结现有窗口，**尚未改为原版 CC123 + Play/GM Reset 的全部声音表现**。
循环后的持续踏板/尾音以及恢复边界通过 MIDI-M2 对照。快速 seek 的目标是消除历史合成成本，不能把歌曲本身等到下一音符的空隙算成 PCM 欠载。

### 统一实机包最小实验

| 编号 | 准备和步骤 | 记录及可区分结果 |
| --- | --- | --- |
| MIDI-M1：音色、效果与响度 | 同一电脑/输出设备，原版副本选择 MIDI mapper，Player `--midi-bank system --timeout-ms 45000 --wall-timeout-ms 60000`；播放 DS-ba04 与深层 BGM 同一 10 秒片段；固定游戏音量与 Windows mixer | 记录原版 `@MidiPort`、实际映射设备名、Windows 音量、Player bank 日志；录音保存峰值/RMS及盲听。比较干湿、attack/release、鼓组/声像；额外用显式 CC91/93 的合成 MIDI 区分“忽略效果”与“系统效果开启” |
| MIDI-M2：读档/暂停/循环 | 准备 program、CC7/11/64、RPN pitch range、pitch bend 在起始设置，跨中点的长音，随后新音；原版副本和 Player 各保存中点、重启读档、暂停再恢复、跨循环 | 记录时点及控制器事件/录音。区分旧音重触发、CC123 后踏板保留、GM reset、后续新音的音色/弯音是否正确；Player 同记 perf underrunFrames，区分乐谱空隙与欠载 |
| MIDI-M3：非默认设备 | 用户记录原有 MIDI 设备与端口选择，再在原版菜单切换一次并重启 | 记录 `ステータスMIDIポート` 与恢复后的 `@MidiPort`、系统默认 MIDI 设备。若为硬件/第三方软音源，不能拿 gm.dls 作为该设备的音色等价物 |
