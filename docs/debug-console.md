# 调试控制台和变量修改器（Windows 和 macOS）

交互游戏中按 **F3** 打开/隐藏控制台；在工具输入框也有效，F3 不传给游戏。点 × 或在工具中按 Alt+F4 只隐藏窗口，保留历史、查找、位置及过滤。也可随游戏启动：

```powershell
.\LiveMaker.Player.exe 'D:\Games\MyGame\Game.exe' --debug-console --log-level debug --timeout-ms 0
```

`LM_DEBUG_CONSOLE=1` 是会话默认；不限时为 `--timeout-ms 0`。失焦暂停时仍可发命令；要让剧情同时推进用 `--inactive continue`。工具默认按系统界面语言选中文（`zh*`）或英文；`--console-lang zh|en` / `lang zh|en` 改界面、帮助和后续回复，**`language` / `--lang` 才改游戏译文**。命令名不翻译，忽略大小写。

macOS 在游戏窗口按 F3 打开控制台。如果键盘顶排控制系统功能，请同时按住 Fn。控制台顶部的「工具」菜单或 `vars` 打开变量修改器。按住 ⌘ 可逐项多选，Shift 可连续多选，「批量修改」会先显示各项的新旧值。「游戏」菜单或 `cache edit` 打开缓存设置，「文件 → 会话快照…」或 `snapshot` 打开会话快照窗口。F8 独立窗口可搜索字体、预览字号、确定或取消选择。

## F3：调试控制台

文件菜单打开游戏（Ctrl+O）、最近游戏、截图/另存、打开截图/存档/日志目录、打开存档位置设置或确认退出。游戏菜单控制窗口、帧率、时钟和缓存；本地化菜单选语言/来源/字体/字号；日志菜单设过滤及输出级别；工具 → 变量修改器（Ctrl+E / `vars`）。游戏操作回显 `> 等价命令` 和回复，复制/查找等窗口操作不发给游戏。底部每约 500ms 更新脚本位置、实际 FPS/速度、语言/字体与显示行数；菜单用最近快照，无宿主的操作禁用。

## 外部 Agent 控制接口

F3 → 工具 → **Agent 控制接口…** 或命令 `agent` 打开非模态控制窗口。窗口显示当前 PID、CLI/MCP/HTTP 状态、只读模式、端点、最近 200 条请求和结果。CLI 控制在交互模式默认开启；MCP 和 HTTP 默认关闭。隐藏、场景、自动化和测试运行默认关闭全部控制端点，启动时可显式传 `--control`、`--mcp`、`--mcp-http` 或设置 `LM_CONTROL=1`。

```text
agent
agent status
agent cli on|off
agent mcp on|off
agent http on|off [PORT]
agent readonly on|off
```

控制端点只绑定当前用户的 Named Pipe（Windows）或权限为 `0600` 的 Unix Socket。`lmplayer ctl` 通过实例注册表发现 Player，并用每次运行随机 token 认证：

```powershell
lmplayer ctl list --json
lmplayer ctl --pid 1234 --json status
lmplayer ctl status --pid 1234 --json
lmplayer ctl scene --pid 1234 --json
lmplayer ctl click --pid 1234 --target '回想'
lmplayer ctl wait --pid 1234 --text '下一页' --timeout-ms 10000 --json
lmplayer ctl screenshot --pid 1234 --path "$env:TEMP\frame.png"
lmplayer ctl vars --scope persistent --match value --search '>100' --offset 5 --limit 20
lmplayer ctl var-get --pid 1234 'table:Score[0,1]'
lmplayer ctl var-set --pid 1234 'global:HP' --value 90
lmplayer ctl var-lock --pid 1234 'status:ClearFlag'
lmplayer ctl var-unlock --pid 1234 all
```

