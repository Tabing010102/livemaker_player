# 控件状态与输入（P4-UI）

语义依据为 [P4 组件研究](../research/phase4/components.md) 和
[输入研究](../research/phase4/media-input-resources.md#3-输入契约与集成差额)。
Core 的实现集中在 `Vm/Controls/`，Player 的控件绘制在 `ScenePresenter.Controls.cs`。

## 给历史界面与其它模块的接口

- `SceneObject.MenuItems` 保留文件/脚本文本的原始顺序，包含空项、隐藏项和禁用项。
  `OriginalIndex` 是加载时的零基索引；隐藏或禁用不删除、不重排。
- `ActivateMenuItem(name, originalIndex)` 接受原始索引，拒绝隐藏/禁用项。
  旧 `SelectMenu(name, availableOrdinal)` 仅保留给 trace 自动选择。
- `Control.ActiveIndex` 是当前鼠标/键盘活动项；`MenuItem.Selected` 是 PrevMenu 开关状态；
  `MenuItem.Checked` 是普通 Menu 的勾选。三者互相独立。
  PrevMenu 的正组号互斥、负组号独立 toggle、零组号普通确认。
- `SetProperty(name, PR_VALUE, value)` 只改值和呈现状态，**不派发 ONNOTIFY**。
  `ChangeControlValue(owner, value)` 是用户改值入口：夹到闭区间，只有实际变化才派发
  `ONNOTIFY([变化后的十进制整数])`。历史回调可据此调用 CallHist，再程序设置 VALUE，避免反馈递归。
- 拖动通过 `PressControl(..., Thumb)` / `ReleaseControl` 派发 ONHOLD/ONRELEASE。
  `Control.Held` 表示捕获中，鼠标离开控件后仍继续拖动。
- 控件对象身份和值在 Cabinet 移动时保留；捕获和焦点只对当前有效输入树成立。
  磁盘存档适配器需恢复持久属性和各项 selected/checked，而不是重跑控件创建脚本。
  `SavedControl` 在播放器补充条目中保存活动项、clicked、开合阶段、动画进度、Edit 选择区/滚动位置及
  Gauge 当前条/尾条；原生 FocusedComponent 保存单焦点。读档清除设备捕获、按键和未提交组字，
  其余状态按剩余时间恢复；旧的版本 1 补充条目缺少这些可选字段时采用初始状态。
- 合入 P4-TEXT 后，历史界面直接执行游戏的 `FormatHist/CallHist` 脚本。
  样例的 LOG 与 mes-control 的 SYSTEM →「シナリオ回想」均把默认格式的像素总高度减去视口高度作为 MAX，
  初始 VALUE 指向最新内容。ONNOTIFY 的首参数原样交给 `CallHist(Index,Count)`；方向键走同一通知链，
  滚轮则由历史条的 ONIDLE 修改 VALUE 并显式 CallHist。
- `DisplayOnly` 历史文本不接正文推进。返回检验对话的源位置、页、glyph、可见文本、已读数和历史数，
  与 P4-TEXT 的脚本拥有输入规则共同保证打开工具栏/历史不会多推进正文。
- mes-control 的滚轮同时产生虚拟键边沿；其 ONKEYDOWN 中的 Exit 返回后，必须在本轮继续派发历史 ONIDLE，
  才能读到同一份 `@WheelDown/Up`。显式 Exit 与脚本末尾返回共用派发许可规则，队列处理完再恢复根 Wait。

## 状态与呈现

- Button 区分普通、hover、pressed、clicked；组内 selected 采用 pressed 外观。
  ONNOTIFY 在确认时，ONPLAYEND 在 clicked 图播放结束时；无 clicked 图时下一轮完成。
- PrevMenu 使用普通、In/Out、Dis/DisIn/DisOut、Down/DownIn/DownOut、Settle 源；
  Down 是选中状态，不是按住状态。状态源为空时回退到同状态基础图，再回退普通图。
  这是当前兼容策略，未声明精确复现原版空源转移时序。
- 合入 `main@70e6fc4` 后，确认图沿用 P4-CMINT 的 `PreviewSelection`（GAL/LMT 完成后才自动关闭），
  普通/悬停/按住/禁用等状态的 LMT 复用 `SceneCinema`，与 GAL 状态时钟一起保存恢复。
  Player 复用 Cinema 呈现及逆仿射命中，不重新实现 Cinema 时间轴。
- Menu 的 ROWCOUNT/TOPINDEX 形成可见行窗口，键盘导航使活动项进入窗口。
  九宫格的边和中心平铺；CHECKSOURCE 预留勾图宽度；SCROLLSOURCE 绘制滚动按钮、轨道、滑块。
- Menu 的 WIDTH/HEIGHT/ORIGWIDTH/ORIGHEIGHT 根据当前字体、内容、余白和行窗口计算。
  样例 `選択メニュー/オープン前.lsb` 用 WIDTH 和 ORIGHEIGHT 居中，因此尺寸查询必须在绘制前可用。
- **数字控件的状态图是同一张图的横向等分条，不是 GAL 的时间帧**：
  SOURCE=2 格、THUMBSOURCE=3 格、BUTTONSOURCE=6 格；Menu scroll=7 格、check=2 格。
  `GameMediaCache.StripImage` 以原图对象身份缓存切片，mem/save 替换不会沿用旧切片。
- Slider 和 Scrollbar 的垂直方向相反：Slider 向上增，Scrollbar 向下增；REVERSE 再反转。
  拖动使用扣除滑块长度后的行程。Slider 点轨道定位；Scrollbar 点轨道走 LARGECHANGE。
- BARSIZE 是轨道轴向长度，端按钮另计；样例历史脚本显式以框高减去两端按钮高赋值。
  Gauge 分目标值、当前条、损失尾条；DELAY 是全区间移动时间，DURATION 是尾条等待毫秒数。
- Tile 的宽高是填充范围，不随加载源改变；distance 是步距而非额外空隙，scroll 正值向左/上。

## 输入与编辑

- 每轮输入以脚本虚拟键码保存电平、按下边沿和 repeat；读取不消费。
  repeat 使用虚拟时钟（当前策略：首次 400ms，随后 50ms，可配置）。滚轮映射到 256/257。
- `FocusControl` / `@ActiveCompo` 管理单焦点；HANDLEKEY 决定接收资格。
  ONKEYDOWN/UP/REPEAT 每轮传入全部键号，按键号排序。Tab 是播放器提供的焦点导航策略。
- Menu 上下/翻页不循环，Enter/Space 用 click；PrevMenu 按文件顺序循环，含禁用可见项，
  确认仍检查 enabled，Enter/Space 用 repeat；Button 也用 repeat。
- 命中与画图使用相同的父子优先级顺序及裁剪。图像 mask 默认 alpha≥128，处理缩放、翻转、旋转。
  祖先 invisible/paused/Cabinet 排除输入；alpha=0 不自动取消矩形命中。
  同优先级按CP932名称字节序排序，鼠标命中反向遍历同一绘制表；证据见COMP-KIT5-01。
  祖先命中限制、旋转最近邻 mask 和拖出释放取消确认是实现策略。
- 左/右键分别捕获按下对象，释放交还原对象；Button 在原项内释放确认，Menu/PrevMenu 在按下边沿确认。
  对象删除、移至非表面、隐藏或暂停时取消捕获。Escape 交给游戏脚本，不再全局关闭游戏窗口。
- CAPTURELINK 消息组件只对链接文字建有效命中，避免高优先级文本空白盖住下方工具栏。
  工具栏选择脚本会立即清除消息 ONIDLE；派发器丢弃已失效的待发 idle，防止同一点击又推进正文。
- Edit 保留提交值、光标和选择区，按 Unicode 字素边界移动/删除，过滤单行输入中的控制字符。
  组字只存于 `Control.Edit.Composition`，不写 PR_TEXT；ONNOTIFY 仍是 `(键号, 当前文本)`。
  支持 Shift 选择、Home/End、Backspace/Delete、Ctrl+A/C/X/V；READONLY 允许选择/复制。
- Win32 桥接沿用完整 Unicode 提交队列，并将 caret 位置交给 IMM。IME 模式映射在 Player 隔离；
  开/关和转换请求受现代系统 IME 策略控制，不声称所有输入法都接受转换模式切换。

## 实际流程揭示的前置修复

样例 `ノベルシステム/■関数.lsb:16` 的“セーブキャプションを返す”先 `SetArray(@Result,50)`，
逐项填充标题，再由 Call 返回整张数组。只把 @Result 存成标量会使ロード界面在创建前崩溃。
调用帧现在保存可变类型标量/数组，返回时复制完整维度和值；该返回数组也接入帧存档补充字段。
菜单居中、mem/save 缓存键和此数组返回修复均由真实界面路径触发，不改变游戏脚本或资源。

原 P2 页完成瞬间截图中的空白工具栏格有禁用图来源：样例用 `小ボタン無効.gal` 表示不可用。
在首句等待状态，AUTO/LOAD/CLOSE 恢复显示；SKIP 在未读状态继续禁用，这是脚本的已读判定。
验收需使用稳定等待状态的截图，不能把页完成回调里的过渡快照当作最终控件状态。

## 自动化

`GameOptions.FrameDriver` 在隐藏窗口中提供 `GameFrame`（VM、命中列表、SceneInput、虚拟时间），
驱动与真实鼠标相同的输入路径；可请求命名截图和结束。启用脚本驱动时不混入桌面鼠标位置。
窗口仍受 Frames/ExitMs 上限约束。测试证据目录可由 `LM_EVIDENCE_DIR` 指定。

合成测试覆盖原始索引、独立 checked/selected、组、通知、键盘方向/repeat、Unicode 编辑、Gauge 尾条、
祖先裁剪、mask 阈值、变换、捕获、轨道拖动与九宫格平铺。样例测试通过实际脚本界面操作，
同时记录截图、对象属性和命中区；具体结果见本轮验收报告。

### 历史联调覆盖与证据

| 工程 | 隐藏 Player 输入流程 | 证据目录（工作区相对路径） |
| --- | --- | --- |
| 样例 | 标题 → 首句 SAVE/返回 → SISTEM/返回 → 继续台词 → LOG → 最旧/方向键/滚轮/最新 → 返回原台词 | `tmp/p4-ui/dialogue/` |
| mes-control | 标题「はじめから」→ 台词 → SYSTEM →「シナリオ回想」→ 最旧/方向键/滚轮/最新 → 系统菜单 → 返回原台词 | `tmp/p4-ui/official-history/` |

- `*-log.png`、`*-log-oldest.png`、`*-log-keyboard.png`、`*-log-wheel.png`、`*-log-latest.png`
  对应真实拖动/按键/滚轮后的视口。JSON 记录 VALUE、DisplayOnly、ScrollY、正文源/页/glyph、历史格式和已读数。
- `*-log-return.png` 与进入前的正文检查点逐项一致；往返不增加页完成、已读或历史数。
  每张历史/返回截图还检查实际文字像素，输入脚本受单步20秒及整体180秒虚拟时间上限约束。
- 样例推进到后续台词时保留三项角色图层诊断：
  `runimage\グラフィック\キャラ\ダミー.gal`、`グラフィック\キャラ\コマンド\0.gal`、
  `グラフィック\キャラ\立ち\表情\立ち【顔色】ダミー.gal`。
  前两项直接出现于 `00000537.lsb` / `00000AD8.lsb`，第三项由 `00000537.lsb` 拼接；
  样例归档中没有这些精确路径。测试仅容许这三项资源诊断，仍拒绝新增指令/函数/资源缺口。
  P4-FX已追清同轮截图的フィーナ无脸另有根因：同名ImgNew删除旧对象令CHANGECG继承几何失败；
  按原生自动保留`表情_2`修复后，两种表情正确显示且这三项诊断仍在，见[`effects.md`](effects.md)。
- P4-UI初轮 mes-control 的 `wipe:3`、`wipe:4` 降级已由P4-FX共用转场实现覆盖；合并后的该流程要求无Missing。
  两套流程的具体诊断均保存在各自 `ui-result.json`。
- 原版鼠标细节、精确逐像素对照、现代 IME 候选窗口以及原生存档完整反向互通仍沿用相关研究/设计中的未决边界。

### 最终验收（2026-11-14）

合并基线为 `main@3bc553e`，最终实现提交为 `6333b81`（此前合入 SAVEINT、CMINT、TEXT）。
全部命令在 `wt/p4-ui` 执行，隐藏窗口自动退出，未调用桌面自动化或运行原版游戏。

| 检查 | 结果 | 日志（`tmp/p4-ui/` 下） |
| --- | --- | --- |
| `dotnet build` | 0 警告、0 错误 | `build-final.log` |
| 三个资源变量 + `LM_GPU_TESTS=1` + `LM_SOUNDFONT`，`dotnet test --no-build` | 363 通过、0 失败、0 跳过 | `test-all-final.log` |
| 清除上述五个变量，`dotnet test --no-build` | 307 通过、0 失败、56 跳过 | `test-no-resources-final.log` |

资源变量分别为 `LM_SAMPLE_GAME`、`LM_SAMPLE_EXTRACT`、`LM_OFFICIAL_DIR`；SoundFont 使用工作区的
`tmp/soundfonts/GeneralUser-GS-1.471.sf2`。测试设置 `LM_TEST_OUTPUT`、`LM_EVIDENCE_DIR`、`TEMP`、`TMP`
到 `tmp/p4-ui/`，无资源轮使用其 `without-resources/` 子目录隔离合成产物。

历史验收汇总为 `history-acceptance.json`，与两套截图/对象 JSON 对应：

| 工程 | VALUE（最新 → 最旧 → 向下键 → 滚轮 → 最新） | 返回前后页完成数 / 已读数 / 历史像素 |
| --- | --- | --- |
| 样例 | 146 → 0 → 22 → 76 → 146 | 6 / 8 / 700，逐项一致 |
| mes-control | 128 → 0 → 23 → 80 → 128 | 10 / 58 / 562，逐项一致 |

所有历史视口均为 `DisplayOnly=true`，返回正文的源位置、页、glyph 和可见文本一致。
VALUE 是全历史像素偏移，`ScrollY` 相对于本次拼接的首条记录，因此两者不必相等。
本节P4-UI初轮两套流程的 `Errors` 均为空；`Missing` 仅包含角色资源与当时的转场诊断。
P4-FX合并后复验及修复后的截图放`tmp/p4-fx/controls/`，最终数字另见`effects.md`。
