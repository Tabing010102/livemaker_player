# Player 集成（P2-INT）

## 启动与资源

```powershell
dotnet run --project src/LiveMaker.Player -- '<Game.exe 或目录>' `
  --soundfont '<GeneralUser-GS-1.471.sf2>' --encoding cp932
```

`GameApplication` 从 `live.lpb` 读取启动脚本和逻辑分辨率（样例为 800×600）。
`--width/--height` 只改变窗口大小，输出保持比例并补黑边。`--lang` 挂载
`translations/<lang>/files`，通过 `VfsScriptSource.Transform` 在脚本首次加载时应用
`TranslationPackage` 的锚点替换，并采用 manifest 的字体名字链；`--font` 可显式覆盖字体。
目录只读，Player 不向游戏目录写存档。名字图片与名字表可以通过 files 覆盖；本入口尚未自动
调用 `CreateNameTableOverride` 合成名字表。

默认 60 秒自动退出；`--exit-ms 0` 可用于持续交互。Escape、关闭窗口、`--frames`、
`--exit-ms` 均会释放窗口、纹理、字体和音频设备。`--demo` 保留媒体演示入口。

## 场景到呈现

- `ScenePresenter.Build` 按 `SceneGraph.Children` 的优先级和创建顺序递归展开表/裏画面，
  累计父坐标，处理可见性、源图、源帧、alpha、亮度、中心偏移和裁剪。
- 父裁剪作用于子对象；宽或高为零表示不额外裁剪。父 alpha/亮度不乘到子对象上：
  模板用 alpha=1 的矩形承载完整亮度的开场文字。此处曾造成首轮截图几乎全黑，已修正。
- `PR_ZOOMX/Y=256`、`PR_FLOATZOOMX/Y=1` 为等倍，VM 同步两套属性；`PR_POSZOOMED`
  决定是否同时缩放组件位置。图像按当前 zoom 和 offset 绘制。旋转、复杂变形及嵌套 zoom
  下的全部属性 getter 一致性尚需后续完善。
- `GameMediaCache` 经 VFS 解码 GAL/JPEG/PNG/BMP。GAL 使用指定帧的 Composite，包含格式层
  已完成的图层可见性、透明色与透明度。`Core.Imaging.MediaReader` 实际是内部二进制游标，
  集成直接复用公开的 `GalDecoder/StandardImageCodec`。mem/save 图像按内容摘要失效缓存。
- 菜单绘制九宫格背景和文字项；LPM 使用相对 LPM 路径的按钮图像及悬停/按下/禁用图像。
  LPM 的 BGFile 是编辑器预览参考，不作为运行时背景。菜单文字和几何共享命中区域。
- `FlipState` 的新实例触发 `TransitionTo`，旧合成图在切换前一帧已保存。
  编号保持原生0–38，其中WHITE/BLACK/FLASH是12/13/14；未知编号报告缺口。
  转场中仍每帧刷新目标场景；P4-FX接通全部0–38编号、FADE位移、Reverse/Source/DifferenceOnly，详见 [`effects.md`](effects.md)。
- PR_BRIGHTNESS按本目标运行时使用0…255、255中性，呈现层Brightness=原值/255，仅乘RGB；
  文字、行内图、Cinema及控件状态动画共用此换算；Motion拥有亮度时不再乘宿主值。
  范围/中性值已有IDA证据，中间像素舍入仍待原版对照。

## 文字与输入

`TextPlayback.PreparedGlyphs/LayoutGlyphs` 暴露已通过条件、已求值的完整页段；变量值只在 VM 求值一次，
历史字符不进入正文。LayoutRevision 与揭示进度分开，`VmTextMeasurer` 缓存完整页段裁取后的排版，
同时服务绘制与 PR_CARETX/Y/HEIGHT，避免脚本的消息光标与可见文字使用不同度量。

转换保留字体、字号、样式、颜色、描边、阴影、Ruby、行内图片、链接、换行、DIV、缩进。
Decorator 的解释依据 COMP-INT-02；格式模型继续保留 Unknown 字段，未更改序列化协议。
字号 0、颜色/边宽/阴影的 -1 继承组件。字体默认用系统名称查找，TTC、缺字与缩放由 Media
字体链处理；字形直接在输出分辨率绘制。P4-TEXT 已实现稳定 Ruby、自动分页、逐字透明度、
命名像素历史与只展示模式，细节和原生存档边界见 [`text.md`](text.md)。

`SceneInput` 用同一 painter 顺序的命中区域分发鼠标进入/移出、移动、左右键、滚轮与链接，
普通菜单/预览菜单把命中的原始索引换成 VM 的可用项序号。`PR_IGNOREMOUSE` 是 0…4 枚举，
不是 bool。Enter/Space 确认当前菜单或消息；Raylib 键码转换成 VM 使用的 Windows 虚拟键码。
自动输入也走这些命中区域。Win32 输入桥继续接收完整 Unicode/IME，但本轮未扩展编辑框
的编辑、选择区、组字绘制。像素 alpha 命中、完整按钮组状态、键盘方向键导航待后续补齐。

## 音频与截图

`MixerAudioHost` 以毫秒实现 IAudioHost，查询 `TimeSpan.TotalMilliseconds`；PR_VOLUME / BALANCE
仍在 VM 边界换成 0…1 / -1…1。支持暂停、seek、重复位置、淡入、MovieStop 淡出和具名声音。
SoundFont 从 `--soundfont` 或 `LM_SOUNDFONT` 读取，缺失时 MIDI 保留静音时间线。

交互运行由 `RaylibAudioOutput` 的实际 PCM 消耗推进音频；`--virtual-time` 和 `--no-audio`
在 VM Update 时离线消耗同一个 mixer，以虚拟毫秒确定性推进。快速截图不混用声卡时钟。
音频缓存最多八个 clip；图像缓存目前为会话级，长流程的 CPU/GPU 预算与淘汰仍需完善。

`RendererScreenCapture` 对指定表/裏场景单独绘制并回读，不修改正在进行的 Flip；去除黑边后
按目标尺寸采样，供 SaveScreen 的 GAL 编码与 VFS 写入使用。缩略图目前为最近邻缩放。

## 自动化验收

```powershell
dotnet run --no-build --project src/LiveMaker.Player -- `
  '../../exapmle/G-RJ124341-Ver1.07/Game.exe' --hidden --virtual-time --auto-click `
  --capture-dir tmp/acceptance --exit-after-pages 3 --exit-ms 35000 `
  --soundfont '../../tmp/soundfonts/GeneralUser-GS-1.471.sf2'
```

