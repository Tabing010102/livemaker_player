# 声音：PCM 时钟、渐进窗口与 MIDI

`LiveMaker.Media.Audio` 不依赖 VM/窗口/声卡。`AudioDecoder.Decode` 供离线导出和波形对照；Player 走渐进解码。`AudioMixer.Play(name,clip,options)` 创建或替换独立 voice，支持 Pause/Seek/SetVolume/SetLoop/Stop/Remove/GetState。回调 `Render(Span<float>)` 默认48 kHz、交错双声道 float32（帧数×2）。单声道无衰减复制，线性重采样，各路累加后才夹到 [−1,1]；设备适配器抵消 raylib 居中的 11/16，不能再衰减。

- **时钟**：源相位以「源帧×输出采样率」的整数分子计，随实际消耗推进；GetState 给 `TimeSpan`（内部100ns），脚本 COUNT/INDEX/OGG-WAV REPEATPOS 为**毫秒**（P4-M01、P4-M03、P4-M04；[COMP-INT-01](../compatibility.md#comp-int-01)，与手册有差异）。暂停 Playing=false/Paused=true，位置及 fade 冻结；末帧精确保持时长。混音结束对象保留供查询，VM 按 AUTOSCRAP 决定删/通知（COMP-ACC-01）。
- **增益**：PCM/Movie 的正音量 v → `h=min(0,5×(v−1000))` 百分之一 dB → `10^(h/2000)`，v≤0 静音；1000/800/500 为0/−10/−25 dB。混音接口振幅0–1、平衡−1…1。MovieStop 由当前声轨增益起步，按输出帧在 dB 域走向 `(h−10000)/2`，到期停；MIDI 线性至零。Sound 退到原生 `\x01SCRAP_` 私名，后续对公开名的操作不打断它。PropMotion 则每次按脚本属性值插值后套上普通音量换算。普通淡入/混音 API 的改音量仍按振幅插值，seek/循环不重启。原 MIDI 缩放 CC7，Player 合成 MIDI 用 `clamp(v,0,1000)/1000`。[静态音量与配准录音](../compatibility.md#comp-step4c)、[渐停证据](../compatibility.md#comp-acc-01)。

## 长度、预取与欠载

| 源 | 取得时长、支持范围与限制 |
|---|---|
| WAV | RIFF fmt/data；处理 padding、多 data、PCM8/16/24/32、float32/64 与对应 extensible GUID，限 mono/stereo。 |
| OGG | 最后 granule。NVorbis `TotalSamples` 是每声道帧，ReadSamples 返回交错样本数。`DS-ba12o.ogg` 比 granule 短2048帧（约46.4ms）；保时长补静音并暴露 `PaddedFrames`，短读超过8192帧拒绝，不当作尾部波形已还原。 |
| MIDI | SMF0/1、PPQN tempo-map、running status；只计事件时间，不延长 release/reverb。无音色库仍有静音时间线。 |
| WMA/MP3、影片音轨 | [内存 FFmpeg](video.md)：容器/流声明时长最大值。解封/解码/swr/尾部补零均在 worker，同步首块为空。 |

COUNT 自建立即确定。同步至多4096源帧；短声可直接保不可变 clip，长声共享压缩源/首块，每 voice 独立 worker、游标与 **24×4096 帧窗口**，另有4096帧 seek 缓冲。PCM LRU 按首块＋已发布块＋seek 缓冲动态计费；FFmpeg 声音另计压缩源，其余格式源、合成器/解码器和临时块另计。Trim 前重新计费，预算0也保活动声音。[预算](performance.md)。

回调只在短锁内混已发布 PCM，不分配/读文件/调用委托/等待 worker。跨块、seek、改循环范围才唤醒，满窗口等事件；取消唤醒、连发请求合为最新代。替换/删除在回调外，关设备后限时等清理。欠载的插值帧输出零，计 `audio.underrunFrames`，**时钟与 fade 继续**，不补播过期 PCM。这是 Player 策略，不代表原设备欠载行为。

- seek 立即换位置与代号，旧块不可见，保暂停与 fade。OGG/WAV 从头重建以保 EOS 对齐；FFmpeg 预留500ms定位/重采样再丢到目标，回卷复用解码器；MIDI 见下。离线 `WaitForBufferAsync` 的100ns→源帧用 Int128 **向上**换算，只在离线等待预取。
- 正常循环尾前预取首段，整数余数回卷、插值也查就绪，不发 ONPLAYEND。OGG/WAV 默认显式 RepeatPos；OGG `useLoopTags:true` 才接受有效帧区间 LOOPSTART/END/LENGTH。样例 DS-ba12o 的 LOOPLENGTH 超时长；不能断言所有原生解码器忽略标签。

<a id="p6-midi"></a>
## 默认音色库与 MIDI 定位

宿主选定译包后，auto（未指定 SF2）和 system 只查 VFS 文件名：归档活动项、散文件或翻译覆盖含 `.mid` / `.midi`（不分大小写）即在窗口初始化期间后台准备音色库；否则不发现、不读、不转换。显式 `--soundfont` / `LM_SOUNDFONT`（auto）或 `--midi-bank FILE` 仍在启动时准备。`none` 仍在启动时报告禁用。

文件名只是预热提示。实际 `Load` 按 `MThd` 识别，包括 `mem:`、运行中换译包及异名文件。首个 MIDI 若需现场准备或等待尚未完成的预热，只阻塞该次游戏线程的加载；在混音锁外完成音色库和首块 PCM（最多4096帧），然后才允许 Play 发布 voice，时钟从首帧推进。设备回调不等库，不用推进中的静音填补准备时间。后续曲目复用同一只读库，各 voice 独立合成/缓冲。[实测和取舍](../decisions.md#d-p6-midi-prep)。

`MidiBank.Candidates` 的[发现顺序](release.md#3-集中的命令行注册表)不搜工作目录；记来源/耗时/效果策略/DLS计数和失败原因，最终静音只提示一次并保时钟；低层 `DecodeWithSoundFont(null)` 不自动查系统。Windows `gm.dls` 只读内存转 SF2，不分发；自选 SF2 须附许可（D011）。

**DLS→MeltySynth**（本机 GM128、9鼓组；Wine `dls1.h/dls2.h` 与 DLS/SF2 单位，非通用 DLS2 支持）：

| 项 | 映射 |
|---|---|
| ptbl/wvpl/wlnk | cue 字节偏移定位波形，校验 region 引用、loop、RIFF 长度/padding；mono PCM8/16 转 PCM16。拒 CDL、压缩/多声道。 |
| insh/rgnh/wsmp | 程序、Bank MSB、鼓组bank128，键/力度/互斥组/root/fine tune/loop；region wsmp 优先于 wave。rgn2/lar2/art2 优先 DLS1 rgn/lart/art1。 |
| articulation | 按 source/control/destination 合并，region 同键覆盖；每 region 一个 SF2 instrument/global zone，互不影响。EG1/EG2 的 attack/decay/release/delay/hold 用16.16 timecents；EG1 sustain 线性千分比转 centibel 衰减，EG2 转 SF2 千分比衰减。 |
| 键/力度 | `scale×key/127` 转 SF2 `base+scale×(60−key)`，按 SF2 整数舍入。MeltySynth 丢 modulator，故力度 attack 每8级展开、取中点，误差≤`4/127×scale`。 |
| LFO/gain | 频率/delay/pitch、EG2→pitch、filter/Q 和调制可映射；DLS1 LFO 供固有振动与 CC1。signed 16.16 centibel→attenuation，补 MeltySynth 2.4.1 的 `0.4×initialAttenuation`，pan 同千分刻度。 |

MeltySynth CC1 固定50 cents，系统库45–49；负音量 LFO 取绝对值，可能异相。`0002/0208/030C` 是 pan/sustain 的旧副本，不重复用。未映射连接写诊断；不模拟 Bank LSB、任意 GS SysEx、驱动复音抢占/重触发/滤波。系统 DLS 关闭混响/合唱以近似默认 mapper 忽略 CC91/93 的表现（[外部实验，中等可信](https://zumi.neocities.org/stuff/msgs/)）；用户 SF2 保默认效果，两者 master gain=0.5。mapper 可换设备，不等于同一合成器。

**播放、循环与 seek**：[COMP-FX-04](../compatibility.md#comp-fx-04)、[COMP-MIDI-01～04](../compatibility.md#comp-midi-01)。原版 Play 发 GM System On 非 GS reset，转发文件 SysEx。普通循环16通道 CC123 后回事件游标0/首事件 ms，不复位所有控制器；若曲内无 CC7，在首 note 前插零时刻16通道 CC7。默认 FirstEvent 跳过首事件前静音；FirstCc111/LastCc111/WholeFile 是显式扩展，保所有标记的 track/tick/channel/value。

正常合成沿 `MidiFileSequencer`，循环复用首次 PCM 段，暂停冻结窗口，不重现原设备 sustain/reverb。显式 seek 重设合成器，按时间/track 顺序追到目标帧前的 program、CC（bank、踏板、RPN 等）、pressure/bend，跳过 Note On/Off 与旧声音历史。部分页面从准确目标帧开始，此后按 block 推进；旧代号不能污染新输出。同输入定位确定；原版 `D7A78` 取毫秒前驱，CC123 可能留尾音，后退不必重置控制器。目标后等下个 Note On 的乐谱空隙不是欠载。

### 统一实机包最小实验

- **主音量切换**：固定设备音量，关闭音效增强，循环播放稳定正弦 WAV。以 48 kHz 回环录音，依次执行 `volume 50`、`Ctrl+M`、`volume 100`，每步间隔 1 秒；再静音并重启播放器。对齐输出开始变化的时刻，检查约 8 ms 的振幅过渡、稳态静音和重启首帧，记录可闻点击、突变或短暂漏音，以及设备型号、采样率和回调大小。设备缓冲延迟与增益过渡时长分开记录。

- **RJ-AV**：同机关闭音效增强，固定游戏及 Windows 音量；原版与 Player 各播同一恒定幅度 WAV，PR_VOLUME=800，1s 后 MovieStop 4000ms/Wait=FALSE，次帧对旧名 SetProp(28,1000)，记 Exists 并作回环录音；再以同名新建不同频率的 Sound。以停播请求对齐，每 100ms 测旧频率 RMS，预期起点 −10dB、2s 约 −32.5dB、4s 后归零，新频率独立保留；若是从 0dB 起、振幅线性或有设备阶梯，记录时间/音量差分。

- **MIDI-M1**：同机同输出固定 Windows/游戏音量，原版 mapper、Player `--midi-bank system`。比 DS-ba04 与深层 BGM 同10s及显式 CC91/93；记端口/映射设备、库、峰值/RMS与盲听（干湿、attack/release、鼓和声像）。
- **MIDI-M2**：合成 program、CC7/11/64、RPN/bend、跨3s长音及后继新音；两端中点存/重启读、暂停/恢复/循环。对齐事件和录音，区分旧音重触发、CC123踏板、GM reset 与后继音色；对照 Player 欠载计数。
- **MIDI-M3**：记录原设备和设置，原版换一次非默认 MIDI 端口并重启，看 `ステータスMIDIポート`、`@MidiPort`、实际设备。硬件/第三方音源不能用 gm.dls 等价替代。
