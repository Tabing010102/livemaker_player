# P6-KIT6：协调者预跑与一小时用户套件

基线为已合并的`e408d56`。开发证据位于`tmp/p6-kit6/`；原版只由协调者运行。
本轮修改验证页面、构建器与运行器。Player/VM生产行为保持第四步的处理边界。

## 上轮用户备注的处理

原始摘要：`tmp/coord/final-bed8622-steps.txt`，原图/答卷：`tmp/verify-kit/final-bed8622/results/`。

| 备注 | 归类、证据与处理 |
|---|---|
| focus两版按钮内无字 | **套件页面**：旧Button仅有无字底图，没有PR_TEXT；统一补标签、字体/颜色、hover/pressed图，focus增加ticks/x/audio状态。隐藏Player可见且点击Finish有反馈。 |
| native右下按钮后卡住 | **套件入口/提交时序**：focus变体原来直接以`focus.lsb`为入口，最后Exit；现在走`entry-focus`，保存后等待1200ms、返回入口再等待1200ms并Terminate。原版效果由新默认冒烟确认。 |
| visual-input地图全部无反应 | **页面与原版探针**：Map事件/区域/SELECT计数直接显示在图下，`MapImgNew`直接写入地图事件属性；Player物理坐标命中后计数变1。冒烟包另含大矩形、短名称、UTF-8名称和仅SELECT探针，以区分原版资源读取与触发条件。 |
| Memo未确认字符输入 | **套件可读性/反馈**：明确Memo字体、前景/背景，新增实时文本字节长度。隐藏Player输入“中文测试/第二行”可见；真实IME组合/确认仍交给用户。`Length`是编码字节长度，界面标bytes而非字符数。 |
| Wave可见但点击无响应 | **套件反馈**：旧回调只写日志；现显示Wave clicks计数及click received。Player物理坐标点击使计数变1；默认原版冒烟要求Wave回调日志，不能只靠Finish完成。 |
| host只有输入框能交互 | **套件反馈**：Cursor/Fade原无标签，Cursor本来只在悬停换光标；新增标签、高亮、Cursor进出/点击计数、Fade阶段与完成状态、Finish出口。Player实测Fade结束音量恢复500。真实光标热点/设备听感由用户回答。 |
| input的B在父外被裁 | **原版父框裁切**：协调者已确认B在黄色父框边界处被裁掉；保留套件的跨界布局、线内/线外坐标和Event计数，备注归入原版父对象裁切行为。 |
| MovieStop Wait=TRUE后页面停住 | **原版限制与套件写法**：完整媒体页改为`Wait=FALSE`并显式等待约1300ms；Sweep保留原写法，在第一条`MovieStop`以精确`expectedNativeLimit`记录原版对象未结束的停滞。 |
| WMP视频点击没有对象回调 | **原版子窗口边界**：协调者在`tmp/native-smoke/6a961eb/results-20261117-025808657/media-click-wmp/`确认点击后出现WMP播放条、没有`video-click.lsb`；用户和Player WMP页均不点击，Sweep将完整尾点/slot47/截图/exit0且点击送达游戏进程、无回调记为显式expected-limit。 |
| automatic在effects卡住 | **已修套件问题**：此前XML LPM版本106、掩码/TpWord等构建问题已由P6-NATIVE修复并原生确认；KIT6保持版本200及原生构建规则，继续回归完整automatic。 |
| native sample2048似乎无声 | **已修打包问题，声音仍需实测**：原流媒体Zlib已改None；原生日志通过不等于有声音。协调者automatic回环录音按LiveLog页面给一秒电平/分段摘要，用户media另听OGG尾部。最终是否消失由新原版录音/听感决定。 |
| menu-layout更宽且无滚动条 | **Player缺陷**：COMP-MENU-AUTO-01保留；协调者截图记录差异，用户不再重复该步。 |
| soak内存高 | **Player开放项**：留第四步；本轮guide将soak标deferred，不要求用户再玩两小时。 |
| cinema比较v202失败 | **Player/比较器开放项**：旧报告明确`Native game snapshot version 202 is not verified`。原版新版runtime可完成；预跑保留failed及`knownIssues=native-v202-slot-reader`，不豁免为成功。 |
| 原版改写STATUS后的附加数据不匹配 | **D项已处理**：读取端按原生槽继续恢复并写warning；写入端改为对最终SaveDatEntry字节计算hash。旧保存回归测试通过后不再因过期companion启动崩溃。 |

