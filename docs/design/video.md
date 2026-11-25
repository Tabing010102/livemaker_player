# 视频、WMA 与进程内 FFmpeg

## 加载与资源所有权

`FfmpegBackend` 用 MIT 绑定 FFmpeg.AutoGen 8.1.0 调用 [FFmpeg 8.1.3 五个 LGPL DLL](../../build/dist/ffmpeg/lock.psd1)。`LM_FFMPEG_DIR` 显式时只查该目录，否则查程序旁 `media/`；绝对 Unicode 路径按依赖序载入。每库 `_version()` 大版本须分别匹配 avformat/avcodec/avutil/swscale/swresample=62/62/60/9/6，小版本不低于绑定。全局委托使换库需重启。缺源/库/ABI 不合记录原因；`NullVideoHost` 的 COUNT=0、PLAYING=false，无伪造完成通知，脚本继续，WMA/MP3 同样降级。发行/源码与替换见[发布](release.md)，不捆 GPL/nonfree。

VFS 给归档/散覆盖/mem 的只读压缩字节，无临时文件。probe、每个 audio voice/video worker 各有可 seek 的自定义 AVIO、独立游标（GCHandle）与格式/解码上下文；静态非托管回调将异常转错误码，上下文只在所属线程使用/释放。音频回调只读已发布 PCM。外部声音 LRU 计压缩源和窗口；有声 Movie 共享源只计一次，停止即移除专用音轨/缓存；无声 Movie 各持一份源，不永久缓存。解码器工作集与 RGBA 另计。进程内解码故障无子进程隔离，见 [D-P6-MEDIA-04](../decisions.md#d-p6-media-04)。

## 时间与音视频同步

- 时间线取容器/所有流声明时长最大值（须正、有限且≤24h），首视频流尺寸有效且≤16,777,216像素。音轨进同一 48kHz 双声道 float 混音器，无声视频也有静音时钟；单声道无衰减复制，短轨补零。设备实际消费帧是主钟，欠载补零继续；无设备用离线时钟。COUNT/INDEX 为 ms（DLL 两后端 MEDIA_TIME/10000）。
- 按流 time_base 换算 best_effort_timestamp，各流首个时间戳归零，缺 PTS 由前帧时长外推。保一张原生前瞻帧，取时钟之前最近的画面，只转最后到期帧；GetFramePositionMs 返回该帧的相对 PTS。显式 seek/重播/回卷用 `av_seek_frame(BACKWARD)` 后 flush，从前关键帧解到目标；工作量依 GOP/容器索引。暂停冻结；图像先结束时音轨和主钟继续。刻意错开 A/V 首 PTS、设备唇同步未与原作对齐。

## Movie 如何交付一帧

每实例复用一张 swscale 对齐原生 RGBA 与一张紧排托管显示图。worker 只写原生面，完成后在锁内发布，取走或 seek 作废前不能改。呈现线程 `GetFrame(name,out revision)` 仅对新帧复制（同 stride 整块，否则逐行）、同时交 PTS/修订。普通与 OVERLAY 的同一显示图只建一次纹理；修订变则先提交待绘批次再 UpdateTexture。活动表 pin 图，换 SOURCE/Stop/删除在渲染线程注销。图只借到下次取帧；Flip 用已绘 GPU 前景，跨构建保留截图需 `Build(retainMovieFrames:true)` 固定像素。

首帧至多等100ms，超时暂不画、记 Media/Debug，随后每 tick 非阻塞。追帧、回卷、seek 保留同一源最后已交图直到新图就绪；换源不得留旧图。EOF 不递增修订、不上传。分配取决于**影片尺寸**，与窗口缩放无关。RJ102113 标题 ASF 声明7.366s、图像约6.90s结束，Player 保末帧至声明末；原作回卷点见 MEDIA-M4。

非循环图像流到达 EOF 后，worker 等最后一个已发布的原生帧被复制，随即在自己的线程释放 RGBA、解码器和 AVIO 并退出。Movie 保留源、同一显示图/纹理、PTS 和修订；显示末帧不再开 worker。重播、显式 seek 或主钟实际回卷时才重开；关闭循环也能释放已排空的 worker。单改 REPEAT 不会启动已经停下的主钟。换源/Stop/删除先撤回未读帧，再注销旧显示图；普通 EOF 不注销。图像生命周期不参与音轨、ONPLAYEND 或 MovieStop Wait 的完成判定。

## Movie / MediaPlay 的语义

手册 `media/script/option8.html`、[COMP-P6MEDIA-01](../compatibility.md#comp-p6media-01)。Movie 建 LT_VIDEO=16，SOURCE 加载原始宽高、自动播放。LEFT/TOP 随父，普通面可缩放/offset/裁剪/旋转/翻转；全屏及点击跳过由脚本决定。OVERLAY 最前、不做 alpha/旋转/合成，Player 用末层不透明纹理模拟。PAUSED 与 ANIPAUSED 均停时钟，前者还禁点击。音量0–1000、平衡±10000、DELAY 淡入 ms，见 [COMP-STEP4C](../compatibility.md#comp-step4c)。Cabinet 暂停，补充槽记位置/模式，原生视频存档互通未证。

MediaPlay 从0重播，非循环保末帧；Player 只对非 repeat/非 AUTOSCRAP 的自然结束发一次通知。MovieStop(Time≤0) 即删，正时长淡出到期删除当时实例。原作 Wait=TRUE 等的是**对象消失**，部分重播后停滞、自然完毕可每帧重复入队（[COMP-P6MEDIA-04/05](../compatibility.md#comp-p6media-04)）。样例本机 DirectShow 对同一 WMV 在自定义 ASF 路径停住，WMP 可播；WMP 子窗口接点击、原生 SaveScreen 可无视频面，不能推及全部 WMV（[原版判据](../compatibility.md#comp-native-p6-r4)）。MP3 是扩展。

## 格式与测试

`build/generate-media.ps1 -Ffmpeg <生成工具> -OutputDirectory <媒体目录>` 生成 MPEG-1/2、AVI、WMV、ASF、独立 WMA/MP3；`-TimelineDirectory` 加长 GOP/B帧、短视频长音轨、VFR，`-ReferenceDirectory` 写参考 PCM/像素。设 `LM_TEST_MEDIA`、`LM_TEST_MEDIA_TIMELINES`、`LM_TEST_MEDIA_REFERENCE` 与 `LM_FFMPEG_DIR` 对应目录；`ExternalMediaTests`、`InProcessMediaTests`、`VideoPresentationTests`（另设 `LM_GPU_TESTS=1`）分别核解码、时间线和 GPU。发行版 `--media-probe FILE OUTDIR [--log LOG]` 离线写新 `stereo.f32le/video.rgba/video-ms.txt`；比 FFmpeg CLI 时单声道先复制、apad 到声明时长、48kHz/stereo/f32，视频 passthrough RGBA；WMA 参考尾短则补零再比。

## 交给统一实机包的最小实验

- <a id="media-m1"></a>**MEDIA-M1**：固定声库和 MIDI/OGG，中段/尾 seek、循环、暂停中淡出并加载大图。两端记每20ms INDEX/COUNT/PLAYING，Player 加 underrun、设备 loopback；分清静音推进、停钟、过期 PCM 或 MIDI 尾音。
- <a id="media-m2"></a>**MEDIA-M2**：同一带时间码/1Hz短音 MPEG/AVI/WMV，普通/overlay、缩放、暂停/全屏/点击删除、末帧、1s MovieStop；同步录屏/回录与 ONPLAYEND、对象日志，分清首开缺音、固定偏移、长期漂移、帧舍入与后端差异。
- <a id="media-m3"></a>**MEDIA-M3**：有许可真实 `.lft` 才做。记 FONTNAME/FONTHEIGHT/BOLD/ITALIC，原作/Player 1×/2× 比粗体、空格、缺字、描边，查像素/行距/基线、0..64 或0..255灰阶及行向。
- <a id="media-m4"></a>**MEDIA-M4**：RJ102113 原版副本同 EXE/DLL 与标题 WMV，REPEAT=TRUE，不点击；先 DirectShow，WMP 单列。≥60fps 录实际视频面至少5圈，可每10–16ms 记单调时间、INDEX/COUNT/PLAYING。按可辨动画相位量每圈间隔，结合回零/末帧保持，辨图像 EOS 约6.90s 或 ASF 7.366s 回卷、露底或停播；不能只看 COUNT 或可能漏 overlay 的 SaveScreen。P4-M02 的 Movie 手册契约与设备结果分判。
