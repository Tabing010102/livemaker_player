# TpWord、通知、历史与字体地标

[目标身份与地址约定](../ida-landmarks.md)；未特别注明均为样例 EXE 的 VA。名称用于定位；含「候选」「未核」的条目不是原生语义保证。

## 事件、条件与参数

| 地址 | 描述性名称 |
| --- | --- |
| `0x1567EC` | `TTpWord_Create` |
| `0x1579CC` | `TTpWord_ParseMarkup` |
| `0x158718` / `0x1587E4` | `TTpWord_CreateGlyphByType` / `TTpWord_LoadFromStream` |
| `0x158700` | `TTpWord_InvokeEventCallback` |
| `0x15A4C0` / `0x15A474` | `TWdOpeEvent_LoadFromStream_StripEndPrefix` / `TWdOpeEvent_WriteToStream` |
| `0x15A44C` / `0x15A460` | `TWdOpeEvent_GetEventText` / `TWdOpeEvent_SetEventText` |
| `0x15A598` / `0x15A5C0` | `TWdOpeEvent_Assign` / `TWdOpeEvent_GetEndBatchDelay` |
| `0x1559DC` | `TWdPage_AdvanceText_CollectAndFlushEvents` |
| `0x15AAAC` / `0x15AB8C` | `TWdOpeVar_LoadFromStream` / `TWdOpeVar_EvaluateAndExpand` |
| `0x12F1AC` / `0x12FF88` | `TLiveMes_Create` / `TLiveMes_UpdateTextPlayback` |
| `0x130830` | `TLiveMes_OnTpWordEvent_QueueOnNotify` |
| `0x13096C` / `0x130984` | `TLiveMes_GetOnNotify` / `TLiveMes_SetOnNotify` |
| `0x17150C` / `0x171678` | `TTimerList_QueueScriptEvent` / `TTimerList_FindPendingScriptEvent` |
| `0x78F78` / `0x78FF4` | `TDelimiterList_Create_TabDefault` / `TDelimiterList_Split` |
| `0x1946F4` / `0x11035C` | `TComCallHist_Execute` / `TLiveNewHistory_DisplayRange` |

- 系统变量名表 `0x1BA560` 起，每项 4 字节指针：ID 0 `@Result`、9 `@ParamCount`、
  10 `@ParamStr`、11 `@Sender`；字符串位于 `0x74A30/0x74ACC/0x74AE0/0x74AF4`。
- 属性名表按 `0x1BB4F8 + id*4` 定位，**只适用于 id >= 1**。
  `0x1BB4FC` 为 ID 1 `PR_NAME`；`0x1BB580` 为 ID 34 `PR_ONNOTIFY`，指向 `0x77AE8`。
  id 0 前槽是其它标签，不能据此恢复 `PR_NONE`。
- `TLiveMes` VMT `+0x514/+0x518` 为 ONNOTIFY getter/setter。
  **ONNOTIFY 事件种类 `0x21 / 33` 与属性 ID `0x22 / 34` 不同。**
- `TWdOpeEvent` VMT `+0xA0` 返回 END 的数值，`+0xB0/+0xB4` 为载荷读/写，
  `+0x11C/+0x120` 为流写/读，`+0x14C` 为 Assign。
- `TProject+0x24` 是当前参数数组，`+0x2C` 是 sender，`+0x1C` 是调用栈列表；
  事件派发和 Call 都保存并替换参数数组。
- `TTimerData+0x8` 脚本串，`+0xC` sender，`+0x10` 事件种类 byte，
  `+0x14` 活动调用深度，`+0x18` 参数数组。事件先入队，调度时才切换执行页。
- `TTpWord+0x68/+0x6C` 为事件回调代码/实例指针；`+0x80` 表示有事件回调/ONNOTIFY，
  不是 END 或历史开关。
- `TWdPage+0x40` 为 TAB 拼接的待发串，`+0x2C` 为未完成渐显列表，`+0x34/+0x38` 为行/glyph 游标。

| 目标 / VA | 核实内容 |
|---|---|
| sample `1587E4 → 153248` | 装饰表后`158898`直接读glyph数量，整个读取器没有104/105表分支 |
| modern `161D44` | `161DE7/161DEB`按104读条件表；`161E00/161E04`按105读链接表；之后才读glyph数 |
| modern `16252C → 15C580` | Event加载先读条件索引，再读事件文本/END前缀 |
| modern `15C5A5..15C5C2` | 读磁盘索引、加表基址偏移、调用`1588F8 → 20DEC`（TList.Get）；无`-1`哨兵分支 |

