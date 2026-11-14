# Q2：原版存档、Cabinet 与 VM 状态边界

核实日期：2026-11-14。P4-SAVE；静态逆向使用独立会话 `livemaker_save`、
`tmp/ida_save/Game_runtime.exe.i64`。未运行原版游戏。
地址均为 ImageBase `0x10000` 的 VA。字段规范见 [savedat.md](../formats/savedat.md)。

## 结论先行

1. **原版保存场景对象树，包括 Cabinet 内的对象**，也保存普通变量、调用/事件上下文、
   文本与历史、声音/定时器/属性动画的可序列化状态。不能把它缩减为“脚本文件 + PC + globals”。
2. **Cabinet 是内存中的 Control 容器，SaveCabinet/LoadCabinet 是移动对象**，不是拷贝快照或磁盘读写。
   它作为对象树的一部分随 GameSave 持久化，没有另一个 cabinet 文件。
3. **scope 3 是持久变量**。它们和已读记录、持久 DB 表放在 STATUSSAVEDATA；GameLoad 不回滚这些变量。
4. 存读档界面的脚本在原生恢复之后继续处理 Cabinet、菜单和音量。引擎恢复对象与脚本恢复 UI
   是有先后关系的同一流程；只做其中任意一半都不兼容。
5. 截图是脚本显式保存的独立 `save:` 资源。`mem:` 文件不属于 slot 的自动快照。

**Q2 的设计问题已解决**；真实 v200、非空 PushVar 栈和播放/定时动态边界仍需要对照实验。
下面区分已确认的数据格式与未充分验证的动态行为。

## 1. 第一来源与证据

- 官方 `file.html` 的“ゲームセーブ”：任意编号（制限なし）；恢复后从下一行开始；
  可指定读档后优先 Call 的页面；表题必须非空并可由 GetSaveCaption 查询。
- 官方 `object.html`：“キャビネット保存/復帰”：后台组件移动到命名柜中；不绘制、不更新、
  不发生 idle；同名柜复用；柜空时自动销毁；目标列表或反选列表由命令控制。
- 官方 `calc.html`：持久变量在首次启动初始化，启动恢复、结束保存，不受玩家 GameSave/Load 回滚；
  SaveScreen 的 `mem:` 资源在结束时销毁、不可自动存档，`save:` 写入 save.dat。
- 官方真实样本：slot v138 中有名为“キャビネット”的 type 27 节点，三个直接孩子，
  包括背景、消息框土台及脸图；消息框土台内部仍有 PrevMenu、Scrollbar、Mes 和消息光标。
- IDA 保存主链：`0x18DD5C` → Scene VMT `+0x620` → `0x10F040` History →
  `0x18C7E4` Project → `0x17E430` ordinary variables → `0x10C2E8` ordinary DB。
- 与 livenyan 的差别：其 `NySave103\0` 是自定义格式；Status float 写成 8 字节并忽略数组，
  原生则为 10 字节 Extended 和带维度的数组。不能把该实现当作原版 slot codec。

## 2. 到底保存了什么