`lmplayer mcp --pid 1234` 是 stdio MCP 桥接。窗口中的「复制 stdio 配置」可直接粘贴到 OpenCode、Claude、Cursor 或其它 MCP 客户端；启用 HTTP 后，「复制 HTTP 配置」提供本地 Streamable HTTP 地址和 Bearer Header。HTTP 只接受 loopback Origin，并且不会通过系统 `HttpListener` 申请 URL ACL。

Agent 窗口按实际启用项显示 CLI、MCP 或 CLI + MCP 状态。MCP 关闭时地址显示「未启用」，stdio 和 HTTP 配置复制按钮不可用；仅启用 MCP 时地址显示 `lmplayer mcp --pid PID`。最近请求列表保留刷新前的选区和滚动位置，暂无记录时显示空态提示；列表右键可复制所选请求详情或清空审计记录。

`ctl` 的 `--pid`、`--timeout-ms`、`--json` 可放在子命令前或后。`vars` 的完整形式是 `vars [SEARCH] [--search S] [--category|--scope C] [--type T] [--match name|value|both] [--parent ADDRESS] [--offset N] [--limit N]`；默认按地址/名称/译名匹配，`value` 支持数值条件如 `>100`、`10..50`，`both` 同时检查名称和值。分类包括 `global`、`status`（永久变量，兼容 `persistent`）、`local`、`auto`、`system`、`frame`、`table`、`locked` 和 `recent`。地址前缀为 `global:`、`status:`、`local:<depth>:`、`auto:<depth>:`、`system:`、`frame:<depth>:`、`table:`，系统名也可用 `@Name`；数组使用 `[i]`，表使用 `[row,column]`。`var-get` 会返回标量、单元格或根容器的分页子项；`var-lock` 省略值时锁当前值，`var-unlock all` 解锁全部。

`key` 接受 `ENTER`、`SPACE`、`ESC`、`TAB`、`UP`、`DOWN`、`LEFT`、`RIGHT`、`CTRL+S`、`A` 等命名按键，也接受 Raylib 整数键码或数字字符串。缺少参数、未知选项、无效分类/类型/匹配方式和无法识别的按键会在请求 Player 前报用法错误。默认输出是对齐的摘要；`--json` 输出纯 JSON，截图摘要不会把 base64 刷到终端。

MCP stdio 与 HTTP 共用同一套路由和校验：`lm_observe` 的 `view` 为 `status`、`scene`、`targets`、`text`、`vars`、`locks`、`history`、`slots`、`logs`；`lm_vars` 的动作支持短名和旧 IPC 名；`lm_flow` 支持 `status`、`pause`、`resume`、`step`、`quit`；`lm_input` 支持 `click`、`move`、`drag`、`key`、`text`、`advance`；`lm_snapshot` 支持 `list`、`save`、`restore`、`delete`。`lm_screenshot` 返回 PNG image block，并附带尺寸及保存路径的 text block。

只读模式和「暂停控制」即时生效。只读模式允许状态、场景、变量读取、日志和截图，拒绝点击、按键、文本输入、变量写入、F3 命令和快照修改；暂停控制拒绝外部改状态请求，便于用户接管游戏。所有请求记录都在游戏线程安全点审计，窗口只消费分离快照。完整命令与 MCP 工具目录见 [Agent Skill](agent-skill/SKILL.md)。

## 存档位置

文件 → **存档位置…** 或 `savedir edit` 打开非模态设置窗口。全局默认可选 `game-data`、`player-data`、`game-native`；当前游戏可跟随默认、单独选择三种模式或指定绝对文件夹。设置在下次启动该游戏时生效，本次会话的实际目录会单独显示。`game-native` 会直接读写游戏根目录的原版 `save.dat`，首次覆盖前在 `lmplayer_data` 备份原档。

```text
savedir
savedir mode game-data
savedir game player-data
savedir game default
savedir game "D:\Games\MyGame\player-saves"
```

`savedir mode` 修改所有游戏的默认模式；`savedir game` 修改当前游戏覆盖，`default` 清除覆盖。`savedir` 的设置不会搬动当前运行中的存档。命令行 `--save-dir` 或 `--save-mode` 只影响本次启动，控制台会提示命令行覆盖。

