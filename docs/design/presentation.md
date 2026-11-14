# 呈现后端（P2-M）

## 集成接口

`PlayerWindow(logicalWidth, logicalHeight, width, height, hidden)` 创建 Raylib 窗口。
`PresentationRenderer` 接受 `PresentationList`，列表顺序为后→前；VM 的优先级、父子关系、
坐标累计、继承裁剪由之后的适配器展开，不依赖 Core/Host 接口。

- `SolidItem`：色块；`SpriteItem`：`RgbaImage`、源矩形、目标矩形；`TextItem`：排版结果、位置、逐字进度。
- 每项有逻辑 `Clip`、`Alpha`（0–511）、`Brightness`（乘法亮度）。
  Clip 为显式空矩形时裁掉全部；适配原版“clip 宽或高为 0 表示不裁剪”时应传 null。
- `SetScene` 更新当前目标场景；`TransitionTo(list, effect/settings, duration, now)` 冻结当前合成结果为前景。
- `Render(now)` 用宿主传入时间，确定性计算转场并显示；`drawToWindow=false` 仅绘制离屏目标。
- `Capture()` 返回自上而下直通 RGBA；`SavePng(path)` 输出 PNG。用于后续 IScreenCapture 适配。

三个输出大小的离屏目标：两张转场输入 + 一张最终合成/截图目标。
所有绘制在最终输出像素下进行，黑边只由 `Viewport.Fit` 管理；图像/文字都映射同一逻辑坐标。
resize 调用 `Resize`，重新创建目标并取消当前转场；同时必须按新 scale 重新排版文本。

## Alpha、纹理和转场

`RgbaImage` 为直通 alpha。TextureCache 以图像对象身份缓存 GL 纹理，使用双线性过滤。
图像应保持不可变；若修改 Pixels，调用 `Invalidate(image)` 重新上传。缓存与字体 atlas
只能在 GL 所在线程创建/释放，并在关闭窗口前 Dispose。

场景目标始终不透明，初始化为 alpha=255；RGB 为 SRC_ALPHA / ONE_MINUS_SRC_ALPHA，
alpha 为 ONE / ONE_MINUS_SRC_ALPHA。加算 RGB 为 SRC_ALPHA / ONE，alpha 为 ZERO / ONE。
这样半透明叠加不会把离屏 alpha 降到约 0.75，也不会在后续合成再次变暗。
这里没有把不透明场景约定推广到任意透明中间层。

手册 `graphic.html` 明确 PR_ALPHA：0–254 半透明、255 不透明、256–511 加算。
当前加算强度用 `(alpha-256)/255`，范围分类有手册依据，具体整数映射/舍入仍需原版画面对照。
亮度 shader 只乘 RGB，不乘 alpha。整项 alpha 与原图片/字形 alpha 相乘。

同页定义：WHITE 为表→白→裏，BLACK 为表→黑→裏，FLASH 为白→裏，FADE 为裏淡入。
当前 NONE 直接切换，FADE 线性交叉淡入，WHITE/BLACK 两半时长，FLASH 白色覆盖渐退。
P4-FX 已加入编号0–38的几何/遮罩效果、FADE起始XY、Reverse和DifferenceOnly；详细公式策略与边界见 [`effects.md`](effects.md)。
Flip和Cinema共用光栅入口，列表clip与黑边在转场期间保持正确。
中断转场时新的前景是上一帧最终合成结果，避免跳回先前场景。

P4-FX统一原生亮度0…255到乘数0…1，255中性。文字的稳定布局、逐字opacity和行内图片先参与组件亮度，再进入转场面。
透明Cinema层保留预乘RGB，合成时亮度只乘RGB、组件opacity同时乘RGB/alpha，不产生二次暗化。

## 输入与音频

`ReadInput` 返回逻辑鼠标、是否在内容区、鼠标键、滚轮、按下/释放/保持键列表、完整提交文本、
组字与组字光标。鼠标先从窗口坐标换算 framebuffer 像素，再经黑边变换；黑边坐标不强行夹紧。

