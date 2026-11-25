# 调试控制台和变量修改器（Windows Player）

交互游戏中按 **F3** 打开/隐藏控制台；在工具输入框也有效，F3 不传给游戏。点 × 或在工具中按 Alt+F4 只隐藏窗口，保留历史、查找、位置及过滤。也可随游戏启动：

```powershell
.\LiveMaker.Player.exe 'D:\Games\MyGame\Game.exe' --debug-console --log-level debug --timeout-ms 0
```

`LM_DEBUG_CONSOLE=1` 是会话默认；不限时为 `--timeout-ms 0`。失焦暂停时仍可发命令；要让剧情同时推进用 `--inactive continue`。工具默认按系统界面语言选中文（`zh*`）或英文；`--console-lang zh|en` / `lang zh|en` 改界面、帮助和后续回复，**`language` / `--lang` 才改游戏译文**。命令名不翻译，忽略大小写。

## F3：调试控制台

文件菜单打开游戏（Ctrl+O）、最近游戏、截图/另存、打开截图/存档/日志目录或确认退出。游戏菜单控制窗口、帧率、时钟和缓存；本地化菜单选语言/来源/字体/字号；日志菜单设过滤及输出级别；工具 → 变量修改器（Ctrl+E / `vars`）。游戏操作回显 `> 等价命令` 和回复，复制/查找等窗口操作不发给游戏。底部每约 500ms 更新脚本位置、实际 FPS/速度、语言/字体与显示行数；菜单用最近快照，无宿主的操作禁用。

## 游戏窗口快捷键

| 按键 | 操作和等价命令 |
|---|---|
| F3 / F4 | `console`；`perf next` 轮换性能页（`perf off\|1\|2\|3` 可指定）。 |
| F6 / F7 | `overlay [on\|off]` 本地化面板；`language next` 换游戏语言。面板 ↑↓ 选行、←→ 改值，Enter/点击执行，Esc 关闭。 |
| F8 / Shift+F8 | `font pick` 选择字体和字号 / `font next` 循环。 |
| F9 / F10 | `reload` 重载译文并重排当前页；`layout [on\|off]` 显示边界与溢出。 |
| F11 / Alt+Enter | `full [on\|off]` 无边框全屏/窗口。 |
| Ctrl+主键盘 = / − | `scale +` / `scale -` 或 `scale 0.5\|0.75\|1\|1.5\|2`；按档调整并退出全屏。 |
| F12 | `shot [文件.png]` 保存最近呈现帧，默认本游戏存档的 `screenshots/shot-yyyyMMdd-HHmmss-fff-N.png`；菜单可另存，显式绝对/相对路径可覆盖。 |
| Alt+F4 | 游戏窗口正常退出（`quit`）。 |

**换译文。** `language list|next|prev|original|ID` 查询/选包；`language add PATH`、F6 或拖放添加含 `manifest.json` 的包、多包目录或其 `translations` 上一级。首个新包成为当前语言，重复添加则切换，同名目录 ID 加 `#2` 等后缀。`language sources` 列来源/状态；`language remove [ID]` 取消整个外部来源注册，不删除文件，内置来源不能移除。离线来源标「找不到」。`player-settings.json` 记来源与最后主动选择；不可用回原文并记原因，`--translations DIR` / `--lang ID` 为本次覆盖。外部包同样支持名字表、字体、热重载（[译包协议](design/localization.md)）。

**换游戏。** 无参数启动器显示最近 20 款；双击/Enter 开始、Ctrl+O 打开、Delete 只删记录、Esc 退出。游玩中选最近 10 项、打开或拖 `.exe/.ext/.dat` 或游戏目录，先试读再确认切换，失败保留当前游戏。`open "D:\Games\Foo\Game.exe"` 直接切换不确认。失败提示原因、路径和日志；正常退出不返回启动器。

**字体与字号。** Windows F8 独立窗口按默认/译包推荐/常用/其余分组，族名用自身字形显示，符号或缺字字体回退界面字体。`lang` 可切主副名顺序。Ctrl+F / Alt+S 搜中英文名，↓ 回列表；取消按语言筛选可见缺字字体。✓ 是打开时选择，高亮是草稿；↑↓、PgUp/PgDn、Home/End 浏览。字号输入 50–200%，微调或输入框滚轮每次 5%。固定字高例文与可选游戏内实时重排独立；恢复默认也将字号设为 100%。确定/Enter/双击保存，Esc/F8/×/`font cancel` 恢复打开时两项；换语言、重载前也取消。游戏窗口点击或再按触发键可找回系统对话框，Esc 取消；游戏内回退列表还可点框外取消。选择期间不穿透输入，平时 Esc 归游戏。