## 游戏窗口快捷键

| 按键 | 操作和等价命令 |
|---|---|
| F3 / F4 | `console`；`perf next` 轮换性能页（`perf off\|1\|2\|3` 可指定）。 |
| F6 / F7 | `overlay [on\|off]` 本地化面板；`language next` 换游戏语言。面板 ↑↓ 选行、←→ 改值，Enter/点击执行，Esc 关闭。普通六行面板支持鼠标悬停选行，右上角 × 关闭，点击面板外部关闭且不穿透到游戏。 |
| F8 / Shift+F8 | `font pick` 选择字体和字号 / `font next` 循环。 |
| F9 / F10 | `reload` 重载译文并重排当前页；`layout [on\|off]` 显示边界与溢出。 |
| F11 / Alt+Enter | `full [on\|off]` 无边框全屏/窗口。 |
| Ctrl+主键盘 = / − | `scale +` / `scale -` 或 `scale 0.5\|0.75\|1\|1.5\|2`；按档调整并退出全屏。 |
| F12 | `shot [文件.png]` 保存最近呈现帧，默认本游戏存档的 `screenshots/shot-yyyyMMdd-HHmmss-fff-N.png`；菜单可另存，显式绝对/相对路径可覆盖。 |
| Alt+F4 | 游戏窗口正常退出（`quit`）。 |

F6 普通面板的布局行使用「布局边框：开/关」或 `Layout bounds: on/off`；非 100% 字号会附在字体名后，例如 `Microsoft YaHei（110%）` / `Microsoft YaHei (110%)`。存在独立多媒体替换包时，底部诊断提示会追加替换包数量。v1 场景四行面板保持原有绘制和交互。

**换译文。** `language list|next|prev|original|ID` 查询/选包；`language add PATH`、F6 或拖放可添加语言包、翻译软件只含译文的输出文件夹、多包目录或其 `translations` 上一级。无 manifest 用包的文件夹名。首个新包成为当前语言，重复添加则切换，同名目录 ID 加 `#2` 等后缀。`language sources` 列来源/状态；`language remove [ID]` 取消整个外部来源注册，不删除文件，内置来源不能移除。离线来源标「找不到」。`player-settings.json` 记来源与最后主动选择；不可用回原文并记原因，`--translations DIR` / `--lang ID` 为本次覆盖。外部包同样支持名字表、字体、热重载（[译包协议与查找顺序](design/localization.md)）。

**多媒体替换包。** `assets list` 按生效顺序列出独立资源包；`assets add PATH` 挂载一个含 `assets.json`、`files/` 或媒体文件的目录，`assets remove ID` 移除指定包，`assets clear` 清空全部。包优先级按添加顺序排列，列表第一项先匹配；语言包的 `files/` 仍在独立包之后生效。F3 → 本地化 → 多媒体替换包提供相同操作，拖入纯资源包目录也会自动挂载。`--asset-pack DIR` 只影响本次启动，设置文件中的 `assetPacks` 供之后交互启动恢复。F9 或检测到包内容变化时重建索引并使图片、动画、音频和视频缓存失效。

**换游戏。** 无参数启动器显示最近 20 款；双击/Enter 开始、Ctrl+O 打开、Delete 只删记录、Esc 退出。游玩中选最近 10 项、打开或拖 `.exe/.ext/.dat` 或游戏目录，先试读再确认切换，失败保留当前游戏。`open "D:\Games\Foo\Game.exe"` 直接切换不确认。失败提示原因、路径和日志；正常退出不返回启动器。

启动器标题行右侧的按钮即时切换界面语言，当前列表、列标题、空态、日期和路径提示会一并刷新。列表可用菜单键或 Shift+F10 打开右键菜单：开始游戏、打开所在文件夹、复制路径和从列表中移除；缺少游戏文件时开始游戏不可用。

