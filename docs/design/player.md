# Player 集成（P2-INT）

## 启动与资源

```powershell
dotnet run --project src/LiveMaker.Player -- '<Game.exe 或目录>' `
  --soundfont '<GeneralUser-GS-1.471.sf2>' --encoding cp932
```

`GameApplication` 经 `VmProjectLoader` 从 LPB（没有时 LPR）读取启动脚本和逻辑分辨率（样例为 800×600）。
`--width/--height` 只改变窗口大小，输出保持比例并补黑边。`--lang` 挂载
`translations/<lang>/files`，`--translations <根目录>` 可将整个译文根放到游戏目录外。
通过 `VfsScriptSource.Transform` 在脚本首次加载时应用
`TranslationPackage` 的锚点替换，并采用 manifest 的字体名字链；`--font` 可显式覆盖字体。
目录只读，Player 不向游戏目录写存档。名字图片与名字表通过 files 覆盖；`RuntimeTranslation`
在 DB 加载前自动生成经过锚点验证的名字表，物理覆盖文件优先。

普通交互默认不限时；自动化默认 60000ms，场景内时限优先。关闭/达到显式时限会释放宿主资源；Escape 归游戏或当前浮层。Windows 无参数启动显示启动器（最近玩过的游戏、打开游戏，见 D-P6-PATHS-01），VM 真故障的提示与自动化差别见 D-P6-RJ035854。

## 本地化覆盖层（P5-L10N）

实现位于 `Player/Overlay/`，独立于游戏小说系统界面。

| 按键 | 功能 |
| --- | --- |
| F6 | 打开/关闭本地化菜单 |
| F7 | 在原文与根目录中可发现的译文包之间循环 |
| F8 | 打开可点击/键盘选择的字体列表，Shift+F8 循环，Esc 取消 |
| F9 | 立即重载译文、manifest、名字表与覆盖图片 |
| F10 | 开关组件边界、组件名、文本框及红色溢出提示 |

菜单支持 ↑↓ 选行、←→/Enter 修改、鼠标点击。中文语言包使用中文菜单，原文/其它语言使用英文菜单。
字体选择按语言记忆到当前进程结束；原文默认脚本字体，译文默认 manifest 字体。文件变化每 1000 播放毫秒自动检测。
当前页会重新排版，同一 TextIns 的后续页和后续脚本使用新译文，已提交的历史文本维持冻结状态。
更多目录、名字牌和运行时规则见 [`localization.md`](localization.md)。

### 与 P4-UI、窗口外壳的接点

- 本地化 CLI 的识别、解析和帮助文字集中在 `Overlay/LocalizationPlayerOptions.cs`；
  `TryParse` 管理 `--lang`、`--translations`、`--font`、`--l10n-actions`，方便窗口外壳统一整理参数。
  `GameOptions` 顶部集中保存对应四项。没有另开窗口或替换 HWND。
- `LocalizationOverlay.ApplyInput` 在 `SceneInput.Apply` 之前处理 F6–F10。打开菜单时调用
  `SceneInput.Suspend`：取消左右键捕获、清除键盘 repeat 与输入边沿、清空未提交组字，不派发游戏释放/确认通知，
  保留游戏焦点、编辑选择区和菜单活动项；清除悬停外观也不会产生 ONMAPOUT。关闭后恢复原输入路径，菜单期间按住的键需先释放再交回游戏。
- 游戏 Tab、方向键、Enter/Space、Ctrl 编辑快捷键与 Escape 沿用 P4-UI；它们只在菜单打开期间由覆盖层消费。
  关闭菜单后 Escape 不退出 Player。覆盖层打开时 Win32 文本输入目标置空，关闭后重新设置游戏 Edit 的 caret/IME。
- `GameOptions.FrameDriver` 启用时，覆盖层也不混入桌面输入；定时的本地化操作仍可与脚本驱动共用。
  F7/F8/F9 操作不会重放文本事件或推进剧情。调试边界在最终 PresentationList 上追加，截图也能记录。

### 可复现的定时操作

`--l10n-actions actions.json` 读取如下数组，按播放时钟执行；无需桌面自动化：

```json
[
  { "timeMs": 22000, "action": "menu", "value": "on" },
  { "timeMs": 22500, "action": "language", "value": "zh-Hans" },
  { "timeMs": 23000, "action": "font", "value": "SimSun" },
  { "timeMs": 23200, "action": "reload" },
  { "timeMs": 23500, "action": "layout", "value": "on" }
]
```

`language` 的空值或 `original` 回到原文，`font` 空值恢复该语言默认；`menu/layout` 用 on/off，空值切换开关。
允许的 action 为 language/font/reload/layout/menu，时间必须非负。`--hidden --virtual-time --exit-ms N`
与 `--capture-times` 可组合；菜单打开时暂停宿主自动点击，VM 本身的演出时间继续运行。

## 场景到呈现

- `ScenePresenter.Build` 按 `SceneGraph.Children` 的优先级和CP932名称字节序递归展开表/裏画面，
  累计父坐标，处理可见性、源图、源帧、alpha、亮度、中心偏移和裁剪。

- 普通父几何逐层相交；正宽高显式 clip 只再裁绘制。空几何≠未设 clip。父 alpha/亮度不乘子对象。

- `PR_ZOOMX/Y=256`、`PR_FLOATZOOMX/Y=1` 为等倍，VM 同步两套属性；`PR_POSZOOMED`
  决定是否同时缩放组件位置。图像按当前 zoom 和 offset 绘制。旋转、复杂变形及嵌套 zoom
  下的全部属性 getter 一致性尚需后续完善。
- `GameMediaCache` 经 VFS 解码 GAL/JPEG/PNG/BMP。GAL 使用指定帧的 Composite，包含格式层
  已完成的图层可见性、透明色与透明度。`Core.Imaging.MediaReader` 实际是内部二进制游标，
  集成直接复用公开的 `GalDecoder/StandardImageCodec`。mem/save 图像按内容摘要失效缓存。
- 菜单绘制九宫格背景和文字项；LPM 按相对路径取普通、悬停、选中（Down）和禁用图。Player 不把 BGFile 作为必需背景，原生是否消费未闭环；见 [LPM](../formats/lpm.md)。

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

`SceneInput` 用同一 painter 顺序的命中区域分发鼠标进入/移出、移动、左右键、滚轮与链接。

鼠标按列表逆序命中，用原始项索引；逻辑坐标、IME/输入所有权、按键 repeat、捕获与 mask 在[控件设计](controls.md)。`PR_IGNOREMOUSE` 0–4 不是布尔。

## 音频与截图

Sound 属性以毫秒接混音器。PCM/Movie 的 PR_VOLUME 按百分之一 dB 转增益，MIDI 独立，详见 [COMP-STEP4C](../compatibility.md#comp-step4c)。设备回调以实际消费帧推进，虚拟时间/无设备离线消费；音色库自动发现、系统 DLS 与动态 PCM 窗口见[音频设计](audio.md)，预算见[性能设计](performance.md)。

`RendererScreenCapture` 对指定表/裏场景单独绘制并回读，不修改正在进行的 Flip；去除黑边后
按目标尺寸采样，供 SaveScreen 的 GAL 编码与 VFS 写入使用。缩略图目前为最近邻缩放。

## 自动化与调试

- 第一可交互菜单完成转场时保存 title.png；页完成通知时保存 page-NNN.png；
  `--screenshot-ms N` 可按虚拟/实际播放时钟截图并退出。
- 页完成时保存不可变 PresentationList，再在 Update 后回读，避免同帧 ONPLAYEND 清屏
  令证据丢字。样例第一项是开场旁白；page-002 是首句对话，page-003 是点击后的回答。
- 输出包含所选菜单、时间、正文长度对应的元素数和 TextPixels。TextPixels 是完整画面与
  去掉文字层画面的 RGB 像素差，能够检测“布局非空但文字透明/被覆盖”的失败。
- `LM_GPU_TESTS=1` 的样例测试要求 `LM_SAMPLE_GAME`；验证选“スタート”、三页完成、
  第一对话内容、后页变化、非空文字像素、PNG 尺寸/alpha。另测父子裁剪、独立 alpha、
  裏画面回读、去黑边与 zoom 属性。Player 测试串行占用唯一窗口。

`--scenario` 见[场景格式](release.md)；F3 控制台、F4 性能标题、帧率/速度与截图见[用户参考](../debug-console.md)。

[原始证据与阶段记录](../archive/docs/design/player.md)。