`font [pick|cancel|list|next|prev|default|名称]`，有空格的名称加引号。确定、显式指定或循环只保存当前游戏/语言的选择；`default` 去掉该字体记录，恢复译包/脚本默认。`fontscale [50..200|+5|-5|reset]` 单独改字号，不随字体改动；`--font` / `--font-scale` 仅本次覆盖。字号影响游戏矢量文字、行距、换行/分页，不改容器、LFT、CGCaption、LiveCinema 或工具 UI。

## F4：性能标题

游戏窗口**单按** F4 循环 关闭→帧→VM→C#→关闭；Alt+F4 仍退出。`--perf-title off|1|2|3` 指定初页。标题依次为：最新游戏标题、非 100% 缩放、非 1 倍速度、性能页。缩放取 framebuffer 宽高与游戏宽高之比的较小值，不算黑边、不重复除 DPI，按 0.1 个百分点四舍五入，近 100% 用 `<100%`/`>100%`。F11 返回窗口才能看到标题。

| 页 | 指标读法（按真实时间采样） |
|---|---|
| 帧 | FPS=呈现数/墙钟秒；avg/max 为区间内结束的帧间隔，含渲染/交换/帧率等待。1% low = 1000 / 最近 600 个完整间隔的 P99(ms)，升序取第 `ceil(.99×N)` 项，不足 100 个显示 `-`。 |
| VM | TPS=每秒 `vm.Update` 次数（等待输入仍可更新，失焦暂停为0）；i/s=取指速率，随后是状态、脚本/零基 PC、帧率上限、VSync 请求和倍率。 |
| C# | Heap=最近 GC 的托管堆含碎片；Alloc=全线程近似 MiB/s；GC=三代回收增量；WS=进程工作集，T=线程数，CPU=进程 CPU 时间差/墙钟/逻辑核数。Font map=字体映射长度，括号 WS 是其中驻留部分，managed 为内存字体和 LFT 的托管 payload。1 MiB=2²⁰ 字节。 |

切页共享样本，约每秒更新一次，暂无数据显 `-`；关闭停止采样，再开重新开始。`perf record [5..600]` 在日志目录的 `perf/` 新建 JSONL，默认 30 秒，同时限一段；`perf record stop` 可提前结束。正常退出也给整段平均 FPS、相邻呈现间隔 nearest-rank p95、Alloc、GC 增量、采样工作集峰值和路径。`--perf-log FILE.jsonl` 是独立的启动/阶段记录，单用仍可 F3/F4，详见[测量口径](design/performance.md)。

## 帧率与运行速度

- `fps 15..360|unlimited`（默认60）、`vsync on|off`（默认关）是独立请求，实际 FPS 由驱动和负载决定。`minimized on|off` 默认关，只在**最小化**临时限 10 FPS，恢复立即回原上限，失焦可见不降帧。离焦是否暂停另由 `--inactive project|pause|continue` 决定。
- `speed 0.25|0.5|1|2|4` 只缩放之后的游戏时间：Timer/Wait/文字/动作/转场跟随，失焦暂停不积债，输入等待仍须操作。设备 PCM、淡变和外部视频按消费时钟，不变调/变速；等待媒体结束不同于固定 ms。Cinema 动画跟游戏时钟，内嵌声轨可能重新定位；交互 `--no-audio` 离线按游戏时钟消费，自动化不使用交互调速。
- `settings` 列生效值、来源和文件路径。`%LOCALAPPDATA%\LiveMakerPlayer\settings.json` 保存帧率、VSync、最小化选项、缓存上限与闲置时间、文件/raylib 日志下限；每游戏存档的 `player-settings.json` 保存主动选择的窗口档位，100% 删除 `windowScale`。上次档位过大则临时用能放下的档。拖边框、全屏、速度、窗口日志下限、F4 页不保存。
- 显式 CLI > 已保存 > 默认；仅主动调整写回该项。`settings reset` 恢复全局默认及本游戏默认窗口大小，保留字体、译文、其它游戏设置与显式 CLI 优先权。自动化不读写这些偏好。