**字体与字号。** Windows F8 独立窗口按默认/译包推荐/常用/其余分组，族名用自身字形显示，符号或缺字字体回退界面字体。`lang` 可切主副名顺序。Ctrl+F / Alt+S 搜中英文名，↓ 回列表；取消按语言筛选可见缺字字体。✓ 是打开时选择，高亮是草稿；↑↓、PgUp/PgDn、Home/End 浏览。字号输入 50–200%，微调或输入框滚轮每次 5%。固定字高例文与可选游戏内实时重排独立；恢复默认也将字号设为 100%。确定/Enter/双击保存，Esc/F8/×/`font cancel` 恢复打开时两项；换语言、重载前也取消。游戏窗口点击或再按触发键可找回系统对话框，Esc 取消；游戏内回退列表还可点框外取消。选择期间不穿透输入，平时 Esc 归游戏。

`font [pick|cancel|list|next|prev|default|名称]`，有空格的名称加引号。确定、显式指定或循环只保存当前游戏/语言的选择；`default` 去掉该字体记录，恢复译包/脚本默认。`fontscale [50..200|+5|-5|reset]` 单独改字号，不随字体改动；`--font` / `--font-scale` 仅本次覆盖。字号影响游戏矢量文字、行距、换行/分页，不改容器、LFT、CGCaption、LiveCinema 或工具 UI。

## F4：性能标题

游戏窗口**单按** F4 循环 关闭→帧→VM→C#→关闭；Alt+F4 仍退出。`--perf-title off|1|2|3` 指定初页。标题依次为：最新游戏标题、非 100% 缩放、非 1 倍速度、性能页。缩放取 framebuffer 宽高与游戏宽高之比的较小值，不算黑边、不重复除 DPI，按 0.1 个百分点四舍五入，近 100% 用 `<100%`/`>100%`。F11 返回窗口才能看到标题。

| 页 | 指标读法（按真实时间采样） |
|---|---|
| 帧 | FPS=呈现数/墙钟秒；avg/max 为区间内结束的帧间隔，含渲染/交换/帧率等待。1% low = 1000 / 最近 600 个完整间隔的 P99(ms)，升序取第 `ceil(.99×N)` 项，不足 100 个显示 `-`。 |
| VM | TPS=每秒 `vm.Update` 次数（等待输入仍可更新，失焦暂停为0）；i/s=取指速率，随后是状态、脚本/零基 PC、帧率上限、VSync 请求和倍率。 |
| C# | Heap=最近 GC 的托管堆含碎片；Alloc=全线程近似 MiB/s；GC=三代回收增量；WS=进程工作集，T=线程数。CPU=进程各线程的 CPU 时间增量 / 经过时间；用满一个逻辑核为 100%，一个半核为 150%。Font map=字体映射长度，括号 WS 是其中驻留部分，managed 为内存字体和 LFT 的托管 payload。1 MiB=2²⁰ 字节。 |

切页共享样本，约每秒更新一次，暂无数据显 `-`；关闭停止采样，再开重新开始。`perf record [5..600]` 在日志目录的 `perf/` 新建 JSONL，默认 30 秒，同时限一段；`perf record stop` 可提前结束。正常退出也给整段平均 FPS、相邻呈现间隔 nearest-rank p95、Alloc、GC 增量、采样工作集峰值和路径。`--perf-log FILE.jsonl` 是独立的启动/阶段记录，单用仍可 F3/F4，详见[测量口径](design/performance.md)。

## 帧率与运行速度

