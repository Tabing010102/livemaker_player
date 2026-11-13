# Phase 0：窗口、输入、字体与 MIDI 验证

核实日期：2026-11-14。整理自工作区 `tool/spike/RESULTS.md`（P0-S2）；以下章节编号与原报告一致，
便于追溯。工程决策见 [`decisions.md`](../decisions.md)。原始证据保留在工作区，本文不打包游戏资源、
SoundFont、系统字体、截图或音频。

## 1. 总结与适用环境

实测环境为 Windows x64、.NET SDK 10.0.404 / runtime 10.0.15、NVIDIA RTX 5060（驱动 576.88，
OpenGL 3.3）、默认 WASAPI 设备。完整自动运行的 9 个场景退出码均为 0，合计约 41 秒；
Release 构建 0 警告、0 错误。依据：`tmp/spike_results/build.log`、`run-summary.json`。

- Raylib-cs 8.1.0 / raylib 6.0 的窗口、离屏纹理、shader、黑边缩放、加算、隐藏截图、原生音频回调通过。
- Q4：保留 Raylib，编辑框改走 Windows 文本输入桥接；裸 `GetCharPressed()` 每帧只有 16 项，
  burst 场景的通过条件是桥接保留全文，并非原生队列无损。
- Q5：默认 FontStashSharp 加载两个 TTC 均失败；内存拆出五个独立 face 后通过加载及像素验证。
- MeltySynth 2.4.1 合成一首 74.56 秒 MIDI 用时 1.54 秒，约 48.4 倍实时；同一 PCM 回调实际播放约 5 秒。

## 2. 代码、复现与证据位置

独立工程 `tool/spike/Spikes.csproj` / `Spikes.slnx` 目标为 net10.0；不安全代码仅在该 spike 开启。

| 工作区源文件 | 用途 |
| --- | --- |
| `RenderSpike.cs` | 离屏、GLSL、黑边缩放、加算、回读像素断言 |
| `AudioSpike.cs` | Cdecl 原生音频回调、PCM 供数与时序统计 |
| `ImeSpike.cs` / `DesktopCapture.cs` | Unicode/真实拼音、WndProc/IMM、组字日志与局部候选截图 |
| `TtcSplitter.cs` / `FontSpike.cs` | TTC face 枚举、内存拆分、CPU 字形绘制 |
| `MidiSpike.cs` | 独立 SMF 扫描、MeltySynth 合成、WAV 导出、设备播放 |
| `Run-Spikes.ps1` / `Get-SoundFont.ps1` | 顺序执行自动场景 / 下载固定音色库及核对哈希 |
| `CandidateProbe.ps1` / `inspect_native.py` | UIA 候选诊断 / raylib.dll 导入表扫描 |

在工作区根目录运行 `pwsh -File tool/spike/Get-SoundFont.ps1` 准备音色库，再运行
`pwsh -File tool/spike/Run-Spikes.ps1`；已还原依赖时可加 `-NoRestore`。
脚本使用代理及工作区内缓存，场景依次争取焦点并自动退出。
本文整理未重跑这些桌面场景；以下数值均来自已有原始日志。

证据总目录为 `tmp/spike_results/`，下文简写的 JSON、JSONL、PNG、console 日志均相对于此目录。
SoundFont 与许可在 `tmp/soundfonts/`，上游只读参考源码在 `tmp/spike_sources/`。

## 3. 实测版本与许可

| 依赖 | 版本 | 依据与范围 |
| --- | --- | --- |
| Raylib-cs / raylib | 8.1.0 / 6.0 | 包内原生库，日志确认 DESKTOP / GLFW；Zlib |
| FontStashSharp.PlatformAgnostic | 1.6.2 | net8.0 程序集供 net10.0 使用；Zlib |
| FontStashSharp.Base / Rasterizers.StbTrueTypeSharp | 1.2.9 | 传递依赖；Zlib |
| StbTrueTypeSharp | 1.26.13 | 底层可按 TTC offset 初始化；Unlicense 或 MIT |
| StbImageSharp / StbImageWriteSharp | 2.30.16 / 1.16.7 | PNG 再解码 / CPU 导出，许可依据见决策 D003 |
| MeltySynth | 2.4.1 | MIT，纯托管 |
| ppy.SDL3-CS | 2026.1002.1 | 仅调研，没有运行其 native 后端 |

版本来自 2026-11-14 NuGet flat-container 列表及实际包；许可依据为 nuspec、包内许可和 D003
列出的上游 README。`System.Drawing.Primitives` 仅用于 Point/Rectangle 接口类型，没有使用 GDI+ 字体渲染。

<a id="render"></a>
## 4. 渲染、隐藏窗口与离屏 alpha

