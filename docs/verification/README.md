# 实机验证套件：生成、复测与判读

**复测已有结果**：在同一套件用 `开始验证.cmd -Only <步骤>`；重做自己已完成的项加 `-Redo <步骤>`。协调者预跑记录只能从协调者入口重做。用户操作说明见[随包说明](../../verification/先读我.txt)。**改了脚本或验证器**：在新目录生成同提交套件，不能把旧存档的 PC、旧进度和新脚本混用。原版只在工作区临时副本运行。

| 任务 | 入口 |
|---|---|
| 生成、对答卷、核截图 | 本文；[答卷模板](results-template.json)是运行器实际加载的文件。 |
| 改步骤、用户输入、录音、反馈 ZIP | [引导与采集合同](guide.md)、[步骤定义](../../verification/guide-steps.json)、[MIDI 步骤](../../verification/guide-midi.json)。 |
| 协调者预跑 / 只跑原版 | [预跑计划](../../verification/coordinator-plan.json)、[无人值守冒烟与判停](native-smoke.md)。 |

## 生成和交付

从仓库根使用 PowerShell 7 和项目 SDK。`$ws` 为工作区，`$kit` 为 `tmp/verify-kit/` 下新的空目录，`$evidence` 为**套件外**本次证据目录。`$runtime` 是样例 EXE 的 VF 前缀，`$modern` 是从官方安装包解出的新版 LivePlayer；`$ffmpeg` 指可生成实验媒体的 LGPL 构建（[生成脚本](../../verification/Generate-KitMedia.ps1)使用 lavfi、drawtext、音视频编码器，不能假定面向播放的发行包具备这些功能）。

验证套件中的 Player 使用与发行包相同的五个 FFmpeg 8.1.3 DLL；`Prepare-Kit.ps1 -FfmpegCacheDirectory` 可覆盖构建缓存。`-Ffmpeg` 仅用于生成输入素材。

```powershell
dotnet build -m:1
pwsh -File verification/Prepare-Kit.ps1 -Output $kit -Runtime $runtime -ModernRuntime $modern `
  -Ffmpeg $ffmpeg -SampleGame $env:LM_SAMPLE_GAME -OfficialDirectory $env:LM_OFFICIAL_DIR
uv run --no-project --with pylivemaker python verification/check-kit.py $kit
uv run --no-project --with pylivemaker python verification/audit-native-lsb.py $kit `
  --sample "$env:LM_SAMPLE_GAME/Game.exe" --output "$evidence/native-audit.json"
pwsh -File verification/Run-Player.ps1 -Kit $kit -Output "$evidence/player"
```

- 生成器复制运行时/`live.dll`/is108 `INSTALL.DAT`、构建 LPB/VF102，合成 LSC 编为 CP932 v117，链接 init/exit 与跨页标签。原版归档与 `loose/` 同一套脚本；正常标题、媒体等使用样例运行时，v113 命名 Cinema 用 modern。官方工程由 LPR 和 81 个 LSC 构建，原始 v138 存档独立输入。`build-info.json`、`kit-manifest.json`、`play-inputs/inputs.json` 记录 SHA 和来源。生成物不入库。
- 独立检查核对 CRC、LSB/属性行/版本、LPB 目录、合成图、依赖和必须的保存终点。以 `cmd.exe` 实际调用生成的 `Start-Verification.cmd -DryRun -IncludeOptional -Output <套件外目录>`（ASCII、CRLF，关闭 stdin），再按需用 `Test-Coordinator.ps1` 演练。DryRun 用隐藏 Player，不启动 LE；答“未观察”不能当实机通过。交付时清掉演练 ZIP 和 work，不复制旧 results。
- 协调者在干净套件用 `pwsh -File "$kit/scripts/Start-Coordinator.ps1" -Kit $kit -RecordAudio`；定向复核可加 `-Only cinema -Redo cinema`。预跑共用 `results/progress.json`，留下 `source=coordinator` 和 `coordinator-summary.json`。用户入口跳过预跑的 completed/failed，失败证据随最后反馈 ZIP 导出；扬声器、MIDI、录音许可仍由用户自己答。用户核心操作约50分钟，加答题约一小时，可中断续做。
- 原版由 LE 启动带 `.le.config` 的副本。在游戏窗口采集而非零大小的 Delphi `TApplication`。原版 LiveLog 为 CP932，`(n)` 是 SourceLine、写在指令执行前；只见尾点或 exit 0 不证明完成。Player 外部 OpenGL 窗口可能截黑，取 `gpu/*.png` 或调试 `shot`；原生 `SaveScreen` 取表/裏的逻辑面，WMP/overlay 可能不在其中。

### 协调者预跑：7项，预计610秒，总截止900秒