- `fps 15..360|unlimited`（默认60）、`vsync on|off`（默认关）是独立请求，实际 FPS 由驱动和负载决定。`minimized on|off` 默认关，只在**最小化**临时限 10 FPS，恢复立即回原上限，失焦可见不降帧。离焦是否暂停另由 `--inactive project|pause|continue` 决定。
- `speed 0.01..100|max|edit` 只缩放之后的游戏时间；预设为 `0.25`、`0.5`、`1`、`2`、`4`、`8`，可输入任意两位以内的显示小数或更高精度的倍率。`max` 在每个呈现帧内以不超过 16ms 的子步连续推进，最多使用约 12ms 的墙钟 CPU 预算；预算用尽会丢弃未执行的虚拟时间欠账，保证窗口输入和 F3 仍能响应。Timer/Wait/文字/动作/转场跟随，失焦暂停不积债，输入等待仍须操作。设备 PCM、淡变和外部视频按消费时钟，不变调/变速；等待媒体结束不同于固定 ms。Cinema 动画跟游戏时钟，内嵌声轨可能重新定位；交互 `--no-audio` 离线按游戏时钟消费，自动化不使用交互调速。
- `--speed 0.01..100|max` 仅在交互启动时设置初始目标速度；`speed` 无参数显示目标与约每 500ms 更新的实测值，`speed edit` 打开可输入倍率或勾选最高速的非模态窗口。F3「游戏 → 速度」提供六档预设、最高速、自定义当前值和「自定义速度…」。窗口切换中英文会保留输入内容和最高速勾选。
- 标题栏约每 500ms 显示实测游戏速度：目标为 `1×` 时不加后缀；固定目标在实测值 ±1% 内显示目标值，否则显示 `实际× (目标×)`；最高速推进时显示 `实际× (max)`，停在等待输入时显示 `max`。F3 底部第二格为 `实际 FPS · 速度标签`，F4 VM 页显示 `speed 速度标签`。实测值按非暂停、非开场区间的游戏时间与活动墙钟时间采样。
- `settings` 列设置、来源和文件路径。`data\settings.json` 保存帧率、VSync、最小化选项、省内存模式、缓存上限与闲置时间、文件/raylib 日志下限；每游戏存档的 `player-settings.json` 保存主动选择的窗口档位，100% 删除 `windowScale`。上次档位过大则临时用能放下的档。拖边框、全屏、速度、窗口日志下限、F4 页不保存。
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
| `gc` | 「游戏 → 缓存 → 执行完整 GC」。在帧间暂停一次，压缩托管堆（含大对象堆），尽量归还空闲提交页；回显耗时（ms）和执行前后 Heap、GC 已提交、WS、私有提交（MiB）。不会清空正在使用的对象、纹理或缓存，也不设置自动回收策略。 |

F3 的「游戏 → 缓存」可选五档，闲置淘汰子菜单可选 10 秒、30 秒、1 分钟、5 分钟或不淘汰；其余值显示带勾的自定义项。也可选「显示缓存统计」或「缓存设置…」。窗口里选择预设会填好四项上限；各项可输入或用箭头步进 16 MiB。闲置时间步进 5 秒，勾选「不淘汰」暂时禁用输入并保留原数值。「当前 / 固定」约每秒刷新，未连接游戏宿主时显示 `—`。恢复默认只改草稿，**确定/Enter** 才提交并回显等价命令；空值、越界会标明错误。取消、Esc 或 × 放弃。

固定量计入上限；正在使用的资源不会淘汰，可能超过上限。省电先试 30 FPS。命令行 `--cache-preset` 可选同样五档，`--image-cache-mb`、`--texture-cache-mb`、`--audio-cache-mb`、`--font-atlas-mb` 始终优先于预设而与顺序无关；`--cache-idle-seconds` 取 0 或 5–3600。全局文件的 `cache` 对象分别使用 `imageMb`、`textureMb`、`audioMb`、`atlasMb`、`idleSeconds`；默认值可省略，旧文件显式指定的值仍有效。窗体不在隐藏、虚拟、场景或自动化运行中提供。

## 看日志

窗口按本地 `HH:mm:ss.fff  级别  来源  消息` 显示，文件每物理行带完整日期/时区。下限 `trace|debug|info|warn|error`；过滤互相独立：

