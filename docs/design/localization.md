# 翻译交换、离线回填与运行时替换

`LocalizationWorkspace` 编排目录；`ScriptLocalization.Export/Apply` 共用校验/替换，原游戏只读。

```powershell
dotnet run --project src/LiveMaker.Cli -- export-vntt <游戏> <译文目录/zh-Hans> --lang zh-Hans --display-name 简体中文 --font 'Microsoft YaHei'
dotnet run --project src/LiveMaker.Cli -- import-vntt <游戏> <译文目录/zh-Hans>
```

两命令支持 `--encoding cp932|932|gbk`、`--json`、`--overwrite`（默认拒已有目标）。导出 `--name-table <VFS路径>`、`--font` 可多次，语言默认目录名。导入写语言包 `files/`，`--output <另一语言目录>` 同时复制译文、旁车、manifest。游戏内输出只允许 `translations/<lang>`，游戏外可自行选址。退出0成功/2用法错/1拒绝、冲突或失败；仅局部错误时仍写合格条目。

| 包内容 | 合同 |
|---|---|
| `translate/scripts/<相对资源全名>.json` | 保目录与原 `.lsb/.lcm` 扩展，零条目的资源也输出；译文与锚点按同一顺序。 |
| `translate/literals.json` | 全游戏共享的表达式字面量目录，独立于每脚本页段/属性。 |
| `translate/variables.json` | 修改器的变量、表和字段译名；不改变脚本标识符。 |
| `meta/scripts/<相对资源全名>.vntt.meta.json`、`meta/literals.vntt.meta.json`、`meta/variables.vntt.meta.json` | 与各译文文件一一对应的原文位置、哈希等。 |
| `manifest.json` | 包身份、显示名、字体、名字表路径等设置。 |
| `meta/export-report.json`、`meta/import-report.json` | 资源清单、拒绝原因与未处理项。 |
| `files/<游戏内路径>` | 生成或手写的脚本、名字表、整份 LPM、图像等。原名 `.gal` 可由同层 PNG 覆盖。 |

**只把 `translate/` 交给翻译软件**；将输出按相对路径放回 `translate/`，其余文件保留。也可直接选择软件输出的纯译文文件夹。包内有 `translate/` 时只从该子目录读译文，否则从包根读 `scripts/`、`literals.json` 和 `variables.json`。旁车只从 `meta/` 读取，缺失时按原游戏重建锚点。无 manifest 时以文件夹名作为语言标识和显示名；损坏的 manifest 仍报错。

**VNTT**：依据 `VNTranslationTools/VNTextPatch.Shared/Scripts/JsonScript.cs`，顶层数组，每项必有字符串 `message`；单名 `name`，多名 `names` 数组，两者互斥、无名省略。顺序读名字再读 message。UTF-8 无 BOM、两空格缩进、文件 LF，CJK 不额外转义；JSON 的 `\n` 表示消息内换行。源生成 JSON 拒未知字段、错误类型或缺必需项，`VnttCompatibilityTests` 独立核字段与枚举序列。

## 页段、控制符与样式（Q12）

[页段规则](../formats/page-segments.md)：Page/Clear 分隔，正文取首末 Character/正文 Variable/Image；前后缀和分隔保原位，无 Character 的页不导出，空页号仍占位。字符直接写，行 Return 为 LF，显式 CR 拒绝。表达式字面量、PR_TEXT、LCM 的普通字符串若原文**全用 CRLF**、译文**只用 LF**，应用时还原 CRLF（含开头/末尾的换行）；混合换行、无换行原文不推定格式，译文文件不改。

- 非字符/非行 Return 变成 `{{LV:类型:序号}}`（Event、Variable、HistChar、Image、Pause、Div 等），序号从0按本页正文计。每标记**恰一次**，可移动；回填复用原 glyph，保 END、条件、表达式及未知字段。**仅页文**在 JSON 解码后逐个解释转义：`\n`（反斜杠加 n）与实际 LF 都是换行；`\\n` 是字面反斜杠加 n，`\\`、`\{` 分别是反斜杠、左花括号，其它组合拒绝该条。字面量、PR_TEXT、LCM 和变量别名不解页文转义。
- 按字符 `(Decorator,Link/LinkName,TextSpeed,Condition)` 划相邻同元组区间，控制 glyph/换行不截断。单样式无 Ruby 不加标记；否则如 `{{LV:Style:0}}{{LV:Ruby:0}}注音{{LV:EndRuby:0}}正文{{LV:EndStyle:0}}`。区间号独立于控制序号。每标记恰一次、Style 成对不嵌套、Ruby 仅含文字且属本 Style；可移动整区间，普通字符必须在区间内，控制/换行可在外。
- 新字符（含代理对两码元）继承区间完整元组，单样式继承首字符；改 Ruby 仅复制所属 Decorator，不改别页/变量。换行按序复用旧 Line，新增取当前位置 Condition。正文变动才按引用 glyph 重算 Decorator/Condition/Link Count（pylivemaker `novel.py`、COMP-P3-01）。恒等回填不重建 glyph/表，保 CP932 重复映射与原字节。

