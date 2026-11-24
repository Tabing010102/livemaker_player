# 文本、历史与已读（P4-TEXT）

## 状态与排版接口

- `TextPlayback` 保存源码 `TpWord`、已求值 token 流、稳定的 `TextPage(Start,End)`、当前游标和可见范围。
  `SourceIndex` 始终指向源 glyph；`LayoutIndex` 指向展开变量后的 token。变量与条件在插入时求值一次，
  历史与存档使用同一份结果，呈现层不会再次执行表达式。
- `ITextMeasurer.PageBreaks/RowStarts` 是 Core→布局宿主的边界。无头宿主使用确定性字宽估算；
  Player 的 `VmTextMeasurer` 使用实际字体、Ruby、行内图、DIV 和缩进。
- 排版先覆盖整个显式页段，再按行高分割。自动分页后的呈现从完整段落裁取，保留跨页缩进；
  逐字推进只改变可见范围/透明度。Ruby 的完整组宽与注音位置在首字出现前已经确定。
  代理对/组合字符共用完整的来源范围，不让半个文本元素成为可点击链接。
- `PR_COUNT` 为自动分页后的页数；`PR_INDEX` 为当前播放页。页满触发 `ONPLAYEND` 后等待脚本翻页。
  `Finished` 仅表示清空/销毁，末页播完仍不释放 `TextIns.Wait`。
- 字速使用有符号 WAIT；正值乘 `TEXTDELAY/256`，负值忽略 0 倍等待率，-1 连负 WAIT 也跳过。
  `PR_DELAY` 独立控制渐显；事件批次和页完成等待已出现字形渐显完毕。

## 历史

`LmVm.History.cs` 管理默认组和命名组。`FormatHist(Name,Target)` 把 Name 消息框的字体高度、
边宽、阴影、宽、高、行距复制到 Target 格式；源对象销毁不会影响格式。
每次完成页加入默认组与当时已注册的命名组。`SetHistoryMaxCount(name,max)` 已修正参数方向。

无格式的 `GetHistoryCount` / `CallHist` 使用页；注册格式后使用 Y 像素/像素高度。
容量始终按格式排出的页数计算。`@HistoryCount` / `@HistoryMaxCount` 指默认组。
`ClrHist` 清记录并保留注册格式，`ClrRead` 独立清已读。

历史记录保留冻结的富文本（字体/链接/Ruby/图像）、源脚本/命令/页、glyph 范围、时间戳和布局高度。
HistChar 仅加入历史，不占正文位置；TSV 的转义沿用 Q6，不再次反转义。
`ShowHistory` 生成 `DisplayOnly` 播放对象：`PR_INDEX=-1`、无播放/已读/文本事件，像素范围由 ScrollY 与 ViewHeight 裁切。
历史框的原始 viewport 高度保留，注册格式只决定内容布局。

用户切换字号后，命名历史的像素范围按冻结文字和格式重排（换行数可能变化，不能只把旧 Y 乘比例）。原始高度、容量和原生源范围保留，恢复记录时的字号即回到旧坐标；仅为计算新高度读取原生历史时，不求值没有冻结值的脚本表达式。

当前边界：变量值冻结是播放器策略；手册明确原版显示后改变量可能破坏历史整形。
容量缩小时按完整原消息记录淘汰，单条跨多个格式页的记录暂不拆成半条保留。
重复注册不会重排已有记录；这两个边界没有冒充已核实原版行为。

## 已读、快进与自动

页开始建立 `(script,command,page,messageBox)` 候选，并把是否已读作为 `ONPLAYSTART` 的参数 0。
页播放/渐显完成时先提交已读，再入队 `ONPLAYEND`；中途清空、删除不提交。
重新开始页、读档到半页重建候选；已读集合由 Status 持久化，GameLoad 不回滚。

快进/自动仍执行游戏脚本。Player 的 Activate 遇消息框 idle/click 处理脚本时仅派发输入，
不会再走引擎后备推进。没有小说系统时，后备输入分别处理揭示、解除 PAUSE、翻页、末页清空，
一次输入只执行一个动作。测试直接驱动样例的已读快进、CTRL 全文快进、自动计时器。

