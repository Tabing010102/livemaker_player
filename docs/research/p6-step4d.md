# 第四轮实机复跑：Memo 冷读与场景回想的终点

## G5：区分读档首帧、焦点和后续操作

`visual-input` 点 Finish 后，由主脚本写槽 36；另一进程执行 `GameLoad 36`，在回调里等待 500 ms 截图，再等待 2500 ms 写槽 42。回调不改 Memo，也不禁用输入。两次回传分别在 `tmp/verify-kit/final-{bdf41d4,f48adef}/results/steps/visual-input/{20261122-080449764,20261122-041617381}/`。以下均按各自的输入比较，不要求两版输入相同的字节。

| 实机运行 | 槽 36 | 刚读档 | 后来 |
|---|---|---|---|
| bdf41d4 Player | `finish` 拥有焦点；正文 4 字＋21 CRLF，caret=anchor=46，ScrollY=200 | 250/500/1000 ms 滑块均在**底部**，Memo 无焦点 | 3 s 滑块在顶部，槽 42 为 `memo` / 4 / 4 / 0 |
| f48adef Player | `finish`；4 字＋16 CRLF，36 / 36 / 182 | 250/500/1000 ms 均到底 | 3 s 在顶部；槽 42 为 `memo` / 12 / 12 / 0，并非两次最后的光标完全相同 |
| 两轮原版 | `memo` 拥有焦点；本轮 16、上轮 12 CRLF；均无 Player 附加项 | `memo-native/captures/00001968.png`、上轮 `00002100.png` 都在**顶部**，第一行可见，插入点在开头 | 本轮 `00003806.png` 已到底，`00006092.png` 仍在底部；上轮末图 `00006100.png` 也到底 |

滑块可按像素复核。本轮 Player 的有效轨道 y=82–247，最初滑块占 y=166–247，3 s 时占 y=82–163；原版轨道 y=131–296，最初占 y=131–237，后来占 y=190–296。两种截图坐标系不同，比较的是滑块触到哪一端。Player `frames.jsonl` 在宿主时间 3204/3568 ms 记录到框内左键按下 `(414,119)` / `(418,83)`；宿主采样比 VM 时钟早启动，且不采滚轮，不能据此还原每一次操作。晚图不是无输入读档的证据。

**写入和读回没有丢掉这两个 Player 槽的数值。** `SaveControl` 把 UTF-16 的 `Caret`/`Anchor` 及像素 `ScrollX/Y` 写入 `LMPLAYER_VM_36`，两份哈希均与原生槽条目相符；`RestoreControl` 在正文恢复后应用选区和滚动。以 bdf41d4 隐藏 Player 冷读**副本**，只等待脚本写槽 42、不发输入：本轮为 `finish` / 46 / 46 / 200，上轮为 `finish` / 36 / 36 / 110。182→110 是上轮空行布局修复后的新滚动上限，两者均触底，至 3 s 未回顶。

**可复现的缺陷在焦点，有两处：**

1. Player 给未指定 `PR_HANDLEKEY` 的 Button 默认开键盘输入。点 Finish 时 `PressControl` 把焦点从 Memo 移给按钮，所以槽 36 记录 `finish`，读档后首帧也不应画出 Memo 光标。相同脚本的两轮原版槽都是 `FocusedComponent=memo`；本轮 Memo 和 Finish 的原生 `Native_0A1` 都为 0，Player 都为 1。现在 Button 默认不接管键盘，显式开启仍可聚焦。已有 Player 槽保留实际写下的焦点，不按按钮名改档。
2. 导入同一个原版槽，Player 先找到了 `FocusedComponent=memo`，下一次 `UpdateControlInput` 却因为其原始 `0A1=0` 而撤销焦点；无输入回写的槽 42 焦点为空。原生普通控件的键盘 getter 读 `+A1h`，Edit/Memo 则覆写为恒真；保存/读回基类字段时**直接**访问 `+A1h`，没有调用此 getter。现在将有效 getter 与原始存储值分开，原版槽回写仍为 0，并保留编辑框的暂停和只读限制。修复后冷读本轮原版 36 得到 `memo` / 0 / 0 / 0，与原版首屏一致。

原版样例 v200 Memo 的读写流包含正文、字体、背景、只读、对齐、通知、IME 等，**没有选区端点或视口偏移字段**。`PR_SCROLLY` 不在官方 `interface.html#memo` 的属性表或 MemoNew 的编辑器行中。不要把通用字段、背景色或对齐字节改作滚动位置。原版把正文赋给新建的 VCL TMemo；Player 另有独立的附加项，能保留原版线格式未表达的状态。原版地址见[地标](ida-landmarks.md)。

**另有一个可独立复现的视口问题。** 选区留在末行，滚到底，再只用滚轮回到顶部并存档。旧版首次绘制将保存的 `ScrollY=0` 当成「从未布局」，为显示光标擅自滚到 200。这与用户的非零槽 36 不同。现在区分尚未布局与已经指定的零偏移，恢复第一帧尊重视口，后续移动光标仍按正常规则跟随。

