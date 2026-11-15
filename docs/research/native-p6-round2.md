# P6-NATIVE 第2轮：协调者原生结果驱动的修复

输入：`tmp/native-smoke/b46310e/results-20261115-211616721/`（默认239秒）与
`results-20261115-212510528/`（Sweep373秒）。协调者修复提交`8aa5a7c`保留。
本轮证据根：`tmp/p6-native/round2/`；开发侧运行原版次数为0。

## 已确认的根因与修复

### 1. 输入和共享日志

原版页面完整显示但窗口消息点击无效。改为客户区640×480坐标缩放、DPI-aware ClientToScreen、
SetForegroundWindow（AttachThreadInput/Alt回退）、SetCursorPos后至少120ms悬停，再SendInput按下/保持至少100ms/抬起。
每项finally恢复光标，动作的move/down/up/away/back时间保存至`result.actions`。
focus通过运行器自己的小窗口离焦5000ms，再切回点Finish；实际事件值由原版存档给出。

保留共享RW|Delete增量读取及退出后重读尾行。替身现在用FILE_APPEND_DATA、共享RW|Delete持续持有日志至退出，
包含半行分批写入、无换行快速退出尾行。替身模拟输入状态机，不发桌面设备事件。

### 2. 异步存档提交

旧cab-after的GameSave(9)/Terminate(10)均为刻度`00000984`，缺GAMESAVEDATA38。
EndCallback现在先核对末尾确为Exit，再改为Wait1200→Terminate；视频和TextIns探针同样留1200ms。
直接Call实验的合成入口也加1200ms，focus在Exit前等1200ms；automatic原有5000ms。
独立检查实际25个保存终点的前一命令必须为可让帧的Wait且Time≥1200。
1200ms是待原版验收的提交余量，不是从一次槽存在反推的原生时限保证。

### 3. 视频归档存储

调查`sample-compression.json`：样例OGG×175用Encrypted(2)、MID×46用EncryptedZlib(3)。
旧合成MPG/WMV/AVI/OGG等均Zlib(0)。静态链`198104 → 197268`返回可seek的range/file或TScramble流，
**此流接口不解zlib**，压缩字节会直接进入媒体消费者。统一压缩策略与原生流接口不匹配。
构建层`NativeAssetStorage`将流媒体改成None(1)，保留MIDI压缩；通用VfWriter仍可服务其它归档场景。
`input-diff.json`保存改前/改后method、storedBytes、头字节和未压缩payload哈希；负例确认旧媒体被新检查拒绝。

原生GAL离线复核（`native-video-pixels.json`及`frame-check-*/frames.json`）：

| 原生项 | RGB颜色数 | 非黑像素 | 结论 |
|---|---:|---:|---|
| loose MPG | 11044 | 57472 | 原生逻辑图确有视频帧 |
| archived AVI-MPEG4 | 1 | 0 | 退出成功但原生逻辑图纯黑 |
| archived RGB-AVI | 1 | 0 | 同上 |
| WMP WMV | 1 | 0 | 同上，外部表面捕获限制仍须区别 |

新CLI `native-smoke frames`提取原生`save:smoke-video.gal`至PNG并统计。默认视频及loose要求
>16种颜色且>1000非黑像素，否则stopped；WMP/overlay记录`videoFrame`但不把黑GAL自动解释成未播放。
有效静帧也不证明动态/声画同步。所有格式仍分进程，保留loose MPG控制。

### 4. 官方白屏：TpWord布局与索引

源是LiveMakerB102文本LSC。`official-title-source.txt`、`official-words.json`和`sample-words.json`
对照显示：标题第8行的6个glyph都是事件，不是字符：MENUDISABLED、PLAYSND、CREATECG、WAITPLAY CLICK、
CHANGECG、空EVENT。END前缀为`01`，这些载荷本身和编译后路径未丢失。

- **旧样例**：`1587E4`读完装饰表后直接读glyph数；我们写105的空条件表0被当成glyph数。
  协调者日志有TextIns后继续推进，却没有进事件回调，符合全部glyph被跳过。
- **新版**：`161D44`支持104/105表，但`15C580`将磁盘condition索引交给TList.Get，
  编译器写入的`-1`不是合法表项。与停在TextIns(8)且没有后续命令吻合。
- **编译修复**：普通内容102；hover图103；条件104；链接、padding/down图/margins105。
  104+补TRUE默认条件，105+补空默认链接，全部索引重映射为有效表项。保持功能所需布局，不强制所有内容降级。

旧样例缺104/105读取支持是确定事实；新版非法索引路径静态已证实，但旧停留的异常处理细节未动态定位。
新版完整标题是否还存在后续问题必须由协调者运行确认。

新增默认短探针见包内`probe-notes.txt`：两种runtime的精确TextIns→notify计数/绿色块/slot50/GAL，
复制官方MesNew属性的彩色底透明性对照，完整流程仅将第8/25行换显式背景ImgNew的对照。
后者保留命令数、行号和跳转索引；复制组件的行掩码也经独立审计。
原完整标题入口另在TextIns后1500ms设备点击以越过CLICK等待。已证实显示正常的4个LPM控制移到Sweep。

### 5. 轮询检查点

样例准确点是`ノベルシステム\選択メニュー\■選択実行.lsb(48)` While（日志映射同时有WhileInit），
官方是`ノベルシステム\プレビューメニュー\■選択実行.lsb(71)` Wait。
允许页只有该选择页和消息框`アイドル時.lsb`；至少3次命中，首末命中实际观察时间跨≥1200ms，最近命中≤1200ms，
并已有截图，才给`stopped + expectedWait=true`。任何其它页都会重置稳定区间。
不依赖“日志停止增长”；单次经过、同一批突发命中后离开检查点、跳入其它页持续循环均不接受。
这只是到达标题输入等待，不声明PLAY槽已被读取或互通完成。
`polling-replay.json`离线重放协调者11份原生日志：全部命中；样例在原生tick约4.37–4.47秒、
官方旧流程约2.18秒满足规则（旧wall约20–22秒）。样例各有一次离开白名单后的重置，
说明稳定规则能排除标题初始化阶段的早期经过；重放时间不冒充新包实测耗时。

## 验收与原生下一步

- `build-candidate.log`：0 warning/0 error；`tests-resources.log`：1026通过、0跳过。
- `trace-6m/comparison.json`：600万步，与`tmp/coord/trace-6m-392f02f-utf8.log`的1117行一致，仅排除performance。
- `check-candidate-1.json` / `audit-candidate-1.json`：38归档、4079份LSB；47项（19默认+28 Sweep），
  25个保存提交终点、11个明确轮询检查点；预算234秒/205秒。
- `stub-final/self-test.json`：23场景，持续日志、半行/尾行、轮询正反例、callback正反例、模拟输入时序、
  闭stdin、Job宿主死亡/子进程清理、残留清理、全局限时全部通过。
- 最终SHA包另保留`build-info.json`，最终check/audit/DryRun及身份核对记录在同一证据根。

协调者下一轮重点：六类设备点击是否被接收、focus离焦值、slot38等提交、未压缩各视频的原生GAL、
两种官方完整标题及四个新对照、11个循环项是否快速到expectedWait。开发验收后停止，等待默认集/Sweep结果。

IDA会话仅两项：`p6-native-sample`（`tmp/Game_runtime.exe`）与`p6-native-modern`
（`tmp/ida_native/LivePlayer.exe`）；哈希及地址见[地标](ida-landmarks.md)。