| 状态 | 原版存储 | 对 VM 的建议 |
| --- | --- | --- |
| 普通全局、自动销毁、局部变量 | type/name、维度/元素、引用、Persistent、Flag24、CallDepth、Local | 保留有序变量项和作用域元数据，不能只用一个按名称去重的 map |
| 持久变量 | STATUSSAVEDATA，slot 不含；类型 3 指令标志映射到变量 `+0x25` | 单独的持久变量集合；GameLoad 保留当前值，首次定义才初始化 |
| 当前 PC、执行状态 | Project 的 Script/PC、暂停标志、调度状态与 WaitMode | PC 用编译后数组索引，不与源码行号混用 |
| 调用栈、事件嵌套 | BaseFrame + Frames，参数数组、sender 名、返回值、暂停命令 blob | Frame 持有独立参数/返回值/暂停状态，sender 用对象名重连 |
| 根场景与对象树 | 两个 base、递归 typed children、非可视对象列表 | 建立两棵 root 与独立非可视集合；重建对象后再连引用 |
| Cabinet | type 27，与普通 Control 共享格式，递归保存孩子 | 用改变父节点表示退避；保持对象身份，不创建重复对象 |
| 文本播放 | TpWord 运行设置/源串、消息页、页进度、回调；按 glyph 布局的状态 blob | 与静态 TpWord glyph 模型分开；恢复游标、批次与渐显状态，而非从页首重放 |
| 历史 | 命名历史组、每条文本/命令/页/时间、格式与附加数据 | 独立 history 状态，不依赖重新执行脚本重造 |
| 已读 | STATUSSAVEDATA 的脚本→命令数组/页数组及当前已读上下文 | GameLoad 不把全局已读进度退回 slot 的时间 |
| 声音、视频、Cinema | 资源路径、位置、播放/循环/重绕/静音等标志 | 不保存解码器指针/PCM；宿主按路径重建并根据策略 seek/play |
| Timer | 脚本、间隔和标志；未写上次更新时间 | 读入时以新虚拟时钟建立计时基准，不照搬进程 tick |
| PropMotion | 目标名、属性、目标/初始 Extended、时长、类型及状态值 | 保存补间逻辑状态，目标名重连 |
| 待派发通知 | Script、sender、事件种类、深度、参数数组 | 队列也是快照的一部分，不应把恢复后的所有事件重新触发 |
| 数据库 | slot 保存普通表；Status 保存持久表；列宽/类型、逐行字节、选择项 | 表的持久性独立于一般变量作用域 |
| PushVar 栈 | v139+ 的自描述变量组串接（type 是 i32） | 与调用栈及 `mem:` 资源分开建模 |
| 标题 | slot header 第一条长度串；单独缓存供 GetSaveCaption 查询 | 原样使用脚本生成的 caption，不自动补日期或章节 |
| 截图 | 独立 VF 键 `save:...`，脚本显式 SaveScreen/CopyFile | save: 资源库独立于 slot；改一个槽不删除其它资源 |

### 没有自动保存的内容

- 任意 `mem:` 文件、散文件内容、纹理、解码音频、Windows 句柄及设备状态。
- 系统变量对象本身不通过普通变量表保存；有少量明确的系统尾字段和专门状态结构，
  不能把所有 `@...` 当普通变量序列化。
- 以 `\x01` 开头的引擎私有子对象不通过递归孩子列表保存；两个 base 自身由专门入口保存。
  `0x16D3C0/0x1703C8` 还检查父对象的虚方法筛选条件；该条件的所有派生类语义尚未完全命名。
- Timer 的上次更新时间被读入时的当前时刻代替（`0x135834`）；这不是进程内存的逐字节快照。
- 声音恢复有显式策略：`0x135384` 根据重绕/静音标志处理位置；`0x135258` 对短的非循环播放
  还有状态归一分支。不能承诺“所有短音效按同一采样继续”。

## 3. GameSave / GameLoad 的时序

`TComGameSave_Execute (0x18FBCC)` 先推进 PC，将 slot/读档后脚本/标签/caption 放进运行时请求字段。
它不在 Execute 函数里立即写 VF。主循环 `0x1B52A0` 调用 `0x18DABC` 处理这些延迟请求。
因此应在 VM 的相同调度边界提交快照，不要让文件 I/O 截断正在进行的原子指令更新。

P4-ACC2 / REL-01补充：这里的边界是 `TProject_RunScheduler` **返回后**，而非GameSave Execute后立即提交。
`1B5323`调用18DAAC/18C5CC，`1B5364`才调用18DABC；活动事件内NotUpdate=0仍继续无等待尾部。
旧VM逐指令提交导致样例保存菜单事件在读档后继续访问已被AfterLoad回调删除的菜单；现已修复，真实38步UI往返通过。
详见COMP-ACC2-02及 `phase4-acceptance.md` §8。

`0x18E000` 的恢复主序：

1. 打开 VF 的指定 GAMESAVEDATA 条目，读取版本、caption、读档后 Call 目标。
2. 清理/重建场景，恢复两个 base、可视树、非可视对象、通知队列及焦点名。
3. 恢复命名历史组。
4. 恢复 Project、BaseFrame、Frames、参数/sender 和当前暂停指令。
5. 若设有 AfterLoadScript，将刚恢复的上下文压成返回帧，切换到该脚本/标签。
6. 恢复非持久变量和普通 DB；保留当前持久变量/表。
7. 遍历消息组件并执行 `0x130E48`：重建文字布局后应用逐页/glyph 的保存状态，再清理临时恢复流。
8. 后续调度执行 AfterLoadScript，返回后继续保存的上下文。

