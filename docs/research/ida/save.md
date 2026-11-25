# 存档、Cabinet 与恢复地标

[目标身份与地址约定](../ida-landmarks.md)；未特别注明均为样例 EXE 的 VA。名称用于定位；含「候选」「未核」的条目不是原生语义保证。

## 持久化与字段读写

| 地址 | 新名称 |
| --- | --- |
| `18DB04` | `Save_WriteStatusEntry` |
| `18DD5C` / `18E000` | `Save_WriteGameEntry` / `Save_LoadGameEntry` |
| `18DF44` / `18DABC` | `Save_CommitGameAndStatus` / `Save_ProcessDeferredRequests` |
| `18E514` | `Save_IndexCaptions` |
| `18E6E8` / `CEF84` / `CEE28` | `Save_ResolveFilePath` / `Save_SelectWritableLocation` / `Save_LocalAppDataDirectory` |
| `1703C8` / `17060C` | `TLiveBaseList_WriteSaveState` / `TLiveBaseList_ReadSaveState` |
| `1708F8` | `TLiveBaseList_CreateComponentByKind` |
| `16D3C0` / `16D76C` | `TLiveControl_WriteSaveState` / `TLiveControl_ReadSaveState` |
| `16B478` / `16B4B8` | `TLiveComponent_WriteSaveState` / `TLiveComponent_ReadSaveState` |
| `17E430` / `17E65C` | `TParamCollection_WriteGameState` / `TParamCollection_ReadGameState` |
| `17E898` | `TParamCollection_WritePersistentVariables` |
| `17DFF0` / `17E04C` | `TParamCollectionItem_WriteSaveState` / `TParamCollectionItem_ReadSaveState` |
| `18C7E4` / `18C910` | `TProject_WriteSaveState` / `TProject_ReadSaveState` |
| `18BA90` / `18BBC4` | `TStack_WriteSaveState` / `TStack_ReadSaveState` |
| `19358C` / `19375C` | `TComCabinetSave_Execute` / `TComCabinetLoad_Execute` |
| `18791C` / `187A30` | `TParamCollection_PushVariables` / `TParamCollection_PopVariables` |
| `10C2E8` / `10C3E8` | `TDBManager_WriteSaveState` / `TDBManager_ReadSaveState` |
| `10B724` | `TDBTable_ReadSaveState` |
| `194324` / `1943DC` | `TComTextIns_WriteSuspendedState` / `TComTextIns_ReadSuspendedState` |
| `10B360` / `793B8` | `TDBTable_LoadTsvLines` / `Text_UnescapeDbcsBackslashSequences` |
| `78FF4` / `6ED68` | `TDelimiterList_Split`（每个 TAB 前都成项，含空项；末尾余段非空才成项）/ `Str_CutFirstWord`（切出首个分隔符前的部分并从原串删去） |
| `10B628` / `10A714` / `10A52C` | `TDBTable_Clear`（字段、行、游标 -1）/ `TDBTable_AppendRecord`（追加后 `Select` 新行）/ `TDBTable_Select` |
| `109E54` / `109F40` | `TDBTable_AddField`（同名已存在则不加）/ `TDBTable_FieldIndex` |
| modern `10FE48` / `7B028` | 同上 `LoadTsvLines` / `Split`；逻辑相同，分列的 DBCS 判断改用 `IsDBCSLeadByteEx` |

关键常量：`1B9D68=200` 是游戏状态版本；`1B9D6C=103` 是 Status 版本。

<a id="modern-db-char"></a>
现代版 `4H29.exe` 静态反汇编：`10FE48` 从 TSV 表头取默认 80，`110068` 调 `TDBTable` VMT `10E6D4 +78h → 10FA58`。char 分支 `10FB33..10FB50` 以字段宽减一调用 `193E0`，该函数按字节 scan 至 NUL/容量、复制、补 `00`。字符串 getter `10F944` 的 `10FA11..10FA21 → 19560` 从行缓冲按 PChar 转 AnsiString；`110198/11020C` 写/读整行缓冲，步长为总行宽（`1101E4 / 11027E`）。

Cabinet class-reference `167470`、VMT `1674BC`、type 27，流方法与 Control 相同。
`18FBCC` 仅设置保存请求；`1B52A0→18DABC` 才执行磁盘提交。
`1309C8→15655C/153E68` 写消息的逐页/glyph 恢复状态，`130E48` 在变量/DB 恢复后重建并应用它。

| VA | 观察 |
| --- | --- |
| `16D76C` | 再核 Control 读取顺序；仍按固定字段和递归 children 消费，不按 PR 枚举直接索引 |
| `16C1A4` | 纵向合成取实例 `+1C`（top）与 `+2C`（offsetY），同时处理缩放、父对象及翻转 |
| `16C99C` / `16C9D0` | 直接返回实例 `+28` / `+2C`；与纵向合成及官方定义交叉用于 offsetX/Y |
| `16C740` | 直接返回实例 `+30`；与 P4-R 的 visible 路径一致 |
| `16C7B8` / `16C924` / `16CA58` | 分别取 `+34` / `+38` / `+80`；本轮不进一步命名或猜测 PR 对应 |

