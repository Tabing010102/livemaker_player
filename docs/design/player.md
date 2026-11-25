# Player：VM 与窗口之间的适配

`GameApplication` 管 VFS、设置、翻译与媒体宿主的生命周期；`VmProjectLoader` 优先读 LPB，无则 LPR，取启动页与逻辑分辨率。`--width/--height` 只改窗口，Viewport 保比例和黑边。游戏目录只读；存档位置和回调见[存档设计](save.md)。普通交互默认不限时，自动化默认60000ms、场景的时限优先；关闭/到期释放宿主。Windows 无参数显示启动器，交互 VM fault 退出前显示原因（D-P6-PATHS-01、D-P6-RJ035854）。

## 本地化覆盖层（P5-L10N）

`VfsScriptSource.Transform` 在原脚本加载时应用活动包锚点，已有物理脚本不二次替换；名字表在 DB 前生成，物理覆盖优先。`--translations` 指包根，`--lang` 选语言，脚本字体/译包推荐可显式覆盖。见[译包与热切换](localization.md)、[按游戏语言记住字体/字号](../debug-console.md#游戏窗口快捷键)。

- `LocalizationOverlay.ApplyInput` 先于 SceneInput。F6 开关菜单，F7 语言，F8 选字体（Shift+F8 循环），F9 重载，F10 叠边界/组件名/溢出。菜单开时 Suspend 取消左右捕获、键盘 repeat/边沿和未提交组字，不派 release/确认/MAPOUT；保游戏焦点、选择与活动项。清 Win32 文本目标，关闭恢复游戏 caret/IME；菜单期间按住的键须松开才交回。平时 Esc 归游戏。
- 自动化 `--l10n-actions` 读按播放时钟的 JSON 数组，例如 `[{"timeMs":22000,"action":"language","value":"zh-Hans"}]`。timeMs 非负；language 空/original 恢复原文，font 空恢复默认，menu/layout 用 on/off 或空切换，reload 重载。可与 FrameDriver/隐藏虚拟运行/定时截图合用，不混桌面输入。浮层开时暂停自动点击、演出时间继续；切包不推进剧情/重发文本事件。v1 场景显式 F6 保留原四行布局。

## 场景到呈现

`ScenePresenter.Build` 对当前表/裏按优先级、同父 CP932 名称序递归，叠父原点/位置/缩放/offset。整数 zoom=256、浮点1，POSZOOMED 决定是否缩放位置。普通祖先几何限绘制与命中、显式正尺寸 clip 只再限绘制，父 alpha/亮度不乘子。嵌套 zoom/旋转的全部 getter 未逐项验证。GAL 取选定帧的 Composite，通用 JPEG/PNG/BMP 用同 RGBA；缓存按[来源、批次与修订](../formats/archive.md#gamefilesystem)失效。Menu 九宫格、LPM 状态图见[控件](controls.md#prevmenu-images)；BGFile 已读，原生消费者未证。

普通 Flip 冻结已显示的合成帧；读档回调在交换对象前可取刚准备的旧面。两者都过渡到每帧刷新的目标；0–38 号 Flip/Cinema 共用光栅、FADE 位移/Reverse/Source/DifferenceOnly，未知号诊断。`BRIGHTNESS/255` 只乘 RGB，含文字/行内图/Cinema/控件状态；Motion 已拥有亮度时不再乘宿主。[呈现接口与混合](presentation.md)、[效果与近似](effects.md)。

## 文字、输入、音频与截图

- VM 的 PreparedGlyphs/LayoutGlyphs 是已过滤、已求值整段；独立 LayoutRevision 与 reveal 进度。字体/颜色/边影继承、Ruby、链接、图片、DIV、缩进沿[文字布局](text-rendering.md)，历史字符不混正文；同一 VmTextMeasurer 服务绘制与 PR_CARETX/Y/HEIGHT。SceneInput 按绘制表逆序命中，使用原始项号，独立左右捕获；`PR_IGNOREMOUSE` 0–4 是枚举。
- Sound 以 ms 接混音器，设备按实际消费帧推进，无设备/虚拟时钟离线消费；PCM/Movie 以 dB 转增益，MIDI 独立。见[音频](audio.md)、[预算](performance.md)。`RendererScreenCapture` 单独重绘指定逻辑表/裏，不改活动 Flip，去黑边、按目标尺寸最近邻采样，交 SaveScreen 写 GAL/VFS。
- 捕获选项可在首个可交互菜单完成转场时取 title.png，页完成时取不可变列表、Update 后回读 page-NNN.png，避免同帧清屏；`--screenshot-ms` 定时拍后退出。`TextPixels` 是有/无文字层的 RGB 差，不用布局非空代替实际可见。GPU 测试以 `LM_GPU_TESTS=1` 门控、串行占窗口；[场景](release.md)按实际命中验证输入，[F3/F4](../debug-console.md)用于交互诊断。