活动指令的 `live100` 数据没有 opcode。格式读取器必须拿 Script/PC 查询原始脚本；
对独立分析工具提供明确 resolver，比“默认猜 TextIns”更可靠。官方样本 resolver 是
`00000001.lsb, PC=7 → TextIns`（同名官方 `.lsc` 的文本插入位置可交叉核查）。

### 与样例小说系统的关系

`dump-lsb --show-text` 显示：

- `ノベルシステム\システムメニュー\セーブ.lsb` 第 41 源行（命令 35）调用 GameSave，
  AfterLoadScript 为自身，Label=46（“ロード後コール”）。
- 第 42 行显式 `CopyFile("mem:__savescr.gal", "save:__savescr" + slot + ".gal")`。
  所以截图并不是 GameSave 隐含动作。
- 读档回调先 `LoadCabinet("キャビネット", TRUE, [])`，再调用“音量再設定”，
  删除存档菜单/标题/菜单背景，然后处理屏幕转换。
- `ロード.lsb` 先检查 GetSaveCaption 非空，保存当前画面到 `mem:screen.gal` 供转场，最后 GameLoad。

这解释了为什么真实 slot 中同时保存“被退避的游戏场景”和“存档 UI”：
原生恢复是完整对象恢复，回调随后把 Cabinet 里的对象移回并清理 UI。
播放器若只保存显示中的对象，Cabinet 中的正文场景会丢失；若读档时擅自丢掉菜单，
又会跳过脚本原有的恢复和转场过程。

## 4. 位置、命名与 Status 生命周期

`0x18E6E8` / `0xCEF84` / `0xCEE28`：

- 有启动参数时，从第一参数作为目录加尾分隔符，拼 `save.dat`（工程/测试运行路径）。
- 常规独立运行从 EXE 所在目录尝试 `save.dat`，通过短期 `save.dat.$$$` 文件检查可写性。
- Windows NT 平台下对 Program Files 路径还有特殊回退；不可写时进入
  **CSIDL_LOCAL_APPDATA (0x1C) / 清理后的项目标题 / save.dat**。
