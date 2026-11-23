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

- 全完成、无待发事件的流可通过严格的 17 字节页头和 255 状态重建页界，再核对源节点总数/显式页边界。
  这允许在不同系统字体下恢复官方存档的自动分页。
- 半页流按当前宿主的页/行树解析，验证完整消耗、节点数、行列范围与 opacity；不匹配拒绝恢复。
  不能保证不同字体或不同版本源工程的半页原生存档可读。
- 还原在临时变量/DB 上下文预校验后替换场景。已消费的事件不重发，待发串单独保留。
- 写档现在写入原生文本属性、源 `MessageData.Format`、页号及 GlyphState；历史写原生源范围 `Formats`。
  已验证移除 `LMPLAYER_VM_0` 后恢复本播放器生成的半页文字。精确等待余量、冻结变量、Unicode、
  事件帧和布局差异仍依赖补充条目；没有声称任意新存档已经能由原版运行时加载。

官方 `mes-control/runimage/save.dat` slot 0：源 `00000001.lsb [pc=7]`，29 个布局页，当前页28，
4,049 字节全部已完成。源显式页11的96个状态节点在原版分为54/42；完整逐字节写回成立。
隐藏 Player 恢复显示「無論！」，脚本化点击后进入 PC12 的「さて、どこへ行こう」。

## 验证与证据

证据根：工作区 `tmp/p4-text/`，可通过 `LM_TEST_OUTPUT` 指定既有 GPU/存档测试的输出。
所有窗口隐藏且有限时退出；未执行原版游戏。

- `TextHistoryTests`：自动分页、等清空、已读候选、单次输入、WAIT 0/-1、渐显、命名容量/像素范围、
  HistChar、存档往返、无扩展原生文字恢复、样例 auto/read-skip/control-all 三条实际脚本链。
- `MediaHostTests`：逐字前后复用同一完整 Ruby 布局、表达式只求值一次、caret 同源。
- `TextPresentationTests`：Ruby 前缀/整页、自动第二页、历史名字和官方原版槽位续行截图。
- `official-glyph.bin` / `official-source.txt`：外部语料节点与状态对照；不进仓库。
- `text-presentation/`、`official-native/`、`player-acceptance/`：Player 截图。

```powershell
dotnet run --no-build --project src/LiveMaker.Player -- '<mes-control/runimage>' `
  --load-slot 0 --hidden --virtual-time --auto-click --auto-click-after-ms 1000 `
  --capture-times 800 --exit-after-pages 1 --exit-ms 15000 `
  --save-dir '<workspace>/tmp/p4-text/official-player-saves' --capture-dir '<workspace>/tmp/p4-text/official-player'
```

历史 LOG 的最终按钮/滑块联调依赖 P4-UI；核心接口是 `ShowHistory`、命名像素计数与 `DisplayOnly`，
没有额外引擎历史菜单或私有输入路径。

### 合并后验收（2026-11-14）

已合并 `main@70e6fc4`（P4-CMINT 的表/裏、Cinema/Motion、根 Wait 调度修复和存档状态）。

| 检查 | 结果 |
| --- | --- |
| `dotnet build --no-restore` | 0警告、0错误 |
| 三个资源变量、`LM_GPU_TESTS=1`、指定 GeneralUser SoundFont，`dotnet test --no-build` | 340通过、0失败、0跳过 |
| 清除上述五个变量，`dotnet test --no-build` | 288通过、52跳过、0失败 |
| 样例 `trace --steps 200000 --instant-text --save-at 20000` | 200,000步、11页、0异常、0预算疑似循环，存档新VM指纹相等，FormatHist缺口为0 |
| 官方原版 `trace --load-slot 0 --steps 30000 --instant-text` | 30,000步、39页，经过选择支并继续，0异常、0预算疑似循环 |

样例 trace 剩余为既有缺图和无头音频淡出；官方 trace 剩余为 `mem:__workscr.gal` 与 wipe31。
记录分别在 `build.log`、`test-resources.log`、`test-no-resources.log`、`trace-sample.log`、`trace-official.log`。
补充状态增加稳定页数组、展开 token 和渐显时钟；没有这些字段的早期开发版 `LMPLAYER_VM_*` 需要迁移，
不会把旧的源 glyph 游标静默解释成新 token 游标。