## 游戏 → 缓存

| 命令 | 行为 |
|---|---|
| `cache` | 显示当前/固定/上限及自上次 `cache` 以来的命中、未命中、淘汰（首次为会话累计），表下单列字体源映射/驻留/托管字节、预设和闲置时间。字形图集计绘制/上传，固定量显示 `—`。 |
| `cache 32\|64\|128\|256\|512` | 选择档位。图片和纹理各为该档 MiB，音频为一半，字形图集为八分之一（最小 8、最大 64）。默认 128 档即 **128/128/64/16 MiB**。切档不改闲置时间。 |
| `cache image\|texture\|audio\|atlas N` | 单项设为 0–4096 MiB；四项完全匹配时显示相应档位，否则为「自定义」。0 也保留正在使用的资源。 |
| `cache idle N` / `cache idle off` | 默认 30 秒，范围 5–3600 秒；0 与 `off` 均关闭闲置淘汰。例如 `cache idle 60`。 |
| `cache default` | 四项恢复 128 档，闲置时间恢复 30 秒。 |
| `cache edit` | 打开非模态「缓存设置」窗口；已打开时回到原窗口，保留草稿。 |

F3 的「游戏 → 缓存」可选五档，闲置淘汰子菜单可选 10 秒、30 秒、1 分钟、5 分钟或不淘汰；其余值显示带勾的自定义项。也可选「显示缓存统计」或「缓存设置…」。窗口里选择预设会填好四项上限；各项可输入或用箭头步进 16 MiB。闲置时间步进 5 秒，勾选「不淘汰」暂时禁用输入并保留原数值。「当前 / 固定」约每秒刷新，未连接游戏宿主时显示 `—`。恢复默认只改草稿，**确定/Enter** 才提交并回显等价命令；空值、越界会标明错误。取消、Esc 或 × 放弃。

固定量计入上限；正在使用的资源不会淘汰，可能超过上限。预算之和不是进程内存上限；省电先试 30 FPS。命令行 `--cache-preset` 可选同样五档，`--image-cache-mb`、`--texture-cache-mb`、`--audio-cache-mb`、`--font-atlas-mb` 始终优先于预设而与顺序无关；`--cache-idle-seconds` 取 0 或 5–3600。全局文件的 `cache` 对象分别使用 `imageMb`、`textureMb`、`audioMb`、`atlasMb`、`idleSeconds`；默认值可省略，旧文件显式指定的值仍有效。窗体不在隐藏、虚拟、场景或自动化运行中提供。

## 看日志

窗口按本地 `HH:mm:ss.fff  级别  来源  消息` 显示，文件每物理行带完整日期/时区。下限 `trace|debug|info|warn|error`；过滤互相独立：

| 控制 | 作用 |
|---|---|
| `level` / `--log-level`；`filter all\|来源` | 窗口默认 info，从最近512行重建；来源 Player（含 stdout/stderr）、VM、Script、Resource、Audio、Media、Save、Console。命令回显/回复始终过窗口过滤，文件仍受阈值约束；来源 Console，正常 INFO、错误 ERROR。 |
| `filelevel` / `--file-log-level` | 默认 trace；每次启动覆盖 UTF-8 `%LOCALAPPDATA%\LiveMakerPlayer\logs\player.log`（`--log FILE` 可改）。阈值只影响之后写入。 |
| `raylevel` / `--raylib-log-level` | 默认 info，在原生源头过滤，不能补回未产生/编译省略的行；不影响离线 CLI。两项日志量预设：标准=trace/info，安静=warn/warn。环境 `LM_FILE_LOG_LEVEL`、`LM_RAYLIB_LOG_LEVEL` 是无显式/已保存值时的默认。 |
| `trace on\|off` | 启停 VM 指令/高频派发；查看逐指令可用 `level trace`、`filter Script`。 |

Ctrl+F 查找当前缓冲（忽略大小写、约150ms）；Enter/Shift+Enter 或 Ctrl+G/Ctrl+Shift+G 后/前查找并回绕，Esc 清查找。右键可查找选中词/复制/全选。Ctrl+L 只清窗口，改过滤不会找回旧行。自动滚动默认开，有选区/离开底部暂停；换行默认关。输入框中 Ctrl+C/L 留给编辑框。