## 名字、PR_TEXT 与 Cinema（Q6、Q8）

- NAMELABEL（有无 END 均可）的参数是名字图片键；同页 HistChar 的 DBDirectGetStr 第三字面参数只用于交叉验证，缺/不合报告，不取代事件键。默认 `グラフィック/名前/名前.TXT` 要 `画像`、`文字列` 列，保其它列及未引用行。键按游戏路径规则、可省 `.gal`；取名去末尾一组字面 `\n`。空/缺名字省字段并报；多名缺一则整组省。无表才用事件参数的去扩展文件名，不猜显示名。
- 只从通过校验的条目汇集原名→译名；一原名多译则该名保原值并报冲突，其它可用。拒空名及 TAB/CR/LF。名字表输出 UTF-8 BOM，保原末尾字面 `\n`/其它列；DBLoadTsvFile **仅数据行**解转义一次再按 TAB 分列，HistChar/DBDirectGetStr 不重解（[COMP-Q6-02](../compatibility.md#comp-q6-02)）。
- 静态 PR_TEXT 查组件参数、SetProp 指令及编译 SetProp 函数，沿临时变量字面赋值及符号 PR_TEXT 追踪。常量整串导出含菜单分隔，回填仅改该属性的值入口，不改共享临时定义；表达式记位置/文本与计数。样例22常量、49表达式均为组件参数。
- 每个 CinemaText 轨一条，以轨号锚定；包 Apply 的 CinemaDocument 重载可内存替换。离线报告 `cinema-runtime`，无 Unicode LCM 二进制扩展。LPM 样例无独立正文/Caption，按钮 Name 是标识符；翻译图像及引用用整资源覆盖。

## 全游戏表达式字面量

`export-vntt` 默认生成（`--no-literals` 可关）。序数精确区分大小写、空格、换行，每原文一个 `message`。旁车 v1 `entries` 依原文序数排列：每项 `original,originalHash,occurrences[]`；位置含 `script,commandIndex,lineNumber,slot,operationIndex,operandIndex,role`。hash 为 UTF-8 原文字节 SHA-256，下标零基，slot 为参数/属性/带下标参数（含旧 TpWord 编译变量）。`objectNames/eventSymbols` 记跨脚本标识符。

- `menu/compare/assign/param/property/other` 是用途。沿实际消费者回追赋值、拼接和共用临时变量；某临时有受保护用途便不改。`LiteralRoles` 按函数参数区分对象、变量、DB键、文件与文字。跳过标识符、代码、路径、纯标点数字及已静态导出的 PR_TEXT。`VarExists("薬草")` 保护，菜单「薬草」可译。比 VFS 完整路径/无后缀相对路径，不把全部文件末段作为资源；与根脚本词干同名的裸显示词可译，脚本引用不改。
- 两种 Apply 都先在原脚本收集字面量与用途，再校验逐脚本锚点，最后提交，按**原文和当前用途**匹配，允许位置移动，不把 A→B 再做 B→C。嵌入方传 `resources: LiteralResources.FromGame(files, encoding)`，用当前 VFS 里的实际 LPM 按钮名校验；只传路径枚举不能检查图像菜单的标识符。已有物理脚本覆盖优先。普通文字菜单的生产串（如 AddArray）和比较串须同译，连空格也是数据。
- LPM 按钮图像不从字面量绘制，事件返回按钮 **Name**。对引用该 LPM 的标签块，其比较/隐藏列表中的相应名字保原；回调/权限块使用预览菜单专用 GetSelected/SetSelected/GetGroupIndex 时也保护现存按钮名。同名词在另一普通文字菜单及其分支仍可同译。仅在同脚本赋值/比较、又直接与 `@ParamStr` 比较且没有文字/实参生产点的选择符保原（如 RJ01017228 的 `(編集用)`）；纯对象名组成的 CRLF 协议列表也保原。记录 `PreviewName`、`ParameterSelector` 或 `ObjectName`。不对所有 compare 禁译；动态组成的外部值仍需译者核对。
- `literalHits` 含零命中，`literalRejections` 逐位置给原因。空译文、新增 TAB/CR/LF、比较串与名字表译名不同为警告。仅移植有意部分未译的旧补丁时，可在特定 occurrence 加 `keepOriginal:true`；原文、脚本、命令、行、slot、操作/操作数、角色**均匹配**才保该处，记 KeepOriginal。普通包只改 `literals.json`。
- 拼接资源名：当前表达式中沿临时变量追踪 `带目录前缀 ++ 动态值 ++ ".扩展名"`，若 VFS 确有同时匹配两端的路径，只在该资源用处保留前缀（`Resource`）。这使随机标题音效仍能加载；其它地方单独显示的同串仍可译。该保护在应用时做，不改变旧目录编号。
- `PR_TAG` 是脚本私有数据，不作为显示文字导出。与 GetProp 读出的原始 Tag（含本标签块中明确接收该属性的局部变量）做相等/不等比较时，比较操作数也保留原文（`PropertyTag`）；同词用于普通选择仍可译。否则原版等待光标的「一時停止」标签会与译文「暂停」比较失败。
- 修改器从当前原脚本按同一套 Apply 规则建立值的双向索引，包括 `VarNew` 字符串初值。过期、用途受保护或所有位置均 `keepOriginal` 的条目没有配对；有物理脚本覆盖时，只取合格位置确实含对应译文的操作数。
- **永久变量的字符串初值不加入字面量目录。** 对 RJ124341、RJ01230478、RJ070673、RJ102113、RJ146346 的 LPB 逐项与各自可译字面量比对：每作均有 3 个字符串（2 个非空：字体与 MIDI 端口），没有交集。官方 ADV-TYPE1 的 3 个均空；mes-control 只有 LPR，其 3 个字符串有 2 个非空，与编译后的 LSC 字面量也没有交集。六种用途命中均为 0，不改工程初值或已有存档/Status。

## 变量名目录

`export-vntt` 默认写 `translate/variables.json`：顶层数组，每项只有 `message`，初始为原名，译者改成译名。空串或与原名相同表示不译。`--no-variables` 单独关闭，配 `--overwrite` 删除对应的译文和旁车；`--no-literals` 同理。`import-vntt --output` 携带可用的目录与旁车，变量名不回填脚本。

- `variables.vntt.meta.json` v1 的 `entries` 与正文同序，每条含 `kind`（`variable` / `table` / `field`）、`original`、UTF-8 原名的 `originalHash` 和 `declarations`；字段另含 `table`。每处声明有 `source,scope,type`，脚本另有零基 `commandIndex` 和原 `lineNumber`，TSV 表头记第 1 行。先按上述 kind 顺序，再按原名序数排序；同名字段按表名破平局。
- 所有 `VarNew` 作用域（`global/auto/local/status`）及 `live.lpb` 设置参与收集；纯源工程回退到 LSC 和 `live.lpr`。如 VM 查找一样，按**序数忽略大小写**合并：变量跨脚本/作用域合并，表单独成类，字段按所属表合并。一个名字保留全部声明地点，不收 `@` 系统变量及表达式寄存器。
- 静态 `DBCreateTable` 给出表名；在直线初始化代码中跟踪创建/成功可确定的 `DBSetActive`，从 `DBAddField` 或 `DBLoadTsvFile` 确切引用的表头取字段。沿编译临时赋值识别字面量，不跑游戏、不猜跨跳转或动态变量名/活动表，也不把没有表归属的 TXT/TSV 当作声明。已确认的选择菜单三变量展开按结构排除，不按 `_` 前缀删模板变量。[识别证据](../compatibility.md#comp-varnames)。`export-report.json` 的 `variableNameKinds` 记三类唯一条目数，`skippedTemporaryDeclarations` 记被排除的临时声明次数。
- `TranslationPackage.Load` 缺 `variables.json` 即无译名；缺旁车见下节。旁车版本/条数错拒整个**变量名目录**，单条原文 hash 错、译名含 TAB/CR/LF 只拒本条。`package.Variables?.Find(kind, table, original)` 返回译名或 null，变量和表传 `table: null`。切换/重载译包后修改器即用新译名。

## 锚点与拒绝策略

**缺旁车时**：Player、trace、import-vntt 先找出缺旁车的文件，再用 `export-vntt` 的同一扫描恢复该游戏的锚点、名字依据和排序。LSB、LCM、字面量、变量同一趟处理，逐脚本释放源模型，只保留需要的元数据。按相对资源路径（含子目录）和**每个文件自己的条数**核对，等长才按原导出顺序绑定；不符只跳过该文件。日志合并为一条重建摘要：成功文件数、跳过的文件及原因（条数不符会列出两个数）。磁盘或内存锚点随后走相同的逐条校验；Player 仍在对应 `TextIns` 执行时展开正文。重建不写输入目录；仅有 `TranslationPackage.Load(dir)`、不传原游戏无法重建。现存但损坏的旁车不绕过。此回退不能识别等长重排、恢复手工 `keepOriginal` 或证明跨版本对应关系；应尽量保留**同一次导出**的旁车。

旁车 v1 有 `script,entries[]`，每锚点含脚本、kind、commandIndex、lineNumber（行号可重）、pageIndex、slot、`originalHash`，有名字另有 nameKeys/originalNames。页号包括未导出的空页；property 的 pageIndex=−1、slot 定具体参数/操作；cinema 的 pageIndex=轨号、commandIndex=−1、lineNumber=0、slot=`text`。

`sha256:` 后是小写十六进制。页哈希覆盖前缀/正文/后缀/分隔 glyph 及其实际引用的装饰/条件/链接定义，用规范 UTF-8/UTF-16 序列，不含来源偏移、全块引用计数或未引用表项；属性哈希覆盖完整指令（规范扩展序列化），LCM 覆盖原轨字节与原文。先建全源视图、验证，再从后向前改页。重复锚点全部拒绝；hash/位置/名字数/标记错只拒本条。**译文与旁车条数不同则拒该脚本目录全部**，无法推测删项位置；源单元数变但两份目录仍等长则逐锚点核对。其它脚本照常。离线 `--overwrite` 也从原脚本重来，拒项留原文。

## manifest 与运行时接入

```json
{"version":1,"language":"zh-Hans","displayName":"简体中文","fonts":["Microsoft YaHei"],
 "nameTablePath":"グラフィック/名前/名前.TXT","windowTitle":"本地化工程名",
 "splash":[{"image":"images/credits.gal","durationMs":8000}]}
```

`manifest.json` 和三类旁车使用 camelCase，必须含 `"version": 1`，拒绝未知字段。`fonts` 依次推荐；`nameTablePath` 可省。显式路径在包 `files/` 和游戏中都找不到时报告 `name-table-path`，回退到 `グラフィック/名前/名前.TXT`；默认表也缺失则不生成名字覆盖。自定义路径与物理覆盖优先，不搜索同名文件。仅已校验的 `name` / `names` 生成对应人名；正文里的名字仍随 message 翻译。

可选 windowTitle 替换活动游戏基础标题（含隐藏报告 title），导出从 LPB、缺省 LPR 预填；原文/无覆盖时恢复，不影响 F4/缩放/速度后缀。splash 只在**启动语言**依序播放：先包 `files/` 再 VFS，GAL 首帧/PNG/JPG/BMP；黑底居中、不放大小图，过大等比缩小。停留默认3000ms，限500–30000，前后各300ms渐变。左键/Enter/Space/Esc 跳当前渐隐；`--no-splash` 跳全部。共用窗口/热键/输入/截屏/虚拟时钟，VM 和游戏时钟在结束后才启动。报告 `splash[]` 记 image、displayedMs（含渐变，截断到末帧）、skipped；语言切换不重播。

- F6、拖放、`--translations DIR` 按相同优先级识别：① DIR 本身是包；② 否则选其直接子目录中的所有包；③ 前两者均未命中，再查 `DIR/translations/` 的直接子目录。包以根 `manifest.json` 或上述布局里的译文为标志（`literals.json`、`variables.json` 或 `scripts/` 下的 `.lsb.json` / `.lcm.json`）；仅有 `meta/` 或普通 `scripts/` 目录不是译文。多个包按目录名序数排序。`--translations` 默认游戏的 `translations`；命令行用 `--lang 文件夹名` 选择，单独指定来源不切换语言。游戏内添加时选首个新包；记忆选择与 CLI 优先级见[操作说明](../debug-console.md)。`.lsc:标签` 用 GamePath 归一后序数忽略大小写查。LoadReport 记坏/缺旁车与多个目录指同一资源，逐资源隔离；Apply 原地改每次新读的脚本一次。Translation 层已有离线脚本不再套译；DB 加载前 `CreateNameTableOverride` 以原锚点生成内存 BOM 字节，物理名字表优先。
- `TranslationSession.Select/Reload` 刷新挂载、名字表及脚本缓存；活动帧按同位置/相同命令及行号结构重绑，TextIns.Wait 保对象身份。以不变控制 glyph 及区间相对进度映射，保条件、变量结果、等待、已消费事件/跨位跳过集合（写 companion）；重排不增指令、已读、页完成或历史。后续页即用新包；自动分页变化从当前页起点继续。控制流或控制 glyph 不兼容的离线脚本需重启。
- 静态 PR_TEXT 仅在现值仍等于创建常量时更新；菜单状态按原索引留存。DB 名字与未完成消息中的 HistChar 按图键更新，冻结历史和 DisplayOnly 不改。F9 可立即重载；manifest 坏保当前选择并报，单目录坏隔离。VFS 修订使图像、LPM、状态条切片、GPU纹理失效。字体覆盖/语言推荐＋默认 fallback 改动时失效布局并重排，[输入隔离](player.md#本地化覆盖层p5-l10n)。
- 译包检测与重载：挂载时建立基线。直接构造和虚拟时间每 1000 播放毫秒同步检测。实时播放监听当前语言和资源包的目录树，变动静默 200 毫秒后在后台检查，另每 10 秒兜底；目录缺失或无法监听时改为每秒后台检查。按完整路径、长度和 UTC 修改时间单遍计算顺序无关的摘要，跳过重解析点与 `*-report.json`。同时保留长度和时间戳的原地改写仍需 F9。语言目录暂时缺失时保留当前选择，恢复后重载。换语言、重载和切换游戏时释放旧监听，旧任务的结果不会更新新会话。

### 多媒体替换包

独立资源包与语言包同时挂载。解析顺序是内存生成覆盖、独立资源包（按添加顺序）、当前语言包 `files/`、游戏散文件、VF 归档。独立包优先使用 `files/`，缺少时使用包根。可选的 `assets.json` 必须含 `"version": 1`，可声明 `defaultFit` 和按原 VFS 路径的 `overrides`。纯资源包无需 `translate/`，拖放时先识别译文包，再识别资源包。

资源包索引在挂载/重载时一次扫描精确路径、目录+主干+类别和帧序列目录。运行时不遍历包目录；`.gal`、PNG、WebP、GIF 等图像可按同主干跨扩展名替换，音频和视频使用各自的允许扩展名集合。`ResolveOriginal` 绕过全部覆盖层，供逻辑尺寸锚定和诊断使用。Contain 保持原逻辑尺寸并居中留空，Cover 保持比例居中裁切，Native 使用替换素材尺寸。

`export-media` 保持通用媒体原格式，专有 GAL 由纯 C# PNG/BMP 写出；导入帧序列使用 `frames.json` 中的每帧延迟。FFmpeg 只用于运行时解码不受 StbImageSharp 覆盖的图像/动图和通用音视频，缺少随包 DLL 时保留原有无后端降级。

**名字牌**：`render-names <游戏> <包> --font 'Microsoft YaHei' --size 20 --padding-x 8 --padding-y 5 --outline 1` 从显式/已校验名字表按行写 `files/<表目录>/<图片键>.png`。保原 GAL 尺寸与边框；取内区左上底色和常见亮色，或 `--color/--outline-color RRGGBB`。FontStashSharp CPU 二倍采样，按墨迹边界居中缩小，指定字号为上限；复杂底纹自行覆盖。省 `--font` 取 manifest 首选再微软雅黑，缺字体报错；`--encoding` 读原游戏，`--overwrite` 才覆盖。样例页段与资源分母见[普查](../formats/survey.md)，真实 LCM 缺文字轨（仅合成验证）。