`TpWordState.Source` 在官方槽中是字体名，不能当脚本名；Mes 的 `+104/+100` 和历史 Format 定位实际脚本/PC（官方 v138 为 `00000001.lsb`、PC7、页28）。4,049 字节 GlyphState 见[字形流](text.md#源字形布局与读档)。

## 请求提交、循环与恢复队列

| VA | 本次核实的语义 |
| --- | --- |
| `18FBCC`，尤其 `18FC2F..18FC58` | GameSave Execute先递增PC，只写运行时的slot/+64、AfterLoadScript/+68、caption/+72、label/+76请求字段；没有抓取场景或变量。 |
| `18DAAC → 18C5CC` | 外层调用 `TProject_RunScheduler`。 |
| `18C5CC`，尤其 `18C716..18C737` | 调度状态非0时继续处理事件；NotUpdate为0本身不结束活动事件批次，显式等待/命令挂起才返回。 |
| `18B764`，尤其 `18B88B` | 每条指令将NotUpdate写入Project+24，供上一行的调度退出条件使用。 |
| `1B52A0`，尤其 `1B5323..1B5364` | 顺序是调度调用18DAAC、场景更新，再调用18DABC处理请求。 |
| `18DABC` | 读请求调用18E000，写请求调用18DF44，随后清除请求；不是GameSave Execute内联提交。 |

| VA | 结论 |
| --- | --- |
| `188090/188124 +4 → 18EFE4` | WhileInit/WhileLoop 的 GetNotUpdate 固定 true；文件标志为 0 也不逐迭代让出 |
| `18E217…18E2AA` | AfterLoadScript 把恢复的上下文压栈，再切换脚本/标签；保存的调度状态仍保留 |
| `17060C → 1716FC → 171404` | 原生恢复待发事件及参数，而非无条件丢弃 |
| `1B5317 → 16FA18` | 输入/focus/key-repeat 在调度之前；未见回调全程输入锁 |

辅助指令由虚方法给出有效 NotUpdate；诊断预算不是自然提交点。

现代版（`4H29.exe` 同版 PE，离线核对）：`1BE767` 调调度器，`1BE795` 更新场景，`1BE7A8 → 196584 → 196AC8` 才处理延迟读槽。`196C32` 恢复两面场景树，`196CD9..196D78` 恢复项目并挂载回调，随后恢复变量与 DB；槽流中无进程级 `mem:` 目录。`TComFlip` `19B28E..19B39E` 在有时长时先刷新并复制 `+44h` 所选当前表面到临时图像（两条图像后端路径），`19B413..19B4BE` 才按目标搬对象，`19B577` 建 wipe。故同批命令刚创建的前景图也参与起始帧。

## 两个版本的活动面、caller、覆盖与输入

| 数据库 | 位置 | 核对结果 |
|---|---|---|
| sample | `18BE50 / 18BEA4 / 18BDE0` | 写/读 counted caller 列表；pop 末项复制入工作对象再缩短列表。工作对象不自成一层。 |
| sample | `1943DC → 1942DC`；`130984 / 155C91` | TextIns Wait 字节决定下一帧是否推进；Mes 的 OnNotify setter 同步 TpWord 事件开关，正文处理独立检查该位。 |
| sample | `171620 / 17167x / 18C54F` | 按 sender、原生事件号查重，level=0 是待派发项；启动后有非零 level。 |
| sample | `17E63A..17E64B`；`17E865..17E887 → 23460`；`10C3E8`；`18E324 → 628B4` | PushVar 各组直接串接；读非空组 rewind 并复制到末尾，随后仍要读普通 DB；外层 catch 显示通用错误。槽14是原版自读负对照。 |
| sample | `15AC1F / 15AD70..15AD84 / 15ADDD` | 历史变量展开查缓存，源表达式失败不贡献字符，不是读槽失败。 |
| modern | `118BEF / 117391`；`155230 → 14EEDC`；`1C307C` | 历史组增加四个四字节字段；按素材已有轨遍历属性覆盖；COP 类型表。 |
| sample | `132470 → 37CDC`；`16AB11..16AB6E → VMT+DC/E0` | Memo 的 ssVertical=2；左键参数减 `16BEF4/16C1A4` 计算的绝对原点，含父及 offset。 |
| sample | `1393FC / 1394B8 / 139B73`；`13A350..13A58A` | PrevMenu 按下结束旧动画，释放匹配才确认，同 sender SELECT 防重入；原生读槽恢复三张标志表，不恢复确认动画。 |
| sample | `62344 / 626B1` | VCL TMessageForm 创建无独立 HWND 的 TLabel 作为正文；枚举 Button 得不到它。 |
| sample | `1394A7 → 16AA54 → 16ABE2`；`16E96A / 1788D4` | PrevMenu 处理左键按下即清已锁存的 `+D5h`，即 `@LClick` getter 读的字节；无 down 回调也执行。否则正文 idle 抢先翻页，消息工具栏在 release 前禁用。 |

样例 `135FB4/135FBC` 读写 Cinema `+D0h` Repeat，`136718/1367DC` 存取；Sound `1352ED..135349/1354A8..135527/134818..134B39` 存位置/模式，应用静音/回卷并恢复。type8 `114184` Idle `+180h`，getter/setter `126F40/126F58`，写/读 `126E5A/126EF2`；不同于 `+17Ch` 或 Button 对应虚方法。原版 `000000FD(29)` 设置属性113可交叉定位。

布局按素材/源脚本解释；实际支持的版本、PushVar 负对照与恢复顺序见[格式](../../formats/savedat.md)及[设计](../../design/save.md)。
