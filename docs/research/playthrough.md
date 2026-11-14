# P6-PLAY：确定性玩家路线与结局验证

核实日期：2026-11-14。范围：样例 `G-RJ124341-Ver1.07/Game.exe`（LSB v117）与官方
`mes-control/runimage`。执行器为本项目 CLI / 隐藏 Player。原版运行、反向存档互通和画面对照
交给用户操作的实机套件；本文 §7 给出实验设计。两款游戏共六条主结局路线均已完成 fresh 全程重放。

## 1. 可复现边界

- `build/routes/*.json` 保存玩家决策，`steps` 顺序执行，`rules` 处理重复战斗等上下文。
  顺序步骤优先；未知菜单立即失败并记录全部可用项，不自动选择第一个选项。
- 合法动作只有菜单选择、控件点击、键盘和文本提交；`wait/stop` 只观察状态。
  条件与 watches 只读变量/数组元素，不接受表达式求值、变量赋值或脚本跳转。
- 固定随机种子 `1280127745`，16ms 帧，`--fast` 使用合法 CTRL 跳读、逐帧推进和即时文字。
  战斗、数值增长、解锁和场景切换仍由原游戏脚本执行。
- 两份资源都带有已有 `save.dat`。正式通关必须使用 `--fresh` 与全新保存目录，禁止导入该存档的
  Status。常规 trace 仍保留旧版自动导入行为；既有原生存档场景是兼容性测试，不能用作空白通关证据。
- `slot` 在接受动作后的稳定帧生成检查点。`--route-until ID` 可生成前缀；
  `--load-slot N --route-after ID` 用于研究续跑，计数/时钟从本次启动计算。续跑不能冒充单次完整路线。
- 证据根目录为工作区 `tmp/p6-play/`。游戏脚本紧凑反汇编、存档、截图、完整覆盖报告均只写在那里。
  仓库只保存路线、场景和复现脚本。

```powershell
$ws = 'D:\OpenSourceProjects\livemaker_player'
$env:LM_SAMPLE_GAME = "$ws\exapmle\G-RJ124341-Ver1.07\Game.exe"
$env:LM_OFFICIAL_DIR = "$ws\tmp\official"
dotnet build --no-restore -m:1
dotnet build -c Release --no-restore -m:1
./build/run-playthroughs.ps1 -OutputDirectory "$ws\tmp\p6-play\official-replay"
pwsh -NoProfile -File build/run-scenarios.ps1 -OutputDirectory "$ws\tmp\p6-play\window-replay"
```

`run-playthroughs.ps1` 默认只选已验收的 `official-*`；每条路线独立创建保存目录，检查退出码、
路线完成、结局页段、VM 异常及 cmd/func/event unimpl。`run-scenarios.ps1` 对带 `prepareRoute`
的场景先准备检查点，再启动隐藏 Player；每次 Player 均显式设置虚拟/真实时间两种 timeout，
外层另有进程 watchdog。正式通关统计使用完整 fresh 重放；场景缓存命中不会被算成一次新的 fresh 通关。

### 1.1 场景套件的默认预算、并行准备与缓存

协调者合并 `2502016` 后发现旧默认把 `-WallSeconds 180` 同时用于 Debug CLI 重放：负载下约
13.9 万步/秒，普通结局 3,110 万步无法在 180 秒完成。放宽到 900 秒能通过，但仅四个样例结局
就需 1,036 秒。后续将 CLI 准备与窗口阶段分开计时，并采用以下默认行为：

1. 自动优先使用当前工作树的 Release CLI，条件是对应 EXE/DLL（包括 Core、Media 和依赖）均不旧于
   Debug，且需要的运行配置存在；否则回退 Debug。显式 `-Cli` 总是优先。
   增量构建可能保留较早且配置不同的 runtimeconfig JSON，其时间戳不决定代码新旧。
2. 全部路线准备先执行，最多同时运行 2 个 CLI；单条准备默认 1,800 秒。准备完成后，Player 阶段
   按场景顺序串行执行，每阶段仍默认 180 秒。CLI 与 Player 都有额外 15 秒的外层 watchdog。
3. 准备阶段按内容哈希缓存；每个 Player 都使用输出目录中的独立存档副本，重启阶段只共享该副本。
   Player 每次仍实际执行所有输入、断言和截图，不缓存场景通过结果。

