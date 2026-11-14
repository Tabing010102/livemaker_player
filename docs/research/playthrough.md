# P6-PLAY：确定性玩家路线与结局验证

核实日期：2026-11-14。范围：样例 `G-RJ124341-Ver1.07/Game.exe`（LSB v117）与官方
`mes-control/runimage`。执行器为本项目 CLI / 隐藏 Player。原版运行、反向存档互通和画面对照
交给用户操作的实机套件；本文 §7 给出实验设计。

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
dotnet build -c Release --no-restore -m:1
./build/run-playthroughs.ps1 -OutputDirectory "$ws\tmp\p6-play\official-replay"
./build/run-scenarios.ps1 -OutputDirectory "$ws\tmp\p6-play\window-replay" -Coverage
```

`run-playthroughs.ps1` 默认只选已验收的 `official-*`；每条路线独立创建保存目录，检查退出码、
路线完成、结局页段、VM 异常及 cmd/func/event unimpl。`run-scenarios.ps1` 对带 `prepareRoute`
的场景先正常重放生成存档，再启动隐藏 Player，每次显式设置虚拟时间和真实时间两种 timeout，
外层另有进程 watchdog。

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
`00002FC3.lsb` 最终 BOSS 战败后「神魔再誕」→PC820 重置。这些应作为额外 Game Over 分支记录，
不能用它们代替四个主结局。完整游戏还有大量失败/支线场景；静态页段总数不等于结局数量。

## 3. 已取得的官方通关证据

合并 P6-MEDIA 后的空白重放：`tmp/p6-play/official-merged/suite.json`。

| 路线 | 指令数 | 虚拟时间 ms | 进程墙钟 ms | 唯一页段 |
|---|---:|---:|---:|---:|
| official-short | 87,873 | 48,032 | 2,764 | 272/364 |
| official-long（含第一周目） | 221,034 | 140,640 | 5,043 | 328/364 |

每条路线均正常回到标题，零 VM 异常、零 unimpl。墙钟包含启动/报告；coverage 中的
`ElapsedSeconds` 只计 VM 更新循环，两种耗时不可混用。

检查点：slot1 为进入電気街；slot10 为短结局起点；slot11 为永久解锁已写入；slot12 为短结局后标题；
slot13 为第二周目解锁选项；slot20/21 为长结局首/末页；slot22 为片尾开始；slot23 为最终标题。

隐藏窗口场景 `official-ending-short.json` / `official-ending-long.json` 从运行时生成的 slot10/20
恢复，验证结局卡、片尾、回到标题和回想/CG 可用。P6-VISUAL 合并后重跑结果为 0 退出码、无 watchdog；
截图在 `scenarios-visual/official-ending-{short,long}/`。长片尾含消息框隐藏的 `WAIT 0 CLICK`，
场景等待 `キャラ.PR_PLAYING=FALSE` 后发送 Enter，不能仅点击不可见消息框。

## 4. 样例路线研究记录

研究路线为 `build/routes/sample-progress.json`，当前只作为研究入口。所有推进均由合法菜单操作完成：
初始神殿→聖域→世界→游戏设置 Very Easy→妖精の丘→港町ウェルストン（休息/魔女职业）→盗賊街道→
聖都パラント→山脈地下南/中央/北→精霊神殿参道→内部。

- 难度菜单 `00000C41.lsb PC1458` 将 `システム設定[16]` 设为 50；
  `0000146E.lsb PC55..73` 用它缩放敌方能力。
- 技能菜单 `00000119.lsb PC494..499` 要求 MP≥3 且 `主人公状態[2]<=19` 才能使用 Flame。
  技能前的 `■` 表示可用，`□` 表示不可用；路线只选可用技能。
- 低 HP 时保留 MP 供 Recovery，不能每积累 3MP 就消耗在 Flame 上。
- 南洞的返回路线必须经过节点 11，PC432 才使节点 12 可达。漏掉 11 会反复选择 10，
  只增加战斗与覆盖，不能说明剧情有进展。
- `sample-35.json` 已到内部（本次 6,459,713 指令、328,400ms、959 新显示页），
  这属于续跑数据，不是从开局累计的正式通关数据。

`sample-54.json` 击败最终 BOSS 进入生命之火；`sample-55.json` 完成普通结局、周回菜单及返回标题。
后段研究的关键改进是通过装备菜单装上精霊石、购买并装备长剑，以及买药草补给。
这些是正常游戏操作，未更改脚本或变量。样例四结局的静态条件已确认；正式完成状态、单次 fresh
数据与覆盖并集以最终验收表为准。

## 5. 覆盖率与判定方法

页段键是 `脚本@TextIns指令:页号`。对各条正式路线的
`Coverage.PageSegments.Executed.Keys` 做集合并集，与同一资源的 `Available.Keys` 比较。
`DisplayedPages` 包括重复显示，研究续档也保留此前累计页数；使用 `NewPages` 计算本次新增显示。
脚本、编译函数、文本函数和文本事件各自报告，不能用“未覆盖”冒充“未实现”。

基线的固定首项策略会停留在初始锁门循环；600 万指令属于执行一致性基线，并非通关证据。
比较时必须保持 `--click-ms 50`、16ms 帧、固定种子及普通文本时序一致，不能与 `--fast` 混比。
完整错误列表、停点/栈及资源通知保留在各份 coverage JSON。

合并 P6-VISUAL 后以相同参数重跑，`baseline-comparison-normal.json` 的 11 项比较全部为 true：
6,000,000 指令、426,464ms、556 次显示、546 次选择、`00000BD1.lsb PC662` 停点以及完整覆盖、
栈、异常/unimpl 均一致。不同 `--fast` 配置的探索输出单独保留，不参与一致性结论。

## 6. 回归与工程说明

- 新增 8 个 PlayRoute 测试：未知选择严格失败、禁用项排除、规则不消耗顺序步骤、接受动作后保存、
  只读数组观察、不求值注入、超时失败、无效动作/歧义配置拒绝。
- JSON 配置使用可写属性，兼容 .NET 10 源生成反序列化的缺省值；未知字段拒绝，避免拼写错误静默降级。
- `AutoInput` 对负选择返回“不操作”，使严格路线能拒绝菜单。此为自动输入 API 约定，未改变游戏指令语义。
- `prepareRoute/prepareUntil` 是场景准备元数据，检查点通过正常重放生成，不随仓库分发。
- 已合并 main 的 P6-MEDIA `26d2938` 与 P6-VISUAL `bc2cb7f`。合并后 Debug/Release build 均零警告、零错误。
- P6-VISUAL 合并后：资源/GPU/SoundFont 全量 927 项中 914 通过、13 媒体门控跳过；
  完全清除 `LM_*` 后 828 通过、99 资源门控跳过；两套均零失败。媒体变量 `LM_FFMPEG/LM_TEST_MEDIA` 未设置。
- 既有 12 个场景加两个官方结局场景共 14/14 通过，证据 `scenarios-visual/suite.json`。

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