| 步骤 ID（预估秒） | 应留的证据 |
|---|---|
| `menu-layout` (12)、`automatic` (285) | 菜单两侧图，标注省宽差异；自动项全部必需槽、图、尾点、变量和分段录音，缺必需证据计失败。 |
| `interop` (35)、`restore` (40) | 空栈48→24 的双向回调；粒子与 Cabinet 35/38 的恢复图。协调者 restore 不依赖真人 Memo 输入。 |
| `cinema` (20)、`focus` (150) | 比较两边的命名值和三组图（原生 v202 可读）；8次离焦/复焦的真实时钟、动作、槽27和录音。 |
| `transient` (68) | 冷/暖日志必须证明实际分支，分别配三张恢复图；缺片对照单独运行。 |

## 实验索引

下表是**实验/槽位**，不是要用户按槽逐个重跑。环境、步骤顺序和前置输入以生成物的 manifest/guide 为准；时钟、随机像素、设备观测要保留实际值。

| 实验、槽位 | 步骤与判读 |
|---|---|
| transitions 10 (P4-F01/F02)；compositing 11 | automatic。仅中心变化的棋盘，按效果编号和25/50/75%相位配中间外采帧，不按启动毫秒。对照 Reverse/diff/空遮罩、alpha 255/256/257/383/510/511、brightness/缩放及 getter。 |
| midi 12；ogg 13；audio-stress 39 (PERF-M2/MEDIA-M1) | automatic/media。合成两处 CC111，记录实际 INDEX/COUNT、循环后音色/延音；OGG 从 COUNT−400ms seek，短读2048帧的听感要回录。压力下记欠载帧，不以时钟代替声音。 |
| save-state 14；interop-load 48→24 (FUNC-1) | 14 保留**非空值栈＋普通 DB**，原版自读负对照。`interop` 正向为嵌套调用但未 Push 的48，原版读48→写24→Player 冷读；回调再 Push/改/Pop，看99→41、DB=73、Timer、媒体与调用深度。保留两代输入和重存副本。 |
| effects 15；particle-modes 34→visual-restore 35 (VIS-M1/M2/M4) | 粒子/Fire/残像，250/500/1000/3000ms 看个数、范围、排空和8/40间隔/寿命。slot34固定250ms，不用终态覆盖。原生与 companion 的恢复分开判，随机图不逐像素硬判。 |
| lpm 16；defaults 17 (P4-C08)；menu-layout | 普通/selected/disabled/空状态与 BGFile；缺省探针22类×18 getter，不能用不完整属性行代默认。主菜单省宽时长标签、20行与滚动条是已知 COMP-MENU-AUTO-01 差异。 |
| input 18；repeat-selection 26；clip-nested 53 | A 拖出/拖回，B 分父框内外点，按事件和原始坐标判；显式 clip 与父几何分开。A/B/A/B 的 down/选择/动画完成顺序与调用深度，不能要求真人毫秒相等。 |
| host 19 (Q4、REL-M1/M3、FUNC-3)；host-functions 41 | 可见 Player，中文 IME 组字/确认/取消、超过16个字、跨100/150/200% DPI、全屏/缩放与 CUR 热点；文件对话框的确认/取消、焦点内外 IME、URL/壁纸恢复需真实设备。 |
| pause-fade 25；focus 27 (REL-M2/FUNC-5) | 暂停中淡出，对照 Exists/INDEX/PLAYING；离焦5s，用只差 LPB Flag3 的两包及 Player project/pause/continue 八次运行，记录时钟/音频/点击反馈。 |
| captions 28 (FIX-VIS-01～03)；transient-save 29→transient-load 30 (FIX-SAVE-01)；movie-missing 31 | 12×26字图、对齐、尾空行、双轴匿名运动与真实官方 CG/样例状态栏。冷/暖 mem 须有正确分支日志和载入/清理/剧情三图；缺片先存槽再建 Movie，看是否弹框、最终对象/PLAYING/END 和5s时限。 |
| db-delete 32 (FUNC-2)；named-cinema 33 (FUNC-4) | 返回值与删除副作用分别看行数/游标/值，原生 FALSE 也可真删除。v113 两实例/两轨；v202 已可解槽，仍比 `vk_named_upper`、运动图案和覆盖前/后/前驱链图。 |
| visual-input 36→memo-restore 42 (VIS-M3/M4) | 原生 MapImg 按 MAPIN/OUT/SELECT、Wave 按回调/计数，不能只看画面。Memo 末行输入与选择，读档后**不操作**，看最早截图与焦点/caret；原版从顶，Player 有匹配附加项恢复原视口，不拿3秒晚图反推冷读。 |
| cabinet-wait 37→cabinet-restore 38 (SF-03) | 150ms Timer 申请保存，另一100ms通知含200ms Wait；看真实保存 PC/队列，回调等2s再 LoadCabinet，记文本/Timer 有无重发。 |
| video 40 / video-wmp 47 (MEDIA-M2) | MPG/AVI 用 DirectShow，WMV 用 WMP；记录暂停、overlay、重播/自然结束和1000ms淡出。仅 DS 用户页点击，WMP 视频区由子窗口接收。完整页 Wait=FALSE 后显式等1300ms；Wait=TRUE 停滞、两后端重复 ONPLAYEND 单列。 |
| midi-listen 43、midi-state 44、midi-restore 45、种子46 (MIDI-M1/M2/M3) | 强制 system、固定音量，比较曲目/显式 CC91/93；3s 中点程序/控制器与长音，分清乐谱空隙/欠载。非默认 MIDI 端口需真实设备、重启 Status。 |
| sample-save (SF-01/02)、PLAY-M1/M2 | 同进程/重启真实 UI 第8槽：50ms采样，地图七项就绪、mem过渡图、首帧不动/Enter/旧菜单坐标。官方10/20/23、样例中章及四结局各用独立种子，经原版 UI 读、在**新槽**重存，Player 读回并推进。标题23应可操作，等待中菜单另有57/原生54对照。普通/真分支前未解锁；堕落/生贄只验证合法解锁后末段及重启保持。种子来自 fresh 重放，选槽只改 VF 键、不改数据。 |
| 官方 CG / 场景回想、样例真结局 F4 | 官方曲目按脚本切 op2→op1，无新录音时不判听感；标题「シーン回想」第三项是13页后自然返回列表，不是正文履历（COMP-STEP4D）。角色显隐看 type8 Idle 与物理活动面，不按角色名硬判。 |
| 其它设备/语料 | PERF-M1 的 60–120 分钟 soak 当前延期；PERF-M3 重启后同缓存测20s首开再复测两次。多 DPI/非默认设备可选；MEDIA-M3 先问有无真实 `.lft`，无则跳过。 |