| 参数 | 默认值 | 作用 |
|---|---|---|
| `-OutputDirectory` | 必填 | 本次日志、截图、报告及独立存档目录，使用工作区 `tmp` 下的新目录 |
| `-Player` | 当前工作树 Debug Player | 指定窗口执行器 |
| `-Cli` | 自动选择 Release / Debug | 覆盖准备阶段执行器 |
| `-SampleGame` | `LM_SAMPLE_GAME` | 样例 Game.exe 或其目录 |
| `-OfficialDirectory` | `LM_OFFICIAL_DIR` | 含 `mes-control/runimage` 的目录 |
| `-Filter` | `*` | 场景文件名通配符，不含 `.json`；默认全部 18 个 |
| `-PrepareWallSeconds` | `1800` | 每条 CLI 重放的墙钟上限，与 Player 无关 |
| `-PrepareConcurrency` | `2` | 准备阶段并发上限；内存较紧时可设为 1 |
| `-WallSeconds` | `180` | 每个 Player 阶段的墙钟上限，虚拟时间取场景 JSON 的 `timeoutMs` |
| `-CacheDirectory` | 工作区 `tmp/p6-play/scenario-cache-v1` | 默认由 git common directory 定位，位于工作树外 |
| `-ForcePrepare` | 关闭 | 跳过缓存读取，重新重放并发布新的完整缓存代次 |
| `-Coverage` | 关闭 | 为 Player 报告增加覆盖；准备阶段始终记录覆盖 |

缓存键含：规范化路线 JSON（对象字段排序，数组顺序保留）、`prepareUntil`、固定 trace 参数、CLI
完整输出目录的逐文件 SHA-256，以及游戏入口和整个游戏目录的逐文件 SHA-256。因此只改变
`LiveMaker.Core.dll`、分卷、散文件覆盖或路线选择，也会失效；**不会只检查 apphost EXE 或时间戳**。
游戏与 CLI 在每次套件运行时重新计算内容哈希；准备执行使用本次复制的路线快照，发布前再次核对输入。

仅退出成功、路线完成、无 VM 异常/语义 unimpl 且存在 `save.dat` 的准备结果可发布。先写完整的独立
代次目录，再原子切换 `manifest.json`；缓存读取核验全部产物的内容哈希。中断、缺文件、损坏的存档
或 manifest 均视为未命中。强制重放失败会令本次场景失败，并保留原有成功缓存。缓存目录可整体删除后
重建；旧代次保留以保证并行套件读取期间不会被替换，所有这些产物仅在 `tmp` 下。

`suite.json` 保持场景结果数组；新增每场景 `Preparation`（生成/命中、缓存键、原报告来源）与
`preparation.json`。`timing.json` 单独记录整套、准备和 Player 耗时、实际 CLI/哈希、预算、并发与命中数。
命中的 `Preparation.WallMs=0` 表示未执行 CLI；验证和复制开销仍计入整套 `PreparationWallMs`。
缓存中的原始重放报告保留其原始耗时，不能当成本次命中的执行耗时。本机整套预计冷缓存约 10–15 分钟、
热缓存约 4–6 分钟，其他任务会影响墙钟；这与每阶段 timeout 上限不是同一指标。

```powershell
Get-Help ./build/run-scenarios.ps1 -Full
# Default cold/hot runs use identical arguments and different evidence directories.
pwsh -NoProfile -File build/run-scenarios.ps1 -OutputDirectory "$ws\tmp\p6-play\scenarios-cache-cold"
pwsh -NoProfile -File build/run-scenarios.ps1 -OutputDirectory "$ws\tmp\p6-play\scenarios-cache-hot"
# Force a new replay when investigating preparation behavior.
./build/run-scenarios.ps1 -OutputDirectory "$ws\tmp\p6-play\scenarios-forced" -ForcePrepare
```

缓存回归检查由 `build/test-scenario-preparation.ps1 -OutputDirectory <新的 tmp 目录>` 执行：
覆盖 DLL 内容变化但时间/长度相同、游戏覆盖/分卷/删除、JSON 顺序稳定性、路线快照变化、强制重放、
损坏/中断缓存拒用、失败不覆盖成功结果和 Player 副本隔离，共 23 项通过。另用真实官方路线验证强制
短预算失败：本次正确失败、未执行 Player、没有替换成功缓存。六条并行准备的检查点指令数/虚拟时间
与原 fresh 报告完全一致，见 `parallel-preparation-comparison.json`。