## 原版 GlyphState

格式和入口见 COMP-TEXT-03、[IDA 地标](../research/ida-landmarks.md#p4-text)。每页没有 count/tag：

```text
i32 scrollY, i32 row, i32 column, u8 reported,
i32 pendingEventByteLength, pendingEventBytes,
i32 opacity[由重建后的源节点结构决定]
```

普通字符/图像各一个 opacity，变量/HistChar 每个源节点一个，行/组合节点递归遍历；
变量展开为多字仍只写第一个展开字的 opacity。其它操作符不写状态。

- 完成依据是**当前页** Reported；其它页未完不妨碍整页恢复。全完成流可用页头17字节与 opacity255 验页界/源节点总数。有效半页校验行列/布局树和 opacity；失配时只让该消息框退到最接近的重排页显示全文，诊断含对象、页、原因、脚本位置，不重放已消费事件（COMP-STEP4B）。

- 还原在临时变量/DB 上下文预校验后替换场景。已消费的事件不重发，待发串单独保留。
- 写档现在写入原生文本属性、源 `MessageData.Format`、页号及 GlyphState；历史写原生源范围 `Formats`。
  已验证移除 `LMPLAYER_VM_0` 后恢复本播放器生成的半页文字。精确等待余量、冻结变量、Unicode、
  事件帧和布局差异仍依赖补充条目；没有声称任意新存档已经能由原版运行时加载。

官方 `mes-control/runimage/save.dat` slot 0：源 `00000001.lsb [pc=7]`，29 个布局页，当前页28，
4,049 字节全部已完成。源显式页11的96个状态节点在原版分为54/42；完整逐字节写回成立。
隐藏 Player 恢复显示「無論！」，脚本化点击后进入 PC12 的「さて、どこへ行こう」。

- `TextHistoryTests`：自动分页、等清空、已读候选、单次输入、WAIT 0/-1、渐显、命名容量/像素范围、
  HistChar、存档往返、无扩展原生文字恢复、样例 auto/read-skip/control-all 三条实际脚本链。
- `MediaHostTests`：逐字前后复用同一完整 Ruby 布局、表达式只求值一次、caret 同源。
- `TextPresentationTests`：Ruby 前缀/整页、自动第二页、历史名字和官方原版槽位续行截图。

**P4-H01、P4-H02、P4-H03、P4-H04**（手册 `text.html`、`calc.html`，样例脚本与 `194984/11035C`，契约确认）：先 FormatHist 再加入历史，复制六值而不持有原 Mes；找不到来源则六项清零。有格式时 CallHist 忽略 CutBreak。样例命名组容量为 `@ScrHeight*10/box.Height` 页；预览菜单处理第177行用 `1+max(totalHeight−boxHeight,0)`，额外1是返回正文的哨兵。初始位置仍为 `max(totalHeight−boxHeight,0)`，步长为 FontHeight+LineSpace，不同于默认组 LOG 的滚动上限。

**P4-T01、P4-T02、P4-T03、P4-T04**（`text.html`、官方/样例播放脚本、`13033C/135AD0/135B10`）：TextIns 等待清空而非揭示完；TEXTDELAY 256 等速，0 不等但负 WAIT 忽略普通倍率，−1 连负 WAIT 也跳过。快进/自动/光标是作者脚本：页末光标按 CARET 几何摆循环 GAL，Auto Timer 周期为 StatusAutoTextWait 加最大未循环语音剩余 ms，回调置标志，下次 idle 再推进。已读键是脚本/命令/页，当前候选另带 Mes 名；中途 TextClr、多个 Mes 和半页首次 ONPLAYSTART 的交错未全证。

[原始证据与阶段记录](../archive/docs/design/text.md)。
- 脚本对 Mes 的 `PR_TEXT` 按当页各行拼接已可见字符，Return 节点贡献 CRLF，事件不贡献字串。与布局/截图用的 `VisibleText` 有意区分：只含事件和翻页的标题画面可以没有正文像素，同时 `PR_TEXT != ""`。原生 getter 与脚本证据见 COMP-DRILL-MES。