## 比较、故障与扩展

- 快照：记录两端运行时/脚本的 SHA，配对同一输入槽、剧情位置，保留 `imported-save.dat`。新槽能解析、图正确、能点、能执行至下一存档点是不同判据。用 `verify-compare <原版结果> <Player结果> --slot 24 --kit <游戏上下文> --all-variables --output <新目录>` 导出普通/持久变量、DB、执行位置和图片。比较器按名、深度、Local、同名次数、类型/维度/元素及原始 DB 字节；配对图用 `verify-compare <图1> <图2> --images --output <新目录>`。两个目录同时缺必需项不是相等；退出 0=完整相等，1=差异/缺失，2=用法错。
- 用户结果在 `results/steps/<步骤>/<UTC时间>/` 与 `progress.json`；回传最新的 `验证结果-*.zip`。运行 `uv run --no-project python verification/analyze-feedback.py <zip> --output <目录>`。答案1/2/3/4=一致/略有差异/明显不同或失败/未观察。循环音色、VSync、速度、外部视频唇音和不同 DPI 请按设备实测答；回环包含默认设备的所有声音，某段有电平不能证明具体曲目或尾样本正确。
- 新实验在 `VerificationCatalog.Experiments` 登记稳定 ID/槽/问题/来源/限制，`VerificationScripts` 建页，用 `vk_` 变量、`Capture` 和有 caption 的保存结尾。当前合成直接入口 Call→Wait1200→Terminate、终点保存/恢复留提交间隔；交互有可读标签、对比色和计数。加真人步骤时同步步骤 JSON 与模板。
- 旧包制作过程、首批逐项数值/操作及后续修订留在[原开发指南](../archive/docs/verification/README.md)和[KIT6 交付记录](../archive/docs/verification/kit6.md)；现行范围以上面的步骤定义及生成的 manifest 为准。

### RJ035854：待实机验证

1. 在 2007 原版运行时副本上，用合成项目令字符串数组 `s` 只有1项、`m=7`。先有效读 `s[0]`，再分别在独立脚本用 `Calc m=s[1]` 与 `Continue Ord(s[1])==1` 触发越界，循环限次。每步前后显示不同标记；记录对话框、确认后能到达的标记及 `m`。区分保留旧值、跳过表达式/指令、重入或退出。
2. 用普通交互 Player 运行触发 `Faulted` 的同类合成项目，指定独立存档和含空格/中文的日志路径。记录是否只有一个中英错误框，能否读到行/PC、原因和真实日志路径，是否确认后才退出。隐藏模式已有程序化对照。这两项尚未编入套件；[原始调查](../archive/docs/research/p6-rj035854.md#修后覆盖与实机实验)。