- 第一可交互菜单完成转场时保存 title.png；页完成通知时保存 page-NNN.png；
  `--screenshot-ms N` 可按虚拟/实际播放时钟截图并退出。
- 页完成时保存不可变 PresentationList，再在 Update 后回读，避免同帧 ONPLAYEND 清屏
  令证据丢字。样例第一项是开场旁白；page-002 是首句对话，page-003 是点击后的回答。
- 输出包含所选菜单、时间、正文长度对应的元素数和 TextPixels。TextPixels 是完整画面与
  去掉文字层画面的 RGB 像素差，能够检测“布局非空但文字透明/被覆盖”的失败。
- `LM_GPU_TESTS=1` 的样例测试要求 `LM_SAMPLE_GAME`；验证选“スタート”、三页完成、
  第一对话内容、后页变化、非空文字像素、PNG 尺寸/alpha。另测父子裁剪、独立 alpha、
  裏画面回读、去黑边与 zoom 属性。Player 测试串行占用唯一窗口。

此处Phase 2验收目标是标题→首句对话→翻页。后续フィーナ表情消失已由P4-FX追至同名ImgNew删除旧对象，
按原生保留`_2`对象后恢复，详见[`effects.md`](effects.md)；三个其它层的缺图诊断仍保留。
Cinema/Motion 的后续 VM/Player 集成、真实事件截图及边界见 [`cinema.md`](cinema.md) §6。

### 本轮结果（2026-11-14）

| 检查 | 结果 |
| --- | --- |
| `dotnet build` | 0 警告、0 错误 |
| 三个资源变量 + `LM_GPU_TESTS=1` + 指定 `LM_SOUNDFONT`，`dotnet test --no-build` | 250/250 通过，0 跳过（38 秒） |
| 全部五个环境变量清除，`dotnet test --no-build` | 222 通过、28 跳过、0 失败 |
| 上述隐藏自动化命令 | 退出 0；23,968 虚拟毫秒、31,387 指令，选中スタート |
| 可见窗口 `--exit-ms 3000 --frames 240 --soundfont ...` | 退出 0；VM 2,991 ms，设备/窗口正常关闭 |
| `git diff --check` | 通过 |

证据目录：`D:\OpenSourceProjects\livemaker_player\wt\p2-int\tmp\acceptance\`。
`title.png` 为标题，`page-001.png` 为旁白（含 Ruby），`page-002.png` 为首句对话，
`page-003.png` 为点击后的回答。独立 CLI 记录的文字差分像素分别为
1824 / 14166 / 2164 / 1519；最终 GPU 测试再次生成并核实这些图，复制到上述目录。
`run.log`、`visible.log` 保存 CLI 输出，不入库。本工作副本的 Player/测试进程均已退出。
