# 存读档接入（P4-SAVEINT）

## 当前结论与验收边界

**播放器自身的存档及官方 mes-control 原版槽位 → 新 VM 读档 → 继续运行已接通；任意原版槽位的完整互通仍有边界。**

输出使用原生 VF `save.dat`，有 `GAMESAVEDATA<n>`（v200）、`STATUSSAVEDATA`（Status103）和
独立 `save:` 资源。原生条目可以由 `SaveDatFile` 完整解析、再次逐字节写回。
但原生消息字形布局状态、部分组件字段和原生帧标志尚未全部映射，播放器的精确续行还依赖
同一 VF 内的 `LMPLAYER_VM_<n>` / `LMPLAYER_STATUS` 扩展条目。
**格式可解析不等于原版运行时能够正确恢复本播放器生成的槽位。**

官方 `mes-control/runimage/save.dat` 实测：18 个持久变量、已读信息、caption 和资源可导入；
槽位 0 的执行位置是 `00000001.lsb [pc=7]`（TextIns），消息组件页号 28，
`GlyphStateBytes` 为 4,049 字节。P4-TEXT 已恢复29个原生布局页、当前页28，并通过隐藏 Player 继续到 PC12，
没有重发已消费事件。半页字形状态要求重建布局匹配；详情见 [`text.md`](text.md)。未运行原版游戏。

## 文件与职责

| 文件 | 职责 |
| --- | --- |
| `Core/Formats/SaveDat/SaveDataCodec.cs`、`SaveSceneCodec.cs` | 同一字段 schema 读取和创建原生记录，创建时用空集合/零字段，支持已有 v138/v200 模板保留 |
| `Core/Vm/NativeSaveMapper.cs` | 有序变量、维度/标量区别、Extended、定宽 DB、原生字段克隆及字符串映射 |
| `Core/Vm/LmVm.Save.cs` | 请求提交、帧/等待/历史/已读、普通与持久状态分区、校验与恢复 |
| `Core/Vm/LmVm.SaveScene.cs` | 两个 base、递归组件/Cabinet、非可视对象、属性、队列、宿主资源重建 |
| `Core/Vm/LmVm.NativeControls.cs` | 原生 Control 输入/焦点事件与 PreviewMenu 回调、标志和分项状态 |
| `Core/Vm/VmSaveStore.cs` | 槽位与资源索引、只读导入、同目录临时文件 + 原子替换 |
| `Core/Vm/VmSaveSupplement.cs` | 源生成 JSON 的播放器续行补充信息，版本 1，与原生条目 SHA-256 绑定 |
| `Core/Localization/RuntimeTranslation.cs` | 脚本替换与名字表内存覆盖共用宿主入口 |

修改组件行为时，应同步扩展相应保存适配；不要把新的引擎状态只放在局部闭包/宿主缓存里。
新组件可以先保留原生记录中的未命名字段，再逐项补充经过证据核对的属性映射。

P6-VISUAL增加可选`SavedVisual`和`SavedCinema.Effects`：粒子出生/随机/发射时钟、火焰热量与冷却缓冲、
Wave相位及普通图像残像历史随companion保存；Memo复用控件的caret/选区并增加纵向滚动。
未使用这些状态时新增字段不序列化。原生type6/11/14/18/19映射属性和表达式，
不把模拟缓冲自定义塞进原生流；详细映射与互通边界见 [particles.md](particles.md) §5。

P4-FX增加可选PropertyMotion字段：初值、累计毫秒、目标身份、匿名标志随补充保存；已确认的原生type26字段同步写入。
Flip的两个参数、Source和DifferenceOnly随现有FlipState保存。BrightnessModel=1标记0…255/255中性；
旧无标记补充的加性值近似迁移为clamp(255+old,0,255)。详见 [`effects.md`](effects.md)。

## 时序与状态分区

1. `AttachSaves` 在 `LoadProject` / `Start` 前加载 Status；已有 scope 3 项再次声明不执行初值。
2. GameSave 指令先推进 PC 并登记请求，**本轮调度自然返回后**才提交；普通让出的命令从下一条恢复。
   活动事件继续执行无等待尾部，返回或显式Wait才形成保存边界；诊断指令预算截断不提交请求。
   REL-01曾因逐指令立即提交，把保存菜单事件的尾部写入slot；读档回调删菜单后尾部访问空数组而崩溃。
   修复和IDA时序见COMP-ACC2-02；新槽位无需跳过或伪造UI数组内容。
   `Page:标签` 通过现有 `Target` 解析为脚本路径和零基 PC 后写入槽位头，不把符号冒号塞给原生头。