#### 默认命令的冷 / 热验收（2026-11-14）

两次均只传 `-OutputDirectory`，使用 `pwsh -NoProfile -File build/run-scenarios.ps1`，未传 CLI、并发、
缓存或时间预算覆盖参数。资源环境变量按上例设置，并提供 SoundFont 与外部媒体路径；冷缓存开始时默认
缓存目录尚不存在，且与 GPU / SoundFont / 外部媒体全量测试并行执行。实际自动选择 Release CLI。

| 执行 | 整套进程墙钟秒 | 准备阶段秒 | Player 阶段秒 | 缓存命中 / 新生成 | 结果 |
|---|---:|---:|---:|---:|---|
| 冷缓存 | 717.997 | 398.976 | 318.197 | 0 / 6 | 18/18，零 watchdog |
| 热缓存 | 317.251 | 2.591 | 313.993 | 6 / 0 | 18/18，零 watchdog |

整套墙钟包含启动新 PowerShell 的开销，阶段耗时来自脚本内 `timing.json`。相比本次冷缓存，热缓存整套
耗时减少约 55.8%。协调者旧版仅四个样例结局就需 1,036 秒；本次冷缓存的全部 18 个场景已缩短至约
12 分钟，热缓存约 5 分 17 秒。负载不同，不将这些墙钟差值解释成 VM 指令执行速度的固定提升。

证据位于 `tmp/p6-play/`：`scenarios-cache-{cold,hot}/suite.json`、各自 `timing.json`、
`scenarios-cache-{cold,hot}-wall.json`；缓存检查为 `preparation-checks-snapshots/checks.json`（23 项），
强制失败检查为 `cache-forced-failure-check.json`。Debug / Release 构建均零警告、零错误，日志为
`build-scenario-cache-{debug,release}.log`；全量测试 **939/939 通过、零跳过**，见 `test-scenario-cache.log`。
该轮设置 `LM_SAMPLE_GAME`、`LM_OFFICIAL_DIR`、`LM_SAMPLE_EXTRACT`、`LM_GPU_TESTS=1`、`LM_SOUNDFONT`，
以及 `LM_FFMPEG=tmp/p6-media/ffmpeg/ffmpeg-master-latest-win64-lgpl-shared/bin/ffmpeg.exe`、
`LM_TEST_MEDIA=tmp/p6-media/media`（运行时均为工作区内绝对路径）。

## 2. 静态发现与结局条件

`script-map` 枚举整个 VFS 的 LSB/LSC，生成每个脚本的指令、页段、事件以及 `graph.tsv`。
脚本图用于寻找出口与分支；只有实际覆盖和永久变量才能证明路线已触达。

```powershell
$cli = './src/LiveMaker.Cli/bin/Release/net10.0/lmplayer.exe'
& $cli script-map $env:LM_SAMPLE_GAME "$ws\tmp\p6-play\sample-map" --show-text
& $cli script-map "$env:LM_OFFICIAL_DIR\mes-control\runimage" "$ws\tmp\p6-play\official-map" --show-text
```

### 官方 mes-control

| 分支 | 正常玩家前提 | 脚本证据 |
|---|---|---|
| 短结局 | 学校接受传单→商店街物色→玩具屋交货拿硬币→神社招募ネルネ→電気街→公園 | `00000048.lsb@39:0..5`；PC35 写 scope-3 `ステータス１回目クリア=TRUE` |
| 长结局 | 正常完成短结局后开始第二周目；重走上述前提，公园选择新解锁的「もうちょっと公園で休む」 | `00000048.lsb@43:0..55`；PC78 播放 `エンディング.lcm`，结束后回标题 |

`official-short.json` 从空白 Status 完成短结局。
`official-long.json` 从空白 Status 先完成短结局，再进入第二周目完成长结局，观察永久标志与新选项。
不能直接给 `１回目クリア` 赋值，也不能依靠资源目录附带的已通关 Status。

### 样例

四个主结局的汇合脚本为 `000030CF.lsb`：

| 结局 | 分支条件 | 结局标记 |
|---|---|---|
| 真结局 | PC385：聖性≥90，选「自分がデメアになる」 | PC422 `シナリオ=150`；PC425 scope-3 `シーン回想A[51]>=10` |
| 普通结局 | PC386：选「答えられない」 | PC436 `シナリオ=120`；PC439 `シーン回想A[50]>=10` |
| 堕落结局 | PC387：聖性≤40，选「拒否して戦う」；リィン战 PC589 `結果>=1` | PC616 结局提示及 `シーン回想A[52]` |
| 生贄结局 | 同一拒绝分支，リィン战失败 | PC659 `シーン回想A[53]>=10` |

