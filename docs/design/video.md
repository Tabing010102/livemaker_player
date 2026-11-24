# 视频、WMA 与进程内 FFmpeg 后端

## 组件与分发

`LiveMaker.Media.Video.FfmpegBackend` 通过 FFmpeg.AutoGen 8.1.0 直接调用 avformat、avcodec、avutil、swscale 和 swresample。Windows 发行 ZIP 的 `media/` 附 LGPL 版 FFmpeg 8.1.3；`publish.ps1` 只发布 .NET 程序。
Core 新增 `IVideoHost`，没有后端时用 `NullVideoHost`：视频长度为 0，`PLAYING=false`，不产生伪造完成事件，脚本继续执行。
已有 COMP-ACC2-01 的缺失源行为保留。WMA/MP3 后端不可用时也得到停止的零时长声音。

`LM_FFMPEG_DIR` 存在时只读该目录，否则只查程序旁 `media/`。使用绝对 Unicode 路径加载；不搜 PATH。先按依赖顺序验证每库的 `_version()`：大版本等于绑定（62/62/60/9/6），小版本不低于绑定，再发布给各 worker。AutoGen 的函数委托是进程全局的；替换库后须重启。缺库或 ABI 不符时写启动诊断，仍按缺后端处理。

正式包使用[固定的官网稳定版源码与工具链](../../build/dist/ffmpeg/lock.psd1)，附 LGPL 正文和独立的 `-ffmpeg-source.zip`；**不得把 GPL/nonfree 构建混入发布包**。
下载物和测试媒体都在 `tmp/p6-media/`，没有第三方二进制入库。

## VFS 与所有权

归档、覆盖层和内存源共享 VFS 交付的只读压缩字节。探测、每个音频 voice 和每个视频 worker 另建独立的 AVFormatContext 和可 seek 的自定义 AVIO；不生成临时媒体文件，不按内容哈希永久保留 Movie。静态非托管回调以 GCHandle 找到自己的游标，捕获异常并返回 FFmpeg 错误码。

