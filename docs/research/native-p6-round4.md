# P6-NATIVE 第4轮：区分WMV文件、DirectShow环境与原版专用路径

日期：2026-11-16。证据根`tmp/p6-native/round4/`。
结论：本机通用I386 DirectShow能够播放原WMV及全部离线变体；原版的两种DS WMV控制仍以第3轮实际停滞为准。
默认以已确认的WMP路径作原版执行参考，DS两项留Sweep并使用窄匹配预期限制。

## 1. 原版输入与协调者修复

原生证据均来自`tmp/native-smoke/ddf0164/`，此次开发没有运行原版EXE或加载live.dll：

| 结果目录 | 观察 |
|---|---|
| `results-20261115-232437875` | 默认15项，约206秒；真正cold/warm通过；散文件WMV停`smoke.lsb(0)` Movie |
| `results-20261115-233033339` | 官方两标题重跑complete；nonWhite=8343/9512、exit0、出口页Calc |
| `results-20261115-233105014` | Sweep29项，约247秒；归档None WMV同样停Movie；WMP完成；其它自动/真人检查点符合预期 |

标题确已绘制完整，旧GetDC(window)+GetPixel跨进程采样得到0。协调者`dd5efe9`改为从截图同源的
BitBlt+GetDIBits客户区像素取色，本轮保留；此前`8aa5a7c`共享日志读取也保留。
两个DS WMV均无弹框、无崩溃、日志不再前进、被停滞阈值结束，无原生存档帧。

## 2. 独立I386 DirectShow程序

源码及复现：`verification/native-dshow/`。使用LiveLog/SmokeStub同一套MinGW32 GCC 6.3.0：

```text
gcc -m32 -std=gnu99 -O2 -Wall -Wextra -Werror -static-libgcc DShowProbe.c -lole32 -lshell32
```

PE Machine=`I386`、指针32位；旧MinGW缺失DirectShow接口声明，因此按Windows SDK的COM槽位声明类型化调用。
诊断只运行自建EXE与本机DirectShow过滤器。记录每个主要调用的HRESULT、过滤器名称/CLSID、连接pin媒体类型、
Run、EC_COMPLETE及退出码；禁用视频窗口AutoShow/Visible并静音。
等待EC_COMPLETE最多10秒，外层进程截止20秒，调用前后刷新JSONL，建图挂起也可留下最后尝试的调用。

环境记录：Windows API报告`10.0.19044.0`；FFmpeg `N-128889-g88c46fce27-20261113`。
原WMV为212113字节，SHA256：
`80dbd51313d8f08568c05f685f4c0239c558b61b07977865a7fffc453513e66e`。
用独立pylivemaker读取第3轮原版归档，比对确认测试的是同一payload。

### 矩阵及实测

- 原WMV + 24变体 + MPG/MPEG4-AVI/RGB-AVI控制，共28输入。
- 变体为WMV1/WMV2 × 无音轨/WMAv2 × GOP1/50 × indexed文件/nonseekable ASF管道/真正移除索引。
- 3条路径：普通RenderFile、强制AsyncReader→Render输出pin、强制插入RGB24/FORMAT_VideoInfo SampleGrabber。
  RGB24插在已连接视频路径中，不能被智能建图绕开；要求非空样本缓冲。

| 模式 | 完成 / 项数 | 单进程实测范围 |
|---|---:|---:|
| RenderFile | 28/28 | 3.439–3.973秒 |
| AsyncReader | 28/28 | 3.447–3.993秒 |
| 强制RGB24 | 28/28 | 3.446–3.999秒 |

全部exit0、无超时、有连接视频且EC_COMPLETE；全部RGB24控制有非空缓冲。
最终证据分为`directshow-final/`的60项和`directshow-noindex/`的24项；摘要分别为
`directshow-summary.json`、`directshow-noindex-summary.json`。早期`matrix/`、`rgb24-matrix/`是探索证据。

**索引判别的重要纠正**：非seekable管道并不保证无索引。这版FFmpeg仍在管道输出附加Simple Index，
File Properties flags从2变3（broadcast+seekable），文件/Data Object长度未回填。
`asf_index.py`从8个indexed变体移除尾Simple Index并修正File Properties长度，编码packet保持不变；
摘要检查实际对象/长度和字节变换，8个真正无索引输入的3种路径全部完成。
使用的是普通`-f asf`，不是将`asf_stream`的MMS包装伪装成WMV。

原WMV普通图：WM ASF Reader → WMVideo Decoder DMO / WMAudio Decoder DMO → Video Renderer / DirectSound。
强制AsyncReader时经本机LAV Splitter，说明可用的另一条流源/分离路径也成功；不等于复现LiveMaker的自定义源。
主要建图和Wait返回S_OK；Run返回S_OK或异步状态转换S_FALSE均为成功，最终以EC_COMPLETE判断。

附加控制：显式创建WM ASF Reader，AddFilter、IFileSourceFilter.Load、逐输出pin Render，绝对/相对WMV文件名均完成
（`directshow/asf-absolute.jsonl`、`asf-relative.jsonl`）。自建诊断经Locale Emulator运行原WMV和MPG也均exit0
（`le/results.json`）。这些对照仍未执行原版。

## 3. live.dll静态建图方式