另有 `00002814.lsb` 中「ここで眠る(ゲームオーバー)」→PC687 重置，及
`00002FC3.lsb` 最终 BOSS 战败后调用 `0000395F.lsb`「神魔再誕」→PC820 重置。
后者已用合法战败检查点续跑到标题：`sample-gameover-boss.json`，新增 41,240 指令、3,760ms、
1.105s Update，`シーン回想A[54]=10`。诊断路线位于 `build/routes/diagnostics/`，不计入 fresh 主结局并集。
冰眠分支只有静态入口证据，尚未满足监禁/诅咒相关前提并完整验证。大量其他失败/支线也未穷尽；
本次“全部”指上表四个主结局与官方两个主结局，静态页段总数不等于结局数量。

## 3. 已取得的官方通关证据

正式空白重放：`tmp/p6-play/official-final/suite.json`。

| 路线 | 指令数 | 虚拟时间 ms | Update 秒 | 进程墙钟 ms | 显示次数 | 唯一页段 |
|---|---:|---:|---:|---:|---:|---:|
| official-short | 87,873 | 48,032 | 2.27 | 2,835 | 278 | 272/364 |
| official-long（含第一周目） | 221,034 | 140,640 | 5.46 | 6,071 | 606 | 328/364 |

每条路线均正常回到标题，零 VM 异常、零 unimpl。墙钟包含启动/报告；coverage 中的
`ElapsedSeconds` 只计 VM 更新循环，两种耗时不可混用。

检查点：slot1 为进入電気街；slot10 为短结局起点；slot11 为永久解锁已写入；slot12 为短结局后标题；
slot13 为第二周目解锁选项；slot20/21 为长结局首/末页；slot22 为片尾开始；slot23 为最终标题。

隐藏窗口场景 `official-ending-short.json` / `official-ending-long.json` 从运行时生成的 slot10/20
恢复，验证结局卡、片尾、回到标题和回想/CG 可用。P6-MIDI 合并后重跑结果为 0 退出码、无 watchdog；
截图在 `scenarios-final/official-ending-{short,long}/`。长片尾含消息框隐藏的 `WAIT 0 CLICK`，
场景等待 `キャラ.PR_PLAYING=FALSE` 后发送 Enter，不能仅点击不可见消息框。

## 4. 样例完整通关与章节检查点

普通结局路线为 `build/routes/sample-normal.json`。所有推进均由合法菜单操作完成：
初始神殿→聖域→世界→游戏设置 Very Easy→妖精の丘→港町ウェルストン（休息/魔女职业）→盗賊街道→
聖都パラント→山脈地下南/中央/北→精霊神殿参道→内部。

- 难度菜单 `00000C41.lsb PC1458` 将 `システム設定[16]` 设为 50；
  `0000146E.lsb PC55..73` 用它缩放敌方能力。
- 技能菜单 `00000119.lsb PC494..499` 要求 MP≥3 且 `主人公状態[2]<=19` 才能使用 Flame。
  技能前的 `■` 表示可用，`□` 表示不可用；路线只选可用技能。
- 低 HP 时保留 MP 供 Recovery，不能每积累 3MP 就消耗在 Flame 上。
- 南洞的返回路线必须经过节点 11，PC432 才使节点 12 可达。漏掉 11 会反复选择 10，
  只增加战斗与覆盖，不能说明剧情有进展。
- 早期 `sample-35.json`、`sample-54.json`、`sample-55.json` 等是研究续跑，分别用于定位内部、
  最终 BOSS 与普通结局；它们的指令数和累计显示数不用于下表正式统计。

### 四结局 fresh 验收

证据目录依次为 `sample-{normal,true,corrupt,sacrifice}-final/`；每个 `suite.json` 指向完整
`coverage.json`、路线事件和章节存档。四条均正常返回标题，零 VM 异常、零 cmd/func/event unimpl。