Movie 停止后移除具名音轨和缓存项；最后一个使用者退出即可回收源。外部声音的 128 MiB LRU 计入源字节和 PCM 窗口；带声音的 Movie 复用同一源、只计一次。无音轨 Movie 的源独立由活动视频对象持有（每个对象一份压缩源，另计）。解码器内部工作集与 RGBA 显示帧另计。解码上下文只在所属线程调用和释放；音频回调只取已发布 PCM。进程内没有管道超时，原生崩溃会影响整个 Player（[用户决定](../decisions.md#d-p6-media-04)）。

## 时间与音视频同步

- `PR_COUNT`/`PR_INDEX` 使用毫秒。视频 `live.dll` 两种实现均检查 IMediaSeeking 时间格式，MEDIA_TIME 路径将 100ns 除以 10000，见 COMP-P6MEDIA-01。
- 视频音轨进入与 BGM/SE 相同的混音器；无音轨时创建只有时间线的静音声音。输出设备实际消耗的帧数是主时钟。
- **显示源时间戳，不再重采样到 30 fps。** 以流 time_base 换算 `best_effort_timestamp`，各流首个解码时间戳归零；个别帧缺时间戳时用前帧时长外推。保留一张原生前瞻帧；取时钟之前最近的画面，`GetFramePositionMs` 为该帧真实的相对时间。追帧只对最后到期的画面转 RGBA，不重开解码器或 seek。
- 显式跳转、重播或时钟循环回卷时，`av_seek_frame(BACKWARD)` 定位目标前关键帧并 flush 解码器，再往前解到目标。有索引文件的解码工作量由 GOP 而不是影片前缀决定；无索引格式的搜索取决于解封装器。暂停冻结；短视频轨 EOF 后条件等待，较长音轨继续而画面保留最后一帧。
- 时间线为容器和所有流声明时长的最大值（必须正、有限且 ≤24 小时），首个视频流须有有效尺寸且 ≤16,777,216 像素。音频为交错 48 kHz 双声道 float，单声道不衰减复制，短音轨补零到时间线末尾。非零起点沿用各流归零；刻意设置 A/V 流间偏移的文件未与原版对齐。

工作线程尚未就绪时可能欠载；设备输出静音但不阻塞帧或延长位置。
常规已预取 PCM 无缺页时与解码结果一致。真实设备录音/唇音同步仍需 MEDIA-M2，不能由位置日志推导主观听感。

## Movie 如何交付一帧

- 每个活动 Movie 有一张 swscale 对齐的原生 RGBA 缓冲和一张紧排的托管显示图。工作线程只写前者；转换完成后在锁内发布，在图像被取走或 seek 作废前不能覆写。呈现线程的 `GetFrame(name, out revision)` 只在取走新帧时复制像素（行距相同时整块复制，否则逐行去掉对齐填充），同时提交 PTS 和修订号。工作线程可以接着解下一帧；它从不写入 GL 正在上传的显示图。
- 普通和 OVERLAY Movie 都把修订号交给 `TextureCache`。同一显示图只建一次纹理，此后仅在修订号改变时先提交待绘批次，再用 `UpdateTexture` 更新像素。`TrimTextures` 按活动显示列表保留这张图；换 SOURCE、Stop 或删除对象时在呈现线程注销旧图。显示图只借用到下次取该 Movie 的帧：普通场景在同一线程先构建再绘制，Flip 使用已绘制的 GPU 前景；要跨下一次构建保留的页截图才用 `Build(retainMovieFrames: true)` 固定当时像素。
- 第一次绘制有效源时最多等 100 ms，通常直接画首张到期图。若超时，该 tick 暂不画 Movie，记一条 Media/Debug；此后每 tick 非阻塞地取已就绪的帧。已有画面时，追帧、seek、重播和循环都继续画已提交的图，直到新代画面可用；不重用旧源的画面。停在视频 EOF 时没有新修订或上传。

**RJ102113 例**：标题 WMV 无音轨，800×600、30 fps、207 帧；最后 PTS 6.866 s、帧长 0.033 s，ASF 声明时长 7.366 s。Player 仍按声明时长循环，约 0.47 s 的尾段是有画面的末帧保持。旧版回卷时清空显示图，露出黑色背景。16 ms 隐藏逐帧截图中，影片相对时间 7,376 / 14,736 ms（两次回卷的首个绘制 tick）从全黑变为与解码末帧逐像素一致；7,392 / 14,752 ms 已是下一圈的第 0 帧。

**分配看影片尺寸**：改前非尾段每秒仅 `800×600×4×30` 的像素数组就占 54.9 MiB。Release 隐藏实时运行，标题稳态约 17 s（含两段末帧保持），800×600 / 1280×720 两种窗口的整进程分配分别从 57.16 / 57.13 降至 5.14 / 5.15 MiB/s，区间内新建 Movie 纹理均从 482 张降为 0。反过来，在 **800×600 窗口**播放 RJ01230478 的 1280×720 标题 WMV，原先是 110.22 MiB/s，改后 4.70 MiB/s。剩余数字含 VM、显示列表与性能采样；独立解码/交付测试预热后连续转换复制 120 帧，线程托管分配 0 字节。日志和截图在工作区 `tmp/p6-video-frames/`。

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
$env:LM_FFMPEG_DIR='<FFmpeg 8.1.3>/media'
$env:LM_GPU_TESTS='1'
dotnet test --project tests/LiveMaker.Tests -- --filter-class '*ExternalMediaTests'
dotnet test --project tests/LiveMaker.Player.Tests -- --filter-class '*VideoPresentationTests'
```

生成的 3 秒、160×96 测试源覆盖 MPEG-1/MP2、MPEG-2/MP2、AVI/MPEG4/PCM、WMV/WMV2/WMA、ASF/WMV2/WMA，以及独立 WMA/MP3。
`generate-media.ps1 -TimelineDirectory DIR` 另生成 72 秒 24fps 带 B 帧的 AVI、短视频/长音轨、VFR 间隙素材；设置 `LM_TEST_MEDIA_TIMELINES=DIR` 运行 `InProcessMediaTests`。测首帧耗时、GOP 解码帧数、两秒追帧、循环、EOF 空转和向后 seek 的重采样相位。`-ReferenceDirectory REF` 生成七种格式的参考 PCM 和五种视频的逐帧像素，设置 `LM_TEST_MEDIA_REFERENCE=REF` 运行 `ExternalMediaTests` 逐样本对照。未配置素材或 DLL 时门控用例跳过；缺后端与 Media 程序集无 Process.Start 的检查独立运行。

`LiveMaker.Player.exe --media-probe FILE OUTDIR [--log LOG]` 用发行版自身后端离线导出 `stereo.f32le`、`video.rgba` 与 `video-ms.txt`（按轨道存在与否；目标文件须不存在）。可与参考 CLI 的 `-af 'pan=stereo|c0=c0|c1=c0,apad' -t DURATION -ar 48000 -ac 2 -f f32le`（单声道）和 `-fps_mode passthrough -pix_fmt rgba -f rawvideo` 比较。CLI 的 `-t` 可能因 WMA 帧时间戳提早结束，将其未输出的声明尾部补零，与混音器交付的完整时间线比较。

## 交给统一实机包的最小实验

| 编号 | 准备与步骤 | 记录及可区分结果 |
| --- | --- | --- |
| MEDIA-M1 | 同一 MIDI/OGG、固定 SoundFont，播放到中段、seek 到尾部、循环、暂停中淡出；同时加载大图；原版副本和 Player 各跑一次 | 每 20ms INDEX/COUNT/PLAYING、回调欠载计数、设备 loopback 录音；区分时间继续静音、暂停等待、重播过期 PCM；另比较 MIDI 重复混响 |
| MEDIA-M2 | 带可见时间码和每秒短音的 MPEG/AVI/WMV，普通/overlay、缩放、点击事件删除、末帧、MovieStop 1秒淡出；用户手动切全屏和暂停 | 同步录屏/loopback、字幕时间码、音频峰位置、ONPLAYEND/对象存在日志；区分首开缺音、固定偏移、长期漂移、帧取整、末帧保留和 overlay 差异 |
| MEDIA-M3 | 获取带真实 `.lft` 的许可语料，记录指定 FONTNAME/FONTHEIGHT/BOLD/ITALIC；1×/2×、粗体、空格、缺字、描边各截一张原版和 Player | 字形像素/行距/基线/覆盖率；区分 0..64 与 0..255 灰阶、行方向、度量解释和缺字替代；合成文件不能关闭这些问题 |
| MEDIA-M4 | 在隔离的原版副本，用同一份 RJ102113 标题 WMV、同一 EXE/DLL、`REPEAT=TRUE` 播放。先测 DirectShow，若也测 WMP 则单独标明。使用者不点击，≥60 fps 录屏至少 5 圈（含桌面合成的实际视频面）；小脚本可每 10–16 ms 记录单调时间、`PR_INDEX/COUNT/PLAYING` | 用标题动画中同一可辨认画面相位测相邻两圈间隔，结合 INDEX 回零与末帧停留时长。区分在图像 EOS 约 6.90 s 回卷、保持末帧至 7.366 s 再回卷，以及回卷/换面期间露底或原生后端停播。记录每圈周期和两侧画面，不能只看 COUNT 或使用可能不含 overlay 的 SaveScreen。实测前不修改 Player 的循环点。 |

P4-M02 的 Movie 手册契约对应本文组件表；原始套件中手册与目标后端的冲突，以同一文件、同一 EXE/DLL、同一显示通道的对照为准。

[原始证据与阶段记录](../archive/docs/design/video.md)。
