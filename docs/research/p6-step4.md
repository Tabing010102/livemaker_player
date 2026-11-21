# P6-STEP4 第一轮：真实输入、失败位置和复验

证据根：`tmp/verify-kit/final-c27bb17/results/steps/`、`tmp/coord/feedback-20261121/`；派生数据 `tmp/p6-step4/`。原版日志在**执行前**写行。下列判断没有用隐藏 Player 充当新版原版实测。

对每组先将成品 Verify.exe SHA256 和该次 host.json 比对，再核 VF 前缀。interop、官方和样例是 `Game_runtime.exe`（`6ADBAC5809BF3DECB748DE13F6B2F55764CA7641C42CBB735EEB2CFC1598EF79`）；Cinema 是 `LivePlayer.exe`（`7DF9585A4CE06E5E311354FEA20B8AEC54BDBA3A8654B5906E69C459691A183F`）。[IDA 地标](ida-landmarks.md)按库分列。

| 项 | 旧证据、结论 | 最小复验 |
|---|---|---|
| A：官方 10/20 | PC39/43 挂起 TextIns，旧 `Flag0=0`，原版 10 的日志在 15ms 内从行39过40→34→35→36→47→48进重置。六页短结局最终重置合法，刚读取即跳过不合法。和少一层 caller 是不同缺陷。 | `resume-official` 从新版官方10第0页读回；原版消息 index≥1 才能走 proof；若先到重置或无新槽50则失败。20在人机复测重存第二格。 |
| A：官方 23、样例 corrupt | 23 本来就是标题检查点；旧槽真正的 `0000006D@61` 只在 BaseFrame，原版点击处理走至 `■選択実行(86) Exit`，无 counted caller。corrupt 为 `00000B5C@34`，丢 `000030CF@627`，后来反复执行 `00000B5C(7) Exit TRUE`。这些不是 10 的跳转路径。 | 23 开第二周目；corrupt 看 Exit 后是否回到 caller，记录实走的脚本/PC、新第二格。黑屏和解锁比例不据此宣称修复。 |
| A：样例 normal/true | 正文 `000030CF@321` 非阻塞，normal 的当前 PC322 只有根帧，这是正确层数。旧原版记录 32 轮开始/再生/结束而零正文事件；Mes 有 OnNotify 但 `TpWord+80h=0`，末页 MESEND 未设置 `__メッセージ終了`。两种结局虽能重存，Ctrl 后停在等待。 | `resume-sample` 保留正文、事件和 `終了待ち` Call；只有它返回后行363才跳到新槽50，Ctrl 由宿主按住/释放。 |
| A：中章地图 | 原版画面已显示精霊神殿地图，主线轮询 `■選択実行(84)`。旧 slot15 在选择10之后16ms，确认未完成、`PR_IGNOREMOUSE=1`、`プレビュー選択実行中=1`、没有待发事件。VCL 只恢复三张标志表，失去正在进行的确认动画，不能借它产生 END。 | 新 `sample-mid` 仍是同一合法路线，在选择10**前**保存；UI LOAD 第一格，先点地图/系统按钮，在第八格重存并冷启 LOAD。旧动画中途的任意槽不保证可互通。 |
| A：合成非空 PushVar | 两侧 slot14 均有一项，另有普通 DB。旧 native 四层 caller，旧 Player 三层，且错误地把根 caller 写为 BaseFrame。非空 PushVar 的原生读流和后续 DB 读互不相容。旧错误窗仅证实读档失败，不能确定第一个异常位置。 | `resume-synthetic` 用空栈正控；回调观察 DB=73、值=99、timer 前进，嵌套三次返回后才写24。`resume-push-player` 保留 PushVar/PopVar=41；`resume-push-native` 用同次 automatic 原版保存的14自读。两边若对照不一致须查其它字段，不豁免错误窗。 |
| B1：原版重存→Player | normal/true 第二格原均 `Unknown variable '仲間名前'`。GameLoad 不应遍历回放历史表达式。现在按范围延迟展开，先用缓存，单个失效源变量无字符。两份原槽可继续、定向测试要求看到新页。 | `LM_STEP4_FEEDBACK_KIT` 指旧完整套件；查看 `repro-play-{normal,true}/fixed.log` 和 `FeedbackNativeResaveCanContinueIntoEndingText`。 |
| B2：Cinema | 原 v202 slot33 能逐字节往返，并在 VM 分开恢复、修改和重写两实例。用旧两侧重新比较：完整、29值，差在旧返回帧 1:0 和 `vk_named_upper`（空 : `color.gal`）。before/after/chain 分别 3514/3962/3514 差；每张上方80像素有3194差，余下左右各160/160、128/640、160/160，集中于运动矩形窄边。不是整幅替换或两实例一起被改。尚未证明字体/窄边差的渲染或取样原因。 | `tmp/p6-step4/cinema/report.md` 及 `diff/`；协调者 `-Only cinema`。 |
| C1/C2 | 拖选后无提交帧被当作 `CommitEditText("")`，Edit/Memo 的 `abcdef` 变 `a`，见 `red-c1.log`。原 Memo 空闲图 `00002093.png` 已有槽，溢出图 `00081149.png` 有滑块。 | `visual-input`、`host`：拖选→空帧/预编辑→提交一次；多行滚轮、拖滑块、箭头及翻页，不改变选中文本。原版中文 IME 和桌面观感需人工。 |
| C3/C4/C5 | `repeat_menu` 是 PrevMenu，TOP=70；旧 down 的参数空，原版是菜单局部 x/y。slot18 的 A/B 是 Button，设备日志只有 MOUSEIN/OUT、NOTIFY。快速选 A/B：16870ms END A→DOWN B，旧 A SELECT 于17021ms返回；B 可有 END 而无 SELECT，最后一组 B 释放晚于 A 返回则有 SELECT。 | `-Only input,repeat-selection`；用 slot18/26 的事件次序、坐标和 Sender 判读，不要求毫秒相等。 |
| D | 旧 interop 截图正文 `このセーブデータは使用できません` / `終了します`，host 只有 OK。宿主分开存 Static、绘制文字、按钮和原图；静态/绘制文字无结果才裁正文区做日语 OCR。旧 PNG 上实际 OCR 将 `ブ` 读作 `プ`，明确标记来源，不能当逐字证据。 | `-Only resume-push-player`，对比 `dialogs[].text/textSource/staticTexts/buttons/capture` 和 PNG；不为获得错误窗而改槽。`verification/Test-DialogEvidence.ps1` 可离线复查。 |

