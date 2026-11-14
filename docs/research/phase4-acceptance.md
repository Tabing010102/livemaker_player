# Phase 4 验收：执行覆盖率、吞吐与深层阻塞

日期：2026-11-14。分支 `p4-acc`，基线 `main dd4a70d`，已合并 `main d17f152`。
本地证据均在工作区 `tmp/p4-acc/`；本文不收录游戏正文、存档或素材。

**续验收 P4-ACC2（基线 `main 84fce65`）见 [§8](#8-p4-acc2逐脚本冒烟与最终验收)。**
§1–7保留前一轮的历史数据和当时结论；本轮证据在工作区 `tmp/p4-acc2/`。

## 1. 结论与验收口径

**“跑完预算、没有 unimpl”不等于跑通游戏。此前 600 万步/158 次显示不能证明覆盖了 158 个不同页段。**
重新测量的固定首项路线只有 **12/9,279** 个源页段：前11段加一扇锁门的提示，其后不断返回同一地图。
本次提供可复现的覆盖率、选择策略、检查点分叉和停止状态，修复了两个实质阻塞及一项旧存档兼容问题。
完整通关与53种指令/81个编译函数的全部动态覆盖仍不能据此宣布通过；下文明确记录已到达范围。
最长续行链为3000万步检查点→2000万步→8000万步；最后显示总计3,492页，仍未观察到剧情结局。
全部有效探索的并集为 **45/53指令、61/81编译函数、1/1源码函数、20/20文本事件、85/261脚本、123/9,279页段（1.33%）**。
官方mes-control并集为 **37/51指令、34/58编译函数、13/13文本事件、35/81脚本、286/364页段（78.57%）**。

### 覆盖率定义

- `trace --coverage <file.json>` 写源生成 JSON，控制台始终有分母/分子摘要。分母直接复用 survey 的脚本分析规则，支持 VFS 的 LSB 及官方 LSC。
- `Commands`：真正执行的非静音指令种类/次数；静态分母仍含文件中的静音及不可达指令。
- `CompiledFunctions` 与 `SourceFunctions` 分开；嵌套 Calc 内的调用计源码，调用 Calc 自身计原入口类型。动态生成的新函数列在 `OutsideSurvey`。
- `TextEvents`：实际派发的非空 ONNOTIFY 载荷首参数；空 END 是批次边界，不能记为事件。`ObjectEvents` 另计 ONIDLE/ONSELECT/ONPLAYEND 等通知。
- `Scripts`：真正执行过指令的脚本；单纯解析/预加载不增加覆盖率。字典值是执行指令次数。
- `PageSegments`：`规范脚本@指令索引:显式段序号`。完成的布局页含至少一个源字符才记“显示过”；自动分页、重看只增加次数，不增加唯一段数。
  这是“触达段”，不是段内全部字符覆盖率；跳过条件字符也不能据此算已显示。
- `Missing` 列出全部未覆盖项；缺指令/函数附最多5个静态来源位置。JSON还保留热指令、栈顶等待帧、栈/参数/条件、活动组件、停止原因及未实现项。
- 不同运行的覆盖并集由本地 `merge_coverage.py` 校验分母集合一致后合并；官方语料与样例游戏分开统计。

## 2. 原有“每页3.8万步、7.4秒”的原因

固定首项选择实际反复执行 `00000B17.lsb:124 [pc=124]`：锁门提示后，PC126检查钥匙物品，PC127跳回地图路径。
地图 `00` 不因不断点击而解锁。原始脚本的分支可在证据 `b17.txt` 核对。

稳定循环的两次提示间隔7,808虚拟毫秒；这是地图重建、事件脚本和输入选择的整个回合，不能当作普通对话页的速度。
小说系统每帧的 ONIDLE 是热指令榜主体；根脚本 `NotUpdate=0` 仍逐轮让出，快速移动虚拟时间不能省掉这些脚本步骤。
采样的等待帧仅统计实际在栈顶被检查的 Wait，不把挂起在事件下面的整段时间归给它。

`--fast` 采用真实 CTRL 键电平、InstantText 和每帧交替按下/释放。脚本的不可跳过等待、动画/声音、NotUpdate全部照常执行。
开头9个布局页从第一到最后：原自动点击约1,440ms；CTRL快进约336ms。增大帧步长到50ms反而把大量脚本让出放大，
轮换路线的首个地图选择从约27秒推迟到84秒；因此默认仍用16ms。

### 自动输入补强

- 固定序号、轮换、种子随机；策略随机数与游戏 Random 独立。`--choice-prefix` 可固定标题等前置选择，随后交给策略。
- `--prefer-choice` 在存在匹配项时优先选其中的可用项，否则仍从全部可用项选；只影响输入，不改剧情变量。
  样例 `^[0-9]+$|オート攻撃` 可避免地图工具栏抢走探索，战斗优先自动攻击。
- 确认动画结束到脚本清理之间，不重复激活同一菜单呈现；否则官方标题在192ms内接连选“开始/继续”会破坏脚本局部变量生命周期。
- 候选按场景创建 Order 选最近者，不能用 Dictionary.Values 的最后一项代表最新弹窗。
- 对屏幕中心覆盖的新按钮发送 press/release/ONNOTIFY，复用控件入口。样例采集骰子依赖全屏按钮回调设置 `キー入力`；
  原先只点击消息框会永远停在 `00000C78.lsb [pc=36]` 的5ms轮询中，budgetHits仍为0。
- 这是有限的无头策略：任意像素命中、拖动、编辑输入、右键关闭和需要连续点击同一菜单的界面仍应交给场景自动化或显式操作。

## 3. 性能证据

采用 Release / net10.0、相同游戏、1,000,000指令预算、16ms帧、50ms点击、InstantText、首项。
基线二进制保存在 `baseline/`，性能优化后且声音语义修复前的运行保持 **34次显示、210,368ms、25,218次派发、367批、停止PC** 一致。

| 指标 | 最终复测基线 | 最终实现（含执行覆盖率及结束全量分析） |
| --- | ---: | ---: |
| 进程外同口径时间 | 12.502s | 9.087s |
| 指令/秒 | 79,989 | 110,045 |
| 显示次数/秒 | 2.72 | 3.74 |
| 唯一源页段 | 12 | 12 |

最终同口径端到端吞吐提升约**37.6%**，证据为`bench-whole-process.json`及两份`bench-*.log`；在本线其它任务结束后顺序运行。
最终实现Update循环为6.927s（144,353指令/s、4.908显示/s），其余含启动/结束分析。
声音语义和输入修复使最终运行多48虚拟毫秒/5次派发，均仍34次显示；纯性能修改阶段的PC/时钟/派发相等证据见上一段。
早期一次基线为17.805s、性能修改后Update为6.545s，两者边界不同且系统缓存不同，不把表面的2.7倍作为最终基准倍率。
长跑有并行GPU测试，墙钟吞吐也不适合与本表直接作倍率比较。

`dotnet-trace 10.0.750501` 的 `dotnet-sampled-thread-time` 栈采样（`baseline.nettrace` / `baseline-profile.txt`）：
资源 `GameFileSystem.Resolve` 约57.52% inclusive，`ResolvePhysicalPath` 54.46%，表达式求值24.12%。
这是含其它托管线程的栈时间比例、且存在包含关系，不应相加为100%。源码表达式原已有4096项缓存，
此样本为5次解析/27次缓存命中，并非“每次重解析”造成瓶颈。

优化内容：按名字筛选目录枚举后仍用 OrdinalIgnoreCase 判等及歧义检查；重用刚解析的资源引用；
归档图像已有尺寸元数据时跳过重复解压；变量按作用域/深度索引并复用左值；常量查询不再为普通变量扫描枚举和类型名。
覆盖层仍实时查找，散文件及 mem/save 仍重读。作用域、数组resize、删帧、旧左值、覆盖层刷新均有测试。

## 4. 缺口修复

1. **无头淡出**：继续推进播放位置；跨越淡出终点只推进到终点并停止，暂停时冻结；重新Play取消旧淡出。
   MovieStop沿用组件删除/等待；不存在音轨的FadeOut为成功空操作，消除 `unimpl:audio fade-out`。
2. **声音自动销毁**：官方手册 `media.html` 明确非循环 AUTOSCRAP结束即销毁，且不发ONPLAYEND。
   缺少该动作使 mes-control 玩具屋 `PLAYSND ... WAIT` 永久卡在 `Exists(SE)`。补齐后轮换运行达到285个不同页段，详见 COMP-ACC-01。
3. **旧checkpoint**：合入P5-L10N后，旧补充条目缺 `LocalizedConsumedControls`，.NET 10源生成把 init 属性赋为null，不能依赖`=[]`初始化。
   恢复端接受缺省空集；测试删除该JSON字段，验证半页续行。文档确认 init 属性缺省保持行为到.NET 11才变更。
4. **输入阻塞**：官方快速双选择、字典顺序误判最新菜单、样例全屏按钮，见上节；均只调整无头输入策略，未改真实Player输入逻辑。

## 5. 运行记录与复现

在 `wt/p4-acc` 构建后，以下路径变量仅作示例；实际每次命令/日志/JSON在证据目录同名前缀下。

```powershell
$game = 'D:\OpenSourceProjects\livemaker_player\exapmle\G-RJ124341-Ver1.07\Game.exe'
$out = 'D:\OpenSourceProjects\livemaker_player\tmp\p4-acc'
$cli = 'src\LiveMaker.Cli\bin\Release\net10.0\lmplayer.exe'
& $cli trace $game --steps 30000000 --time-ms 36000000 --fast `
  --choice-mode random --choice-prefix 0 --seed 123 --prefer-choice '^[0-9]+$' `
  --save-on-exit --save-dir "$out\random123-autoscrap-saves" --coverage "$out\random123-autoscrap.json"
& $cli trace $game --load-slot 0 --save-slot 2 --steps 20000000 --time-ms 36000000 --fast `
  --choice-mode random --seed 123 --prefer-choice '^[0-9]+$|オート攻撃' `
  --save-on-exit --save-dir "$out\random123-autoscrap-saves" --coverage "$out\branch-harvest-fixed.json"
```

从采集按钮卡点的slot0分叉，不重新执行已通过的3000万步；修复后的分支新增515次显示、84个触达源段，slot2继续可供其它种子探索。
`--save-at N` 仍做新VM指纹校验；`--save-on-exit` 用于探索检查点。恢复后的显示总数包含旧存档页数，性能中的`newPages`仅计本次运行。

| 证据 | 步数 | 显示次数 | 指令/编译函数/事件 | 脚本 | 唯一源页段 | 结果 |
| --- | ---: | ---: | --- | ---: | ---: | --- |
| optimized-1m | 1,000,000 | 34 | 35/49/16 | 35 | 12 | 锁门循环 |
| rotate-20m | 20,000,000 | 161 | 36/53/17 | 43 | 26 | 轮换与装备子菜单产生周期 |
| random42-20m | 20,000,000 | 11 | 36/52/14 | 37 | 11 | 文本速度设置界面需要其它输入 |
| random123-autoscrap | 30,000,000 | 179 | 37/50/20 | 56 | 65 | 采集骰子缺少按钮输入，已修 |
| branch-harvest-fixed | 20,000,000 | 694（新增515） | 37/45/19 | 59 | 84 | 继续地图/战斗，预算结束 |
| branch7-80m | 80,000,000 | 3,492（新增2,798） | 36/45/19 | 53 | 75 | 地图/战斗/补给重复，预算结束 |
| translated-6m | 6,000,000 | 188 | 37/50/20 | 60 | 71 | 中文、存读档一致，预算结束 |
| official-autoscrap（轮换） | 1,062,292 | 604 | 37/34/13 | 35 | 285/364 | 返回标题后进入读档菜单，时间预算结束 |
| official-first（首项） | 1,701,811 | 4,278 | 35/29/13 | 25 | 43/364 | 相同商店路线重复，时间预算结束 |

上表各行均0异常、0指令预算疑似循环；不能由此排除正常让出/等待中的输入停滞。
样例未实现清单仅已解释的三类缺图（续档时可能只出现其中两类），官方两次最终运行为空。
样例分母53/81/20/261/9,279；官方51/58/13/81/364。官方没有源码字符串函数调用，0/0不是遗漏计数。

8000万步续行使用slot2的独立副本、seed=7，其余参数与上条分叉相同；289.321s、276,510指令/s、9.671新增显示/s。
停止时根栈为 `00000B17.lsb [next pc=707] → 00000BD1.lsb [next pc=769]`，当前idle在`000000FD.lsb [pc=179]`。
虚拟时间9,846,480ms；这不是解释器不让出的死循环，而是策略继续走到已有地图/补给分支，新增覆盖已非常有限。

另以`--choice-prefix "N,0" --steps 250000 --time-ms 300000 --fast`分别覆盖标题N=1..5的读档、场景回想、系统、密码和退出：
`ui-1..5.json`。读档位使用独立checkpoint副本；确认对话框和密码编辑仍需其它输入。标题退出实际执行Terminate，但不是剧情结局。
读档预览额外出现 `save:__savescr0.gal`：无头ScreenCapture返回null，检查点没有真实帧截图；这是明确的存档缩略图资源诊断，不是新函数缺口。
`sample-union.json`合并上表七条样例运行及五条标题探索；`official-union.json`合并两个官方运行。全部原始计数及缺失来源仍保留在各报告中。

### 中文长跑

```powershell
& $cli trace $game --steps 6000000 --time-ms 36000000 --fast --choice-mode random `
  --choice-prefix 0 --seed 123 --prefer-choice '^[0-9]+$|オート攻撃' --show-text --save-at 100000 `
  --translations 'D:\OpenSourceProjects\livemaker_player\tmp\p5-l10n\translations' --lang zh-Hans `
  --save-dir "$out\translated-saves" --coverage "$out\translated-6m.json"
```

原文与中文均能进入地图、战斗和采集；日志实际含中文。译文诊断stderr为空；第100,000步的新VM存读档指纹相等
（`226985b8c83e07ef794074183c35078c3cc1f653c0a16c0ba382b91810927b63`）。此包只有330个译页，并非全游戏汉化。

## 6. 未覆盖项与后续方向

各报告的 `Missing` / `Missing*Sites` 是完整机器清单。大量未覆盖指令/函数位于保存、读取、历史、系统选项、CG/回想、外部导出等UI分支，
不是自动读一条剧情路线就必然经过。例如OpenUrl/SetWallPaper/ExtractFile成功行为还取决于宿主，计数到调用也不能证明外部效果。
另一些在后续地图、结局和其它场景；随机选择会走回锁门、回装备菜单、退出地图，缺少攻略知识时不能保证收集全部钥匙/战斗条件。

最终缺8种指令：**CallHist、Cinema、Continue、GameLoad、GameSave、MenuClose、Movie、ScrollbarNew**。
历史/滚动条尚未点工具栏，Cinema主要在模板CG/系统窗口分支；Continue主要在选项循环；MenuClose为选择超时/关闭分支。
GameLoad/Save的宿主API已实际续档和校验，但尚未穿过脚本UI确认，因此诚实保留为未覆盖opcode。
Movie唯一静态点是事件脚本的PLAYMOVIE分支，样例没有视频文件，也没有该静态事件载荷，不能要求普通剧情自然触达。

缺20个编译函数：**Abs、AssignTemp、CompareText、CopyArray、CopyFile、CopyMem、CreateObject、DeleteArray、DeleteStack、ExtractFile、
FixStr、GetSelected、IndexOfMenu、Length、OpenUrl、Ord、SetCheck、SetVisible、SetWallPaper、Trim**。
多数是上述UI/保存/回想分支；Abs位于采集的特殊结果，CreateObject在`00000C41/00003257`，ExtractFile在`00002798`，CopyMem在隐藏选项初始化。
OpenUrl/SetWallPaper仅在未见载荷的事件处理分支。逐项最多5个来源见并集JSON；没有把未覆盖误标为未实现。

建议下一步由场景自动化明确驱动系统UI与地图目标，复用本次检查点和完整Missing清单；固定序号或全局轮换不适合该RPG式样例。
没有为凑齐53/81而直接设置剧情变量或跳入未初始化脚本。覆盖率是诊断工具，不是完成功能的自动证明。

## 7. 检查与统一实机验证项

测试：`TraceAcceptanceTests` 覆盖去重页段、函数来源、事件/空END、未执行脚本、策略确定性、变量索引、淡出、声音自动销毁、菜单去重、按钮press/release、旧checkpoint。
样例长跑由`LM_SAMPLE_GAME`门控，限制500,000步/600,000虚拟毫秒，并要求超过锁门循环的12个唯一布局页。
全套资源/GPU/SoundFont测试与无资源测试的最终数字见本节末尾补记。

按统一验证工具安排，本线没有运行原版或桌面自动化。待用户实机验证的最小实验：

1. **确认动画窗口内的重复选择**：使用官方标题预览菜单；记录ONSELECT/ONPLAYEND及脚本调用深度，在首次选择后100/200/500ms再选其它项。
   观察原版是丢弃、顺序排队还是允许重入。当前仅无头去重，不能把它当作原版重入语义已确认；若原版拒绝重入，真实控件入口也应加相同门控。
2. **暂停与淡出时钟**：2秒合成音，500ms时请求1秒淡出，600ms暂停，等待2秒再恢复；日志采PR_INDEX/PR_PLAYING/对象存在性。
   对照“暂停期间淡出冻结”与“淡出继续计时”两种结果；原生单位冲突仍沿用既有音频研究，不凭听感修改VM单位。

以上只需收集进协调者的统一用户运行验证程序；没有新增独立桌面实验要求。

### 最终构建与测试（合并main后）

```powershell
$env:MSBUILDDISABLENODEREUSE = '1'
$env:MSBuildEnableWorkloadResolver = 'false'
dotnet build --no-restore -m:1
dotnet build -c Release --no-restore -m:1
$env:LM_SAMPLE_GAME = 'D:\OpenSourceProjects\livemaker_player\exapmle\G-RJ124341-Ver1.07'
$env:LM_OFFICIAL_DIR = 'D:\OpenSourceProjects\livemaker_player\tmp\official'
$env:LM_SAMPLE_EXTRACT = 'D:\OpenSourceProjects\livemaker_player\tmp\game_pylm'
$env:LM_GPU_TESTS = '1'
$env:LM_SOUNDFONT = 'D:\OpenSourceProjects\livemaker_player\tmp\soundfonts\GeneralUser-GS-1.471.sf2'
$env:LM_TEST_OUTPUT = "$out\test-final-artifacts"
dotnet test --no-build --results-directory "$out\test-final-results"
Remove-Item Env:LM_SAMPLE_GAME,Env:LM_OFFICIAL_DIR,Env:LM_SAMPLE_EXTRACT,Env:LM_GPU_TESTS,Env:LM_SOUNDFONT
dotnet test --no-build --results-directory "$out\test-clean-final-results"
```

- Debug及Release构建：0警告、0错误（`build-final.log` / `build-release-final.log`）。
- 全资源+GPU+SoundFont：**419通过、0失败、0跳过**，5m43s（`test-resources-final.log`）。
- 五个门控变量全部清除：**351通过、68跳过、0失败**（`test-no-resources-final.log`）。
- 一次并行GPU测试未结束就重建导致文件锁重试；待其结束后重建得到上述干净结果。没有修改构建警告策略。
- 本线额外触及Archive的资源读取/查找热点及TextPlayback的旧补充条目兼容；没有单独修改Player呈现/外壳。
  IDA没有新增逆向分析或地标，结束时已保存分配的`livemaker_runtime`数据库。

## 8. P4-ACC2：逐脚本冒烟与最终验收

### 8.1 方法与可复现命令

新增两个独立CLI命令，覆盖率分母、页段身份和事件口径继续沿用§1。

- `trace-smoke`：正常初始化到第一显示页，等事件帧退出后捕获基线。每个目标使用独立VM和基线副本，
  清理旧调用帧变量、结束旧文本播放，再进入目标脚本。支持重复 `--target SCRIPT[:LABEL]` 和 `--param TEXT`。
  默认逐一遍历全部脚本，单目标20万指令/18万虚拟毫秒；报告保留实际异常，退出码1表示至少一项有异常。
- `trace-explore`：只从正常初始化及真实菜单检查点续行；不改剧情变量。默认64个待探索候选，
  以新增脚本100分、源页段10分、指令/函数/事件50分计算增量，优先调度高增量分支，定期轮到最老候选。
  每轮100万步/60万虚拟毫秒，正式预算1800墙钟秒。报告中的 `Curve` 为每轮调度完成后的累计覆盖。
- 两者均每16ms交替按下/释放，保持CTRL。单轮60秒虚拟时间没有新增覆盖为 `coverage-stall`，
  三次整帧预算耗尽为 `suspected-nonyielding-loop`；前者包括等待编辑输入/确认的界面，不直接判为死循环。
- 检查点包含原生状态、VM补充、Status、各保存槽和 `mem:` 数据；恢复不污染另一分支或原游戏存档。
  原有 `trace` 的选项和报告继续可用。

```powershell
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$out = 'D:\OpenSourceProjects\livemaker_player\tmp\p4-acc2'
$game = 'D:\OpenSourceProjects\livemaker_player\exapmle\G-RJ124341-Ver1.07\Game.exe'
$official = 'D:\OpenSourceProjects\livemaker_player\tmp\official\mes-control\runimage'
$cli = 'src\LiveMaker.Cli\bin\Release\net10.0\lmplayer.exe'
& $cli trace-smoke $game --report "$out\sample-smoke-first.json"
& $cli trace-smoke $official --report "$out\official-smoke-first.json"
& $cli trace-explore $game --wall-seconds 1800 --seed 123 `
  --prefer-choice '^[0-9]+$|オート攻撃' --report "$out\explore-30m.json"
```

正式长跑使用Release构建的独立复制目录 `tmp/p4-acc2/explore-bin/`，避免随后构建占用运行中的DLL。
`sample-smoke-extended.json` 对首轮38个指令预算结束的目标各增加到200万步/120万虚拟毫秒，命令在 `extend-smoke.ps1`。
`summarize.py` 验证每个分母字典一致后合并实际执行键；没有把静态测试伪装为真实剧情覆盖。

### 8.2 全脚本结果与故障分流

| 语料/运行 | 目标数 | 完成 | Terminate | 步数上限 | 无新覆盖停滞 | 异常 | 不让出疑似循环 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 样例首轮 | **261/261** | 178 | 1 | 38 | 26 | 17 | 1 |
| 样例延长目标 | 38 | 9 | 0 | 3 | 26 | 0 | 0 |
| mes-control首轮 | **81/81** | 53 | 2 | 0 | 14 | 12 | 0 |

样例首轮310.62s、延长306.19s，官方10.45s。墙钟含并行任务，不能与§3作吞吐倍率比较。
首轮逐一进入成功；样例唯一未记执行的 `シーン回想.lsb` 实际为**零指令脚本**，解析/进入/完成均成功。
因此脚本覆盖率保持260/261，而不是人为给空脚本增加一条执行记录。

合并最新 `main fb3c369` 后再次全量冒烟：样例261项（284.13s）、官方81项（10.31s），
**停止类别、异常目标及单轮覆盖与首轮一致，新增失败0**。报告为 `sample-smoke-fb3c369.json`、`official-smoke-fb3c369.json`。
样例新报告另有12条 `empty-save-thumbnail` 说明，已从Missing分离；官方直接进入中仍有一条普通 `mem:__workscr.gal` 请求缺失，
它不是从原生存档恢复产生，因而按规则保留为资源缺失。

异常的定位与来源：

| 类别 | 样例/官方项数 | 证据与判定 |
| --- | ---: | --- |
| CG/回想回调缺变量 | 6/6 | 两目录的 `サムネイル・マウス処理`、`サムネイル準備`、`メニュー処理`。所缺 `CGモード表示番号/終了`、`シーン回想表示番号/終了`、`抽出回想リスト` 由各自 `■開始` 创建；直接回调没有进入其拥有者。父脚本冒烟无异常，反汇编见 `parent-CG.txt`、`parent-Replay.txt`。 |
| 缺菜单内容/选择参数 | 4/1 | `オプションフォント選択時`先从实际字体菜单PR_TEXT建数组，再按参数1索引；样例另有 `オプション選択時`、`終了選択時`、`選択時`，按参数0在菜单名表查询，空参数得到-1。不是数组边界检查缺陷。 |
| 输入对话框缺参数 | 2/1 | `文字列入力`及样例 `セーブメモ`以 `@ParamCount-4` 创建数组；无参数必为负。补五个参数后全部无异常，详见下文。 |
| 缺拥有者变量 | 4/4 | `メッセージダイアログ/ボタン押下`的yesno由父对话框创建；`選択メニュー/オープン前`的__selstrx由■選択実行创建；隠し選択肢的■ゲームクリア時/■フラグ立て依赖■ゲーム開始時创建的同名数组。见 `parent-Dialog/Choice/Hidden.txt`。 |
| 独立测试入口与旧消息框不匹配 | 1/0 | `00000BC5.lsb`建立独立界面后，原第一场景消息框的idle按旧正文标签解析新状态，报“00000006不在00000001”。其它脚本里没有00000BC5的路径字面量引用；没有据此放宽标签校验。 |

剩余直接跳入异常均有上述可查的前置状态原因。随后追加的真实UI往返暴露REL-01调度缺陷，已修复，见§8.3。
`00000510.lsb`的PC0跳PC3，PC3是Label，PC4无条件跳PC3，且两条都是NotUpdate=1；这是文件自带的无让出循环。
全部其它LSB内未出现该脚本名或同名LSC的字面量引用。保留这条诊断，不改变Jump语义来让测试“通过”。
`coverage-stall`与步数上限项目继续列在逐项JSON中；其中有正常的地图/战斗循环、调用后永久等待的子程序、编辑/系统菜单输入停滞。

参数补齐例（字段结构来自脚本的参数拆分：提示、可取消、`字段名,最小,最大,变量`、水平/垂直位置）：

```powershell
& $cli trace-smoke $game --report "$out\sample-parameters.json" `
  --target 'ノベルシステム\メッセージボックス\文字列入力.lsb' `
  --target 'ノベルシステム\システムメニュー\セーブメモ.lsb' `
  --param smoke --param 1 --param 'Name,0,32,StatusFontName' --param C --param C
```

官方同样参数只跑文字列入力。三项均从数组异常推进到正常等待编辑/确认，记录于 `sample-parameters.json`、`official-parameters.json`。
未实现类别中没有 `cmd/func/event`；额外记录是缺少截图/特定图层文件，以及直接进入选择函数时参数为空造成的 `unnamed:Menu`。
上述首轮早于P5-FIX，保留原诊断数据。合入fb3c369后，恢复时缺少的mem资源记 `restored-transient-missing`，
无对应槽位的模板缩略图记 `empty-save-thumbnail`，均存入 `ResourceNotices`，不再算Missing；CLI trace/冒烟/探索及Player报告均保留该字段。
其它实际缺失文件及直接进入的前置状态问题仍保留，不归入指令实现缺口。

### 8.3 检查点缺陷修复与正式探索

发现并修复一项**诊断检查点**真实缺陷：旧菜单已删除，新菜单复用同名时，保存旧自动选择标记再按名字恢复，
会把新菜单误认成已选择，导致分叉停滞。现在只捕获仍与场景中实例引用相同的菜单/按下按钮。
新增最小回归先在旧实现失败（期望选择1次，实际0次），修复后通过，证据 `checkpoint-regression-red/green.log`。
分支变量/Status/Random/存档/内存资源隔离、两条菜单路径的覆盖并集和显式标签参数也有测试。
终审同时补齐最大合法存档号的隔离：检查点临时槽若碰到已有 `int.MaxValue` 槽，会保留并恢复原条目；
该断言纳入现有隔离回归，避免诊断工具覆盖合法存档。状态条目名按大小写无关规则恢复。

修复前探索保留为 `explore-prefixed.json`，不纳入正式最终并集；正式 `explore-30m.json`从初始化重新运行。
正式探索用时 **1800.72s**（含最后报告），**393轮、365,372,510条指令、476个选择检查点**，
裁剪4,679个候选，结束时仍有61个候选。300轮指令上限、92轮覆盖停滞、1轮墙钟上限；
**0异常、0整帧预算疑似循环、0指令/函数/事件未实现项**。
独立达到48/53指令、66/81编译函数、1/1源码函数、20/20静态事件、159/261脚本、430/9279源页段。

| 墙钟预算点 | 最近已完成轮次时刻 | 轮次 | 指令种类 | 编译函数 | 脚本 | 唯一源页段 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 初始化 | 1.21s | 0 | 32 | 35 | 26 | 1 |
| 1分钟 | 58.13s | 11 | 36 | 50 | 50 | 67 |
| 5分钟 | 295.76s | 59 | 43 | 61 | 89 | 83 |
| 10分钟 | 599.52s | 111 | 45 | 62 | 100 | 84 |
| 15分钟 | 899.52s | 177 | 47 | 66 | 141 | 130 |
| 20分钟 | 1196.91s | 262 | 47 | 66 | 151 | 142 |
| 25分钟 | 1496.27s | 340 | 47 | 66 | 154 | 167 |
| 30分钟 | 1800.00s | 393 | 48 | 66 | 159 | 430 |

`TextEvents.Executed`另含控件ONNOTIFY值`17`，列在OutsideSurvey；原20种静态事件的覆盖仍是20/20，
没有拿这个额外载荷扩大分母命中数。完整曲线保留在JSON，后段新增剧情页证明分叉比一直重复同一地图更有效，
但有限语料库与菜单状态去重仍不能保证通关或探索所有游戏状态。

**REL-01：存读档调度边界修复。** 协调者追加的 `sample-story` UI场景在第36步复现数组越界。
旧存档可在无头模式64ms/95条指令内复现（`rel01-repro.json`）。根因是GameSave执行后立即保存，
把仍活动的保存菜单事件PC36写入slot；AfterLoad回调先删除菜单，返回事件尾部后从已删除sender读空文本，
再执行`SS[7]=S`。这是错误保存时机，不是变量数组或@Result序列化丢失。

IDA确认 `18FBCC`只写请求字段，`1B5323`调用调度器，调度返回后 `1B5364→18DABC`才提交存读档。
修复把CommitSaveRequest移到Update自然出口；假预算截断继续保留请求，显式Wait仍能保存挂起事件。
5项合成回归覆盖事件尾部、预算截断、普通下一行、加载前的持久副作用及挂起局部数组。
真实 `sample-story` **38步全通过**，重新保存后的第8槽能返回标题读取并继续。旧错误中间态槽位需重新保存，未添加游戏专属跳指令修补。
这次修复不改变上述长跑/冒烟的结果：这些运行没有执行GameSave/GameLoad；真实存读档的补充覆盖来自修复后场景。
30分钟长跑是在P5-FIX合入前完成的独立测量；合入 `main fb3c369` 后再次跑全部342脚本、10个场景与两套完整测试。
原始报告按基线保留，不把不同版本/呈现后端的墙钟差异解释成VM性能变化。

### 8.4 静态完整性与28个语义用例

`AppendixAcceptanceTests`独立列出附录A清单，并逐项执行：**53指令、81编译函数+DBDirectGetStr**，
要求无异常、存在相应执行计数且没有 `unimpl:cmd/func/event`。没有新增另一份易与分派脱节的支持标志表。
资源门控的静态普查测试要求样例的53/81/1与该清单一致，20种事件在实际 `イベント.lsb` 中有处理分支常量。
42种官方模板事件均以带END的实际TpWord载荷经过ONNOTIFY，核对名称/参数和空缺口清单；事件仍由游戏脚本处理。

另外**28个独立语义用例**覆盖上一轮8指令与20函数：

| 指令组 | 断言 |
| --- | --- |
| CallHist | 显示冻结历史，不重放事件、不增加历史 |
| Cinema | 虚拟时钟完成、PLAYING等待解除 |
| Continue | 跳过循环剩余体，执行增量再判断 |
| GameSave / GameLoad | 保存指令之后的续行、槽标题、变量与PC恢复 |
| MenuClose | closing→closed顺序、对象删除 |
| Movie | 无视频源时PLAYING为FALSE、保留资源诊断、继续执行 |
| ScrollbarNew | 控件类型、上下界与VALUE夹取 |

函数包括字节Length/FixStr/Ord、数值Abs、空白Trim/忽略大小写CompareText、AssignTemp写别名、
CopyArray/CopyMem/DeleteArray、DeleteStack、CreateObject、菜单索引/可见/勾选/选中、CopyFile以及三个外部宿主操作。
OpenUrl/SetWallPaper/ExtractFile使用记录宿主核对参数，默认无头宿主不产生外部效果。
依据和Movie缺文件的兼容策略见COMP-ACC2-01；视频解码仍属于Phase 6。

### 8.5 最终覆盖与验收边界

冒烟并集已达到：样例 **49/53指令、70/81编译函数、1/1源码函数、20/20事件、260/261脚本、2415/9279页段（26.03%）**；
官方 **46/51、45/58、0/0、13/13、81/81、301/364页段（82.69%）**。

最终合并前一轮有效trace、本轮正式探索、全脚本冒烟/参数重试及修复后的Player场景：

| 口径 | 指令 | 编译函数 | 源码函数 | 静态事件 | 脚本 | 页段 |
| --- | --- | --- | --- | --- | --- | --- |
| 样例自然路线（trace/检查点/真实UI，不含直接进入） | **51/53** | **69/81** | 1/1 | 20/20 | **167/261** | **442/9279** |
| 样例全部运行并集 | **51/53** | **72/81** | **1/1** | **20/20** | **260/261** | **2662/9279（28.69%）** |
| mes-control全部运行并集 | **47/51** | **45/58** | 0/0 | **13/13** | **81/81** | **301/364（82.69%）** |
| 附录静态/合成实施证据 | **53/53** | **81/81** | **1/1** | **20/20分支、42/42路由** | 不增加游戏执行数 | 不增加剧情页段 |

并集证据分别是 `sample-dynamic-union.json`、`sample-final-union.json`、`official-final-union.json`。
未动态触达的样例指令为 **MenuClose、Movie**：前者是选择超时/关闭路径，后者是无视频资源且无PLAYMOVIE载荷的模板分支。
未动态触达的9函数为 **Abs、CreateObject、DeleteArray、DeleteStack、GetSelected、OpenUrl、Ord、SetVisible、SetWallPaper**。
Abs在采集特殊判定，CreateObject在00000C41/00003257的条件分支；DeleteStack在回想结束，GetSelected/SetVisible在多选状态；
Ord位于确认/校验分支（密码场景只输入再取消）；DeleteArray、OpenUrl、SetWallPaper位于没有相应静态载荷的事件分支。
这11项均有上述语义用例和真实分派测试。页段未覆盖主要是剧情前置条件、分歧和预算限制；空脚本见§8.2。
官方剩余4指令/13函数的逐项清单在最终并集JSON；同样没有把“未覆盖”称为“未实现”。

**验收结论：Phase 4的本轮VM范围验收通过。** “样例所用指令/函数/事件未实现项为空”由静态语料清单、真实分派完整性测试、28项语义测试和运行覆盖共同支持。
真实初始化/检查点路线的有界运行没有观察到VM异常或无让出循环；逐脚本的异常与一个源文件自循环均已逐类解释。
这一结论限定为本轮已验证的VM范围；完整通关、原版存档双向互通和原版画面/设备一致性继续由统一实机验证覆盖。
新增实机最小实验仅Movie缺失源的原版行为（COMP-ACC2-01）；§7的两项实验继续有效。本线未运行原版或使用桌面自动化。

### 8.6 合并与最终检查

已合并 `main fb3c369`，合并提交 `5c09e3d`；解决Player报告追加字段的冲突时同时保留Coverage和ResourceNotices。
完成前再次执行 `git merge main`，返回Already up to date。以下命令均在 `wt/p4-acc2` 执行：

```powershell
dotnet build --no-restore -m:1
dotnet build -c Release --no-restore -m:1
$env:LM_SAMPLE_GAME = 'D:\OpenSourceProjects\livemaker_player\exapmle\G-RJ124341-Ver1.07'
$env:LM_OFFICIAL_DIR = 'D:\OpenSourceProjects\livemaker_player\tmp\official'
$env:LM_SAMPLE_EXTRACT = 'D:\OpenSourceProjects\livemaker_player\tmp\game_pylm'
$env:LM_GPU_TESTS = '1'
$env:LM_SOUNDFONT = 'D:\OpenSourceProjects\livemaker_player\tmp\soundfonts\GeneralUser-GS-1.471.sf2'
$env:LM_TEST_OUTPUT = "$out\test-last-artifacts"
dotnet test --no-build --results-directory "$out\test-last-resources-results"
Remove-Item Env:LM_SAMPLE_GAME,Env:LM_OFFICIAL_DIR,Env:LM_SAMPLE_EXTRACT,Env:LM_GPU_TESTS,Env:LM_SOUNDFONT
$env:LM_TEST_OUTPUT = "$out\test-last-clean-artifacts"
dotnet test --no-build --results-directory "$out\test-last-clean-results"
```

| 最终检查 | 结果 | 证据 |
| --- | --- | --- |
| Debug / Release构建 | **均0警告、0错误** | `build-final.log`、`build-release-final.log` |
| 三资源变量 + GPU + SoundFont | **659通过、0失败、0跳过**，6m29.61s | `test-resources-final.log` |
| 清除五个门控变量 | **585通过、74跳过、0失败**，6.72s | `test-clean-final.log` |
| 原有10个JSON场景 | **10通过、0失败、0 watchdog** | `scenarios-final/suite.json` |

完整性207项（含1项样例门控）、检查点4项、REL-01边界5项均已纳入上述整套结果，28个语义用例是完整性类中的独立Facts。
本线对Player的改动限于 `--coverage` 选项和结果接线，批量脚本增加 `-Coverage`；没有改场景步骤或交互/呈现逻辑。
未改PROGRESS.md、AGENTS.md或plan.md。REL-01的IDA提交边界已补入地标，已保存分配的 `livemaker_runtime` 数据库。

### 8.7 修复后全部Player场景

```powershell
$env:LM_SAMPLE_GAME = Split-Path $game
$env:LM_OFFICIAL_DIR = 'D:\OpenSourceProjects\livemaker_player\tmp\official'
$env:LM_SOUNDFONT = 'D:\OpenSourceProjects\livemaker_player\tmp\soundfonts\GeneralUser-GS-1.471.sf2'
./build/run-scenarios.ps1 -Coverage -OutputDirectory "$out\scenarios-final"
```

合并 `main fb3c369` 后实际运行用Debug输出的独立复制目录 `scenario-fb3c369-bin/`（由 `-Player` 指定），以便并行构建测试。
全部场景 **10/10通过，0异常、0 watchdog**，进程墙钟合计140.43s。`scenarios-final/suite.json`保留逐项退出码。
176ed60基线下的首次10/10通过记录保存在 `scenarios-176ed60/`，最新并集使用fb3c369合并后的重跑。

| 场景 | 步骤数 | 结果 | 独立指令/编译函数覆盖 | 独立源页段 |
| --- | ---: | --- | --- | ---: |
| sample-story | 38 | 通过（REL-01已修） | 44/53、65/81 | 12 |
| sample-toolbar | 29 | 通过 | 34/53、46/81 | 3 |
| sample-settings | 14 | 通过 | 32/53、37/81 | 0 |
| sample-password | 10 | 通过 | 35/53、35/81 | 0 |
| sample-recollection | 6 | 通过 | 36/53、48/81 | 0 |
| official-story | 10 | 通过 | 34/51、27/58 | 29 |
| official-continue | 13 | 通过 | 39/51、31/58 | 1 |
| official-cg | 7 | 通过 | 36/51、31/58 | 0 |
| official-recollection | 7 | 通过 | 36/51、31/58 | 0 |
| official-options | 7 | 通过 | 34/51、31/58 | 0 |

`coverage`使用全VFS静态分母。零页段的UI场景仍实际覆盖控件/函数；标题、密码框文本不冒充剧情TextIns页段。
REL-02–04沿用P5-FIX的修复。最新场景仅样例回想/主流程/工具栏保留三条已证实缺失可选图层的Missing；
样例主流程另有4条 `empty-save-thumbnail`，官方续档另有1条 `restored-transient-missing`，均为独立说明。
其余场景Missing为空，没有未实现指令/函数/事件。本次场景成功不代表原版视觉一致，实机项目沿用 `docs/design/release.md`。
