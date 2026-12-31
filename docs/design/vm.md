# 无头表达式、VM 与 trace（P2-VM）

## 接入方式

所有时间都是宿主传入的**毫秒**，Core 不读取系统时钟、不启动线程、不等待真实时间。

```csharp
using var files = GameFileSystem.Open(gamePath);
var vm = LmVm.FromGame(files, new VmOptions { InstantText = false });
vm.Diagnostics.Trace += entry => HandleTrace(entry);
vm.Update(0);
vm.Update(16);
```

- `LmVm.FromGame` 从 LPB（没有时 LPR）读取分辨率、状态变量初值和启动脚本；没有工程设置的合成目录从
  `ゲームメイン.lsb` 启动。VFS 的释放仍由调用者负责。
- 集成宿主可用 `new LmVm(IScriptSource, options, encoding, textMeasurer, audio, screenCapture, system)`，
  再设置 `Files`、`LoadProject(project)`、`Start(reference)`。
- `VfsScriptSource` 缓存解析后的脚本，自动继承格式层的 LMU8 读取；`Transform` 是加载时变换入口。
  Player/trace 通过此入口验证并应用 `TranslationPackage`；合成测试可使用 `MemoryScriptSource`。
- `Scene.Objects`、`Scene.DrawOrder()` 暴露对象树、属性、菜单项、文本游标；普通同父同优先级对象按CP932名称字节序排序（COMP-KIT5-01）。
- 可视组件同名创建/改名先将旧对象保留为首个可用的`_2`及递增后缀，保留父子和motion身份，再对新对象设置后续参数；
  样例CHANGECG依赖`GetProp(name ++ "_2", …)`继承位置/Z。Timer/Sound/PropMotion继续替换，依据见COMP-FX-05。
  `TextPlayback.Text/GlyphIndex/PageIndex/VisibleText` 可供 Media 排版适配器使用。
- `GetProperty/SetProperty` 的参数是格式层 `PropertyType`；表达式的数字属性常量通过
  `PropertyDefaults.FromRuntimeId/ToRuntimeId` 转换，不能直接强转。