| 控制 | 作用 |
|---|---|
| `level` / `--log-level`；`filter all\|来源` | 窗口默认 info，从最近512行重建；来源 Player（含 stdout/stderr）、VM、Script、Resource、Audio、Media、Save、Console。命令回显/回复始终过窗口过滤，文件仍受阈值约束；来源 Console，正常 INFO、错误 ERROR。 |
| `filelevel` / `--file-log-level` | 默认 info；每次启动游戏覆盖 UTF-8 `data\logs\player.log`（`--log FILE` 可改）。阈值只影响之后写入。 |
| `raylevel` / `--raylib-log-level` | 默认 info，在原生源头过滤，不能补回未产生/编译省略的行；不影响离线 CLI。两项日志量预设：标准=info/info，安静=warn/warn。环境 `LM_FILE_LOG_LEVEL`、`LM_RAYLIB_LOG_LEVEL` 是无显式/已保存值时的默认。 |
| `trace on\|off` | 启停 VM 指令/高频派发；查看逐指令可用 `level trace`、`filter Script`。 |

Ctrl+F 查找当前缓冲（忽略大小写、约150ms）；Enter/Shift+Enter 或 Ctrl+G/Ctrl+Shift+G 后/前查找并回绕，Esc 清查找。右键可查找选中词/复制/全选。Ctrl+L 只清窗口，改过滤不会找回旧行。自动滚动默认开，有选区/离开底部暂停；换行默认关。输入框中 Ctrl+C/L 留给编辑框。

## 会话快照

**F3 → 文件 → 会话快照…** 或 `snapshot` 打开非模态窗口；再打开会回到同一窗口。左侧按保存时间从新到旧列出快照、保存时的画面文字和不能恢复的原因；选中一行，右侧显示游戏画面预览。`before-restore` 在时间后标「（恢复前自动保存）」。

点「保存新快照」保存当前游戏帧；选中可恢复的快照后，点「恢复」、双击该行或按 Enter 直接恢复。点「删除」或按 Delete，经确认后删除所选项。操作在控制台回显等价命令，窗口底部显示同一条回复；保存、恢复、删除后列表会刷新，在别处新建的快照也会出现。关闭此窗口可继续游玩。

`snapshot [save|list|restore ID|delete ID]`。例如 `snapshot save` 保存，`snapshot list` 在控制台列出编号，再用 `snapshot restore ID` 恢复或 `snapshot delete ID` 删除。

快照窗口的最小尺寸为 680×300（按窗口自身 DPI 缩放）。列表列宽随窗口调整，预览画布使用深灰背景；没有缩略图时显示「无画面预览」/ `No preview`。状态列中的损坏或不兼容原因使用错误红色显示。工具窗口首次打开会钳制在当前显示器工作区内，窗口中按 F3 仍可切换控制台。

快照与游戏自己的存档分开保存。恢复后，游戏内存档、已读标记、CG/回想解锁等全局进度照常读写正常的存档，不被快照回退。每次恢复前，当前进度自动保存为编号 `before-restore` 的快照（每次覆盖；当前状态不能保存时跳过，不提示）。[格式与恢复边界](design/snapshot.md)。

## 命令速查

