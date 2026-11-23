# 视频、WMA 与可选 ffmpeg 后端（P6-MEDIA）

## 组件与分发

`LiveMaker.Media.Video.FfmpegBackend` 使用外部 `ffprobe` 读取头部元数据，`ffmpeg` 子进程输出 float32 stereo PCM / RGBA。
Core 新增 `IVideoHost`，没有后端时用 `NullVideoHost`：视频长度为 0，`PLAYING=false`，不产生伪造完成事件，脚本继续执行。
已有 COMP-ACC2-01 的缺失源行为保留。WMA/MP3 后端不可用时也得到停止的零时长声音。

查找顺序：显式路径 / 环境变量 `LM_FFMPEG`、`LM_FFPROBE`；程序旁 `media/`；PATH。
如果只设置 ffmpeg，优先找同目录 ffprobe。不存在对本机 MediaCoder 安装路径的产品依赖。
Windows 用户发行 ZIP 的 `media/` 已含 FFmpeg 9.1 LGPL 共享版。开发用 `publish.ps1` 只发布 .NET 程序；可自行指定后端。

正式包使用[固定的官网稳定版源码与工具链](../../build/dist/ffmpeg/lock.psd1)，附 LGPL 正文和独立的 `-ffmpeg-source.zip`；**不得把 GPL/nonfree 构建混入发布包**。
下载物和测试媒体都在 `tmp/p6-media/`，没有第三方二进制入库。

## VFS 与进程生命周期

归档/覆盖层/内存源经 VFS 读取，以内容哈希写入 `save-dir/cache/media-<随机标识>/`，给解码进程提供可 seek 的本地只读输入。
相同内容在同一后端实例内共享。正常退出时先关闭音频设备与媒体 worker，再删除该实例临时目录。
崩溃遗留的缓存目录可删除；它不改变游戏原文件。

进程使用 `ProcessStartInfo.ArgumentList`，不经过 shell。ffprobe 限时 5 秒；输出流每次读取限时 5 秒；
停止/替换在后台终止旧进程，宿主最终清理至多等待 7 秒。解析失败或无可用后端按停止媒体处理。
ffmpeg 音频读出、视频帧读取、文件访问都不在音频回调中进行。

## 时间与音视频同步

- `PR_COUNT`/`PR_INDEX` 使用毫秒。视频 `live.dll` 两种实现均检查 IMediaSeeking 时间格式，MEDIA_TIME 路径将 100ns 除以 10000，见 COMP-P6MEDIA-01。
- 视频音轨进入与 BGM/SE 相同的混音器；无音轨时创建只有时间线的静音声音。输出设备实际消耗的帧数是主时钟。
- RGBA 输出使用 `fps=30`，保留至多 3 张预取帧与一张已呈现帧。显示选择不晚于音频位置的最近帧，落后帧快速丢弃。
  这是 30fps CFR 呈现，源 VFR/更高帧率会被重采样；目标采样精度约 33.3ms。
  `GetFramePositionMs` 表示该 CFR 索引时间，不是直接保留的输入 demux PTS。
- 暂停冻结时钟和当前图像；seek/循环由主时钟驱动视频解码器重启或向前丢弃，末尾保留最后图像。
  很远的 seek 使用输入后的 `-ss` 精确输出定位，耗时留在 worker。
- 容器/音轨 duration 不同的尾部用 `apad` 补零，以容器/最长流长度作为时间线。
  当前后端将各解码流起点归一化，带有刻意非零音视频流偏移的复杂文件尚无兼容证明。

外部进程首开可能欠载（本机 WMA 设备测试初轮记录 3840 输出帧、约 80ms）；它输出静音但不阻塞帧或延长位置。
常规已预取 PCM 无缺页时与解码结果一致。真实设备录音/唇音同步仍需 MEDIA-M2，不能由位置日志推导主观听感。

## Movie / MediaPlay 的语义

`Movie` 创建 LT_VIDEO=16 的具名组件，SOURCE 经过视频宿主，加载原始宽高，然后以组件属性自动播放。
`MediaPlay` 回到 0 并重新播放；普通属性、音量、平衡、repeat、pause、seek 使用与声音一致的控制接口。