Windows 桥接移植 Phase 0 WndProc/IMM：WM_CHAR、WM_UNICHAR 保留全量提交，跨帧代理对不截断；
WM_IME_COMPOSITION 的 GCS_RESULTSTR 只提交一次，不再转发为重复 WM_CHAR；组字单独保留。
`SetTextCaret` 用实际 framebuffer/client 比例处理 DPI、缩放和黑边，设置 CFS_RECT/CFS_EXCLUDE。
Dispose 恢复原 WndProc 后关闭窗口。真实微软拼音候选条仅移动 caret 后延迟刷新仍沿用 Q4 已知边界，
本轮只做自有 HWND 的消息注入验证，没有全局 SendInput 或桌面控制。

`RaylibAudioOutput(mixer)` 持有进程唯一设备/AudioStream，48 kHz float32 stereo（或 mixer 明确指定的 rate）。
静态 Cdecl UnmanagedCallersOnly 回调把 frames×2 的 Span 交给 mixer；异常转换为静音并计数，
不越过原生 ABI。Dispose 停流、卸载、关闭设备后释放 mixer 引用。不要同时创建第二个输出。
Player 是唯一启用 unsafe 的产品项目，限原生图像/音频边界；Media 保持安全托管代码。

## 演示与截图

```powershell
dotnet run --project src/LiveMaker.Player -- --demo --hidden --frames 90 `
  --image '<sample1.gal>' --image '<sample2.gal>' --audio '<bgm.ogg>' `
  --font 'MS Gothic' --effect Fade --screenshot tmp/demo-ogg.png
dotnet run --project src/LiveMaker.Player -- --demo --hidden --frames 90 `
  --audio '<bgm.mid>' --soundfont '<GeneralUser-GS-1.471.sf2>' `
  --font '微软雅黑' --effect White --screenshot tmp/demo-midi.png
```

无参数输出帮助；演示默认 180 帧（最多 36000），自动关闭窗口/设备；Escape 可提前退出。
可重复指定 image/audio（多个音频混音）；只需画面时 `--no-audio`。
逻辑大小、窗口大小、字体、转场和截图路径均可配置。截图会再解码比对 RGBA。
音色库也可读 `LM_SOUNDFONT`；缺少音色库的 MIDI 为按时推进的静音。
这是媒体演示入口，游戏 VM 的标题/对话接入由后续集成任务完成。

## 测试

新增独立 `tests/LiveMaker.Player.Tests` 并加入 slnx；Core/Media 测试不引用 Raylib。
默认只运行鼠标/黑边映射，GPU 测试动态跳过。

```powershell
$env:LM_GPU_TESTS='1'
dotnet test --project tests/LiveMaker.Player.Tests/LiveMaker.Player.Tests.csproj
```

一个串行隐藏窗口会断言黑边、亮度、半透明、加算、源矩形、clip、上下方向、PNG往返、
五种转场的中点/终点、中日文非空及 alpha、34 scalars 长提交、跨帧代理对、真实音频回调消耗位置。
输出 `hidden-presentation.png` 和 `hidden-text.png` 在测试 bin 目录，不入库。
需要桌面会话、OpenGL 和音频设备；测试结束释放所有窗口和原生资源。

### 本轮验收（2026-11-14）

- `dotnet build`：0 警告、0 错误。
- 设置三个资源变量、`LM_GPU_TESTS=1` 和 `LM_SOUNDFONT` 后 `dotnet test --no-build`：
  **180/180 通过，0 跳过**（27.1 秒）。包括原有归档、LSB 往返及全量 GAL 回归。
- 移除上述变量再执行：**159 通过、21 动态跳过、0 失败**。
- 两次实际 `dotnet run ... --demo --hidden --frames 90`：两个样例 GAL + OGG + MS Gothic + FADE，
  以及样例 DS-ba04 MIDI + GeneralUser GS + 微软雅黑 + WHITE；均退出 0，截图 PNG 往返一致。
  工作副本的 `tmp/demo-ogg.png`、`tmp/demo-midi.png` 为验收产物，不进入 git。
- GPU 自检实际收到音频回调、播放位置前进、callback failure 为 0；完成后无残留 Player/测试进程。