- `FlipState` 保存效果编号、开始时间、时长、方向和目标，`Progress(now)` 为线性进度。
  Player 在指令执行时改树，渲染器用更新前的合成图；原作挂起 Flip 完成才交换活动面，中途槽不能直接比树（[COMP-STEP4B](../compatibility.md#comp-step4b)）。
- `Input` 保存鼠标、键盘电平和边沿；`Update` 结束清除边沿。窗口宿主完成命中测试后调用
  `QueueObjectEvent`、`SelectMenu`。`AutoInput` 是 trace 的策略入口。

## 表达式与值

`ExpressionParser.Parse` 在已有 lexer 上生成 `LiveParser`，由 `ExpressionEvaluator` 统一执行。
支持字面量、系统变量、函数调用、多维下标、赋值、单目符号、算术/比较/位运算及 `++`。
文本入口缓存最多 4096 个表达式，递归 Calc 最深 64 层；未知的函数 ID 或已知但未实现的函数
走 `unimpl:func` 和默认值。未知函数名、非法语法、未声明普通变量仍是错误。

`LmValue` 是整数/浮点/布尔/字符串；运行时浮点用 double，原始 Extended80 的十字节保存仍在格式层。
比较按左值类型转换右值；算术临时结果保留原版的整数/浮点选择，目标变量接受类型转换。
`ValueReference` 保留数组元素和系统变量的左值，Delete/Insert、数组函数、输出参数不会丢回写。
普通数组检查秩和范围；`@ParamStr` 越界为空串。数组与标量的第一个元素共用存储，空数组的标量赋值
恢复一格；`GetArraySize(a,0)` 对应最后一个维度。

`LegacyByteView` 继续处理按字节的字符串函数。样例还使用 `Chr(149)` 等逐字节拼接 CP932 源码：
`LegacyChrCodec` 用内部未配对低代理码元暂存尚不能解码的字节，在连接时组合为完整字符。
这和 LegacyByteView 的通用首/尾残片不同；这些临时字节标记不应进入显示或文件写回。
已有的完整 Unicode 代理对不会被当作字节标记。

`Ord()` 对空串返回 0；非空时优先取同码页的 `NativeStringBytes.Original` 首字节，其次还原 `Chr` 暂存的单字节。
其余情况只按游戏编码转换首个 Unicode 字符；若 CP932 等游戏编码无法表示该字符（含字节切片占位符），则返回其 UTF-8 首字节。

函数实现分两层：

- `FunctionLibrary`：转换、算术、字符串、路径、数组、确定性随机数、Calc、VFS 文本读取、DB。
- `LmVm.Functions`：对象属性、组件列表与坐标、菜单状态、历史计数、宿主调用、调用栈操作。

171 个已编号函数均有分派和语义用例（见[函数库](functions.md)）；宿主相关函数的成功与否由宿主返回，
无头默认不会开启 URL、设置壁纸或导出到玩家目录。`GetSaveCaption` 在无存档宿主时为空。
已读/历史/存档的实际契约分别见[文字](text.md)与[存档](save.md)。

## Q7：变量与调用

详见 COMP-VM-01。当前规则：

| Scope | 生命周期和可见性 |
| --- | --- |
| 0 Global | 所有例程可见；返回不删除 |
| 1 AutoDestroy | 被进一步调用的例程可见；仅在创建者调用深度返回时删除 |
| 2 Local | 仅创建深度可见，同名全局被遮蔽；进一步 Call 看不到该局部 |
| 3 Status | 非局部可见，已有状态变量跳过初值表达式，Reset 保留 |

非局部 VarNew 遇到同名非局部项会复用并重新初始化，不转移最初的销毁归属；局部声明只复用
同名同深度局部。Call/事件独立保存参数、sender 和返回值；返回时恢复调用者上下文。
`@Result` 写回 Call.Result 指定的左值。参数不是 `Param1..N`。

普通 Return 的查找/清理路径有 IDA 证据。`DeleteStack`、事件内 PCReset 的栈删除和深度重排
采用保持剩余帧所有权一致的实现；异常嵌套/状态存档交错尚未逐项原版对照。

## 调度、文本与事件

- 调用栈保存脚本、PC、分支状态和挂起 Wait；数值跳转目标是**指令索引**，不是 LineNumber。
  `While.End == 0xFFFFFFFF` 表示 EOF；`:标签` 与 `.lsc:标签` 由脚本名/标签名分别处理。
- Wait 的条件为真时等待，条件变假或正数超时到达后结束；Time=0 没有超时。
  StopEvent 为真期间通知保持在队列中。
- 根执行遇 `NotUpdate=0` 让出本轮；事件处理连续执行到等待/返回。每轮还有指令预算，耗尽会让出，
  常规预算耗尽发出 `suspected-loop`。它是嫌疑提示，不是数学意义的死循环判定。
- Timer 每轮至多触发一次，周期 0 每个 Update 可触发一次，不补发快进中跳过的每个周期；
  同一普通组件事件在队列/执行中去重，文本 ONNOTIFY 批次的不同载荷不去重。
- 文本按 glyph 时钟揭示。连续事件收到 END 或非事件 glyph 截批；每轮提交一批，保留空 END 边界。
  在待通知字符延迟完成后入队。参数拆行复用格式层的 TStrings 规则。
- 事件处理可以被后续事件打断，但只在等待/调度让出点；合成 `A, B(END), C` 的测试中，A 等待时
  B、C 可以执行，A 恢复时仍拿到自己的参数。**精确原版帧时序仍是推测**，不是已完成动态对照。
- Page 停止当前页并发 ONPLAYEND，`PR_INDEX` 改变继续下一页；Clear 清除并开始下一段。

  ONPLAYING 是本轮新增字符，ONPLAYSTART 带已读状态（未读 `"0"`）。FormatHist/CallHist 已有命名格式、像素索引与只展示模式；已读在页完成、ONPLAYEND 前提交，见 [文字设计](text.md)。

- 无通知脚本时仅补充 PAUSE 等待点击；未知载荷记 `unimpl:event`。游戏带通知脚本时不根据事件名
  重写其逻辑。

## 场景与宿主边界

对象提供属性存储、父子关系、优先级、表/裏、菜单项和组件种类。GAL 的尺寸/帧数/延迟通过[仅读结构](../formats/gal.md)取得，
VM 只缓存元数据；合成器负责自己的像素缓存。字符串属性/样式保存下来不表示 Core 已完成渲染。

Cabinet 按手册移动裏画面的指定/排除对象，加载回裏，空柜删除；柜内不更新、无 idle，声音暂停，
恢复时补偿虚拟计时。P4-SAVEINT 已补磁盘持久化；Cinema / Motion 续行由 P4-CMINT 扩展，见 `save.md` 和 `cinema.md`。

| 接口 | 无头实现 | 集成注意 |
| --- | --- | --- |
| ITextMeasurer | ASCII 半字宽/CJK 全字宽的确定性估算 | 换成 Media 的真实布局；Ruby/图片和自动装满分页由 Media/Player 适配 |
| IAudioHost | OGG granule、WAV 字节率、MIDI tempo-map 的静音时间线 | 不读声卡时间；位置/时长为毫秒；音量 0–1、平衡 -1–1 |
| IScreenCapture | 返回 null，SaveScreen=false | 实宿主返回 RGBA，再由 GAL 编码器写 VFS |
| ISystemHost | 一个显示模式、无存档标题、外部操作 false；只允许 mem→mem 复制 | 可替换为带独立 save 挂载的宿主 |

MediaPlay 回到起点；MovieStop 的零延迟删除立即生效，延迟删除保持虚拟等待；无头淡出推进至结束后停止，暂停冻结淡出时钟。
非循环声音的AUTOSCRAP结束即删除且不发ONPLAYEND，普通声音才保留并派发，见COMP-ACC-01。
MIDI无头/混音宿主均默认从原生首事件重复，CC111只作为显式扩展，见 [`audio.md`](audio.md)。
LCM/LMT 的虚拟时钟、完成事件和声音见[时间轴](cinema.md#循环与声音)；PropMotion 独立更新、等待和保存见[属性动画](effects.md#1-propmotion)。
声音属性单位与手册存在冲突，见 COMP-INT-01；不要仅因 Media 使用 TimeSpan 就把脚本值乘 10000。

## trace

```powershell
dotnet run --project src/LiveMaker.Cli -- trace <Game.exe或目录> --steps 200000 --time-ms 180000
```

- `--steps` 指令数上限；`--time-ms` 虚拟时间上限；`--frame-ms` 默认 16。
- `--click-ms` 默认 160，交替按下/释放；`--choice` 默认 0，是可用选项的零基序号。
- 自动选择键盘可操作的预览菜单或普通菜单，避免把消息框工具栏当选择支；这是无头策略。
- 默认输出页位置/长度、选择和汇总；`--show-text` 输出正文；`--events` 输出批次/派发；
  `--instructions` 输出指令；`--instant-text` 省去打字机延迟；`--encoding` 传入明确编码。
- 未实现项按种类/名字聚合，保存次数和第一次位置；异常保留当前位置并使退出码为 1。
  正常到达预算返回 0，不等于游戏已经结束。

P4-ACC新增：`--coverage FILE`写指令/两类函数/事件/脚本/源页段的JSON覆盖率与未覆盖来源，控制台有摘要。
`--fast`保持CTRL并瞬显文字，未显式指定click-ms时每帧交替点击；脚本继续决定快进许可。
`--choice-mode fixed|rotate|random`、`--seed`、`--choice-prefix N,N,...`和`--prefer-choice REGEX`控制确定性选择；
`--save-on-exit`保存探索检查点，`--load-slot`可换策略分叉。`--stop-after-pages N`按本次新增布局页数停止，`--quiet-pages`只保留汇总。
无头输入还会激活覆盖逻辑屏幕中心的新按钮；任意位置、拖动、编辑框/右键仍需场景自动化。

覆盖分母是全 VFS：加载不计执行，静态/自然路线/直接重入冒烟/合成测试分别报告。`trace-smoke` 在启动基线独立进脚本/标签；缺参数、sender 或场景不能当作原路线故障。`trace-explore` 在菜单前存有界检查点（[D-P4-ACC2-01](../decisions.md#d-p4-acc2-01)）；`--fresh` 正式路线与研究续档的区别见[重放合同](release.md#route-preparation)。

- `evt3` 夹具的两项普通结果变量须显式声明，不能沿用原型的隐式变量扩展。

[原始证据与阶段记录](../archive/docs/design/vm.md)。