3. 槽位保存普通变量（含同名局部项、OwnerDepth、数组维度）、普通 DB、组件树、Cabinet、
   历史、当前帧/调用栈、参数、sender、返回值、分支状态、暂停条件及事件队列。
4. 读档先校验原生条目与扩展的配对及脚本位置，再重建状态、资源和等待条件；
    AfterLoadScript 作为保存上下文之上的新 Call 帧执行，返回后继续保存的上下文。
    “优先”指先于被保存的正文续行；待发事件仍遵循调度状态，不等于全局禁止输入/事件（见下方 P5-SAVEFLOW）。
5. GameLoad 保留**当前** scope 3、持久 DB、已读标记；不重读 Status 来回滚这些内容。
6. GameSave 和正常 `Dispose`/Terminate 保存 Status；宿主使用 `using LmVm`。
   已完成文字页记入已读集合，ClrRead 清除集合及当前已读上下文。

VM 时钟不倒退。等待、打字时钟、Timer 和媒体延迟保存为相对当前时刻的剩余时间；
宿主音频按资源重新加载、设置循环/音量/位置/暂停。解码器、PCM、纹理和输入设备不进入快照。
诊断指令计数不回滚；日历仍由当前宿主时间产生。短音效重绕/静音等原生专门策略待继续对照。

历史现在保存已求值的独立文本，HistChar 的人名仅进入历史，不混入可见正文。
已有变量 glyph 的值、条件过滤结果、已显示 glyph 和页游标随扩展保存，恢复不再次求值或派发已消费事件。
P4-TEXT 已补齐 FormatHist / CallHist 的核心富文本和像素范围；容量等边界见文本设计。

## 原生映射与扩展内容

原生树保存已映射的字段；导入记录的其它字段作为模板保留。未变化变量保留原始 CP932 拼写、
Extended payload 和标志；未变化 DB 单元保留 NUL 后 padding、原列宽和非规范布尔字节。
普通/持久 DB 分开写入，GameLoad 恢复活动表名。未实现的变量引用记录保留并报告 `unimpl:save variable-reference`。

扩展包括：

- 原生条目对应的 Unicode 字符串和 DB 字符串，避免 CP932 无法表达的译文在播放器内丢失；
  原生条目使用游戏编码的替代字符，而非未经定义的 UTF-8 原生流。
- 尚未对齐原生字段的完整属性值、对象顺序/父节点、菜单项、文本 glyph/求值结果/进度。
- 帧分支状态、返回目标变量、事件去重键/来源、相对等待，以及随机数状态、临时变量名和系统值。
- 历史的脚本来源与跨组顺序；原生历史组本身也写入 slot。
- P4-CMINT 增补可选 Cinema / PreviewSelection 字段：CinemaPlayback 的 tick 精度位置、当前帧、完成 latch、
  已循环标志、捕获锚点和声音区间游标；预览菜单的选择索引、已播毫秒和完成标志。保持扩展版本1，旧条目缺少字段时采用既有源/Index。
  读档重新解析源，随机求值到原位置、重建当下活动音轨；不重放历史 Start / ONPLAYEND。精确续行仍依赖播放器扩展，
  未把这些新字段冒充已经确认的原生 Motion 内部存档布局。

扩展的版本/原生 SHA-256 不匹配时拒绝恢复，避免外部编辑原生槽位后误用旧续行数据。
P4-TEXT 写入原生 `GlyphStateBytes`，不嵌入自定义数据；原生 MessageData/历史 Formats 保存脚本和 glyph 范围。
已验证无 VM 补充条目恢复本播放器的半页文字。跨字体半页、冻结变量、Unicode、精确时钟及帧信息仍依赖补充条目。

## Cabinet 与表/裏

- 根据 COMP-LSC-03 的源/LSB 证据，统一 `BACKSURFACE="\x01"`；前景为空串。
  旧播放器内部 `"\x02"` 仍可归一为后台别名。
- SaveCabinet 只移动后台选中/反选的顶层对象，保留对象身份和孩子；复用同名柜，空选择不创建空柜。
- 柜内暂停文本/Timer/媒体停止期限，不更新、不发送 idle、不接受自动菜单/文字输入。
- LoadCabinet 移回后台，平移时间基准，最后一个孩子移出/删除时销毁空柜。
- 原生场景以 type 27 递归保存 Cabinet；播放器的隔离父节点在扩展中恢复。

## 存档目录、截图与宿主选项

Player 和 CLI `trace` 均支持 `--save-dir DIR`。默认：

```text
%LOCALAPPDATA%/LiveMakerPlayer/saves/<游戏目录绝对路径 SHA-256 前 20 位>/save.dat
```