逻辑画面 320×180，输出 640×480，缩放 2 倍，上下各留 60 像素黑边。
运行到第 60 帧，从最终离屏纹理读回，翻转 OpenGL Y 方向，导出 PNG 再解码检查：

| 检查 | 实际 RGB |
| --- | --- |
| 顶/底黑边 | `0,0,0` |
| 背景 | `40,60,80` |
| 亮度 0.5、透明度 0.5 | `70,55,53` |
| 加算 | `60,80,100` |
| 下方绿色定位块 | `0,228,48`，方向正确 |

`ConfigFlags.HiddenWindow` 下 `IsWindowHidden()` 为 true，GL 上下文、绘制与回读均成功；
可见/隐藏 PNG 的 SHA-256 相同。证据：`render-visible.png/.json`、`render-hidden.png/.json` 及 console 日志。
方法可用于指定帧截图回归，但仍需要桌面会话和 GPU，不代表无显示服务也能渲染。

默认混合的 alpha 通道也用 SRC_ALPHA/ONE_MINUS_SRC_ALPHA，不透明背景叠半透明图元后 alpha 变为约 0.75，
再次合成时二次变暗，最初亮度块为 `52,41,40`。使用 `BlendMode.CustomSeparate`：
RGB 因子 `SRC_ALPHA/ONE_MINUS_SRC_ALPHA`，alpha 因子 `ONE/ONE_MINUS_SRC_ALPHA` 后得到期望值。
本次验证的是不透明场景目标；透明中间纹理仍须统一直通/预乘 alpha 约定。

<a id="audio"></a>
## 5. PCM 回调与缓冲

`SetAudioStreamCallback` 使用静态 `[UnmanagedCallersOnly]` 方法，函数指针签名
`delegate* unmanaged[Cdecl]<void*, uint, void>`。输出 **48 kHz、float32、双声道交错**；
`uint` 是帧数，填充样本数为 `frames * 2`。主线程休眠 5 秒，音频线程独立供数。

| 指标 | 440 Hz 正弦 | MIDI 前 5 秒 |
| --- | ---: | ---: |
| 回调 / 帧数 | 500 / 240,000 | 501 / 240,480 |
| 每块 | 480 帧 / 10 ms | 480 帧 / 10 ms |
| 间隔中位 / P95 | 9.976 / 10.544 ms | 9.970 / 10.594 ms |
| 耗时 P95 / 最大 | 0.0167 / 0.0284 ms | 0.0111 / 0.0231 ms |
| 超预算回调 / 异常 | 0 / 无 | 0 / 无 |
| RMS | 0.084853 | 0.073763 |

`SetAudioStreamBufferSizeDefault(1024)` 请求半缓冲 21.33 ms、双缓冲 42.67 ms；
实际设备日志为 WASAPI、48 kHz、period 1440 帧（30 ms）。`raudio.c` 将普通 stream 子缓冲
至少放大到 device period，所以推送式双缓冲在本机至少 2×1440 帧。
**回调模式在 `ReadAudioBufferFramesInInternalFormat` 直接供数，绕过该双缓冲；本次请求实际为 480 帧。**
不能将 42.67 或 60 ms 当作回调播放延迟，也未测扬声器/loopback 延迟或公共 underrun 计数。

证据：`audio-sine.json`、`audio-midi.json`、`audio-sine-console.log`、`midi-console.log`。
MIDI 先离线合成，再由回调读 PCM；未在音频回调中即时合成。

<a id="ime"></a>
## 6. Q4：提交、组字和候选定位

| 场景 | 观察 | 证据 |
| --- | --- | --- |
| Unicode 注入 `中文𠀀😀` | 原生队列正确给出四个 Unicode scalar | `ime-inject.json/.jsonl` |
| 同轮轮询前注入 32 个“中”和两个非 BMP 字符 | GetCharPressed 仅保留前 16 项；桥接保留全部 34 scalars | `ime-burst.json/.jsonl` |
| 微软拼音 HKL `0x08040804`，普通按键 NIHAO + 空格 | 真实组字消息，提交“你好” | `ime-pinyin.json/.jsonl` |
| 自绘组字 | 消费 composition/result，屏蔽默认组字窗口，完整提交 | `ime-pinyin-custom-refresh.json/.jsonl` |

桥接要点：通过 `GetWindowHandle()` 得 HWND，子类化 WndProc、保持委托存活并在关闭前恢复；
以 `ImmGetCompositionStringW` 读取 COMPSTR/RESULTSTR/CURSORPOS，长度按字节处理后解 UTF-16。
普通提交可从 WM_CHAR/WM_UNICHAR 收集并处理代理对；自绘组字模式从 GCS_RESULTSTR 入队，
不能再把对应 WM_CHAR 重复入队。自绘路径的 GetCharPressed 为空是预期结果。