**回归与复核。** 上一轮 `MemoScrollbarScrollsOverflowWithoutSelectingOrEditingAndDisablesWhenTextFits` 在同一 VM 中直接调用 SaveGame/LoadGame；光标始终为 0，存储的是部分滚动的视口，没有点 Finish、切焦点或从磁盘重启。`MemoBottomAndHitTestFollowTheFinalCaretAfterWrappedTextAndEmptyLines` 验的是末行布局，不读档。新回归 `FinishThenColdGameLoadKeepsTheMemoViewportCaretAndSelection` 从界面点 Finish 写 36，创建新 VM 和存储实例执行 GameLoad；检查 16/500/3000 ms 的焦点、全文、两个选区端点、滚底或回顶位置和屏幕光标坐标。`NativeTextInputKeepsFocusWithAZeroStoredHandleKey` 覆盖无附加项的原生槽、编辑/只读输入和暂停控件。修复前，两个焦点用例分别得到 Button 和空焦点；只修焦点时，回顶用例仍得到 200 而非 0。

另用实际套件的 `visual-input`/`memo-restore` LSB 启动两个独立隐藏 Player 进程：输入 4 字＋21 CRLF，在框底点选并输入「尾」，Shift+左后点 Finish；读档进程不发送输入。36→42 均为 `memo` / caret **46** / anchor **47** / ScrollY **200**；3 s 图上「尾」仍被选中，滑块触底。`tmp/p6-step4d/` 下 `memo-fields.json`、`memo-pixel-bands.json`、`before-*`、`fixed-write`、`fixed-bdf41d4-{fresh,native}` 可复核。早晚图、旧版无输入反例和新版两进程回归已可判定本项，无须用户再跑一套。后续引导已明确：两个恢复窗口只观察，勿按键、滚动或点框。

## 官方 mes-control：第一页第三个「シーン回想」

这是标题的场景重播；`ノベルシステム\シナリオ回想\初期化` 是正文履历窗口，66/69 行用 `CallHist` 绘制历史，并非缩略图的播放入口。以下为套件实际 LSB 行号：

- `シーン回想\サムネイル準備(37–40)` 只给已解锁的缩略图绑定左键回调。`サムネイル・マウス処理(21)` 把页起始号加缩略图后缀；第一页 `CGサムネイル2` 得 2。`■開始(70)` 调根目录 `シーン回想(4–5)`，后者选择 `0000001B@46`。
- 该剧本执行 `46→47→55→56(TextIns)→57→9→10(TextIns)`。第 10 行为玩具店 13 页对白。结束后第 11 行判断 `回想番号 >= 0`，跳 49、50 `Exit`；只有普通剧情才走 12→51。调用方清理场景，`■開始(87)` 循环重建缩略图，(57) 等待下次选择。Ctrl 不是退出条件。
- 消息框 `アイドル時(71,89–92)` 在 `@KeyPush[17] && CTRLスキップON` 等输入条件下逐页加索引或清末页；(104–105) 记下使用过快进，(115–123) 可使正在显示的正文立即显示。它们没有直接改写回想号或强跳回列表。

**实跑与无头对照一致。** `official/20261122-100221344/player` 的最终 `Terminate` 是用户选择标题「終了」；实际播放的证据在 **`cold-player`**。其 `page-003..015` 的 13 页正文逐页匹配无头结果，从虚拟 36773 ms 到 39035 ms，末句是成夫「すっかり忘れてました‥‥‥」。`perf.jsonl` 39494 ms 已在 `■開始(54)` 换回列表，39995 ms 最后在 `サムネイル準備(57)`；`player-report.json` 为 `Waiting`、无错误。此窗口传 `--timeout-ms 40000`，下一帧越限退出（宿主 `watchdog=false`、退出码 0）。**场景先自然结束，随后套件时限关闭了正在重建列表的窗口。**

以同一份已解锁 STATUS 副本从标题打开第一页第三项，每 16 ms 驱动一次，不开 instant-text。持续 Ctrl 与每 512 ms 发一次普通点击的两条路线有相同的 10 条剧情指令、全部 13 页和最后一句；从进入 46 到执行 50 分别为 1008 / 13328 虚拟 ms，`アイドル時(105)` 分别执行 13 / 0 次，两次都回到 `■開始(57)`、`回想番号=-1`、零错误。虚拟时长不作为原版设备速度基准。见 `tmp/p6-step4d/recall-{held-ctrl,click-pages}/`、`recall-comparison.json`。未发现 Ctrl 特有的提前截断，不改快进或回想逻辑。

**可选的最小原版对照**：在已有 `final-bdf41d4` 套件运行 `Start-Verification.cmd -Only official`，使用第一轮 **150 秒**的原版窗口和随包种子（不是 40 秒冷读窗口）。直接点标题「シーン回想」第一页第三个缩略图；第一次逐页点击，记下最后一句和返回列表，再选同一项，按住 Ctrl 到返回列表就松开。预期两次末句相同、均经 `0000001B(10,11,49,50)` 回到 `■開始(71…87,54,56,57)`。若 Ctrl 路缺末句或绕过 50，保留该轮 `probe-livelog.txt`、`command-map.json` 和末屏截图；若只是窗口消失，先核对最后脚本与 150 秒时限。未在本任务运行原版。
