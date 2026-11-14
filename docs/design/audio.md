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

离线 PCM 的代价是内存（48 kHz stereo float 每分钟约 23 MB）；clip 可共享。
P5-PERF 已将原先的 8 条 FIFO 改为默认 128 MiB 的字节 LRU，仍被已加载声音对象引用的 clip 保留，
释放对象后才允许回收；SoundFont 每个宿主只读一次，解码器把自身拥有的 PCM 数组直接交给不可变 clip，
消除第二份整曲复制。仍未启用流式 BGM：回调保持不解码、不读文件，seek/循环/暂停/淡出算法不变。
MIDI PCM 仅覆盖时间线，不额外把 release/reverb 尾音计入时长。预算、逐样本一致性与边界见
[`performance.md`](performance.md)。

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