| 结局 | 指令数 | 虚拟时间 ms | Update 秒 | 进程墙钟 ms | 显示次数 | 唯一页段 | 脚本 |
|---|---:|---:|---:|---:|---:|---:|---:|
| 普通 | 31,100,442 | 1,596,416 | 114.355 | 116,093 | 5,320 | 2,000/9,279 | 117/261 |
| 真 | 36,665,721 | 1,883,552 | 287.877 | 290,808 | 6,380 | 2,057/9,279 | 118/261 |
| 堕落 | 44,499,694 | 2,265,504 | 162.694 | 164,597 | 7,046 | 2,082/9,279 | 117/261 |
| 生贄 | 31,686,570 | 1,625,984 | 286.988 | 290,416 | 5,420 | 1,994/9,279 | 116/261 |

真/生贄的墙钟是在多个研究任务并发时测得，不适合横向比较 VM 性能；虚拟时间与指令数可确定性复现。
生贄最初验收误指定未走到的 PC646；按实际脚本路径更正为 `000030CF.lsb@773:21` 后重新核验原 fresh
报告，保留 `ValidationNote`，没有篡改执行覆盖或重新标记失败剧情为成功。

| 返回标题后的永久标志 | `[50]` 普通 | `[51]` 真 | `[52]` 堕落 | `[53]` 生贄 |
|---|---:|---:|---:|---:|
| 普通 fresh | 10 | 0 | 0 | 0 |
| 真 fresh | 0 | 10 | 0 | 0 |
| 堕落 fresh | 0 | 0 | 1 | 0 |
| 生贄 fresh | 0 | 0 | 0 | 10 |

标志都是 scope-3 `シーン回想A`。堕落脚本首次写 1，不能错误要求 10；回想脚本
`0000345A.lsb PC138..153` 用 ≥1 显示相应结局条目。最终标题的剧情变量已重置，永久标志仍保留。
最后分支检查点的实际聖性分别为普通 15、真 92、堕落 15、生贄 15，与选项门槛一致。

通用前缀还包括拾取港町地图的钱袋、在神殿内部前回城购买长剑/小盾/靴子/药草。
路线生成器 `build/new-sample-routes.ps1` 在相同前缀上添加可审阅的合法分支操作：
真结局通过教会教育服务提高聖性，并在每日服务上限后住宿；生贄分支对リィン采用防御。
堕落分支先购买开锁器和额外药草，在内部法师房间防御以习得 Ice Edge，再正常战胜法师取得第一瓶
Elixir，调查教团房间取得第二瓶。リィン火焰免疫，冰技有效；MP<5 或 HP≤60% 时用 Elixir，
其余用药草/恢复术补血。最终 BOSS 二阶段药草阈值为 95%，避免残血承受高伤害。
研究曾暴露 HP 浮点百分比 90%～91% 的路线规则空档，以及在仍有 5MP 时过早使用 Elixir；
修正的是玩家策略条件，没有修改 VM 战斗语义、变量或脚本。生成 JSON 与基础路线均只包含合法玩家输入。

```powershell
./build/new-sample-routes.ps1 -OutputDirectory "$ws\tmp\p6-play\routes"
./build/run-playthroughs.ps1 -RoutesDirectory "$ws\tmp\p6-play\routes" -Filter 'sample-*' `
  -OutputDirectory "$ws\tmp\p6-play\sample-replay" -WallSeconds 600