- 标题来自 LPB 配置的 `+0x08`（初始化赋值 `0x18D295`）。
  非法文件名字符 `\ / : , ; * ? " < > |` 替换为 `_`，路径末尾加 `\`。
- 回退位置若没有文件，会尝试从原游戏目录复制已有 save.dat；结果路径在运行时缓存。

本项目仅提供显式路径格式 I/O；宿主应遵循计划，写入播放器自己的存档目录。

Status 在启动 `0x18D060` 内加载；正常关闭 `0x18D9F0` 调 `0x18DB04` 写回；
GameSave 的 `0x18DF44` 提交 slot 后也调用 `0x18DB04`。GameLoad 路径没有重新加载 Status。
截图等 `save:` 条目在启动时被重新挂到资源归档层（`0x18D5BB..0x18D648`），前缀不删除。

## 5. 还需协调者安排的验证

1. 生成当前 v200 的真实存档：嵌套 Call/局部变量、带 Cabinet 的读档、音频重绕/静音、Timer/PropMotion、
   非空 DB 和 PushVar/PopVar 各一例；从 `tmp/` 的原版副本运行，保存前后记录预期。
2. **PushVar 的原版加载疑点**：`0x17E65C` v139+ 路径对每个栈流调用 `0x23460`，
   后者把源流 rewind 到 0 并读完整流；与写入时直接串接自描述变量组不对称。
   静态代码提示原版非空 PushVar 存档可能有缺陷，但未经动态实测，暂不下“所有版本都损坏”的结论。
   本 codec 按写出结构解析完整组，不人为添加长度字段。
3. `GlyphStateBytes` 的内容依赖重建的布局树。格式层保留完整块，VM 接入时应按
   页/字符/变量节点结构消费，验证渐显及 pending END 批次，不以“回到页首”替代。
4. 大量 `Native_XXX` 字段已确认字节顺序，PR 属性名称尚未全部对齐；不要把字段偏移当 PR ID。

## 6. Q6 补充：事件脚本差异及名字表换行

对照对象：样例 `ノベルシステム\メッセージボックス\イベント.lsb`（v117，895 个编译命令），
官方 ADV-TYPE1 `イベント.lsc`（XML Version=200，950 个 Item，包含注释）。
LSC 的 While 初始化/递增在 LSB 被展开为 WhileInit/WhileLoop，不能把这种数量差异当作游戏逻辑修改。

### 事件集合

两者共有 41 个事件分支，顺序一致：
PAUSE、SELECT、MENU、NOREPAGE、TEXTPAUSE、ANIMEON、ANIMEOFF、CHANGECG、CREATECG、DELETECG、
CGBASEDIR、NAMELABEL、FACE、MESON、MESOFF、WAIT、WAITPLAY、PLAYSND、STOPSND、PAUSEMEDIA、
RESUMEMEDIA、CHGVOL、MENUENABLED、MENUDISABLED、CLEARHIST、PLAYMOVIE、STOPMOVIE、LOCK、UNLOCK、
INPTEXT、SETWALL、OPENURL、TEXTCLEAR、QUAKE、QUAKESTOP、SAVELOADENABLE、SAVELOADDISABLE、
CGCHARNEW、CGCHARCHG、MESEND、MOTION。

官方另有 REPLAYSND，记录重放声音的名称、源、音量；样例没有该分支，也没有新增事件名。

### 主要差异

| 分支 | 官方模板 | 样例编译脚本 |
| --- | --- | --- |
| NAMELABEL，已存在对象 | 更新 Source 后还更新 Left/Top（官方 Item 395/396） | 源行 370–372 仅更新 Source；首次创建才设位置 |
| NAMELABEL，共通 | 参数不足删除；补 `.gal`、名字目录；`?` 前缀经“文字列計算”；以图片对象显示 | 同样流程；不是用 DB 的字符串直接画当前名字 |
| CREATECG | 扩展参数 14/15/16 用于翻转/alpha；Cinema 参数 17 交“シネマプロパティ更新”；有翻转 offset 修正 | 相应 SetProp/Call 块缺失；图像创建分支使用 FALSE 的翻转值 |
| CHANGECG | 对替换分支补翻转 offset 与 CG 模式 flag 调用（Item 103–111） | 缺少该局部补充块；不能推断整个游戏不记 CG |
| REPLAYSND | 最后的独立分支 | 无 |

其余分支操作序列大体一致；未把本次 opcode/重点参数对照称为全部表达式语义等价证明。
结论支持继续执行游戏自身事件脚本，不能把较新的模板当引擎内置替代。

### 字面的 `\n` 在哪里转换

确定的链路是：

```text
名字.TXT 的原始两个字节 5C 6E
  → DBLoadTsvFile builtin 107（0x1848BE，0x18497D 调表 VMT+0x80）
  → TDBTable_LoadTsvLines 0x10B360
  → 对每个数据行先调用 Text_UnescapeDbcsBackslashSequences 0x793B8
  → TDelimiterList_Split 按 TAB 分列
  → DB 定宽字符串中存放实际 CRLF
  → DBDirectGetStr 返回实际 CRLF
  → HistChar 的 0x15AB8C 展开：CR 建换行节点，LF 不作为字符绘制
```

`0x793B8` 只处理 `\n`→CRLF、`\\`→`\`、`\"`→`"`；其它组合原样保留，
并跳过 DBCS 双字节字符的尾字节。它是 **TSV 数据导入** 的反转义过程，不是 Q13 的表达式字符串 lexer。
官方 option3 的“名字代替字符串末尾写 `\n`”因此成立。
样例 `履歴呼出.lsb` 只调用 CallHist，没有 StringReplace；NAMELABEL 也不作替换。
迁移到 Unicode 时应在 TSV 导入这一边界按逻辑字符实现相同规则，不在所有 DBGetStr 或 glyph 上再次解码。