functions、普通结局及此前跳过的可选结局/DPI/冷启动/LFT均保留明确入口；LFT仍是语料问询，不虚构字体兼容性证据。

## 页面与保存合同

- 所有合成Menu/Button/Caption/Edit/Memo/MesNew明确字体及前景色；Edit/Memo明确对比背景，Button有标签及hover/pressed图。
  `default_probe`仍专用于观察原版省略属性，故排除在“用户控件必须明确样式”的审计之外。
- Input、Repeat、VisualInput、Host、Focus显示最近事件/计数/状态；重复确认A/B另有可见标签。
  HostFunctions先显示可读Edit/Memo及状态，再进入文件对话框。
- MEDIA-M2：`video.lsb`只含MPG/AVI，独立`video-wmp.lsb`只含WMV；对应游戏目录写`UseWMP=0/1`。
  两页均保留normal/overlay、暂停/恢复、MediaPlay、MovieStop淡出，增加阶段文字与播放中截图；槽位40/47。
- 直接入口统一Call→Wait1200→Terminate。终点GameSave→Wait1200→Exit；读档回调为GameSave→Wait1200→Terminate，
  与原版已验证的冒烟写法相同，避免回到恢复出来的automatic调用栈继续跑其它实验。
- nested2、transient-save、visual-input、cab-snapshot、midi-after及after-load的直接保存出口也补提交间隔。
  非终点的MIDI中点、粒子250ms快照保持各自实验时序；focus周期快照不是进程出口，最终保存仍有提交间隔。
- memo-restore成为visual-input的后两次run，使用本步骤两侧各自slot36；restore只依赖automatic，可以无人值守。

Player页面证据：`tmp/p6-kit6/tests/kit6-page-review/{input,visual-input,host,focus}/`。
包括ready/feedback、`memo-typed.png`、`wave-clicked.png`。真实IME、设备听感及原版像素仍须对应操作者确认。

## 原版冒烟

当前计划默认21项，预算约311秒；Sweep33项，预算约311秒（实际耗时以summary为准）。

- 新默认`media-full-directshow`与`media-full-wmp`运行用户套件**同字节的完整媒体页**，必需槽40/47及全部作者截图；每个MovieStop使用`Wait=FALSE`并在淡出后显式等待1300ms。
  manifest记录`fullMediaPage/fullMediaSha256`；独立审计核对Movie、MediaPlay、MovieStop数量与后端设置。
- 新Sweep `media-click-directshow`在首次overlay阶段点击(300,220)，必须看到`video-click.lsb`的ObjDel回调；
  `media-click-wmp`仍送出同一设备点击，但把WMP子窗口接收、播放条和无`video-click.lsb`作为精确expected-limit，回调出现则complete。
  用户套件只在DirectShow页点击；WMP默认/Player对照均不点击。无点击的默认项保留完整播放/重播/淡出基线。
- focus两种设置、input、host移入默认，并标明需目视核对的标签/反馈；visual-input新增Wave点击与回调要求。
- 旧短视频控制都在Sweep；两个DS WMV精确预期限制规则继续保留，完整媒体页没有限制豁免。
- Sweep另有`media-wait-directshow`/`media-wait-wmp`，从完整页恢复`Wait=TRUE`，只匹配第一条MovieStop的静态/运行时精确停滞签名。
- 默认地图页要求`MAPIN`、`SELECT`和Wave回调；四个独立地图资源/属性探针也使用设备级移动和点击。
- 第四步媒体待办：UseWMP=1时Player是否模仿原版WMP子窗口不接收对象鼠标事件并显示控制条；WMP模式是否重复触发ONPLAYEND。
- `complete`只证明运行与产物完整。协调者必须查看标注的PNG，确认用户可读、可点、有反馈后才交付用户。

## D项：Player存档附加数据

`LmVm.Save.cs`现在将`GAMESAVEDATA<n>`/`STATUSSAVEDATA`写入`VmSaveStore`后，用该entry实际序列化的字节计算
`NativeHash`，再写`LMPLAYER_VM_<n>`/`LMPLAYER_STATUS`。读取时`ReadSupplement`对invalid JSON、版本不符、hash不符
写入`VmDiagnostics.Warnings`，warning detail含key和原因/expected/actual hash，返回null；`RestoreGame`随后只使用原生槽。
匹配路径继续应用字符串、DB、对象、事件、栈和时间状态附加信息。