```

章节槽位：1/2 初始神殿/聖域；3 世界地图；4 妖精丘出口；5 港町旅店；6 盗賊街道；7 聖都入口；
8/9 地下南/中央出口；14 北洞出口；15 神殿入口；16 最终聖域入口；17 回城整备；18 最终池；19 BOSS 入口；
29 生命之火入口；20 最后结局对话；21 结局解锁；22 返回标题；真结局另有24（聖性≥90），
堕落另有25（冰技）、26（第一瓶 Elixir）、27（第二瓶 Elixir）。
菜单动作的槽位可能包含尚未结束的确认回调，恢复后仍可见原菜单；研究 `--route-after` 应以实际消费步骤为准。
结局隐藏场景使用页段/变量等待检查点，避免把菜单动画中的表面状态当成已完成剧情。
回想列表超过一屏，场景在 `【ストーリー/NPC】` 内发送两次 PageDown，再检查对应结局条目实际可见，
并在全新进程复验。初次直接等待屏外条目超时属于场景输入不足；加入滚动后按同一检查点复核。
复核前比较准备报告的 slot21 指令数/虚拟时间与 fresh 正式报告完全一致，原失败报告保留在
`scenarios-final/sample-ending-*/`，最终窗口复核输出单独保存于 `scenarios-ending-acceptance/`。

普通路线主要章节的累计检查点如下；所有槽位的时间、指令、栈和 watches 见 `formal-coverage.json`：

| 槽 | 章节 | 累计指令 | 虚拟时间 ms |
|---:|---|---:|---:|
| 3 | 世界地图 | 710,891 | 43,984 |
| 5 | 港町旅店 | 3,753,727 | 201,744 |
| 7 | 聖都入口 | 4,630,692 | 247,568 |
| 9 | 地下中央出口 | 6,600,954 | 348,528 |
| 15 | 神殿内部入口 | 26,940,819 | 1,380,464 |
| 17 | 回城整备 | 27,114,967 | 1,390,144 |
| 19 | 最终 BOSS | 28,692,211 | 1,470,864 |
| 20 | 最后分支 | 30,972,953 | 1,587,632 |
| 21 | 结局解锁 | 31,011,804 | 1,589,968 |
| 22 | 返回标题 | 31,100,442 | 1,596,416 |

## 5. 覆盖率与判定方法

页段键是 `脚本@TextIns指令:页号`。对各条正式路线的
`Coverage.PageSegments.Executed.Keys` 做集合并集，与同一资源的 `Available.Keys` 比较。
`DisplayedPages` 包括重复显示，研究续档也保留此前累计页数；使用 `NewPages` 计算本次新增显示。
脚本、编译函数、文本函数和文本事件各自报告，不能用“未覆盖”冒充“未实现”。

正式六条路线的汇总为 `formal-coverage.json`：官方并集 **328/364 页段、31/81 脚本**；
样例并集 **2,203/9,279 页段、119/261 脚本**。覆盖并集只包括完整 fresh 报告，排除研究续档、
Game Over 补测和回想重放。大量职业、失败、支线内容未覆盖；主结局通过不表示全内容覆盖。

```powershell
$reports = 'official-final','sample-normal-final','sample-true-final','sample-corrupt-final','sample-sacrifice-final' |
  ForEach-Object { (Get-Content "$ws\tmp\p6-play\$_\suite.json" -Raw | ConvertFrom-Json).Report }