| 命令 | 菜单 | 行为 |
|---|---|---|
| `memsaver [on\|off]` | 游戏 → 省内存模式（重启后生效） | 查看或切换省内存模式。更改在下次启动 Player 时生效。 |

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
undo
redo
```

- `find [名称片段 [起始偏移]]` 按名称/作用域查找，每页最多80项；`get 地址 [起始偏移]` 列值/数组/表。无前缀按当前可见作用域；完整地址为 `global:名`、`status:名`、`local:深度:名`、`auto:深度:名`、`frame:深度:`、`system:` 和 `table:名`。`@Title` 等系统名可直写；帧列参数、sender、结果，`@Temp` 需有绑定。数组坐标、表 `[记录序号,字段序号]` 从0起。
- `set 地址 值` 遵守现有类型和可写性，只改运行中 VM；正常存档/退出按原规则持久化。整型有符号32位十进制，浮点用小数点/科学记数，拒绝 NaN/无穷；布尔 true/false/1/0；字符串是字面值，不执行表达式。空串 `""`，引号内 `\"` / `\\` 转义。只读系统项/参数不可改；同址变量重新声明后草稿仍然保留，提交时核对原类型和所属脚本。
- `vars` 打开修改器。Ctrl+F 按名称、地址或值搜索；可按分类、类型、仅名称/仅值过滤。普通文本忽略大小写，布尔可搜 `true` / `false`。数值条件只匹配整数和浮点，**不匹配字符串、布尔或名称**，选「仅名称」时没有结果。`N` 或 `=N` 表示等于；支持 `>N`、`>=N`、`<N`、`<=N`、`!=N`（也可写 `<>N` 或 `≠N`）。`A..B` 包含两端，写反会交换。可用负数、小数、全角数字和符号，条件两端及运算符旁可留空格。未写完的 `>`、`10..` 等仍按普通文字搜索。值搜索含数组和表单元，每次最多扫描 200,000 个元素；分类计数显示命中根项/总数，导航条显示实际行数。约 350 ms 更新可见值，F5 或「刷新」重算结果。
- 单击表头排序，再点反向；**右键表头**也可按实际列顺序选列（从升序开始）、升序/降序或默认排序。列表中的菜单键/Shift+F10 打开行菜单。默认根项按左侧分类再按名称，「最近变化」最新在前，元素按下标元组。名称、文本按自然顺序（如 2 在 10 前）；分类按左侧顺序。类型顺序为整数、浮点、布尔、字符串、数组、表；数组再按元素类型、个数。值按数值 → 布尔（FALSE 在前）→ 字符串 → 数组/表（按元素数）；锁定列先列锁数多的，位置/状态、原文/译文、译名的空值始终在后。字段按表内顺序。**降序只反转主键**：同键仍按名称升序（名称相同时按分类），元素或网格行同键时按下标升序。切换界面语言不改顺序。
- 切分类、进入数组/表、网格与列表互切都保留筛选；目标没有对应排序列时回到默认。双击/Enter 可从根行或命中的元素进入容器，二维第二维≤64 或表默认网格。元素的名称匹配完整父地址和下标，表还匹配字段名；按父名找到数组后可查看全部元素，按值搜索后进入只列命中元素。「类型」为数组/数据表时进入容器不过滤，选标量类型则按单元格值过滤。Backspace、Alt+←、鼠标侧键或路径返回时恢复上一级的筛选、排序、顶行和选中项。Enter 编辑标量：整数 ↑↓ ±1（Shift ±10），步进按钮立即应用；布尔选中生效，字符串 Ctrl+Enter 提交，Esc 撤草稿。每地址记最近12个不同值；游戏值变化提示而不盖草稿。右键可复制名/值/地址/已转义 set；Ctrl+C 复制值，Ctrl+Shift+C 复制地址。
- **不知道要找的变量名？** 点左下「记录快照」，回游戏花一次钱，再选「对比 → 减少」：列表并排显示现值和「快照值」。可叠加分类、搜索和类型筛选；「已变化」「未变化」比较各类标量，「增加」「减少」只比较数值。数组与表的命中单元独立列出，网格只显示命中单元，不另加快照列。勾选「仅当前结果」再记录，可把**全部命中项**（含屏外；容器根行含其全部元素）作为下一轮的基线。记录后改动、按 F5 或「刷新」再筛可逐次缩小范围。每次记录替换旧快照，最多 200,000 个值；状态显示时间和数量，超限有提示。没有记录的地址以及重定形后不存在的坐标不参与比较。快照只在本次游戏有效。
- 译包有变量或表译名时，名称右侧显示「译名」；表列表中该列跟在字段之后，网格表头写作 `字段名 · 译名 (类型)`。未译留空，按译名自然排序时空值始终在后。「名称和值」「仅名称」也按译名忽略大小写查子串。详情、复制名/地址、`set` 及控制台补全均使用原标识符。
- 「文本」切当前/原/译/两者。按有效锚点和图片键匹配正文可见字（不含格式记号）、PR_TEXT、名字表、LCM，也对照脚本里实际接受的字面量（含变量初值）。字符串可「填入原文/译文」；无配对查现值。译包切换/重载更新译名和对照索引。
- `lock 地址 [值]` 锁给定值或现值；修改器 Ctrl+L 先提交不同的草稿再锁。普通变量/数组的脚本写入被拦截；读档/重建后按同一完整地址在下一帧迁移，暂缺保留登记。可写系统项/表单元每帧恢复，帧内仍可能被读写/保存。`set` 可更新锁值；`locks` 看状态/拦截数，`unlock 地址|all` 解锁。锁仅本会话，操作记 Console 日志。
- 默认勾选「自动刷新」。取消后停止定时取数和最近变化采样；F5/刷新、修改/锁定/撤销/重做、导航/搜索/筛选/排序、滚入未缓存行、重新显示窗口仍会取数。开关只在本次运行保留。最近变化随可见窗口取数对比标量及预算内完整容器（总计200,000元素），容器超余量则跳过；30s 内由新到旧，前3s橙色、锁值蓝色。两次采样间改回的值不会出现。
- Ctrl+单击增减选区、Shift+单击或 Shift+方向键选区间，列表中 Ctrl+A 全选当前查询。刷新和排序后按地址保留选择；已进入的数组或表暂缺时路径保留，重新出现后恢复位置。网格操作所选行的当前列（单击或 ←/→）。Ctrl+C（列表）逐行复制值，Ctrl+Shift+C 逐行复制地址。
- 多选时详情列出各类型和只读数量。同型可写标量可一起修改，整数步进对每项加减，布尔下拉立即应用；Ctrl+L 全部锁定或全部解锁。右键还可分别锁定、解锁所选，或按行复制名称、值、完整地址、set 命令。多选复制值用 ↵ 表示值内换行；复制为 set 命令会为多行值附 `--escaped`，按 JSON 字符串转义还原，不影响普通命令中的反斜线。
- Ctrl+B 或「批量修改…」打开预览。可设为字面值、加、减、乘以或布尔取反，选「同时锁定」也会锁定不变的值。网格可选「所选行的所有列」。预览显示当前值、新值或跳过原因；整数乘法四舍五入，恰在中点向远离零方向取整。确定时按**当时的值**重新计算。根项中的数组/表跳过，要改元素请先展开。每次最多 200,000 项，预览最多 200 行，日志列前 20 项变化。
- 「撤销」/「重做」、Ctrl+Z / Ctrl+Y（或 Ctrl+Shift+Z）与控制台 `undo` / `redo` 共用本次运行的最近 100 步。文本框内的快捷键归文本编辑。一次批量、一次先改值再加锁、`unlock all` 都各算一步；只恢复仍与该步结果相同的值及锁状态。游戏已改动或已消失的项跳过，新修改清空重做。

真实桌面补验：在有持续变化数值的测试项目中，选中多个整数，在两档显示缩放下分别打开匹配下拉或右键菜单并等待至少三次刷新；再在字符串草稿中用 IME 组字，切换到批量窗口后拖到另一档 DPI 的显示器。记录缩放值、弹层是否自行收起、候选词/选区/焦点、按钮和预览列是否完整。预期仅手动关闭弹层，组字 Enter 不提交批量；移动显示器只改变布局，不重置操作和值。

## 自动化与其它平台

工具仅普通交互可用，首次开启时创建窗口。隐藏、虚拟、场景、自动点击、捕获、报告、覆盖、编程式输入/观察、有限时长/帧数/页数/墙钟等屏蔽快捷键与开启配置；单独 `--perf-log` 除外。无窗口可注入 `GameOptions.DebugCommands`；Windows 和 macOS 提供独立调试窗口。v1 场景显式 F6 保留原游戏语言四行面板，交互六行面板另验。真实 IME、DPI、owner 与字体检查见[统一验证索引](verification/README.md#desktop-probes)。