定位用客户区坐标、`CFS_RECT` 与 `CFS_EXCLUDE`，需把逻辑 caret 经缩放、黑边、DPI 映射。
IMM 设置及回读都成功，但本机微软拼音已显示的候选条在**仅移动 caret 时仍留旧位置**，
下一次真实组字编辑才更新。caret 从 `(220,180)` 移到 `(480,260)`，编辑后候选左上从
`(220,210)` 变为 `(480,290)`；证据 `ime-custom-refresh-first-position.png`、
`ime-custom-refresh-second-position.png`，未编辑的停留对照为 `ime-custom-first-position.png`、
`ime-custom-second-position.png`。`CFS_CANDIDATEPOS` 也有同样延迟（`ime-candidatepos*.png/.jsonl`）。

UIA 未取得 TextInputHost 的可读候选子节点（`ime-candidate-uia.json`），全屏宿主矩形也不等于候选矩形；
位置结论依据局部截图，不依据 API 成功返回值。
非 BMP 已经 Unicode 注入验证，但真实拼音只提交了 BMP 文本；多 DPI、缩放、长句、其它 IME、
真实扩展汉字候选以及无新输入的动态定位仍待覆盖。

SDL3 的窗口、target texture、GPU shader、单条 PCM 流及 UTF-8 text input/editing 接口已作源码/文档调研，
没有实际运行。其 Windows IME 也用 IMM 的 CFS_RECT/CFS_EXCLUDE，不能断言换后端就会消除候选延迟。
当前选择为 Raylib + Player 层 Windows 文本适配器。

<a id="ttc"></a>
## 7. Q5：TTC 拆分

FontStashSharp 默认 `AddFont(byte[])` 对 `msgothic.ttc`、`msyh.ttc` 均报 `stbtt_InitFont failed`。
调用链 `FontSystem.AddFont → IFontLoader.Load → StbTrueTypeSharpSource → CreateFont(data, 0)`
把 0 当 sfnt 字节偏移，而不是 face index；默认 loader 未调用底层 `stbtt_GetFontOffsetForIndex`。

`tool/spike/TtcSplitter.cs` 读取 ttcf offset 数组与 name 表，逐 face 拷贝各表（原偏移相对整个 TTC），
重建单字体目录、重写偏移、4 字节对齐、删除失效 DSIG，重算表 checksum 和 `head.checkSumAdjustment`。
整文件 uint32 求和必须为 `0xB1B0AFBA`。

| TTC | face | 名称 | 变化像素 / 文本宽度 |
| --- | ---: | --- | ---: |
| msgothic | 0 | MS Gothic | 7,950 / 948 |
| msgothic | 1 | MS UI Gothic | 7,867 / 824 |
| msgothic | 2 | MS PGothic | 7,909 / 849 |
| msyh | 0 | Microsoft YaHei | 5,346 / 699 |
| msyh | 1 | Microsoft YaHei UI | 5,766 / 727 |

五个 face 的表/整文件校验和均正确；测试字符的 glyph index 与原 TTC 正确 offset 直接加载一致；
测试行缺字为 0，PNG 与 CPU RGBA 帧缓冲逐字节一致，画面非空且 hash 各异。
CPU 适配器仅覆盖本次无旋转、单位缩放的 quad 和预乘 alpha。证据：`fonts.json`、`msgothic-face-{0,1,2}.png`、`msyh-face-{0,1}.png`。
主工程后续采用“系统字体名 → TTC path/face index → 内存 sfnt”，按需缓存，移植到 LiveMaker.Media；
其它 TTC、CFF、可变字体和完整排版未验证。

<a id="midi"></a>
## 8. MIDI、CC111 与 Q11

输入为工作区解包树中的 `DS-ba04.mid`，音色库 GeneralUser GS 1.471。

| 项目 | 实测 |
| --- | ---: |
| 独立 SMF tempo-map 长度 | 74.560872529 s |
| MeltySynth 长度 | 74.5606167 s |
| PCM | 3,578,910 帧 / 48 kHz，74.560625 s |
| 两种 MIDI 长度差 / PCM 与库长度差 | 0.256 ms / 8.3 µs |
| 音色库加载 / 全曲合成 | 64.4 ms / 1.5411 s |
| 合成速度 | 48.38 倍实时，JIT 预热与加载不计入 |
| RMS / peak / 削波样本 | 0.084747 / 0.562326 / 0 |

证据：`midi.json`、`sample-midi.wav`、`audio-midi.json`、`midi-console.log`。
WAV 为 PCM16 双声道；设备播放读内存 float PCM。时长断言不包括 release/reverb 尾音。
默认 block 64 帧，到时间线末尾时 EndOfSequence 仍为 false，补两个 block 后才为 true；
运行时位置应按实际消耗帧累计，不能直接照搬 block 级 sequencer position。