原生数据：`1521AC` 是 TWdOpeEvent class-reference，不是 VMT；`173518/173588/168AD0` 是 TBuildLiveParser/TLiveParser/TTimerData 的 class-reference。

## 源字形、布局与读档

| VA | 读写语义 |
|---|---|
| `15655C` / `1565E4` | `TWdPage_WriteGlyphState` / `TWdPage_ReadGlyphState` |
| `153E68` / `153EA0` | `TWdComposite_WriteChildGlyphStates` / `TWdComposite_ReadChildGlyphStates` |
| `154624` / `154658` | `TWdReal_WriteGlyphOpacity` / `TWdReal_ReadGlyphOpacity`，每个 real 节点i32 |
| `15B06C` / `15B0B8` | `TWdOpeVar_WriteFirstExpandedOpacity` / `TWdOpeVar_ReadExpandedOpacity`，空展开写0，否则只写首字，读后应用全部展开字 |
| `15670C` | `TWdPage_GetSavedOpacity`，完成列表中的节点写255，否则取节点当前透明度 |
| `130E48` | `TLiveMes_RebuildAndApplyGlyphState`，按源重建后遍历页VMT+130读取状态 |
| `155B7A..155BB1`、`15655C/1565E4` | 列递增，到行尾清列、递增行并与行数比较；页头单独保存 `+48h` 完成位，见 P4-TEXT |
| `12F1E0/12F1EA`, `156851..1568E7` | Mes/TTpWord 构造；抗锯齿级别3、分页开、alpha255、可改字体开 |
| `156C50..156CA4`, `156E02..156E90` | 检查 Word `+38` 后才比较累积高度与 `+14`，溢出时分出新页；`158C35` 直接从流读回此位 |
| `17EB2B`, `130520/130578/1309B4`, `12F920/12F97C/12F9AC` | 属性分派；抗锯齿取表 `1C4410=[0,3]`，alpha→Word `+5C`，文字速率→Mes `+F8` 和 Word `+7C`；可改字体、边色、阴影色 |

页头：`+24` i32滚动Y、`+34` i32行、`+38` i32列、`+48` bool完成已报告、`+40`长度字符串待发事件。
接着经 VMT+12C 写孩子；行/组合节点没有自己的字节，基类操作符为nullsub，字符/图片4字节，变量4字节。

`1529C0` 与字体/颜色/边框 setter 的映射：

| 目标 | 地址 | 本轮用途 |
| --- | --- | --- |
| EXE | `1529C0` | Decorator 磁盘字段到对象偏移 |
| EXE | `1579CC`，尤其 `157C89…157E16` | FONT 的 SIZE/COLOR/BCOLOR/SCOLOR/NAME/BORDER/SHADOW |
| EXE | `151288` | TWdChar VMT，用于和 Decorator setter 对照 |
| EXE | `1547D4/154824/1548CC/154910/154950/1549A4/1549F8` | 字体、字号、字/边/影色、描边与阴影 setter |
| EXE | `15498C` | 负描边宽度继承 TTpWord 默认值 |

### 字格与 GDI（样例 EXE，P6-TEXT-METRICS）

| VA | 汇编证据 |
|---|---|
| `154AF4→152F20` | `154B2F..154B44` 把 CP932 字和 Decorator 交给度量器，宽高分别写回 TWdChar `+10h/+14h`。`152F47..152F67` 高取 Decorator `+14h`，0 继承 Word `+4`。 |
| `12F920`, `152FF5..153035` | PR_FONTCHANGEABLED 写 Word `+9Ch`；非零时字宽直接取高度（含半角字）；零时 `GetCharABCWidthsA` 取 `A+B+max(C,0)`。`153035..15304A` 斜体另加 `height div 5`。官方 `interface.html`「フォント変更可」也明确规定固定/固有字宽。 |
| `15304C..1530D1` | Ruby 非空加 `max(1,H div 2)` 到高度。字宽和高度都加 `2×border+shadow`；负边/影各自继承 Word `+90h/+94h`。`154E2C..154F24` 将 Ruby 均布在基字组上，另取小字号栅格化；Ruby 的边/影分别以 1 为上限 (`154F3D..154F62`)。 |
| `156EB3..156F06` | Return 结束当前行：有高度时加行高；否则以空 Decorator、码 `20h` 再调同一 `152F20`，取返回的**高度**；两条路径均再加 Word `+28h` 行距。此处不是取后备字体的行高。 |
| `152D1C`, `153131..15313D`, `1531DE→15322C` | 写 LOGFONTA 首字段时直接取 Decorator 或 Word 的高度，随后 `153236 CreateFontIndirectA`；正高度不取负、无点数/DPI 换算。 |
| `154FE1..154FF4→FD298`, `FCF7E..FCFCF`, `FCFFC/FD077` | 真正取字模的路径也直接把高度写到 `lfHeight`，正值创建 HFONT，取 `GetOutlineTextMetricsA` 和 `GetGlyphOutlineA`；不能用不相关的 VCL `CreateFontA(-11)` 证明 TpWord 要求负高度。`FCD98..FCDBE` 由 glyph origin 和基线算 ink 偏移，下限为 0。 |