## 命令速查

`help` 列全部类别/快捷键，`help 名称` 给语法与示例；如 `fps`、`speed`、`language`、`font`、`scale`、`vsync` 无参数查询当前值。输入后 Enter/「执行」；提示行用 `【】` 标当前参数，出错首行保留到下次输入。↑↓ 浏览本会话最近200条（含菜单操作，相邻重复合并），回到末尾还原草稿，Esc 清输入。Tab/Shift+Tab 前后补全光标处命令、参数、来源、语言 ID、字体、完整地址；前缀最多200项，动态结果缓存2秒，有空格自动引号。

## 找到并修改一个值

```text
find HP
get frame:0:@ParamStr
set local:1:score[1,2] 400
set "global:表示 名" "你好，世界"
set table:得点[0,1] 12
lock global:HP 90
locks
unlock global:HP
```

- `find [名称片段 [起始偏移]]` 按名称/作用域查找，每页最多80项；`get 地址 [起始偏移]` 列值/数组/表。无前缀按当前可见作用域；完整地址为 `global:名`、`status:名`、`local:深度:名`、`auto:深度:名`、`frame:深度:`、`system:` 和 `table:名`。`@Title` 等系统名可直写；帧列参数、sender、结果，`@Temp` 需有绑定。数组坐标、表 `[记录序号,字段序号]` 从0起。
- `set 地址 值` 遵守现有类型和可写性，只改运行中 VM；正常存档/退出按原规则持久化。整型有符号32位十进制，浮点用小数点/科学记数，拒绝 NaN/无穷；布尔 true/false/1/0；字符串是字面值，不执行表达式。空串 `""`，引号内 `\"` / `\\` 转义。只读系统项/参数不可改；选中项被同名新对象替换时拒绝误写。
- `vars` 打开修改器。Ctrl+F 按名称、地址/值搜索，可按类别、类型、仅名/仅值过滤；数值按值相等，字符串忽略大小写，布尔同上。值搜索含数组/表单元，最多扫描200,000元素，类别计命中根项、结果列实际行数。标题排序名称中的数字及多维下标按数值。约350ms刷新可见值；F5 重算搜索。
- 双击/Enter 展开数组/表，二维第二维≤64 或表默认网格，支持列表及字段名过滤。Backspace、Alt+←、鼠标侧键或路径回上级保留筛选、排序、顶行与选中项。Enter 编辑标量：整数 ↑↓ ±1（Shift ±10），步进按钮立即应用；布尔选中生效，字符串 Ctrl+Enter 提交，Esc 撤草稿。每地址记最近12个不同值；游戏值变化提示而不盖草稿。右键可复制名/值/地址/已转义 set；Ctrl+C 复制值，Ctrl+Shift+C 复制地址。
- 「文本」切当前/原/译/两者。按有效锚点和图片键匹配正文可见字（不含格式记号）、PR_TEXT、名字表、LCM；无配对查现值。变量/字段名保持原标识符，译包切换/重载更新索引。
- `lock 地址 [值]` 锁给定值或现值；修改器 Ctrl+L 先提交不同的草稿再锁。普通变量/数组的脚本写入被拦截；读档/重建后按同一完整地址在下一帧迁移，暂缺保留登记。可写系统项/表单元每帧恢复，帧内仍可能被读写/保存。`set` 可更新锁值；`locks` 看状态/拦截数，`unlock 地址|all` 解锁。锁仅本会话，操作记 Console 日志。
- 最近变化仅在可见时每350ms比标量及预算内完整容器（总计200,000元素），容器超余量则跳过；30s 内由新到旧，前3s橙色、锁值蓝色。两次采样间改回的值不会出现。

## 自动化与其它平台

工具仅普通交互可用，首次开启才创建线程/窗口。隐藏、虚拟、场景、自动点击、捕获、报告、覆盖、编程式输入/观察、有限时长/帧数/页数/墙钟等屏蔽快捷键与开启配置；单独 `--perf-log` 除外。无窗口可注入 `GameOptions.DebugCommands`；非 Windows 有命令与日志，无图形调试前端。v1 场景显式 F6 保留原游戏语言四行面板，交互六行面板另验。真实 IME、DPI、owner 与字体检查见[统一验证索引](verification/README.md#desktop-probes)。
