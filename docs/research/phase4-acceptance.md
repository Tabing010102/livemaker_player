# Phase 4 验收：执行覆盖率、吞吐与深层阻塞

日期：2026-11-14。分支 `p4-acc`，基线 `main dd4a70d`，已合并 `main d17f152`。
本地证据均在工作区 `tmp/p4-acc/`；本文不收录游戏正文、存档或素材。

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