测试：`SaveSupplementMismatchIsIgnoredWithWarningAndMatchingSupplementStillRestores`覆盖匹配不变及故意篡改hash；
`OptionalKit6SaveRegressionFilesDoNotCrashOnStartupOrLoad`从`LM_KIT6_REGRESSION_SAVES`读取外部
`restart-player`/`player-return`结果，未设置变量时跳过。Player报告新增`warnings`，标准错误也输出`Warning:`行。

```powershell
pwsh -NoProfile -File verification/Prepare-NativeSmoke.ps1 `
  -ScratchDirectory <workspace>/tmp/p6-kit6/native `
  -ReferenceKit <full-kit> -SampleArchive <full-kit>/sample-context/native/Verify.exe `
  -NativeDll <full-kit>/native/live.dll
```

## 协调者入口与进度

用户双击入口只调用`Start-Verification.ps1`。协调者单独使用：

```powershell
pwsh -NoProfile -File <kit>/scripts/Start-Coordinator.ps1 -Kit <kit> -RecordAudio
# 复测指定项；已完成项需要显式Redo，失败项会重跑。
pwsh -NoProfile -File <kit>/scripts/Start-Coordinator.ps1 -Kit <kit> -RecordAudio -Only cinema -Redo cinema
```

计划定义在`scripts/coordinator-plan.json`，严格要求列出的步骤覆盖其全部run，按guide顺序执行。

| 步骤 | 预计秒 | 结果与证据 |
|---|---:|---|
| menu-layout | 12 | completed；窗口/GPU图，已知宽度/滚动条差异单列 |
| automatic | 285 | 两侧必需槽/图、完整尾点、比较报告及音频段；缺音频证据也failed |
| interop | 35 | 原版读Player槽或Player附加数据不匹配可能failed，保留原输入与异常 |
| restore | 40 | 粒子/Cabinet槽35/38及恢复图；已有Player失败仍如实记录 |
| cinema | 20 | 原版执行可完成，v202比较预计可能failed，作为第四步开放项 |
| focus | 150 | 8次真实时钟运行，小窗口抢焦点5秒后返回、设备级点击Finish；动作时间线、槽27和回录 |
| transient | 68 | 原版设备点击Cold/Warm，日志必须匹配真正分支；Player使用场景；缺失影片单独运行 |
| **合计** | **610** | 约10分10秒，外层Job总截止900秒 |

每次session在启动前归入Job，子进程继承；每次有硬限，原版另读共享LiveLog判停滞。协调者外层Job给全部工作总截止。
入口先在独占kit锁下清理本套件work/bin路径的残留。退出/异常/宿主死亡关闭Job；每次运行控制台一行状态。
`Invoke-VerificationSession`以JSON将参数传给独立worker，switch先转换为布尔；不传递可执行脚本文本。

与用户共用`results/progress.json`，每条预跑记录`source=coordinator`，每题写“协调者无人值守，见证据”。
completed和failed均不在用户入口重现；已中断的running记录在下次启动变failed。
用户的扬声器、非默认MIDI、录音同意字段由用户入口自己询问，协调者不写这些答案。
预跑保存`coordinator-summary.json`和证据清单，不生成“验证结果”zip；用户最后导出的zip包含已有预跑证据。

回环录音复用WASAPI工具，新增每秒Peak/RMS；`audio-segments.json`按首次出现的LiveLog页分段。
它记录默认设备的全部系统声音；分段有信号不能证明听感一致或2048个尾样本逐样本正确。
禁用录音/设备不可用时明确记录缺证据，不能代答声音正常。

## 用户时间与开发验收

必做约50分钟：input5、visual-input含Memo恢复5、media6、host4、official5、sample-save8、functions3、midi-bank3、
官方10/20/23分别3/3/2、普通结局3。启动/答题留约10分钟。可选项目和额外分钟数在`先读我.txt`及启动提示中列出。

开发验收需要：全资源build/test、check-kit、native LSB审计、完整用户DryRun（含optional）、协调者隐藏Player演练、
原版运行器替身、最终SHA套件与冒烟包身份检查。`Test-Coordinator.ps1`额外验证关闭stdin、用户设备题未被代答、
实际产生Player报告，以及completed/failed预跑步骤均被用户入口跳过。
验收结果、最终包路径与提交号以`tmp/p6-kit6/`的最终记录为准；原版新页面的目视签收由协调者完成。