| 属性/操作 | 行为和出处 |
| --- | --- |
| 显示区域 | 手册 `media.html`：LEFT/TOP 为相对父坐标，ZOOM、OFFSET、CLIP、ANGLE、FLIP 为普通组件变换；原始宽高来自视频 |
| 全屏 | Movie 没有独立强制全屏参数。脚本通过位置/缩放覆盖逻辑屏幕；实际窗口全屏沿用 Player 外壳 |
| OVERLAY | 手册规定最前面且不参加 alpha/旋转/合成。本实现置于场景列表尾端、忽略像素变换效果；使用普通 GPU 纹理模拟，不申请 OS 硬件 overlay |
| 点击跳过 | 由组件鼠标事件/游戏脚本决定；普通 Movie 不自动赋予“任意点击删除”。注册了点击事件的视频加入命中测试 |
| PAUSED / ANIPAUSED | 都冻结媒体时间；PAUSED 同时由现有 VM 输入门控禁止点击事件，ANIPAUSED 保留组件交互 |
| VOLUME / BALANCE | 0–1000 音量、-10000–10000 平衡，进入软件混音；DELAY 是音量淡入毫秒 |
| repeat / 结束 | 手册明确不循环时停在末帧；Player 只在非 repeat、非 autoscrap 的自然完成边沿发一次 ONPLAYEND；原版重复入队见下文 |
| MovieStop | 删除组件；Time>0 先在指定毫秒内淡出音轨，再删除；Wait/StopEvent 沿用已有 VM 调度 |
| Cabinet / 快照 | 暂停与恢复视频宿主；播放器补充快照保存毫秒位置/播放状态。原版视频存档互通未实机验证 |

## 格式与测试

手册 `tutorial01.html` 列出 WAV/MIDI/OGG/WMA，`option8.html` 区分 WMA/WMV 的 WindowsMediaPlayer 依赖与 WAV/OGG/AVI/MPEG。
MP3 是本后端自然支持的扩展；未把它写成所有原版 LiveMaker 都保证支持的格式。

原版实机与手册需区分：样例/本机 WMV 在 DirectShow 自定义 ASF 路径停于 Movie，同输入用 WMP 能完成；普通 DS 解码矩阵可用，不能外推所有 WMV。WMP 子窗口会接管点击并显示控件；WMP/overlay 的原生 SaveScreen 可不含视频面。原版的非循环/非 autoscrap 完成事件可能每帧重复，Player 只发边沿；MovieStop Wait=TRUE 等**对象消失**，部分重播后的原版对象不销毁、脚本停住，Player 按实例定时删除。来源与可信度：[COMP-NATIVE-P6-R4](../compatibility.md#comp-native-p6-r4)、[COMP-P6MEDIA-04/05](../compatibility.md#comp-p6media-04)。音量公式同 COMP-STEP4C。

```powershell
./build/generate-media.ps1 -Ffmpeg '<仅用于生成文件的 ffmpeg>' -OutputDirectory '<工作区 tmp>/p6-media/media'
$env:LM_TEST_MEDIA='<工作区 tmp>/p6-media/media'
$env:LM_FFMPEG='<可选 LGPL 后端>/bin/ffmpeg.exe'
$env:LM_GPU_TESTS='1'
dotnet test --project tests/LiveMaker.Tests -- --filter-class '*ExternalMediaTests'
dotnet test --project tests/LiveMaker.Player.Tests -- --filter-class '*VideoPresentationTests'
```

生成的 3 秒、160×96 测试源覆盖 MPEG-1/MP2、MPEG-2/MP2、AVI/MPEG4/PCM、WMV/WMV2/WMA、ASF/WMV2/WMA，以及独立 WMA/MP3。
无 `LM_TEST_MEDIA` 或后端时对应测试自动跳过；缺后端行为始终用独立测试验证。

## 交给统一实机包的最小实验

| 编号 | 准备与步骤 | 记录及可区分结果 |
| --- | --- | --- |
| MEDIA-M1 | 同一 MIDI/OGG、固定 SoundFont，播放到中段、seek 到尾部、循环、暂停中淡出；同时加载大图；原版副本和 Player 各跑一次 | 每 20ms INDEX/COUNT/PLAYING、回调欠载计数、设备 loopback 录音；区分时间继续静音、暂停等待、重播过期 PCM；另比较 MIDI 重复混响 |
| MEDIA-M2 | 带可见时间码和每秒短音的 MPEG/AVI/WMV，普通/overlay、缩放、点击事件删除、末帧、MovieStop 1秒淡出；用户手动切全屏和暂停 | 同步录屏/loopback、字幕时间码、音频峰位置、ONPLAYEND/对象存在日志；区分首开缺音、固定偏移、长期漂移、帧取整、末帧保留和 overlay 差异 |
| MEDIA-M3 | 获取带真实 `.lft` 的许可语料，记录指定 FONTNAME/FONTHEIGHT/BOLD/ITALIC；1×/2×、粗体、空格、缺字、描边各截一张原版和 Player | 字形像素/行距/基线/覆盖率；区分 0..64 与 0..255 灰阶、行方向、度量解释和缺字替代；合成文件不能关闭这些问题 |

P4-M02 的 Movie 手册契约对应本文组件表；原始套件中手册与目标后端的冲突，以同一文件、同一 EXE/DLL、同一显示通道的对照为准。

[原始证据与阶段记录](../archive/docs/design/video.md)。