按游戏目录区分；显式路径或默认路径落在游戏目录树内会拒绝。原游戏目录已有 `save.dat` 只读导入，
当播放器存档目录已有自己的存档时优先读后者。不会覆盖游戏目录中的原存档。
旧开发版使用程序旁的 `saves`；关闭播放器后可复制对应子目录到新位置，或显式指定旧目录。
写入先建立同目录唯一临时文件，成功后替换播放器自己的 `save.dat`。

`save:` VFS 直接挂到 VF 条目，保留完整前缀；SaveScreen 和 CopyFile 后立即可读。
SaveScreen 的 width/height 独立以 0 取对应屏幕尺寸，非正尺寸失败；输出无损 GAL。
deleteMode=1 在正常退出删除资源；deleteMode=2 的卸载行为尚未实现并报告缺口。
裸磁盘名字不写游戏目录；当前持久截图应使用 `save:`。`mem:` 不自动写入槽位。
GetSaveCaption 返回脚本 caption，支持扩展中的 Unicode，不合成日期/章节。

宿主接口例：

```csharp
using var files = GameFileSystem.Open(game, saveDirectory: saveDirectory);
using var vm = LmVm.FromGame(files);
vm.SaveGame(0, "chapter", "load.lsc:after");
vm.LoadGame(0);
```

## `--lang` 名字表与 Q6

RuntimeTranslation 在 DB 加载前调用 `CreateNameTableOverride`，从未套译文的原脚本验证名字锚点，
将 UTF-8 BOM 字节挂为内存 Translation 层。已有 `files/` 名字表优先，离线脚本也不重复套运行时译文。

