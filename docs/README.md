# 开发文档索引

从任务对应的一行开始读即可。查“原版究竟怎样”用[兼容性语义](compatibility.md)的 COMP 编号；查“本项目为何这样做”用[工程决策](decisions.md)的 D/Q 编号。两者区分已确认的原版行为、Player 的取舍与仍待实测的边界。

| 任务 | 首选文档 |
|---|---|
| 启动、配置、打包或使用播放器 | [仓库 README](../README.md)、[随包中文说明](../build/dist/readme.zh-CN.txt)；快捷键、日志、F3 命令与变量修改、F4 指标查[调试控制台](debug-console.md)。 |
| 外部 Agent 控制、CLI 或 MCP | [Agent Skill](agent-skill/SKILL.md)、[调试控制台](debug-console.md#外部-agent-控制接口)。 |
| 解析或回写资源 | [formats/](formats/) 按下面扩展名查磁盘布局、版本、编码和无损边界。 |
| 改运行时或宿主 | [design/](design/) 按下面子系统查 API、算法、适用范围和验证方法。 |
| 找原生函数/检查玩家路线 | [二进制地标地图](research/ida-landmarks.md)；[合法路线与准备缓存](design/release.md#route-preparation)、[结局与章节检查点](design/release.md#route-checkpoints)、[神殿/世界地图的状态图与命中](design/controls.md#prevmenu-images)。 |
| 复核ドリル三作的启动、标题和开场 | [VF 大分卷](compatibility.md#comp-drill-vf)、[消息框条件](compatibility.md#comp-drill-text)、[各版可操作标题及实验](verification/README.md#drill-probes)。 |
| 构建用户验证包、查实验 ID、判读用户结果 | [验证指南](verification/README.md)是入口；[guide](verification/guide.md)讲步骤 JSON、录音、进度与反馈 ZIP；[native-smoke](verification/native-smoke.md)讲原版独立冒烟与判停；[结果模板](verification/results-template.json)由运行器读取。 |
| 追溯已完成调查或旧验收 | **日常开发不读归档**。复查时用[早期归档索引](archive/README.md)、[007efcb 的路线、ドリル、菜单、字体原稿](archive/007efcb/research/)或[影片与帧率的历史测量](archive/007efcb/measurement-excerpts.md)。历史路径/链接按当时工作树解释，临时采集不保证留存；新结论写在现行文档。 |

## 格式（formats）

| 查什么 | 文档 |
|---|---|
| 包和资源查找 | [archive](formats/archive.md)：VF/TScramble、分卷、CRC 与覆盖顺序；[encoding](formats/encoding.md)：CP932、BOM、传统字节函数和 Unicode 残片。 |
| 脚本与表达式 | [lsb](formats/lsb.md)：编译指令、掩码及返回类型；[expression-text](formats/expression-text.md)：源表达式词法与转义；[lsb-extended](formats/lsb-extended.md)：LMU8 文件级扩展。 |
| 富文本与翻译 | [tpword](formats/tpword.md)：字形、END/事件参数；[page-segments](formats/page-segments.md)：正文页段身份与说话人。 |
| 源工程 | [lsc](formats/lsc.md)：XML/B101–104 编译及规范属性行；[lns](formats/lns.md)：TextIns 标签、宏与二进制编辑器文件的区别；[lpr](formats/lpr.md)：工程 INI、常量和宏。 |
| 启动、存档 | [lpb](formats/lpb.md)：项目设置、离焦与目录盘号；[savedat](formats/savedat.md)：VF 内 slot/Status、组件树、历史/DB 与版本上下文。 |
| 图像、菜单、字体 | [gal](formats/gal.md)：Gale/GaleX 图层和压缩；[lpm](formats/lpm.md)：预览菜单 XML/二进制字段；[lft](formats/lft.md)：字体注册与位图记录（缺真实样本）。 |
| 动画与语料 | [lcm](formats/lcm.md)：Cinema 容器和八类轨道；[lmt](formats/lmt.md)：Motion 的共用结构与动作宿主；[survey](formats/survey.md)：静态普查工具、样例基数与计数口径。 |

## 设计（design）

| 查什么 | 文档 |
|---|---|
| 脚本运行 | [vm](design/vm.md)：IR、作用域、调度、无头宿主与 trace；[functions](design/functions.md)：171 个函数、值栈、DB 与外部交互。 |
| 文字与翻译 | [text](design/text.md)：分页、历史、已读与 GlyphState；[text-rendering](design/text-rendering.md)：字体链、Ruby、行布局和字形呈现；[localization](design/localization.md)：VNTT/锚点、热切换、名字牌与资源覆盖。 |
| 复核字体/字号与空行 | [字格、GDI 与原版图的判据](design/text-rendering.md#font-metrics)、[字体和双屏对照](verification/README.md#text-metrics-probe)。 |
| 控件、图片字体 | [controls](design/controls.md)：分组/选中/原始索引、命中/捕获、输入与属性速查；[captions](design/captions.md)：Caption 自然尺寸、CGCaption 图集及模板图片诊断。 |
| 场景和画面 | [player](design/player.md)：VFS/宿主接线、覆盖层和截图；[presentation](design/presentation.md)：显示列表、离屏面与 alpha；[cinema](design/cinema.md)：时间轴、插值公式与动作属性所有权。 |
| 动效 | [effects](design/effects.md)：PropMotion、39 种 Flip、亮度与缺图；[particles](design/particles.md)：粒子、火焰、残像以及 MapImg/Memo/Wave。 |
| 声音和影片 | [audio](design/audio.md)：PCM 时钟、渐进缓冲、MIDI/DLS 与循环；[video](design/video.md)：FFmpeg DLL 发现、内存解码、音视频同步及原版 Movie 差异。 |
| 保存与发行 | [save](design/save.md)：两种状态的保存顺序、恢复和互通矩阵；[release](design/release.md)：发布、窗口、选项注册及 JSON 场景；[performance](design/performance.md)：缓存预算、性能指标和复现实验。 |
| 保存/恢复会话快照 | [snapshot](design/snapshot.md)：帧边界、正常存档分区、`.lmsnap` 格式与身份、原窗口恢复、跨进程逐帧对照及研究实证。 |

[IDA 地图](research/ida-landmarks.md)列明二进制身份；确认目标后才按需打开 [VM/格式](research/ida/vm.md)、[文字](research/ida/text.md)、[场景](research/ida/scene.md)、[媒体](research/ida/media.md) 或[存档](research/ida/save.md)地址表。