### 复建和签收

在本工作树设置 `LM_SAMPLE_GAME`、`LM_SAMPLE_EXTRACT`、`LM_OFFICIAL_DIR` 后 build。用 `verification/Prepare-Kit.ps1 -Runtime <tmp/Game_runtime.exe> -ModernRuntime <tmp/ida_native/LivePlayer.exe> -Ffmpeg <ffmpeg.exe> -ScratchDirectory <tmp/p6-step4/build> -Output <tmp/verify-kit/final-短SHA>` 先生成完整套件。再运行 `verification/Prepare-NativeSmoke.ps1 -SkipBuild -ReferenceKit <完整套件> -ModernRuntime <同前> -ScratchDirectory <tmp/p6-step4/smoke-build>`。两个输出都要求空目录；两者各用 `uv run --with pylivemaker -- python verification/check-kit.py <目录>` 检查。用户 DryRun 在完整套件的副本执行 `scripts/Start-Verification.ps1 -DryRun -IncludeOptional`。

```powershell
& "$smoke/Run-NativeSmoke.ps1" -Only resume-official,resume-sample,resume-synthetic
& "$smoke/Run-NativeSmoke.ps1" -Only resume-push-player,resume-push-native
& "$smoke/Run-NativeSmoke.ps1" -Only input,repeat-selection,visual-input
```

三个正控均从新版种子、直接 GameLoad 起步，要求原版继续、新写终点槽、提交等待、正确 Terminate、exit 0、截图且无意外弹窗；`expectedWait` 或已有槽不能算通过。非空栈两个控制按实际结果记录。常规用户套件继续覆盖完整 UI LOAD/重存/重启链路。