原版图的判据和 Player 的换算见[字格与字体度量](../../design/text-rendering.md#font-metrics)。

## 命名历史与已读

| VA | 待复核/命名的用途 | 证据或范围 |
| --- | --- | --- |
| `194984` | TComFormatHist_Execute | Name 查消息框；Target 注册历史格式 |
| `10EE94` / `10F000` | History_ResetFormat / GetOrAddNamedFormat | 六个几何项清零 / 命名项定位 |
| `194A1A..194A69` | FormatHist_CopySixLayoutValues（函数内块） | 字高、边、影、框宽高、行距；不是复制整个组件 |
| `11035C` | TLiveNewHistory_DisplayRange（补证） | 设消息模式2/页-1，历史展示不走普通正文更新 |
| `135AD0` / `135B10` | ReadState_SetCandidate / CommitCandidate | script/command/page/messageBox；核名、查重、提交 |
| `130103..130156` | Mes_CommitReadBeforeOnPlayEnd（函数内块） | 页面完成后提交，再排 ONPLAYEND |

`1848BE→18497D→10B360→793B8→78FF4` 是 TSV 数据行的反转义再分列，`15AB8C` 是变量/HistChar 展开；遇 CR 建换行，不二次反转义。

## LivePixelFont

| 模块 / VA | 核实内容 |
| --- | --- |
| EXE `FA4A4` | LivePixelFont 读取器：14 字节 magic，随后读 308 字节；头 +4 为压缩目录长度，zlib 展开，按头 +88 的字形数读 u16 code + 16 字节 record |
| EXE `FA708` | CP932 u16 key 的 65536 项索引；glyph record 的 width/height/bearingX/bearingY/advanceX/advanceY/offset；限定切片读入 8-bit DIB |
| EXE `FA80A..FA848` | 以字形宽高和 8 bpp 建目标、取 bitmap 指针，按行宽×绝对高度直接读入；结合 RJ01017228 `font0.lft` 的 `/` 确认实际行序为 bottom-up。 |
| EXE `FA944` | 从字体头内部名（头 +12）、字号（头 +76）、样式（头 +80）构造注册 key |
| EXE `FAAE4` | 汇编确定格式串 `%s_%d_%d_%d`，第三/四项为 style bit0 和 bit1；反编译漏掉 register 参数，不能只看伪代码 |
| EXE `1B6B54` | 项目/VFS 与 loose `.lft` 枚举，调用 FA944 注册 |

RJ 新版 `FE50A..FE548` 照样建 8 bpp DIB，把整个字形读到 `674E0 → 663BC` 返回的原始缓冲区 `+440h`。新版 `652A3..652B9`（样例 `6519B..651B1`）计算四字节对齐 stride，分别存入正值 `+480h` 和负值 `+430h`。新版 `65511..65521`（样例 `65409..65419`）将**逻辑第 0 行**设为 `raw + (height-1)*stride`；`6814F..68158 / 67978..6797E` 的 8 bpp 取像素为 `top + y*(-stride) + x`。这与实包 `/` 的墨迹分布独立吻合，证明要颠倒的是存储行，而非同行像素或文字顺序。

## RJ102113 paradise.exe：目标消息框条件

`157610` 读 TWdCondition 的引用数/目标字符串；`15750C` 检查目标，`15752C..157534` 空串直接返回真。非空按可选 `!` 去前缀并装入字符串列表，`15759A..1575B2` 以传入框名调用 IndexOf，按前缀取反。`15EAA5` 在排版前据此保留/移除该源 glyph。与官方 `text.html` 的 `IF TARGET` 规则一致。

`1869B8`（GetProp 50）→ Mes VMT `1222BC +240h` → `135C98`：按当前页号取 Page 的 `+CCh` 文本。Page/Row `15B7C8` 拼接子节点字符串，遇 `+ACh <= 0` 截止该层；Row、Event、Return 的 `15B2D0` 恒 255，字符 `15C078` 读 opacity。Event/Img 的 `15B3E4` 贡献空串，Return（各 kind）、VarReturn 的 `15D420` 贡献 `15D43C` 的 CRLF。故只含事件和翻页的页在 PAUSE 回调中也能读到非空文本。标题脚本依此区别已清空的 Mes。