### 循环标记

`midi-survey.json` 独立扫描全部 **46 个 MIDI，43 个含 CC111，共 46 条此控制事件**。
DS-ba04 的标记在 track 8、tick 18,240、零起始 channel 9，value 97。
另有 3 个文件含 Meta06 标记，不能把所有 Meta06 都视为循环。
spike 使用 `Play(..., false)`，未启用或实现循环。播放器必须实现 CC111 循环点；
原版对起点、多标记、控制器状态恢复等的精确行为仍需核实，不能把标记普查写成循环播放已通过。

### 音色库许可

GeneralUser GS 1.471 为 31,281,186 字节，来自 ROCKNIX 镜像固定提交
`8fe2798d527f1dfa2d58baf78ac7b1820a575703`，SHA-256 为
`F45B6B4A68B6BF3D792FCBB6D7DE24DC701A0F89C5900A21EF3AAECE993B839A`。
原文为 `tmp/soundfonts/GeneralUser-GS-1.471-LICENSE.txt`（License v2.0），另有同前缀 README。

许可允许私人/商业音乐创作、用于软件项目及修改音色库或包装；网站转载应链接作者页面或自托管，
不要直链作者下载文件。作者同时说明无法完全追溯部分历史采样来源。
这是独立自定义许可，不能把 SF2 标成 MIT/GPL。Q11 当前决定为先支持用户指定或独立下载；
是否随播放器分发待定，若分发应保留完整许可与来源。
本次没有与原版 Windows MIDI 音色作听感或逐采样一致性对照。

<a id="distribution"></a>
## 9. 原生库分发

- Raylib-cs 包含 `runtimes/win-x64/native/raylib.dll`，无需另配 GLFW DLL；包中其它 RID 资源不能混用，
  当前未列 win-arm64/Linux arm64。发布指定 win-x64，并维持绑定 8.1.0 与 native 6.0 的 ABI 配对。
- `native-imports.json` 确认 PE machine `0x8664`，静态导入为 KERNEL32/USER32/GDI32/WINMM/SHELL32，
  未发现独立 VC runtime 的静态导入；实际运行仍使用系统图形、音频和驱动。
- `PublishSingleFile=true` 本身不保证包含 native；嵌入后启动释放需要
  `IncludeNativeLibrariesForSelfExtract=true`。Windows 默认释放到 `%TEMP%/.net`，
  `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 可改位置。这是文档核对，尚未做自包含 publish 实测。
- Windows 系统 DLL 不随包复制；系统 TTC 不随包分发。保留 Raylib/GLFW、FontStashSharp、MeltySynth
  等第三方声明，SoundFont 独立处理。

## 10. 来源与验证边界

实测数值只代表上述机器和包版本；SDL3 能力、单文件发布为文档/源码核对。
本文整理时再次查阅 .NET 单文件文档及 raylib 回调 API 文档，与原报告一致，不扩充实测范围。

- [Raylib-cs v8.1.0](https://github.com/raylib-cs/raylib-cs/tree/v8.1.0)，提交 `d7b4d3c18f95f1eff9d19a91b1f428ef7d917780`。
- [raylib 6.0 raudio.c](https://github.com/raysan5/raylib/blob/6.0/src/raudio.c) 与
  [GLFW 后端](https://github.com/raysan5/raylib/blob/6.0/src/platforms/rcore_desktop_glfw.c)：缓冲/回调与固定字符队列。
- [FontStashSharp](https://github.com/FontStashSharp/FontStashSharp)，包对应提交 `07c39c0aed7bf844f52e5544ebde814d37d3b12d`；
  [Base / stb loader](https://github.com/FontStashSharp/FontStashSharp.Base)，提交 `a02e0f602f81fb73856e9548a2c841302bc92cc3`。
- [ImmSetCandidateWindow](https://learn.microsoft.com/en-us/windows/win32/api/imm/nf-imm-immsetcandidatewindow)、
  [ImmGetCompositionStringW](https://learn.microsoft.com/en-us/windows/win32/api/imm/nf-imm-immgetcompositionstringw)。
- [SDL_SetTextInputArea](https://wiki.libsdl.org/SDL3/SDL_SetTextInputArea) 与
  [SDL Windows IME](https://github.com/libsdl-org/SDL/blob/main/src/video/windows/SDL_windowskeyboard.c)。
- [MeltySynth](https://github.com/sinshu/meltysynth)、
  [GeneralUser 固定镜像与许可](https://github.com/ROCKNIX/generaluser-gs/tree/8fe2798d527f1dfa2d58baf78ac7b1820a575703)。
- [.NET 单文件 native 部署](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)。