`MemoryTable.LoadTsv` 仅对数据行做一次 `\n → CRLF`、`\\ → \`、`\" → "`，再按 TAB 分列；
表头和其它未知转义保持字面值，按 Unicode 逻辑字符处理，避免 CP932 尾字节误判。
DBDirectGetStr / HistChar 不进行第二次反转义；历史中的译名因此带实际换行。
名字图片仍由语言资源覆盖，不把历史代替字符串擅自用于图片标签绘制。

## 验证与复现

CLI 新增 `--save-at N`、`--save-slot N`、`--load-slot N`、`--script PATH`、`--lang LANG`。
到指定指令步数保存后，用新 VM / 新文件句柄加载，比较相对时间归一的续行指纹，失败返回 1。
指纹覆盖原生树与扩展，不含独立的持久 Status、资源、设备状态及诊断计数。

```powershell
dotnet run --no-build --project src/LiveMaker.Cli -- trace <game> --steps 30000 --instant-text --save-at 20000 --save-dir <player-save-dir>
dotnet run --no-build --project src/LiveMaker.Cli -- trace <mes-control/runimage> --load-slot 0 --save-dir <player-save-dir>
```

合成测试覆盖：多层调用/局部遮蔽/返回值/分支、数组、队列、文本事件不重发、历史名字 CRLF、
Cabinet 冻结/恢复、普通/持久变量与 DB、Unicode、未知字段/DB padding、损坏配对拒绝、
符号读档回调、SaveScreen 尺寸/资源、原版文件哈希不变、VF 完整逐字节重写。
资源门控测试分别在标题菜单（13,562 步）、标题之后（13,768 步）、对话中（21,734 步）保存到磁盘，
新 VM 指纹相同，再执行 3 秒无异常。各点的实际位置记录在工作区 `tmp/p4-saveint/*/checkpoint.txt`。

证据目录统一为工作区 `tmp/p4-saveint/`：构建/两轮全量测试日志、trace 日志、官方字段转储、
测试存档及 GPU 截图。不将资源或证据文件提交到仓库。

合并最新 main `f6cbb09`（含 P6-LSC `02997bb`）后的验证：

- `dotnet build --no-restore`：0 警告、0 错误。
- `dotnet test --no-build`，三个资源变量 + `LM_GPU_TESTS=1` + 指定 GeneralUser SoundFont：311 通过、0 失败。
- 同命令，五个变量全部不设：269 通过、42 跳过、0 失败。
- 样例 CLI 第 20,000 步保存，新 VM 指纹一致，继续到 30,000 步，0 异常、0 预算疑似循环；
  剩余缺口为既有 FormatHist、缺图及无头淡出，不把它们算作存读档已覆盖功能。
- 官方原版 slot 导入命令返回 1，报告上述 PC=7 的 GlyphState 边界；是未完成互通的可复现结果。

## P5-SAVEFLOW：恢复时序与流程矩阵

**第 8 槽空地图是 VM 调度缺陷，已修复。** `WhileInit / WhileLoop` 的磁盘 `NotUpdate=0`
不代表原生让出：两个类的虚方法固定返回 true。旧 VM 每轮循环等待一帧，令地图重建多等数百帧。
指定存档的无输入 trace 中，新地图菜单创建由 7488 ms 缩短至 432 ms；显式 Wait、Flip、预算与保存边界独立生效。
IDA、脚本位置、输入边界、截图证据及真机实验见 [P5 存读档研究](../research/phase5-saveflow.md)。

强断言另发现官方原版槽位的工具栏事件未映射：可见却不能打开菜单。已补齐有 getter 依据的
Control 输入事件与 PreviewMenu 回调/标志/分项状态，支持没有播放器补充条目的实际按钮操作。
官方系统菜单返回后临时禁用 SYSTEM 是脚本 pc12 的明确行为，矩阵同时检查这一禁用和 SAVE/LOAD 可用。

`mem:screen.gal` 在样例 `システムメニュー/ロード.lsb pc1`、GameLoad 之前由 SaveScreen 创建，
回调 `セーブ.lsb pc54/56` 用它做 50 ms 过渡。同进程或重启后**经过标题 LOAD 菜单**都会重新创建；
只有 `--load-slot` / 宿主直接读档且没有此前捕获时可能缺失，因为 mem 不写入 slot。
分类 `restored-transient-missing` 现在也覆盖回调及其 Call 子帧新请求的 mem 源，
普通脚本之后再次请求仍报正常缺资源。画面沿用原生透明 8×8 占位，不伪造背景或添加等待。

### 矩阵入口

`build/scenarios/sample-save-matrix.json`、`official-save-matrix.json` 各覆盖六个状态：

| 零基槽 | 保存状态 | 恢复断言与后续操作 |
| --- | --- | --- |
| 1 | 对话约 40% | 相同来源/页/文本前缀，仍在揭示，之后正常完成 |
| 2 | 完整页 | 文本、历史相同，已读不回滚；打开历史 |
| 3 | 选择等待 | 选择项与 SAVE/LOAD 可命中；实际选择或进入存档菜单 |
| 4 | 历史界面 | 历史文本及滚动条可用，关闭回到正文 |
| 5 | 样例地图 / 官方标题菜单 | 地图物件及七个指令项 / 三个标题项同时可命中；进入菜单 |
| 6 | 系统菜单 | 选项可命中；取消后回到正文 |

每行先保存、改变状态、同进程恢复；`restarts` 六个阶段由套件启动**六个新的 Player 进程**，
共享该次运行的隔离存档目录，并经过标题的 LOAD 界面恢复，不用启动 `--load-slot` 捷径。
矩阵 `save/load` 是宿主检查点入口，能够精确捕获半页；历史界面没有可命中的游戏保存按钮，
槽位 4 明确标记为额外诊断检查点，不宣称游戏允许在历史界面存档。
游戏自身的 GameSave 回调链另由 `sample-story` 的真实 UI 往返及重启阶段覆盖。

### 新断言

- `targets`：同一帧所有目标可输入，且通过真实最上层像素命中测试。
- `component + inputAvailable`：可见、前景、未暂停，至少一个输入区可命中。
- `textState`、`textFraction`：完整/部分显示与最低进度，排除空白前缀。
- `savedState`：保存时写测试 sidecar；恢复时检查相同来源/页、文本前缀不丢、历史逐项相等，
  已读为保存时集合的超集。sidecar 不参与 VM 恢复；报告增加消息状态及历史/已读数量。
- `timeoutMs`：恢复就绪通常限 1000 ms；官方选项开启动画使用 2000 ms。
  每个进程另有墙钟 watchdog，超时终止进程树，失败不启动后续重启阶段。

`sample-story` 现在要求地图物件和七个指令项在 1000 ms 内同时恢复，并实际打开系统菜单；
`official-continue` 检查原版槽位第 28 页“無論”、控件、历史与已读，打开回想并返回，继续到选择并操作。

## 下一步

1. P4-TEXT 已实现原生页状态及官方完成页恢复；下一步核对不同字体、变量跨行及半页 opacity 的完整同构恢复。
2. 逐类对齐控制/媒体/菜单字段、native Frame 标志与事件种类；原生待发事件和 Pause 批次不能只靠扩展。
3. native GlyphState 已写入；由协调者批准后用原版副本验证新生成槽位可读、AfterLoadScript 及音频/Timer 动态时序。
4. Cinema / Motion / 预览确认图、FormatHist/CallHist及PropMotion已接入可恢复状态；后续其它组件仍需要自己的状态扩展；目前未实现的行为
    不能因属性和未知记录被保存就视为已支持。