目标SHA256=`19167dc6cef4f5175eea41bf28bcd7b9d91541dcba3eb4032dd82234baf443d8`，ImageBase=`10000000`。
使用只读PE/Capstone；地址与GUID证据在`static/metadata.json`、`static/live-video.asm.txt`，
完整定位表已写入[IDA地标](ida-landmarks.md)。

1. `liveVidmanAdd 10002070 → 10005AC0`按合成/overlay分流；合成建图为`10006210`。
2. `10005D00`只把mpg/mpeg/mpv/m1v/dat/avi/mov归入自定义源分支；WMV进入显式WM ASF Reader分支。
3. `100063F1`创建FilterGraph；`10006499/100064C0 → 100013C0`构造并加入自定义视频renderer。
4. `10006533`创建WM ASF Reader，`10006550`AddFilter；`1000655E → 100061C0`安装IObjectWithSite站点。
5. `100065BF`调用IFileSourceFilter.Load；`100060A0`枚举输出pin，`10006144`调用IGraphBuilder.Render。
   此路径不是简单RenderFile。
6. renderer在`100016D0`检查FORMAT_VideoInfo、MEDIATYPE_Video、RGB24，随后检查24bit/BI_RGB，
   `10001775`调用CreateDIBSection。这是自定义renderer，不应仅凭媒体类型约束就称其为标准SampleGrabber。
7. `10001D50`是CKeyProvider::QueryService，服务GUID为IID_IWMReader；`10012D1D`创建旧证书对象，
   其接口GUID `d9b67d36-a9ad-4eb4-baef-db284ef5504c`由SDK `wmsecure.h`核实为IWMAuthorizer。
   DLL有`CKeyProvider::QueryService failed to create certificate!`字符串。

这解释了为什么MPG/AVI的成功不能直接证明原版WMV路径也可用：两者源路径和站点集成不同。
原WMV独立ASF Load和RGB24控制均成功，故**不能归因于WMV编码损坏、通用32位DirectShow缺解码器或RGB24本身不支持**。
原版挂起的具体调用仍未动态定位；KeyProvider、原版线程/站点/自定义渲染器交互只是差异点，不是已证实根因。
准确结论是此次原版/环境的专用集成路径限制，不是宣称所有原版都不支持WMV。

资料核对：
- [Microsoft WM ASF Reader](https://learn.microsoft.com/en-us/windows/win32/directshow/wm-asf-reader-filter)
- [ISampleGrabber::SetMediaType](https://learn.microsoft.com/en-us/windows/win32/directshow/isamplegrabber-setmediatype)
- [FFmpeg ASF muxer](https://ffmpeg.org/ffmpeg-all.html#asf_002c-asf_005fstream)
- 本机SDK `strmif.h`、`control.h`、`wmsdkidl.h`、`wmsecure.h`，官方LiveMaker手册来源沿用[第3轮记录](native-p6-round3.md)。

## 4. 参考路径与精确预期限制

保留WMV原字节。尚无新编码经原版确认成功，不能用独立DirectShow成功代替原版确认。
默认`video-wmp`使用协调者已确认的`UseWMP=1`路径；WMP原生GAL不包含视频表面，执行完成与画面统计分开。
DS归档及散文件两项留Sweep：只在以下条件全部满足时记`expected-limit`：

- 声明`expectedNativeLimit=true`和明确的`nativeLimit`合同；原始status为stopped。
- 尾点精确为`smoke.lsb(0)` Movie，无日志≥7秒，因stall强制结束，exit0。
- 有窗口截图，全部预期后续槽/GAL仍缺失；无弹框、启动失败、缺输入、采集/清单/尾读等错误。

原始reason、尾行、缺产物及`observedStatus=stopped`均保留；只有匹配时`nativeLimitMatched=true`、`failure=false`。
崩溃/弹框/硬超时/错尾点/提前退出或Movie之后缺产物仍失败；改善后真正完成仍为complete。
summary单列complete、expectedWait、expectedNativeLimit、failure计数。check-kit只允许这两个DS WMV声明限制，
检查它们在Sweep、内容相等、存储方式和Movie行；默认WMP不得带豁免标记。

默认15项、Sweep29项；预算212/213秒。上轮实测206/247秒是历史记录，新包耗时以协调者summary为准。

## 5. 验收与交付

- `build-candidate.log`：.NET build 0 warning / 0 error。
- `tests-resources.log`：1027通过、0失败、0跳过，3分52秒；样例/官方/GPU/SoundFont/FFmpeg等全资源。
- `check-candidate.json`、`audit-candidate.json`：44项计划、35归档/3855份LSB；24保存终点、11观察型/2关闭型轮询检查点。
- `check-intermediate.json`、`audit-intermediate.json`：37归档/3861份LSB的中间完整构建。
- `stub-final/self-test.json`：35分类场景，含7个精确限制正反例、标题采样、输入时序、共享日志/半行/补尾、
  宿主死亡父子清理、上轮残留清理和全局截止，全部通过。
- 初次`stub-1`首个complete因1.5秒退出导致冷启动漏截图，被正确拒绝。仅将正常complete替身停留延长至4秒，
  保留真实截图要求；完整重跑通过，初次失败证据保留。
- `check-final.json`、`audit-final.json`、`dry-final-*.log`及`delivery.json`记录最终新SHA包身份、审计、依赖演练及清理。

本轮改动集中于验证构建器、诊断/采集工具和文档。最终包位于`tmp/native-smoke/<新sha>/`，
由协调者再跑默认集和Sweep后决定合并。旧包及原生结果目录均保留。
