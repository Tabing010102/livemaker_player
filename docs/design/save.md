# 存档：状态分区、重建顺序与验收

原生 `save.dat` 是 VF，含 `GAMESAVEDATA<n>`、`STATUSSAVEDATA` 与独立 `save:` 资源。[磁盘格式](../formats/savedat.md)描述 Status103、游戏槽 v138/200/202；新槽默认 v200。原生字段可读写、Player 精确续行、原作能读新槽并推进是三个独立判据。

## 时序与状态分区

1. `AttachSaves` 先于 `LoadProject/Start`；恢复 Status 后重声明 scope3 不执行初值。当前已读、scope3 和持久 DB 不随 GameLoad 回滚；GameSave、正常 Dispose/Terminate 写 Status，宿主应释放 VM。ClrRead 清集合与当前已读上下文。
2. GameSave/GameLoad 登记请求、自然调度出口提交；非等待事件先执行尾部，显式 Wait 可存活动帧；诊断预算截断不是出口。让出的普通命令从下一 PC 恢复。回调 `Page:标签` 先转脚本路径+零基 PC，再写原生头（[COMP-ACC2-02](../compatibility.md#comp-acc2-02)）。宿主 `SaveGame/LoadGame` 立即取样。
3. slot 包含普通变量（同名、维度、owner）、普通 DB 与活动表、两个物理面及非可视对象/Cabinet、命名历史、脚本/帧/参数/返回值/sender、等待和事件队列。校验 PC 与配对，再重建；在保存上下文上 Call AfterLoadScript，返回后继续。它优先于原正文，不意味着全程锁输入或先于全部待发事件。
4. 等待/打字/Timer/媒体保存相对剩余量，VM 时钟不倒退。重载资源、音源位置/循环/音量/暂停；不存 PCM、解码器、纹理或输入设备。Sound 的 PlayState 不是 bool，MuteOnLoad 与 RewindOnLoad 各自应用；不能由书签反推设备状态或淡变包络。

## 原生映射与扩展内容

`SaveDataCodec/SaveSceneCodec` 共用有序 schema；以导入记录作模板，保未知字段。`NativeSaveMapper` 保未改变量 CP932 字节、Extended80/标志，DB 的列宽、NUL 后 padding 和非规范 bool；未实现引用保留并报 `unimpl:save variable-reference`。`LmVm.Save*` 管分区/时序、递归树与宿主重建，`LmVm.NativeControls` 管输入回调，`VmSaveStore` 管 VF 索引和原子替换。新增组件需同时定义保存适配。

同一 VF 内的可选补充 `LMPLAYER_VM_<n>` / `LMPLAYER_STATUS` 使用 camelCase JSON，必填 `"version": 1`。`nativeHash` 是对应原生条目最终字节的 SHA-256。变量名、对象名和 `@HistoryMaxCount` 等字典键保持原样。原生 CP932 无法表示的字符写作替代字符，`strings` 和 `databaseStrings` 保留原文。

加载时若 JSON 解析失败、版本缺失或不符、摘要不匹配，记录补充键和原因，按原生条目恢复。原生数据损坏或 PC 越界仍会失败。槽位列表只读 `version`、`nativeHash` 和 `strings[0]`，版本须唯一且为整数 1；校验失败则显示原生标题。

游戏槽的状态映射：

- 属性、对象身份/顺序、独立菜单项、事件去重与分支/返回目标、随机/临时名/系统值。原生控件恢复鼠标键盘/忽略模式、光标/单焦点、PrevMenu 回调及 Enabled/Visible/Selected；物理活动面由 Scene `+44h` 选，type8 Idle 在 `+180h`。普通 HandleKey getter 读 `+A1h`，Edit/Memo 恒真，序列化仍取原字段。
- v138 的变量值栈保存在补充的 `legacyVariableStack`，从 v139 起使用原生 `VariableStack`。调用栈统一从 `Project.Frames` 和当前 `Project` 恢复，待派发事件的属性号为 `EventType + 1`。
- 文字已求值/过滤/已发事件、布局游标与冻结历史顺序；原生 MessageData/Formats 是脚本+glyph 范围、`GlyphStateBytes` 是原生树，不塞自定义数据。完成页依 Reported，半页以布局/opacity 匹配，见[文字恢复](text.md#原版-glyphstate)。已派回调不重发。
- Cinema tick/当前帧/完成与循环标志/锚点/根音轨游标，确认动画独立进度。重新解析、定位到当前帧，仅恢复活动音轨，不补往期 Start/ONPLAYEND。v202 原生逐轨属性需宿主素材轨数。PropMotion 保存首次捕获、匿名/目标身份、累计 ms；type26 已证字段入原生流。Flip 存两参数/源/DifferenceOnly。亮度按 0…255 恢复，255 为中性。
- `SavedVisual/SavedCinema.Effects` 保粒子/LCG/发射、火焰缓冲、Wave 相位、历史 pose；空字段不写。原生 type6/11/14/18/19 只写已证属性/parser。Memo 原生冷读回顶部，不存 caret/选区/视口；匹配补充恢复 UTF-16 caret/anchor、像素 Scroll（含显式 0）。以无输入首帧判，不能用较晚截图代替（COMP-STEP4D）。

## Cabinet、目录与截图

- `FRONTSURFACE` 对应空串，`BACKSURFACE` 对应 `\x01`。SaveCabinet 从裏移选中/反选的根，保身份及子树，可复用同名柜，空选择不建空柜。柜内冻结文本/Timer/媒体期限，无更新、idle 或输入；LoadCabinet 移回裏并补偿时钟，移出/删除最后孩子即销毁。原生 type27 递归入 slot。
- 存档位置有三种模式。`game-data` 将每游戏数据放在 `<游戏目录>/lmplayer_data/`，原生档和脚本导出位于 `lmplayer_data/save/`；`player-data` 使用 `data/saves/<游戏目录绝对路径 SHA-256 前20位>/`；`game-native` 直接读写 `<游戏目录>/save.dat`，其 Player 专属数据和导出位于 `lmplayer_data/`。`--save-dir` 是显式自定义目录，允许位于游戏目录的子目录，但不能等于游戏目录或其祖先。只用同目录唯一临时文件替换 Player 自己的档。
- `game-data`、`player-data` 和自定义目录各自读取目标 `save.dat`。目标文件不存在时，`VmSaveStore` 只读导入游戏根目录的原版 `save.dat`，后续保存写入目标目录。`trace --fresh` 要求目标存档文件不存在，禁止载入槽位并跳过原版导入。`game-native` 首次覆盖已有原版档前，在 `lmplayer_data/save.dat.orig.bak` 原子保存原档，后续写入不覆盖备份。
- `player-settings.json`、`snapshots/`、`screenshots/` 和 `cache/` 位于[每游戏数据根](release.md#data-paths)。`game-data` 与 `game-native` 共用 `lmplayer_data/cache/fonts.json` 和 `lmplayer_data/cache/snapshot-sha256.json`。存档目标不可写时，Windows 回退到 `%LOCALAPPDATA%\LiveMakerPlayer\saves\<hash>\` 并告警。
- 解析优先级为 `--save-dir`、`--save-mode`、`LM_DATA_DIR` 的 `player-data` 隔离、当前游戏覆盖、全局默认。`data/settings.json`（`"version": 1`）的 `saveLocation` 保留未知字段，省略默认 `game-data` 和空的游戏覆盖。loose VFS、资源枚举和快照哈希均排除游戏内的数据和存档目录。
- `save:` 完整键挂原生 VF；SaveScreen/CopyFile 后立即可读。width/height 分别以 0 取对应屏幕尺寸，非正结果失败。deleteMode=1 正常退出删除，=2 卸载未实现并报告。GetSaveCaption 返回脚本原 caption（含补充 Unicode）。`mem:` 不自动持久化，普通资源不写游戏目录。
- **P4-S01、P4-S02**：`calc.html` 与 `185D49..1860C0` 确认 SaveScreen 重绘逻辑表/裏，24bpp GaleX200、原始平面 CompType=1/Level=70，非 JPEG，滤核未知。Player 最近邻、zlib+独立 alpha。样例先拍正文再建菜单，全屏与双轴 0.25 缩略图先在 mem:，保存时显式复制到 save:。
- Q6 的 UTF-8 BOM 名字表覆盖在 DB 加载前生成，物理 `files/` 优先。仅 TSV 数据行反转义一次（再按 TAB 分列），DBDirectGetStr/HistChar 不再解，名字图独立。见[译包](localization.md)。

## P5-SAVEFLOW：恢复时序与流程矩阵

样例 WhileInit/WhileLoop 虚方法固定继续，磁盘 NotUpdate=0 **不**使每迭代等一帧。真实 LOAD 在 GameLoad 前 SaveScreen 建 `mem:screen.gal`，AfterLoad 以其做50ms Flip；重启后经标题 LOAD 也能捕获，`--load-slot` 直读则可能没有。仅恢复过程、回调及其子帧里缺失的 mem 透明占位并记 `restored-transient-missing`，后续普通请求仍报缺失。官方系统菜单取消后脚本先禁 SYSTEM，不能强启所有控件。

测试 `sample-save-matrix` / `official-save-matrix` 分别存→改变→恢复 1 半页（约40%）、2 完整页、3 选择等待、4 历史、5 地图/标题、6 系统菜单。同进程后各用新进程/同一隔离档经标题 LOAD。宿主检查点可精确捕获半页/历史，不证明游戏 UI 允许此时保存；`sample-story` 用真实 SAVE 回调。`official-continue` 从附带槽0（v138，29页，第28页「無論！」）恢复、操作控件到下一选择。

`targets` 要同一帧所有目标顶层命中；`inputAvailable` 要可见、前景、未暂停且能命中。`textState/textFraction` 判实际揭示；`savedState` 旁车只断言同源/页与前缀、历史逐项相等、已读为超集，不参与恢复。地图七项通常限1000ms、官方开场动画2000ms，每进程另有 watchdog。trace 的 `--save-at N --save-slot N` 以新 VM/句柄复读，比相对时钟归一后的 slot 指纹（不含 Status、资源、设备、诊断），失败退出1。

原版重存与冷读以[实验索引](../verification/README.md#实验索引)为准：官方标题23在入口、57等待、54原生自写；取可操作的槽而非 Flip 中段。非空 PushVar+普通 DB 的14原生自读也失败；正向为嵌套调用 Push 前48→原版重存24→Player 冷读/回调再 Push/Pop。保留两代输入，不由单一错误框推定字段。

### RJ01017228 用户实机对照

在独立可写游戏副本及存档副本操作。选择原版生成的 10、12，经蓝色 LOAD 菜单确认，各录制确认前到正文出现后 1 秒；以 60 fps 逐帧比较第一张过渡图与刚选择的蓝菜单，记录是否出现绿色保存菜单、淡出时长、下一次翻页是否可操作。Player 另测 20；原版加载 Player 槽属于互通验证，应先确认能读，再比较画面。额外在隔离槽记下本机时间、暂停或变速后保存，核对新标题 `yy/MM/dd HH:mm`。

原生 DB 字节探针：在独立小工程建一列 `v char 2`，插入 `Aあ`，在保存前与冷读后各记录 `Length(DBGetStr("v"))`、`FixStr(DBGetStr("v"))` 并另槽重存。静态预期长度 2、修复后为 `A`、两槽字段均 `41 82 00`；若长度为 1 或字节变为 `41 00`，记录运行时版本与原始槽供对照。屏幕上残字的具体字体外观不作为字节判据。