./build/summarize-playthroughs.ps1 -Reports $reports -Output "$ws\tmp\p6-play\formal-coverage.json"
```

### 资源诊断

官方零 unimpl；样例普通/真/生贄各有 7 种、堕落有 9 种 `unimpl:resource`，不能笼统写“零 unimpl”。
它们是未能解析的资源请求，首次报告位置如下；每路线次数保留在汇总的 `ResourceDiagnostics`。
命令/函数/事件 unimpl 与 VM 异常均为零；这些资源差异仍需 PLAY-M2 同页原版对照。

| 资源请求（相对 VFS） | 首次脚本/PC |
|---|---|
| `runimage\グラフィック\キャラ\ダミー.gal` | `00000537/306` |
| `グラフィック\キャラ\コマンド\0.gal` | `00000007/1044` |
| `グラフィック\キャラ\コマンド\1.gal`（仅堕落） | `00000007/1044` |
| `グラフィック\キャラ\コマンド\5.gal` | `00000007/1044` |
| `グラフィック\キャラ\コマンド\6.gal`（仅堕落） | `00000007/1044` |
| `グラフィック\キャラ\立ち\表情\立ち【顔色】ダミー.gal` | `00000537/301` |
| `グラフィック\キャラ\立ち\拘束\立ち【男手】乳首.gal` | `000000FD/95` |
| `グラフィック\キャラ\立ち\拘束\立ち【男手】口.gal` | `000000FD/95` |
| `グラフィック\キャラ\前\拘束\前【男手】くぱあ.gal` | `000000FD/95` |

基线的固定首项策略会停留在初始锁门循环；600 万指令属于执行一致性基线，并非通关证据。
比较时必须保持 `--click-ms 50`、16ms 帧、固定种子及普通文本时序一致，不能与 `--fast` 混比。
完整错误列表、停点/栈及资源通知保留在各份 coverage JSON。

合并 P6-MIDI 后以相同参数重跑，`baseline-comparison-midi.json` 的 11 项比较全部为 true：
6,000,000 指令、426,464ms、556 次显示、546 次选择、`00000BD1.lsb PC662` 停点以及完整覆盖、
栈、异常/unimpl 均一致。不同 `--fast` 配置的探索输出单独保留，不参与一致性结论。

## 6. 回归与工程说明

- 新增 8 个 PlayRoute 测试：未知选择严格失败、禁用项排除、规则不消耗顺序步骤、接受动作后保存、
  只读数组观察、不求值注入、超时失败、无效动作/歧义配置拒绝。
- JSON 配置使用可写属性，兼容 .NET 10 源生成反序列化的缺省值；未知字段拒绝，避免拼写错误静默降级。
- `AutoInput` 对负选择返回“不操作”，使严格路线能拒绝菜单。此为自动输入 API 约定，未改变游戏指令语义。
- `prepareRoute/prepareUntil/prepareVariant` 是场景准备元数据，检查点通过正常重放生成，不随仓库分发。
- 已合并 main 的 P6-MEDIA `26d2938`、P6-VISUAL `bc2cb7f`、P6-MIDI `aa53ed4`。
  每次合并后 Debug/Release build 均零警告、零错误。
- 媒体变量 `LM_FFMPEG/LM_TEST_MEDIA` 未设置，相关门控测试按约定跳过。
- P6-MIDI 合并后全量 939 项：资源/GPU/SoundFont 为 926 通过、13 跳过；
  清除全部 `LM_*` 后为 839 通过、100 跳过；两套零失败，最终日志为
  `test-acceptance-{resources,no-resources}.log`。
- 最终构建日志为 `build-final-debug.log`、`build-final-release-retry.log`，均零警告、零错误。
  Release 首次收尾构建与在运行的 CLI 冲突，只有文件占用错误；CLI 退出后重建通过。
- 隐藏窗口场景 **18/18 通过**，汇总 `scenarios-acceptance.json`；包括既有 12 场景、官方两结局、
  样例四结局。样例每个场景均完成结局→标题→可见回想条目，再重启进程复验，共 8 个成功阶段。
  最终样例窗口阶段用 `--no-audio` 静音，所有进程均显式设置双 timeout，并有外层 watchdog。
- 未发现可证明的 VM 指令语义缺陷；本次修正均为路线、检查点准备和验收口径。

## 7. 交由用户的实机验证

### PLAY-M1：Player → 原版 → Player 的章节存档往返

1. 在独立 `tmp/verify-kit/` 目录复制原资源，源目录保持只读。官方使用套件生成的
   `official-mes-control/native`，脚本版本和 PC 必须与重放资源一致。
2. 从空白路线生成的 saves 复制 `save.dat`，保留输入 SHA-256。先测官方 slot10、20、23，
   再测样例中章/最终分支检查点；每个测试使用单独目录。
3. 用户运行原版并从菜单加载该槽，记录是否识别槽位、恢复页段/背景、是否能继续点击到下一菜单。
   官方 slot23 应回标题并保留第二周目解锁；不能只凭槽位缩略图可见判定互通。
4. 原版在下一稳定页重新保存到新槽，正常退出；收集 `save.dat`、输入副本、日志、错误窗口和截图。
5. 在本项目隐藏 Player 中读回原版新槽，检查相同剧情分支、永久标志、下一个菜单和可继续操作性。
   每次启动显式传 `--timeout-ms 180000 --wall-timeout-ms 240000`。

预期区分：原版完全拒读 / 识别但续行错位 / 主剧情正确但动画音频有差异 / 双向剧情与永久标志均正确。
本机只验证了本项目 CLI→Player 的精确续行，不把它称作原版反向互通通过。

### PLAY-M2：结局片尾及永久解锁的原版对照

用户在上述独立副本读取结局前检查点，完成最后选择并看完整片尾，回标题后重启进程。
记录片尾是否需要按键、回想/CG是否仍解锁、第二周目选项是否出现。采集同一逻辑页的截图及
`save.dat` Status，用 `verify-compare` 导出变量；视觉差异按同页配对，不按进程启动毫秒配对。

## 8. 来源与可信度

结局条件和菜单门槛来自该版本实际 LSB/官方 LSC；路线结果来自本项目执行报告。
公开攻略仅用于定位线索，最终条件逐一回到脚本核实：
[攻略线索 A](https://satoshi-game.com/game-princess-sacrifice-princess-feena-strategy/)、
[攻略线索 B](https://nemunemugame.com/kouryakuprincesssacrifice/)。未使用 IDA 或原版动态实验。
